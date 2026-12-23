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
        string TrackId, int Track, string ActualQuality, string Url, double Duration, double SourceOffset);

    private sealed record PendingQualitySwitch(
        ActiveSource? PreviousSource,
        int Track,
        string TrackId,
        string PreviousQuality,
        string RequestedQuality);

    private ActiveSource? _activeSource;
    private PendingQualitySwitch? _pendingQualitySwitch;

    
    public void Update()
    {
        CheckInTick();
        _clock.Tick();
        var player = Player;
        if (!ReferenceEquals(player, PlayerState.Empty) && Content == LoadState.Ready)
            EnsurePageData(player);

        if (_pendingQualitySwitch is { } pending)
        {
            if (_clock.IsLive) _pendingQualitySwitch = null;
            else if (_clock.Failed) RecoverFailedSwitch(player, pending, null);
        }

        if (_clock.Failed)
        {
            Notice = _clock.Error ?? "播放失败";
            _clock.Freeze(_clock.Position);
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
        if ((uint)track >= (uint)player.SongCount) return;
        _unplayable = 0;
        int[] single = [track];
        int first = player.PlayFrom(single, 0);
        if (first >= 0) StartTrack(first);
    }

    
    public void SetQuality(string quality)
    {
        var player = Player;
        string tier = QualityTier.Normalize(quality);
        if (!IsSignedIn)
        {
            if (tier != QualityTier.Standard) Notice = "登录后可切换音质";
            return;
        }
        if (Quality == tier) return;

        string previousQuality = _pendingQualitySwitch?.PreviousQuality ?? _prefs.Quality;
        ActiveSource? previousSource = _pendingQualitySwitch?.PreviousSource ?? _activeSource;
        CommitQuality(tier);
        if (player.Playing < 0 || (!_clock.IsLive && !_clock.IsPreparing))
        {
            AbandonPendingQualitySwitch();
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
        var pending = new PendingQualitySwitch(previousSource, track, song.Id, previousQuality, tier);
        _pendingQualitySwitch = pending;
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
                    if (!IsCurrent(player, request, _qualityRequest)) return;
                    if (!ReferenceEquals(_pendingQualitySwitch, pending)) return;
                    if (player.Playing != track || !string.Equals(player.Current.Id, song.Id, StringComparison.Ordinal)) return;
                    if (result is not { Url.Length: > 0 } resolved)
                    {
                        RecoverFailedSwitch(player, pending,
                            $"「{song.Title}」无法切换到{QualityTier.Label(tier)}");
                        return;
                    }
                    string actualQuality = SourceQuality(resolved, tier);
                    if (!string.Equals(actualQuality, tier, StringComparison.Ordinal))
                        Notice = $"「{song.Title}」暂无{QualityTier.Label(tier)}音质，已使用{QualityTier.Label(actualQuality)}";
                    ApplyQualitySource(player, track, song, resolved, tier);
                });
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (!IsCurrent(player, request, _qualityRequest)) return;
                    if (!ReferenceEquals(_pendingQualitySwitch, pending)) return;
                    if (player.Playing != track || !string.Equals(player.Current.Id, song.Id, StringComparison.Ordinal)) return;
                    RecoverFailedSwitch(player, pending, Describe(ex));
                });
            }
        });
    }

    private void CommitQuality(string tier)
    {
        _prefs = _prefs with { Quality = tier };
        _localDirty = true;
    }

    private void AbandonPendingQualitySwitch()
    {
        if (_pendingQualitySwitch is null) return;
        _pendingQualitySwitch = null;
        _qualityCancel?.Cancel();
        _qualityCancel = null;
        ++_qualityRequest;
    }

    private void ApplyQualitySource(PlayerState player, int track, Song song, PlayUrlResult resolved,
        string requestedQuality)
    {
        _unplayable = 0;
        _qualityCancel?.Cancel();
        _qualityCancel = null;
        ++_qualityRequest;

        bool needLyrics = !player.HasLyrics(track);
        int request = ++_trackRequest;
        var cancel = ReplaceCancel(ref _trackCancel);
        var token = cancel.Token;

        ApplySource(song, track, requestedQuality, resolved);
        _localDirty = true;

        if (needLyrics && IsCurrent(player, request, _trackRequest))
            FetchLyrics(player, song, track, request, token);
    }

    private static string SourceQuality(PlayUrlResult resolved, string requestedQuality)
        => QualityTier.IsKnown(resolved.ActualQuality)
            ? QualityTier.Normalize(resolved.ActualQuality)
            : QualityTier.Normalize(requestedQuality);

    private void ApplySource(Song song, int track, string requestedQuality, PlayUrlResult resolved)
        => ApplySource(new ActiveSource(
            song.Id, track, SourceQuality(resolved, requestedQuality),
            resolved.Url, song.Duration, resolved.SourceOffsetSeconds));

    private void ApplySource(ActiveSource source)
    {
        _activeSource = source;
        _clock.Attach(source.Url, source.Duration, source.SourceOffset);
    }

    private void RecoverFailedSwitch(PlayerState player, PendingQualitySwitch pending, string? forcedNotice)
    {
        if (ReferenceEquals(_pendingQualitySwitch, pending)) _pendingQualitySwitch = null;
        RevertQuality(pending.PreviousQuality, pending.RequestedQuality);
        if (!IsCurrent(player))
        {
            if (forcedNotice is not null) Notice = forcedNotice;
            return;
        }
        if (player.Playing != pending.Track || !string.Equals(player.Current.Id, pending.TrackId, StringComparison.Ordinal))
        {
            if (forcedNotice is not null) Notice = forcedNotice;
            return;
        }

        if (pending.PreviousSource is { } source
            && source.TrackId == pending.TrackId && source.Track == pending.Track)
        {
            ApplySource(source);
            Notice = forcedNotice ?? $"「{player.Current.Title}」{QualityTier.Label(pending.RequestedQuality)}加载失败，"
                + $"已恢复{QualityTier.Label(source.ActualQuality)}";
            return;
        }

        Notice = forcedNotice ?? $"「{player.Current.Title}」{QualityTier.Label(pending.RequestedQuality)}加载失败";
        if (player.Playing >= 0)
        {
            StartTrack(player.Playing, keepPosition: true, play: _clock.WantsPlaying, keepHistory: false);
            return;
        }
        _activeSource = null;
        _clock.Freeze(_clock.Position);
    }

    private void RevertQuality(string previousQuality, string attemptedQuality)
    {
        if (!string.Equals(_prefs.Quality, attemptedQuality, StringComparison.Ordinal)) return;
        _prefs = _prefs with { Quality = previousQuality };
        _localDirty = true;
    }

    
    public void PlayAll(ReadOnlySpan<int> tracks, string source = "")
    {
        var player = Player;
        _unplayable = 0;
        int first = player.PlayAll(tracks, source);
        if (first >= 0) StartTrack(first);
    }

    
    public void PlayFrom(ReadOnlySpan<int> tracks, int index, string source = "")
    {
        var player = Player;
        _unplayable = 0;
        int track = player.PlayFrom(tracks, index, source);
        if (track >= 0) StartTrack(track);
    }

    public void PlayTemporary(int track)
    {
        var player = Player;
        if ((uint)track >= (uint)player.SongCount) return;
        if (track == player.Playing) return;
        _unplayable = 0;
        int first = player.PlayTemporary(track);
        if (first >= 0) StartTrack(first);
    }

    public void TogglePlay()
    {
        var player = Player;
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
                
                _clock.Freeze(0f);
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
            _clock.Freeze(0f);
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
        if (player.Playing < 0) return;
        bool wasTemporary = player.IsTemporary;
        int track = player.TakeNext(manual);
        if (track < 0)
        {
            if (!manual) _clock.Freeze(player.Current.Duration);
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
        if (player.Playing < 0) return;
        _unplayable = 0;
        int track = player.TakePrev();
        if (track >= 0) StartTrack(track, recordHistory: false);
    }

    
    public void Seek(float seconds)
    {
        var player = Player;
        if (player.Playing < 0) return;
        float duration = player.Current.Duration;
        float target = duration > 0f ? Math.Clamp(seconds, 0f, duration) : MathF.Max(0f, seconds);
        _clock.Seek(target);
        _localDirty = true;
    }

    public void SeekBy(float delta)
    {
        if (Player is { } player) Seek(player.Position + delta);
    }

    private static string ManualQueueFullNotice =>
        $"手动播放队列已满（最多 {PlayerState.MaxManualQueue} 首）";

    public void PlayNext(int track)
    {
        var player = Player;
        if ((uint)track >= (uint)player.SongCount) return;
        if (track == player.Playing)
        {
            Notice = "这首歌正在播放";
            return;
        }
        var result = player.PlayNext(track);
        if (result == QueueAddResult.Full)
        {
            Notice = ManualQueueFullNotice;
            return;
        }
        if (result != QueueAddResult.Added) return;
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
        var result = player.Enqueue(track);
        if (result == QueueAddResult.Full)
        {
            Notice = ManualQueueFullNotice;
            return;
        }
        if (result != QueueAddResult.Added)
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
        bool full = false;
        for (int i = 0; i < tracks.Length; i++)
        {
            var result = player.Enqueue(tracks[i]);
            if (result == QueueAddResult.Added)
            {
                added++;
                continue;
            }
            if (result != QueueAddResult.Full) continue;
            full = true;
            break;
        }
        if (added == 0)
        {
            Notice = full ? ManualQueueFullNotice : "没有可添加的歌曲";
            return;
        }
        _localDirty = true;
        Notice = full
            ? $"已添加 {added} 首到播放队列，已达上限 {PlayerState.MaxManualQueue} 首"
            : $"已添加 {added} 首到播放队列";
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
        if (!IsSignedIn || player.FmLoading || player.FmLoaded) return;
        LoadPersonalFm(playWhenLoaded: false);
    }

    public void RefreshPersonalFm()
    {
        if (!IsSignedIn) return;
        LoadPersonalFm(playWhenLoaded: false);
    }

    public void SetPersonalFmMode(int mode, bool playWhenLoaded = false)
    {
        var player = Player;
        if (!IsSignedIn) return;
        mode = Math.Clamp(mode, 0, 2);
        if (player.FmMode == mode && player.FmLoaded && !player.FmLoading) return;
        player.FmMode = mode;
        LoadPersonalFm(playWhenLoaded);
    }

    public void PlayPersonalFm()
    {
        var player = Player;
        if (!IsSignedIn) return;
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
        if (!IsSignedIn || player.Playing < 0) return;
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
                    if (!IsCurrent(player, request, _fmRequest)) return;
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
                    if (!IsCurrent(player, request, _fmRequest)) return;
                    player.FmLoading = false;
                    Notice = Describe(ex);
                });
            }
        });
    }

    private void LoadPersonalFm(bool playWhenLoaded)
    {
        var player = Player;
        if (!IsSignedIn) return;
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
                if (!IsCurrent(player, request, _fmRequest)) return;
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
            if (!IsCurrent(player, request, _fmRequest)) return;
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

    public void SetPlayMode(PlayMode mode)
    {
        if (Player is not { } player || !Enum.IsDefined(mode) || player.Mode == mode) return;
        player.SetMode(mode);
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
                    if (!IsCurrent(player, generation)) return;
                    int at = player.IndexOf(song.Id);
                    if (at >= 0) player.SetLiked(at, confirmed);
                    _localDirty = true;
                });
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (!IsCurrent(player, generation)) return;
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
        if (_prefs.SidebarCollapsed == collapsed) return;
        _prefs = _prefs with { SidebarCollapsed = collapsed };
        _localDirty = true;
    }

    
    public void SetLyricsPanel(bool open)
    {
        if (_prefs.LyricsPanel == open) return;
        _prefs = _prefs with { LyricsPanel = open };
        _localDirty = true;
    }

    
    public void SetLyricsTranslation(bool on)
    {
        if (_prefs.LyricsTranslation == on) return;
        _prefs = _prefs with { LyricsTranslation = on };
        _localDirty = true;
    }

    public void SetDesktopLyrics(bool on)
    {
        if (_prefs.DesktopLyrics == on) return;
        _prefs = _prefs with { DesktopLyrics = on };
        _localDirty = true;
    }

    public void SetTrayLyrics(bool on)
    {
        if (_prefs.TrayLyrics == on) return;
        _prefs = _prefs with { TrayLyrics = on };
        _localDirty = true;
    }

    
    public void SetDesktopLyricsLocked(bool locked)
    {
        if (_prefs.DesktopLyricsLocked == locked) return;
        _prefs = _prefs with { DesktopLyricsLocked = locked };
        _localDirty = true;
    }

    public void SetDesktopLyricsPosition(int x, int y)
    {
        if (_prefs.DesktopLyricsX == x && _prefs.DesktopLyricsY == y) return;
        _prefs = _prefs with { DesktopLyricsX = x, DesktopLyricsY = y };
        _localDirty = true;
    }

    public void SetDesktopLyricsFontSize(float size)
    {
        size = DesktopLyricsFont.Normalize(size);
        if (MathF.Abs(_prefs.DesktopLyricsFontSize - size) < 0.01f) return;
        _prefs = _prefs with { DesktopLyricsFontSize = size };
        _localDirty = true;
    }

    public void SetDesktopLyricsTranslation(bool on)
    {
        if (_prefs.DesktopLyricsTranslation == on) return;
        _prefs = _prefs with { DesktopLyricsTranslation = on };
        _localDirty = true;
    }

    public void SetMiniAlwaysOnTop(bool on)
    {
        if (_prefs.MiniAlwaysOnTop == on) return;
        _prefs = _prefs with { MiniAlwaysOnTop = on };
        _localDirty = true;
    }

    public void SetMiniLyricsVisible(bool visible)
    {
        if (_prefs.MiniLyricsVisible == visible) return;
        _prefs = _prefs with { MiniLyricsVisible = visible };
        _localDirty = true;
    }

    public void SetMiniPosition(int x, int y)
    {
        if (_prefs.MiniX == x && _prefs.MiniY == y) return;
        _prefs = _prefs with { MiniX = x, MiniY = y };
        _localDirty = true;
    }

    
    public void SetTheme(string? themeId)
    {
        themeId = string.IsNullOrWhiteSpace(themeId) ? null : themeId;
        if (_prefs.ThemeId == themeId) return;
        _prefs = _prefs with { ThemeId = themeId };
        _localDirty = true;
    }

    public void SetCheckUpdates(bool on)
    {
        if (_prefs.CheckUpdates == on) return;
        _prefs = _prefs with { CheckUpdates = on };
        _localDirty = true;
    }

    // 0 表示不限制，其余为帧率上限档位（Hz）
    public static readonly int[] FrameRateOptions = [0, 30, 60, 90, 120, 144];

    public static int NormalizeFrameRateLimit(int hz)
    {
        if (hz <= 0) return 0;
        int best = 0, bestDelta = int.MaxValue;
        for (int i = 1; i < FrameRateOptions.Length; i++)
        {
            int option = FrameRateOptions[i];
            int delta = Math.Abs(option - hz);
            if (delta < bestDelta)
            {
                bestDelta = delta;
                best = option;
            }
        }
        return best;
    }

    public void SetFrameRateLimit(int hz)
    {
        hz = NormalizeFrameRateLimit(hz);
        if (_prefs.FrameRateLimit == hz) return;
        _prefs = _prefs with { FrameRateLimit = hz };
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
        if (!force && !_localDirty) return;
        var player = Player;
        _localDirty = false;
        _lastLocalSave = Environment.TickCount64;
        bool hasTrack = player.Playing >= 0;
        _local.Save(_prefs with
        {
            History = player.HistoryEntries,
            LikedIds = player.LikedIds,
            Mode = player.Mode,
            Volume = player.Volume,
            FavoritePlaylists = player.FavoriteIds,
            FavoriteAlbums = player.FavoriteAlbumIds,
            SearchHistory = _searchHistory,
            PlaylistSort = player.PlaylistSort,
            Playback = player.ExportPlaybackSnapshot(hasTrack ? player.Position : 0f),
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
        if ((uint)track >= (uint)player.SongCount) return;

        float position = keepPosition ? _clock.Position : 0f;
        player.SetPlaying(track, recordHistory);
        _clock.Begin(position, play);
        _activeSource = null;
        _pendingQualitySwitch = null;
        _localDirty = true;

        int request = ++_trackRequest;
        var cancel = ReplaceCancel(ref _trackCancel);
        var token = cancel.Token;
        ++_qualityRequest;
        _qualityCancel?.Cancel();
        _qualityCancel = null;

        var song = player[track];
        string quality = Quality;
        bool needLyrics = !player.HasLyrics(track);

        void ApplyUrl(PlayUrlResult resolved)
        {
            if (!IsCurrent(player, request, _trackRequest)) return;
            _unplayable = 0;
            ApplySource(song, track, quality, resolved);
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
            if (needLyrics && IsCurrent(player, request, _trackRequest))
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
                    if (!IsCurrent(player, request, _trackRequest)) return;
                    if (result is not { Url.Length: > 0 } resolved)
                    {
                        _clock.Freeze(_clock.Position);
                        Notice = $"「{song.Title}」暂时无法播放"
                            + (allowSkip && SkipUnplayable() ? "，已跳到下一首" : "");
                        return;
                    }
                    ApplyUrl(resolved);
                });
                
                if (result is { Url.Length: > 0 } && needLyrics && IsCurrent(player, request, _trackRequest))
                    FetchLyrics(player, song, track, request, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (!IsCurrent(player, request, _trackRequest)) return;
                    _clock.Freeze(_clock.Position);
                    Notice = Describe(ex) + (allowSkip && SkipUnplayable() ? "，已跳到下一首" : "");
                });
            }
        });
    }

    
    
    private bool SkipUnplayable()
    {
        var player = Player;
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
                    if (IsCurrent(player, request, _trackRequest)) player.SetLyrics(track, lines);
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
