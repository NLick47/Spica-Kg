using System;
using System.Collections.Generic;
namespace SpicaKg.Backend;




public sealed record Song(
    string Id,
    string Title,
    string Artist,
    string Album,
    int Duration,
    string Cover,
    string Quality,
    string Reason,
    string Group,
    int Bpm,
    bool Vip,
    string Source = "",
    string AlbumId = "",
    string MixSongId = "",
    string ArtistId = "");

public sealed record Playlist(
    string Id,
    string Name,
    string Owner,
    long Plays,
    int Favorites,
    string[] Tags,
    string[] Covers,
    string[] SongIds);

public sealed record Album(
    string Id,
    string Name,
    string Artist,
    string ArtistId,
    string Cover,
    string Intro,
    string PublishDate);

public sealed record AlbumDetail(Album Album, Song[] Songs);

public sealed record Artist(
    string Id,
    string Name,
    string Avatar,
    string Birthday);

public sealed record ArtistDetail(Artist Artist, Song[] Songs, Album[] Albums);


public sealed record Rank(string Name, string Subtitle, string[] SongIds);


public sealed record RankData(Rank[] Ranks, Song[] Songs);


public sealed record DiscoverChannel(
    int Id,
    string Title,
    string TagLabel,
    string Description,
    Song[] Songs);


public readonly record struct LyricWord(int Index, int Length, double Start, double Duration);



public sealed record LyricLine(double Time, string Text, LyricWord[]? Words = null, string? Translation = null);

public sealed record HistoryEntry(Song Song, DateTimeOffset PlayedAt);

public sealed record UserProfile(string Id, string Nickname, string AvatarText, string? Avatar = null);

public sealed record AuthSession(
    string UserId,
    string Token,
    string RefreshToken,
    DateTimeOffset ExpiresAt,
    UserProfile User,
    string BackendState = "");   


public sealed record QrLoginTicket(string Key, int Size, string Modules);


public enum QrLoginState { WaitingScan, Scanned, Expired, Success }

public sealed record QrLoginStatus(QrLoginState State, AuthSession? Session, string? Message);

public sealed record Catalog(
    Song[] Songs,
    Playlist[] Playlists,
    Playlist[] Mine,
    Rank[] Ranks,
    HistoryEntry[] History,
    string[] LikedSongIds,
    Dictionary<string, LyricLine[]> Lyrics,
    string[]? CollectedAlbumIds = null);

public sealed record DailyRecommend(string Date, string Title, Song[] Songs, string Cover = "");

public sealed record DailyCheckInResult(
    bool Claimed,
    bool AlreadyClaimed,
    bool Upgraded,
    bool AlreadyUpgraded,
    int UpgradeHours,
    string ClaimMessage,
    string UpgradeMessage)
{
    public bool ClaimSettled => Claimed || AlreadyClaimed;
    public bool UpgradeSettled => Upgraded || AlreadyUpgraded;
    public bool Completed => ClaimSettled && UpgradeSettled;
    public bool Changed => Claimed || Upgraded;

    public string Summary
    {
        get
        {
            if (Completed)
            {
                if (!Changed) return "今日已签到";
                if (Upgraded && UpgradeHours > 0) return $"签到成功，概念版 VIP +{UpgradeHours} 小时";
                return "签到成功";
            }
            if (!ClaimSettled && !UpgradeSettled) return $"签到未完成：{ClaimMessage}；{UpgradeMessage}";
            return $"签到未完成：{(!ClaimSettled ? ClaimMessage : UpgradeMessage)}";
        }
    }
}

public sealed record PersonalFmResult(Song[] Songs, string Mode = "normal");


public sealed class BackendException : Exception
{
    public BackendException(string message, Exception? inner = null) : base(message, inner) { }
}
