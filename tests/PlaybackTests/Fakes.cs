using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpicaKg;
using SpicaKg.App;
using SpicaKg.Backend;
using SpicaKg.Playback;

internal sealed class ScriptedAudioPlayer : IAudioPlayer
{
    public PlaybackState State { get; private set; } = PlaybackState.Idle;
    public string? Error { get; private set; }
    public double Position { get; private set; }
    public double Duration { get; private set; }
    public float Volume { get; set; } = 0.72f;

    public int ReadyFrames = 3;
    public int SeekFrames = 2;
    public int LoadCount;
    public double? LastStartAt;
    public bool? LastAutoPlay;
    public string? LastUrl;
    public string? FailUrl;
    public int SeekCount;
    public int StopCount;

    private bool _wantPlaying;
    private bool _positioned;
    private int _readyIn;
    private int _seekIn;
    private double _seekTarget;

    public void Load(string url, double durationHint, double startAt, bool autoPlay)
    {
        LoadCount++;
        LastStartAt = startAt;
        LastAutoPlay = autoPlay;
        LastUrl = url;
        Duration = durationHint;
        Position = startAt;
        Error = null;
        if (FailUrl is not null && string.Equals(url, FailUrl, StringComparison.Ordinal))
        {
            State = PlaybackState.Failed;
            Error = "load failed";
            _wantPlaying = false;
            _positioned = false;
            return;
        }
        State = PlaybackState.Loading;
        _wantPlaying = autoPlay;
        _positioned = startAt <= 0.0005;
        _readyIn = ReadyFrames;
        _seekIn = _positioned ? 0 : SeekFrames;
        _seekTarget = startAt;
    }

    public void Play()
    {
        _wantPlaying = true;
        if (State == PlaybackState.Paused) State = PlaybackState.Playing;
    }

    public void Pause()
    {
        _wantPlaying = false;
        if (State == PlaybackState.Playing) State = PlaybackState.Paused;
    }

    public void Seek(double seconds)
    {
        SeekCount++;
        Position = seconds;
        if (State == PlaybackState.Idle) return;
        if (_readyIn > 0)
        {
            _seekTarget = seconds;
            _positioned = seconds <= 0.0005;
            return;
        }
        if (State == PlaybackState.Ended && _wantPlaying) State = PlaybackState.Playing;
        _seekTarget = seconds;
        _seekIn = SeekFrames;
        _positioned = false;
        State = PlaybackState.Loading;
    }

    public void Stop()
    {
        StopCount++;
        State = PlaybackState.Idle;
        Position = 0;
        _wantPlaying = false;
        _positioned = false;
    }

    public void Pump()
    {
        if (State == PlaybackState.Idle || State == PlaybackState.Ended || State == PlaybackState.Failed) return;
        if (_readyIn > 0)
        {
            _readyIn--;
            if (_readyIn > 0) return;
            if (!_positioned)
            {
                _seekIn = SeekFrames;
                if (SeekFrames > 0) return;
                Position = _seekTarget;
                _positioned = true;
            }
            State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
            return;
        }
        if (!_positioned)
        {
            if (_seekIn > 0)
            {
                _seekIn--;
                if (_seekIn > 0) return;
            }
            Position = _seekTarget;
            _positioned = true;
            State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
            return;
        }
        if (State != PlaybackState.Playing) return;
        Position += 0.016;
        if (Duration > 0 && Position >= Duration)
        {
            Position = Duration;
            State = PlaybackState.Ended;
        }
    }

    public void Dispose() => Stop();
}

internal sealed class ClampedDurationAudioPlayer : IAudioPlayer
{
    public double ActualDuration { get; set; } = 30;
    public PlaybackState State { get; private set; } = PlaybackState.Idle;
    public string? Error => null;
    public double Position { get; private set; }
    public double Duration { get; private set; }
    public float Volume { get; set; } = 0.72f;

    private bool _wantPlaying;
    private double _target;
    private bool _loaded;

    public void Load(string url, double durationHint, double startAt, bool autoPlay)
    {
        Duration = durationHint;
        _target = startAt;
        Position = startAt;
        _wantPlaying = autoPlay;
        _loaded = false;
        State = PlaybackState.Loading;
    }

    public void Play()
    {
        _wantPlaying = true;
        if (State == PlaybackState.Paused) State = PlaybackState.Playing;
    }

    public void Pause()
    {
        _wantPlaying = false;
        if (State == PlaybackState.Playing) State = PlaybackState.Paused;
    }

    public void Seek(double seconds)
    {
        _target = Duration > 0 ? Math.Min(seconds, Duration) : seconds;
        Position = _target;
        if (State == PlaybackState.Ended) State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
    }

    public void Stop()
    {
        State = PlaybackState.Idle;
        Position = 0;
        _wantPlaying = false;
        _loaded = false;
    }

    public void Pump()
    {
        if (State == PlaybackState.Idle || State == PlaybackState.Ended || State == PlaybackState.Failed) return;
        if (State == PlaybackState.Loading)
        {
            if (!_loaded)
            {
                _loaded = true;
                Duration = ActualDuration;
                _target = Math.Min(_target, Duration);
                Position = _target;
            }
            State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
            return;
        }
        if (State != PlaybackState.Playing) return;
        Position = Math.Min(Position + 0.016, Duration);
        if (Duration > 0 && Position >= Duration) State = PlaybackState.Ended;
    }

    public void Dispose() => Stop();
}

internal sealed class MispositionedAudioPlayer : IAudioPlayer
{
    private bool _wantPlaying;

    public PlaybackState State { get; private set; } = PlaybackState.Idle;
    public string? Error => null;
    public double Position { get; private set; }
    public double Duration { get; private set; }
    public float Volume { get; set; } = 0.72f;
    public int SeekCount;

    public void Load(string url, double durationHint, double startAt, bool autoPlay)
    {
        Duration = durationHint;
        Position = 0;
        _wantPlaying = autoPlay;
        State = PlaybackState.Loading;
    }

    public void Play()
    {
        _wantPlaying = true;
        if (State == PlaybackState.Paused) State = PlaybackState.Playing;
    }

    public void Pause()
    {
        _wantPlaying = false;
        if (State == PlaybackState.Playing) State = PlaybackState.Paused;
    }

    public void Seek(double seconds)
    {
        SeekCount++;
        Position = seconds;
    }

    public void Stop()
    {
        State = PlaybackState.Idle;
        Position = 0;
        _wantPlaying = false;
    }

    public void Pump()
    {
        if (State == PlaybackState.Loading)
        {
            State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
            return;
        }
        if (State == PlaybackState.Playing) Position += 0.016;
    }

    public void Dispose() => Stop();
}

internal sealed class UnpositionableAudioPlayer : IAudioPlayer
{
    private bool _wantPlaying;

    public PlaybackState State { get; private set; } = PlaybackState.Idle;
    public string? Error => State == PlaybackState.Failed ? "seek ignored" : null;
    public double Position { get; private set; }
    public double Duration { get; private set; }
    public float Volume { get; set; } = 0.72f;

    public void Load(string url, double durationHint, double startAt, bool autoPlay)
    {
        Duration = durationHint;
        Position = 0;
        _wantPlaying = autoPlay;
        State = PlaybackState.Loading;
    }

    public void Play()
    {
        _wantPlaying = true;
        if (State == PlaybackState.Paused) State = PlaybackState.Playing;
    }

    public void Pause()
    {
        _wantPlaying = false;
        if (State == PlaybackState.Playing) State = PlaybackState.Paused;
    }

    public void Seek(double seconds)
    {
    }

    public void Stop()
    {
        State = PlaybackState.Idle;
        Position = 0;
        _wantPlaying = false;
    }

    public void Pump()
    {
        if (State == PlaybackState.Loading)
        {
            State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
            return;
        }
        if (State == PlaybackState.Playing) Position += 0.016;
    }

    public void Dispose() => Stop();
}

internal sealed class DelayedSeekAudioPlayer : IAudioPlayer
{
    public PlaybackState State { get; private set; } = PlaybackState.Idle;
    public string? Error => null;
    public double Position { get; private set; }
    public double Duration { get; private set; }
    public float Volume { get; set; } = 0.72f;

    public int LoadFrames = 2;
    public int SeekFrames = 3;
    public int SeekFailuresRemaining;
    public bool IgnoreAllSeeks;
    public double LoadingReportedPosition = double.NaN;
    public int LoadCount;
    public int SeekCount;

    private bool _wantPlaying;
    private bool _loadingLoad;
    private bool _seeking;
    private bool _buffering;
    private int _frames;
    private int _bufferFrames;
    private double _bufferReported;
    private double _bufferResume;
    private double _startAt;
    private double _target;
    private double _oldPosition;

    public void Load(string url, double durationHint, double startAt, bool autoPlay)
    {
        LoadCount++;
        Duration = durationHint;
        _startAt = startAt;
        _target = startAt;
        _wantPlaying = autoPlay;
        _loadingLoad = true;
        _seeking = false;
        _buffering = false;
        _frames = LoadFrames;
        Position = startAt;
        State = PlaybackState.Loading;
    }

    public void Play()
    {
        _wantPlaying = true;
        if (State == PlaybackState.Paused) State = PlaybackState.Playing;
    }

    public void Pause()
    {
        _wantPlaying = false;
        if (State == PlaybackState.Playing) State = PlaybackState.Paused;
    }

    public void Seek(double seconds)
    {
        SeekCount++;
        if (IgnoreAllSeeks) return;
        if (SeekFailuresRemaining > 0)
        {
            SeekFailuresRemaining--;
            return;
        }
        _oldPosition = Position;
        _target = seconds;
        _seeking = true;
        _loadingLoad = false;
        _buffering = false;
        _frames = SeekFrames;
        State = PlaybackState.Loading;
    }

    public void Stop()
    {
        State = PlaybackState.Idle;
        Position = 0;
        _wantPlaying = false;
        _loadingLoad = false;
        _seeking = false;
        _buffering = false;
    }

    public void StartBuffering(int frames, double reportedPosition, double resumeAt)
    {
        _buffering = true;
        _bufferFrames = frames;
        _bufferReported = reportedPosition;
        _bufferResume = resumeAt;
        State = PlaybackState.Loading;
    }

    public void Pump()
    {
        if (State == PlaybackState.Idle || State == PlaybackState.Failed || State == PlaybackState.Ended) return;
        if (_buffering)
        {
            Position = _bufferReported;
            if (--_bufferFrames <= 0)
            {
                _buffering = false;
                Position = _bufferResume;
                State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
            }
            return;
        }
        if (State == PlaybackState.Loading)
        {
            if (_seeking)
            {
                Position = double.IsNaN(LoadingReportedPosition) ? _oldPosition : LoadingReportedPosition;
                if (--_frames > 0) return;
                _seeking = false;
                Position = _target;
                State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
                return;
            }
            if (_loadingLoad)
            {
                Position = _startAt;
                if (--_frames > 0) return;
                _loadingLoad = false;
                State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
                return;
            }
        }
        if (State == PlaybackState.Playing) Position += 0.016;
    }

    public void Dispose() => Stop();
}

internal sealed class StaleIntermediateSeekPlayer : IAudioPlayer
{
    private bool _wantPlaying;
    private bool _seeking;
    private double _pendingTarget;
    private int _seekTicks;

    public PlaybackState State { get; private set; } = PlaybackState.Idle;
    public string? Error => null;
    public double Position { get; private set; }
    public double Duration { get; private set; }
    public float Volume { get; set; } = 0.72f;
    public int SeekCount;

    public void Load(string url, double durationHint, double startAt, bool autoPlay)
    {
        Duration = durationHint;
        Position = startAt;
        _wantPlaying = autoPlay;
        State = autoPlay ? PlaybackState.Playing : PlaybackState.Paused;
    }

    public void Play()
    {
        _wantPlaying = true;
        if (State == PlaybackState.Paused) State = PlaybackState.Playing;
    }

    public void Pause()
    {
        _wantPlaying = false;
        if (State == PlaybackState.Playing) State = PlaybackState.Paused;
    }

    public void Seek(double seconds)
    {
        SeekCount++;
        if (SeekCount == 1)
        {
            _pendingTarget = seconds;
            _seeking = true;
            _seekTicks = 5;
            State = PlaybackState.Loading;
            return;
        }
        Position = _pendingTarget;
        State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
        _pendingTarget = seconds;
        _seeking = true;
        _seekTicks = 2;
    }

    public void Stop()
    {
        State = PlaybackState.Idle;
        Position = 0;
        _wantPlaying = false;
        _seeking = false;
    }

    public void Pump()
    {
        if (_seeking)
        {
            if (--_seekTicks > 0) return;
            _seeking = false;
            Position = _pendingTarget;
            State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
            return;
        }
        if (State == PlaybackState.Playing) Position += 0.016;
    }

    public void Dispose() => Stop();
}

internal sealed class GlitchLoadPlayer : IAudioPlayer
{
    private double _target;
    private double _position;
    private bool _wantPlaying;
    private int _glitchFrames;
    private int _playedFrames;

    public PlaybackState State { get; private set; } = PlaybackState.Idle;
    public string? Error => null;
    public double Position => _position;
    public double Duration { get; private set; }
    public float Volume { get; set; } = 0.72f;

    public void Load(string url, double durationHint, double startAt, bool autoPlay)
    {
        Duration = durationHint;
        _target = startAt;
        _position = 0;
        _wantPlaying = autoPlay;
        _glitchFrames = 2;
        _playedFrames = 0;
        State = PlaybackState.Loading;
    }

    public void Play()
    {
        _wantPlaying = true;
        if (State == PlaybackState.Paused) State = PlaybackState.Playing;
    }

    public void Pause()
    {
        _wantPlaying = false;
        if (State == PlaybackState.Playing) State = PlaybackState.Paused;
    }

    public void Seek(double seconds)
    {
        _target = seconds;
        _position = seconds;
        _glitchFrames = 0;
    }

    public void Stop()
    {
        State = PlaybackState.Idle;
        _position = 0;
        _wantPlaying = false;
    }

    public void Pump()
    {
        if (State == PlaybackState.Idle || State == PlaybackState.Ended || State == PlaybackState.Failed) return;
        if (State == PlaybackState.Loading)
        {
            State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
            return;
        }
        if (State != PlaybackState.Playing) return;
        if (_glitchFrames > 0)
        {
            _glitchFrames--;
            _position = _glitchFrames == 0 ? _target + 0.016 : 0;
            return;
        }
        _playedFrames++;
        _position = _target + 0.016 * _playedFrames;
    }

    public void Dispose() => Stop();
}

internal sealed class FakeBackend : IMusicBackend, ICoverCacheControl
{
    public bool CoverCacheEnabled { get; private set; } = true;
    public int CoverCacheLimitMB { get; private set; } = 512;
    public int CoverCacheClearCalls { get; private set; }

    public bool SetCoverCache(bool enabled, int maxMB)
    {
        CoverCacheEnabled = enabled;
        CoverCacheLimitMB = Math.Clamp(maxMB, 64, 2048);
        if (!enabled) ClearCoverCache();
        return true;
    }

    public int ClearCoverCache()
    {
        CoverCacheClearCalls++;
        return 0;
    }

    private TaskCompletionSource<PlayUrlResult?>? _urlGate;
    public bool HoldUrl
    {
        get => _urlGate is not null;
        set
        {
            if (value) _urlGate = new TaskCompletionSource<PlayUrlResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
            else _urlGate = null;
        }
    }

    public string Name => "fake";

    public FakeBackend(int duration = 240)
    {
        Song = new Song("id1", "Test Song", "Artist", "Album", duration, "", "320K", "", "", 0, false, "hash1");
        DailySongs.Add(Song);
    }

    public Song Song { get; }
    public List<Song> DailySongs { get; } = new();
    public HashSet<string> FailingSongIds { get; } = new();

    public void UseSongs(params Song[] songs)
    {
        DailySongs.Clear();
        DailySongs.AddRange(songs);
    }

    public Func<string, string>? UrlForQuality { get; set; }

    private string UrlFor(string? quality)
        => UrlForQuality?.Invoke(quality ?? "128") ?? "http://fake/audio";

    public void ReleaseUrl(string? actualQuality = null)
    {
        var gate = _urlGate;
        _urlGate = null;
        string quality = actualQuality ?? LastQuality ?? "128";
        gate?.TrySetResult(new PlayUrlResult(UrlFor(LastQuality), quality));
    }

    public void ReleaseUrlFailure()
    {
        var gate = _urlGate;
        _urlGate = null;
        gate?.TrySetResult(null);
    }

    public void ReleaseUrlException(string message = "network failed")
    {
        var gate = _urlGate;
        _urlGate = null;
        gate?.TrySetException(new InvalidOperationException(message));
    }

    public Task<QrLoginTicket> CreateQrLoginAsync(CancellationToken ct = default) => throw new NotImplementedException();
    public Task<QrLoginStatus> PollQrLoginAsync(string key, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<AuthSession?> RestoreAsync(AuthSession session, CancellationToken ct = default)
        => Task.FromResult(RestoreSession is not null && session.UserId == RestoreSession.UserId ? RestoreSession : null);
    public void CommitSession(AuthSession session) { }
    public Task SignOutAsync(CancellationToken ct = default) => Task.CompletedTask;

    public AuthSession? RestoreSession { get; set; }
    private int _checkInCalls;
    public int CheckInCalls => Volatile.Read(ref _checkInCalls);
    public DailyCheckInResult CheckInResponse { get; set; } = new(
        Claimed: true, AlreadyClaimed: false, Message: "已领取今日 VIP");

    public Task<DailyCheckInResult> CheckInAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref _checkInCalls);
        return Task.FromResult(CheckInResponse);
    }

    public Task<Catalog> GetCatalogAsync(CancellationToken ct = default) => Task.FromResult(new Catalog(
        [], [], [], [], [], [], new Dictionary<string, LyricLine[]>()));

    public DiscoverFeed DiscoverFeed { get; set; } = new([], [], [], []);
    private int _discoverCalls;
    public int DiscoverCalls => Volatile.Read(ref _discoverCalls);

    public Task<DiscoverFeed> GetDiscoverFeedAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref _discoverCalls);
        return Task.FromResult(DiscoverFeed);
    }

    public Task<string?> FetchCoverAsync(string cover, int pixels, CancellationToken ct = default) => Task.FromResult<string?>(null);

    public Task<Playlist[]> GetRecommendedPlaylistsAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<Playlist>());
    public Task<Playlist[]> GetUserPlaylistsAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<Playlist>());
    public Task<RankData> GetRanksAsync(CancellationToken ct = default) => Task.FromResult(new RankData([], []));
    public Task<RankData> GetRanksAsync(int start, int count, int pageSize, CancellationToken ct = default) => Task.FromResult(new RankData([], []));
    public Task<HistoryEntry[]> GetPlayHistoryAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<HistoryEntry>());
    public Task<string[]> GetLikedSongIdsAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<string>());

    private TaskCompletionSource<bool>? _dailyGate;

    public bool HoldDaily
    {
        get => _dailyGate is not null;
        set
        {
            if (value) _dailyGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            else _dailyGate = null;
        }
    }

    public void ReleaseDaily()
    {
        var gate = _dailyGate;
        _dailyGate = null;
        gate?.TrySetResult(true);
    }

    public async Task<DailyRecommend> GetDailyRecommendAsync(CancellationToken ct = default)
    {
        if (_dailyGate is { } gate) await gate.Task.WaitAsync(ct).ConfigureAwait(false);
        return new DailyRecommend("date", "title", DailySongs.ToArray());
    }

    public Task<PersonalFmResult> GetPersonalFmAsync(string mode = "normal", string action = "play", Song? current = null,
        int playtimeSeconds = 0, bool isOverplay = false, int remainCount = 0, CancellationToken ct = default)
        => throw new NotImplementedException();

    private string? _lastQuality;
    private int _playUrlCalls;
    public string? LastQuality => Volatile.Read(ref _lastQuality);
    public int PlayUrlCalls => Volatile.Read(ref _playUrlCalls);

    public async Task<PlayUrlResult?> GetPlayUrlAsync(Song song, string quality, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _playUrlCalls);
        Volatile.Write(ref _lastQuality, quality);
        if (FailingSongIds.Contains(song.Id)) return null;
        if (_urlGate is not { } gate) return new PlayUrlResult(UrlFor(quality), quality);
        var canceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = ct.Register(static state =>
            ((TaskCompletionSource<bool>)state!).TrySetResult(true), canceled);
        var completed = await Task.WhenAny(gate.Task, canceled.Task).ConfigureAwait(false);
        if (completed != gate.Task) throw new OperationCanceledException(ct);
        return await gate.Task.ConfigureAwait(false);
    }

    public Task<LyricLine[]> GetLyricsAsync(Song song, CancellationToken ct = default)
        => Task.FromResult(new[]
        {
            new LyricLine(0, "line0"), new LyricLine(100, "line100"), new LyricLine(150, "line150"),
            new LyricLine(200, "line200"), new LyricLine(230, "line230"),
        });

    public Task<Song[]> SearchAsync(string keyword, CancellationToken ct = default) => Task.FromResult(Array.Empty<Song>());
    public Task<Playlist[]> SearchPlaylistsAsync(string keyword, CancellationToken ct = default) => Task.FromResult(Array.Empty<Playlist>());
    public Task<Album[]> SearchAlbumsAsync(string keyword, CancellationToken ct = default) => Task.FromResult(Array.Empty<Album>());
    public Task<Artist[]> SearchArtistsAsync(string keyword, CancellationToken ct = default) => Task.FromResult(Array.Empty<Artist>());
    public Task<string[]> GetSearchTipsAsync(string keyword, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<string[]> GetHotSearchAsync(CancellationToken ct = default) => throw new NotImplementedException();
    public Task<Song[]> GetPlaylistSongsAsync(Playlist playlist, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<string?> GetPlaylistCoverAsync(Playlist playlist, CancellationToken ct = default) => Task.FromResult<string?>(null);
    public Task<bool> SetLikedAsync(Song song, bool liked, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<Playlist?> CreatePlaylistAsync(string name, CancellationToken ct = default) => throw new NotImplementedException();
    public Task AddSongToPlaylistAsync(Playlist playlist, Song song, CancellationToken ct = default) => throw new NotImplementedException();
    public Task RemoveSongFromPlaylistAsync(Playlist playlist, Song song, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<Playlist?> CollectPlaylistAsync(Playlist playlist, CancellationToken ct = default) => throw new NotImplementedException();
    public Task UncollectPlaylistAsync(Playlist playlist, CancellationToken ct = default) => throw new NotImplementedException();
    public Task DeletePlaylistAsync(Playlist playlist, CancellationToken ct = default) => throw new NotImplementedException();
    public Task ReportPlayedAsync(Song song, DateTimeOffset playedAt, CancellationToken ct = default) => Task.CompletedTask;
    public Task<AlbumDetail> GetAlbumAsync(string albumId, CancellationToken ct = default) => throw new NotImplementedException();
    public Task CollectAlbumAsync(Album album, CancellationToken ct = default) => throw new NotImplementedException();
    public Task UncollectAlbumAsync(Album album, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<ArtistDetail> GetArtistAsync(string artistId, CancellationToken ct = default) => throw new NotImplementedException();
}

internal sealed class NullSessions : ISessionStore
{
    public Task<AuthSession?> LoadAsync(CancellationToken ct = default) => Task.FromResult<AuthSession?>(null);
    public Task SaveAsync(AuthSession session, CancellationToken ct = default) => Task.CompletedTask;
    public Task ClearAsync(CancellationToken ct = default) => Task.CompletedTask;
}

internal sealed class StaticSessions : ISessionStore
{
    private readonly AuthSession? _session;

    public StaticSessions(AuthSession? session) => _session = session;

    public Task<AuthSession?> LoadAsync(CancellationToken ct = default) => Task.FromResult(_session);
    public Task SaveAsync(AuthSession session, CancellationToken ct = default) => Task.CompletedTask;
    public Task ClearAsync(CancellationToken ct = default) => Task.CompletedTask;
}
