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
    

    
    public string[] SearchTips { get; private set; } = [];
    public string[] HotSearch { get; private set; } = [];
    public bool SearchTipsLoading { get; private set; }

    
    private const int MaxSearchHistory = 10;

    
    public string[] SearchHistory => _searchHistory;

    public void RecordSearch(string keyword)
    {
        keyword = keyword.Trim();
        if (keyword.Length == 0) return;
        var combined = new string[_searchHistory.Length + 1];
        combined[0] = keyword;
        _searchHistory.CopyTo(combined, 1);
        _searchHistory = NormalizeSearchHistory(combined);
        _localDirty = true;
    }

    public void ClearSearchHistory()
    {
        if (_searchHistory.Length == 0) return;
        _searchHistory = [];
        _localDirty = true;
    }

    
    private static string[] NormalizeSearchHistory(string[]? items)
    {
        if (items is null || items.Length == 0) return [];
        var list = new List<string>(MaxSearchHistory);
        foreach (string raw in items)
        {
            if (raw is null) continue;
            string item = raw.Trim();
            if (item.Length == 0) continue;
            bool dup = false;
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], item, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
            if (dup) continue;
            list.Add(item);
            if (list.Count >= MaxSearchHistory) break;
        }
        return list.ToArray();
    }

    
    public void RequestSearchTips(string keyword)
    {
        keyword = keyword.Trim();
        int request = ++_suggestRequest;
        if (keyword.Length == 0)
        {
            _suggestCancel?.Cancel();
            _suggestCancel = null;
            SearchTips = [];
            SearchTipsLoading = false;
            return;
        }

        var cancel = ReplaceCancel(ref _suggestCancel);
        var ct = cancel.Token;
        SearchTipsLoading = true;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(180, ct).ConfigureAwait(false);
                var tips = await _backend.GetSearchTipsAsync(keyword, ct).ConfigureAwait(false);
                Post(() =>
                {
                    if (request != _suggestRequest) return;
                    SearchTips = tips;
                    SearchTipsLoading = false;
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (request != _suggestRequest) return;
                    SearchTipsLoading = false;
                });
                Console.Error.WriteLine($"[Store] search tips failed: {ex.Message}");
            }
        });
    }

    
    public void RequestHotSearch()
    {
        if (Volatile.Read(ref _hotRequested)) return;
        _hotRequested = true;
        _ = Task.Run(async () =>
        {
            try
            {
                var words = await _backend.GetHotSearchAsync().ConfigureAwait(false);
                Post(() => HotSearch = words);
            }
            catch (Exception ex)
            {
                Volatile.Write(ref _hotRequested, false);
                Console.Error.WriteLine($"[Store] hot search failed: {ex.Message}");
            }
        });
    }

    public void Search(string keyword)
    {
        var player = Player;
        keyword = keyword.Trim();
        if (player is null || keyword.Length == 0) return;
        RecordSearch(keyword);

        int request = ++_searchRequest;
        var cancel = ReplaceCancel(ref _searchCancel);
        player.Page = Page.Search;
        player.SearchKeyword = keyword;
        player.SearchLoading = true;
        player.SearchError = null;
        player.SearchResults.Clear();

        Run(async ct =>
        {
            var songsTask = _backend.SearchAsync(keyword, ct);
            var playlistsTask = _backend.SearchPlaylistsAsync(keyword, ct);
            var albumsTask = _backend.SearchAlbumsAsync(keyword, ct);
            var artistsTask = _backend.SearchArtistsAsync(keyword, ct);
            await Task.WhenAll((Task)songsTask, (Task)playlistsTask, (Task)albumsTask, (Task)artistsTask)
                .ConfigureAwait(false);
            var songs = songsTask.Result;
            var playlists = playlistsTask.Result;
            var albums = albumsTask.Result;
            var artists = artistsTask.Result;
            return () =>
            {
                if (request != _searchRequest || !ReferenceEquals(player, Player)) return;
                player.SetSearchResults(songs);
                player.SetSearchResults(playlists);
                player.SetSearchResults(albums);
                player.SetSearchResults(artists);
                player.SearchLoading = false;
                
            };
        }, ex =>
        {
            if (request != _searchRequest || !ReferenceEquals(player, Player)) return;
            player.SearchLoading = false;
            player.SearchError = Describe(ex);
        }, cancel.Token);
    }

    public void OpenAlbum(string albumId)
    {
        var player = Player;
        if (player is null || albumId.Length == 0) return;
        int request = ++_albumRequest;
        var cancel = ReplaceCancel(ref _albumCancel);
        player.Page = Page.Album;
        player.AlbumId = albumId;
        player.OpenAlbum = null;
        player.AlbumLoading = true;
        player.AlbumError = null;
        player.AlbumSongs.Clear();

        Run(async ct =>
        {
            var detail = await _backend.GetAlbumAsync(albumId, ct).ConfigureAwait(false);
            return () =>
            {
                if (request != _albumRequest || !ReferenceEquals(player, Player)) return;
                player.OpenAlbum = detail.Album;
                player.SetAlbumSongs(detail.Songs);
                player.AlbumLoading = false;
            };
        }, ex =>
        {
            if (request != _albumRequest || !ReferenceEquals(player, Player)) return;
            player.AlbumLoading = false;
            player.AlbumError = Describe(ex);
        }, cancel.Token);
    }

    public void OpenArtist(string artistId)
    {
        var player = Player;
        if (player is null || artistId.Length == 0) return;
        int request = ++_artistRequest;
        var cancel = ReplaceCancel(ref _artistCancel);
        player.Page = Page.Artist;
        player.ArtistId = artistId;
        player.OpenArtist = null;
        player.ArtistAlbums = [];
        player.ArtistTab = 0;
        player.ArtistLoading = true;
        player.ArtistError = null;
        player.ArtistSongs.Clear();

        Run(async ct =>
        {
            var detail = await _backend.GetArtistAsync(artistId, ct).ConfigureAwait(false);
            return () =>
            {
                if (request != _artistRequest || !ReferenceEquals(player, Player)) return;
                player.SetArtistDetail(detail);
                player.ArtistLoading = false;
                if (detail.Artist.Avatar.Length > 0) RequestCover(detail.Artist.Avatar, CoverSlot.Large);
                foreach (var album in detail.Albums)
                    if (album.Cover.Length > 0) RequestCover(album.Cover, CoverSlot.Small);
            };
        }, ex =>
        {
            if (request != _artistRequest || !ReferenceEquals(player, Player)) return;
            player.ArtistLoading = false;
            player.ArtistError = Describe(ex);
        }, cancel.Token);
    }

    
    public void OpenPlaylist(Playlist playlist, bool play = false)
    {
        var player = Player;
        if (player is null) return;

        int request = ++_playlistRequest;
        var cancel = ReplaceCancel(ref _playlistCancel);
        player.Page = Page.Playlist;
        player.OpenPlaylist = playlist;
        player.PlaylistLoading = true;
        player.PlaylistError = null;
        player.ClearPlaylist();
        _playWhenLoaded = play;

        Run(async ct =>
        {
            var songs = await _backend.GetPlaylistSongsAsync(playlist, ct).ConfigureAwait(false);
            return () =>
            {
                if (request != _playlistRequest || !ReferenceEquals(player, Player)) return;
                player.SetPlaylistSongs(songs);
                player.PlaylistLoading = false;
                if (_playWhenLoaded) PlayAll(player.PlaylistSongs.Tracks);
            };
        }, ex =>
        {
            if (request != _playlistRequest || !ReferenceEquals(player, Player)) return;
            player.PlaylistLoading = false;
            player.PlaylistError = Describe(ex);
        }, cancel.Token);
    }

}
