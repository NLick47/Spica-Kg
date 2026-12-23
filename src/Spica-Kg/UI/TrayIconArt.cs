using System;
using System.IO;
using Spica.Abstractions;
using Spica.Render;
using Spica.Runtime;

namespace SpicaKg.UI;

internal static class TrayIconArt
{
    private const int SourceImageSize = 256;
    private const int AppIconSourceSize = 512;
    private const string GlyphResourceName = "SpicaKg.Assets.Icons.tray-glyph.png";
    private const string AppIconResourceName = "SpicaKg.Assets.Icons.app-512.png";

    private static readonly Color Accent = new(169, 174, 255);
    private static readonly Color LogoColor = new(0, 0, 0, 255);
    private static readonly PngImage GlyphSource = LoadGlyphSource();
    private static PngImage? _appIconSource;

    public static TrayIconImage RenderAppIcon(int size)
    {
        size = Math.Clamp(size, 24, 256);
        _appIconSource ??= PngImage.Load(ReadResource(AppIconResourceName), AppIconResourceName);
        return TrayIconImageFactory.CreateSquare(_appIconSource, size);
    }

    public static TrayIconImage Render(int size)
    {
        size = Math.Clamp(size, 12, 256);
        return OperatingSystem.IsMacOS() ? RenderLogo(size) : RenderBadge(size);
    }

    public static TrayIconImage RenderLogo(int size)
        => TrayIconImageFactory.CreateSquare(GlyphSource, Math.Clamp(size, 12, 256), LogoColor);

    private static TrayIconImage RenderBadge(int size)
        => TrayIconImageFactory.CreateSquare(GlyphSource, Math.Clamp(size, 12, 256), Accent);

    private static byte[] ReadResource(string name)
    {
        using Stream stream = typeof(TrayIconArt).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("Missing icon resource: " + name);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static PngImage LoadGlyphSource()
    {
        PngImage source = PngImage.Load(ReadResource(GlyphResourceName), GlyphResourceName);
        int minX = source.Width, minY = source.Height, maxX = -1, maxY = -1;
        for (int y = 0; y < source.Height; y++)
        for (int x = 0; x < source.Width; x++)
        {
            if (source.Pixel(x, y).A == 0) continue;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        if (maxX < minX || maxY < minY) return PngImage.FromRgba(1, 1, new byte[4]);

        int width = maxX - minX + 1;
        int height = maxY - minY + 1;
        int grid = Math.Max(width, height) + 1;
        int startX = Math.Clamp(minX - (grid - width) / 2, 0, Math.Max(0, source.Width - grid));
        int startY = Math.Clamp(minY - (grid - height) / 2, 0, Math.Max(0, source.Height - grid));
        var rgba = new byte[grid * grid * 4];
        for (int y = 0; y < grid; y++)
        for (int x = 0; x < grid; x++)
        {
            Color c = source.Pixel(Math.Min(source.Width - 1, startX + x), Math.Min(source.Height - 1, startY + y));
            rgba[(y * grid + x) * 4 + 3] = c.A;
        }
        return PngImage.FromRgba(grid, grid, rgba);
    }
}
