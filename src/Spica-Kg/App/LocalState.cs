using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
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
    
    public bool? ThemeLight { get; init; }

    
    public string LastSongId { get; init; } = "";
    public Song? LastSong { get; init; }
    public float LastPosition { get; init; }
    
    public Song[] QueueSongs { get; init; } = [];

    
    public bool DesktopLyrics { get; init; }
    public bool DesktopLyricsLocked { get; init; }
    public int DesktopLyricsX { get; init; } = -1;
    public int DesktopLyricsY { get; init; } = -1;
    public float DesktopLyricsFontSize { get; init; } = DesktopLyricsFont.DefaultSize;
    public bool DesktopLyricsTranslation { get; init; } = true;

    
    public string CheckInDay { get; init; } = "";
    public string CheckInUserId { get; init; } = "";
    public string CheckInResult { get; init; } = "";

    public static readonly LocalState Empty = new([], [], PlayMode.Loop, 0.72f);
}

public interface ILocalStateStore
{
    LocalState Load();
    void Save(LocalState state);
}

public sealed class FileLocalStateStore : ILocalStateStore
{
    
    
    private const int SchemaVersion = 3;
    private readonly string _path;
    private readonly bool _forceEmpty;

    public FileLocalStateStore(string? path = null, bool forceEmpty = false)
        => (_path, _forceEmpty) = (path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".spica-kg", "state.json"), forceEmpty);

    public LocalState Load()
    {
        try
        {
            if (_forceEmpty || !File.Exists(_path)) return LocalState.Empty;
            var stored = JsonSerializer.Deserialize(File.ReadAllText(_path),
                StoredLocalStateJsonContext.Default.StoredLocalState);
            if (stored is null || stored.Version != SchemaVersion || stored.Data is null)
            {
                ArchiveLegacy();
                return LocalState.Empty;
            }
            var state = stored.Data;
            
            return state with
            {
                History = state.History ?? [],
                LikedIds = state.LikedIds ?? [],
                FavoritePlaylists = state.FavoritePlaylists ?? [],
                FavoriteAlbums = state.FavoriteAlbums ?? [],
                SearchHistory = state.SearchHistory ?? [],
                QueueSongs = state.QueueSongs ?? [],
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[State] load failed: {ex.Message}");
            return LocalState.Empty;
        }
    }

    public void Save(LocalState state)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_path);
            if (dir is not null) Directory.CreateDirectory(dir);
            
            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(
                new StoredLocalState { Version = SchemaVersion, Data = state },
                StoredLocalStateJsonContext.Default.StoredLocalState));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[State] save failed: {ex.Message}");
        }
    }

    private void ArchiveLegacy()
    {
        try { File.Move(_path, _path + ".legacy-v1", overwrite: true); }
        catch (Exception ex) { Console.Error.WriteLine($"[State] archive legacy failed: {ex.Message}"); }
    }
}


public sealed class MemoryLocalStateStore : ILocalStateStore
{
    private LocalState _state = LocalState.Empty;

    public LocalState Load() => _state;
    public void Save(LocalState state) => _state = state;
}

[JsonSerializable(typeof(StoredLocalState))]
internal partial class StoredLocalStateJsonContext : JsonSerializerContext
{
}


internal sealed class StoredLocalState
{
    public int Version { get; set; }
    public LocalState? Data { get; set; }
}
