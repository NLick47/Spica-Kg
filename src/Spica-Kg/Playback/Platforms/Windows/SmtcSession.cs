using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpicaKg.Playback;

internal enum SmtcCommandKind
{
    Play,
    Pause,
    Next,
    Previous,
    Seek,
}

internal readonly record struct SmtcCommand(SmtcCommandKind Kind, double PositionSeconds = 0);

internal readonly record struct SmtcTrack(string Id, string Title, string Artist, string Album, string CoverUrl);

internal readonly record struct SmtcSnapshot(
    bool HasTrack,
    bool Playing,
    bool Loading,
    double Position,
    double Duration,
    SmtcTrack? Track);

// 系统媒体传输控制（SMTC）会话：把播放器状态同步给 Windows，并把系统媒体键/控制中心操作
// 放进线程安全队列，由 UI 线程每帧排空后调用 AppStore。
internal sealed unsafe class SmtcSession : IDisposable
{
    private readonly Action? _wake;
    private readonly bool _roInitialized;
    private readonly ConcurrentQueue<SmtcCommand> _commands = new();

    private nint _smtc;
    private nint _smtc2;
    private nint _updater;
    private nint _music;
    private nint _music2;
    private nint _timeline;
    private SmtcEventHandler? _buttonHandler;
    private SmtcEventHandler? _positionHandler;
    private long _buttonToken;
    private long _positionToken;
    private bool _disposed;

    private int _lastStatus = -1;
    private bool _lastHasTrack;
    private string _lastTrackId = "";
    private string _lastCoverUrl = "";

    private long _publishedPositionTicks = long.MinValue;
    private long _publishedDurationTicks = long.MinValue;
    private long _lastTimelineAtMs;
    private bool _lastTimelinePlaying;

    public bool Available => !_disposed && _smtc != 0;

    private SmtcSession(nint smtc, Action? wake, bool roInitialized)
    {
        _smtc = smtc;
        _wake = wake;
        _roInitialized = roInitialized;
    }

    public static SmtcSession? TryCreate(nint hwnd, Action? wake)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0) return null;
        SmtcSession? session = null;
        bool roInitialized = false;
        try
        {
            int hr = SmtcInterop.RoInitialize(1);
            if (hr == SmtcInterop.EChangedMode)
            {
                roInitialized = false;
            }
            else if (hr < 0)
            {
                throw new COMException($"RoInitialize 失败 (0x{hr:X8})", hr);
            }
            else
            {
                roInitialized = true;
            }

            nint smtc = SmtcInterop.CreateSmtcForWindow(hwnd);
            session = new SmtcSession(smtc, wake, roInitialized);
            session.Initialize();
            return session;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[smtc] init failed: " + ex.Message);
            if (session is not null)
            {
                session.Dispose();
            }
            else if (roInitialized)
            {
                SmtcInterop.RoUninitialize();
            }
            return null;
        }
    }

    private void Initialize()
    {
        _smtc2 = SmtcInterop.QueryInterface(_smtc, SmtcInterop.IidSmtc2);
        int hr = SmtcInterop.GetCom(_smtc, SmtcInterop.SmtcGetDisplayUpdater, out _updater);
        if (hr < 0 || _updater == 0) throw new COMException($"取得 DisplayUpdater 失败 (0x{hr:X8})", hr);

        // DisplayUpdater 默认类型是 Unknown，先设成 Music 才能取到 MusicProperties。
        SmtcInterop.PutInt(_updater, SmtcInterop.UpdaterPutType, 1);
        hr = SmtcInterop.GetCom(_updater, SmtcInterop.UpdaterGetMusicProperties, out _music);
        if (hr < 0 || _music == 0) throw new COMException($"取得 MusicProperties 失败 (0x{hr:X8})", hr);
        _music2 = SmtcInterop.QueryInterface(_music, SmtcInterop.IidMusicProperties2);

        if (_smtc2 != 0)
        {
            try { _timeline = SmtcInterop.CreateTimelineProperties(); }
            catch (Exception ex) { Console.Error.WriteLine("[smtc] timeline init failed: " + ex.Message); }
        }

        SmtcInterop.PutBool(_smtc, SmtcInterop.SmtcPutIsEnabled, true);
        SmtcInterop.PutBool(_smtc, SmtcInterop.SmtcPutIsPlayEnabled, true);
        SmtcInterop.PutBool(_smtc, SmtcInterop.SmtcPutIsPauseEnabled, true);
        SmtcInterop.PutBool(_smtc, SmtcInterop.SmtcPutIsStopEnabled, false);
        SmtcInterop.PutBool(_smtc, SmtcInterop.SmtcPutIsPreviousEnabled, true);
        SmtcInterop.PutBool(_smtc, SmtcInterop.SmtcPutIsNextEnabled, true);
        SmtcInterop.PutBool(_smtc, SmtcInterop.SmtcPutIsRecordEnabled, false);
        SmtcInterop.PutBool(_smtc, SmtcInterop.SmtcPutIsFastForwardEnabled, false);
        SmtcInterop.PutBool(_smtc, SmtcInterop.SmtcPutIsRewindEnabled, false);
        SmtcInterop.PutBool(_smtc, SmtcInterop.SmtcPutIsChannelUpEnabled, false);
        SmtcInterop.PutBool(_smtc, SmtcInterop.SmtcPutIsChannelDownEnabled, false);

        _buttonHandler = new SmtcEventHandler(this, 0);
        hr = SmtcInterop.AddEventHandler(_smtc, SmtcInterop.SmtcAddButtonPressed, _buttonHandler.ComPtr, out _buttonToken);
        if (hr < 0)
        {
            Console.Error.WriteLine($"[smtc] add ButtonPressed failed (0x{hr:X8})");
            _buttonToken = 0;
        }

        if (_smtc2 != 0)
        {
            _positionHandler = new SmtcEventHandler(this, 1);
            hr = SmtcInterop.AddEventHandler(_smtc2, SmtcInterop.Smtc2AddPositionRequested,
                _positionHandler.ComPtr, out _positionToken);
            if (hr < 0)
            {
                Console.Error.WriteLine($"[smtc] add PlaybackPositionChangeRequested failed (0x{hr:X8})");
                _positionToken = 0;
            }
        }
    }

    public void Update(in SmtcSnapshot snapshot)
    {
        if (_disposed || _smtc == 0) return;
        try
        {
            int status = !snapshot.HasTrack
                ? 2 // Stopped
                : snapshot.Loading
                    ? (snapshot.Playing ? 1 : 4) // Changing / Paused
                    : snapshot.Playing ? 3 : 4; // Playing / Paused
            if (status != _lastStatus)
            {
                _lastStatus = status;
                SmtcInterop.PutInt(_smtc, SmtcInterop.SmtcPutPlaybackStatus, status);
            }

            bool hasTrack = snapshot.HasTrack && snapshot.Track is not null;
            var track = snapshot.Track;
            string trackId = hasTrack ? track!.Value.Id : "";
            string cover = hasTrack ? track!.Value.CoverUrl : "";
            if (hasTrack != _lastHasTrack ||
                !string.Equals(trackId, _lastTrackId, StringComparison.Ordinal) ||
                !string.Equals(cover, _lastCoverUrl, StringComparison.Ordinal))
            {
                _lastHasTrack = hasTrack;
                _lastTrackId = trackId;
                _lastCoverUrl = cover;
                UpdateMetadata(hasTrack ? track : null);

                // 切歌时强制刷新时间轴；停止后归零，避免系统媒体面板残留上一首进度
                ClearTimeline();
                if (!hasTrack) return;
            }

            if (hasTrack && _smtc2 != 0 && _timeline != 0)
                UpdateTimeline(snapshot);
            else
                _lastTimelinePlaying = snapshot.Playing;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[smtc] update failed: " + ex.Message);
        }
    }

    private void UpdateMetadata(SmtcTrack? track)
    {
        if (_updater == 0) return;
        SmtcInterop.CallVoid(_updater, SmtcInterop.UpdaterClearAll);
        if (track is { } t)
        {
            SmtcInterop.PutInt(_updater, SmtcInterop.UpdaterPutType, 1); // MediaPlaybackType.Music
            SmtcInterop.PutString(_music, SmtcInterop.MusicPutTitle, t.Title);
            SmtcInterop.PutString(_music, SmtcInterop.MusicPutArtist, t.Artist);
            SmtcInterop.PutString(_music, SmtcInterop.MusicPutAlbumArtist, t.Artist);
            if (_music2 != 0 && !string.IsNullOrEmpty(t.Album))
                SmtcInterop.PutString(_music2, SmtcInterop.Music2PutAlbumTitle, t.Album);

            string? coverUri = ResolveCoverUri(t.CoverUrl);
            if (coverUri is not null)
            {
                nint streamRef = 0;
                try
                {
                    streamRef = SmtcInterop.CreateStreamReferenceFromUri(coverUri);
                    if (streamRef != 0) SmtcInterop.PutCom(_updater, SmtcInterop.UpdaterPutThumbnail, streamRef);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("[smtc] cover thumbnail failed: " + ex.Message);
                }
                finally
                {
                    if (streamRef != 0) SmtcInterop.ReleaseCom(streamRef);
                }
            }
        }
        SmtcInterop.CallVoid(_updater, SmtcInterop.UpdaterUpdate);
    }

    private static string? ResolveCoverUri(string cover)
    {
        if (string.IsNullOrEmpty(cover)) return null;
        string uri = cover.Replace("{size}", "500", StringComparison.Ordinal);
        if (uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return uri;
        return null;
    }

    private void UpdateTimeline(in SmtcSnapshot snapshot)
    {
        double duration = Math.Max(0, snapshot.Duration);
        long durationTicks = duration > 0 ? (long)Math.Round(duration * TimeSpan.TicksPerSecond) : 0;
        double position = duration > 0 ? Math.Clamp(snapshot.Position, 0, duration) : Math.Max(0, snapshot.Position);
        long positionTicks = (long)Math.Round(position * TimeSpan.TicksPerSecond);
        long now = Environment.TickCount64;

        bool first = _publishedPositionTicks == long.MinValue;
        long positionDelta = first ? long.MaxValue : Math.Abs(positionTicks - _publishedPositionTicks);
        bool changed = first
            || durationTicks != _publishedDurationTicks
            || snapshot.Playing != _lastTimelinePlaying
            || positionDelta > TimeSpan.TicksPerSecond * 3 / 2
            || (!snapshot.Playing && positionDelta > TimeSpan.TicksPerSecond / 10)
            || (snapshot.Playing && now - _lastTimelineAtMs >= 900);
        _lastTimelinePlaying = snapshot.Playing;
        if (!changed) return;

        _publishedPositionTicks = positionTicks;
        _publishedDurationTicks = durationTicks;
        _lastTimelineAtMs = now;

        SmtcInterop.PutLong(_timeline, SmtcInterop.TimelinePutStart, 0);
        SmtcInterop.PutLong(_timeline, SmtcInterop.TimelinePutEnd, durationTicks);
        SmtcInterop.PutLong(_timeline, SmtcInterop.TimelinePutMinSeek, 0);
        SmtcInterop.PutLong(_timeline, SmtcInterop.TimelinePutMaxSeek, durationTicks);
        SmtcInterop.PutLong(_timeline, SmtcInterop.TimelinePutPosition, positionTicks);
        SmtcInterop.PutCom(_smtc2, SmtcInterop.Smtc2UpdateTimeline, _timeline);
    }

    private void ClearTimeline()
    {
        _lastTimelinePlaying = false;
        _publishedPositionTicks = long.MinValue;
        _publishedDurationTicks = long.MinValue;
        _lastTimelineAtMs = 0;
        if (_smtc2 == 0 || _timeline == 0) return;
        SmtcInterop.PutLong(_timeline, SmtcInterop.TimelinePutStart, 0);
        SmtcInterop.PutLong(_timeline, SmtcInterop.TimelinePutEnd, 0);
        SmtcInterop.PutLong(_timeline, SmtcInterop.TimelinePutMinSeek, 0);
        SmtcInterop.PutLong(_timeline, SmtcInterop.TimelinePutMaxSeek, 0);
        SmtcInterop.PutLong(_timeline, SmtcInterop.TimelinePutPosition, 0);
        SmtcInterop.PutCom(_smtc2, SmtcInterop.Smtc2UpdateTimeline, _timeline);
    }

    public bool TryDequeueCommand(out SmtcCommand command) => _commands.TryDequeue(out command);

    internal void PostCommand(SmtcCommand command)
    {
        if (_disposed) return;
        _commands.Enqueue(command);
        try { _wake?.Invoke(); }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_smtc2 != 0 && _positionToken != 0)
                SmtcInterop.RemoveEventHandler(_smtc2, SmtcInterop.Smtc2RemovePositionRequested, _positionToken);
            if (_smtc != 0 && _buttonToken != 0)
                SmtcInterop.RemoveEventHandler(_smtc, SmtcInterop.SmtcRemoveButtonPressed, _buttonToken);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[smtc] unsubscribe failed: " + ex.Message);
        }
        _positionToken = 0;
        _buttonToken = 0;

        _positionHandler?.Release();
        _buttonHandler?.Release();
        _positionHandler = null;
        _buttonHandler = null;

        if (_updater != 0)
        {
            try
            {
                SmtcInterop.CallVoid(_updater, SmtcInterop.UpdaterClearAll);
                SmtcInterop.CallVoid(_updater, SmtcInterop.UpdaterUpdate);
            }
            catch { }
        }
        if (_smtc != 0)
        {
            try { SmtcInterop.PutInt(_smtc, SmtcInterop.SmtcPutPlaybackStatus, 0); }
            catch { }
        }

        if (_timeline != 0) SmtcInterop.ReleaseCom(_timeline);
        _timeline = 0;
        if (_music2 != 0) SmtcInterop.ReleaseCom(_music2);
        _music2 = 0;
        if (_music != 0) SmtcInterop.ReleaseCom(_music);
        _music = 0;
        if (_updater != 0) SmtcInterop.ReleaseCom(_updater);
        _updater = 0;
        if (_smtc2 != 0) SmtcInterop.ReleaseCom(_smtc2);
        _smtc2 = 0;
        if (_smtc != 0) SmtcInterop.ReleaseCom(_smtc);
        _smtc = 0;

        if (_roInitialized)
        {
            try { SmtcInterop.RoUninitialize(); }
            catch { }
        }
    }
}

// WinRT 事件委托对象：vtable = IUnknown(3 槽) + Invoke，只负责把系统回调转成命令入队。
internal sealed unsafe class SmtcEventHandler
{
    private static readonly nint* Vtable = CreateVtable();
    private readonly SmtcSession _session;
    private readonly int _kind;
    private nint _native;
    private GCHandle _self;

    public nint ComPtr => _native;

    public SmtcEventHandler(SmtcSession session, int kind)
    {
        _session = session;
        _kind = kind;
        _self = GCHandle.Alloc(this);
        byte* block = (byte*)NativeMemory.Alloc((nuint)(2 * sizeof(nint) + 2 * sizeof(int)));
        *(nint*)block = (nint)Vtable;
        *(nint*)(block + sizeof(nint)) = GCHandle.ToIntPtr(_self);
        int* header = (int*)(block + 2 * sizeof(nint));
        header[0] = 1; // 初始引用由 SmtcSession 持有
        header[1] = kind;
        _native = (nint)block;
    }

    public void Release()
    {
        if (_native == 0) return;
        nint ptr = _native;
        _native = 0;
        SmtcInterop.ReleaseCom(ptr);
    }

    private void OnInvoke(nint args)
    {
        if (args == 0) return;
        try
        {
            if (_kind == 0)
            {
                if (SmtcInterop.GetInt(args, SmtcInterop.ButtonArgsGetButton, out int button) < 0) return;
                SmtcCommandKind? command = button switch
                {
                    0 => SmtcCommandKind.Play,
                    1 => SmtcCommandKind.Pause,
                    6 => SmtcCommandKind.Next,
                    7 => SmtcCommandKind.Previous,
                    _ => null,
                };
                if (command is { } kind) _session.PostCommand(new SmtcCommand(kind));
            }
            else
            {
                if (SmtcInterop.GetLong(args, SmtcInterop.PositionArgsGetPosition, out long ticks) < 0) return;
                double seconds = ticks / (double)TimeSpan.TicksPerSecond;
                _session.PostCommand(new SmtcCommand(SmtcCommandKind.Seek, Math.Max(0, seconds)));
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[smtc] event invoke failed: " + ex.Message);
        }
    }

    private static nint* CreateVtable()
    {
        nint* vtbl = (nint*)NativeMemory.Alloc(4, (nuint)sizeof(nint));
        vtbl[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&QueryInterfaceHook;
        vtbl[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&AddRefHook;
        vtbl[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&ReleaseHook;
        vtbl[3] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint, int>)&InvokeHook;
        return vtbl;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterfaceHook(nint self, Guid* riid, nint* ppv)
    {
        if (riid == null || ppv == null) return SmtcInterop.EPointer;
        Guid iid = *riid;
        int kind = *(int*)(self + 2 * sizeof(nint) + sizeof(int));
        if (SmtcInterop.IsAgileOrUnknown(iid) ||
            (kind == 0 && iid == SmtcInterop.IidButtonPressedHandler) ||
            (kind == 1 && iid == SmtcInterop.IidPositionRequestedHandler))
        {
            *ppv = self;
            Interlocked.Increment(ref *(int*)(self + 2 * sizeof(nint)));
            return 0;
        }
        *ppv = 0;
        return SmtcInterop.ENoInterface;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRefHook(nint self)
        => (uint)Interlocked.Increment(ref *(int*)(self + 2 * sizeof(nint)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ReleaseHook(nint self)
    {
        int remaining = Interlocked.Decrement(ref *(int*)(self + 2 * sizeof(nint)));
        if (remaining == 0)
        {
            nint handle = *(nint*)(self + sizeof(nint));
            if (handle != 0) GCHandle.FromIntPtr(handle).Free();
            NativeMemory.Free((void*)self);
        }
        return (uint)remaining;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int InvokeHook(nint self, nint sender, nint args)
    {
        nint handle = *(nint*)(self + sizeof(nint));
        if (handle == 0) return 0;
        if (GCHandle.FromIntPtr(handle).Target is SmtcEventHandler handler)
            handler.OnInvoke(args);
        return 0;
    }
}
