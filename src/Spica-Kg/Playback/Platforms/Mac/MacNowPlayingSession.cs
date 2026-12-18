using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpicaKg.Playback;

// macOS 系统媒体控制：同步「正在播放」到控制中心/锁屏，并接收媒体键与远程控制命令。
// 互操作只封装 MediaPlayer 框架的 ObjC 调用，状态比较与命令派发留在托管层。
internal sealed unsafe class MacNowPlayingSession : IMediaSession
{
    private const string MediaPlayerFramework = "/System/Library/Frameworks/MediaPlayer.framework/MediaPlayer";

    private const int StateStopped = 3;
    private const int StatePlaying = 1;
    private const int StatePaused = 2;

    private const string KeyTitle = "title";
    private const string KeyArtist = "artist";
    private const string KeyAlbum = "albumTitle";
    private const string KeyDuration = "playbackDuration";
    private const string KeyElapsed = "MPNowPlayingInfoPropertyElapsedPlaybackTime";
    private const string KeyRate = "MPNowPlayingInfoPropertyPlaybackRate";
    private const string KeyDefaultRate = "MPNowPlayingInfoPropertyDefaultPlaybackRate";
    private const string KeyArtwork = "artwork";

    private static readonly string[] DisabledCommands =
    [
        "stopCommand",
        "seekForwardCommand",
        "seekBackwardCommand",
        "skipForwardCommand",
        "skipBackwardCommand",
        "changePlaybackRateCommand",
        "likeCommand",
        "dislikeCommand",
        "bookmarkCommand",
        "ratingCommand",
    ];

    private static readonly IntPtr MediaPlayerLib;
    private static readonly IntPtr ClassNowPlayingCenter;
    private static readonly IntPtr ClassCommandCenter;
    private static readonly IntPtr ClassMutableDictionary;
    private static readonly IntPtr ClassNumber;
    private static readonly IntPtr ClassArtwork;
    private static readonly IntPtr ClassImage;

    private static readonly IntPtr SelDefaultCenter;
    private static readonly IntPtr SelSharedCommandCenter;
    private static readonly IntPtr SelSetNowPlayingInfo;
    private static readonly IntPtr SelSetPlaybackState;
    private static readonly IntPtr SelSetEnabled;
    private static readonly IntPtr SelAddTarget;
    private static readonly IntPtr SelRemoveTarget;
    private static readonly IntPtr SelPositionTime;
    private static readonly IntPtr SelAlloc;
    private static readonly IntPtr SelInit;
    private static readonly IntPtr SelInitWithImage;
    private static readonly IntPtr SelInitWithContentsOfFile;
    private static readonly IntPtr SelSetObjectForKey;
    private static readonly IntPtr SelNumberWithDouble;

    static MacNowPlayingSession()
    {
        MediaPlayerLib = NativeLibrary.Load(MediaPlayerFramework);
        ClassNowPlayingCenter = ObjC.Class("MPNowPlayingInfoCenter");
        ClassCommandCenter = ObjC.Class("MPRemoteCommandCenter");
        ClassMutableDictionary = ObjC.Class("NSMutableDictionary");
        ClassNumber = ObjC.Class("NSNumber");
        ClassArtwork = ObjC.Class("MPMediaItemArtwork");
        ClassImage = ObjC.Class("NSImage");

        SelDefaultCenter = ObjC.Selector("defaultCenter");
        SelSharedCommandCenter = ObjC.Selector("sharedCommandCenter");
        SelSetNowPlayingInfo = ObjC.Selector("setNowPlayingInfo:");
        SelSetPlaybackState = ObjC.Selector("setPlaybackState:");
        SelSetEnabled = ObjC.Selector("setEnabled:");
        SelAddTarget = ObjC.Selector("addTargetWithHandler:");
        SelRemoveTarget = ObjC.Selector("removeTarget:");
        SelPositionTime = ObjC.Selector("positionTime");
        SelAlloc = ObjC.Selector("alloc");
        SelInit = ObjC.Selector("init");
        SelInitWithImage = ObjC.Selector("initWithImage:");
        SelInitWithContentsOfFile = ObjC.Selector("initWithContentsOfFile:");
        SelSetObjectForKey = ObjC.Selector("setObject:forKey:");
        SelNumberWithDouble = ObjC.Selector("numberWithDouble:");
    }

    private readonly record struct CommandTarget(IntPtr Command, IntPtr Target, IntPtr Block);

    private readonly Action? _wake;
    private readonly IntPtr _center;
    private readonly IntPtr _commandCenter;
    private readonly GCHandle _self;
    private readonly ConcurrentQueue<MediaCommand> _commands = new();
    private readonly List<CommandTarget> _targets = new();

    private const long ArtworkRetryMs = 3000;
    private IntPtr _artwork;
    private string _artworkPath = "\0";
    private long _artworkRetryAt;
    private bool _disposed;
    private bool _published;

    private bool _lastHasTrack;
    private string _lastId = "";
    private string _lastTitle = "";
    private string _lastArtist = "";
    private string _lastAlbum = "";
    private double _lastDuration;
    private string _lastCoverPath = "\0";
    private bool _lastRawPlaying;
    private bool _lastLoading;
    private int _lastState = -1;
    private double _lastPosition;
    private long _lastPublishMs;

    public bool Available => !_disposed && _center != 0 && _commandCenter != 0;

    private MacNowPlayingSession(IntPtr center, IntPtr commandCenter, Action? wake)
    {
        _center = center;
        _commandCenter = commandCenter;
        _wake = wake;
        _self = GCHandle.Alloc(this);
    }

    public static MacNowPlayingSession? TryCreate(Action? wake)
    {
        if (!OperatingSystem.IsMacOS()) return null;
        MacNowPlayingSession? session = null;
        try
        {
            IntPtr center = ObjC.Send(ClassNowPlayingCenter, SelDefaultCenter);
            IntPtr commandCenter = ObjC.Send(ClassCommandCenter, SelSharedCommandCenter);
            if (center == 0 || commandCenter == 0) return null;
            session = new MacNowPlayingSession(center, commandCenter, wake);
            session.ConfigureCommands();
            return session;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[nowplaying] init failed: " + ex.Message);
            session?.Dispose();
            return null;
        }
    }

    private void ConfigureCommands()
    {
        ReadOnlySpan<(string Selector, MediaCommandKind Kind)> commands =
        [
            ("playCommand", MediaCommandKind.Play),
            ("pauseCommand", MediaCommandKind.Pause),
            ("togglePlayPauseCommand", MediaCommandKind.TogglePlay),
            ("nextTrackCommand", MediaCommandKind.Next),
            ("previousTrackCommand", MediaCommandKind.Previous),
            ("changePlaybackPositionCommand", MediaCommandKind.Seek),
        ];
        for (int i = 0; i < commands.Length; i++)
        {
            var spec = commands[i];
            IntPtr command = ObjC.Send(_commandCenter, ObjC.Selector(spec.Selector));
            if (command == 0) continue;

            IntPtr block = ObjCBlock.Allocate();
            ObjCBlock.Prepare(block, (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, nint>)&OnRemoteCommand,
                GCHandle.ToIntPtr(_self), (int)spec.Kind);
            IntPtr target = ObjC.Send(command, SelAddTarget, block);
            if (target == 0)
            {
                ObjCBlock.Free(block);
                continue;
            }
            ObjC.Send(target, ObjC.Retain);
            _targets.Add(new CommandTarget(command, target, block));
            ObjC.SendVoidBool(command, SelSetEnabled, true);
        }

        for (int i = 0; i < DisabledCommands.Length; i++)
        {
            IntPtr command = ObjC.Send(_commandCenter, ObjC.Selector(DisabledCommands[i]));
            if (command != 0) ObjC.SendVoidBool(command, SelSetEnabled, false);
        }
    }

    public void Update(in MediaSnapshot snapshot)
    {
        if (_disposed || _center == 0) return;
        try
        {
            bool hasTrack = snapshot.HasTrack && snapshot.Track is { };
            MediaTrack track = hasTrack ? snapshot.Track!.Value : default;
            double duration = hasTrack ? Math.Max(0, snapshot.Duration) : 0;
            double position = hasTrack ? Math.Max(0, snapshot.Position) : 0;
            if (duration > 0) position = Math.Min(position, duration);

            bool playing = hasTrack && snapshot.Playing && !snapshot.Loading;
            int state = !hasTrack ? StateStopped : playing ? StatePlaying : StatePaused;
            double rate = playing ? 1.0 : 0.0;

            bool metadataChanged = !_published || hasTrack != _lastHasTrack;
            if (!metadataChanged && hasTrack)
            {
                metadataChanged = !string.Equals(track.Id, _lastId, StringComparison.Ordinal)
                    || !string.Equals(track.Title, _lastTitle, StringComparison.Ordinal)
                    || !string.Equals(track.Artist, _lastArtist, StringComparison.Ordinal)
                    || !string.Equals(track.Album, _lastAlbum, StringComparison.Ordinal)
                    || Math.Abs(duration - _lastDuration) > 0.01;
            }

            string coverPath = hasTrack ? track.CoverPath ?? "" : "";
            long now = Environment.TickCount64;
            bool artworkChanged = !_published
                || !string.Equals(coverPath, _lastCoverPath, StringComparison.Ordinal)
                || (coverPath.Length > 0 && !string.Equals(coverPath, _artworkPath, StringComparison.Ordinal)
                    && now >= _artworkRetryAt);
            bool stateChanged = !_published || snapshot.Playing != _lastRawPlaying
                || snapshot.Loading != _lastLoading || state != _lastState;

            bool seeked = false;
            if (_published && !metadataChanged && !stateChanged)
            {
                double expected = _lastPosition;
                if (_lastState == StatePlaying)
                    expected += (now - _lastPublishMs) / 1000.0;
                double tolerance = _lastState == StatePlaying ? 0.75 : 0.05;
                seeked = Math.Abs(position - expected) > tolerance;
            }
            bool periodic = hasTrack && state == StatePlaying && now - _lastPublishMs >= 900;
            if (!metadataChanged && !artworkChanged && !stateChanged && !seeked && !periodic) return;

            if (metadataChanged || artworkChanged) UpdateArtwork(coverPath);
            Publish(hasTrack, track, position, duration, state, rate);

            _published = true;
            _lastHasTrack = hasTrack;
            _lastId = hasTrack ? track.Id : "";
            _lastTitle = hasTrack ? track.Title : "";
            _lastArtist = hasTrack ? track.Artist : "";
            _lastAlbum = hasTrack ? track.Album : "";
            _lastDuration = duration;
            _lastCoverPath = coverPath;
            _lastRawPlaying = snapshot.Playing;
            _lastLoading = snapshot.Loading;
            _lastState = state;
            _lastPosition = position;
            _lastPublishMs = now;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[nowplaying] update failed: " + ex.Message);
        }
    }

    private void UpdateArtwork(string path)
    {
        if (string.Equals(path, _artworkPath, StringComparison.Ordinal)) return;
        ReleaseArtwork();
        _artworkPath = "";
        if (path.Length == 0)
        {
            _artworkRetryAt = 0;
            return;
        }

        IntPtr pool = ObjC.Send(ObjC.NsAutoreleasePool, ObjC.New);
        try
        {
            IntPtr nsPath = ObjC.NsStringFrom(path);
            IntPtr image = ObjC.Send(ObjC.Send(ClassImage, SelAlloc), SelInitWithContentsOfFile, nsPath);
            if (image == 0)
            {
                _artworkRetryAt = Environment.TickCount64 + ArtworkRetryMs;
                return;
            }
            IntPtr rawArtwork = ObjC.Send(ClassArtwork, SelAlloc);
            IntPtr artwork = ObjC.Send(rawArtwork, SelInitWithImage, image);
            ObjC.Send(image, ObjC.Release);
            if (artwork == 0)
            {
                _artworkRetryAt = Environment.TickCount64 + ArtworkRetryMs;
                return;
            }
            _artwork = artwork;
            _artworkPath = path;
            _artworkRetryAt = 0;
        }
        catch (Exception ex)
        {
            _artworkRetryAt = Environment.TickCount64 + ArtworkRetryMs;
            Console.Error.WriteLine("[nowplaying] artwork failed: " + ex.Message);
        }
        finally
        {
            ObjC.Send(pool, ObjC.Drain);
        }
    }

    private void ReleaseArtwork()
    {
        if (_artwork != 0)
        {
            ObjC.Send(_artwork, ObjC.Release);
            _artwork = 0;
        }
    }

    private void Publish(bool hasTrack, in MediaTrack track, double position, double duration, int state, double rate)
    {
        if (!hasTrack)
        {
            ObjC.SendVoid(_center, SelSetNowPlayingInfo, IntPtr.Zero);
            ObjC.SendVoidLong(_center, SelSetPlaybackState, StateStopped);
            return;
        }

        IntPtr pool = ObjC.Send(ObjC.NsAutoreleasePool, ObjC.New);
        try
        {
            IntPtr dict = ObjC.Send(ObjC.Send(ClassMutableDictionary, SelAlloc), SelInit);
            if (dict == 0) return;
            SetObject(dict, ObjC.NsStringFrom(NonEmpty(track.Title, "未知歌曲")), KeyTitle);
            SetObject(dict, ObjC.NsStringFrom(NonEmpty(track.Artist, "未知歌手")), KeyArtist);
            if (track.Album.Length > 0) SetObject(dict, ObjC.NsStringFrom(track.Album), KeyAlbum);
            if (duration > 0) SetNumber(dict, duration, KeyDuration);
            SetNumber(dict, position, KeyElapsed);
            SetNumber(dict, rate, KeyRate);
            SetNumber(dict, 1.0, KeyDefaultRate);
            if (_artwork != 0) SetObject(dict, _artwork, KeyArtwork);

            ObjC.SendVoid(_center, SelSetNowPlayingInfo, dict);
            ObjC.Send(dict, ObjC.Release);
            ObjC.SendVoidLong(_center, SelSetPlaybackState, state);
        }
        finally
        {
            ObjC.Send(pool, ObjC.Drain);
        }
    }

    private static string NonEmpty(string text, string fallback)
        => string.IsNullOrEmpty(text) ? fallback : text;

    private static void SetObject(IntPtr dict, IntPtr value, string key)
    {
        if (value == 0) return;
        IntPtr nsKey = ObjC.NsStringFrom(key);
        if (nsKey == 0) return;
        ObjC.SendVoid(dict, SelSetObjectForKey, value, nsKey);
    }

    private static void SetNumber(IntPtr dict, double value, string key)
    {
        IntPtr number = ObjC.SendDoubleArg(ClassNumber, SelNumberWithDouble, value);
        SetObject(dict, number, key);
    }

    public bool TryDequeueCommand(out MediaCommand command) => _commands.TryDequeue(out command);

    private nint HandleRemoteCommand(MediaCommandKind kind, IntPtr commandEvent)
    {
        if (_disposed) return 200;
        double position = 0;
        if (kind == MediaCommandKind.Seek)
        {
            if (commandEvent == 0) return 200;
            position = ObjC.SendDoubleResult(commandEvent, SelPositionTime);
            if (double.IsNaN(position) || position < 0) position = 0;
        }
        _commands.Enqueue(new MediaCommand(kind, position));
        if (_wake is not null)
        {
            try { _wake(); }
            catch { }
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint OnRemoteCommand(IntPtr block, IntPtr commandEvent)
    {
        try
        {
            if (GCHandle.FromIntPtr(ObjCBlock.Owner(block)).Target is not MacNowPlayingSession session)
                return 200;
            return session.HandleRemoteCommand((MediaCommandKind)ObjCBlock.Token(block), commandEvent);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[nowplaying] command failed: " + ex.Message);
            return 200;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_center != 0)
        {
            try
            {
                ObjC.SendVoid(_center, SelSetNowPlayingInfo, IntPtr.Zero);
                ObjC.SendVoidLong(_center, SelSetPlaybackState, StateStopped);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[nowplaying] clear failed: " + ex.Message);
            }
        }

        for (int i = 0; i < _targets.Count; i++)
        {
            var entry = _targets[i];
            try
            {
                if (entry.Command != 0 && entry.Target != 0)
                    ObjC.SendVoid(entry.Command, SelRemoveTarget, entry.Target);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[nowplaying] unsubscribe failed: " + ex.Message);
            }
            try
            {
                if (entry.Target != 0) ObjC.Send(entry.Target, ObjC.Release);
            }
            catch
            {
            }
        }
        _targets.Clear();
        ReleaseArtwork();
    }
}
