using System;
using System.IO;
using Spica.Abstractions;
using Spica.Runtime;
using StbImageSharp;

namespace SpicaKg.UI;

// 应用自绘的托盘图标：字形取自素材包里的单尺寸 256×256 透明底 PNG 托盘符号，
// 运行时按系统请求的 DPI 尺寸对 alpha 做面积重采样：
// - macOS 菜单栏输出黑色 + alpha 模板图（系统自动适配深浅色菜单栏）；
// - Windows 托盘输出固定强调色（素材包 accent 配色）的 RGBA 图标，深浅色任务栏通用。
internal static class TrayIconArt
{
    private const int SourceImageSize = 256;
    private const string GlyphResourceName = "SpicaKg.Assets.Icons.tray-glyph.png";

    // 素材包 accent 配色：#A9AEFF
    private static readonly Color Accent = new(169, 174, 255);

    private static readonly byte[] GlyphAlpha;
    private static readonly int GlyphGrid;

    static TrayIconArt()
    {
        (GlyphAlpha, GlyphGrid) = LoadGlyphAlpha();
    }

    public static TrayIconImage Render(int size)
    {
        size = Math.Clamp(size, 12, 256);
        return OperatingSystem.IsMacOS() ? RenderLogo(size) : RenderBadge(size);
    }

    // macOS 菜单栏模板图：黑色 + alpha，AppKit 以模板方式渲染后自动适配深浅色菜单栏。
    public static TrayIconImage RenderLogo(int size)
    {
        size = Math.Clamp(size, 12, 256);
        byte[] alpha = RenderAlpha(size);
        var pixels = new Color[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            byte a = alpha[i];
            if (a > 0) pixels[i] = new Color(0, 0, 0, a);
        }
        return new TrayIconImage(size, size, pixels);
    }

    private static TrayIconImage RenderBadge(int size)
    {
        byte[] alpha = RenderAlpha(size);
        var pixels = new Color[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            byte a = alpha[i];
            if (a > 0) pixels[i] = new Color(Accent.R, Accent.G, Accent.B, a);
        }
        return new TrayIconImage(size, size, pixels);
    }

    // 将裁掉透明边距后的 alpha 掩码按面积重采样到目标像素尺寸：缩小时不丢细节，放大时保持平滑边缘。
    private static byte[] RenderAlpha(int size)
    {
        var output = new byte[size * size];
        int grid = GlyphGrid;
        double ratio = (double)grid / size;
        double pixelArea = ratio * ratio;
        for (int y = 0; y < size; y++)
        {
            double sy0 = y * ratio, sy1 = sy0 + ratio;
            int iy0 = (int)sy0;
            int iy1 = Math.Min(grid - 1, (int)Math.Ceiling(sy1) - 1);
            for (int x = 0; x < size; x++)
            {
                double sx0 = x * ratio, sx1 = sx0 + ratio;
                int ix0 = (int)sx0;
                int ix1 = Math.Min(grid - 1, (int)Math.Ceiling(sx1) - 1);
                double sum = 0;
                for (int sy = iy0; sy <= iy1; sy++)
                {
                    double wy = Math.Min(sy1, sy + 1) - Math.Max(sy0, sy);
                    if (wy <= 0) continue;
                    int srcRow = sy * grid;
                    for (int sx = ix0; sx <= ix1; sx++)
                    {
                        byte a = GlyphAlpha[srcRow + sx];
                        if (a == 0) continue;
                        double wx = Math.Min(sx1, sx + 1) - Math.Max(sx0, sx);
                        if (wx > 0) sum += a * wx * wy;
                    }
                }
                if (sum <= 0) continue;
                int value = (int)Math.Round(sum / pixelArea);
                output[y * size + x] = (byte)Math.Clamp(value, 0, 255);
            }
        }
        return output;
    }

    private static (byte[] Alpha, int Grid) LoadGlyphAlpha()
    {
        using Stream? stream = typeof(TrayIconArt).Assembly.GetManifestResourceStream(GlyphResourceName);
        if (stream is null)
            throw new InvalidOperationException("Missing tray icon resource: " + GlyphResourceName);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        ImageResult image = ImageResult.FromMemory(memory.ToArray(), ColorComponents.RedGreenBlueAlpha);
        if (image.Width != SourceImageSize || image.Height != SourceImageSize)
            throw new InvalidDataException($"Tray icon must be {SourceImageSize}x{SourceImageSize}, got {image.Width}x{image.Height}");
        byte[] data = image.Data;

        // 素材包 PNG 四周留有透明边距，在 17pt 菜单栏里会显得偏小；这里按 alpha 紧包围盒裁成正方形再缩放，
        // 让字形填满系统给定的图标画布，同时保持素材包原始比例。
        int minX = SourceImageSize, minY = SourceImageSize, maxX = -1, maxY = -1;
        for (int y = 0; y < SourceImageSize; y++)
        {
            int row = y * SourceImageSize;
            for (int x = 0; x < SourceImageSize; x++)
            {
                if (data[(row + x) * 4 + 3] == 0) continue;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }
        if (maxX < minX || maxY < minY) return (new byte[1], 1);

        int width = maxX - minX + 1;
        int height = maxY - minY + 1;
        int grid = Math.Max(width, height) + 1;
        int startX = Math.Clamp(minX - (grid - width) / 2, 0, SourceImageSize - grid);
        int startY = Math.Clamp(minY - (grid - height) / 2, 0, SourceImageSize - grid);
        var alpha = new byte[grid * grid];
        for (int y = 0; y < grid; y++)
        {
            int srcRow = (startY + y) * SourceImageSize + startX;
            int dstRow = y * grid;
            for (int x = 0; x < grid; x++)
                alpha[dstRow + x] = data[(srcRow + x) * 4 + 3];
        }
        return (alpha, grid);
    }
}
