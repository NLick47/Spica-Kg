using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpicaKg.Backend.Kugou;

namespace SpicaKg.Backend.Fixture;

public sealed class FixtureMusicBackend : IMusicBackend, ICoverCacheControl, IDisposable
{
    private readonly SnapshotData _data;
    private readonly string _dataDir;
    private readonly Dictionary<string, Song> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _coverBytes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _playlistAdds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _playlistRemoves = new(StringComparer.Ordinal);
    private readonly int _latencyMs;
    private int _nextPlaylist;
    private int _fmCalls;
    private int _likedGeneration;
    private bool _coverCacheEnabled = true;
    private int _coverCacheLimitMB = CoverCacheOptions.DefaultMaxMB;

    public string Name => "真实快照回放";
    public bool CoverCacheEnabled => _coverCacheEnabled;
    public int CoverCacheLimitMB => _coverCacheLimitMB;

    public bool SetCoverCache(bool enabled, int maxMB)
    {
        _coverCacheEnabled = enabled;
        _coverCacheLimitMB = Math.Clamp(maxMB, CoverCacheOptions.MinMaxMB, CoverCacheOptions.MaxMaxMB);
        if (!enabled) ClearCoverCache();
        return true;
    }

    public int ClearCoverCache()
        => CoverCacheLocation.ClearManagedFiles(CoverCacheLocation.DefaultDirectory);

    public FixtureMusicBackend(SnapshotData data, string dataDir, int latencyMs = 350)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _dataDir = dataDir;
        _latencyMs = latencyMs;
        foreach (var song in AllSongs()) _byId[song.Id] = song;
    }

    public Task<QrLoginTicket> CreateQrLoginAsync(CancellationToken ct = default)
        => Task.FromResult(_data.Qr);

    public async Task<QrLoginStatus> PollQrLoginAsync(string key, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        return new QrLoginStatus(QrLoginState.WaitingScan, null, "快照二维码不可登录");
    }

    public async Task<AuthSession?> RestoreAsync(AuthSession session, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        return session.BackendState == "fixture" ? session : null;
    }

    public void CommitSession(AuthSession session) { }

    public Task SignOutAsync(CancellationToken ct = default) => Task.CompletedTask;

    public Task<DailyCheckInResult> CheckInAsync(CancellationToken ct = default)
        => Task.FromResult(new DailyCheckInResult(
            Claimed: false, AlreadyClaimed: true, Message: "今日已领取"));

    public async Task<Catalog> GetCatalogAsync(CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        var catalog = _data.Catalog;
        var liked = catalog.LikedSongIds.ToArray();
        if (_likedGeneration % 2 == 1)
            liked = [.. liked, .. _playlistAdds.Values.SelectMany(x => x)];
        return catalog with { LikedSongIds = liked };
    }

    public async Task<Playlist[]> GetRecommendedPlaylistsAsync(CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        return _data.Catalog.Playlists;
    }

    public async Task<Playlist[]> GetUserPlaylistsAsync(CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        return _data.Catalog.Mine;
    }

    public Task<RankData> GetRanksAsync(CancellationToken ct = default)
        => Task.FromResult(new RankData(_data.Catalog.Ranks, _data.Catalog.Songs));

    public async Task<RankData> GetRanksAsync(int start, int count, int pageSize, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        var all = _data.Catalog.Ranks;
        if (start < 0) start = 0;
        if (start >= all.Length) return new RankData([], []);
        int end = count > 0 ? Math.Min(all.Length, start + count) : all.Length;
        var slice = new Rank[end - start];
        for (int i = start; i < end; i++)
        {
            var r = all[i];
            if (pageSize > 0 && r.SongIds.Length > pageSize)
                r = r with { SongIds = r.SongIds[..pageSize] };
            slice[i - start] = r;
        }
        return new RankData(slice, _data.Catalog.Songs);
    }

    public async Task<HistoryEntry[]> GetPlayHistoryAsync(CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        return _data.Catalog.History;
    }

    public async Task<string[]> GetLikedSongIdsAsync(CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        var liked = _data.Catalog.LikedSongIds.ToArray();
        if (_likedGeneration % 2 == 1)
            liked = [.. liked, .. _playlistAdds.Values.SelectMany(x => x)];
        return liked;
    }

    public async Task<DailyRecommend> GetDailyRecommendAsync(CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        return _data.Daily;
    }

    public Task<DiscoverChannel[]> GetDiscoverChannelsAsync(CancellationToken ct = default)
        => Task.FromResult(_data.Channels);

    public async Task<DiscoverChannel[]> GetDiscoverChannelsAsync(int start, int count, int songsPerChannel, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        var all = _data.Channels;
        if (start < 0) start = 0;
        if (start >= all.Length) return [];
        int end = count > 0 ? Math.Min(all.Length, start + count) : all.Length;
        var result = new List<DiscoverChannel>(end - start);
        for (int i = start; i < end; i++)
        {
            var ch = all[i];
            if (songsPerChannel > 0 && ch.Songs.Length > songsPerChannel)
                ch = ch with { Songs = ch.Songs[..songsPerChannel] };
            result.Add(ch);
        }
        return result.ToArray();
    }

    public async Task<PersonalFmResult> GetPersonalFmAsync(string mode = "normal", string action = "play",
        Song? current = null, int playtimeSeconds = 0, bool isOverplay = false, int remainCount = 0,
        CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        var all = AllSongs().ToArray();
        if (all.Length == 0) return new PersonalFmResult([], mode);
        if (!_data.Fm.TryGetValue(mode, out var songs) || songs.Length == 0) songs = all;
        int shift = (Math.Max(0, _fmCalls++) * 3) % songs.Length;
        var result = new List<Song>(6);
        for (int i = 0; i < songs.Length && result.Count < 6; i++)
        {
            var song = songs[(shift + i) % songs.Length];
            if (current is not null && (song.Id == current.Id
                || (song.Source.Length > 0 && string.Equals(song.Source, current.Source, StringComparison.OrdinalIgnoreCase))))
                continue;
            result.Add(song);
        }
        return new PersonalFmResult(result.ToArray(), mode);
    }

    
    public Task<string?> FetchCoverAsync(string cover, int pixels, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(cover)) return Task.FromResult<string?>(null);
        if (_data.Covers.TryGetValue(cover, out string? relative))
        {
            string path = Path.Combine(_dataDir, relative.Replace('/', Path.DirectorySeparatorChar));
            return Task.FromResult<string?>(File.Exists(path) ? path : null);
        }
        
        string sized = cover.Replace("{size}", pixels.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (_data.Covers.TryGetValue(sized, out relative))
        {
            string path = Path.Combine(_dataDir, relative.Replace('/', Path.DirectorySeparatorChar));
            return Task.FromResult<string?>(File.Exists(path) ? path : null);
        }
        return Task.FromResult<string?>(null);
    }

    public async Task<PlayUrlResult?> GetPlayUrlAsync(Song song, string quality, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        if (_data.PlayUrls.TryGetValue(song.Id, out string? url) && url.Length > 0)
            return new PlayUrlResult(url, QualityTier.Normalize(quality));
        return null;
    }

    public async Task<LyricLine[]> GetLyricsAsync(Song song, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        var lyrics = new Dictionary<string, LyricLine[]>(_data.Lyrics, StringComparer.Ordinal);
        foreach (var entry in _data.Catalog.Lyrics) lyrics.TryAdd(entry.Key, entry.Value);
        return lyrics.TryGetValue(song.Id, out var lines) ? lines : [];
    }

    public async Task<Song[]> SearchAsync(string keyword, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        return _data.Search.TryGetValue(keyword, out var group) ? group.Songs : [];
    }

    public async Task<Playlist[]> SearchPlaylistsAsync(string keyword, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        return _data.Search.TryGetValue(keyword, out var group) ? group.Playlists : [];
    }

    public async Task<Album[]> SearchAlbumsAsync(string keyword, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        return _data.Search.TryGetValue(keyword, out var group) ? group.Albums : [];
    }

    public async Task<Artist[]> SearchArtistsAsync(string keyword, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        return _data.Search.TryGetValue(keyword, out var group) ? group.Artists : [];
    }

    public async Task<string[]> GetSearchTipsAsync(string keyword, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        return _data.Search.TryGetValue(keyword, out var group) ? group.Tips : [];
    }

    public async Task<string[]> GetHotSearchAsync(CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        return _data.HotSearch;
    }

    public async Task<Song[]> GetPlaylistSongsAsync(Playlist playlist, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        var songs = new List<Song>(_data.PlaylistSongs.TryGetValue(playlist.Id, out var recorded) ? recorded : []);
        var seen = new HashSet<string>(songs.Select(s => s.Id), StringComparer.Ordinal);
        _playlistRemoves.TryGetValue(playlist.Id, out var removed);
        if (removed is not null) songs.RemoveAll(s => removed.Contains(s.Id));
        if (_playlistAdds.TryGetValue(playlist.Id, out var added))
            foreach (string id in added)
                if ((removed is null || !removed.Contains(id)) && _byId.TryGetValue(id, out var song) && seen.Add(id))
                    songs.Add(song);
        return songs.ToArray();
    }

    public async Task<string?> GetPlaylistCoverAsync(Playlist playlist, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        if (playlist.Covers.Length > 0) return playlist.Covers[0];
        if (!_data.PlaylistSongs.TryGetValue(playlist.Id, out var songs)) return null;
        foreach (var song in songs)
            if (song.Cover.Length > 0) return song.Cover;
        return null;
    }

    public async Task<bool> SetLikedAsync(Song song, bool liked, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        _likedGeneration++;
        return liked;
    }

    public async Task<Playlist?> CreatePlaylistAsync(string name, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        name = name.Trim();
        if (name.Length == 0) return null;
        return new Playlist($"mine-{++_nextPlaylist}", name, "我", 0, 0, [], [], []);
    }

    public async Task AddSongToPlaylistAsync(Playlist playlist, Song song, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        if (!_playlistAdds.TryGetValue(playlist.Id, out var list))
            _playlistAdds[playlist.Id] = list = [];
        _playlistRemoves.TryGetValue(playlist.Id, out var removed);
        removed?.Remove(song.Id);
        if (!list.Contains(song.Id)) list.Add(song.Id);
    }

    public async Task RemoveSongFromPlaylistAsync(Playlist playlist, Song song, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        if (!_playlistRemoves.TryGetValue(playlist.Id, out var removed))
            _playlistRemoves[playlist.Id] = removed = new HashSet<string>(StringComparer.Ordinal);
        removed.Add(song.Id);
        _playlistAdds.TryGetValue(playlist.Id, out var added);
        added?.Remove(song.Id);
    }

    public async Task<Playlist?> CollectPlaylistAsync(Playlist playlist, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        return playlist;
    }

    public async Task UncollectPlaylistAsync(Playlist playlist, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
    }

    public async Task DeletePlaylistAsync(Playlist playlist, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        _playlistAdds.Remove(playlist.Id);
        _playlistRemoves.Remove(playlist.Id);
    }

    public async Task ReportPlayedAsync(Song song, DateTimeOffset playedAt, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
    }

    public async Task<AlbumDetail> GetAlbumAsync(string albumId, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        foreach (var song in AllSongs())
            if (song.AlbumId == albumId)
                return new AlbumDetail(new Album(albumId, song.Album, song.Artist, song.ArtistId, song.Cover, "", ""), [song]);
        return new AlbumDetail(new Album(albumId, "未知专辑", "未知歌手", "", "", "", ""), []);
    }

    public async Task CollectAlbumAsync(Album album, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
    }

    public async Task UncollectAlbumAsync(Album album, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
    }

    public async Task<ArtistDetail> GetArtistAsync(string artistId, CancellationToken ct = default)
    {
        await Delay(ct).ConfigureAwait(false);
        var songs = AllSongs().Where(s => s.ArtistId == artistId).Take(20).ToArray();
        var name = songs.FirstOrDefault()?.Artist ?? "未知歌手";
        var albums = songs.Select(s => new Album(s.AlbumId, s.Album, s.Artist, s.ArtistId, s.Cover, "", ""))
            .GroupBy(a => a.Id).Select(g => g.First()).Take(10).ToArray();
        return new ArtistDetail(new Artist(artistId, name, "", ""), songs, albums);
    }

    private IEnumerable<Song> AllSongs()
    {
        foreach (var song in _data.Catalog.Songs) yield return song;
        foreach (var song in _data.Daily.Songs) yield return song;
        foreach (var group in _data.Fm.Values)
            foreach (var song in group) yield return song;
        foreach (var group in _data.Search.Values)
            foreach (var song in group.Songs) yield return song;
        foreach (var group in _data.PlaylistSongs.Values)
            foreach (var song in group) yield return song;
    }

    private Task Delay(CancellationToken ct) => _latencyMs > 0 ? Task.Delay(_latencyMs, ct) : Task.CompletedTask;

    public void Dispose() { }
}
