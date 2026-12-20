using System;
using System.IO;
using System.Text;
using Spica.Render;
using SpicaKg.App;
using SpicaKg.Backend.Kugou;
using SpicaKg.UI;

internal static class Program
{
    private static int _failed;

    private static void Main()
    {
        ConfigDefaultsAndFile();
        EnvironmentOverrides();
        LruCleanup();
        TtlCleanup();
        ManagedCleanup();
        CacheSettingsPersistence();
        DisabledCleanupSkipped();
        CoverPathInvalidation();
        Console.WriteLine(_failed == 0 ? "CACHE TESTS PASSED" : $"CACHE TESTS FAILED: {_failed}");
        Environment.ExitCode = _failed;
    }

    private static void ConfigDefaultsAndFile()
    {
        string dir = TestDir("config-defaults");
        string file = Path.Combine(dir, "config.json");
        File.WriteAllText(file, """
        {
          "coverCache": {
            "maxMB": 96,
            "keepFiles": 30,
            "cleanup": "startup",
            "removeLegacy": false,
            "verbose": true
          }
        }
        """);
        var o = CoverCacheOptions.Load(file);
        Check(o.Cleanup == CoverCacheOptions.ModeStartup, "config cleanup");
        Check(o.MaxMB == 96, "config maxMB");
        Check(o.KeepMB == 96, "config keepMB clamped to maxMB");
        Check(o.KeepFiles == 30, "config keepFiles");
        Check(!o.RemoveLegacy, "config removeLegacy");
        Check(o.Verbose, "config verbose");
        Directory.Delete(dir, recursive: true);
    }

    private static void EnvironmentOverrides()
    {
        string dir = TestDir("config-env");
        string file = Path.Combine(dir, "config.json");
        File.WriteAllText(file, """{"coverCache":{"maxMB":100,"cleanup":"startup"}}""");
        Environment.SetEnvironmentVariable("SPICA_KG_COVER_CACHE_MAX_MB", "77");
        Environment.SetEnvironmentVariable("SPICA_KG_COVER_CACHE_CLEANUP", "off");
        Environment.SetEnvironmentVariable("SPICA_KG_COVER_CACHE_REMOVE_LEGACY", "0");
        var o = CoverCacheOptions.Load(file);
        Check(o.MaxMB == 77, "env maxMB override");
        Check(o.Cleanup == CoverCacheOptions.ModeOff, "env cleanup override");
        Check(!o.RemoveLegacy, "env bool override");
        Environment.SetEnvironmentVariable("SPICA_KG_COVER_CACHE_MAX_MB", null);
        Environment.SetEnvironmentVariable("SPICA_KG_COVER_CACHE_CLEANUP", null);
        Environment.SetEnvironmentVariable("SPICA_KG_COVER_CACHE_REMOVE_LEGACY", null);
        Directory.Delete(dir, recursive: true);
    }

    private static void LruCleanup()
    {
        string dir = TestDir("lru");
        string cache = Path.Combine(dir, "covers");
        Directory.CreateDirectory(cache);
        var now = DateTime.UtcNow;
        for (int i = 0; i < 12; i++)
        {
            string p = Path.Combine(cache, $"{i:x16}.png");
            File.WriteAllBytes(p, Encoding.ASCII.GetBytes("x"));
            File.SetLastAccessTimeUtc(p, now.AddDays(-i));
        }
        var options = new CoverCacheOptions
        {
            Cleanup = CoverCacheOptions.ModeAuto,
            MaxMB = 1,
            KeepMB = 1,
            MaxFiles = 5,
            KeepFiles = 3,
            TtlDays = 0,
            RecentProtectDays = 0,
        };
        new CoverCacheJanitor(cache, options).CleanupOnStartup();
        int left = Directory.GetFiles(cache, "*.png").Length;
        Check(left <= options.MaxFiles, "lru max files");
        Check(left <= options.KeepFiles, "lru keep files");
        Directory.Delete(dir, recursive: true);
    }

    private static void TtlCleanup()
    {
        string dir = TestDir("ttl");
        string cache = Path.Combine(dir, "covers");
        Directory.CreateDirectory(cache);
        string old = Path.Combine(cache, "0000000000000001.png");
        string fresh = Path.Combine(cache, "0000000000000002.png");
        File.WriteAllBytes(old, Encoding.ASCII.GetBytes("x"));
        File.WriteAllBytes(fresh, Encoding.ASCII.GetBytes("x"));
        File.SetLastAccessTimeUtc(old, DateTime.UtcNow.AddDays(-100));
        File.SetLastAccessTimeUtc(fresh, DateTime.UtcNow);
        var options = new CoverCacheOptions
        {
            MaxMB = 100,
            KeepMB = 100,
            MaxFiles = 100,
            KeepFiles = 100,
            TtlDays = 30,
            RecentProtectDays = 7,
        };
        new CoverCacheJanitor(cache, options).CleanupOnStartup();
        Check(!File.Exists(old), "ttl removed old");
        Check(File.Exists(fresh), "ttl kept fresh");
        Directory.Delete(dir, recursive: true);
    }

    private static void ManagedCleanup()
    {
        string dir = TestDir("managed");
        string cache = Path.Combine(dir, "covers");
        string legacy = Path.Combine(dir, "covers.legacy-v1");
        Directory.CreateDirectory(cache);
        Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy, "old.png"), "legacy");
        string managed = Path.Combine(cache, "0123456789abcdef.png");
        string userPhoto = Path.Combine(cache, "my-photo.png");
        string staleTemp = Path.Combine(cache, "0123456789abcdef.png.42.tmp");
        string userTemp = Path.Combine(cache, "notes.tmp");
        File.WriteAllBytes(managed, Encoding.ASCII.GetBytes("managed"));
        File.WriteAllBytes(userPhoto, Encoding.ASCII.GetBytes("user"));
        File.WriteAllBytes(staleTemp, Encoding.ASCII.GetBytes("tmp"));
        File.WriteAllBytes(userTemp, Encoding.ASCII.GetBytes("notes"));
        DateTime old = DateTime.UtcNow.AddDays(-100);
        File.SetLastWriteTimeUtc(staleTemp, old);
        File.SetLastAccessTimeUtc(userPhoto, old);
        foreach (string path in new[] { managed, staleTemp })
            File.SetLastAccessTimeUtc(path, old);
        var options = new CoverCacheOptions
        {
            Cleanup = CoverCacheOptions.ModeAuto,
            MaxMB = 100,
            KeepMB = 100,
            MaxFiles = 100,
            KeepFiles = 100,
            TtlDays = 30,
            RecentProtectDays = 0,
            RemoveLegacy = true,
        };
        new CoverCacheJanitor(cache, options, cleanupLegacy: false).CleanupOnStartup();
        Check(!File.Exists(staleTemp), "stale managed temp cleaned");
        Check(File.Exists(userTemp), "user temp file kept");
        Check(Directory.Exists(legacy), "custom cache dir keeps legacy sibling");

        string expiredManaged = Path.Combine(cache, "fedcba9876543210.png");
        File.WriteAllBytes(expiredManaged, Encoding.ASCII.GetBytes("managed"));
        File.SetLastAccessTimeUtc(expiredManaged, old);
        File.SetLastAccessTimeUtc(userPhoto, old);
        new CoverCacheJanitor(cache, options, cleanupLegacy: true).CleanupOnStartup();
        Check(!File.Exists(expiredManaged), "expired managed cover cleaned");
        Check(File.Exists(userPhoto), "user png in cache dir kept");
        Check(!Directory.Exists(legacy), "default cache dir cleans legacy sibling");
        Directory.Delete(dir, recursive: true);
    }

    private static void CacheSettingsPersistence()
    {
        string dir = TestDir("settings");
        string file = Path.Combine(dir, "config.json");
        var options = CoverCacheOptions.Load(file);
        Check(options.Enabled && options.MaxMB == 512, "cache enabled and default limit");
        options.ApplyLimit(128);
        options.Enabled = false;
        Check(options.Save(file), "cache settings save");
        string json = File.ReadAllText(file);
        Check(json.Contains("\"coverCache\"", StringComparison.Ordinal)
            && json.Contains("\"enabled\": false", StringComparison.Ordinal),
            "cache settings saved as camelCase json");
        var loaded = CoverCacheOptions.Load(file);
        Check(!loaded.Enabled, "cache enabled flag round trip");
        Check(loaded.MaxMB == 128 && loaded.KeepMB == 96 && loaded.MaxFiles == 1024 && loaded.KeepFiles == 768,
            "cache limit and watermarks round trip");

        var janitor = new CoverCacheJanitor(Path.Combine(dir, "covers"), loaded);
        janitor.UpdateUserSettings(true, 2048);
        Check(loaded.Enabled && loaded.MaxMB == 2048 && loaded.KeepMB == 1536,
            "janitor applies live cache settings");
        options.ApplyLimit(1);
        Check(options.MaxMB == CoverCacheOptions.MinMaxMB && options.KeepMB == 48
            && options.MaxFiles == 512 && options.KeepFiles == 384, "缓存上限下限收拢到可选范围");
        options.ApplyLimit(9999);
        Check(options.MaxMB == CoverCacheOptions.MaxMaxMB && options.KeepMB == 1536
            && options.MaxFiles == 16384 && options.KeepFiles == 12288, "缓存上限上限收拢到可选范围");
        File.WriteAllText(file, """{"coverCache":{"maxMB":4096}}""");
        Check(CoverCacheOptions.Load(file).MaxMB == CoverCacheOptions.MaxMaxMB, "配置文件缓存上限收拢到可选范围");
        Directory.Delete(dir, recursive: true);
    }

    private static void DisabledCleanupSkipped()
    {
        string dir = TestDir("disabled");
        string cache = Path.Combine(dir, "covers");
        Directory.CreateDirectory(cache);
        string managed = Path.Combine(cache, "0123456789abcdef.png");
        File.WriteAllBytes(managed, Encoding.ASCII.GetBytes("x"));
        File.SetLastAccessTimeUtc(managed, DateTime.UtcNow.AddDays(-100));
        var options = new CoverCacheOptions
        {
            Enabled = false,
            Cleanup = CoverCacheOptions.ModeAuto,
            MaxMB = 1,
            KeepMB = 1,
            MaxFiles = 1,
            KeepFiles = 1,
            TtlDays = 1,
            RecentProtectDays = 0,
        };
        new CoverCacheJanitor(cache, options, cleanupLegacy: false).CleanupOnStartup();
        Check(File.Exists(managed), "disabled cache skips cleanup");
        Directory.Delete(dir, recursive: true);
    }

    private static void CoverPathInvalidation()
    {
        string missing = Path.Combine(Path.GetTempPath(), $"spica-missing-cover-{Guid.NewGuid():N}.png");
        using var atlas = new Atlas(new DummyRenderBackend(), 1024);
        atlas.ReserveImages(8);
        using var store = new ImageStore(atlas, 1024 * 1024, synchronousDecode: true);
        var assets = ViewAssets.Load(store);
        assets.Register("stale-handle", missing, CoverSlot.Small);
        assets.Register("stale-path", missing, CoverSlot.Small);

        var first = assets.ResolveCover("stale-handle", CoverRole.Thumb, out bool firstPathKnown);
        Check(first is null && firstPathKnown, "缺失缓存文件首次解析进入加载");
        store.BeginFrame(1);
        var second = assets.ResolveCover("stale-handle", CoverRole.Thumb, out bool secondPathKnown);
        Check(second is null && !secondPathKnown, "缺失缓存文件解码失败后失效路径允许重新请求");
        Check(!assets.TryGetSmallPath("stale-path", out _), "缺失缓存文件不再作为可用封面路径返回");
    }

    private static string TestDir(string name)
    {
        string dir = Path.Combine(Path.GetTempPath(), "spica-cache-tests", name);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void SetEnv(string name, string? value) => Environment.SetEnvironmentVariable(name, value);

    private static void Check(bool condition, string message)
    {
        if (condition) return;
        Console.Error.WriteLine("FAIL " + message);
        _failed++;
    }
}
