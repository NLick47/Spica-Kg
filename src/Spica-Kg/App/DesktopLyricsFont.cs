using System;

namespace SpicaKg.App;

// 桌面歌词字号档位：四档离散取值，避免任意字号反复重烘字形把图集撑满
public static class DesktopLyricsFont
{
    public const float DefaultSize = 28f;
    private static readonly float[] Values = [22f, 28f, 34f, 40f];
    public static ReadOnlySpan<float> Sizes => Values;

    public static float Normalize(float size)
    {
        if (!float.IsFinite(size) || size <= 0f) return DefaultSize;
        int best = 0;
        float bestDiff = MathF.Abs(Values[0] - size);
        for (int i = 1; i < Values.Length; i++)
        {
            float diff = MathF.Abs(Values[i] - size);
            if (diff >= bestDiff) continue;
            bestDiff = diff;
            best = i;
        }
        return Values[best];
    }

    public static int IndexOf(float size)
    {
        float normalized = Normalize(size);
        for (int i = 0; i < Values.Length; i++)
            if (MathF.Abs(Values[i] - normalized) < 0.01f) return i;
        return 0;
    }

    public static float Step(float size, int delta)
    {
        int index = Math.Clamp(IndexOf(size) + delta, 0, Values.Length - 1);
        return Values[index];
    }

    public static string Label(float size) => IndexOf(size) switch
    {
        0 => "小",
        1 => "标准",
        2 => "大",
        _ => "特大",
    };
}
