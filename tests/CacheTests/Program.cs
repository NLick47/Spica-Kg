using System;
using System.IO;
using System.Text;
using SpicaKg.Backend.Kugou;

internal static class Program
{
    private static int _failed;

    private static void Main()
    {
        ConfigDefaultsAndFile();
        EnvironmentOverrides();
        LruCleanup();
        TtlCleanup();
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
        string old = Path.Combine(cache, "old.png");
        string fresh = Path.Combine(cache, "fresh.png");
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
