using System;

namespace SpicaKg.Playback;

internal static class AudioPlayerFactory
{
    public static IAudioPlayer Create(bool headless, bool fixture, Func<double>? headlessClock)
    {
        string? mode = Environment.GetEnvironmentVariable("SPICA_KG_AUDIO")?.Trim().ToLowerInvariant();
        if (mode == "virtual") return new VirtualAudioPlayer(headlessClock);

        if (mode is "windows" or "win" or "mediafoundation" or "mf")
            return OperatingSystem.IsWindows() ? new WindowsAudioPlayer() : new VirtualAudioPlayer(headlessClock);
        if (mode is "mac" or "macos" or "avplayer")
            return OperatingSystem.IsMacOS() ? new MacAudioPlayer() : new VirtualAudioPlayer(headlessClock);
        if (mode is "native" or null)
        {
            if (headless || fixture) return new VirtualAudioPlayer(headlessClock);
            return CreateNative(headlessClock);
        }

        return new VirtualAudioPlayer(headlessClock);
    }

    private static IAudioPlayer CreateNative(Func<double>? fallbackClock)
    {
        if (OperatingSystem.IsWindows()) return new WindowsAudioPlayer();
        if (OperatingSystem.IsMacOS()) return new MacAudioPlayer();
        return new VirtualAudioPlayer(fallbackClock);
    }
}
