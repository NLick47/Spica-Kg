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
    
    
    public void CreatePlaylist(string name, int track = -1)
    {
        name = name.Trim();
        var player = Player;
        if (player is null || name.Length == 0) return;
        var song = (uint)track < (uint)player.SongCount ? player[track] : null;
        int generation = _generation;
        RunDetached("create playlist", async () =>
        {
            try
            {
                var created = await _backend.CreatePlaylistAsync(name).ConfigureAwait(false);
                if (created is null)
                {
                    Post(() =>
                    {
                        if (generation != _generation || !ReferenceEquals(player, Player)) return;
                        Notice = $"新建歌单「{name}」失败";
                    });
                    return;
                }
                string? addError = null;
                if (song is not null)
                {
                    try { await _backend.AddSongToPlaylistAsync(created, song).ConfigureAwait(false); }
                    catch (Exception ex) { addError = Describe(ex); }
                }
                Post(() =>
                {
                    if (generation != _generation || !ReferenceEquals(player, Player)) return;
                    player.AddMine(created);
                    if (song is not null && player.Page == Page.Playlist && player.OpenPlaylist?.Id == created.Id)
                    {
                        int at = player.IndexOf(song.Id);
                        if (at >= 0) player.AddPlaylistSong(at);
                    }
                    if (addError is not null) Notice = $"歌单已创建，但歌曲添加失败：{addError}";
                });
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (generation != _generation || !ReferenceEquals(player, Player)) return;
                    Notice = Describe(ex);
                });
            }
        });
    }

    public void AddToPlaylist(int track, Playlist target)
    {
        var player = Player;
        if (player is null || (uint)track >= (uint)player.SongCount) return;
        var song = player[track];
        int generation = _generation;
        RunDetached("add to playlist", async () =>
        {
            try
            {
                await _backend.AddSongToPlaylistAsync(target, song).ConfigureAwait(false);
                Post(() =>
                {
                    if (generation != _generation || !ReferenceEquals(player, Player)) return;
                    int at = player.IndexOf(song.Id);
                    if (at >= 0)
                    {
                        if (target.Name == "我喜欢") player.SetLiked(at, true);
                        if (player.Page == Page.Playlist && player.OpenPlaylist?.Id == target.Id)
                            player.AddPlaylistSong(at);
                    }
                    
                    if (target.Covers.Length == 0) _playlistCoverRequests.Remove(target.Id);
                    Notice = $"已添加到「{target.Name}」";
                });
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (generation != _generation || !ReferenceEquals(player, Player)) return;
                    Notice = Describe(ex);
                });
            }
        });
    }

    
    public void RemoveSongsFromPlaylist(IReadOnlyList<int> tracks, Playlist target)
    {
        var player = Player;
        if (player is null || tracks.Count == 0) return;
        var songs = new List<Song>(tracks.Count);
        foreach (int track in tracks)
            if ((uint)track < (uint)player.SongCount) songs.Add(player[track]);
        if (songs.Count == 0) return;
        int generation = _generation;
        RunDetached("remove songs from playlist", async () =>
        {
            var removed = new List<Song>();
            string? firstError = null;
            foreach (var song in songs)
            {
                try
                {
                    await _backend.RemoveSongFromPlaylistAsync(target, song).ConfigureAwait(false);
                    removed.Add(song);
                }
                catch (Exception ex)
                {
                    firstError ??= Describe(ex);
                }
            }
            Post(() =>
            {
                if (generation != _generation || !ReferenceEquals(player, Player)) return;
                foreach (var song in removed)
                {
                    int at = player.IndexOf(song.Id);
                    if (at < 0) continue;
                    if (target.Name == "我喜欢") player.SetLiked(at, false);
                    if (player.Page == Page.Playlist && player.OpenPlaylist?.Id == target.Id)
                        player.RemovePlaylistSong(at);
                }
                if (firstError is not null) Notice = firstError;
            });
        });
    }

    public void RemoveFromPlaylist(int track, Playlist target)
    {
        var player = Player;
        if (player is null || (uint)track >= (uint)player.SongCount) return;
        var song = player[track];
        int generation = _generation;
        RunDetached("remove from playlist", async () =>
        {
            try
            {
                await _backend.RemoveSongFromPlaylistAsync(target, song).ConfigureAwait(false);
                Post(() =>
                {
                    if (generation != _generation || !ReferenceEquals(player, Player)) return;
                    int at = player.IndexOf(song.Id);
                    if (at >= 0)
                    {
                        if (target.Name == "我喜欢") player.SetLiked(at, false);
                        if (player.Page == Page.Playlist && player.OpenPlaylist?.Id == target.Id)
                            player.RemovePlaylistSong(at);
                    }
                });
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (generation != _generation || !ReferenceEquals(player, Player)) return;
                    Notice = Describe(ex);
                });
            }
        });
    }

    public void ClearHistory()
    {
        if (Player is not { } player) return;
        player.ClearHistory();
        _localDirty = true;
    }

    public void DeletePlaylist(Playlist playlist)
    {
        var player = Player;
        if (player is null || playlist.Id.Length == 0) return;
        int generation = _generation;
        RunDetached("delete playlist", async () =>
        {
            try
            {
                await _backend.DeletePlaylistAsync(playlist).ConfigureAwait(false);
                Post(() =>
                {
                    if (generation != _generation || !ReferenceEquals(player, Player)) return;
                    player.RemoveMine(playlist.Id);
                    if (player.OpenPlaylist?.Id == playlist.Id)
                    {
                        player.OpenPlaylist = null;
                        player.ClearPlaylist();
                        player.Page = Page.Playlists;
                    }
                });
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (generation != _generation || !ReferenceEquals(player, Player)) return;
                    Notice = Describe(ex);
                });
            }
        });
    }

    public void ToggleFavoriteAlbum(Album album)
    {
        if (Player is not { } player) return;
        bool target = !player.IsFavoriteAlbum(album);
        player.SetFavoriteAlbum(album.Id, target);
        _localDirty = true;
        if (!IsSignedIn) return;
        int generation = _generation;
        RunDetached("favorite album", async () =>
        {
            try
            {
                if (target) await _backend.CollectAlbumAsync(album).ConfigureAwait(false);
                else await _backend.UncollectAlbumAsync(album).ConfigureAwait(false);
                Post(() =>
                {
                });
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (generation != _generation || !ReferenceEquals(player, Player)) return;
                    if (player.IsFavoriteAlbum(album) == target) player.SetFavoriteAlbum(album.Id, !target);
                    _localDirty = true;
                    Notice = Describe(ex);
                });
            }
        });
    }

    
    public void ToggleFavorite(Playlist playlist)
    {
        if (Player is not { } player) return;
        bool target = !player.IsFavorite(playlist);
        player.SetFavorite(playlist.Id, target);
        _localDirty = true;
        if (!IsSignedIn) return;

        int generation = _generation;
        RunDetached("favorite playlist", async () =>
        {
            try
            {
                if (target)
                {
                    var collected = await _backend.CollectPlaylistAsync(playlist).ConfigureAwait(false);
                    Post(() =>
                    {
                        if (generation != _generation || !ReferenceEquals(player, Player)) return;
                        if (collected is not null) player.AddMine(collected);
                    });
                }
                else
                {
                    await _backend.UncollectPlaylistAsync(playlist).ConfigureAwait(false);
                    Post(() =>
                    {
                        if (generation != _generation || !ReferenceEquals(player, Player)) return;
                        player.RemoveMine(playlist.Id);
                    });
                }
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (generation != _generation || !ReferenceEquals(player, Player)) return;
                    if (player.IsFavorite(playlist) == target) player.SetFavorite(playlist.Id, !target);
                    _localDirty = true;
                    Notice = Describe(ex);
                });
            }
        });
    }

}
