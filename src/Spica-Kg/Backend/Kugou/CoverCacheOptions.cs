using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpicaKg.Backend.Kugou;


public sealed class CoverCacheOptions
{
    public const string DefaultFileName = "config.json";
    public const string ModeAuto = "auto";
    public const string ModeStartup = "startup";
    public const string ModeOff = "off";

    
    public string Cleanup { get; set; } = ModeAuto;
    public int MaxMB { get; set; } = 512;
    public int KeepMB { get; set; } = 384;
    public int MaxFiles { get; set; } = 3000;
    public int KeepFiles { get; set; } = 2400;
    public int TtlDays { get; set; } = 180;
    public int RecentProtectDays { get; set; } = 7;
    public bool RemoveLegacy { get; set; } = true;
    public bool Verbose { get; set; }

    public bool CleanupEnabled => !string.Equals(Cleanup, ModeOff, StringComparison.OrdinalIgnoreCase);
    public bool IncrementalEnabled => string.Equals(Cleanup, ModeAuto, StringComparison.OrdinalIgnoreCase);

    public static string DefaultConfigPath()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".spica-kg", DefaultFileName);

    public static CoverCacheOptions Load(string? path = null)
    {
        var options = new CoverCacheOptions();
        string file = path ?? DefaultConfigPath();
        try
        {
            if (File.Exists(file))
            {
                var stored = JsonSerializer.Deserialize(File.ReadAllText(file), SpicaConfigJsonContext.Default.AppConfig);
                if (stored?.CoverCache is { } section)
                {
                    options.Cleanup = section.Cleanup ?? options.Cleanup;
                    options.MaxMB = section.MaxMB ?? options.MaxMB;
                    options.KeepMB = section.KeepMB ?? options.KeepMB;
                    options.MaxFiles = section.MaxFiles ?? options.MaxFiles;
                    options.KeepFiles = section.KeepFiles ?? options.KeepFiles;
                    options.TtlDays = section.TtlDays ?? options.TtlDays;
                    options.RecentProtectDays = section.RecentProtectDays ?? options.RecentProtectDays;
                    options.RemoveLegacy = section.RemoveLegacy ?? options.RemoveLegacy;
                    options.Verbose = section.Verbose ?? options.Verbose;
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Config] load failed ({file}): {ex.Message}");
        }

        ApplyEnvironment(options);
        options.Normalize();
        return options;
    }

    private static void ApplyEnvironment(CoverCacheOptions o)
    {
        o.Cleanup = Env("SPICA_KG_COVER_CACHE_CLEANUP") ?? o.Cleanup;
        o.MaxMB = EnvInt("SPICA_KG_COVER_CACHE_MAX_MB") ?? o.MaxMB;
        o.KeepMB = EnvInt("SPICA_KG_COVER_CACHE_KEEP_MB") ?? o.KeepMB;
        o.MaxFiles = EnvInt("SPICA_KG_COVER_CACHE_MAX_FILES") ?? o.MaxFiles;
        o.KeepFiles = EnvInt("SPICA_KG_COVER_CACHE_KEEP_FILES") ?? o.KeepFiles;
        o.TtlDays = EnvInt("SPICA_KG_COVER_CACHE_TTL_DAYS") ?? o.TtlDays;
        o.RecentProtectDays = EnvInt("SPICA_KG_COVER_CACHE_RECENT_DAYS") ?? o.RecentProtectDays;
        o.RemoveLegacy = EnvBool("SPICA_KG_COVER_CACHE_REMOVE_LEGACY") ?? o.RemoveLegacy;
        o.Verbose = EnvBool("SPICA_KG_COVER_CACHE_VERBOSE") ?? o.Verbose;
    }

    private static string? Env(string name)
    {
        string? value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static int? EnvInt(string name)
        => int.TryParse(Env(name), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out int value) ? value : null;

    private static bool? EnvBool(string name)
    {
        string? value = Env(name);
        if (value is null) return null;
        return value switch
        {
            "1" or "true" or "TRUE" or "yes" or "on" => true,
            "0" or "false" or "FALSE" or "no" or "off" => false,
            _ => null,
        };
    }

    private void Normalize()
    {
        Cleanup = string.IsNullOrWhiteSpace(Cleanup) ? ModeAuto : Cleanup.Trim().ToLowerInvariant();
        if (Cleanup is not (ModeAuto or ModeStartup or ModeOff)) Cleanup = ModeAuto;

        MaxMB = Math.Max(1, MaxMB);
        KeepMB = Math.Max(1, KeepMB);
        if (KeepMB > MaxMB) KeepMB = MaxMB;

        MaxFiles = Math.Max(1, MaxFiles);
        KeepFiles = Math.Max(1, KeepFiles);
        if (KeepFiles > MaxFiles) KeepFiles = MaxFiles;

        TtlDays = Math.Max(0, TtlDays);
        RecentProtectDays = Math.Max(0, RecentProtectDays);
    }
}


public sealed class AppConfig
{
    public CoverCacheConfig? CoverCache { get; set; }
}

public sealed class CoverCacheConfig
{
    public string? Cleanup { get; set; }
    public int? MaxMB { get; set; }
    public int? KeepMB { get; set; }
    public int? MaxFiles { get; set; }
    public int? KeepFiles { get; set; }
    public int? TtlDays { get; set; }
    public int? RecentProtectDays { get; set; }
    public bool? RemoveLegacy { get; set; }
    public bool? Verbose { get; set; }
}

[JsonSerializable(typeof(AppConfig))]
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, WriteIndented = true)]
internal partial class SpicaConfigJsonContext : JsonSerializerContext
{
}
