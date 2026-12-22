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
    private static void QualityFallbackByAuth()
    {
        var local = new MemoryLocalStateStore();
        local.Save(new LocalState([], [], PlayMode.Loop, 0.72f) { Quality = "flac" });
        var backend = new FakeBackend();
        var store = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "未登录内容就绪");
        Check(store.Quality == "128", "未登录时显示并播放标准音质");
        store.Play(0);
        WaitFor(store, () => backend.LastQuality is not null, "未登录获取播放地址");
        Check(backend.LastQuality == "128", "未登录请求标准音质");

        store.SetQuality("flac");
        Check(store.Quality == "128" && store.TakeNotice() is { } locked && locked.Contains("登录"),
            "未登录切换高音质被拦截并提示登录");
        store.Flush(force: true);
        Check(local.Load().Quality == "flac", "未登录保留已保存的高音质偏好");

        var session = new AuthSession("42", "tok", "", DateTimeOffset.MaxValue,
            new UserProfile("42", "测试", "测"), "state");
        var signedBackend = new FakeBackend { RestoreSession = session };
        var signed = new AppStore(signedBackend, new StaticSessions(session), local, new ScriptedAudioPlayer());
        signed.Start();
        WaitFor(signed, () => signed.Content == LoadState.Ready, "登录后内容就绪");
        Check(signed.Quality == "flac", "登录后恢复高音质偏好");
        signed.Play(0);
        WaitFor(signed, () => signedBackend.LastQuality is not null, "登录后获取播放地址");
        Check(signedBackend.LastQuality == "flac", "登录后请求无损音质");

        signed.SetQuality("320");
        Check(signed.Quality == "320", "登录后可切换音质");
        signed.Flush(force: true);
        Check(local.Load().Quality == "320", "登录后音质偏好落盘");

        signed.SignOut();
        WaitFor(signed, () => signed.Content == LoadState.Ready && signed.Quality == "128",
            "退出登录降回标准音质");
        signed.Flush(force: true);
        Check(local.Load().Quality == "320", "退出登录不覆盖高音质偏好");
    }

    private static void LegacyBestQualityPreference()
    {
        Check(QualityTier.Normalize("best") == QualityTier.HiRes
            && QualityTier.Label("best") == "Hi-Res"
            && QualityTier.Ordered.Length == 4
            && QualityTier.Ordered[^1] == QualityTier.HiRes,
            "旧最高音质偏好映射回 Hi-Res，不再提供重复档位");
        var session = new AuthSession("42", "tok", "", DateTimeOffset.MaxValue,
            new UserProfile("42", "测试", "测"), "state");
        var backend = new FakeBackend { RestoreSession = session };
        var local = new MemoryLocalStateStore();
        local.Save(new LocalState([], [], PlayMode.Loop, 0.72f) { Quality = "best" });
        var store = new AppStore(backend, new StaticSessions(session), local, new ScriptedAudioPlayer());
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "旧最高音质内容就绪");
        Check(store.Quality == QualityTier.HiRes, "登录后旧最高音质偏好恢复为 Hi-Res");
        store.Play(0);
        WaitFor(store, () => backend.LastQuality is not null, "Hi-Res 取流请求");
        Check(backend.LastQuality == QualityTier.HiRes, "旧最高音质偏好按 Hi-Res 传给后端");
    }

    private static void AutoCheckInOncePerDay()
    {
        var session = new AuthSession("42", "tok", "", DateTimeOffset.MaxValue,
            new UserProfile("42", "测试", "测"), "state");
        var backend = new FakeBackend { RestoreSession = session };
        var local = new MemoryLocalStateStore();
        var store = new AppStore(backend, new StaticSessions(session), local, new ScriptedAudioPlayer());
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready && store.CheckInDay.Length == 10, "自动签到完成");

        Check(backend.CheckInCalls == 1, "恢复登录后自动签到一次", backend.CheckInCalls.ToString());
        Check(store.CheckedInToday && store.CheckInResult.Contains("签到成功"), "签到结果记录为今日已完成");
        Check(store.TakeNotice() is { } notice && notice.Contains("签到成功"), "首次签到成功给出提示");
        store.Flush(force: true);
        var persisted = local.Load();
        Check(persisted.CheckInDay == store.CheckInDay && persisted.CheckInUserId == "42"
            && persisted.CheckInResult == store.CheckInResult, "签到日期、账号与结果落盘");

        var backend2 = new FakeBackend { RestoreSession = session };
        var store2 = new AppStore(backend2, new StaticSessions(session), local, new ScriptedAudioPlayer());
        store2.Start();
        WaitFor(store2, () => store2.Content == LoadState.Ready, "第二次启动内容就绪");
        Step(store2, 3);
        Check(backend2.CheckInCalls == 0, "同一天重复启动不重复签到", backend2.CheckInCalls.ToString());
    }

    private static void DiscoverFeedTests()
    {
        var backend = new FakeBackend();
        var heroSongs = new[] { MakeSong("hero0", "Hero 0"), MakeSong("hero1", "Hero 1"), MakeSong("hero2", "Hero 2") };
        backend.DiscoverFeed = new DiscoverFeed(
            [
                new DiscoverCard(3101, "概念er新推", "概念er新推", heroSongs),
                new DiscoverCard(3005, "潮流尝鲜", "潮流尝鲜", [MakeSong("fresh0", "Fresh 0")]),
            ],
            [
                new DiscoverBlindBox([new DiscoverBlindTag(1, "摇滚", [MakeSong("rock0", "Rock 0")])]),
                new DiscoverBlindBox([new DiscoverBlindTag(9, "纯音乐", [MakeSong("pure0", "Pure 0")])]),
            ],
            [new DiscoverNewSongs("all", "全部", [MakeSong("new0", "New 0")])],
            [new Album("album1", "新碟", "歌手", "11", "cover", "", "2026-12-01")]);
        var store = NewStore(backend, new ScriptedAudioPlayer());
        var player = store.Player;
        player.Page = Page.Discover;

        Check(store.ShowPageSkeleton(Page.Discover), "探索发现首屏数据未就绪时显示骨架");
        Step(store);
        WaitFor(store, () => !store.ShowPageSkeleton(Page.Discover), "探索发现数据就绪");
        Check(player.DiscoverCards.Length == 2 && player.DiscoverBlindBoxes.Length == 2
            && player.DiscoverNewSongs.Length == 1 && player.DiscoverAlbums.Length == 1,
            "探索发现装载卡片、盲盒、新歌与新碟");
        Check(player.DiscoverCardTracksAt(0).Length == 3
            && player.DiscoverBlindTracksAt(1, 0).Length == 1
            && player.DiscoverNewSongTracksAt(0).Length == 1,
            "探索发现把各区块歌曲映射为可播放曲目");
        Check(player[player.DiscoverCardTracksAt(0)[1]].Id == "hero1", "探索发现曲目索引指向对应歌曲");

        Step(store, 2);
        Check(backend.DiscoverCalls == 1, "探索发现数据加载一次后不重复请求", backend.DiscoverCalls.ToString());

        player.OpenDiscoverDetail("概念er新推", player.DiscoverCardTracksAt(0));
        Check(player.DiscoverDetailOpen && player.DiscoverDetailTitle == "概念er新推"
            && player.DiscoverDetailTracks.Length == 3, "打开探索发现详情子页保留标题与全部曲目");
        player.CloseDiscoverDetail();
        Check(!player.DiscoverDetailOpen && player.DiscoverDetailTracks.Length == 0
            && player.DiscoverDetailTitle.Length == 0, "关闭探索发现详情子页清空临时状态");

        store.PlayFrom(player.DiscoverCardTracksAt(0), 1, "概念er新推");
        WaitFor(store, () => player.Playing == player.DiscoverCardTracksAt(0)[1], "探索发现卡片歌曲进入播放");
        Check(player.Current.Id == "hero1", "探索发现播放起点与卡片曲目一致");

        var empty = new PlayerState(
            new Catalog([], [], [], [], [], [], new Dictionary<string, LyricLine[]>()),
            new DailyRecommend("", "", []));
        empty.SetDiscoverFeed(new DiscoverFeed([], [], [], []));
        Check(empty.DiscoverCards.Length == 0 && empty.DiscoverCardTracksAt(0).Length == 0
            && empty.DiscoverBlindTracksAt(0, 0).Length == 0 && empty.DiscoverNewSongTracksAt(0).Length == 0,
            "探索发现空数据时各区块安全返回空曲目");
    }

    private static bool WaitForUpdateVersion(AppUpdateChecker checker, string version, int timeoutMs = 3000)
    {
        var sw = Stopwatch.StartNew();
        while (checker.Version != version)
        {
            if (sw.ElapsedMilliseconds > timeoutMs) return false;
            Thread.Sleep(10);
        }
        return true;
    }

    private static bool WaitForUpdateState(AppUpdateChecker checker, UpdateCheckState state, int timeoutMs = 3000)
    {
        var sw = Stopwatch.StartNew();
        while (checker.State != state)
        {
            if (sw.ElapsedMilliseconds > timeoutMs) return false;
            Thread.Sleep(10);
        }
        return true;
    }

    private static void AppUpdateCheckerTests()
    {
        Check(AppUpdateChecker.TryParseVersion("v1.2.3", out var parsedVersion) && parsedVersion == new Version(1, 2, 3),
            "更新版本号解析");
        Check(!AppUpdateChecker.TryParseVersion("1.2", out _) && !AppUpdateChecker.TryParseVersion("1.2.3+abc", out _),
            "更新版本拒绝非三段版本号或带源码后缀");
        using var handler = new UpdateCheckHandler();
        using var http = new HttpClient(handler);
        using (var versioned = new AppUpdateChecker("0.1.0", "https://update.test/latest", http))
            Check(versioned.CurrentVersionText == "0.1.0", "关于页显示当前版本号");
        using (var checker = new AppUpdateChecker("0.1.0", "https://update.test/latest", http))
        {
            checker.Start();
            Check(WaitForUpdateVersion(checker, "0.2.0"), "启动检查发现新版本");
        }
        using (var same = new AppUpdateChecker("0.2.0", "https://update.test/latest", http))
        {
            same.Start();
            Check(!WaitForUpdateVersion(same, "0.2.0", 300), "已是最新版本时不显示更新");
            Check(same.Version is null, "已是最新版本时更新版本为空");
        }
        using (var older = new AppUpdateChecker("0.3.0", "https://update.test/latest", http))
        {
            older.Start();
            Check(!WaitForUpdateVersion(older, "0.2.0", 300), "本地版本更新时不提示旧版本");
            Check(WaitForUpdateState(older, UpdateCheckState.UpToDate), "启动检查最新版本记录为已是最新");
        }
        using (var manual = new AppUpdateChecker("0.1.0", "https://update.test/latest", http))
        {
            Check(manual.State == UpdateCheckState.Idle && manual.Version is null, "未检查时手动更新状态为空闲");
            Check(manual.CheckNow(), "手动检查更新启动");
            Check(WaitForUpdateVersion(manual, "0.2.0")
                && manual.State == UpdateCheckState.UpdateAvailable, "手动检查发现新版本");
        }
        using (var manualSame = new AppUpdateChecker("0.2.0", "https://update.test/latest", http))
        {
            Check(manualSame.CheckNow(), "手动检查最新版本启动");
            Check(WaitForUpdateState(manualSame, UpdateCheckState.UpToDate)
                && manualSame.Version is null, "手动检查提示已是最新版本");
        }
        using (var failed = new AppUpdateChecker("0.1.0", "https://update.test/missing", http))
        {
            Check(failed.CheckNow(), "手动检查失败场景启动");
            Check(WaitForUpdateState(failed, UpdateCheckState.Failed)
                && failed.ErrorMessage is { Length: > 0 }, "手动检查失败给出状态与提示");
        }
        using (var localBuild = new AppUpdateChecker(null, "https://update.test/latest", http))
        {
            Check(localBuild.CheckNow(), "本地构建仍允许手动检查更新");
            Check(WaitForUpdateState(localBuild, UpdateCheckState.UpToDate, 3000)
                || WaitForUpdateState(localBuild, UpdateCheckState.UpdateAvailable, 30),
                "本地构建手动检查更新完成");
        }
        string? previousUpdateEnv = Environment.GetEnvironmentVariable("SPICA_KG_UPDATE");
        Environment.SetEnvironmentVariable("SPICA_KG_UPDATE", "0");
        try
        {
            using var disabled = new AppUpdateChecker("0.1.0", "https://update.test/latest", http);
            int disabledChanged = 0;
            disabled.Changed += () => disabledChanged++;
            Check(!disabled.CheckNow() && disabled.State == UpdateCheckState.Failed
                && disabled.ErrorMessage is { Length: > 0 } && disabledChanged > 0,
                "更新检查被环境变量禁用时拒绝手动检查并提示，同时通知界面刷新");
        }
        finally
        {
            Environment.SetEnvironmentVariable("SPICA_KG_UPDATE", previousUpdateEnv);
        }
    }

    private sealed class UpdateCheckHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string path = request.RequestUri?.AbsolutePath ?? "";
            if (path.EndsWith("/latest", StringComparison.Ordinal))
            {
                const string json = """{"tag_name":"v0.2.0","html_url":"https://github.com/NLick47/Spica-Kg/releases/tag/v0.2.0"}""";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
