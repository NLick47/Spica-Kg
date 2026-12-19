using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpicaKg;
using SpicaKg.App;
using SpicaKg.Backend;
using SpicaKg.Playback;

internal static partial class Program
{
    private static void RestoredTrackResumesAtSavedPosition()
    {
        var backend = new FakeBackend();
        var song = MakeSong();
        var saved = new LocalState([], [], PlayMode.Loop, 0.72f)
        {
            Playback = new PlaybackSnapshot([song], [0], [0], [], [], [], [], 0, PlayMode.Loop, 134.6f, true),
        };
        var audio = new ScriptedAudioPlayer();
        var store = NewStore(backend, audio, saved);
        var player = store.Player!;

        Check(player.Playing == 0 && MathF.Abs(player.Position - 134.6f) < 0.001f
            && !player.IsPlaying && !player.Loading, "退出恢复后停在保存位置但不自动出声");
        Check(audio.LoadCount == 0, "退出恢复不会提前加载音频");

        store.TogglePlay();
        Check(player.Loading && player.IsPlaying, "点播放后进入播放准备状态");
        WaitFor(store, () => audio.LoadCount == 1, "加载音频");
        Check(audio.LastStartAt is { } start && Math.Abs(start - 134.6) < 0.001, "加载目标等于保存位置");
        Check(audio.LastAutoPlay == true, "加载期间保持播放意图");

        bool alwaysSynced = true;
        bool reachedPlaying = false;
        for (int i = 0; i < 60; i++)
        {
            Step(store);
            if (MathF.Abs(player.Position - (float)audio.Position) > 0.002f) alwaysSynced = false;
            if (player.LyricIndex() != ExpectedLyric(audio.Position)) alwaysSynced = false;
            if (audio.State == PlaybackState.Playing && !reachedPlaying)
                reachedPlaying = audio.Position >= 134.6;
        }
        Check(alwaysSynced, "加载到播放的每一帧歌词时间都等于音频时间");
        Check(reachedPlaying && player.Position > 134.6f, "播放从保存位置继续前进");
    }

    private static void SeekDuringPrepareUpdatesTarget()
    {
        var backend = new FakeBackend { HoldUrl = true };
        var audio = new ScriptedAudioPlayer();
        var store = NewStore(backend, audio);
        store.Play(0);
        Step(store, 2);
        Check(store.Player!.Position == 0f && audio.LoadCount == 0, "取地址中尚未加载音频");

        store.Seek(50f);
        Check(MathF.Abs(store.Player.Position - 50f) < 0.001f, "取地址中拖动进度立即改变唯一时间");
        Check(audio.LoadCount == 0, "取地址中只记录目标，不直接操作音频");

        backend.ReleaseUrl();
        WaitFor(store, () => audio.LoadCount == 1, "URL 到达后加载音频");
        Check(audio.LastStartAt is { } start && Math.Abs(start - 50) < 0.001, "加载目标是最新的拖动位置");
        Check(audio.LastAutoPlay == true, "拖动进度不改变播放意图");
        Step(store, 40);
        Check(audio.State == PlaybackState.Playing && store.Player.Position >= 50f, "从最新目标位置开始出声");
    }

    private static void PauseDuringPrepareUsesIntent()
    {
        var backend = new FakeBackend { HoldUrl = true };
        var audio = new ScriptedAudioPlayer();
        var store = NewStore(backend, audio);
        store.Play(0);
        Step(store, 1);
        store.TogglePlay();
        Check(!store.Player!.IsPlaying && store.Player.Loading, "取地址中可以取消自动播放意图");
        backend.ReleaseUrl();
        WaitFor(store, () => audio.LoadCount == 1, "URL 到达");
        Check(audio.LastAutoPlay == false, "取消自动播放后不直接出声");
        Step(store, 20);
        Check(audio.State == PlaybackState.Paused && !store.Player.IsPlaying && !store.Player.Loading,
            "加载完成后停在起点且不播放");
        store.TogglePlay();
        Step(store, 10);
        Check(audio.State == PlaybackState.Playing && store.Player.IsPlaying, "再次点播放从暂停位置继续");
    }

    private static void SeekWhilePlayingNeverBacktracks()
    {
        var backend = new FakeBackend();
        var audio = new ScriptedAudioPlayer { ReadyFrames = 2, SeekFrames = 4 };
        var store = NewStore(backend, audio);
        store.Play(0);
        WaitStep(store, () => audio.State == PlaybackState.Playing, "开始播放");
        Step(store, 10);
        var player = store.Player!;
        float before = player.Position;
        Check(before > 0f, "播放进度在前进");

        store.Seek(200f);
        bool synced = MathF.Abs(player.Position - (float)audio.Position) < 0.001f && MathF.Abs(player.Position - 200f) < 0.001f;
        bool backtracked = false;
        bool resumed = false;
        for (int i = 0; i < 30; i++)
        {
            Step(store);
            if (MathF.Abs(player.Position - (float)audio.Position) > 0.002f) synced = false;
            if (player.LyricIndex() != ExpectedLyric(audio.Position)) synced = false;
            if (player.Position < 200f - 0.002f) backtracked = true;
            if (audio.State == PlaybackState.Playing && audio.Position > 200.05) resumed = true;
        }
        Check(synced, "拖动后的每一帧歌词时间都等于音频时间");
        Check(!backtracked, "定位过程中时间不会跳回旧位置");
        Check(resumed, "定位完成后从目标位置继续播放");
    }

    private static void RestoredNearEndStartsFromZero()
    {
        var backend = new FakeBackend(60);
        var song = backend.Song;
        var saved = new LocalState([], [], PlayMode.Loop, 0.72f)
        {
            Playback = new PlaybackSnapshot([song], [0], [0], [], [], [], [], 0, PlayMode.Loop, 59.8f, true),
        };
        var audio = new ScriptedAudioPlayer();
        var store = NewStore(backend, audio, saved);
        store.TogglePlay();
        WaitFor(store, () => audio.LoadCount == 1, "恢复位置接近结尾时加载音频");
        Check(audio.LastStartAt is { } start && Math.Abs(start) < 0.001, "恢复位置接近结尾时从头播放");
    }

    private static void QualitySwitchKeepsLyricProgress()
    {
        var session = new AuthSession("42", "tok", "", DateTimeOffset.MaxValue,
            new UserProfile("42", "测试", "测"), "state");
        var backend = new FakeBackend { RestoreSession = session };
        var local = new MemoryLocalStateStore();
        local.Save(new LocalState([], [], PlayMode.Loop, 0.72f) { Quality = "flac" });
        var audio = new ScriptedAudioPlayer { ReadyFrames = 4, SeekFrames = 3 };
        var store = new AppStore(backend, new StaticSessions(session), local, audio);
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "音质歌词测试内容就绪");
        var player = store.Player!;
        store.Play(0);
        WaitStep(store, () => audio.State == PlaybackState.Playing, "音质歌词测试开始播放");
        store.Seek(120f);
        WaitStep(store, () => audio.State == PlaybackState.Playing && player.Position >= 120f,
            "音质歌词测试定位到第二段歌词");
        Step(store, 3);

        player.LyricBias = 18f;
        float before = player.Position;
        int loadBefore = audio.LoadCount;
        backend.HoldUrl = true;
        store.SetQuality("320");
        WaitFor(store, () => backend.LastQuality == "320", "音质歌词测试发出切换请求");
        Step(store, 20);
        Check(player.Position > before && player.IsPlaying, "取地址期间继续播放且进度前进");
        Check(player.LyricIndex() == ExpectedLyric(player.Position), "取地址期间歌词索引与进度一致");

        float handoff = player.Position;
        int handoffIndex = player.LyricIndex();
        backend.ReleaseUrl();
        WaitStep(store, () => audio.LoadCount == loadBefore + 1, "音质歌词测试重载新音源");
        bool monotonic = true, synced = true, biasKept = true;
        for (int i = 0; i < 50; i++)
        {
            Step(store);
            if (player.Position < handoff - 0.002f) monotonic = false;
            if (player.LyricIndex() != ExpectedLyric(audio.Position)
                || MathF.Abs(player.Position - (float)audio.Position) > 0.002f) synced = false;
            if (MathF.Abs(player.LyricBias - 18f) > 0.01f) biasKept = false;
        }
        Check(monotonic, "切音质及重载期间歌词时间不回退");
        Check(synced, "切音质每一帧歌词进度都跟随音频时间");
        Check(biasKept, "切音质不重置歌词手动滚动偏移");
        Check(player.Position > handoff + 0.1f && player.LyricIndex() >= handoffIndex,
            "新音质从原进度继续播放");
    }

    private static void SourceSwapTimelineNeverRegresses()
    {
        var audio = new GlitchLoadPlayer();
        var clock = new PlaybackClock(audio);
        clock.Begin(120.0, true);
        clock.Attach("first", 240.0);
        clock.Tick();
        Check(MathF.Abs(clock.Position - 120f) < 0.001f, "换源加载期间时钟保持原进度");
        for (int i = 0; i < 4; i++) clock.Tick();
        float handoff = clock.Position;
        clock.ReplaceSource("second", 240.0);
        Check(MathF.Abs(clock.Position - handoff) < 0.001f && clock.IsPlaying,
            "替换音源瞬间保持进度与播放意图");
        bool regressed = false, advanced = false;
        for (int i = 0; i < 12; i++)
        {
            clock.Tick();
            float position = clock.Position;
            if (position < handoff - 0.001f) regressed = true;
            if (position > handoff + 0.05f) advanced = true;
        }
        Check(!regressed, "新音源瞬时上报 0 时歌词时间不回退");
        Check(advanced && clock.IsPlaying, "新音源定位完成后时间继续前进");
    }
}
