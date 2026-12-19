using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SpicaKg.Backend;
using SpicaKg.Playback;

namespace SpicaKg.App;

public sealed partial class AppStore
{
    private sealed record ActiveSource(
        string TrackId, int Track, string Quality, string Url, double Duration, double SourceOffset);

    private sealed record PendingSourceSwap(
        ActiveSource? Previous, ActiveSource Target, string PreviousQuality);

    private ActiveSource? _activeSource;
    private PendingSourceSwap? _pendingSourceSwap;

    
    public void Update()
    {
        CheckInTick();
        _clock.Tick();
        var player = Player;
        if (player is null) return;
        if (!ReferenceEquals(player, PlayerState.Empty) && Content == LoadState.Ready)
        {
            EnsurePageData(player);
            if (player.Page == Page.Discover && !_discoverRestStarted
                && _channelsState == LoadState.Ready
                && _recommendedPlaylistsState == LoadState.Ready
                && _ranksState == LoadState.Ready)
                StartDiscoverRest(player, _generation);
        }

        if (_pendingSourceSwap is { } swap)
        {
            if (_clock.IsLive)
            {
                _pendingSourceSwap = null;
            }
            else if (_clock.Failed)
            {
                _pendingSourceSwap = null;
                RecoverFailedSwitch(player, swap.Target.Track, swap.Target.TrackId,
                    swap.PreviousQuality, swap.Target.Quality, swap.Previous, null);
            }
        }

        if (_clock.Failed)
        {
            Notice = _clock.Error ?? "播放失败";
            _clock.Hold(_clock.Position);
        }
        else if (_clock.Ended)
        {
            GoNext(manual: false);
        }

        if (_localDirty && Environment.TickCount64 - _lastLocalSave > 1000) Flush();

        
        if (!_historyUploadSent && _historyUploadTrack >= 0
            && player.Playing == _historyUploadTrack && IsSignedIn)
        {
            var song = player[_historyUploadTrack];
            if (song.Source.Length > 0)
            {
                float threshold = MathF.Min(15f, MathF.Max(3f, song.Duration * 0.25f));
                if (player.Position >= threshold)
                {
                    _historyUploadSent = true;
                    var at = DateTimeOffset.Now;
                    RunDetached("report played", async () =>
                    {
                        try
                        {
                            await _backend.ReportPlayedAsync(song, at).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine($"[Store] cloud history report failed: {ex.Message}");
                        }
                    });
                }
            }
        }
    }

    public void Play(int track)
    {
        var player = Player;
        if (player is null || (uint)track >= (uint)player.SongCount) return;
        _unplayable = 0;
        int[] single = [track];
        int first = player.PlayFrom(single, 0);
        if (first >= 0) StartTrack(first);
    }

    
    private string EffectiveQuality => IsSignedIn ? _preferredQuality : QualityTier.Standard;

    private void SyncPlayerQuality(PlayerState player)
    {
        player.Quality = EffectiveQuality;
        _stableQuality = player.Quality;
    }

    public void SetQuality(string quality)
    {
        var player = Player;
        if (player is null) return;
        string tier = QualityTier.Normalize(quality);
        if (!IsSignedIn)
        {
            if (tier != QualityTier.Standard) Notice = "登录后可切换音质";
            return;
        }
        if (player.Quality == tier) return;

        string previous = _stableQuality;
        CommitQuality(player, tier);
        if (player.Playing < 0)
        {
            _stableQuality = tier;
            return;
        }
        if (!_clock.IsLive && !_clock.IsPreparing)
        {
            _stableQuality = tier;
            return;
        }

        if (_clock.IsPreparing && !_clock.HasSource && _activeSource is null)
        {
            ++_trackRequest;
            _trackCancel?.Cancel();
            _trackCancel = null;
        }
        _clock.Begin(_clock.Position, _clock.IsPlaying);

        int track = player.Playing;
        var song = player[track];
        int request = ++_qualityRequest;
        var cancel = ReplaceCancel(ref _qualityCancel);
        var token = cancel.Token;

        RunDetached("switch quality", async () =>
        {
            try
            {
                var result = await _backend.GetPlayUrlAsync(song, tier, token).ConfigureAwait(false);
                Post(() =>
                {
                    if (request != _qualityRequest || !ReferenceEquals(player, Player)) return;
                    if (player.Playing != track || !string.Equals(player.Current.Id, song.Id, StringComparison.Ordinal)) return;
                    if (result is not { Url.Length: > 0 } resolved)
                    {
                        RecoverFailedSwitch(player, track, song.Id, previous, tier, _activeSource,
                            $"「{song.Title}」无法切换到{QualityTier.Label(tier)}");
                        return;
                    }
                    if (!string.Equals(resolved.ActualQuality, tier, StringComparison.OrdinalIgnoreCase))
                    {
                        string actualLabel = QualityTier.IsKnown(resolved.ActualQuality)
                            ? QualityTier.Label(resolved.ActualQuality)
                            : QualityTier.Label(tier);
                        if (!string.Equals(actualLabel, QualityTier.Label(tier), StringComparison.Ordinal))
                            Notice = $"「{song.Title}」暂无{QualityTier.Label(tier)}音质，已使用{actualLabel}";
                    }
                    _stableQuality = tier;
                    ApplyQualitySource(player, track, song, resolved, tier, previous);
                });
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (request != _qualityRequest || !ReferenceEquals(player, Player)) return;
                    if (player.Playing != track || !string.Equals(player.Current.Id, song.Id, StringComparison.Ordinal)) return;
                    RecoverFailedSwitch(player, track, song.Id, previous, tier, _activeSource, Describe(ex));
                });
            }
        });
    }

    private void CommitQuality(PlayerState player, string tier)
    {
        _preferredQuality = tier;
        _prefs = _prefs with { Quality = tier };
        player.Quality = tier;
        _localDirty = true;
    }

    private void ApplyQualitySource(PlayerState player, int track, Song song, PlayUrlResult resolved,
        string tier, string previousQuality)
    {
        _unplayable = 0;
        _qualityCancel?.Cancel();
        _qualityCancel = null;
        ++_qualityRequest;

        bool needLyrics = !player.HasLyrics(track);
        int request = ++_trackRequest;
        var cancel = ReplaceCancel(ref _trackCancel);
        var token = cancel.Token;

        ApplySource(song, track, tier, resolved, qualitySwitch: true, previousQuality);
        _localDirty = true;

        if (needLyrics && request == _trackRequest && ReferenceEquals(player, Player))
            FetchLyrics(player, song, track, request, token);
    }

    private void ApplySource(Song song, int track, string quality, PlayUrlResult resolved,
        bool qualitySwitch, string previousQuality = "")
    {
        var source = new ActiveSource(
            song.Id, track, quality, resolved.Url, song.Duration, resolved.SourceOffsetSeconds);
        ApplySource(source, qualitySwitch, previousQuality);
    }

    private void ApplySource(ActiveSource source, bool qualitySwitch, string previousQuality = "")
    {
        var previousSource = qualitySwitch && _activeSource is { } active
            && active.TrackId == source.TrackId && active.Track == source.Track ? active : null;
        _activeSource = source;
        _pendingSourceSwap = qualitySwitch
            ? new PendingSourceSwap(previousSource, source, previousQuality)
            : null;
        _clock.Attach(source.Url, source.Duration, source.SourceOffset);
    }

    private void RecoverFailedSwitch(PlayerState player, int track, string trackId,
        string previousQuality, string attemptedQuality, ActiveSource? fallback, string? forcedNotice)
    {
        RevertQuality(player, previousQuality, attemptedQuality);
        if (!ReferenceEquals(player, Player))
        {
            if (forcedNotice is not null) Notice = forcedNotice;
            return;
        }
        if (player.Playing != track || !string.Equals(player.Current.Id, trackId, StringComparison.Ordinal))
        {
            if (forcedNotice is not null) Notice = forcedNotice;
            return;
        }

        _pendingSourceSwap = null;
        if (fallback is { } source && source.TrackId == trackId && source.Track == track)
        {
            ApplySource(source, qualitySwitch: false);
            Notice = forcedNotice ?? $"「{player.Current.Title}」{QualityTier.Label(attemptedQuality)}加载失败，"
                + $"已恢复{QualityTier.Label(source.Quality)}";
            return;
        }

        Notice = forcedNotice ?? $"「{player.Current.Title}」{QualityTier.Label(attemptedQuality)}加载失败";
        int currentTrack = player.Playing;
        if (currentTrack >= 0)
        {
            StartTrack(currentTrack, keepPosition: true, play: _clock.WantsPlaying, keepHistory: false);
            return;
        }
        _activeSource = null;
        _clock.Hold(_clock.Position);
    }

    private void RevertQuality(PlayerState player, string previous, string attempted)
    {
        if (player.Quality != attempted) return;
        _preferredQuality = previous;
        _prefs = _prefs with { Quality = previous };
        player.Quality = previous;
        _stableQuality = previous;
        _localDirty = true;
    }

    
    public void PlayAll(ReadOnlySpan<int> tracks, string source = "")
    {
        var player = Player;
        if (player is null) return;
        _unplayable = 0;
        int first = player.PlayAll(tracks, source);
        if (first >= 0) StartTrack(first);
    }

    
    public void PlayFrom(ReadOnlySpan<int> tracks, int index, string source = "")
    {
        var player = Player;
        if (player is null) return;
        _unplayable = 0;
        int track = player.PlayFrom(tracks, index, source);
        if (track >= 0) StartTrack(track);
    }

    public void PlayTemporary(int track)
    {
        var player = Player;
        if (player is null || (uint)track >= (uint)player.SongCount) return;
        if (track == player.Playing) return;
        _unplayable = 0;
        int first = player.PlayTemporary(track);
        if (first >= 0) StartTrack(first);
    }

    public void TogglePlay()
    {
        var player = Player;
        if (player is null) return;
        if (player.Playing < 0)
        {
            _unplayable = 0;
            if (player.QueueCount > 0)
            {
                int queued = player.TakeQueueAt(0);
                if (queued >= 0)
                {
                    StartTrack(queued);
                    return;
                }
            }
            if (player.Daily.Count > 0) PlayFrom(player.FullDailyTracks, 0, "每日推荐");
            return;
        }

        if (_clock.IsPreparing)
        {
            
            if (_clock.IsPlaying) _clock.Pause();
            else _clock.Play();
            _localDirty = true;
            return;
        }
        if (_clock.IsLive)
        {
            if (_clock.Ended)
            {
                
                _clock.Hold(0f);
                StartTrack(player.Playing, keepPosition: false, play: true);
            }
            else if (_clock.IsPlaying)
            {
                _clock.Pause();
            }
            else
            {
                _clock.Play();
            }
            _localDirty = true;
            return;
        }
        
        if (player.Current.Duration > 0 && _clock.Position >= player.Current.Duration - 0.5f)
            _clock.Hold(0f);
        StartTrack(player.Playing, keepPosition: _clock.Position > 0f, play: true);
        _localDirty = true;
    }

    public void Next()
    {
        _unplayable = 0;
        GoNext(manual: true);
    }

    private void GoNext(bool manual)
    {
        var player = Player;
        if (player is null || player.Playing < 0) return;
        bool wasTemporary = player.IsTemporary;
        int track = player.TakeNext(manual);
        if (track < 0)
        {
            if (!manual) _clock.Hold(player.Current.Duration);
            else Notice = player.QueueCleared ? "播放队列已清空" : "已经是最后一首";
            return;
        }
        
        if (track == player.Playing && _clock.IsLive && !wasTemporary)
        {
            _clock.Seek(0f);
            _clock.Play();
            _localDirty = true;
            return;
        }
        StartTrack(track);
    }

    public void Prev()
    {
        var player = Player;
        if (player is null || player.Playing < 0) return;
        _unplayable = 0;
        int track = player.TakePrev();
        if (track >= 0) StartTrack(track, recordHistory: false);
    }

    
    public void Seek(float seconds)
    {
        var player = Player;
        if (player is null || player.Playing < 0) return;
        float duration = player.Current.Duration;
        float target = duration > 0f ? Math.Clamp(seconds, 0f, duration) : MathF.Max(0f, seconds);
        _clock.Seek(target);
        _localDirty = true;
    }

    public void SeekBy(float delta)
    {
        if (Player is { } player) Seek(player.Position + delta);
    }

    public void PlayNext(int track)
    {
        var player = Player;
        if (player is null || (uint)track >= (uint)player.SongCount) return;
        if (track == player.Playing)
        {
            Notice = "这首歌正在播放";
            return;
        }
        player.PlayNext(track);
        _localDirty = true;
    }

    public void AddToQueue(int track)
    {
        if (Player is not { } player) return;
        if ((uint)track >= (uint)player.SongCount) return;
        if (track == player.Playing)
        {
            Notice = "这首歌正在播放";
            return;
        }
        if (!player.Enqueue(track))
        {
            Notice = "无法添加到播放队列";
            return;
        }
        _localDirty = true;
    }

    public void AddAllToQueue(ReadOnlySpan<int> tracks)
    {
        if (Player is not { } player) return;
        int added = 0;
        for (int i = 0; i < tracks.Length; i++)
            if (player.Enqueue(tracks[i])) added++;
        if (added == 0)
        {
            Notice = "没有可添加的歌曲";
            return;
        }
        _localDirty = true;
        Notice = $"已添加 {added} 首到播放队列";
    }

    public void ClearManualQueue()
    {
        if (Player is not { } player || player.ManualQueueCount == 0) return;
        player.ClearManualQueue();
        _localDirty = true;
    }

    public void RemoveQueueAt(int index)
    {
        if (Player is not { } player || !player.RemoveQueueAt(index)) return;
        _localDirty = true;
    }

    public void MoveQueue(int from, int to)
    {
        if (Player is not { } player || !player.MoveQueue(from, to)) return;
        _localDirty = true;
    }

    public void ClearQueue()
    {
        if (Player is not { } player || player.QueueCount == 0) return;
        player.ClearQueue();
        _localDirty = true;
    }

    public void PlayQueueAt(int index)
    {
        if (Player is not { } player) return;
        _unplayable = 0;
        int track = player.TakeQueueAt(index);
        if (track >= 0) StartTrack(track);
        _localDirty = true;
    }

    public void SetPlaylistSort(int sort)
    {
        if (Player is not { } player) return;
        if (player.PlaylistSort == Math.Clamp(sort, 0, 3)) return;
        player.SetPlaylistSort(sort);
        _localDirty = true;
    }

    public void EnsurePersonalFm()
    {
        var player = Player;
        if (player is null || !IsSignedIn || player.FmLoading || player.FmLoaded) return;
        LoadPersonalFm(playWhenLoaded: false);
    }

    public void RefreshPersonalFm()
    {
        if (Player is null || !IsSignedIn) return;
        LoadPersonalFm(playWhenLoaded: false);
    }

    public void SetPersonalFmMode(int mode, bool playWhenLoaded = false)
    {
        var player = Player;
        if (player is null || !IsSignedIn) return;
        mode = Math.Clamp(mode, 0, 2);
        if (player.FmMode == mode && player.FmLoaded && !player.FmLoading) return;
        player.FmMode = mode;
        LoadPersonalFm(playWhenLoaded);
    }

    public void PlayPersonalFm()
    {
        var player = Player;
        if (player is null || !IsSignedIn) return;
        if (player.FmSongs.Count > 0)
        {
            PlayAll(player.FmSongs.Tracks, "私人 FM");
            return;
        }
        if (!player.FmLoading) LoadPersonalFm(playWhenLoaded: true);
    }

    public void DislikePersonalFm()
    {
        var player = Player;
        if (player is null || !IsSignedIn || player.Playing < 0) return;
        int at = player.FmSongs.IndexOf(player.Playing);
        if (at < 0)
        {
            Notice = "当前没有在播放私人 FM 歌曲";
            return;
        }
        var current = player[player.Playing];
        var fallback = new List<Song>();
        for (int i = at + 1; i < player.FmSongs.Count; i++) fallback.Add(player[player.FmSongs[i]]);
        for (int i = 0; i < at; i++) fallback.Add(player[player.FmSongs[i]]);
        int remain = Math.Max(0, player.FmSongs.Count - at - 1);
        int mode = player.FmMode;
        int request = ++_fmRequest;
        var cancel = ReplaceCancel(ref _fmCancel);
        var token = cancel.Token;
        player.FmLoading = true;
        player.FmError = null;
        RunDetached("dislike fm", async () =>
        {
            try
            {
                var result = await _backend.GetPersonalFmAsync(
                    FmModeApi(mode), "garbage", current, 0, false, remain, token).ConfigureAwait(false);
                Post(() =>
                {
                    if (request != _fmRequest || !ReferenceEquals(player, Player)) return;
                    player.FmLoading = false;
                    var songs = new List<Song>();
                    foreach (var song in result.Songs)
                    {
                        if (LikeKeyOf(song) == LikeKeyOf(current)) continue;
                        if (songs.Exists(x => LikeKeyOf(x) == LikeKeyOf(song))) continue;
                        songs.Add(song);
                    }
                    if (songs.Count == 0) songs.AddRange(fallback);
                    player.SetFmSongs(songs.ToArray());
                    if (player.FmSongs.Count > 0) PlayAll(player.FmSongs.Tracks, "私人 FM");
                    else Notice = "暂时没有新的私人 FM 推荐";
                });
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (request != _fmRequest || !ReferenceEquals(player, Player)) return;
                    player.FmLoading = false;
                    Notice = Describe(ex);
                });
            }
        });
    }

    private void LoadPersonalFm(bool playWhenLoaded)
    {
        var player = Player;
        if (player is null || !IsSignedIn) return;
        int request = ++_fmRequest;
        int mode = player.FmMode;
        var cancel = ReplaceCancel(ref _fmCancel);
        player.FmLoading = true;
        player.FmError = null;
        player.FmLoaded = false;
        string apiMode = FmModeApi(mode);
        Run(async ct =>
        {
            var result = await _backend.GetPersonalFmAsync(apiMode, "play", null, 0, false, 0, ct).ConfigureAwait(false);
            return () =>
            {
                if (request != _fmRequest || !ReferenceEquals(player, Player)) return;
                player.FmLoading = false;
                player.FmError = null;
                player.FmMode = ParseFmMode(result.Mode, mode);
                player.SetFmSongs(result.Songs);
                foreach (var song in result.Songs)
                    if (song.Cover.Length > 0) RequestCover(song.Cover, CoverSlot.Small);
                if (playWhenLoaded && player.FmSongs.Count > 0) PlayAll(player.FmSongs.Tracks, "私人 FM");
            };
        }, ex =>
        {
            if (request != _fmRequest || !ReferenceEquals(player, Player)) return;
            player.FmLoading = false;
            player.FmLoaded = true;
            player.FmError = Describe(ex);
        }, cancel.Token);
    }

    private static string FmModeApi(int mode) => mode switch
    {
        1 => "small",
        2 => "peak",
        _ => "normal",
    };

    private static int ParseFmMode(string? mode, int fallback) => mode?.ToLowerInvariant() switch
    {
        "small" => 1,
        "peak" => 2,
        "normal" => 0,
        _ => fallback,
    };

    private static string LikeKeyOf(Song song) => song.Source.Length > 0 ? song.Source : song.Id;

    public void SetVolume(float volume)
    {
        var player = Player;
        if (player is null) return;
        player.Volume = Math.Clamp(volume, 0f, 1f);
        _audio.Volume = player.Volume;
        _localDirty = true;
    }

    public void CycleMode()
    {
        if (Player is not { } player) return;
        player.CycleMode();
        _localDirty = true;
    }

    
    
    public void ToggleLike(int track)
    {
        if (Player is not { } player || (uint)track >= (uint)player.SongCount) return;
        bool target = !player.IsLiked(track);
        player.SetLiked(track, target);
        _localDirty = true;
        if (player[track].Source.Length == 0 || !IsSignedIn) return;

        var song = player[track];
        int generation = _generation;
        RunDetached("toggle like", async () =>
        {
            try
            {
                bool confirmed = await _backend.SetLikedAsync(song, target).ConfigureAwait(false);
                if (confirmed == target) return;
                Post(() =>
                {
                    if (generation != _generation || !ReferenceEquals(player, Player)) return;
                    int at = player.IndexOf(song.Id);
                    if (at >= 0) player.SetLiked(at, confirmed);
                    _localDirty = true;
                });
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (generation != _generation || !ReferenceEquals(player, Player)) return;
                    int at = player.IndexOf(song.Id);
                    
                    if (at >= 0 && player.IsLiked(at) == target) player.SetLiked(at, !target);
                    _localDirty = true;
                    Notice = Describe(ex);
                });
            }
        });
    }

    public void SetSidebarCollapsed(bool collapsed)
    {
        if (SidebarCollapsed == collapsed) return;
        SidebarCollapsed = collapsed;
        _localDirty = true;
    }

    
    public void SetLyricsPanel(bool open)
    {
        if (LyricsPanel == open) return;
        LyricsPanel = open;
        _localDirty = true;
    }

    
    public void SetLyricsTranslation(bool on)
    {
        if (LyricsTranslation == on) return;
        LyricsTranslation = on;
        _localDirty = true;
    }

    public void SetDesktopLyrics(bool on)
    {
        if (DesktopLyrics == on) return;
        DesktopLyrics = on;
        _localDirty = true;
    }

    
    public void SetDesktopLyricsLocked(bool locked)
    {
        if (DesktopLyricsLocked == locked) return;
        DesktopLyricsLocked = locked;
        _localDirty = true;
    }

    public void SetDesktopLyricsPosition(int x, int y)
    {
        if (DesktopLyricsX == x && DesktopLyricsY == y) return;
        DesktopLyricsX = x;
        DesktopLyricsY = y;
        _localDirty = true;
    }

    public void SetDesktopLyricsFontSize(float size)
    {
        size = DesktopLyricsFont.Normalize(size);
        if (MathF.Abs(DesktopLyricsFontSize - size) < 0.01f) return;
        DesktopLyricsFontSize = size;
        _localDirty = true;
    }

    public void SetDesktopLyricsTranslation(bool on)
    {
        if (DesktopLyricsTranslation == on) return;
        DesktopLyricsTranslation = on;
        _localDirty = true;
    }

    
    public void SetThemeLight(bool light)
    {
        if (ThemeLight == light) return;
        ThemeLight = light;
        _localDirty = true;
    }

    
    public string? TakeNotice()
    {
        string? notice = Notice;
        Notice = null;
        return notice;
    }

    
    
    public void Flush(bool force = false)
    {
        var player = Player;
        if (player is null || (!force && !_localDirty)) return;
        _localDirty = false;
        _lastLocalSave = Environment.TickCount64;
        bool playing = player.Playing >= 0;
        _local.Save(new LocalState(player.HistoryEntries, player.LikedIds, player.Mode, player.Volume)
        {
            FavoritePlaylists = player.FavoriteIds,
            FavoriteAlbums = player.FavoriteAlbumIds,
            SearchHistory = _searchHistory,
            SidebarCollapsed = SidebarCollapsed,
            LyricsPanel = LyricsPanel,
            LyricsTranslation = LyricsTranslation,
            DesktopLyrics = DesktopLyrics,
            DesktopLyricsLocked = DesktopLyricsLocked,
            DesktopLyricsX = DesktopLyricsX,
            DesktopLyricsY = DesktopLyricsY,
            DesktopLyricsFontSize = DesktopLyricsFontSize,
            DesktopLyricsTranslation = DesktopLyricsTranslation,
            ThemeLight = ThemeLight,
            Quality = _preferredQuality,
            PlaylistSort = player.PlaylistSort,
            Playback = player.ExportPlaybackSnapshot(playing ? player.Position : 0f),
            CheckInDay = _checkInDay,
            CheckInUserId = _checkInUserId,
            CheckInResult = _checkInResult,
        });
        if (force) _local.Flush();
    }

    private void StartTrack(int track, bool keepPosition = false, bool play = true, bool keepHistory = false,
        bool recordHistory = true, bool allowSkip = true, string? prefetchedUrl = null)
    {
        var player = Player;
        if (player is null || (uint)track >= (uint)player.SongCount) return;

        float position = keepPosition ? _clock.Position : 0f;
        _stableQuality = player.Quality;
        player.SetPlaying(track, recordHistory);
        _clock.Begin(position, play);
        _activeSource = null;
        _pendingSourceSwap = null;
        _localDirty = true;

        int request = ++_trackRequest;
        var cancel = ReplaceCancel(ref _trackCancel);
        var token = cancel.Token;
        ++_qualityRequest;
        _qualityCancel?.Cancel();
        _qualityCancel = null;

        var song = player[track];
        string quality = player.Quality;
        bool needLyrics = !player.HasLyrics(track);

        void ApplyUrl(PlayUrlResult resolved)
        {
            if (request != _trackRequest || !ReferenceEquals(player, Player)) return;
            _unplayable = 0;
            ApplySource(song, track, quality, resolved, qualitySwitch: false);
            if (!keepHistory)
            {
                player.AddHistory(song, DateTimeOffset.Now);
                _historyUploadTrack = track;
                _historyUploadSent = false;
            }
            _localDirty = true;
            RequestCover(song.Cover, CoverSlot.Large);
        }

        if (prefetchedUrl is { Length: > 0 } readyUrl)
        {
            ApplyUrl(new PlayUrlResult(readyUrl, quality));
            if (needLyrics && request == _trackRequest && ReferenceEquals(player, Player))
                FetchLyrics(player, song, track, request, token);
            return;
        }

        RunDetached("start track", async () =>
        {
            try
            {
                var result = await _backend.GetPlayUrlAsync(song, quality, token).ConfigureAwait(false);
                Post(() =>
                {
                    if (request != _trackRequest || !ReferenceEquals(player, Player)) return;
                    if (result is not { Url.Length: > 0 } resolved)
                    {
                        _clock.CancelPrepare();
                        Notice = $"「{song.Title}」暂时无法播放"
                            + (allowSkip && SkipUnplayable() ? "，已跳到下一首" : "");
                        return;
                    }
                    ApplyUrl(resolved);
                });
                
                if (result is { Url.Length: > 0 } && needLyrics && request == _trackRequest && ReferenceEquals(player, Player))
                    FetchLyrics(player, song, track, request, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (request != _trackRequest || !ReferenceEquals(player, Player)) return;
                    _clock.CancelPrepare();
                    Notice = Describe(ex) + (allowSkip && SkipUnplayable() ? "，已跳到下一首" : "");
                });
            }
        });
    }

    
    
    private bool SkipUnplayable()
    {
        var player = Player;
        if (player is null) return false;
        if (player.Playing >= 0) player.DropUnplayable(player.Playing);
        if (++_unplayable >= 4) return false;
        int track = player.TakeNext(manual: true, useForward: false);
        if (track < 0 || track == player.Playing) return false;
        StartTrack(track, recordHistory: false);
        return true;
    }

    private void FetchLyrics(PlayerState player, Song song, int track, int request, CancellationToken ct)
    {
        RunDetached("lyrics", async () =>
        {
            try
            {
                var lines = await _backend.GetLyricsAsync(song, ct).ConfigureAwait(false);
                if (lines.Length == 0) return;
                Post(() =>
                {
                    if (request == _trackRequest && ReferenceEquals(player, Player)) player.SetLyrics(track, lines);
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Store] lyrics failed: {ex.Message}");
            }
        });
    }

}
