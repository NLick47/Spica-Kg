using System;
using System.Collections.Generic;
using SpicaKg.Backend;
using SpicaKg.Playback;

namespace SpicaKg.App;

public sealed partial class PlayerState
{
    

    
    
    private static string LikeKey(in Song song) => song.Source.Length > 0 ? song.Source : song.Id;

    public bool IsLiked(int song) => (uint)song < (uint)_songs.Count && _liked.Contains(LikeKey(_songs[song]));

    
    public bool SetLiked(int song, bool liked)
    {
        if ((uint)song >= (uint)_songs.Count) return false;
        string key = LikeKey(_songs[song]);
        if (liked) _liked.Add(key);
        else _liked.Remove(key);
        _topArtists = null;
        return liked;
    }

    private TasteArtist[] BuildTopArtists()
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        void AddArt(in Song song, int weight)
        {
            if (song.ArtistId.Length == 0 || song.Artist.Length == 0) return;
            counts.TryGetValue(song.ArtistId, out int count);
            counts[song.ArtistId] = count + weight;
            names[song.ArtistId] = song.Artist;
        }
        for (int i = 0; i < _history.Count; i++) AddArt(_history[i].Song, i < 4 ? 2 : 1);
        for (int i = 0; i < _songs.Count; i++)
        {
            var song = _songs[i];
            if (_liked.Contains(LikeKey(song))) AddArt(song, 2);
        }
        if (counts.Count == 0) return [];
        var list = new List<TasteArtist>(counts.Count);
        foreach (var pair in counts)
            list.Add(new TasteArtist(pair.Key, names[pair.Key], pair.Value));
        list.Sort(static (a, b) =>
        {
            int byWeight = b.Weight.CompareTo(a.Weight);
            return byWeight != 0 ? byWeight : string.CompareOrdinal(a.Name, b.Name);
        });
        const int Max = 5;
        return list.GetRange(0, Math.Min(Max, list.Count)).ToArray();
    }

    
    public bool ToggleLike(int song) => SetLiked(song, !IsLiked(song));

    
    public bool IsOwnPlaylist(Playlist playlist)
    {
        if (playlist.Name == "我喜欢") return false;
        for (int i = 0; i < Mine.Length; i++)
            if (Mine[i].Id == playlist.Id) return true;
        return false;
    }

    public string[] LikedIds
    {
        get
        {
            var ids = new string[_liked.Count];
            _liked.CopyTo(ids);
            return ids;
        }
    }

    

    public bool IsFavorite(Playlist playlist) => _favorites.Contains(playlist.Id);

    public bool SetFavorite(string id, bool on)
    {
        _favoriteList = null;
        if (on) _favorites.Add(id);
        else _favorites.Remove(id);
        return on;
    }

    
    public bool ToggleFavorite(Playlist playlist) => SetFavorite(playlist.Id, !IsFavorite(playlist));

    public string[] FavoriteIds
    {
        get
        {
            var ids = new string[_favorites.Count];
            _favorites.CopyTo(ids);
            return ids;
        }
    }

    public bool IsFavoriteAlbum(Album album) => _favoriteAlbums.Contains(album.Id);

    public bool SetFavoriteAlbum(string id, bool on)
    {
        if (on) _favoriteAlbums.Add(id);
        else _favoriteAlbums.Remove(id);
        return on;
    }

    public string[] FavoriteAlbumIds
    {
        get
        {
            var ids = new string[_favoriteAlbums.Count];
            _favoriteAlbums.CopyTo(ids);
            return ids;
        }
    }

    
    public Playlist[] FavoritePlaylists => _favoriteList ??= BuildFavorites();

    private Playlist[] BuildFavorites()
    {
        var list = new List<Playlist>();
        foreach (var p in Playlists) if (_favorites.Contains(p.Id)) list.Add(p);
        foreach (var p in Mine) if (_favorites.Contains(p.Id)) list.Add(p);
        return list.ToArray();
    }

    

    public bool HasGroups { get; private set; }

    
    public void RebuildVisible()
    {
        string group = Filter switch { 1 => "acg", 2 => "cn", 3 => "inst", _ => "" };
        bool anyGroup = false;
        int n = 0;
        var tracks = new int[_daily.Length];
        foreach (int track in _daily)
        {
            var song = _songs[track];
            if (song.Group.Length > 0) anyGroup = true;
            if (group.Length > 0 && !string.Equals(song.Group, group, StringComparison.OrdinalIgnoreCase)) continue;
            tracks[n++] = track;
        }
        Daily.Set(tracks.AsSpan(0, n));
        HasGroups = anyGroup;
    }

    public ReadOnlySpan<int> FullDailyTracks => _daily;

}
