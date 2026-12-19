using System;
using System.Collections.Generic;
using SpicaKg.Backend;
using SpicaKg.Playback;

namespace SpicaKg.App;

public enum Page { Daily, Discover, RecommendedPlaylists, History, Playlists, Now, Search, Playlist, Album, Artist, Fm }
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

    public int Playing = -1;            
    public float Volume = 0.72f;
    public PlayMode Mode = PlayMode.Loop;
    public readonly int[] Queue = new int[256];
    public int QueueCount;

    public int Filter;                  
    public int DiscoverChannel;         
    public int RecommendedSort;         
    public string RecommendedTag = "";  
    public string RecommendedFilter = ""; 
    public string Quality = QualityTier.Lossless;   
    public string Search = "";          

    public float LyricBias;             

    
    private readonly PlaybackClock? _clock;
    public float Position => _clock?.Position ?? 0f;
    public bool IsPlaying => _clock?.IsPlaying ?? false;
    public bool Loading => _clock?.Loading ?? false;

    public string DailyDate { get; }
    public string DailyTitle { get; }
    public string DailyCover { get; }
    public Playlist[] Playlists { get; private set; }
    public Playlist[] Mine { get; private set; }
    public Rank[] Ranks { get; private set; }
    public DiscoverChannel[] Channels { get; private set; }
    public int[][] ChannelTracks { get; private set; }   

    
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
    private readonly int[] _played = new int[64];      
    private int _playedCount;
    private int[] _context = Array.Empty<int>();        
    private int[] _contextOriginal = Array.Empty<int>();

    
    private static readonly Song None = new("", "未在播放", "", "", 0, "", "", "", "", 0, false);

    
    public static readonly PlayerState Empty = new(
        new Catalog([], [], [], [], [], [], new Dictionary<string, LyricLine[]>()),
        new DailyRecommend("", "", []));

    public PlayerState(Catalog catalog, DailyRecommend daily, LocalState? local = null,
        DiscoverChannel[]? channels = null, PlaybackClock? clock = null)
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

        Channels = channels ?? [];
        ChannelTracks = new int[Channels.Length][];
        for (int c = 0; c < Channels.Length; c++)
        {
            var songs = Channels[c].Songs;
            var tracks = new int[songs.Length];
            for (int i = 0; i < songs.Length; i++) tracks[i] = AddSong(songs[i]);
            ChannelTracks[c] = tracks;
        }

        
        
        for (int i = catalog.History.Length - 1; i >= 0; i--) InsertHistory(catalog.History[i].Song, catalog.History[i].PlayedAt);
        if (local is not null)
        {
            Mode = local.Mode;
            Volume = local.Volume;
            Quality = QualityTier.Normalize(local.Quality);
            PlaylistSort = local.PlaylistSort;
            foreach (string id in local.LikedIds) _liked.Add(id);
            for (int i = local.History.Length - 1; i >= 0; i--)
            {
                var entry = local.History[i];
                if (entry?.Song is not null) InsertHistory(entry.Song, entry.PlayedAt);
            }
        }
        SyncHistory();

        
        var queued = new List<int>();
        if (local is not null)
        {
            foreach (var song in local.QueueSongs)
            {
                if (song is null) continue;
                int track = AddSong(song);
                if (!queued.Contains(track)) queued.Add(track);
            }
        }
        if (local?.LastSong is { } lastSong) AddSong(lastSong);
        int last = local is null ? -1 : IndexOf(local.LastSongId);
        if (last >= 0)
        {
            Playing = last;
            float duration = _songs[last].Duration;
            float restored = Math.Clamp(local!.LastPosition, 0f, duration > 0f ? duration : local.LastPosition);
            _clock?.Restore(restored);
        }
        else
        {
            _clock?.Reset();
        }
        QueueCount = 0;
        foreach (int track in queued)
        {
            if (track == Playing || QueueCount >= Queue.Length) continue;
            Queue[QueueCount++] = track;
        }
        if (Playing >= 0)
        {
            // 退出恢复时没有保存原始列表，用当前歌和待播队列还原最小上下文，避免导航退回全曲库顺序
            _context = new int[QueueCount + 1];
            _context[0] = Playing;
            for (int i = 0; i < QueueCount; i++) _context[i + 1] = Queue[i];
            _contextOriginal = (int[])_context.Clone();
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

    public void SetChannels(DiscoverChannel[] channels)
    {
        Channels = channels ?? [];
        ChannelTracks = new int[Channels.Length][];
        for (int c = 0; c < Channels.Length; c++)
            ChannelTracks[c] = ChannelTracksOf(Channels[c]);
    }

    
    public void AppendChannels(DiscoverChannel[] more)
    {
        if (more.Length == 0) return;
        int add = 0;
        for (int i = 0; i < more.Length; i++)
            if (!HasChannel(more[i].Id)) add++;
        if (add == 0) return;

        var next = new DiscoverChannel[Channels.Length + add];
        Channels.CopyTo(next, 0);
        var nextTracks = new int[next.Length][];
        for (int i = 0; i < ChannelTracks.Length; i++) nextTracks[i] = ChannelTracks[i];
        int at = Channels.Length;
        for (int i = 0; i < more.Length; i++)
        {
            var ch = more[i];
            if (HasChannel(ch.Id)) continue;
            bool dup = false;
            for (int j = Channels.Length; j < at; j++)
                if (next[j].Id == ch.Id) { dup = true; break; }
            if (dup) continue;
            next[at] = ch;
            nextTracks[at] = ChannelTracksOf(ch);
            at++;
        }
        if (at == Channels.Length) return;
        if (at < next.Length)
        {
            Array.Resize(ref next, at);
            Array.Resize(ref nextTracks, at);
        }
        Channels = next;
        ChannelTracks = nextTracks;
    }

    private bool HasChannel(int id)
    {
        for (int i = 0; i < Channels.Length; i++)
            if (Channels[i].Id == id) return true;
        return false;
    }

    private int[] ChannelTracksOf(DiscoverChannel ch)
    {
        var songs = ch.Songs;
        var tracks = new int[songs.Length];
        for (int i = 0; i < songs.Length; i++) tracks[i] = AddSong(songs[i]);
        return tracks;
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

    

    
    public int AddSong(Song song)
    {
        if (_index.TryGetValue(song.Id, out int existing)) return existing;
        int index = _songs.Count;
        _songs.Add(song);
        _index[song.Id] = index;
        _topArtists = null;
        return index;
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
