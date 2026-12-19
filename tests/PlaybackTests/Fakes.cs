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
    public string? Error => null;
    public double Position { get; private set; }
    public double Duration { get; private set; }
    public float Volume { get; set; } = 0.72f;

    public int ReadyFrames = 3;
    public int SeekFrames = 2;
    public int LoadCount;
    public double? LastStartAt;
    public bool? LastAutoPlay;
    public int SeekCount;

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
        Duration = durationHint;
        Position = startAt;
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

internal sealed class FakeBackend : IMusicBackend
{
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
        CatalogSongs.Add(Song);
        DailySongs.Add(Song);
    }

    public Song Song { get; }
    public List<Song> CatalogSongs { get; } = new();
    public List<Song> DailySongs { get; } = new();
    public HashSet<string> FailingSongIds { get; } = new();

    public void UseSongs(params Song[] songs)
    {
        CatalogSongs.Clear();
        DailySongs.Clear();
        CatalogSongs.AddRange(songs);
        DailySongs.AddRange(songs);
    }

    public void ReleaseUrl(string? actualQuality = null)
    {
        var gate = _urlGate;
        _urlGate = null;
        gate?.TrySetResult(new PlayUrlResult("http://fake/audio", actualQuality ?? LastQuality ?? "128"));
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
        Claimed: true, AlreadyClaimed: false, Upgraded: true, AlreadyUpgraded: false,
        UpgradeHours: 24, ClaimMessage: "已领取今日 VIP", UpgradeMessage: "概念版 VIP +24 小时");

    public Task<DailyCheckInResult> CheckInAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref _checkInCalls);
        return Task.FromResult(CheckInResponse);
    }

    public Task<Catalog> GetCatalogAsync(CancellationToken ct = default) => Task.FromResult(new Catalog(
        CatalogSongs.ToArray(), [], [], [], [], [], new Dictionary<string, LyricLine[]>()));

    public Task<DiscoverChannel[]> GetDiscoverChannelsAsync(CancellationToken ct = default)
        => Task.FromResult(Array.Empty<DiscoverChannel>());
    public Task<DiscoverChannel[]> GetDiscoverChannelsAsync(int start, int count, int songsPerChannel, CancellationToken ct = default)
        => Task.FromResult(Array.Empty<DiscoverChannel>());

    public Task<string?> FetchCoverAsync(string cover, int pixels, CancellationToken ct = default) => Task.FromResult<string?>(null);

    public Task<Playlist[]> GetRecommendedPlaylistsAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<Playlist>());
    public Task<Playlist[]> GetUserPlaylistsAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<Playlist>());
    public Task<RankData> GetRanksAsync(CancellationToken ct = default) => Task.FromResult(new RankData([], []));
    public Task<RankData> GetRanksAsync(int start, int count, int pageSize, CancellationToken ct = default) => Task.FromResult(new RankData([], []));
    public Task<HistoryEntry[]> GetPlayHistoryAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<HistoryEntry>());
    public Task<string[]> GetLikedSongIdsAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<string>());

    public Task<DailyRecommend> GetDailyRecommendAsync(CancellationToken ct = default)
        => Task.FromResult(new DailyRecommend("date", "title", DailySongs.ToArray()));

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
        if (_urlGate is not { } gate) return new PlayUrlResult("http://fake/audio", quality);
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
