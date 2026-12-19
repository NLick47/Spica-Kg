using System;
using System.Collections.Generic;
using SpicaKg.Backend;
using SpicaKg.Playback;

namespace SpicaKg.App;

public sealed partial class PlayerState
{
    

    public void SetSearchResults(Song[] songs) => SearchResults.Set(ToTracks(songs));

    public void SetSearchResults(Playlist[] playlists) => SearchPlaylists = playlists;

    public void SetSearchResults(Album[] albums) => SearchAlbums = albums;

    public void SetSearchResults(Artist[] artists) => SearchSingers = artists;

    public void SetPlaylistSongs(Song[] songs)
    {
        PlaylistSongs.Set(ToTracks(songs));
        RebuildPlaylistView();
        if (OpenPlaylist is not { } open || open.Covers.Length > 0) return;
        string cover = "";
        foreach (var song in songs)
        {
            if (song.Cover.Length == 0) continue;
            cover = song.Cover;
            break;
        }
        if (cover.Length == 0) return;
        var ids = new string[songs.Length];
        for (int i = 0; i < songs.Length; i++) ids[i] = songs[i].Id;
        var updated = open with { Covers = [cover], SongIds = ids };
        OpenPlaylist = updated;
        for (int i = 0; i < Mine.Length; i++)
            if (Mine[i].Id == updated.Id) Mine[i] = updated;
        _favoriteList = null;
    }

    
    public void SetPlaylistCover(string id, string cover)
    {
        if (id.Length == 0 || cover.Length == 0) return;
        bool changed = false;
        for (int i = 0; i < Mine.Length; i++)
        {
            if (Mine[i].Id != id || Mine[i].Covers.Length > 0) continue;
            Mine[i] = Mine[i] with { Covers = [cover] };
            changed = true;
        }
        for (int i = 0; i < Playlists.Length; i++)
        {
            if (Playlists[i].Id != id || Playlists[i].Covers.Length > 0) continue;
            Playlists[i] = Playlists[i] with { Covers = [cover] };
            changed = true;
        }
        if (OpenPlaylist is { } open && open.Id == id && open.Covers.Length == 0)
        {
            OpenPlaylist = open with { Covers = [cover] };
            changed = true;
        }
        if (changed)
        {
            _favoriteList = null;
            PlaylistsRevision++;
        }
    }

    public void SetPlaylistSort(int sort)
    {
        sort = Math.Clamp(sort, 0, 3);
        if (PlaylistSort == sort) return;
        PlaylistSort = sort;
        RebuildPlaylistView();
    }

    public void SetPlaylistFilter(string filter)
    {
        filter ??= "";
        if (string.Equals(PlaylistFilter, filter, StringComparison.Ordinal)) return;
        PlaylistFilter = filter;
        RebuildPlaylistView();
    }

    public void ClearPlaylist()
    {
        PlaylistSongs.Clear();
        PlaylistFilter = "";
        PlaylistView.Clear();
        PlaylistSeconds = 0;
    }

    public void AddPlaylistSong(int track)
    {
        if (PlaylistSongs.Add(track)) RebuildPlaylistView();
    }

    public void RemovePlaylistSong(int track)
    {
        if (PlaylistSongs.Remove(track)) RebuildPlaylistView();
    }

    public void RebuildPlaylistView()
    {
        var src = PlaylistSongs.Tracks;
        string keyword = PlaylistFilter.Trim();
        var list = new List<int>(src.Length);
        int seconds = 0;
        for (int i = 0; i < src.Length; i++)
        {
            int track = src[i];
            var song = _songs[track];
            seconds += song.Duration;
            if (keyword.Length > 0
                && song.Title.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0
                && song.Artist.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0
                && song.Album.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            list.Add(track);
        }
        PlaylistSeconds = seconds;
        if (PlaylistSort != 0 && list.Count > 1)
        {
            list.Sort((a, b) =>
            {
                var x = _songs[a];
                var y = _songs[b];
                int primary = PlaylistSort switch
                {
                    1 => string.Compare(x.Title, y.Title, StringComparison.OrdinalIgnoreCase),
                    2 => string.Compare(x.Artist, y.Artist, StringComparison.OrdinalIgnoreCase),
                    _ => string.Compare(x.Album, y.Album, StringComparison.OrdinalIgnoreCase),
                };
                return primary != 0 ? primary : string.Compare(x.Title, y.Title, StringComparison.OrdinalIgnoreCase);
            });
        }
        PlaylistView.Set(list.ToArray());
    }

    public void SetFmSongs(Song[] songs)
    {
        FmSongs.Set(ToTracks(songs));
        FmLoaded = true;
    }

    public void SetAlbumSongs(Song[] songs) => AlbumSongs.Set(ToTracks(songs));

    public void SetArtistDetail(ArtistDetail detail)
    {
        OpenArtist = detail.Artist;
        ArtistAlbums = detail.Albums;
        ArtistSongs.Set(ToTracks(detail.Songs));
        _artistSummaryId = "";
    }

    private string _artistSummary = "";
    private string _artistSummaryId = "";
    private string _artistSummaryBirthday = "";
    private int _artistSummarySongs = -1;
    private int _artistSummaryAlbums = -1;

    public string ArtistSummary(Artist? artist)
    {
        string id = artist?.Id ?? "";
        string birthday = artist?.Birthday ?? "";
        if (_artistSummarySongs == ArtistSongs.Count && _artistSummaryAlbums == ArtistAlbums.Length
            && _artistSummaryId == id && _artistSummaryBirthday == birthday)
            return _artistSummary;
        _artistSummaryId = id;
        _artistSummaryBirthday = birthday;
        _artistSummarySongs = ArtistSongs.Count;
        _artistSummaryAlbums = ArtistAlbums.Length;
        _artistSummary = birthday.Length > 0
            ? $"生日 {birthday} · {ArtistSongs.Count} 首 · {ArtistAlbums.Length} 张专辑"
            : $"{ArtistSongs.Count} 首 · {ArtistAlbums.Length} 张专辑";
        return _artistSummary;
    }

    public string SearchSourceLabel
        => SearchKeyword.Length > 0 ? $"搜索 · {SearchKeyword}" : "搜索结果";

    public string PlaylistSourceLabel
    {
        get
        {
            string name = OpenPlaylist?.Name ?? "";
            return name.Length > 0 ? name : "歌单";
        }
    }

    public string ArtistSourceLabel
    {
        get
        {
            string name = OpenArtist?.Name ?? "";
            return name.Length > 0 ? name : "歌手";
        }
    }

    public string AlbumSourceLabel
    {
        get
        {
            string name = OpenAlbum?.Name ?? "";
            return name.Length > 0 ? name : "专辑";
        }
    }

    public string FmSourceLabel => "私人 FM";

    private int[] ToTracks(Song[] songs)
    {
        var tracks = new int[songs.Length];
        for (int i = 0; i < songs.Length; i++) tracks[i] = AddSong(songs[i]);
        return tracks;
    }

}
