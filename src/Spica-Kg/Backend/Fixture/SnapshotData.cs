using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace SpicaKg.Backend.Fixture;

public sealed class SnapshotData
{
    public const string CurrentVersion = "3";

    public string Version { get; set; } = CurrentVersion;
    public string CapturedAt { get; set; } = "";
    public string BackendName { get; set; } = "";

    public Catalog Catalog { get; set; } = new([], [], [], [], [], [], new Dictionary<string, LyricLine[]>());
    public DailyRecommend Daily { get; set; } = new("", "", []);
    public DiscoverFeed Discover { get; set; } = new([], [], [], []);
    public QrLoginTicket Qr { get; set; } = new("", 0, "");

    
    public Dictionary<string, LyricLine[]> Lyrics { get; set; } = new(StringComparer.Ordinal);

    
    public Dictionary<string, Song[]> PlaylistSongs { get; set; } = new(StringComparer.Ordinal);

    
    public Dictionary<string, Song[]> Fm { get; set; } = new(StringComparer.Ordinal);

    
    public Dictionary<string, string> Covers { get; set; } = new(StringComparer.Ordinal);

    
    public Dictionary<string, string> PlayUrls { get; set; } = new(StringComparer.Ordinal);

    
    public Dictionary<string, SearchSnapshot> Search { get; set; } = new(StringComparer.Ordinal);

    public string[] HotSearch { get; set; } = [];
}

public sealed class SearchSnapshot
{
    public Song[] Songs { get; set; } = [];
    public Playlist[] Playlists { get; set; } = [];
    public Album[] Albums { get; set; } = [];
    public Artist[] Artists { get; set; } = [];
    public string[] Tips { get; set; } = [];
}

[JsonSerializable(typeof(SnapshotData))]
internal partial class SnapshotJsonContext : JsonSerializerContext
{
}
