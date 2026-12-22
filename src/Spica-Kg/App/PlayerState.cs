using System;
using System.Collections.Generic;
using SpicaKg.Backend;
using SpicaKg.Playback;

namespace SpicaKg.App;

public enum Page { Daily, Discover, RecommendedPlaylists, History, Playlists, Now, Search, Playlist, Album, Artist, Fm, Settings }
public enum SearchKind { Song, Playlist, Album, Singer }
public enum PlayMode { Loop, Single, Shuffle, Sequential }


public readonly record struct TasteArtist(string Id, string Name, int Weight);


public sealed class SongList
{
    private int[] _tracks = new int[32];

    public int Count { get; private set; }
    public int Selected = -1;

    public int this[int index] => _tracks[index];
    public ReadOnlySpan<int> Tracks => _tracks.AsSpan(0, Count);

    public void Set(ReadOnlySpan<int> tracks)
    {
        if (_tracks.Length < tracks.Length) _tracks = new int[Math.Max(tracks.Length, _tracks.Length * 2)];
        tracks.CopyTo(_tracks);
        Count = tracks.Length;
        Selected = -1;
    }

    public void Clear()
    {
        Count = 0;
        Selected = -1;
    }

    public int IndexOf(int track)
    {
        for (int i = 0; i < Count; i++)
            if (_tracks[i] == track) return i;
        return -1;
    }

    public bool Add(int track)
    {
        if (IndexOf(track) >= 0) return false;
        if (Count == _tracks.Length) Array.Resize(ref _tracks, _tracks.Length * 2);
        _tracks[Count++] = track;
        return true;
    }

    public bool Remove(int track)
    {
        int at = IndexOf(track);
        if (at < 0) return false;
        if (at + 1 < Count) Array.Copy(_tracks, at + 1, _tracks, at, Count - at - 1);
        Count--;
        if (Selected == at) Selected = -1;
        else if (Selected > at) Selected--;
        return true;
    }
}




public sealed partial class PlayerState
{
    private const int MaxHistory = 200;

    public Page Page = Page.Daily;

    private readonly PlaybackQueueState _queue = new();
    public int Playing => _queue.Playing;
    public float Volume = 0.72f;
    public PlayMode Mode => _queue.Mode;

    public int Filter;                  
    public int RecommendedSort;         
    public string RecommendedTag = "";  
    public string RecommendedFilter = ""; 
    public string Search = "";          
    public int DiscoverCardIndex;
    public int DiscoverBlindBoxIndex;
    public int DiscoverBlindTagIndex;
    public int DiscoverNewSongTab;
    public string DiscoverPlaylistTag = "";
    public bool DiscoverDetailOpen;
    public string DiscoverDetailTitle = "";
    public int[] DiscoverDetailTracks { get; private set; } = [];

    public float LyricBias;             

    public float RestoredPosition { get; private set; }

    
    private readonly PlaybackClock? _clock;
    public float Position => _clock?.Position ?? 0f;
    public bool IsPlaying => _clock?.IsPlaying ?? false;
    public bool Loading => _clock?.Loading ?? false;

    public string DailyDate { get; }
    public string DailyTitle { get; }
    public string DailyCover { get; }
    public Playlist[] Playlists { get; private set; }
    public int PlaylistsRevision { get; private set; }
    public Playlist[] Mine { get; private set; }
    public Rank[] Ranks { get; private set; }
    public DiscoverCard[] DiscoverCards { get; private set; } = [];
    public int[][] DiscoverCardTracks { get; private set; } = [];
    public DiscoverBlindBox[] DiscoverBlindBoxes { get; private set; } = [];
    public int[][][] DiscoverBlindTracks { get; private set; } = [];
    public DiscoverNewSongs[] DiscoverNewSongs { get; private set; } = [];
    public int[][] DiscoverNewSongTracks { get; private set; } = [];
    public Album[] DiscoverAlbums { get; private set; } = [];

    
    private TasteArtist[]? _topArtists;
    public TasteArtist[] TopArtists => _topArtists ??= BuildTopArtists();

    
    public readonly SongList Daily = new();            
    public readonly SongList History = new();          
    public int HistoryRange;                           
    public string HistoryFilter = "";                  
    public string HistorySummary = "";                 
    public readonly SongList SearchResults = new();
    public readonly SongList PlaylistSongs = new();
    public readonly SongList PlaylistView = new();      
    public int PlaylistSort;                            
    public string PlaylistFilter = "";                  
    public int PlaylistSeconds;                         
    public readonly SongList FmSongs = new();
    public int FmMode;                                  
    public bool FmLoaded;
    public bool FmLoading;
    public string? FmError;
    public readonly SongList AlbumSongs = new();
    public readonly SongList ArtistSongs = new();
    public Playlist? OpenPlaylist;                     
    public Album? OpenAlbum;                           
    public string AlbumId = "";
    public bool AlbumLoading;
    public string? AlbumError;
    public Artist? OpenArtist;                         
    public Album[] ArtistAlbums = [];
    public string ArtistId = "";
    public int ArtistTab;                              
    public bool ArtistLoading;
    public string? ArtistError;
    public string SearchKeyword = "";                  
    public SearchKind SearchKind = SearchKind.Song;
    public Playlist[] SearchPlaylists = [];
    public Album[] SearchAlbums = [];
    public Artist[] SearchSingers = [];
    public bool SearchLoading;
    public string? SearchError;
    public bool PlaylistLoading;
    public string? PlaylistError;

    private readonly List<Song> _songs = new();
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    private string _lyricsSongId = "";
    private LyricLine[]? _lyricsLines;
    private readonly HashSet<string> _liked;
    private readonly HashSet<string> _favorites;     
    private readonly HashSet<string> _favoriteAlbums; 
    private Playlist[]? _favoriteList;
    private readonly int[] _daily;                     
    private readonly List<HistoryEntry> _history = new();
    private string[] _historyTimes = [];              
    private int[] _historyGroups = [];                
    private string[] _historyLabels = [];             
    private int _historyGroupCount;
    
    private static readonly Song None = new("", "未在播放", "", "", 0, "", "", "", "", 0, false);

    
    public static readonly PlayerState Empty = new(
        new Catalog([], [], [], [], [], [], new Dictionary<string, LyricLine[]>()),
        new DailyRecommend("", "", []));

    public PlayerState(Catalog catalog, DailyRecommend daily, LocalState? local = null,
        PlaybackClock? clock = null)
    {
        _clock = clock;
        foreach (var song in catalog.Songs) AddSong(song);

        Playlists = catalog.Playlists;
        Mine = catalog.Mine;
        Ranks = catalog.Ranks;
        _liked = new HashSet<string>(catalog.LikedSongIds, StringComparer.Ordinal);
        _favorites = new HashSet<string>(local?.FavoritePlaylists ?? [], StringComparer.Ordinal);
        _favoriteAlbums = new HashSet<string>(local?.FavoriteAlbums ?? [], StringComparer.Ordinal);
        if (catalog.CollectedAlbumIds is { } collectedAlbums)
            foreach (string id in collectedAlbums) _favoriteAlbums.Add(id);
        
        foreach (var mine in Mine)
            for (int i = 0; i < Playlists.Length; i++)
                if (Playlists[i].Id == mine.Id) { _favorites.Add(mine.Id); break; }

        DailyDate = daily.Date;
        DailyTitle = daily.Title;
        DailyCover = daily.Cover;
        _daily = new int[daily.Songs.Length];
        for (int i = 0; i < daily.Songs.Length; i++) _daily[i] = AddSong(daily.Songs[i]);


        
        for (int i = catalog.History.Length - 1; i >= 0; i--) InsertHistory(catalog.History[i].Song, catalog.History[i].PlayedAt);
        if (local is not null)
        {
            _queue.Mode = local.Mode;
            Volume = local.Volume;
            PlaylistSort = local.PlaylistSort;
            foreach (string id in local.LikedIds) _liked.Add(id);
            for (int i = local.History.Length - 1; i >= 0; i--)
            {
                var entry = local.History[i];
                if (entry?.Song is not null) InsertHistory(entry.Song, entry.PlayedAt, refresh: false);
            }
        }
        SyncHistory();

        float restoredPosition = 0f;
        if (local?.Playback is { } snapshot && TryRestorePlayback(snapshot, out restoredPosition))
        {
            if (Playing >= 0)
            {
                float duration = _songs[Playing].Duration;
                RestoredPosition = Math.Clamp(restoredPosition, 0f,
                    duration > 0f ? duration : MathF.Max(0f, restoredPosition));
            }
        }
        else
        {
            _queue.ResetPlayback();
        }

        if (Playing >= 0 && _songs[Playing].Id.Length > 0
            && catalog.Lyrics.TryGetValue(_songs[Playing].Id, out var catalogLines)
            && catalogLines.Length > 0)
        {
            _lyricsSongId = _songs[Playing].Id;
            _lyricsLines = catalogLines;
        }

        RebuildVisible();
    }

    

    public void SetUserPlaylists(Playlist[] mine)
    {
        Mine = mine ?? [];
        SyncMineFavorites();
    }

    public void SetRecommendedPlaylists(Playlist[] playlists)
    {
        Playlists = playlists ?? [];
        PlaylistsRevision++;
        SyncMineFavorites();
    }

    private void SyncMineFavorites()
    {
        
        for (int i = 0; i < Mine.Length; i++)
            for (int j = 0; j < Playlists.Length; j++)
                if (Playlists[j].Id == Mine[i].Id) { _favorites.Add(Mine[i].Id); break; }
        _favoriteList = null;
    }

    public void SetLikedSongIds(string[] ids)
    {
        for (int i = 0; i < ids.Length; i++)
            if (ids[i].Length > 0) _liked.Add(ids[i]);
        _topArtists = null;
    }

    public void SetDiscoverFeed(DiscoverFeed feed)
    {
        DiscoverCards = feed.Cards ?? [];
        DiscoverCardTracks = new int[DiscoverCards.Length][];
        for (int i = 0; i < DiscoverCards.Length; i++)
            DiscoverCardTracks[i] = TracksOfSongs(DiscoverCards[i].Songs);
        DiscoverCardIndex = 0;

        DiscoverBlindBoxes = feed.BlindBoxes ?? [];
        DiscoverBlindTracks = new int[DiscoverBlindBoxes.Length][][];
        for (int b = 0; b < DiscoverBlindBoxes.Length; b++)
        {
            var tags = DiscoverBlindBoxes[b].Tags ?? [];
            DiscoverBlindTracks[b] = new int[tags.Length][];
            for (int t = 0; t < tags.Length; t++)
                DiscoverBlindTracks[b][t] = TracksOfSongs(tags[t].Songs);
        }
        DiscoverBlindBoxIndex = 0;
        DiscoverBlindTagIndex = 0;

        DiscoverNewSongs = feed.NewSongs ?? [];
        DiscoverNewSongTracks = new int[DiscoverNewSongs.Length][];
        for (int i = 0; i < DiscoverNewSongs.Length; i++)
            DiscoverNewSongTracks[i] = TracksOfSongs(DiscoverNewSongs[i].Songs);
        DiscoverNewSongTab = 0;

        DiscoverAlbums = feed.Albums ?? [];
        CloseDiscoverDetail();
    }

    private int[] TracksOfSongs(Song[]? songs)
    {
        if (songs is null || songs.Length == 0) return [];
        var tracks = new int[songs.Length];
        for (int i = 0; i < songs.Length; i++) tracks[i] = AddSong(songs[i]);
        return tracks;
    }

    public int[] DiscoverCardTracksAt(int index)
        => (uint)index < (uint)DiscoverCardTracks.Length ? DiscoverCardTracks[index] : [];

    public DiscoverBlindTag[] DiscoverBlindTagsAt(int box)
        => (uint)box < (uint)DiscoverBlindBoxes.Length ? DiscoverBlindBoxes[box].Tags ?? [] : [];

    public int[] DiscoverBlindTracksAt(int box, int tag)
    {
        if ((uint)box >= (uint)DiscoverBlindTracks.Length) return [];
        var tags = DiscoverBlindTracks[box];
        return (uint)tag < (uint)tags.Length ? tags[tag] : [];
    }

    public int[] DiscoverNewSongTracksAt(int tab)
        => (uint)tab < (uint)DiscoverNewSongTracks.Length ? DiscoverNewSongTracks[tab] : [];

    public void OpenDiscoverDetail(string title, ReadOnlySpan<int> tracks)
    {
        DiscoverDetailOpen = true;
        DiscoverDetailTitle = title;
        DiscoverDetailTracks = tracks.ToArray();
    }

    public void CloseDiscoverDetail()
    {
        DiscoverDetailOpen = false;
        DiscoverDetailTitle = "";
        DiscoverDetailTracks = [];
    }

    public void SetRanks(RankData data)
    {
        for (int i = 0; i < data.Songs.Length; i++) AddSong(data.Songs[i]);
        Ranks = data.Ranks ?? [];
    }

    
    public void AppendRanks(RankData data)
    {
        for (int i = 0; i < data.Songs.Length; i++) AddSong(data.Songs[i]);
        var more = data.Ranks;
        if (more.Length == 0) return;
        int add = 0;
        for (int i = 0; i < more.Length; i++)
            if (!HasRank(more[i].Name)) add++;
        if (add == 0) return;

        var next = new Rank[Ranks.Length + add];
        Ranks.CopyTo(next, 0);
        int at = Ranks.Length;
        for (int i = 0; i < more.Length; i++)
        {
            var rank = more[i];
            if (HasRank(rank.Name)) continue;
            bool dup = false;
            for (int j = Ranks.Length; j < at; j++)
                if (string.Equals(next[j].Name, rank.Name, StringComparison.Ordinal)) { dup = true; break; }
            if (dup) continue;
            next[at++] = rank;
        }
        if (at == Ranks.Length) return;
        if (at < next.Length) Array.Resize(ref next, at);
        Ranks = next;
    }

    private bool HasRank(string name)
    {
        for (int i = 0; i < Ranks.Length; i++)
            if (string.Equals(Ranks[i].Name, name, StringComparison.Ordinal)) return true;
        return false;
    }

    public void SetCloudHistory(HistoryEntry[] entries)
    {
        if (entries.Length == 0) return;
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            int track = AddSong(entry.Song);
            for (int j = _history.Count - 1; j >= 0; j--)
                if (string.Equals(_history[j].Song.Id, entry.Song.Id, StringComparison.Ordinal))
                    _history.RemoveAt(j);
            _history.Add(new HistoryEntry(_songs[track], entry.PlayedAt));
        }
        _history.Sort(static (a, b) => b.PlayedAt.CompareTo(a.PlayedAt));
        if (_history.Count > MaxHistory) _history.RemoveRange(MaxHistory, _history.Count - MaxHistory);
        _topArtists = null;
        SyncHistory();
    }

    

    
    public int AddSong(Song song, bool refresh = true)
    {
        if (_index.TryGetValue(song.Id, out int existing))
        {
            if (refresh) RefreshSong(existing, song);
            return existing;
        }
        int index = _songs.Count;
        _songs.Add(song);
        _index[song.Id] = index;
        _topArtists = null;
        return index;
    }

    private void RefreshSong(int track, Song incoming)
    {
        var existing = _songs[track];
        if (incoming == existing) return;
        string title = incoming.Title.Length > 0 && incoming.Title != "未知歌曲"
            ? incoming.Title
            : existing.Title;
        string Pick(string value, string fallback) => value.Length > 0 ? value : fallback;
        int incomingRank = QualityTier.SongRank(incoming.Quality);
        int existingRank = QualityTier.SongRank(existing.Quality);
        bool useIncomingAudio = incomingRank > existingRank
            || (incomingRank == existingRank && incoming.Quality.Length > 0);
        string quality = useIncomingAudio ? Pick(incoming.Quality, existing.Quality) : existing.Quality;
        string source = useIncomingAudio ? Pick(incoming.Source, existing.Source) : existing.Source;
        var merged = new Song(
            existing.Id,
            title,
            Pick(incoming.Artist, existing.Artist),
            Pick(incoming.Album, existing.Album),
            incoming.Duration > 0 ? incoming.Duration : existing.Duration,
            Pick(incoming.Cover, existing.Cover),
            quality,
            Pick(incoming.Reason, existing.Reason),
            Pick(incoming.Group, existing.Group),
            incoming.Bpm != 0 ? incoming.Bpm : existing.Bpm,
            incoming.Vip || existing.Vip,
            source,
            Pick(incoming.AlbumId, existing.AlbumId),
            Pick(incoming.ArtistId, existing.ArtistId));
        if (merged == existing) return;
        _songs[track] = merged;
        for (int i = 0; i < _history.Count; i++)
        {
            var entry = _history[i];
            if (string.Equals(entry.Song.Id, merged.Id, StringComparison.Ordinal))
                _history[i] = new HistoryEntry(merged, entry.PlayedAt);
        }
        _topArtists = null;
        _fallback = null;
        _fallbackSong = -1;
    }

    public int SongCount => _songs.Count;
    public Song this[int index] => _songs[index];
    public Song Current => Playing >= 0 ? _songs[Playing] : None;
    public int IndexOf(string id) => id.Length > 0 && _index.TryGetValue(id, out int i) ? i : -1;

    public void AddMine(Playlist playlist)
    {
        if (playlist.Id.Length == 0) return;
        for (int i = 0; i < Mine.Length; i++)
            if (Mine[i].Id == playlist.Id) return;
        var next = new Playlist[Mine.Length + 1];
        Mine.CopyTo(next, 0);
        next[^1] = playlist;
        Mine = next;
    }

    public void RemoveMine(string id)
    {
        if (id.Length == 0) return;
        _favorites.Remove(id);
        _favoriteList = null;
        int at = -1;
        for (int i = 0; i < Mine.Length; i++)
            if (Mine[i].Id == id) { at = i; break; }
        if (at < 0) return;
        var next = new Playlist[Mine.Length - 1];
        if (at > 0) Array.Copy(Mine, 0, next, 0, at);
        if (at + 1 < Mine.Length) Array.Copy(Mine, at + 1, next, at, Mine.Length - at - 1);
        Mine = next;
    }

    
    public int[] TracksOf(string[] ids)
    {
        var tracks = new List<int>(ids.Length);
        foreach (string id in ids)
        {
            int i = IndexOf(id);
            if (i >= 0) tracks.Add(i);
        }
        return tracks.ToArray();
    }
}
