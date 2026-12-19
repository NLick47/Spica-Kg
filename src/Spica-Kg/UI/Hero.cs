using System;
using Spica.Abstractions;
using Spica.Runtime;
using Spica.Widgets;

namespace SpicaKg.UI;

internal static class HeroView
{
    internal readonly record struct WashState(Color BgA, Color BgB, Color GlowTop, Color GlowSide);

    internal readonly record struct SurfaceColors(Color BgA, Color BgB, Color GlowTop, Color GlowSide);

    internal static WashState Wash(ViewAssets assets, string coverKey)
    {
        bool light = SpicaKgTheme.IsLight;
        var palette = assets.Palette(coverKey);
        var vivid = palette?.Top ?? SpicaKgTheme.Accent;
        var second = palette?.Bottom ?? SpicaKgTheme.GradTo;
        var baseTone = Color.Lerp(second, SpicaKgTheme.AccentAlt, 0.22f);
        if (light)
        {
            return new WashState(
                Color.Lerp(vivid, Color.White, 0.86f),
                Color.Lerp(baseTone, Color.White, 0.70f),
                Color.Lerp(vivid, Color.White, 0.28f).WithAlpha(0.55f),
                Color.Lerp(vivid, Color.White, 0.55f).WithAlpha(0.38f));
        }
        return new WashState(
            Color.Lerp(baseTone, new Color(40, 40, 46), 0.30f),
            Color.Lerp(second, new Color(22, 22, 28), 0.66f),
            Color.Lerp(vivid, Color.Black, 0.25f).WithAlpha(0.36f),
            Color.Lerp(vivid, Color.Black, 0.50f).WithAlpha(0.30f));
    }

    internal static SurfaceColors DrawSurface(ref Ui ui, in Rect hero, int animBase, bool light, in WashState wash, float radius)
    {
        Color bgA = ui.AnimColor(animBase, wash.BgA, 0.20f);
        Color bgB = ui.AnimColor(animBase + 1, wash.BgB, 0.20f);
        Color glowTop = ui.AnimColor(animBase + 2, wash.GlowTop, 0.20f);
        Color glowSide = ui.AnimColor(animBase + 3, wash.GlowSide, 0.20f);

        ui.Shadow(hero, radius, light ? new Color(18, 22, 34, 30) : new Color(0, 0, 0, 80));
        using (ui.ClipRounded(hero, radius))
        {
            ui.GradientRect(hero, Gradient.Diagonal(bgA, bgB));
            ui.GlowEllipse(hero.X + hero.W * 0.88f, hero.Y - hero.H * 0.18f,
                hero.W * 0.42f, hero.H * 0.95f, glowTop);
            ui.GlowEllipse(hero.X, hero.Y + hero.H * 1.12f,
                hero.W * 0.38f, hero.H * 0.90f, glowSide);
        }
        ui.Box(hero, Outline(Color.Transparent,
            light ? new Color(30, 30, 34, 18) : Color.White.WithAlpha(0.11f), radius));
        return new SurfaceColors(bgA, bgB, glowTop, glowSide);
    }

    internal static void DrawCoverPlaceholder(ref Ui ui, in Rect coverRect, float radius,
        in Color bgA, in Color bgB, bool light, in Color ink, float iconSize)
    {
        Color from = Color.Lerp(bgA, Color.White, 0.12f);
        Color to = Color.Lerp(bgB, light ? new Color(30, 30, 34) : Color.Black, light ? 0.04f : 0.12f);
        ui.Box(coverRect, new BoxStyle
        {
            Gradient = Gradient.Diagonal(from, to),
            Border = Color.Transparent,
            BorderWidth = 0f,
            Radius = radius,
            Padding = 0f,
        });
        ui.Icon(IconId.Music, coverRect.Center(iconSize, iconSize), ink);
    }
}
