using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpicaKg.Backend.Kugou;

namespace SpicaKg.Backend.Fixture;

public static class SnapshotRecorder
{
    public const string DataDirName = "Data";
    public const string SnapshotFile = "snapshot.json";
    public const string CoverDirName = "snapshot-covers";
    
    private static readonly string[] SearchWords = ["星", "周杰伦", "林俊杰", "邓紫棋", "华语", "古风"];
    private static readonly string[] FmModes = ["normal", "small", "peak"];
 
    private static readonly string[] CoverPixels = ["128", "400"];
    private const int MaxCoverUrls = 260;
    private const int MaxPlaylistCovers = 10;
    private const int MaxSongsForCovers = 60;
    private static readonly string StateDirEnv = "SPICA_KG_STATE_DIR";

    public static async Task RecordAsync(string dataDir, CancellationToken ct = default)
    {
        Directory.CreateDirectory(dataDir);
        string snapshotDir = Path.Combine(dataDir, CoverDirName);
        Directory.CreateDirectory(snapshotDir);
        string stateDir = Path.Combine(dataDir, ".snapshot-state");
        Directory.CreateDirectory(stateDir);
        Environment.SetEnvironmentVariable(StateDirEnv, stateDir);

        using var backend = new KugouMusicBackend();
        var data = new SnapshotData
        {
            CapturedAt = DateTimeOffset.UtcNow.ToString("O"),
            BackendName = backend.Name,
        };

        data.Catalog = await backend.GetCatalogAsync(ct).ConfigureAwait(false);
        data.Daily = await backend.GetDailyRecommendAsync(ct).ConfigureAwait(false);
        try { data.Discover = await backend.GetDiscoverFeedAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) { Console.Error.WriteLine($"[snapshot] discover skipped: {ex.Message}"); }
        try { data.Qr = await backend.CreateQrLoginAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) { Console.Error.WriteLine($"[snapshot] qr skipped: {ex.Message}"); }

        data.Search["星"] = new SearchSnapshot
        {
            Songs = await backend.SearchAsync("星", ct).ConfigureAwait(false),
            Tips = await backend.GetSearchTipsAsync("星", ct).ConfigureAwait(false),
        };

        var songs = new List<Song>(data.Catalog.Songs);
        songs.AddRange(data.Daily.Songs);
        foreach (var card in data.Discover.Cards) songs.AddRange(card.Songs);
        foreach (var box in data.Discover.BlindBoxes)
            foreach (var tag in box.Tags)
                songs.AddRange(tag.Songs);
        foreach (var group in data.Discover.NewSongs) songs.AddRange(group.Songs);
        foreach (var group in data.Search.Values)
            songs.AddRange(group.Songs);
        foreach (var group in data.Fm.Values)
            songs.AddRange(group);

        
        foreach (var song in songs.DistinctBy(s => s.Id).Take(80))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var lines = await backend.GetLyricsAsync(song, ct).ConfigureAwait(false);
                if (lines.Length > 0) data.Lyrics[song.Id] = lines;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[snapshot] lyrics {song.Title}: {ex.Message}");
            }
        }

        foreach (var playlist in data.Catalog.Playlists.Take(12))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var tracks = await backend.GetPlaylistSongsAsync(playlist, ct).ConfigureAwait(false);
                data.PlaylistSongs[playlist.Id] = tracks;
                songs.AddRange(tracks);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[snapshot] playlist {playlist.Name}: {ex.Message}");
            }
        }

        
        data.Fm["normal"] = data.Catalog.Songs.Take(6).ToArray();
        data.Fm["small"] = data.Catalog.Songs.Skip(2).Take(6).ToArray();
        data.Fm["peak"] = data.Catalog.Songs.Skip(4).Take(6).ToArray();

        foreach (string word in SearchWords)
        {
            ct.ThrowIfCancellationRequested();
            var group = new SearchSnapshot();
            try { group.Songs = await backend.SearchAsync(word, ct).ConfigureAwait(false); }
            catch (Exception ex) { Console.Error.WriteLine($"[snapshot] search {word}: {ex.Message}"); }
            try { group.Playlists = await backend.SearchPlaylistsAsync(word, ct).ConfigureAwait(false); }
            catch (Exception ex) { Console.Error.WriteLine($"[snapshot] search playlists {word}: {ex.Message}"); }
            try { group.Albums = await backend.SearchAlbumsAsync(word, ct).ConfigureAwait(false); }
            catch (Exception ex) { Console.Error.WriteLine($"[snapshot] search albums {word}: {ex.Message}"); }
            try { group.Artists = await backend.SearchArtistsAsync(word, ct).ConfigureAwait(false); }
            catch (Exception ex) { Console.Error.WriteLine($"[snapshot] search artists {word}: {ex.Message}"); }
            try { group.Tips = await backend.GetSearchTipsAsync(word, ct).ConfigureAwait(false); }
            catch (Exception ex) { Console.Error.WriteLine($"[snapshot] tips {word}: {ex.Message}"); }
            data.Search[word] = group;
            songs.AddRange(group.Songs);
        }

        try { data.HotSearch = await backend.GetHotSearchAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) { Console.Error.WriteLine($"[snapshot] hot search: {ex.Message}"); }

        
        foreach (var song in songs.DistinctBy(s => s.Id).Take(60))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var result = await backend.GetPlayUrlAsync(song, QualityTier.Standard, ct).ConfigureAwait(false);
                if (result is { Url.Length: > 0 } resolved) data.PlayUrls[song.Id] = resolved.Url;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[snapshot] play url {song.Title}: {ex.Message}");
            }
        }

        
        
        var coverUrls = new List<string>();
        var coverUrlSet = new HashSet<string>(StringComparer.Ordinal);
        void AddCover(string? url)
        {
            if (string.IsNullOrEmpty(url) || !coverUrlSet.Add(url)) return;
            coverUrls.Add(url);
        }

        if (!string.IsNullOrEmpty(data.Daily.Cover)) AddCover(data.Daily.Cover);
        foreach (var song in data.Catalog.Songs.Take(MaxSongsForCovers)) AddCover(song.Cover);
        foreach (var song in data.Daily.Songs.Take(MaxSongsForCovers)) AddCover(song.Cover);
        foreach (var playlist in data.Catalog.Playlists.Take(MaxPlaylistCovers))
            foreach (string cover in playlist.Covers.Take(1)) AddCover(cover);
        foreach (var playlist in data.Catalog.Mine.Take(MaxPlaylistCovers))
            foreach (string cover in playlist.Covers.Take(1)) AddCover(cover);
        foreach (var album in data.Search.Values.SelectMany(g => g.Albums).Take(MaxPlaylistCovers)) AddCover(album.Cover);
        foreach (var artist in data.Search.Values.SelectMany(g => g.Artists).Take(MaxPlaylistCovers)) AddCover(artist.Avatar);
        foreach (var album in data.Discover.Albums) AddCover(album.Cover);
        foreach (var card in data.Discover.Cards)
            foreach (var song in card.Songs) AddCover(song.Cover);
        foreach (var box in data.Discover.BlindBoxes)
            foreach (var tag in box.Tags)
                foreach (var song in tag.Songs) AddCover(song.Cover);
        foreach (var group in data.Discover.NewSongs)
            foreach (var song in group.Songs) AddCover(song.Cover);

        int savedCovers = 0;
        foreach (string url in coverUrls.Take(MaxCoverUrls))
        {
            ct.ThrowIfCancellationRequested();
            foreach (string size in CoverPixels)
            {
                string local = url.Replace("{size}", size);
                try
                {
                    
                    string? path = await backend.FetchCoverAsync(url, int.Parse(size), ct).ConfigureAwait(false);
                    if (path is null || !File.Exists(path)) continue;
                    string name = Path.GetFileName(path);
                    string target = Path.Combine(snapshotDir, name);
                    if (!File.Exists(target)) File.Copy(path, target, overwrite: true);
                    data.Covers[local] = $"{CoverDirName}/{name}";
                    savedCovers++;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[snapshot] cover {local}: {ex.Message}");
                }
            }
        }

        string json = JsonSerializer.Serialize(data, SnapshotJsonContext.Default.SnapshotData);
        File.WriteAllText(Path.Combine(dataDir, SnapshotFile), json);
        Console.WriteLine($"[snapshot] saved {data.Catalog.Songs.Length} songs, {data.Lyrics.Count} lyrics, {savedCovers} covers -> {dataDir}");
    }
}
