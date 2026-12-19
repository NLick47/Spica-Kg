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
    
    
    private void LoadContent(Task? after = null)
    {
        int generation = ++_generation;
        CancelRequests();
        var contentCancel = ReplaceCancel(ref _contentCancel);
        _playlistCoverRequests.Clear();
        _playlistCoverFailures.Clear();
        _coverFailureUntil.Clear();
        _mineState = LoadState.Idle;
        _recommendedPlaylistsState = LoadState.Idle;
        _channelsState = LoadState.Idle;
        _ranksState = LoadState.Idle;
        _historyState = LoadState.Idle;
        _discoverRestStarted = false;
        Content = LoadState.Loading;
        ContentError = null;
        _clock.Hold(_clock.Position);
        _historyUploadTrack = -1;
        _historyUploadSent = false;
        
        ++_trackRequest;
        Run(async ct =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            var loadCt = timeout.Token;
            if (after is not null) await after.WaitAsync(loadCt).ConfigureAwait(false);
            var daily = await _backend.GetDailyRecommendAsync(loadCt).ConfigureAwait(false);
            return () =>
            {
                if (generation != _generation) return;
                var catalog = new Catalog([], [], [], [], [], [], new Dictionary<string, LyricLine[]>());
                Player = new PlayerState(catalog, daily, _prefs, [], _clock);
                _trackCancel?.Cancel();
                _trackCancel = null;
                ++_trackRequest;
                _qualityCancel?.Cancel();
                _qualityCancel = null;
                ++_qualityRequest;
                _activeSource = null;
                _pendingSourceSwap = null;
                _historyUploadTrack = -1;
                _historyUploadSent = false;
                _clock.Hold(Player.RestoredPosition);
                SyncPlayerQuality(Player);
                _audio.Volume = Player.Volume;
                Content = LoadState.Ready;
                
                if (Player.Playing >= 0 && !Player.HasLyrics(Player.Playing))
                {
                    var trackCancel = ReplaceCancel(ref _trackCancel);
                    FetchLyrics(Player, Player.Current, Player.Playing, _trackRequest, trackCancel.Token);
                }
                StartAccountBasics(Player, generation, contentCancel.Token);
            };
        }, ex =>
        {
            if (generation != _generation) return;
            Content = LoadState.Failed;
            ContentError = Describe(ex);
            
            if (Player is not null && !ReferenceEquals(Player, PlayerState.Empty)) Notice = ContentError;
        }, contentCancel.Token);
    }

    
    
    private void StartAccountBasics(PlayerState player, int generation, CancellationToken ct)
    {
        _mineState = LoadState.Loading;
        Interlocked.Increment(ref _pendingRequests);
        RunDetached("account basics", async () =>
        {
            try
            {
                Playlist[] mine = [];
                try
                {
                    mine = await _backend.GetUserPlaylistsAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[Store] user playlists failed: {ex.Message}");
                }
                Post(() =>
                {
                    if (generation != _generation || !ReferenceEquals(player, Player)) return;
                    player.SetUserPlaylists(mine);
                    _mineState = LoadState.Ready;
                });

                string[] liked = [];
                try
                {
                    liked = await _backend.GetLikedSongIdsAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[Store] liked songs failed: {ex.Message}");
                }
                Post(() =>
                {
                    if (generation != _generation || !ReferenceEquals(player, Player)) return;
                    player.SetLikedSongIds(liked);
                });
            }
            finally
            {
                Interlocked.Decrement(ref _pendingRequests);
                NotifyWake();
            }
        });
    }

    private static bool Pending(LoadState state) => state is LoadState.Idle or LoadState.Loading;

    
    public bool ShowPageSkeleton(Page page)
    {
        var player = Player;
        if (player is null || ReferenceEquals(player, PlayerState.Empty))
            return Content is LoadState.Idle or LoadState.Loading;
        if (Content != LoadState.Ready) return false;
        return page switch
        {
            Page.Discover => Pending(_channelsState) || Pending(_recommendedPlaylistsState) || Pending(_ranksState),
            Page.RecommendedPlaylists => Pending(_recommendedPlaylistsState),
            Page.Playlists => Pending(_recommendedPlaylistsState) || Pending(_mineState),
            Page.History => Pending(_historyState),
            _ => false,
        };
    }

    
    
    private void EnsurePageData(PlayerState player)
    {
        switch (player.Page)
        {
            case Page.Discover:
                EnsureChannels(player);
                EnsureRecommendedPlaylists(player);
                EnsureRanks(player);
                break;
            case Page.RecommendedPlaylists:
                EnsureRecommendedPlaylists(player);
                break;
            case Page.Playlists:
                EnsureRecommendedPlaylists(player);
                break;
            case Page.History:
                EnsureCloudHistory(player);
                break;
        }
    }

    
    private const int DiscoverFirstChannels = 4;
    private const int DiscoverChannelSongs = 8;
    private const int DiscoverFirstRanks = 3;
    private const int DiscoverRankSongs = 6;

    private void EnsureChannels(PlayerState player)
    {
        if (_channelsState != LoadState.Idle) return;
        _channelsState = LoadState.Loading;
        int generation = _generation;
        var token = _contentCancel?.Token ?? default;
        Run(async ct =>
        {
            var channels = await _backend.GetDiscoverChannelsAsync(0, DiscoverFirstChannels, DiscoverChannelSongs, ct)
                .ConfigureAwait(false);
            return () =>
            {
                if (generation != _generation || !ReferenceEquals(player, Player)) return;
                player.SetChannels(channels);
                _channelsState = LoadState.Ready;
                RequestChannelCovers(channels);
            };
        }, ex => FailBackground(generation, player, ex, () => _channelsState = LoadState.Failed), token);
    }

    
    private void RequestChannelCovers(DiscoverChannel[] channels)
    {
        for (int i = 0; i < channels.Length; i++)
        {
            var songs = channels[i].Songs;
            if (songs.Length > 0 && songs[0].Cover.Length > 0)
                RequestCover(songs[0].Cover, CoverSlot.Large);
        }
    }

    
    private void StartDiscoverRest(PlayerState player, int generation)
    {
        _discoverRestStarted = true;
        Interlocked.Increment(ref _pendingRequests);
        var ct = _contentCancel?.Token ?? default;
        RunDetached("discover rest", async () =>
        {
            try
            {
                DiscoverChannel[] moreChannels = [];
                try
                {
                    moreChannels = await _backend
                        .GetDiscoverChannelsAsync(DiscoverFirstChannels, 0, DiscoverChannelSongs, ct)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[Store] remaining channels failed: {ex.Message}");
                }
                if (moreChannels.Length > 0)
                {
                    Post(() =>
                    {
                        if (generation != _generation || !ReferenceEquals(player, Player)) return;
                        player.AppendChannels(moreChannels);
                        RequestChannelCovers(moreChannels);
                    });
                }

                RankData moreRanks = new([], []);
                try
                {
                    moreRanks = await _backend.GetRanksAsync(DiscoverFirstRanks, 0, DiscoverRankSongs, ct)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[Store] remaining ranks failed: {ex.Message}");
                }
                if (moreRanks.Ranks.Length > 0)
                {
                    Post(() =>
                    {
                        if (generation != _generation || !ReferenceEquals(player, Player)) return;
                        player.AppendRanks(moreRanks);
                    });
                }
            }
            finally
            {
                Interlocked.Decrement(ref _pendingRequests);
                NotifyWake();
            }
        });
    }

    private void EnsureRecommendedPlaylists(PlayerState player)
    {
        if (_recommendedPlaylistsState != LoadState.Idle) return;
        _recommendedPlaylistsState = LoadState.Loading;
        int generation = _generation;
        var token = _contentCancel?.Token ?? default;
        Run(async ct =>
        {
            var playlists = await _backend.GetRecommendedPlaylistsAsync(ct).ConfigureAwait(false);
            return () =>
            {
                if (generation != _generation || !ReferenceEquals(player, Player)) return;
                player.SetRecommendedPlaylists(playlists);
                _recommendedPlaylistsState = LoadState.Ready;
            };
        }, ex => FailBackground(generation, player, ex, () => _recommendedPlaylistsState = LoadState.Failed), token);
    }

    private void EnsureRanks(PlayerState player)
    {
        if (_ranksState != LoadState.Idle) return;
        _ranksState = LoadState.Loading;
        int generation = _generation;
        var token = _contentCancel?.Token ?? default;
        Run(async ct =>
        {
            var ranks = await _backend.GetRanksAsync(0, DiscoverFirstRanks, DiscoverRankSongs, ct).ConfigureAwait(false);
            return () =>
            {
                if (generation != _generation || !ReferenceEquals(player, Player)) return;
                player.SetRanks(ranks);
                _ranksState = LoadState.Ready;
            };
        }, ex => FailBackground(generation, player, ex, () => _ranksState = LoadState.Failed), token);
    }

    private void EnsureCloudHistory(PlayerState player)
    {
        if (_historyState != LoadState.Idle) return;
        _historyState = LoadState.Loading;
        int generation = _generation;
        var token = _contentCancel?.Token ?? default;
        Run(async ct =>
        {
            var history = await _backend.GetPlayHistoryAsync(ct).ConfigureAwait(false);
            return () =>
            {
                if (generation != _generation || !ReferenceEquals(player, Player)) return;
                player.SetCloudHistory(history);
                _historyState = LoadState.Ready;
            };
        }, ex => FailBackground(generation, player, ex, () => _historyState = LoadState.Failed), token);
    }

    private void FailBackground(int generation, PlayerState player, Exception ex, Action? markFailed = null)
    {
        if (generation != _generation || !ReferenceEquals(player, Player)) return;
        markFailed?.Invoke();
        Notice = Describe(ex);
    }

    

    
    
    public void RequestPlaylistCover(Playlist playlist)
    {
        var player = Player;
        if (player is null || playlist.Id.Length == 0 || playlist.Covers.Length > 0) return;
        long now = Environment.TickCount64;
        if (_playlistCoverFailures.TryGetValue(playlist.Id, out long retryAt))
        {
            if (now < retryAt) return;
            _playlistCoverFailures.Remove(playlist.Id);
        }
        if (!_playlistCoverRequests.Add(playlist.Id)) return;
        int generation = _generation;
        Interlocked.Increment(ref _pendingRequests);
        RunDetached("playlist cover", async () =>
        {
            string? cover = null;
            try
            {
                cover = await _backend.GetPlaylistCoverAsync(playlist).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Store] playlist cover failed: {ex.Message}");
            }
            finally
            {
                Post(() => CompletePlaylistCoverRequest(player, generation, playlist.Id, cover));
                Interlocked.Decrement(ref _pendingRequests);
                NotifyWake();
            }
        });
    }

    private void CompletePlaylistCoverRequest(PlayerState player, int generation, string id, string? cover)
    {
        if (generation != _generation) return;
        _playlistCoverRequests.Remove(id);
        if (!ReferenceEquals(player, Player)) return;
        if (cover is { Length: > 0 })
        {
            player.SetPlaylistCover(id, cover);
            _playlistCoverFailures.Remove(id);
            return;
        }
        RecordFailure(_playlistCoverFailures, id, Environment.TickCount64);
    }

    
    public void RequestCover(string cover, CoverSlot slot)
    {
        if (cover.Length == 0) return;
        var key = (cover, slot);
        long now = Environment.TickCount64;
        if (_coverFailureUntil.TryGetValue(key, out long retryAt))
        {
            if (now < retryAt) return;
            _coverFailureUntil.Remove(key);
        }
        if (!_coverRequests.Add(key)) return;
        
        int pixels = slot switch
        {
            CoverSlot.Small => 128,
            CoverSlot.Avatar => 96,
            _ => 400,
        };
        Interlocked.Increment(ref _pendingRequests);
        RunDetached("cover", async () =>
        {
            string? path = null;
            try
            {
                path = await _backend.FetchCoverAsync(cover, pixels).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Store] cover failed: {ex.Message}");
            }
            finally
            {
                Post(() => CompleteCoverRequest(key, cover, path, slot));
                Interlocked.Decrement(ref _pendingRequests);
                NotifyWake();
            }
        });
    }

    private void CompleteCoverRequest((string Cover, CoverSlot Slot) key, string cover, string? path, CoverSlot slot)
    {
        _coverRequests.Remove(key);
        bool delivered = false;
        if (path is not null)
        {
            try
            {
                CoverReady?.Invoke(cover, path, slot);
                delivered = true;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Store] cover notify failed: {ex.Message}");
            }
        }
        if (delivered)
        {
            _coverFailureUntil.Remove(key);
            return;
        }
        RecordFailure(_coverFailureUntil, key, Environment.TickCount64);
    }

    private void RequestAvatar(AuthSession session)
    {
        string avatar = session.User.Avatar ?? "";
        if (avatar.Length > 0) RequestCover(avatar, CoverSlot.Avatar);
    }

}
