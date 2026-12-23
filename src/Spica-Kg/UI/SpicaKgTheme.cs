using System;
using Spica.Abstractions;
using Spica.Runtime;
using Spica.Widgets;
using SpicaKg.App;

namespace SpicaKg.UI;

/// <summary>
/// 布局常量、主题变体标识与主题目录入口。颜色与主题数据集中在 SpicaKgThemeDefinitions。
/// </summary>
internal static class SpicaKgTheme
{
    public static readonly TypeScale Type = TypeScale.Default;

    public static SpicaKgTokens App(this Theme theme)
        => theme.Extension as SpicaKgTokens
           ?? throw new InvalidOperationException("Theme is missing SpicaKgTokens extension");

    public static float ScaleFor(float size) => Type.ScaleFor(size);

    public static ThemeCatalog CreateCatalog() => new ThemeCatalog()
        .Add(new ThemeInfo(AppThemes.Light, "浅色", ThemeAppearance.Light),
            () => SpicaKgThemeDefinitions.Build(SpicaKgThemeDefinitions.Light), isDefaultForAppearance: true)
        .Add(new ThemeInfo(AppThemes.Dark, "深色", ThemeAppearance.Dark),
            () => SpicaKgThemeDefinitions.Build(SpicaKgThemeDefinitions.Dark), isDefaultForAppearance: true);

    public static GlassStyle BarGlass(in ThemeTokens tok) => new()
    {
        Tint = tok.Effect.GlassTint,
        Border = tok.Effect.GlassRim,
        BorderWidth = 1f,
        Radius = 16f,
        Shadow = tok.Line.Shadow,
    };

    public static GlassStyle PopoverGlass(in ThemeTokens tok) => new()
    {
        Tint = tok.Effect.PopoverGlassTint,
        Border = tok.Effect.GlassRim,
        BorderWidth = 1f,
        Radius = 16f,
        Shadow = tok.Line.Shadow,
    };

    public static class Space
    {
        public const float Xs = 4f;
        public const float Sm = 8f;
        public const float Md = 12f;
        public const float Lg = 16f;
        public const float Xl = 24f;
    }

    public static class Size
    {
        public const float Icon = 20f;
        public const float Inline = 28f;
        public const float Control = 38f;
        public const float Row = 58f;
        public const float Qr = 212f;
    }

    public static class Radius
    {
        public const float Sm = 8f;
        public const float Md = 12f;
        public const float Lg = 16f;
        public const float Xl = 22f;
        public const float Hero = 26f;
    }

    public static class Lyric
    {
        public const float Size = 16f;
        public const float TranslationSize = 13f;
        public const float BlockGap = 24f;
        public const float TranslationGap = 6f;
        public const float TranslationAlpha = 0.86f;
        public const float Anchor = 0.34f;
        public const float InactiveScale = 0.97f;
        public const float Stiffness = 170f;
        public const float Damping = 26f;
        public const float FadeLines = 5f;
        public const float MinAlpha = 0.22f;
        public const float UnsungAlpha = 0.6f;
        public const float SoftEdge = 1.5f;
        public const float EntranceLines = 2f;
        public const float EntranceSeconds = 0.35f;
    }

    public static class DesktopLyric
    {
        public const float BaseSize = 28f;
        public const float Width = 680f;
        public const float Height = 196f;
        public const float Size = 28f;
        public const float NextScale = 0.64f;
        public const float LineHeight = 40f;
        public const float TranslatedLineHeight = 66f;
        public const float TranslationSize = 16f;
        public const float TranslationAlpha = 0.82f;
        public const float OriginalRowHeight = 40f;
        public const float TranslationRowHeight = 22f;
        public const float TranslationGap = 4f;
        public const float Anchor = 40f;
        public const float Pad = 24f;
        public const float Stiffness = 170f;
        public const float Damping = 26f;
        public const float NextAlpha = 0.62f;
        public const float UnsungAlpha = 0.55f;
        public const float SoftEdge = 1.5f;
        public const float Stroke = 1.5f;
        public const float HoverHalfLife = 0.09f;

        public const float BarHeight = 40f;
        public const float BarBottomMargin = 8f;
        public const float BarClearance = 10f;
        private const float NextRowBottom = Anchor + TranslatedLineHeight + TranslatedLineHeight * NextScale * 0.5f;

        public readonly record struct Metrics(
            float FontSize,
            float Scale,
            float Width,
            float Height,
            float Size,
            float TranslationSize,
            float LineHeight,
            float TranslatedLineHeight,
            float OriginalRowHeight,
            float TranslationRowHeight,
            float TranslationGap,
            float Anchor,
            float Pad,
            float Stroke,
            float SoftEdge);

        public static Metrics MetricsFor(float fontSize)
        {
            float size = DesktopLyricsFont.Normalize(fontSize);
            float k = size / BaseSize;
            float height = MathF.Max(Height * k, NextRowBottom * k + BarClearance + BarHeight + BarBottomMargin);
            return new Metrics(
                FontSize: size,
                Scale: k,
                Width: Width * k,
                Height: height,
                Size: size,
                TranslationSize: TranslationSize * k,
                LineHeight: LineHeight * k,
                TranslatedLineHeight: TranslatedLineHeight * k,
                OriginalRowHeight: OriginalRowHeight * k,
                TranslationRowHeight: TranslationRowHeight * k,
                TranslationGap: TranslationGap * k,
                Anchor: Anchor * k,
                Pad: Pad * k,
                Stroke: Stroke * k,
                SoftEdge: SoftEdge * k);
        }
    }

    public static class V
    {
        public static readonly Variant Icon = Variant.Of("kg.icon");
        public static readonly Variant Primary = Variant.Of("kg.primary");
        public static readonly Variant Soft = Variant.Of("kg.soft");
        public static readonly Variant Pill = Variant.Of("kg.pill");
        public static readonly Variant Nav = Variant.Of("kg.nav");
        public static readonly Variant Row = Variant.Of("kg.row");
        public static readonly Variant SongMenu = Variant.Of("kg.songmenu");
    }
}
