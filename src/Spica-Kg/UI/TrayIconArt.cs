using System;
using System.IO;
using Spica.Abstractions;
using Spica.Runtime;
using StbImageSharp;

namespace SpicaKg.UI;

internal static class TrayIconArt
{
    private const int SourceImageSize = 256;
    private const int AppIconSourceSize = 512;
    private const string GlyphResourceName = "SpicaKg.Assets.Icons.tray-glyph.png";
    private const string AppIconResourceName = "SpicaKg.Assets.Icons.app-512.png";

    private static readonly Color Accent = new(169, 174, 255);

    private static readonly byte[] GlyphAlpha;
    private static readonly int GlyphGrid;
    private static byte[]? _appIconPixels;

    static TrayIconArt()
    {
        (GlyphAlpha, GlyphGrid) = LoadGlyphAlpha();
    }

    public static TrayIconImage RenderAppIcon(int size)
    {
        size = Math.Clamp(size, 24, 256);
        _appIconPixels ??= LoadRgba(AppIconResourceName, AppIconSourceSize);
        return new TrayIconImage(size, size, RenderRgba(_appIconPixels, AppIconSourceSize, size));
    }

    public static TrayIconImage Render(int size)
    {
        size = Math.Clamp(size, 12, 256);
        return OperatingSystem.IsMacOS() ? RenderLogo(size) : RenderBadge(size);
    }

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

    private static byte[] LoadRgba(string resourceName, int expectedSize)
    {
        using Stream? stream = typeof(TrayIconArt).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
            throw new InvalidOperationException("Missing icon resource: " + resourceName);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        ImageResult image = ImageResult.FromMemory(memory.ToArray(), ColorComponents.RedGreenBlueAlpha);
        if (image.Width != expectedSize || image.Height != expectedSize)
            throw new InvalidDataException($"Icon {resourceName} must be {expectedSize}x{expectedSize}, got {image.Width}x{image.Height}");
        return image.Data;
    }

    private static Color[] RenderRgba(byte[] source, int sourceSize, int size)
    {
        var output = new Color[size * size];
        double ratio = (double)sourceSize / size;
        double pixelArea = ratio * ratio;
        for (int y = 0; y < size; y++)
        {
            double sy0 = y * ratio, sy1 = sy0 + ratio;
            int iy0 = (int)sy0;
            int iy1 = Math.Min(sourceSize - 1, (int)Math.Ceiling(sy1) - 1);
            for (int x = 0; x < size; x++)
            {
                double sx0 = x * ratio, sx1 = sx0 + ratio;
                int ix0 = (int)sx0;
                int ix1 = Math.Min(sourceSize - 1, (int)Math.Ceiling(sx1) - 1);
                double sumR = 0, sumG = 0, sumB = 0, sumA = 0;
                for (int sy = iy0; sy <= iy1; sy++)
                {
                    double wy = Math.Min(sy1, sy + 1) - Math.Max(sy0, sy);
                    if (wy <= 0) continue;
                    int srcRow = sy * sourceSize;
                    for (int sx = ix0; sx <= ix1; sx++)
                    {
                        double wx = Math.Min(sx1, sx + 1) - Math.Max(sx0, sx);
                        if (wx <= 0) continue;
                        int offset = (srcRow + sx) * 4;
                        double a = source[offset + 3] / 255.0;
                        if (a <= 0) continue;
                        double w = wx * wy * a;
                        sumR += source[offset] * w;
                        sumG += source[offset + 1] * w;
                        sumB += source[offset + 2] * w;
                        sumA += w;
                    }
                }
                if (sumA <= 0) continue;
                byte alpha = (byte)Math.Clamp(sumA / pixelArea * 255.0 + 0.5, 0, 255);
                if (alpha == 0) continue;
                output[y * size + x] = new Color(
                    (byte)Math.Clamp(sumR / sumA + 0.5, 0, 255),
                    (byte)Math.Clamp(sumG / sumA + 0.5, 0, 255),
                    (byte)Math.Clamp(sumB / sumA + 0.5, 0, 255),
                    alpha);
            }
        }
        return output;
    }

    private static (byte[] Alpha, int Grid) LoadGlyphAlpha()
    {
        byte[] data = LoadRgba(GlyphResourceName, SourceImageSize);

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
