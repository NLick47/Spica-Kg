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
        RunDetached("search tips", async () =>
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
        RunDetached("hot search", async () =>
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
        if (keyword.Length == 0) return;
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
            var songs = await songsTask.ConfigureAwait(false);
            var playlists = await playlistsTask.ConfigureAwait(false);
            var albums = await albumsTask.ConfigureAwait(false);
            var artists = await artistsTask.ConfigureAwait(false);
            return () =>
            {
                if (!IsCurrent(player, request, _searchRequest)) return;
                player.SetSearchResults(songs);
                player.SetSearchResults(playlists);
                player.SetSearchResults(albums);
                player.SetSearchResults(artists);
                player.SearchLoading = false;
                
            };
        }, ex =>
        {
            if (!IsCurrent(player, request, _searchRequest)) return;
            player.SearchLoading = false;
            player.SearchError = Describe(ex);
        }, cancel.Token);
    }

    public void OpenAlbum(string albumId)
    {
        var player = Player;
        if (albumId.Length == 0) return;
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
                if (!IsCurrent(player, request, _albumRequest)) return;
                player.OpenAlbum = detail.Album;
                player.SetAlbumSongs(detail.Songs);
                player.AlbumLoading = false;
            };
        }, ex =>
        {
            if (!IsCurrent(player, request, _albumRequest)) return;
            player.AlbumLoading = false;
            player.AlbumError = Describe(ex);
        }, cancel.Token);
    }

    public void OpenArtist(string artistId)
    {
        var player = Player;
        if (artistId.Length == 0) return;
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
                if (!IsCurrent(player, request, _artistRequest)) return;
                player.SetArtistDetail(detail);
                player.ArtistLoading = false;
                // 专辑封面按可见卡片延迟请求普通尺寸文件，这里只预取歌手头像
                if (detail.Artist.Avatar.Length > 0) RequestCover(detail.Artist.Avatar, CoverSlot.Large);
            };
        }, ex =>
        {
            if (!IsCurrent(player, request, _artistRequest)) return;
            player.ArtistLoading = false;
            player.ArtistError = Describe(ex);
        }, cancel.Token);
    }

    
    public void OpenPlaylist(Playlist playlist, bool play = false)
    {
        var player = Player;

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
                if (!IsCurrent(player, request, _playlistRequest)) return;
                player.SetPlaylistSongs(songs);
                player.PlaylistLoading = false;
                if (_playWhenLoaded) PlayAll(player.PlaylistSongs.Tracks, playlist.Name);
            };
        }, ex =>
        {
            if (!IsCurrent(player, request, _playlistRequest)) return;
            player.PlaylistLoading = false;
            player.PlaylistError = Describe(ex);
        }, cancel.Token);
    }

    private const int RecommendedTagLimit = 12;
    private Playlist[] _recommendedVisible = [];
    private string[] _recommendedTags = [];
    private Playlist[]? _recommendedSource;
    private int _recommendedRevision = -1;
    private string _recommendedFilter = "\0";
    private string _recommendedTag = "\0";
    private int _recommendedSort = -1;
    private Playlist[]? _recommendedTagSource;
    private int _recommendedTagRevision = -1;

    public Playlist[] RecommendedPlaylists(PlayerState s)
    {
        if (s.RecommendedTag.Length > 0 && Array.IndexOf(RecommendedTags(s), s.RecommendedTag) < 0)
            s.RecommendedTag = "";
        if (ReferenceEquals(_recommendedSource, s.Playlists)
            && _recommendedRevision == s.PlaylistsRevision
            && _recommendedSort == s.RecommendedSort
            && string.Equals(_recommendedFilter, s.RecommendedFilter, StringComparison.Ordinal)
            && string.Equals(_recommendedTag, s.RecommendedTag, StringComparison.Ordinal))
            return _recommendedVisible;

        _recommendedSource = s.Playlists;
        _recommendedRevision = s.PlaylistsRevision;
        _recommendedSort = s.RecommendedSort;
        _recommendedFilter = s.RecommendedFilter;
        _recommendedTag = s.RecommendedTag;

        string keyword = s.RecommendedFilter.Trim();
        string tag = s.RecommendedTag;
        var items = new List<(Playlist Playlist, int Index)>(s.Playlists.Length);
        for (int i = 0; i < s.Playlists.Length; i++)
        {
            var p = s.Playlists[i];
            if (tag.Length > 0 && !HasPlaylistTag(p.Tags, tag)) continue;
            if (keyword.Length > 0 && !PlaylistMatches(p, keyword)) continue;
            items.Add((p, i));
        }
        if (s.RecommendedSort != 0 && items.Count > 1)
        {
            int sort = s.RecommendedSort;
            items.Sort((a, b) =>
            {
                int primary = sort switch
                {
                    1 => b.Playlist.Plays.CompareTo(a.Playlist.Plays),
                    2 => b.Playlist.Favorites.CompareTo(a.Playlist.Favorites),
                    _ => 0,
                };
                return primary != 0 ? primary : a.Index.CompareTo(b.Index);
            });
        }
        var next = new Playlist[items.Count];
        for (int i = 0; i < next.Length; i++) next[i] = items[i].Playlist;
        _recommendedVisible = next;
        return next;
    }

    public string[] RecommendedTags(PlayerState s)
    {
        if (ReferenceEquals(_recommendedTagSource, s.Playlists)
            && _recommendedTagRevision == s.PlaylistsRevision)
            return _recommendedTags;
        _recommendedTagSource = s.Playlists;
        _recommendedTagRevision = s.PlaylistsRevision;
        if (s.Playlists.Length == 0)
        {
            _recommendedTags = [];
            return _recommendedTags;
        }
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < s.Playlists.Length; i++)
        {
            var tags = s.Playlists[i].Tags;
            for (int j = 0; j < tags.Length; j++)
            {
                string tag = tags[j];
                if (tag.Length == 0) continue;
                counts.TryGetValue(tag, out int n);
                counts[tag] = n + 1;
            }
        }
        var ranked = new List<KeyValuePair<string, int>>(counts);
        ranked.Sort(static (a, b) =>
        {
            int byCount = b.Value.CompareTo(a.Value);
            return byCount != 0 ? byCount : string.CompareOrdinal(a.Key, b.Key);
        });
        int take = Math.Min(RecommendedTagLimit, ranked.Count);
        var result = new string[take];
        for (int i = 0; i < take; i++) result[i] = ranked[i].Key;
        _recommendedTags = result;
        return result;
    }

    private static bool HasPlaylistTag(string[] tags, string tag)
    {
        for (int i = 0; i < tags.Length; i++)
            if (string.Equals(tags[i], tag, StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool PlaylistMatches(Playlist p, string keyword)
    {
        if (p.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)) return true;
        if (p.Owner.Contains(keyword, StringComparison.OrdinalIgnoreCase)) return true;
        for (int i = 0; i < p.Tags.Length; i++)
            if (p.Tags[i].Contains(keyword, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

}
