using System;
using System.Threading;
using System.Threading.Tasks;
namespace SpicaKg.Backend;





public readonly record struct PlayUrlResult(string Url, string ActualQuality)
{
    public double SourceOffsetSeconds { get; init; }
}

public interface ICoverCacheControl
{
    bool CoverCacheEnabled { get; }
    int CoverCacheLimitMB { get; }
    bool SetCoverCache(bool enabled, int maxMB);
    int ClearCoverCache();
}

public interface IMusicBackend
{
    string Name { get; }

    
    Task<QrLoginTicket> CreateQrLoginAsync(CancellationToken ct = default);
    Task<QrLoginStatus> PollQrLoginAsync(string key, CancellationToken ct = default);

    
    Task<AuthSession?> RestoreAsync(AuthSession session, CancellationToken ct = default);

    void CommitSession(AuthSession session);

    Task SignOutAsync(CancellationToken ct = default);

    Task<DailyCheckInResult> CheckInAsync(CancellationToken ct = default);

    
    Task<Catalog> GetCatalogAsync(CancellationToken ct = default);

    
    Task<Playlist[]> GetRecommendedPlaylistsAsync(CancellationToken ct = default);

    
    Task<Playlist[]> GetUserPlaylistsAsync(CancellationToken ct = default);

    
    Task<RankData> GetRanksAsync(CancellationToken ct = default);

    
    Task<RankData> GetRanksAsync(int start, int count, int pageSize, CancellationToken ct = default);

    
    Task<HistoryEntry[]> GetPlayHistoryAsync(CancellationToken ct = default);

    
    Task<string[]> GetLikedSongIdsAsync(CancellationToken ct = default);

    
    Task<DiscoverChannel[]> GetDiscoverChannelsAsync(CancellationToken ct = default);

    
    Task<DiscoverChannel[]> GetDiscoverChannelsAsync(int start, int count, int songsPerChannel, CancellationToken ct = default);

    
    
    Task<string?> FetchCoverAsync(string cover, int pixels, CancellationToken ct = default);

    
    Task<DailyRecommend> GetDailyRecommendAsync(CancellationToken ct = default);

    
    Task<PersonalFmResult> GetPersonalFmAsync(string mode = "normal", string action = "play",
        Song? current = null, int playtimeSeconds = 0, bool isOverplay = false, int remainCount = 0,
        CancellationToken ct = default);

    
    
    Task<PlayUrlResult?> GetPlayUrlAsync(Song song, string quality, CancellationToken ct = default);

    
    Task<LyricLine[]> GetLyricsAsync(Song song, CancellationToken ct = default);

    
    Task<Song[]> SearchAsync(string keyword, CancellationToken ct = default);
    Task<Playlist[]> SearchPlaylistsAsync(string keyword, CancellationToken ct = default);
    Task<Album[]> SearchAlbumsAsync(string keyword, CancellationToken ct = default);
    Task<Artist[]> SearchArtistsAsync(string keyword, CancellationToken ct = default);

    
    Task<string[]> GetSearchTipsAsync(string keyword, CancellationToken ct = default);

    
    Task<string[]> GetHotSearchAsync(CancellationToken ct = default);

    
    Task<Song[]> GetPlaylistSongsAsync(Playlist playlist, CancellationToken ct = default);

    
    Task<string?> GetPlaylistCoverAsync(Playlist playlist, CancellationToken ct = default);

    
    
    Task<bool> SetLikedAsync(Song song, bool liked, CancellationToken ct = default);

    
    Task<Playlist?> CreatePlaylistAsync(string name, CancellationToken ct = default);

    
    Task AddSongToPlaylistAsync(Playlist playlist, Song song, CancellationToken ct = default);
    Task RemoveSongFromPlaylistAsync(Playlist playlist, Song song, CancellationToken ct = default);

    
    Task<Playlist?> CollectPlaylistAsync(Playlist playlist, CancellationToken ct = default);
    Task UncollectPlaylistAsync(Playlist playlist, CancellationToken ct = default);

    
    Task DeletePlaylistAsync(Playlist playlist, CancellationToken ct = default);

    
    Task ReportPlayedAsync(Song song, DateTimeOffset playedAt, CancellationToken ct = default);

    
    Task<AlbumDetail> GetAlbumAsync(string albumId, CancellationToken ct = default);

    
    Task CollectAlbumAsync(Album album, CancellationToken ct = default);
    Task UncollectAlbumAsync(Album album, CancellationToken ct = default);

    
    Task<ArtistDetail> GetArtistAsync(string artistId, CancellationToken ct = default);

}
