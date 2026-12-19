using System;
using System.IO;
using System.Threading.Tasks;
using Spica.Hosting;
using SpicaKg.UI.WindowChrome;

namespace SpicaKg;

internal static class Program
{
    private static readonly WindowChromeStyle ChromeStyle = WindowChromeStyle.Current;

    private static readonly HostOptions Options = new()
    {
        MinWindowWidth = 800,
        MinWindowHeight = 560,
        // Spica-Kg 自绘窗口边框和标题栏按钮（macOS 保留系统红绿灯，窗口仍由应用铺满）
        OverlayChrome = true,
        TransparentWindow = ChromeStyle.TransparentWindow,
        WindowCornerRadius = ChromeStyle.CornerRadius,
    };

    private static void Main(string[] args)
    {
        // 兜底：任何遗漏的后台任务异常只记录日志，不让进程因未观察异常退出
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Console.Error.WriteLine("[task] unobserved exception: " + e.Exception.GetBaseException().Message);
            e.SetObserved();
        };
        try
        {
            
            int record = Array.IndexOf(args, "--record-snapshot");
            if (record >= 0)
            {
                string dir = record + 1 < args.Length ? args[record + 1] : Path.Combine("src", "Spica-Kg", "Data");
                SpicaKg.Backend.Fixture.SnapshotRecorder.RecordAsync(dir).GetAwaiter().GetResult();
                return;
            }

            var app = new SpicaKgApp();
            SingleInstance? singleInstance = null;
#if !DEBUG
            if (Environment.GetEnvironmentVariable("SPICA_HEADLESS") is null)
            {
                singleInstance = SingleInstance.TryAcquire(app.RequestShowFromSecondInstance, out bool alreadyRunning);
                if (alreadyRunning) return;
            }
#endif

            try
            {
#if DEBUG
                if (Spica.Recording.InputRecorder.TryCreate() is { } recorder)
                {
                    AppHost.Run(app, Options, sink: recorder);
                    return;
                }
#endif

                AppHost.Run(app, Options);
            }
            finally
            {
                singleInstance?.Dispose();
            }
        }
        catch (Exception ex)
        {
            
            Console.Error.WriteLine("[fatal] " + ex);
            Environment.ExitCode = 1;
        }
    }
}
