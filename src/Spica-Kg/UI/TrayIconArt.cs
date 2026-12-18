using System;
using Spica.Abstractions;
using Spica.Runtime;

namespace SpicaKg.UI;

// 应用自绘的托盘图标：
// - macOS 菜单栏使用圆形音符 Logo（黑色 + alpha 模板图），由系统自动适配深浅色菜单栏；
// - Windows 托盘使用圆角渐变底 + 白色音符。
// 不依赖图片资源文件，系统按当前 DPI 请求多大就按多大栅格化。
internal static class TrayIconArt
{
    private const int Samples = 4;
    private const int LogoSamples = 6;

    private static readonly Color AccentTop = new(16, 132, 255);
    private static readonly Color AccentMid = new(60, 176, 255);
    private static readonly Color AccentBottom = new(86, 94, 232);
    private static readonly Color NoteInk = new(255, 255, 255);

    public static TrayIconImage Render(int size)
    {
        size = Math.Clamp(size, 12, 256);
        return OperatingSystem.IsMacOS() ? RenderLogo(size) : RenderBadge(size);
    }

    // macOS 菜单栏圆形 Logo：实心圆底 + 中间镂空音符，模板渲染后与原菜单栏图标一致。
    public static TrayIconImage RenderLogo(int size)
    {
        size = Math.Clamp(size, 12, 256);
        const int S = LogoSamples;
        const int Total = S * S;
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int ink = 0;
                for (int sy = 0; sy < S; sy++)
                {
                    float v = (y + (sy + 0.5f) / S) / size;
                    for (int sx = 0; sx < S; sx++)
                    {
                        float u = (x + (sx + 0.5f) / S) / size;
                        if (InLogoDisc(u, v) && !InNote(u, v)) ink++;
                    }
                }
                if (ink == 0)
                {
                    pixels[y * size + x] = Color.Transparent;
                    continue;
                }
                byte alpha = (byte)((ink * 255 + Total / 2) / Total);
                pixels[y * size + x] = new Color(0, 0, 0, alpha);
            }
        }
        return new TrayIconImage(size, size, pixels);
    }

    private static bool InLogoDisc(float u, float v)
    {
        float dx = u - 0.5f, dy = v - 0.5f;
        return dx * dx + dy * dy <= 0.46f * 0.46f;
    }

    private static TrayIconImage RenderBadge(int size)
    {
        const int TotalSamples = Samples * Samples;
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float r = 0f, g = 0f, b = 0f;
                int hits = 0;
                for (int sy = 0; sy < Samples; sy++)
                {
                    for (int sx = 0; sx < Samples; sx++)
                    {
                        float u = (x + (sx + 0.5f) / Samples) / size;
                        float v = (y + (sy + 0.5f) / Samples) / size;
                        if (!InBadge(u, v)) continue;
                        hits++;
                        Color color = InNote(u, v) ? NoteInk : BadgeColor(u, v);
                        r += color.R;
                        g += color.G;
                        b += color.B;
                    }
                }
                if (hits == 0)
                {
                    pixels[y * size + x] = Color.Transparent;
                    continue;
                }
                byte alpha = (byte)((hits * 255 + TotalSamples / 2) / TotalSamples);
                pixels[y * size + x] = new Color(
                    (byte)(r / hits + 0.5f),
                    (byte)(g / hits + 0.5f),
                    (byte)(b / hits + 0.5f),
                    alpha);
            }
        }
        return new TrayIconImage(size, size, pixels);
    }

    private static bool InBadge(float u, float v)
    {
        const float Half = 0.47f;
        const float Radius = 0.24f;
        float qx = MathF.Abs(u - 0.5f) - (Half - Radius);
        float qy = MathF.Abs(v - 0.5f) - (Half - Radius);
        float dx = MathF.Max(qx, 0f);
        float dy = MathF.Max(qy, 0f);
        return dx * dx + dy * dy <= Radius * Radius;
    }

    private static Color BadgeColor(float u, float v)
    {
        float t = Math.Clamp(u * 0.45f + v * 0.55f, 0f, 1f);
        if (t < 0.55f) return Color.Lerp(AccentTop, AccentMid, t / 0.55f);
        return Color.Lerp(AccentMid, AccentBottom, (t - 0.55f) / 0.45f);
    }

    private static bool InNote(float u, float v)
    {
        // 椭圆形符头，略向右上倾斜
        if (InEllipse(u, v, 0.385f, 0.695f, 0.165f, 0.12f, -0.32f)) return true;
        // 竖直符干
        if (InTaperedSegment(u, v, 0.53f, 0.695f, 0.53f, 0.22f, 0.048f, 0.048f)) return true;
        // 符尾：从符干顶端向右下弯曲并逐渐变细
        const int Segments = 12;
        float px = BezierX(0f), py = BezierY(0f);
        for (int i = 1; i <= Segments; i++)
        {
            float t = i / (float)Segments;
            float bx = BezierX(t), by = BezierY(t);
            float w0 = 0.056f + (0.018f - 0.056f) * ((i - 1) / (float)Segments);
            float w1 = 0.056f + (0.018f - 0.056f) * t;
            if (InTaperedSegment(u, v, px, py, bx, by, w0, w1)) return true;
            px = bx;
            py = by;
        }
        return false;
    }

    private static float BezierX(float t)
    {
        float m = 1f - t;
        return m * m * m * 0.53f + 3f * m * m * t * 0.635f + 3f * m * t * t * 0.735f + t * t * t * 0.745f;
    }

    private static float BezierY(float t)
    {
        float m = 1f - t;
        return m * m * m * 0.225f + 3f * m * m * t * 0.245f + 3f * m * t * t * 0.325f + t * t * t * 0.47f;
    }

    private static bool InEllipse(float u, float v, float cx, float cy, float rx, float ry, float angle)
    {
        float dx = u - cx, dy = v - cy;
        float c = MathF.Cos(angle), s = MathF.Sin(angle);
        float ex = dx * c + dy * s;
        float ey = -dx * s + dy * c;
        float nx = ex / rx, ny = ey / ry;
        return nx * nx + ny * ny <= 1f;
    }

    private static bool InTaperedSegment(float u, float v,
        float ax, float ay, float bx, float by, float wa, float wb)
    {
        float dx = bx - ax, dy = by - ay;
        float lengthSq = dx * dx + dy * dy;
        float t = lengthSq > 0.000001f
            ? Math.Clamp(((u - ax) * dx + (v - ay) * dy) / lengthSq, 0f, 1f)
            : 0f;
        float px = ax + dx * t, py = ay + dy * t;
        float w = wa + (wb - wa) * t;
        float ex = u - px, ey = v - py;
        return ex * ex + ey * ey <= w * w;
    }
}
