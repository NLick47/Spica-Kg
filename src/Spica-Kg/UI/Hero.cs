using System;
using Spica.Abstractions;
using Spica.Runtime;
using Spica.Widgets;

namespace SpicaKg.UI;

internal static class HeroView
{
    internal readonly record struct WashState(Color BgA, Color BgB, Color GlowTop, Color GlowSide);

    internal readonly record struct SurfaceColors(Color BgA, Color BgB, Color GlowTop, Color GlowSide);

    internal static WashState Wash(ViewAssets assets, string coverKey, in ThemeTokens tok, in SpicaKgTokens app)
    {
        var media = app.Media;
        var palette = assets.Palette(coverKey);
        var vivid = palette?.Top ?? tok.Accent.Primary;
        var second = palette?.Bottom ?? tok.Accent.GradientTo;
        var baseTone = Color.Lerp(second, tok.Accent.Alt, 0.22f);
        Color primarySrc = Color.Lerp(vivid, baseTone, media.WashPrimarySourceMix);
        Color secondarySrc = Color.Lerp(baseTone, second, media.WashSecondarySourceMix);
        return new WashState(
            Color.Lerp(primarySrc, media.WashPrimaryTarget, media.WashPrimaryTargetMix),
            Color.Lerp(secondarySrc, media.WashSecondaryTarget, media.WashSecondaryTargetMix),
            Color.Lerp(vivid, media.WashGlowTarget, media.WashGlowMix).WithAlpha(media.WashGlowAlpha),
            Color.Lerp(vivid, media.WashGlowSideTarget, media.WashGlowSideMix).WithAlpha(media.WashGlowSideAlpha));
    }

    internal static SurfaceColors DrawSurface(ref Ui ui, in Rect hero, int animBase, in WashState wash, float radius)
    {
        var media = ui.Theme.App().Media;
        Color bgA = ui.AnimColor(animBase, wash.BgA, 0.20f);
        Color bgB = ui.AnimColor(animBase + 1, wash.BgB, 0.20f);
        Color glowTop = ui.AnimColor(animBase + 2, wash.GlowTop, 0.20f);
        Color glowSide = ui.AnimColor(animBase + 3, wash.GlowSide, 0.20f);

        ui.Shadow(hero, radius, media.SurfaceShadow);
        using (ui.ClipRounded(hero, radius))
        {
            ui.GradientRect(hero, Gradient.Diagonal(bgA, bgB));
            ui.GlowEllipse(hero.X + hero.W * 0.88f, hero.Y - hero.H * 0.18f,
                hero.W * 0.42f, hero.H * 0.95f, glowTop);
            ui.GlowEllipse(hero.X, hero.Y + hero.H * 1.12f,
                hero.W * 0.38f, hero.H * 0.90f, glowSide);
        }
        ui.Box(hero, Outline(Color.Transparent, media.SurfaceBorder, radius));
        return new SurfaceColors(bgA, bgB, glowTop, glowSide);
    }

    internal static void DrawCoverPlaceholder(ref Ui ui, in Rect coverRect, float radius,
        in Color bgA, in Color bgB, in Color ink, float iconSize)
    {
        var media = ui.Theme.App().Media;
        Color from = Color.Lerp(bgA, Color.White, media.PlaceholderHighlightMix);
        Color to = Color.Lerp(bgB, media.PlaceholderTarget, media.PlaceholderShadeMix);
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
