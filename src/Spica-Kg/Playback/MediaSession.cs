using System;

namespace SpicaKg.Playback;

// 系统媒体控制（Windows SMTC / macOS Now Playing）共用的命令与快照模型。
internal enum MediaCommandKind
{
    Play,
    Pause,
    TogglePlay,
    Next,
    Previous,
    Seek,
}

internal readonly record struct MediaCommand(MediaCommandKind Kind, double PositionSeconds = 0);

internal readonly record struct MediaTrack(
    string Id,
    string Title,
    string Artist,
    string Album,
    string CoverUrl,
    string CoverPath = "");

internal readonly record struct MediaSnapshot(
    bool HasTrack,
    bool Playing,
    bool Loading,
    double Position,
    double Duration,
    MediaTrack? Track);

internal interface IMediaSession : IDisposable
{
    bool Available { get; }

    void Update(in MediaSnapshot snapshot);

    bool TryDequeueCommand(out MediaCommand command);
}
