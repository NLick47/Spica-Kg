using System;
using System.Threading;
using Spica.Hosting;
using SpicaKg.App;
using SpicaKg.Playback;

namespace SpicaKg;

internal sealed partial class SpicaKgApp
{
    private IMediaSession? _mediaSession;

    private void SetupMediaSession(HostServices services)
    {
        if (services.Headless) return;
        if (Environment.GetEnvironmentVariable("SPICA_KG_MEDIA") is "0") return;
        Action wake = () => Volatile.Write(ref _wakeFlag, 1);

        if (OperatingSystem.IsWindows())
        {
            if (Environment.GetEnvironmentVariable("SPICA_KG_SMTC") is "0") return;
            nint hwnd = services.Window.NativeWindowHandle;
            if (hwnd == 0) return;
            _mediaSession = SmtcSession.TryCreate(hwnd, wake);
        }
        else if (OperatingSystem.IsMacOS())
        {
            if (Environment.GetEnvironmentVariable("SPICA_KG_NOWPLAYING") is "0") return;
            _mediaSession = MacNowPlayingSession.TryCreate(wake);
        }
    }

    private void DrainMediaCommands()
    {
        if (_mediaSession is null) return;
        while (_mediaSession.TryDequeueCommand(out MediaCommand command))
        {
            var player = _store.Player;
            if (player is null) continue;
            switch (command.Kind)
            {
                case MediaCommandKind.Play:
                    if (player.Playing < 0 || !player.IsPlaying) _store.TogglePlay();
                    break;
                case MediaCommandKind.Pause:
                    if (player.Playing >= 0 && player.IsPlaying) _store.TogglePlay();
                    break;
                case MediaCommandKind.TogglePlay:
                    _store.TogglePlay();
                    break;
                case MediaCommandKind.Next:
                    _store.Next();
                    break;
                case MediaCommandKind.Previous:
                    _store.Prev();
                    break;
                case MediaCommandKind.Seek:
                    if (player.Playing >= 0) _store.Seek((float)command.PositionSeconds);
                    break;
            }
        }
    }

    private void UpdateMediaSessionState()
    {
        if (_mediaSession is null) return;
        var player = _store.Player;
        bool hasTrack = _store.Content == LoadState.Ready && player is not null
            && !ReferenceEquals(player, PlayerState.Empty) && player.Playing >= 0;
        MediaTrack? track = null;
        double position = 0, duration = 0;
        bool playing = false, loading = false;
        if (hasTrack && player is not null)
        {
            var song = player.Current;
            string coverPath = "";
            if (song.Cover.Length > 0
                && !_assets.TryGetLargePath(song.Cover, out coverPath)
                && !_assets.TryGetSmallPath(song.Cover, out coverPath))
                coverPath = "";
            track = new MediaTrack(song.Id, song.Title, song.Artist, song.Album, song.Cover, coverPath);
            position = player.Position;
            duration = song.Duration > 0 ? song.Duration : 0;
            playing = player.IsPlaying;
            loading = player.Loading;
        }
        _mediaSession.Update(new MediaSnapshot(hasTrack, playing, loading, position, duration, track));
    }

    private void ShutdownMediaSession()
    {
        _mediaSession?.Dispose();
        _mediaSession = null;
    }
}
