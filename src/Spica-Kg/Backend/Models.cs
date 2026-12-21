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


public sealed record DiscoverCard(
    int Id,
    string Title,
    string Tab,
    Song[] Songs);


public sealed record DiscoverBlindTag(
    int Id,
    string Name,
    Song[] Songs);


public sealed record DiscoverBlindBox(DiscoverBlindTag[] Tags);


public sealed record DiscoverNewSongs(
    string Key,
    string Label,
    Song[] Songs);


public sealed record DiscoverFeed(
    DiscoverCard[] Cards,
    DiscoverBlindBox[] BlindBoxes,
    DiscoverNewSongs[] NewSongs,
    Album[] Albums);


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
    string Message)
{
    public bool Settled => Claimed || AlreadyClaimed;
    public bool Changed => Claimed;

    public string Summary => Settled
        ? (Claimed ? "签到成功" : "今日已签到")
        : $"签到未完成：{Message}";
}

public sealed record PersonalFmResult(Song[] Songs, string Mode = "normal");


public sealed class BackendException : Exception
{
    public BackendException(string message, Exception? inner = null) : base(message, inner) { }
}
