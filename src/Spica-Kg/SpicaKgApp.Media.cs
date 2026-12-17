using System;
using System.Threading;
using Spica.Hosting;
using SpicaKg.App;
using SpicaKg.Playback;

namespace SpicaKg;

internal sealed partial class SpicaKgApp
{
    private SmtcSession? _smtc;

    private void SetupMediaSession(HostServices services)
    {
        if (services.Headless) return;
        if (Environment.GetEnvironmentVariable("SPICA_KG_SMTC") is "0") return;
        nint hwnd = services.Window.NativeWindowHandle;
        if (hwnd == 0) return;
        _smtc = SmtcSession.TryCreate(hwnd, () => Volatile.Write(ref _wakeFlag, 1));
    }

    private void DrainMediaCommands()
    {
        if (_smtc is null) return;
        while (_smtc.TryDequeueCommand(out SmtcCommand command))
        {
            var player = _store.Player;
            if (player is null) continue;
            switch (command.Kind)
            {
                case SmtcCommandKind.Play:
                    if (player.Playing < 0 || !player.IsPlaying) _store.TogglePlay();
                    break;
                case SmtcCommandKind.Pause:
                    if (player.Playing >= 0 && player.IsPlaying) _store.TogglePlay();
                    break;
                case SmtcCommandKind.Next:
                    _store.Next();
                    break;
                case SmtcCommandKind.Previous:
                    _store.Prev();
                    break;
                case SmtcCommandKind.Seek:
                    if (player.Playing >= 0) _store.Seek((float)command.PositionSeconds);
                    break;
            }
        }
    }

    private void UpdateMediaSessionState()
    {
        if (_smtc is null) return;
        var player = _store.Player;
        bool hasTrack = _store.Content == LoadState.Ready && player is not null
            && !ReferenceEquals(player, PlayerState.Empty) && player.Playing >= 0;
        SmtcTrack? track = null;
        double position = 0, duration = 0;
        bool playing = false, loading = false;
        if (hasTrack && player is not null)
        {
            var song = player.Current;
            track = new SmtcTrack(song.Id, song.Title, song.Artist, song.Album, song.Cover);
            position = player.Position;
            duration = song.Duration > 0 ? song.Duration : 0;
            playing = player.IsPlaying;
            loading = player.Loading;
        }
        _smtc.Update(new SmtcSnapshot(hasTrack, playing, loading, position, duration, track));
    }

    private void ShutdownMediaSession()
    {
        _smtc?.Dispose();
        _smtc = null;
    }
}
