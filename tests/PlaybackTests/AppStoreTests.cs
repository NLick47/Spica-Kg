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
        Check(store.Player!.Quality == "128", "未登录时显示并播放标准音质");
        store.Play(0);
        WaitFor(store, () => backend.LastQuality is not null, "未登录获取播放地址");
        Check(backend.LastQuality == "128", "未登录请求标准音质");

        store.SetQuality("flac");
        Check(store.Player.Quality == "128" && store.TakeNotice() is { } locked && locked.Contains("登录"),
            "未登录切换高音质被拦截并提示登录");
        store.Flush(force: true);
        Check(local.Load().Quality == "flac", "未登录保留已保存的高音质偏好");

        var session = new AuthSession("42", "tok", "", DateTimeOffset.MaxValue,
            new UserProfile("42", "测试", "测"), "state");
        var signedBackend = new FakeBackend { RestoreSession = session };
        var signed = new AppStore(signedBackend, new StaticSessions(session), local, new ScriptedAudioPlayer());
        signed.Start();
        WaitFor(signed, () => signed.Content == LoadState.Ready, "登录后内容就绪");
        Check(signed.Player!.Quality == "flac", "登录后恢复高音质偏好");
        signed.Play(0);
        WaitFor(signed, () => signedBackend.LastQuality is not null, "登录后获取播放地址");
        Check(signedBackend.LastQuality == "flac", "登录后请求无损音质");

        signed.SetQuality("320");
        Check(signed.Player.Quality == "320", "登录后可切换音质");
        signed.Flush(force: true);
        Check(local.Load().Quality == "320", "登录后音质偏好落盘");

        signed.SignOut();
        WaitFor(signed, () => signed.Content == LoadState.Ready && signed.Player is { Quality: "128" },
            "退出登录降回标准音质");
        signed.Flush(force: true);
        Check(local.Load().Quality == "320", "退出登录不覆盖高音质偏好");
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

    private static void AppUpdateCheckerTests()
    {
        Check(AppUpdateChecker.TryParseVersion("v1.2.3", out var parsedVersion) && parsedVersion == new Version(1, 2, 3),
            "更新版本号解析");
        Check(!AppUpdateChecker.TryParseVersion("1.2", out _) && !AppUpdateChecker.TryParseVersion("1.2.3+abc", out _),
            "更新版本拒绝非三段版本号或带源码后缀");

        using var handler = new UpdateCheckHandler();
        using var http = new HttpClient(handler);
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
