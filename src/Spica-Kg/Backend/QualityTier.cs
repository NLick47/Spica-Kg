using System;

namespace SpicaKg.Backend;


internal static class QualityTier
{
    public const string Standard = "128";
    public const string High = "320";
    public const string Lossless = "flac";
    public const string HiRes = "high";

    public static readonly string[] Ordered = [Standard, High, Lossless, HiRes];

    public static bool IsKnown(string? tier)
    {
        foreach (string candidate in Ordered)
            if (string.Equals(candidate, tier, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static string Normalize(string? tier)
    {
        foreach (string candidate in Ordered)
            if (string.Equals(candidate, tier, StringComparison.OrdinalIgnoreCase))
                return candidate;
        if (string.Equals(tier, "best", StringComparison.OrdinalIgnoreCase)) return HiRes;
        return Lossless;
    }

    public static string Label(string? tier) => Normalize(tier) switch
    {
        High => "高品",
        Lossless => "无损",
        HiRes => "Hi-Res",
        _ => "标准",
    };

    public static int SongRank(string? quality) => quality switch
    {
        "Hi-Res" => 3,
        "FLAC" => 2,
        "320K" => 1,
        _ => 0,
    };
}
