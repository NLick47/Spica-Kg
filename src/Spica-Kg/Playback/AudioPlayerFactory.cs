using System;

namespace SpicaKg.Playback;

// 播放器工厂：应用层只依赖 IAudioPlayer，平台实现的选择集中在这里。
// SPICA_KG_AUDIO 可显式指定实现（virtual / native / windows / avplayer），
// 未指定时真实窗口默认使用当前平台的原生播放器，离屏和 fixture 场景使用虚拟播放器。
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

        // 明确指定了其他值：保持旧行为，退回虚拟播放器。
        return new VirtualAudioPlayer(headlessClock);
    }

    private static IAudioPlayer CreateNative(Func<double>? fallbackClock)
    {
        if (OperatingSystem.IsWindows()) return new WindowsAudioPlayer();
        if (OperatingSystem.IsMacOS()) return new MacAudioPlayer();
        return new VirtualAudioPlayer(fallbackClock);
    }
}
