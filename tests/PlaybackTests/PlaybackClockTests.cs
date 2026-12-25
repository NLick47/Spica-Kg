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
        int loadBefore = audio.LoadCount;
        backend.HoldUrl = true;
        store.SetQuality("320");
        float frozen = player.Position;
        WaitFor(store, () => backend.LastQuality == "320", "音质歌词测试发出切换请求");
        Step(store, 20);
        Check(player.Loading && audio.State != PlaybackState.Playing
            && MathF.Abs(player.Position - frozen) < 0.001f,
            "取地址期间冻结歌词时间并停止旧音源");
        Check(player.LyricIndex() == ExpectedLyric(player.Position), "取地址期间歌词索引保持在冻结位置");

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

    private static void FreezeAndPreparingStateTransitions()
    {
        var audio = new ScriptedAudioPlayer { ReadyFrames = 2, SeekFrames = 1 };
        var clock = new PlaybackClock(audio);

        clock.Freeze(42.5);
        Check(MathF.Abs(clock.Position - 42.5f) < 0.001f && !clock.IsPlaying && !clock.Loading
            && !clock.IsLive && !clock.IsPreparing && !clock.HasSource && !clock.Failed
            && audio.StopCount == 1,
            "Freeze 停止音频并冻结在指定位置且清除音源状态");

        clock.Begin(10, true);
        Check(clock.IsPreparing && clock.Loading && !clock.HasSource && clock.IsPlaying
            && MathF.Abs(clock.Position - 10) < 0.001f,
            "Begin 后在挂接音源前处于无源准备态");
        clock.Seek(25);
        Check(clock.IsPreparing && MathF.Abs(clock.Position - 25) < 0.001f
            && audio.LoadCount == 0 && audio.SeekCount == 0,
            "无源准备态拖动只更新目标位置不操作音频");
        clock.Tick();
        Check(!clock.IsLive && !clock.Failed && MathF.Abs(clock.Position - 25) < 0.001f,
            "无源准备态 Tick 保持冻结");
        clock.Attach("src", 240);
        Check(clock.IsPreparing && clock.HasSource && clock.Loading && audio.LoadCount == 1
            && audio.LastStartAt is { } start && Math.Abs(start - 25) < 0.001
            && audio.LastAutoPlay == true,
            "挂接音源后进入有源准备态并按最新目标加载");
        for (int i = 0; i < 10 && !clock.IsLive; i++) clock.Tick();
        Check(clock.IsLive && clock.HasSource && !clock.Loading && clock.IsPlaying,
            "到达目标位置后进入 Live");
        clock.Freeze(clock.Position);
        Check(!clock.IsLive && !clock.IsPreparing && !clock.HasSource && !clock.IsPlaying
            && !clock.Loading && MathF.Abs(clock.Position - 25f) < 0.05f,
            "Live 状态下 Freeze 回到无源空闲态并清除播放意图");

        clock.Begin(5, true);
        clock.Freeze(clock.Position);
        Check(!clock.IsPreparing && !clock.HasSource && !clock.IsPlaying
            && MathF.Abs(clock.Position - 5f) < 0.001f,
            "取流准备中 Freeze 取消准备并清除播放意图");
    }

    private static void SourceOffsetMapsCanonicalTimeline()
    {
        var audio = new ScriptedAudioPlayer { ReadyFrames = 1, SeekFrames = 1 };
        var clock = new PlaybackClock(audio);
        clock.Begin(100, true);
        clock.Attach("src", 240, sourceOffset: 10);
        for (int i = 0; i < 12 && !clock.IsLive; i++) clock.Tick();
        Check(clock.IsLive && MathF.Abs(clock.Position - 100f) < 0.002f
            && Math.Abs(audio.Position - 90) < 0.002,
            "音源偏移映射：规范时间 100 对应音源时间 90");

        for (int i = 0; i < 4; i++) clock.Tick();
        Check(MathF.Abs(clock.Position - (float)(audio.Position + 10)) < 0.002f,
            "音源偏移映射：Live 规范时间始终等于音源时间加偏移");

        clock.Seek(150);
        Check(Math.Abs(audio.Position - 140) < 0.002 && MathF.Abs(clock.Position - 150f) < 0.002f,
            "音源偏移映射：拖动按偏移换算到音源定位时间");
        for (int i = 0; i < 4; i++) clock.Tick();
        Check(clock.Position > 150f
            && MathF.Abs(clock.Position - (float)(audio.Position + 10)) < 0.002f,
            "音源偏移映射：定位恢复后继续同步");

        clock.Seek(50);
        for (int i = 0; i < 12 && !clock.IsLive; i++) clock.Tick();
        Check(clock.IsLive && Math.Abs(audio.Position - 40) < 0.002
            && Math.Abs(clock.Position - 50f) < 0.05f
            && MathF.Abs(clock.Position - (float)(audio.Position + 10)) < 0.002f,
            "音源偏移映射：向后定位同样按偏移确认目标");

        float before = clock.Position;
        clock.ReplaceSource("src2", 240, sourceOffset: -2);
        for (int i = 0; i < 12 && clock.IsPreparing; i++) clock.Tick();
        Check(clock.IsLive && clock.Position >= before - 0.002f
            && MathF.Abs(clock.Position - (float)(audio.Position - 2)) < 0.002f,
            "不同偏移的新音源仍从同一规范时间继续");
    }

    private static void SourceMisalignmentIsReconciled()
    {
        var audio = new MispositionedAudioPlayer();
        var clock = new PlaybackClock(audio);
        clock.Begin(120, true);
        clock.Attach("first", 240);
        bool wrongLive = false;
        for (int i = 0; i < 20 && !clock.IsLive; i++)
        {
            clock.Tick();
            if (clock.IsLive && (clock.Position < 119.99f
                || MathF.Abs(clock.Position - (float)audio.Position) > 0.002f))
                wrongLive = true;
        }
        Check(clock.IsLive && audio.SeekCount > 0 && !wrongLive
            && MathF.Abs(clock.Position - (float)audio.Position) < 0.002f,
            "起点偏差的新音源先重新定位，确认同步后才进入播放");

        float handoff = clock.Position;
        int seeksBefore = audio.SeekCount;
        clock.ReplaceSource("second", 240);
        bool regressed = false;
        for (int i = 0; i < 20 && !clock.IsLive; i++)
        {
            clock.Tick();
            if (clock.Position < handoff - 0.001f) regressed = true;
        }
        Check(!regressed && clock.IsLive && audio.SeekCount > seeksBefore
            && clock.Position >= handoff - 0.001f
            && MathF.Abs(clock.Position - (float)audio.Position) < 0.002f,
            "换源从 0 起播时重新定位校准，而不是用单调地板掩盖不同步");
    }

    private static void UnpositionableSourceFailsExplicitly()
    {
        var audio = new UnpositionableAudioPlayer();
        var clock = new PlaybackClock(audio);
        clock.Begin(100, true);
        clock.Attach("bad", 240);
        for (int i = 0; i < 40 && !clock.Failed; i++) clock.Tick();
        Check(clock.Failed && !clock.IsPlaying && MathF.Abs(clock.Position - 100f) < 0.001f
            && clock.Error is not null,
            "无法定位到目标进度的音源显式失败而不是停在旧位置冒充播放");
    }

    private static void AudioLoadTimeoutFailsExplicitly()
    {
        long now = 100;
        var audio = new ScriptedAudioPlayer { ReadyFrames = 1000 };
        var clock = new PlaybackClock(audio, () => now);
        clock.Begin(0, true);
        now += 60_000;
        clock.Tick();
        Check(clock.IsPreparing && !clock.Failed, "取流阶段不套用音频加载超时");

        clock.Attach("url", 240);
        for (int i = 0; i < 5; i++) clock.Tick();
        now += PlaybackClock.AudioLoadTimeoutMs - 1;
        clock.Tick();
        Check(clock.IsPreparing && !clock.Failed, "音频加载超时前保持准备状态");
        now += 1;
        clock.Tick();
        Check(clock.Failed && clock.Error == "加载超时" && !clock.IsPlaying
            && MathF.Abs(clock.Position) < 0.001f,
            "音频加载超时后明确失败而不是无限等待", $"state={clock.Failed} err={clock.Error}");
    }

    private static void QualitySwitchDuringPrepareAppliesSeekAndPause()
    {
        var session = new AuthSession("42", "tok", "", DateTimeOffset.MaxValue,
            new UserProfile("42", "测试", "测"), "state");
        var backend = new FakeBackend { RestoreSession = session };
        var local = new MemoryLocalStateStore();
        local.Save(new LocalState([], [], PlayMode.Loop, 0.72f) { Quality = "flac" });
        var audio = new ScriptedAudioPlayer { ReadyFrames = 2, SeekFrames = 1 };
        var store = new AppStore(backend, new StaticSessions(session), local, audio);
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "切换中操作测试内容就绪");
        var player = store.Player!;
        store.Play(0);
        WaitStep(store, () => audio.State == PlaybackState.Playing, "切换中操作测试开始播放");
        Step(store, 5);

        backend.HoldUrl = true;
        store.SetQuality("320");
        WaitFor(store, () => backend.LastQuality == "320", "切换中操作请求发出");
        store.Seek(150f);
        Check(MathF.Abs(player.Position - 150f) < 0.001f && player.LyricIndex() == ExpectedLyric(150),
            "取流冻结期间拖动立即更新唯一规范时间目标");
        store.TogglePlay();
        Check(!player.IsPlaying && player.Loading, "取流冻结期间暂停保留暂停意图");

        int loads = audio.LoadCount;
        backend.ReleaseUrl();
        WaitStep(store, () => audio.LoadCount == loads + 1, "冻结期间操作后加载新音源");
        Check(audio.LastStartAt is { } start && Math.Abs(start - 150) < 0.002,
            "新音源加载起点使用最新拖动目标而非旧冻结位置");
        Check(audio.LastAutoPlay == false, "暂停意图传递给新音源加载");
        WaitStep(store, () => audio.State == PlaybackState.Paused && !player.Loading,
            "新音源加载完成后保持暂停");
        Check(MathF.Abs(player.Position - 150f) < 0.002f && !player.IsPlaying
            && player.LyricIndex() == ExpectedLyric(150),
            "暂停恢复后歌词时间仍在目标位置");

        store.TogglePlay();
        WaitStep(store, () => audio.State == PlaybackState.Playing && player.IsPlaying && player.Position > 150f,
            "再次播放从目标位置继续");
        Check(player.LyricIndex() == ExpectedLyric(audio.Position), "恢复播放后歌词与音频时间一致");
    }

    private static void QualityLoadFailureRollsBackSource()
    {
        var session = new AuthSession("42", "tok", "", DateTimeOffset.MaxValue,
            new UserProfile("42", "测试", "测"), "state");
        var backend = new FakeBackend
        {
            RestoreSession = session,
            UrlForQuality = q => q == "128" ? "bad" : "good",
        };
        var local = new MemoryLocalStateStore();
        local.Save(new LocalState([], [], PlayMode.Loop, 0.72f) { Quality = "flac" });
        var audio = new ScriptedAudioPlayer { ReadyFrames = 2, SeekFrames = 1, FailUrl = "bad" };
        var store = new AppStore(backend, new StaticSessions(session), local, audio);
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "新音源加载失败测试内容就绪");
        var player = store.Player!;
        store.Play(0);
        WaitStep(store, () => audio.State == PlaybackState.Playing && audio.LastUrl == "good",
            "新音源加载失败测试初始播放");
        store.Seek(50f);
        WaitStep(store, () => audio.State == PlaybackState.Playing && player.Position >= 50f,
            "新音源加载失败测试定位");
        Step(store, 2);

        float before = player.Position;
        int loads = audio.LoadCount;
        store.SetQuality("128");
        Check(player.Loading && audio.State != PlaybackState.Playing
            && MathF.Abs(player.Position - before) < 0.001f,
            "新音源加载失败前置：切音质先冻结并停止旧源");
        WaitFor(store, () => backend.LastQuality == "128", "新音源加载失败测试请求发出");
        backend.ReleaseUrl();
        WaitStep(store, () => store.Quality == "flac" && audio.LoadCount >= loads + 2,
            "新音源加载失败自动回滚偏好并重载旧音源");
        WaitStep(store, () => audio.State == PlaybackState.Playing && player.IsPlaying
            && audio.LastUrl == "good" && player.Position >= before,
            "新音源加载失败后旧音源从原进度恢复播放");
        Check(CurrentId(store) == "id1"
            && audio.LastStartAt is { } restart && Math.Abs(restart - before) < 0.002,
            "回滚旧音源从冻结锚点继续而不是从 0 开始");
        Check(store.TakeNotice() is { } notice && notice.Contains("加载失败") && notice.Contains("无损"),
            "新音源加载失败提示并说明恢复旧音质");
        store.Flush(force: true);
        Check(local.Load().Quality == "flac", "新音源加载失败后持久化偏好回到旧音质");

        bool synced = true;
        for (int i = 0; i < 12; i++)
        {
            Step(store);
            if (player.LyricIndex() != ExpectedLyric(audio.Position)
                || MathF.Abs(player.Position - (float)audio.Position) > 0.002f)
                synced = false;
        }
        Check(synced, "回滚恢复后歌词与音频时间继续同步");
    }

    private static void InitialSourceSwitchCancelsStaleRequest()
    {
        var session = new AuthSession("42", "tok", "", DateTimeOffset.MaxValue,
            new UserProfile("42", "测试", "测"), "state");
        var backend = new FakeBackend
        {
            RestoreSession = session,
            UrlForQuality = q => "url-" + q,
            HoldUrl = true,
        };
        var local = new MemoryLocalStateStore();
        local.Save(new LocalState([], [], PlayMode.Loop, 0.72f) { Quality = "flac" });
        var audio = new ScriptedAudioPlayer { ReadyFrames = 2, SeekFrames = 1 };
        var store = new AppStore(backend, new StaticSessions(session), local, audio);
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "初始取流切换测试内容就绪");
        var player = store.Player!;

        store.Play(0);
        WaitFor(store, () => backend.PlayUrlCalls == 1 && backend.LastQuality == "flac",
            "初始取流请求发出");
        store.SetQuality("320");
        WaitFor(store, () => backend.PlayUrlCalls == 2 && backend.LastQuality == "320",
            "初始取流期间切换音质发出新请求");
        Check(player.Loading && audio.LoadCount == 0 && audio.State != PlaybackState.Playing,
            "初始取流期间切音质冻结在起点且不加载旧地址");

        backend.ReleaseUrl();
        WaitStep(store, () => audio.State == PlaybackState.Playing && player.IsPlaying,
            "初始取流切换后新音质开始播放");
        Check(store.Quality == "320" && audio.LoadCount == 1 && audio.LastUrl == "url-320",
            "旧的初始质量响应晚到或被取消，不会覆盖新音质");
        bool synced = true;
        for (int i = 0; i < 12; i++)
        {
            Step(store);
            if (player.LyricIndex() != ExpectedLyric(audio.Position)
                || MathF.Abs(player.Position - (float)audio.Position) > 0.002f)
                synced = false;
        }
        Check(synced, "初始取流期间切换音质后歌词与音频时间同步");
    }

    private static void InitialQualityFailureRetriesPreviousQuality()
    {
        var session = new AuthSession("42", "tok", "", DateTimeOffset.MaxValue,
            new UserProfile("42", "测试", "测"), "state");
        var local = new MemoryLocalStateStore();
        local.Save(new LocalState([], [], PlayMode.Loop, 0.72f) { Quality = "flac" });
        var backend = new FakeBackend
        {
            RestoreSession = session,
            UrlForQuality = q => q == "128" ? "bad" : "good",
            HoldUrl = true,
        };
        var audio = new ScriptedAudioPlayer { ReadyFrames = 2, SeekFrames = 1, FailUrl = "bad" };
        var store = new AppStore(backend, new StaticSessions(session), local, audio);
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "初始音质失败恢复测试内容就绪");
        var player = store.Player!;

        store.Play(0);
        WaitFor(store, () => backend.PlayUrlCalls == 1 && backend.LastQuality == "flac",
            "初始音质失败恢复测试初始请求");
        store.SetQuality("128");
        WaitFor(store, () => backend.PlayUrlCalls == 2 && backend.LastQuality == "128",
            "初始取流期间切换音质请求发出");
        backend.ReleaseUrl();
        WaitStep(store, () => store.Quality == "flac" && audio.State == PlaybackState.Playing
            && player.IsPlaying && audio.LastUrl == "good",
            "初始新音源加载失败后按旧音质重新加载并播放");
        Check(player.Position >= 0f && player.LyricIndex() == ExpectedLyric(audio.Position)
            && store.TakeNotice() is { } notice && notice.Contains("加载失败"),
            "初始音质失败重试旧音质后歌词同步并给出提示");

        bool synced = true;
        for (int i = 0; i < 12; i++)
        {
            Step(store);
            if (player.LyricIndex() != ExpectedLyric(audio.Position)
                || MathF.Abs(player.Position - (float)audio.Position) > 0.002f)
                synced = false;
        }
        Check(synced, "初始音质失败重试后歌词继续逐帧同步");
    }

    private static void SeekIsTransactionalAndLyricsFollowTarget()
    {
        var backend = new FakeBackend();
        var local = new MemoryLocalStateStore();
        var audio = new DelayedSeekAudioPlayer { LoadFrames = 2, SeekFrames = 4, LoadingReportedPosition = 0 };
        var store = new AppStore(backend, new NullSessions(), local, audio);
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "定位事务测试内容就绪");
        var player = store.Player!;
        store.Play(0);
        WaitStep(store, () => audio.State == PlaybackState.Playing && player.IsPlaying, "定位事务测试开始播放");
        Step(store, 10);

        store.Seek(160f);
        Check(player.Loading && MathF.Abs(player.Position - 160f) < 0.001f
            && player.LyricIndex() == ExpectedLyric(160), "拖动定位后立即冻结在目标时间和目标歌词");
        bool targetHeld = true;
        int steps = 0;
        while (audio.State == PlaybackState.Loading && steps++ < 20)
        {
            Step(store);
            if (MathF.Abs(player.Position - 160f) > 0.001f
                || player.LyricIndex() != ExpectedLyric(160))
                targetHeld = false;
        }
        Check(targetHeld, "定位加载期间播放器上报旧位置或 0，歌词仍停在目标不跟随中间值");
        WaitStep(store, () => audio.State == PlaybackState.Playing && !player.Loading && player.Position >= 160f,
            "定位完成后恢复播放");
        Check(MathF.Abs(player.Position - (float)audio.Position) < 0.002f
            && player.LyricIndex() == ExpectedLyric(audio.Position),
            "定位完成后歌词时间等于真实音频时间");

        bool synced = true;
        for (int i = 0; i < 20; i++)
        {
            Step(store);
            if (MathF.Abs(player.Position - (float)audio.Position) > 0.002f
                || player.LyricIndex() != ExpectedLyric(audio.Position))
                synced = false;
        }
        Check(synced, "定位恢复后每一帧歌词都跟随真实音频时间");
    }

    private static void RepeatedAndPausedSeeksUseLatestTarget()
    {
        var backend = new FakeBackend();
        var local = new MemoryLocalStateStore();
        var audio = new DelayedSeekAudioPlayer { LoadFrames = 2, SeekFrames = 4, LoadingReportedPosition = 0 };
        var store = new AppStore(backend, new NullSessions(), local, audio);
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "连续定位测试内容就绪");
        var player = store.Player!;
        store.Play(0);
        WaitStep(store, () => audio.State == PlaybackState.Playing && player.IsPlaying, "连续定位测试开始播放");
        Step(store, 6);

        store.Seek(120f);
        Check(player.Loading && MathF.Abs(player.Position - 120f) < 0.001f, "第一次定位冻结在 120");
        store.Seek(180f);
        Check(player.Loading && MathF.Abs(player.Position - 180f) < 0.001f
            && player.LyricIndex() == ExpectedLyric(180), "连续定位以最后一次目标为准");
        bool held = true;
        int steps = 0;
        while (audio.State == PlaybackState.Loading && steps++ < 20)
        {
            Step(store);
            if (MathF.Abs(player.Position - 180f) > 0.001f || player.LyricIndex() != ExpectedLyric(180))
                held = false;
        }
        Check(held, "连续定位期间歌词始终停在最后目标");
        WaitStep(store, () => audio.State == PlaybackState.Playing && !player.Loading && player.Position >= 180f,
            "连续定位完成后从最后目标恢复");
        Check(MathF.Abs(player.Position - (float)audio.Position) < 0.002f
            && player.LyricIndex() == ExpectedLyric(audio.Position),
            "连续定位完成后歌词与音频同步");

        store.TogglePlay();
        WaitStep(store, () => audio.State == PlaybackState.Paused && !player.IsPlaying, "定位测试暂停");
        store.Seek(200f);
        Check(player.Loading && !player.IsPlaying && MathF.Abs(player.Position - 200f) < 0.001f
            && player.LyricIndex() == ExpectedLyric(200), "暂停中定位冻结到目标并保持暂停意图");
        bool pausedHeld = true;
        steps = 0;
        while (audio.State == PlaybackState.Loading && steps++ < 20)
        {
            Step(store);
            if (MathF.Abs(player.Position - 200f) > 0.001f || player.IsPlaying)
                pausedHeld = false;
        }
        Check(pausedHeld, "暂停定位期间保持目标位置和暂停状态");
        WaitStep(store, () => audio.State == PlaybackState.Paused && !player.Loading && !player.IsPlaying,
            "暂停定位完成后停在目标");
        Check(MathF.Abs(player.Position - 200f) < 0.002f
            && player.LyricIndex() == ExpectedLyric(200), "暂停定位完成后歌词停在目标");
        store.TogglePlay();
        WaitStep(store, () => audio.State == PlaybackState.Playing && player.IsPlaying && player.Position > 200f,
            "暂停定位后再次播放从目标继续");
        Check(player.LyricIndex() == ExpectedLyric(audio.Position), "暂停定位后恢复播放歌词同步");
    }

    private static void SeekRetriesAndFailsExplicitly()
    {
        var audio = new DelayedSeekAudioPlayer { LoadFrames = 1, SeekFrames = 3 };
        var clock = new PlaybackClock(audio);
        clock.Begin(0, true);
        clock.Attach("src", 240);
        for (int i = 0; i < 10 && !clock.IsLive; i++) clock.Tick();
        for (int i = 0; i < 10; i++) clock.Tick();

        audio.SeekFailuresRemaining = 1;
        int seeksBefore = audio.SeekCount;
        clock.Seek(100f);
        bool targetHeld = true;
        for (int i = 0; i < 40 && !clock.IsLive; i++)
        {
            clock.Tick();
            if (!clock.IsLive && MathF.Abs(clock.Position - 100f) > 0.001f) targetHeld = false;
        }
        Check(targetHeld, "定位被播放器忽略时保持目标时间不跳回旧播放位置");
        Check(clock.IsLive && audio.SeekCount > seeksBefore + 1
            && MathF.Abs(clock.Position - (float)audio.Position) < 0.002f
            && clock.Position >= 100f,
            "定位未生效时自动重新定位并确认同步后恢复播放");

        audio.SeekFailuresRemaining = 1;
        seeksBefore = audio.SeekCount;
        clock.Seek(50f);
        for (int i = 0; i < 40 && !clock.IsLive; i++) clock.Tick();
        Check(clock.IsLive && audio.SeekCount > seeksBefore + 1
            && MathF.Abs(clock.Position - (float)audio.Position) < 0.002f
            && clock.Position >= 50f && clock.Position < 100f,
            "向后定位被忽略时也会重新定位并与真实音频时间同步");

        var failedAudio = new DelayedSeekAudioPlayer { LoadFrames = 1, SeekFrames = 2, IgnoreAllSeeks = true };
        var failedClock = new PlaybackClock(failedAudio);
        failedClock.Begin(0, true);
        failedClock.Attach("src", 240);
        for (int i = 0; i < 10 && !failedClock.IsLive; i++) failedClock.Tick();
        for (int i = 0; i < 10; i++) failedClock.Tick();
        failedClock.Seek(100f);
        for (int i = 0; i < 80 && !failedClock.Failed; i++) failedClock.Tick();
        Check(failedClock.Failed && !failedClock.IsPlaying && failedClock.Error is not null
            && MathF.Abs(failedClock.Position - 100f) < 0.001f,
            "定位始终无法完成时显式失败而不是假装同步");
    }

    private static void StaleIntermediateSeekIsRejected()
    {
        var audio = new StaleIntermediateSeekPlayer();
        var clock = new PlaybackClock(audio);
        clock.Begin(120, true);
        clock.Attach("src", 240);
        clock.Tick();
        Check(clock.IsLive && MathF.Abs(clock.Position - 120f) < 0.05f, "旧定位结果测试前置：进入播放");
        clock.Seek(100f);
        clock.Seek(60f);
        clock.Tick();
        Check(clock.IsPreparing && MathF.Abs(clock.Position - 60f) < 0.001f,
            "连续向后定位时旧定位结果 100 不会被当作新目标 60 已完成");
        for (int i = 0; i < 30 && !clock.IsLive; i++) clock.Tick();
        Check(clock.IsLive && MathF.Abs(clock.Position - 60f) < 0.05f
            && MathF.Abs(clock.Position - (float)audio.Position) < 0.002f,
            "连续向后定位完成后才按最终目标 60 恢复播放");
    }

    private static void PausedSeekClampsToActualDuration()
    {
        var audio = new ClampedDurationAudioPlayer { ActualDuration = 30 };
        var clock = new PlaybackClock(audio);
        clock.Begin(0, true);
        clock.Attach("first", 31);
        for (int i = 0; i < 10 && !clock.IsLive; i++) clock.Tick();
        Check(clock.IsLive && Math.Abs(audio.Duration - 30) < 0.001, "元数据时长大于真实时长前置：进入播放");

        clock.Pause();
        clock.Tick();
        clock.Seek(30.5f);
        Check(MathF.Abs(clock.Position - 30f) < 0.002f,
            "暂停时定位到真实时长之后会夹到真实时长");
        for (int i = 0; i < 20 && !clock.IsLive && !clock.Failed; i++) clock.Tick();
        Check(clock.IsLive && !clock.Failed && MathF.Abs(clock.Position - 30f) < 0.002f,
            "暂停定位超过真实时长不会因反复校准失败");

        var pausedAudio = new ClampedDurationAudioPlayer { ActualDuration = 30 };
        var pausedClock = new PlaybackClock(pausedAudio);
        pausedClock.Begin(30.5, false);
        pausedClock.Attach("first", 31);
        for (int i = 0; i < 20 && !pausedClock.IsLive && !pausedClock.Failed; i++) pausedClock.Tick();
        Check(pausedClock.IsLive && !pausedClock.Failed
            && MathF.Abs(pausedClock.Position - 30f) < 0.002f && !pausedClock.IsPlaying,
            "暂停加载元数据末段位置会夹到真实时长且保持暂停");

        var swapAudio = new ClampedDurationAudioPlayer { ActualDuration = 30 };
        var swapClock = new PlaybackClock(swapAudio);
        swapClock.Begin(0, true);
        swapClock.Attach("first", 31);
        for (int i = 0; i < 10 && !swapClock.IsLive; i++) swapClock.Tick();
        swapClock.Pause();
        for (int i = 0; i < 10 && swapClock.IsPlaying; i++) swapClock.Tick();
        swapClock.Seek(29.98f);
        for (int i = 0; i < 10 && !swapClock.IsLive; i++) swapClock.Tick();
        swapAudio.ActualDuration = 29.95;
        swapClock.ReplaceSource("second", 31);
        for (int i = 0; i < 20 && !swapClock.IsLive && !swapClock.Failed; i++) swapClock.Tick();
        Check(swapClock.IsLive && !swapClock.Failed && !swapClock.IsPlaying
            && MathF.Abs(swapClock.Position - 29.95f) < 0.002f,
            "暂停换源到更短音源时同样按真实时长校准目标");
    }

    private static void LiveBufferingFreezesConfirmedTime()
    {
        var audio = new DelayedSeekAudioPlayer { LoadFrames = 1, SeekFrames = 2 };
        var clock = new PlaybackClock(audio);
        clock.Begin(0, true);
        clock.Attach("src", 240);
        for (int i = 0; i < 10 && !clock.IsLive; i++) clock.Tick();
        for (int i = 0; i < 50; i++) clock.Tick();
        Check(clock.IsLive, "缓冲测试前置：进入正常播放");
        float confirmed = clock.Position;
        audio.StartBuffering(frames: 5, reportedPosition: 999, resumeAt: confirmed + 0.3);
        bool frozen = true;
        for (int i = 0; i < 4; i++)
        {
            clock.Tick();
            if (MathF.Abs(clock.Position - confirmed) > 0.001f || !clock.Loading)
                frozen = false;
        }
        Check(frozen, "Live 缓冲加载期间规范时间冻结在最后确认位置，不读取播放器的异常上报");
        clock.Tick();
        Check(MathF.Abs(clock.Position - (float)audio.Position) < 0.002f
            && MathF.Abs(clock.Position - (confirmed + 0.3f)) < 0.002f,
            "缓冲结束恢复播放后规范时间跟随真实音频时间");
    }

    private static void ContentReloadStopsPlaybackStartedDuringReload()
    {
        var backend = new FakeBackend();
        var song = backend.Song;
        var saved = new LocalState([], [], PlayMode.Loop, 0.72f)
        {
            Playback = new PlaybackSnapshot([song], [0], [0], [], [], [], [], 0, PlayMode.Loop, 30f, true),
        };
        var audio = new ScriptedAudioPlayer { ReadyFrames = 2, SeekFrames = 1 };
        var store = NewStore(backend, audio, saved);
        var previous = store.Player!;

        store.TogglePlay();
        WaitStep(store, () => audio.State == PlaybackState.Playing, "重载竞态测试开始播放");

        backend.HoldDaily = true;
        store.Reload();
        Check(store.Content == LoadState.Loading, "重载竞态测试进入内容加载");
        store.TogglePlay();
        WaitStep(store, () => audio.State == PlaybackState.Playing, "重载期间重新开始播放");
        int stops = audio.StopCount;

        backend.ReleaseDaily();
        WaitFor(store, () => store.Content == LoadState.Ready && !ReferenceEquals(store.Player, previous),
            "重载竞态测试内容重新就绪");
        var restored = store.Player!;

        Check(audio.StopCount == stops + 1 && audio.State == PlaybackState.Idle,
            "内容重载完成后停止重载期间启动的音频");
        Check(restored.Playing == 0 && MathF.Abs(restored.Position - 30f) < 0.01f && !restored.IsPlaying,
            "重载完成后停在快照恢复位置且保持暂停");
    }
}
