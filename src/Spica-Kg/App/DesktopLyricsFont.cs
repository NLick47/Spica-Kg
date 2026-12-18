using System;

namespace SpicaKg.App;

// 桌面歌词字号档位：四档离散取值，避免任意字号反复重烘字形把图集撑满
public static class DesktopLyricsFont
{
    public const float DefaultSize = 28f;
    public static readonly float[] Sizes = [22f, 28f, 34f, 40f];

    public static float Normalize(float size)
    {
        if (!float.IsFinite(size) || size <= 0f) return DefaultSize;
        int best = 0;
        float bestDiff = MathF.Abs(Sizes[0] - size);
        for (int i = 1; i < Sizes.Length; i++)
        {
            float diff = MathF.Abs(Sizes[i] - size);
            if (diff >= bestDiff) continue;
            bestDiff = diff;
            best = i;
        }
        return Sizes[best];
    }

    public static int IndexOf(float size)
    {
        float normalized = Normalize(size);
        for (int i = 0; i < Sizes.Length; i++)
            if (MathF.Abs(Sizes[i] - normalized) < 0.01f) return i;
        return 0;
    }

    public static float Step(float size, int delta)
    {
        int index = Math.Clamp(IndexOf(size) + delta, 0, Sizes.Length - 1);
        return Sizes[index];
    }

    public static string Label(float size) => IndexOf(size) switch
    {
        0 => "小",
        1 => "标准",
        2 => "大",
        _ => "特大",
    };
}
