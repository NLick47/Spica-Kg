using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using SpicaKg.Backend;

namespace SpicaKg.App;

public sealed record LocalState(HistoryEntry[] History, string[] LikedIds, PlayMode Mode, float Volume)
{
    public string[] FavoritePlaylists { get; init; } = [];
    public string[] FavoriteAlbums { get; init; } = [];
    public string[] SearchHistory { get; init; } = [];
    public bool SidebarCollapsed { get; init; }
    public bool LyricsPanel { get; init; } = true;
    public bool LyricsTranslation { get; init; } = true;
    public string Quality { get; init; } = QualityTier.Lossless;
    public int PlaylistSort { get; init; }
    public string? ThemeId { get; init; }
    public bool CheckUpdates { get; init; } = true;
    public int FrameRateLimit { get; init; }
    public PlaybackSnapshot? Playback { get; init; }
    public bool DesktopLyrics { get; init; }
    public bool TrayLyrics { get; init; } = true;
    public bool DesktopLyricsLocked { get; init; }
    public int DesktopLyricsX { get; init; } = -1;
    public int DesktopLyricsY { get; init; } = -1;
    public float DesktopLyricsFontSize { get; init; } = DesktopLyricsFont.DefaultSize;
    public bool DesktopLyricsTranslation { get; init; } = true;
    public bool MiniAlwaysOnTop { get; init; } = true;
    public bool MiniLyricsVisible { get; init; } = true;
    public int MiniX { get; init; } = -1;
    public int MiniY { get; init; } = -1;
    public string CheckInDay { get; init; } = "";
    public string CheckInUserId { get; init; } = "";
    public string CheckInResult { get; init; } = "";

    public static readonly LocalState Empty = new([], [], PlayMode.Loop, 0.72f);
}

public interface ILocalStateStore
{
    LocalState Load();
    void Save(LocalState state);
    void Flush();
}

public sealed class FileLocalStateStore : ILocalStateStore
{
    private const int SchemaVersion = 6;
    private readonly string _path;
    private readonly string _songsPath;
    private readonly bool _forceEmpty;
    private readonly object _gate = new();
    private LocalState? _pending;
    private bool _writing;
    private Task _writeTask = Task.CompletedTask;
    private Dictionary<string, Song>? _storedSongs;
    private Dictionary<string, Song>? _committedSongs;

    public FileLocalStateStore(string? path = null, bool forceEmpty = false)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".spica-kg", "state.json");
        _songsPath = Path.ChangeExtension(_path, ".songs.json");
        _forceEmpty = forceEmpty;
    }

    public LocalState Load()
    {
        if (_forceEmpty) return LocalState.Empty;
        Flush();
        try
        {
            if (!File.Exists(_path)) return LocalState.Empty;
            var stored = JsonSerializer.Deserialize(File.ReadAllText(_path),
                StoredLocalStateJsonContext.Default.StoredLocalState);
            if (stored is null || stored.Version != SchemaVersion) return LocalState.Empty;
            var songs = new Dictionary<string, Song>(StringComparer.Ordinal);
            if (File.Exists(_songsPath))
            {
                var storedSongs = JsonSerializer.Deserialize(File.ReadAllText(_songsPath),
                    StoredLocalStateJsonContext.Default.StoredSongs);
                if (storedSongs is null || storedSongs.Version != SchemaVersion) return LocalState.Empty;
                if (storedSongs.Songs is not null) songs = storedSongs.Songs;
            }
            return FromStored(stored, songs);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[State] load failed: {ex.Message}");
            return LocalState.Empty;
        }
    }

    public void Save(LocalState state)
    {
        lock (_gate)
        {
            _pending = state;
            if (_writing) return;
            _writing = true;
            _writeTask = Task.Run(WriteLoop);
        }
    }

    public void Flush()
    {
        while (true)
        {
            Task task;
            lock (_gate)
            {
                if (!_writing) return;
                task = _writeTask;
            }
            try
            {
                task.Wait();
            }
            catch
            {
            }
        }
    }

    private void WriteLoop()
    {
        while (true)
        {
            LocalState state;
            lock (_gate)
            {
                if (_pending is null)
                {
                    _writing = false;
                    return;
                }
                state = _pending;
                _pending = null;
            }
            try
            {
                string? dir = Path.GetDirectoryName(_path);
                if (dir is not null) Directory.CreateDirectory(dir);
                var needed = new Dictionary<string, Song>(StringComparer.Ordinal);
                var stored = ToStored(state, needed);
                WriteSongsIfNeeded(needed);
                string temp = _path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(
                    stored, StoredLocalStateJsonContext.Default.StoredLocalState));
                File.Move(temp, _path, overwrite: true);
                _committedSongs = needed;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[State] save failed: {ex.Message}");
            }
        }
    }

    private void WriteSongsIfNeeded(Dictionary<string, Song> needed)
    {
        _storedSongs ??= LoadStoredSongs();
        if (_committedSongs is null)
        {
            var merged = MergeSongs(_storedSongs, needed);
            if (!SongsEqual(merged, _storedSongs)) WriteSongs(merged);
            return;
        }
        if (SongsEqual(needed, _committedSongs) && SongsEqual(_storedSongs, _committedSongs)) return;
        var target = MergeSongs(_committedSongs, needed);
        if (SongsEqual(target, _storedSongs)) return;
        WriteSongs(target);
    }

    private Dictionary<string, Song> LoadStoredSongs()
    {
        try
        {
            if (!File.Exists(_songsPath)) return new Dictionary<string, Song>(StringComparer.Ordinal);
            var stored = JsonSerializer.Deserialize(File.ReadAllText(_songsPath),
                StoredLocalStateJsonContext.Default.StoredSongs);
            if (stored is null || stored.Version != SchemaVersion) return new Dictionary<string, Song>(StringComparer.Ordinal);
            return stored.Songs ?? new Dictionary<string, Song>(StringComparer.Ordinal);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[State] songs load failed: {ex.Message}");
            return new Dictionary<string, Song>(StringComparer.Ordinal);
        }
    }

    private void WriteSongs(Dictionary<string, Song> songs)
    {
        string temp = _songsPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(
            new StoredSongs { Version = SchemaVersion, Songs = songs },
            StoredLocalStateJsonContext.Default.StoredSongs));
        File.Move(temp, _songsPath, overwrite: true);
        _storedSongs = songs;
    }

    private static Dictionary<string, Song> MergeSongs(Dictionary<string, Song> baseline, Dictionary<string, Song> updated)
    {
        var merged = new Dictionary<string, Song>(baseline, StringComparer.Ordinal);
        foreach (var pair in updated) merged[pair.Key] = pair.Value;
        return merged;
    }

    private static bool SongsEqual(Dictionary<string, Song> left, Dictionary<string, Song> right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left.Count != right.Count) return false;
        foreach (var pair in left)
            if (!right.TryGetValue(pair.Key, out var song) || !song.Equals(pair.Value)) return false;
        return true;
    }

    private static StoredLocalState ToStored(LocalState state, Dictionary<string, Song> songs)
    {
        void Keep(Song? song)
        {
            if (song is not null && song.Id.Length > 0) songs[song.Id] = song;
        }

        var history = new List<StoredHistoryEntry>();
        if (state.History is not null)
        {
            foreach (var entry in state.History)
            {
                if (entry?.Song is null) continue;
                Keep(entry.Song);
                history.Add(new StoredHistoryEntry { SongId = entry.Song.Id, PlayedAt = entry.PlayedAt });
            }
        }

        StoredPlayback? playback = null;
        if (state.Playback is { } pb && pb.Songs is not null)
        {
            foreach (var song in pb.Songs) Keep(song);
            string? IdAt(int index)
                => (uint)index < (uint)pb.Songs.Length && pb.Songs[index] is { } song ? song.Id : null;
            string[] MapIds(int[]? indexes)
            {
                if (indexes is null || indexes.Length == 0) return [];
                var list = new List<string>(indexes.Length);
                foreach (int index in indexes)
                {
                    string? id = IdAt(index);
                    if (!string.IsNullOrEmpty(id)) list.Add(id);
                }
                return list.ToArray();
            }
            var manual = new List<StoredQueueEntry>();
            if (pb.ManualQueue is not null)
            {
                foreach (var entry in pb.ManualQueue)
                {
                    string? id = IdAt(entry.Track);
                    if (string.IsNullOrEmpty(id)) continue;
                    manual.Add(new StoredQueueEntry
                    {
                        SongId = id,
                        SuppressContextSlot = entry.SuppressContextSlot,
                    });
                }
            }
            string contextMask = "";
            string[]? contextFallback = null;
            if (!TryEncodeContextMask(pb, out contextMask))
                contextFallback = MapIds(pb.ContextQueue);
            playback = new StoredPlayback
            {
                Playing = IdAt(pb.Playing),
                Source = MapIds(pb.Source),
                Cycle = MapIds(pb.Cycle),
                ManualQueue = manual.ToArray(),
                ContextMask = contextMask,
                ContextFallback = contextFallback,
                Back = MapIds(pb.Back),
                Forward = MapIds(pb.Forward),
                Mode = pb.Mode,
                Position = pb.Position,
                RefillEnabled = pb.RefillEnabled,
                ContextLabel = pb.ContextLabel,
                IsTemporary = pb.IsTemporary,
                ResumeAnchor = IdAt(pb.ResumeAnchor),
            };
        }

        return new StoredLocalState
        {
            Version = SchemaVersion,
            Prefs = new StoredPrefs
            {
                Volume = state.Volume,
                Mode = state.Mode,
                Quality = state.Quality,
                PlaylistSort = state.PlaylistSort,
                ThemeId = state.ThemeId,
                CheckUpdates = state.CheckUpdates,
                FrameRateLimit = state.FrameRateLimit,
                SidebarCollapsed = state.SidebarCollapsed,
                LyricsPanel = state.LyricsPanel,
                LyricsTranslation = state.LyricsTranslation,
                DesktopLyrics = state.DesktopLyrics,
                TrayLyrics = state.TrayLyrics,
                DesktopLyricsLocked = state.DesktopLyricsLocked,
                DesktopLyricsX = state.DesktopLyricsX,
                DesktopLyricsY = state.DesktopLyricsY,
                DesktopLyricsFontSize = state.DesktopLyricsFontSize,
                DesktopLyricsTranslation = state.DesktopLyricsTranslation,
                MiniAlwaysOnTop = state.MiniAlwaysOnTop,
                MiniLyricsVisible = state.MiniLyricsVisible,
                MiniX = state.MiniX,
                MiniY = state.MiniY,
                SearchHistory = state.SearchHistory,
                CheckInDay = state.CheckInDay,
                CheckInUserId = state.CheckInUserId,
                CheckInResult = state.CheckInResult,
            },
            Library = new StoredLibrary
            {
                LikedIds = state.LikedIds,
                FavoritePlaylists = state.FavoritePlaylists,
                FavoriteAlbums = state.FavoriteAlbums,
            },
            History = history.ToArray(),
            Playback = playback,
        };
    }

    private static bool TryEncodeContextMask(PlaybackSnapshot pb, out string mask)
    {
        mask = "";
        if (pb.ContextQueue is null || pb.ContextQueue.Length == 0) return true;
        if (pb.Cycle is null || pb.Cycle.Length == 0) return false;
        var chars = new char[pb.Cycle.Length];
        Array.Fill(chars, '0');
        int start = 0;
        for (int q = 0; q < pb.ContextQueue.Length; q++)
        {
            int slot = pb.ContextQueue[q];
            if (pb.Songs is null || (uint)slot >= (uint)pb.Songs.Length || pb.Songs[slot] is null) continue;
            int at = -1;
            for (int i = start; i < pb.Cycle.Length; i++)
                if (pb.Cycle[i] == slot) { at = i; break; }
            if (at < 0) return false;
            chars[at] = '1';
            start = at + 1;
        }
        mask = new string(chars);
        return true;
    }

    private static LocalState FromStored(StoredLocalState stored, Dictionary<string, Song> songs)
    {
        Song? Find(string? id)
        {
            if (string.IsNullOrEmpty(id) || !songs.TryGetValue(id, out var song)) return null;
            return song;
        }

        var history = new List<HistoryEntry>();
        if (stored.History is not null)
        {
            foreach (var entry in stored.History)
            {
                var song = Find(entry.SongId);
                if (song is not null) history.Add(new HistoryEntry(song, entry.PlayedAt));
            }
        }

        PlaybackSnapshot? playback = null;
        if (stored.Playback is { } pb)
        {
            var pool = new List<Song>();
            var slots = new Dictionary<string, int>(StringComparer.Ordinal);
            void Collect(string? id)
            {
                if (string.IsNullOrEmpty(id) || slots.ContainsKey(id)) return;
                var song = Find(id);
                if (song is null) return;
                slots[id] = pool.Count;
                pool.Add(song);
            }
            if (pb.Source is not null)
                foreach (string id in pb.Source) Collect(id);
            if (pb.Cycle is not null)
                foreach (string id in pb.Cycle) Collect(id);
            if (pb.ManualQueue is not null)
                foreach (var entry in pb.ManualQueue) Collect(entry.SongId);
            if (pb.ContextFallback is not null)
                foreach (string id in pb.ContextFallback) Collect(id);
            if (pb.Back is not null)
                foreach (string id in pb.Back) Collect(id);
            if (pb.Forward is not null)
                foreach (string id in pb.Forward) Collect(id);
            Collect(pb.Playing);
            Collect(pb.ResumeAnchor);

            int Slot(string? id)
                => !string.IsNullOrEmpty(id) && slots.TryGetValue(id, out int slot) ? slot : -1;
            int[] MapSlots(string[]? ids)
            {
                if (ids is null || ids.Length == 0) return [];
                var list = new List<int>(ids.Length);
                foreach (string id in ids)
                {
                    int slot = Slot(id);
                    if (slot >= 0) list.Add(slot);
                }
                return list.ToArray();
            }
            var cycleSlots = new int[pb.Cycle?.Length ?? 0];
            if (pb.Cycle is not null)
                for (int i = 0; i < pb.Cycle.Length; i++) cycleSlots[i] = Slot(pb.Cycle[i]);
            int[] contextQueue;
            if (!string.IsNullOrEmpty(pb.ContextMask))
            {
                var list = new List<int>();
                int count = Math.Min(pb.ContextMask.Length, cycleSlots.Length);
                for (int i = 0; i < count; i++)
                    if (pb.ContextMask[i] == '1' && cycleSlots[i] >= 0) list.Add(cycleSlots[i]);
                contextQueue = list.ToArray();
            }
            else if (pb.ContextFallback is not null)
            {
                contextQueue = MapSlots(pb.ContextFallback);
            }
            else
            {
                contextQueue = [];
            }
            var manual = new List<QueueEntrySnapshot>();
            if (pb.ManualQueue is not null)
            {
                foreach (var entry in pb.ManualQueue)
                {
                    int slot = Slot(entry.SongId);
                    if (slot < 0) continue;
                    manual.Add(new QueueEntrySnapshot(slot, entry.SuppressContextSlot));
                }
            }
            if (pool.Count > 0)
            {
                playback = new PlaybackSnapshot(
                    pool.ToArray(),
                    MapSlots(pb.Source),
                    MapSlots(pb.Cycle),
                    manual.ToArray(),
                    contextQueue,
                    MapSlots(pb.Back),
                    MapSlots(pb.Forward),
                    Slot(pb.Playing),
                    Enum.IsDefined(pb.Mode) ? pb.Mode : PlayMode.Loop,
                    pb.Position,
                    pb.RefillEnabled)
                {
                    ContextLabel = pb.ContextLabel ?? "",
                    IsTemporary = pb.IsTemporary,
                    ResumeAnchor = Slot(pb.ResumeAnchor),
                };
            }
        }

        var prefs = stored.Prefs ?? new StoredPrefs();
        var library = stored.Library ?? new StoredLibrary();
        static string? ResolveThemeId(StoredPrefs prefs)
        {
            if (!string.IsNullOrWhiteSpace(prefs.ThemeId)) return prefs.ThemeId;
            return prefs.ThemeLight switch
            {
                true => AppThemes.Light,
                false => AppThemes.Dark,
                _ => null,
            };
        }
        return new LocalState(history.ToArray(), library.LikedIds ?? [], prefs.Mode, prefs.Volume)
        {
            FavoritePlaylists = library.FavoritePlaylists ?? [],
            FavoriteAlbums = library.FavoriteAlbums ?? [],
            SearchHistory = prefs.SearchHistory ?? [],
            SidebarCollapsed = prefs.SidebarCollapsed,
            LyricsPanel = prefs.LyricsPanel,
            LyricsTranslation = prefs.LyricsTranslation,
            Quality = prefs.Quality ?? QualityTier.Lossless,
            PlaylistSort = prefs.PlaylistSort,
            ThemeId = ResolveThemeId(prefs),
            CheckUpdates = prefs.CheckUpdates,
            FrameRateLimit = prefs.FrameRateLimit,
            Playback = playback,
            DesktopLyrics = prefs.DesktopLyrics,
            TrayLyrics = prefs.TrayLyrics,
            DesktopLyricsLocked = prefs.DesktopLyricsLocked,
            DesktopLyricsX = prefs.DesktopLyricsX,
            DesktopLyricsY = prefs.DesktopLyricsY,
            DesktopLyricsFontSize = prefs.DesktopLyricsFontSize,
            DesktopLyricsTranslation = prefs.DesktopLyricsTranslation,
            MiniAlwaysOnTop = prefs.MiniAlwaysOnTop,
            MiniLyricsVisible = prefs.MiniLyricsVisible,
            MiniX = prefs.MiniX,
            MiniY = prefs.MiniY,
            CheckInDay = prefs.CheckInDay ?? "",
            CheckInUserId = prefs.CheckInUserId ?? "",
            CheckInResult = prefs.CheckInResult ?? "",
        };
    }
}

public sealed class MemoryLocalStateStore : ILocalStateStore
{
    private LocalState _state = LocalState.Empty;

    public LocalState Load() => _state;
    public void Save(LocalState state) => _state = state;
    public void Flush()
    {
    }
}

[JsonSerializable(typeof(StoredLocalState))]
[JsonSerializable(typeof(StoredSongs))]
internal partial class StoredLocalStateJsonContext : JsonSerializerContext
{
}

internal sealed class StoredLocalState
{
    public int Version { get; set; }
    public StoredPrefs? Prefs { get; set; }
    public StoredLibrary? Library { get; set; }
    public StoredHistoryEntry[]? History { get; set; }
    public StoredPlayback? Playback { get; set; }
}

internal sealed class StoredSongs
{
    public int Version { get; set; }
    public Dictionary<string, Song>? Songs { get; set; }
}

internal sealed class StoredPrefs
{
    public float Volume { get; set; } = 0.72f;
    public PlayMode Mode { get; set; } = PlayMode.Loop;
    public string? Quality { get; set; } = QualityTier.Lossless;
    public int PlaylistSort { get; set; }
    public string? ThemeId { get; set; }
    // 旧版状态迁移：v6 早期文件可能只有 ThemeLight 布尔值，读取时映射到命名主题 Id，不再写回。
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ThemeLight { get; set; }
    public bool CheckUpdates { get; set; } = true;
    public int FrameRateLimit { get; set; }
    public bool SidebarCollapsed { get; set; }
    public bool LyricsPanel { get; set; } = true;
    public bool LyricsTranslation { get; set; } = true;
    public bool DesktopLyrics { get; set; }
    public bool TrayLyrics { get; set; } = true;
    public bool DesktopLyricsLocked { get; set; }
    public int DesktopLyricsX { get; set; } = -1;
    public int DesktopLyricsY { get; set; } = -1;
    public float DesktopLyricsFontSize { get; set; } = DesktopLyricsFont.DefaultSize;
    public bool DesktopLyricsTranslation { get; set; } = true;
    public bool MiniAlwaysOnTop { get; set; } = true;
    public bool MiniLyricsVisible { get; set; } = true;
    public int MiniX { get; set; } = -1;
    public int MiniY { get; set; } = -1;
    public string[]? SearchHistory { get; set; }
    public string? CheckInDay { get; set; } = "";
    public string? CheckInUserId { get; set; } = "";
    public string? CheckInResult { get; set; } = "";
}

internal sealed class StoredLibrary
{
    public string[]? LikedIds { get; set; }
    public string[]? FavoritePlaylists { get; set; }
    public string[]? FavoriteAlbums { get; set; }
}

internal sealed class StoredHistoryEntry
{
    public string SongId { get; set; } = "";
    public DateTimeOffset PlayedAt { get; set; }
}

internal sealed class StoredQueueEntry
{
    public string SongId { get; set; } = "";
    public bool SuppressContextSlot { get; set; }
}

internal sealed class StoredPlayback
{
    public string? Playing { get; set; }
    public string[]? Source { get; set; }
    public string[]? Cycle { get; set; }
    public StoredQueueEntry[]? ManualQueue { get; set; }
    public string? ContextMask { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? ContextFallback { get; set; }
    public string[]? Back { get; set; }
    public string[]? Forward { get; set; }
    public PlayMode Mode { get; set; }
    public float Position { get; set; }
    public bool RefillEnabled { get; set; }
    public string? ContextLabel { get; set; } = "";
    public bool IsTemporary { get; set; }
    public string? ResumeAnchor { get; set; }
}
