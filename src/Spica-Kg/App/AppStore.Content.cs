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
        _playlistCoverRequests.Clear();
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
        Run(async _ =>
        {
            
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var ct = timeout.Token;
            if (after is not null) await after.WaitAsync(ct).ConfigureAwait(false);
            var daily = await _backend.GetDailyRecommendAsync(ct).ConfigureAwait(false);
            return () =>
            {
                if (generation != _generation) return;
                var catalog = new Catalog([], [], [], [], [], [], new Dictionary<string, LyricLine[]>());
                Player = new PlayerState(catalog, daily, _prefs, [], _clock);
                _audio.Volume = Player.Volume;
                Content = LoadState.Ready;
                
                if (Player.Playing >= 0 && !Player.HasLyrics(Player.Playing))
                    FetchLyrics(Player, Player.Current, Player.Playing, _trackRequest);
                StartAccountBasics(Player, generation);
            };
        }, ex =>
        {
            if (generation != _generation) return;
            Content = LoadState.Failed;
            ContentError = Describe(ex);
            
            if (Player is not null && !ReferenceEquals(Player, PlayerState.Empty)) Notice = ContentError;
        });
    }

    
    
    private void StartAccountBasics(PlayerState player, int generation)
    {
        _mineState = LoadState.Loading;
        Interlocked.Increment(ref _pendingRequests);
        _ = Task.Run(async () =>
        {
            try
            {
                Playlist[] mine = [];
                try
                {
                    mine = await _backend.GetUserPlaylistsAsync().ConfigureAwait(false);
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
                    liked = await _backend.GetLikedSongIdsAsync().ConfigureAwait(false);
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
                Wake?.Invoke();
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
        }, ex => FailBackground(generation, player, ex));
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
        _ = Task.Run(async () =>
        {
            try
            {
                DiscoverChannel[] moreChannels = [];
                try
                {
                    moreChannels = await _backend
                        .GetDiscoverChannelsAsync(DiscoverFirstChannels, 0, DiscoverChannelSongs)
                        .ConfigureAwait(false);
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
                    moreRanks = await _backend.GetRanksAsync(DiscoverFirstRanks, 0, DiscoverRankSongs)
                        .ConfigureAwait(false);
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
                Wake?.Invoke();
            }
        });
    }

    private void EnsureRecommendedPlaylists(PlayerState player)
    {
        if (_recommendedPlaylistsState != LoadState.Idle) return;
        _recommendedPlaylistsState = LoadState.Loading;
        int generation = _generation;
        Run(async ct =>
        {
            var playlists = await _backend.GetRecommendedPlaylistsAsync(ct).ConfigureAwait(false);
            return () =>
            {
                if (generation != _generation || !ReferenceEquals(player, Player)) return;
                player.SetRecommendedPlaylists(playlists);
                _recommendedPlaylistsState = LoadState.Ready;
            };
        }, ex => FailBackground(generation, player, ex));
    }

    private void EnsureRanks(PlayerState player)
    {
        if (_ranksState != LoadState.Idle) return;
        _ranksState = LoadState.Loading;
        int generation = _generation;
        Run(async ct =>
        {
            var ranks = await _backend.GetRanksAsync(0, DiscoverFirstRanks, DiscoverRankSongs, ct).ConfigureAwait(false);
            return () =>
            {
                if (generation != _generation || !ReferenceEquals(player, Player)) return;
                player.SetRanks(ranks);
                _ranksState = LoadState.Ready;
            };
        }, ex => FailBackground(generation, player, ex));
    }

    private void EnsureCloudHistory(PlayerState player)
    {
        if (_historyState != LoadState.Idle) return;
        _historyState = LoadState.Loading;
        int generation = _generation;
        Run(async ct =>
        {
            var history = await _backend.GetPlayHistoryAsync(ct).ConfigureAwait(false);
            return () =>
            {
                if (generation != _generation || !ReferenceEquals(player, Player)) return;
                player.SetCloudHistory(history);
                _historyState = LoadState.Ready;
            };
        }, ex => FailBackground(generation, player, ex));
    }

    private void FailBackground(int generation, PlayerState player, Exception ex)
    {
        if (generation != _generation || !ReferenceEquals(player, Player)) return;
        ContentError = Describe(ex);
        Content = LoadState.Failed;
        Notice = ContentError;
    }

    

    
    
    public void RequestPlaylistCover(Playlist playlist)
    {
        var player = Player;
        if (player is null || playlist.Id.Length == 0 || playlist.Covers.Length > 0) return;
        if (!_playlistCoverRequests.Add(playlist.Id)) return;
        int generation = _generation;
        Interlocked.Increment(ref _pendingRequests);
        _ = Task.Run(async () =>
        {
            try
            {
                string? cover = await _backend.GetPlaylistCoverAsync(playlist).ConfigureAwait(false);
                if (cover is { Length: > 0 })
                    Post(() =>
                    {
                        if (generation != _generation || !ReferenceEquals(player, Player)) return;
                        player.SetPlaylistCover(playlist.Id, cover);
                    });
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Store] playlist cover failed: {ex.Message}");
            }
            finally
            {
                Interlocked.Decrement(ref _pendingRequests);
                Wake?.Invoke();
            }
        });
    }

    
    public void RequestCover(string cover, CoverSlot slot)
    {
        if (cover.Length == 0 || !_coverRequests.Add((cover, slot))) return;
        
        int pixels = slot switch
        {
            CoverSlot.Small => 128,
            CoverSlot.Avatar => 96,
            _ => 400,
        };
        Interlocked.Increment(ref _pendingRequests);
        _ = Task.Run(async () =>
        {
            try
            {
                string? path = await _backend.FetchCoverAsync(cover, pixels).ConfigureAwait(false);
                if (path is not null) Post(() => CoverReady?.Invoke(cover, path, slot));
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Store] cover failed: {ex.Message}");
            }
            finally
            {
                Interlocked.Decrement(ref _pendingRequests);
                Wake?.Invoke();
            }
        });
    }

    private void RequestAvatar(AuthSession session)
    {
        string avatar = session.User.Avatar ?? "";
        if (avatar.Length > 0) RequestCover(avatar, CoverSlot.Avatar);
    }

}
