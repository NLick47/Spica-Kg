using System;
using Spica.Abstractions;

namespace SpicaKg.UI;

// Spica-Kg 自己的语义 Token，通过框架的 IThemeExtension 参与主题切换与主题过渡，
// 不进入通用 UI 框架的主题定义。
public sealed record SpicaKgTokens : IThemeExtension
{
    public PlayerTokens Player { get; init; }
    public SongRowTokens SongRow { get; init; }
    public HeroTokens Hero { get; init; }
    public MediaTokens Media { get; init; }
    public Color SkeletonDim { get; init; }
    public Color SkeletonBright { get; init; }

    public IThemeExtension Lerp(IThemeExtension other, float t)
    {
        if (other is not SpicaKgTokens to) return this;
        return new SpicaKgTokens
        {
            Player = MixPlayer(Player, to.Player, t),
            SongRow = MixSongRow(SongRow, to.SongRow, t),
            Hero = MixHero(Hero, to.Hero, t),
            Media = MixMedia(Media, to.Media, t),
            SkeletonDim = C(SkeletonDim, to.SkeletonDim, t),
            SkeletonBright = C(SkeletonBright, to.SkeletonBright, t),
        };
    }

    private static PlayerTokens MixPlayer(in PlayerTokens a, in PlayerTokens b, float t) => new()
    {
        Background = C(a.Background, b.Background, t),
        Border = C(a.Border, b.Border, t),
        PrimaryText = C(a.PrimaryText, b.PrimaryText, t),
        SecondaryText = C(a.SecondaryText, b.SecondaryText, t),
        Accent = C(a.Accent, b.Accent, t),
        Track = C(a.Track, b.Track, t),
        TrackFill = C(a.TrackFill, b.TrackFill, t),
        PrimaryButtonBackground = C(a.PrimaryButtonBackground, b.PrimaryButtonBackground, t),
        OnPrimaryButton = C(a.OnPrimaryButton, b.OnPrimaryButton, t),
        GlassTop = C(a.GlassTop, b.GlassTop, t),
        GlassBottom = C(a.GlassBottom, b.GlassBottom, t),
        GlassRim = C(a.GlassRim, b.GlassRim, t),
        ProgressTrack = C(a.ProgressTrack, b.ProgressTrack, t),
        ProgressFill = C(a.ProgressFill, b.ProgressFill, t),
        Thumb = C(a.Thumb, b.Thumb, t),
        QualityBackground = C(a.QualityBackground, b.QualityBackground, t),
        QualityText = C(a.QualityText, b.QualityText, t),
    };

    private static SongRowTokens MixSongRow(in SongRowTokens a, in SongRowTokens b, float t) => new()
    {
        Background = C(a.Background, b.Background, t),
        SelectedBackground = C(a.SelectedBackground, b.SelectedBackground, t),
        HoverBackground = C(a.HoverBackground, b.HoverBackground, t),
        PrimaryText = C(a.PrimaryText, b.PrimaryText, t),
        SecondaryText = C(a.SecondaryText, b.SecondaryText, t),
        Divider = C(a.Divider, b.Divider, t),
    };

    private static HeroTokens MixHero(in HeroTokens a, in HeroTokens b, float t) => new()
    {
        Background = C(a.Background, b.Background, t),
        GradientFrom = C(a.GradientFrom, b.GradientFrom, t),
        GradientTo = C(a.GradientTo, b.GradientTo, t),
        TitleText = C(a.TitleText, b.TitleText, t),
        SubtitleText = C(a.SubtitleText, b.SubtitleText, t),
        Scrim = C(a.Scrim, b.Scrim, t),
        Shadow = C(a.Shadow, b.Shadow, t),
        ActionBackground = C(a.ActionBackground, b.ActionBackground, t),
        ActionHoverBackground = C(a.ActionHoverBackground, b.ActionHoverBackground, t),
        ActionText = C(a.ActionText, b.ActionText, t),
        ControlFill = C(a.ControlFill, b.ControlFill, t),
        ControlFillHover = C(a.ControlFillHover, b.ControlFillHover, t),
        ControlBorder = C(a.ControlBorder, b.ControlBorder, t),
        RowActive = C(a.RowActive, b.RowActive, t),
        RowHover = C(a.RowHover, b.RowHover, t),
        RowActionBorder = C(a.RowActionBorder, b.RowActionBorder, t),
        PillHoverAlpha = F(a.PillHoverAlpha, b.PillHoverAlpha, t),
    };

    private static MediaTokens MixMedia(in MediaTokens a, in MediaTokens b, float t) => new()
    {
        WashPrimaryTarget = C(a.WashPrimaryTarget, b.WashPrimaryTarget, t),
        WashSecondaryTarget = C(a.WashSecondaryTarget, b.WashSecondaryTarget, t),
        WashGlowTarget = C(a.WashGlowTarget, b.WashGlowTarget, t),
        WashGlowSideTarget = C(a.WashGlowSideTarget, b.WashGlowSideTarget, t),
        WashPrimarySourceMix = F(a.WashPrimarySourceMix, b.WashPrimarySourceMix, t),
        WashPrimaryTargetMix = F(a.WashPrimaryTargetMix, b.WashPrimaryTargetMix, t),
        WashSecondarySourceMix = F(a.WashSecondarySourceMix, b.WashSecondarySourceMix, t),
        WashSecondaryTargetMix = F(a.WashSecondaryTargetMix, b.WashSecondaryTargetMix, t),
        WashGlowMix = F(a.WashGlowMix, b.WashGlowMix, t),
        WashGlowAlpha = F(a.WashGlowAlpha, b.WashGlowAlpha, t),
        WashGlowSideMix = F(a.WashGlowSideMix, b.WashGlowSideMix, t),
        WashGlowSideAlpha = F(a.WashGlowSideAlpha, b.WashGlowSideAlpha, t),
        SurfaceShadow = C(a.SurfaceShadow, b.SurfaceShadow, t),
        SurfaceBorder = C(a.SurfaceBorder, b.SurfaceBorder, t),
        CoverShadow = C(a.CoverShadow, b.CoverShadow, t),
        CoverShadowHover = C(a.CoverShadowHover, b.CoverShadowHover, t),
        CoverBorder = C(a.CoverBorder, b.CoverBorder, t),
        HaloCoverBorder = C(a.HaloCoverBorder, b.HaloCoverBorder, t),
        CoverHoverBorder = C(a.CoverHoverBorder, b.CoverHoverBorder, t),
        PlaceholderTarget = C(a.PlaceholderTarget, b.PlaceholderTarget, t),
        PlaceholderHighlightMix = F(a.PlaceholderHighlightMix, b.PlaceholderHighlightMix, t),
        PlaceholderShadeMix = F(a.PlaceholderShadeMix, b.PlaceholderShadeMix, t),
        DetailPrimaryTarget = C(a.DetailPrimaryTarget, b.DetailPrimaryTarget, t),
        DetailSecondaryTarget = C(a.DetailSecondaryTarget, b.DetailSecondaryTarget, t),
        DetailPrimaryMix = F(a.DetailPrimaryMix, b.DetailPrimaryMix, t),
        DetailSecondaryMix = F(a.DetailSecondaryMix, b.DetailSecondaryMix, t),
        DetailSecondaryTargetMix = F(a.DetailSecondaryTargetMix, b.DetailSecondaryTargetMix, t),
        DetailGlowPrimaryTarget = C(a.DetailGlowPrimaryTarget, b.DetailGlowPrimaryTarget, t),
        DetailGlowSecondaryTarget = C(a.DetailGlowSecondaryTarget, b.DetailGlowSecondaryTarget, t),
        DetailGlowPrimaryMix = F(a.DetailGlowPrimaryMix, b.DetailGlowPrimaryMix, t),
        DetailGlowPrimaryAlpha = F(a.DetailGlowPrimaryAlpha, b.DetailGlowPrimaryAlpha, t),
        DetailGlowSecondaryMix = F(a.DetailGlowSecondaryMix, b.DetailGlowSecondaryMix, t),
        DetailGlowSecondaryAlpha = F(a.DetailGlowSecondaryAlpha, b.DetailGlowSecondaryAlpha, t),
        DetailInk = C(a.DetailInk, b.DetailInk, t),
        DetailInkDim = C(a.DetailInkDim, b.DetailInkDim, t),
        DetailInkFaint = C(a.DetailInkFaint, b.DetailInkFaint, t),
        DetailHalo = C(a.DetailHalo, b.DetailHalo, t),
        VinylHaloRadiusFactor = F(a.VinylHaloRadiusFactor, b.VinylHaloRadiusFactor, t),
        VinylBaseTarget = C(a.VinylBaseTarget, b.VinylBaseTarget, t),
        VinylBaseMix = F(a.VinylBaseMix, b.VinylBaseMix, t),
        VinylBaseAlpha = F(a.VinylBaseAlpha, b.VinylBaseAlpha, t),
        VinylEdgeBlend = F(a.VinylEdgeBlend, b.VinylEdgeBlend, t),
        VinylGroove = C(a.VinylGroove, b.VinylGroove, t),
        VinylSheenPrimary = F(a.VinylSheenPrimary, b.VinylSheenPrimary, t),
        VinylSheenSecondary = F(a.VinylSheenSecondary, b.VinylSheenSecondary, t),
        VinylControlMin = F(a.VinylControlMin, b.VinylControlMin, t),
        VinylControlMax = F(a.VinylControlMax, b.VinylControlMax, t),
        ControlInkDark = C(a.ControlInkDark, b.ControlInkDark, t),
        ControlInkLight = C(a.ControlInkLight, b.ControlInkLight, t),
    };

    private static Color C(in Color a, in Color b, float t) => Color.Lerp(a, b, t);
    private static float F(float a, float b, float t) => a + (b - a) * t;
}

public readonly record struct PlayerTokens
{
    public Color Background { get; init; }
    public Color Border { get; init; }
    public Color PrimaryText { get; init; }
    public Color SecondaryText { get; init; }
    public Color Accent { get; init; }
    public Color Track { get; init; }
    public Color TrackFill { get; init; }
    public Color PrimaryButtonBackground { get; init; }
    public Color OnPrimaryButton { get; init; }
    public Color GlassTop { get; init; }
    public Color GlassBottom { get; init; }
    public Color GlassRim { get; init; }
    public Color ProgressTrack { get; init; }
    public Color ProgressFill { get; init; }
    public Color Thumb { get; init; }
    public Color QualityBackground { get; init; }
    public Color QualityText { get; init; }
}

public readonly record struct SongRowTokens
{
    public Color Background { get; init; }
    public Color SelectedBackground { get; init; }
    public Color HoverBackground { get; init; }
    public Color PrimaryText { get; init; }
    public Color SecondaryText { get; init; }
    public Color Divider { get; init; }
}

public readonly record struct HeroTokens
{
    public Color Background { get; init; }
    public Color GradientFrom { get; init; }
    public Color GradientTo { get; init; }
    public Color TitleText { get; init; }
    public Color SubtitleText { get; init; }
    public Color Scrim { get; init; }
    public Color Shadow { get; init; }
    public Color ActionBackground { get; init; }
    public Color ActionHoverBackground { get; init; }
    public Color ActionText { get; init; }
    public Color ControlFill { get; init; }
    public Color ControlFillHover { get; init; }
    public Color ControlBorder { get; init; }
    public Color RowActive { get; init; }
    public Color RowHover { get; init; }
    public Color RowActionBorder { get; init; }
    public float PillHoverAlpha { get; init; }
}

public readonly record struct MediaTokens
{
    public Color WashPrimaryTarget { get; init; }
    public Color WashSecondaryTarget { get; init; }
    public Color WashGlowTarget { get; init; }
    public Color WashGlowSideTarget { get; init; }
    public float WashPrimarySourceMix { get; init; }
    public float WashPrimaryTargetMix { get; init; }
    public float WashSecondarySourceMix { get; init; }
    public float WashSecondaryTargetMix { get; init; }
    public float WashGlowMix { get; init; }
    public float WashGlowAlpha { get; init; }
    public float WashGlowSideMix { get; init; }
    public float WashGlowSideAlpha { get; init; }

    public Color SurfaceShadow { get; init; }
    public Color SurfaceBorder { get; init; }
    public Color CoverShadow { get; init; }
    public Color CoverShadowHover { get; init; }
    public Color CoverBorder { get; init; }
    public Color HaloCoverBorder { get; init; }
    public Color CoverHoverBorder { get; init; }
    public Color PlaceholderTarget { get; init; }
    public float PlaceholderHighlightMix { get; init; }
    public float PlaceholderShadeMix { get; init; }

    public Color DetailPrimaryTarget { get; init; }
    public Color DetailSecondaryTarget { get; init; }
    public float DetailPrimaryMix { get; init; }
    public float DetailSecondaryMix { get; init; }
    public float DetailSecondaryTargetMix { get; init; }
    public Color DetailGlowPrimaryTarget { get; init; }
    public Color DetailGlowSecondaryTarget { get; init; }
    public float DetailGlowPrimaryMix { get; init; }
    public float DetailGlowPrimaryAlpha { get; init; }
    public float DetailGlowSecondaryMix { get; init; }
    public float DetailGlowSecondaryAlpha { get; init; }
    public Color DetailInk { get; init; }
    public Color DetailInkDim { get; init; }
    public Color DetailInkFaint { get; init; }
    public Color DetailHalo { get; init; }
    public float VinylHaloRadiusFactor { get; init; }

    public Color VinylBaseTarget { get; init; }
    public float VinylBaseMix { get; init; }
    public float VinylBaseAlpha { get; init; }
    public float VinylEdgeBlend { get; init; }
    public Color VinylGroove { get; init; }
    public float VinylSheenPrimary { get; init; }
    public float VinylSheenSecondary { get; init; }
    public float VinylControlMin { get; init; }
    public float VinylControlMax { get; init; }
    public Color ControlInkDark { get; init; }
    public Color ControlInkLight { get; init; }
}
