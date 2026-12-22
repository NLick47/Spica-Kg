using System;
using Spica.Abstractions;
using Spica.Runtime;
using Spica.Widgets;
using SpicaKg.App;

namespace SpicaKg.UI;

/// <summary>
/// 所有主题的唯一色值来源。新增主题只需定义/派生一份 Scheme，绘制代码只读取 Token。
/// </summary>
internal static class SpicaKgThemeDefinitions
{
    internal sealed record Scheme
    {
        public Color Accent { get; init; }
        public Color GradTo { get; init; }
        public Color AccentAlt { get; init; }
        public Color Cyan { get; init; }
        public Color Gold { get; init; }
        public Color Warm { get; init; }
        public Color Soft { get; init; }
        public Color SoftTo { get; init; }
        public Color SoftClear { get; init; }
        public Color SoftRim { get; init; }
        public Color CyanFill { get; init; }
        public Color CyanRim { get; init; }
        public Color GoldFill { get; init; }
        public Color GoldRim { get; init; }
        public Color Line { get; init; }
        public Color LineStrong { get; init; }
        public Color Track { get; init; }
        public Color Shadow { get; init; }
        public Color ShadowStrong { get; init; }
        public Color ShadowHover { get; init; }
        public Color Tick { get; init; }
        public Color Canvas { get; init; }
        public Color CanvasBottom { get; init; }
        public Color Panel { get; init; }
        public Color SkeletonDim { get; init; }
        public Color SkeletonBright { get; init; }
        public Color Surface { get; init; }
        public Color Surface2 { get; init; }
        public Color Surface3 { get; init; }
        public Color Border { get; init; }
        public Color BorderStrong { get; init; }
        public Color HoverBackground { get; init; }
        public Color RowHoverBackground { get; init; }
        public Color Text { get; init; }
        public Color TextDim { get; init; }
        public Color TextMuted { get; init; }
        public Color Scrim { get; init; }
        public Color ScrimClear { get; init; }
        public Color WhiteScrim { get; init; }
        public Color WhiteRim { get; init; }
        public Color WhiteText { get; init; }
        public Color GlowPrimary { get; init; }
        public Color GlowSecondary { get; init; }
        public Color Danger { get; init; }
        public Color Warning { get; init; }
        public Color Success { get; init; }
        public Color Like { get; init; }
        public Color Live { get; init; }
        public Color Overlay { get; init; }
        public Color GlassTint { get; init; }
        public Color GlassRim { get; init; }
        public Color PopoverGlassTint { get; init; }
        public Color ToastFill { get; init; }
        public Color ToastBorder { get; init; }
        public Color ToastText { get; init; }
        public Color FieldBackground { get; init; }
        public Color FieldBorder { get; init; }
        public Color FieldKeycapBackground { get; init; }
        public Color FieldKeycapBorder { get; init; }
        public Color PopupBackground { get; init; }
        public Color PopupBorder { get; init; }
        public Color PopupHoverBackground { get; init; }
        public Color ChromeIcon { get; init; }
        public Color CardShadow { get; init; }
        public Color CardShadowHover { get; init; }
        public Color HeroActionBackground { get; init; }
        public Color HeroActionHover { get; init; }
        public Color HeroActionText { get; init; }
        public Color HeroControlFill { get; init; }
        public Color HeroControlFillHover { get; init; }
        public Color HeroControlBorder { get; init; }
        public Color HeroRowActive { get; init; }
        public Color HeroRowHover { get; init; }
        public Color HeroRowActionBorder { get; init; }
        public float HeroPillHoverAlpha { get; init; }
        public Color PillTrackTop { get; init; }
        public Color PillTrackBottom { get; init; }
        public Color PillTrackBorder { get; init; }
        public Color PillThumbTop { get; init; }
        public Color PillThumbBottom { get; init; }
        public Color PillThumbBorder { get; init; }
        public Color PillHoverFill { get; init; }
        public Color PillSelectedText { get; init; }
        public Color PillShadow { get; init; }
        public ThemeAppearance Appearance { get; init; }
    }

    internal static readonly Scheme Light = new()
    {
        Appearance = ThemeAppearance.Light,
        Accent = new(10, 108, 255),
        GradTo = new(54, 165, 255),
        AccentAlt = new(99, 92, 246),
        Cyan = new(0, 138, 192),
        Gold = new(180, 128, 16),
        Warm = new(228, 98, 54),
        Soft = new(10, 108, 255, 38),
        SoftTo = new(99, 92, 246, 20),
        SoftClear = new(10, 108, 255, 0),
        SoftRim = new(10, 108, 255, 128),
        CyanFill = new(0, 138, 192, 26),
        CyanRim = new(0, 138, 192, 94),
        GoldFill = new(180, 128, 16, 30),
        GoldRim = new(180, 128, 16, 118),
        Line = new(20, 28, 47, 24),
        LineStrong = new(20, 28, 47, 48),
        Track = new(20, 28, 47, 38),
        Shadow = new(23, 35, 66, 48),
        ShadowStrong = new(20, 31, 60, 52),
        ShadowHover = new(20, 31, 60, 46),
        Tick = new(0, 0, 0, 97),
        Canvas = new(246, 247, 251),
        CanvasBottom = new(238, 240, 246),
        Panel = new(235, 238, 245),
        SkeletonDim = new(204, 207, 213),
        SkeletonBright = new(222, 224, 229),
        Surface = new(255, 255, 255),
        Surface2 = new(237, 240, 247),
        Surface3 = new(222, 227, 238),
        Border = new(211, 217, 229),
        BorderStrong = new(163, 171, 188),
        HoverBackground = new(226, 231, 241),
        RowHoverBackground = new(220, 226, 239),
        Text = new(21, 24, 33),
        TextDim = new(74, 81, 97),
        TextMuted = new(102, 109, 126),
        Scrim = new(12, 15, 24, 240),
        ScrimClear = new(12, 15, 24, 0),
        WhiteScrim = new(255, 255, 255, 31),
        WhiteRim = new(255, 255, 255, 61),
        WhiteText = new(255, 255, 255, 214),
        GlowPrimary = new(10, 108, 255, 22),
        GlowSecondary = new(99, 92, 246, 16),
        Danger = new(232, 52, 74),
        Warning = new(232, 142, 12),
        Success = new(38, 168, 96),
        Like = new(229, 53, 90),
        Live = new(11, 152, 108),
        Overlay = new(10, 14, 26, 112),
        GlassTint = new(255, 255, 255, 226),
        GlassRim = new(20, 28, 47, 34),
        PopoverGlassTint = new(255, 255, 255, 232),
        ToastFill = new(24, 28, 38, 244),
        ToastBorder = new(255, 255, 255, 40),
        ToastText = new(250, 250, 252),
        FieldBackground = new(255, 255, 255),
        FieldBorder = new(211, 217, 229),
        FieldKeycapBackground = new(237, 240, 247),
        FieldKeycapBorder = new(20, 28, 47, 24),
        PopupBackground = new(255, 255, 255),
        PopupBorder = new(211, 217, 229),
        PopupHoverBackground = new(238, 242, 249),
        ChromeIcon = new(21, 24, 33, 158),
        CardShadow = new(23, 35, 66, 24),
        CardShadowHover = new(23, 35, 66, 42),
        HeroActionBackground = new(21, 24, 33),
        HeroActionHover = new(40, 47, 64),
        HeroActionText = new(255, 255, 255),
        HeroControlFill = new(255, 255, 255, 148),
        HeroControlFillHover = new(255, 255, 255, 217),
        HeroControlBorder = new(21, 24, 33, 26),
        HeroRowActive = new(255, 255, 255, 184),
        HeroRowHover = new(255, 255, 255, 122),
        HeroRowActionBorder = new(21, 24, 33, 28),
        HeroPillHoverAlpha = 0.07f,
        PillTrackTop = new(231, 235, 245),
        PillTrackBottom = new(240, 243, 250),
        PillTrackBorder = new(208, 216, 231),
        PillThumbTop = new(255, 255, 255),
        PillThumbBottom = new(247, 250, 255),
        PillThumbBorder = new(10, 108, 255, 48),
        PillHoverFill = new(255, 255, 255, 132),
        PillSelectedText = new(12, 90, 206),
        PillShadow = new(20, 40, 88, 32),
    };

    internal static readonly Scheme Dark = new()
    {
        Appearance = ThemeAppearance.Dark,
        Accent = new(10, 132, 255),
        GradTo = new(64, 196, 255),
        AccentAlt = new(94, 92, 230),
        Cyan = new(95, 212, 255),
        Gold = new(233, 185, 73),
        Warm = new(255, 132, 96),
        Soft = new(10, 132, 255, 46),
        SoftTo = new(94, 92, 230, 26),
        SoftClear = new(10, 132, 255, 0),
        SoftRim = new(10, 132, 255, 128),
        CyanFill = new(95, 212, 255, 36),
        CyanRim = new(95, 212, 255, 110),
        GoldFill = new(233, 185, 73, 36),
        GoldRim = new(233, 185, 73, 120),
        Line = new(255, 255, 255, 22),
        LineStrong = new(255, 255, 255, 42),
        Track = new(255, 255, 255, 48),
        Shadow = new(0, 0, 0, 112),
        ShadowStrong = new(0, 0, 0, 110),
        ShadowHover = new(0, 0, 0, 86),
        Tick = new(255, 255, 255, 153),
        Canvas = new(39, 39, 43),
        CanvasBottom = new(35, 35, 39),
        Panel = new(30, 30, 34),
        SkeletonDim = new(60, 60, 66),
        SkeletonBright = new(72, 72, 78),
        Surface = new(51, 51, 56),
        Surface2 = new(61, 61, 67),
        Surface3 = new(77, 77, 84),
        Border = new(67, 67, 74),
        BorderStrong = new(100, 100, 110),
        HoverBackground = new(61, 61, 67),
        RowHoverBackground = new(61, 61, 67),
        Text = new(250, 250, 252),
        TextDim = new(188, 189, 197),
        TextMuted = new(148, 150, 160),
        Scrim = new(19, 20, 25, 232),
        ScrimClear = new(19, 20, 25, 0),
        WhiteScrim = new(255, 255, 255, 36),
        WhiteRim = new(255, 255, 255, 66),
        WhiteText = new(255, 255, 255, 224),
        GlowPrimary = new(10, 132, 255, 0),
        GlowSecondary = new(94, 92, 230, 0),
        Danger = new(255, 92, 122),
        Warning = new(255, 186, 92),
        Success = new(86, 216, 160),
        Like = new(255, 94, 125),
        Live = new(116, 240, 180),
        Overlay = new(14, 15, 20, 140),
        GlassTint = new(39, 39, 44, 158),
        GlassRim = new(255, 255, 255, 34),
        PopoverGlassTint = new(39, 39, 44, 204),
        ToastFill = new(54, 57, 66, 246),
        ToastBorder = new(255, 255, 255, 40),
        ToastText = new(248, 249, 252),
        FieldBackground = new(61, 61, 67),
        FieldBorder = new(255, 255, 255, 22),
        FieldKeycapBackground = new(77, 77, 84),
        FieldKeycapBorder = new(255, 255, 255, 22),
        PopupBackground = new(61, 61, 67),
        PopupBorder = new(255, 255, 255, 22),
        PopupHoverBackground = new(77, 77, 84),
        ChromeIcon = new(250, 250, 252, 173),
        CardShadow = new(0, 0, 0, 0),
        CardShadowHover = new(0, 0, 0, 50),
        HeroActionBackground = new(255, 255, 255),
        HeroActionHover = new(237, 237, 242),
        HeroActionText = new(21, 21, 25),
        HeroControlFill = new(255, 255, 255, 28),
        HeroControlFillHover = new(255, 255, 255, 48),
        HeroControlBorder = new(255, 255, 255, 41),
        HeroRowActive = new(255, 255, 255, 43),
        HeroRowHover = new(255, 255, 255, 26),
        HeroRowActionBorder = new(255, 255, 255, 36),
        HeroPillHoverAlpha = 0.14f,
        PillTrackTop = new(37, 37, 42),
        PillTrackBottom = new(45, 45, 51),
        PillTrackBorder = new(255, 255, 255, 20),
        PillThumbTop = new(80, 89, 110),
        PillThumbBottom = new(59, 66, 84),
        PillThumbBorder = new(112, 168, 255, 96),
        PillHoverFill = new(255, 255, 255, 24),
        PillSelectedText = new(255, 255, 255),
        PillShadow = new(0, 0, 0, 96),
    };

    internal static Color SkeletonBlock(bool light, float pulse)
    {
        var scheme = light ? Light : Dark;
        return Color.Lerp(scheme.SkeletonDim, scheme.SkeletonBright, pulse);
    }

    internal static Theme Build(Scheme s)
    {
        var palette = new Palette
        {
            Background = s.Canvas,
            Surface = s.Surface,
            SurfaceRaised = s.Surface,
            SurfaceSunken = s.Canvas,
            SurfaceHover = s.Surface2,
            SurfaceActive = s.Surface3,
            Border = s.Border,
            BorderStrong = s.BorderStrong,
            Text = s.Text,
            TextDim = s.TextDim,
            TextDisabled = s.TextMuted,
            Accent = s.Accent,
            AccentHover = s.GradTo,
            AccentText = Color.White,
            Danger = s.Danger,
            Warning = s.Warning,
            Success = s.Success,
            Shadow = s.Shadow,
            Overlay = s.Overlay,
        };

        var metrics = Metrics.Default with
        {
            FontSize = 14f,
            Spacing = 8f,
            Padding = 12f,
            PaddingX = 12f,
            PaddingY = 7f,
            Radius = 12f,
            RadiusSmall = 8f,
            BorderWidth = 1f,
            FocusRingWidth = 2f,
            ControlHeight = 32f,
            RowGap = 6f,
            ScrollBarWidth = 4f,
            ShadowSize = 16f,
            ShadowOffsetY = 4f,
            DragThreshold = 4f,
            ToastInset = SpicaKgView.BarH + SpicaKgView.BarMargin + 14f,
        };

        var tokens = BuildTokens(s);
        return Theme.From(palette, metrics, Motion.Snappy, s.Appearance == ThemeAppearance.Light ? "Spica-Kg Light" : "Spica-Kg Dark",
                tokens, SpicaKgTheme.Type)
            .WithStyles(BuildStyles);
    }

    private static ThemeTokens BuildTokens(Scheme s)
    {
        return new ThemeTokens
        {
            SidebarBackground = s.Panel,
            HeaderBackground = s.Canvas,
            Divider = s.Line,
            Card = new CardTokens
            {
                Background = s.Surface,
                Border = s.Line,
                SelectedBackground = s.Soft,
                HoverBackground = s.HoverBackground,
                Shadow = s.Shadow,
            },
            Table = new TableTokens
            {
                HeaderText = s.TextMuted,
                RowText = s.Text,
                SecondaryText = s.TextDim,
                IndexText = s.TextMuted,
                Divider = s.Line,
                SelectedRow = s.Surface3,
                HoverRow = s.HoverBackground,
            },
            Player = new PlayerTokens
            {
                Background = s.Panel,
                Border = s.Line,
                PrimaryText = s.Text,
                SecondaryText = s.TextDim,
                Accent = s.Accent,
                Track = s.Track,
                TrackFill = s.Accent,
                PrimaryButtonBackground = s.Accent,
                OnPrimaryButton = Color.White,
                GlassTop = s.Panel,
                GlassBottom = s.Panel,
                GlassRim = s.LineStrong,
                ProgressTrack = s.Track,
                ProgressFill = s.Accent,
                Thumb = Color.White,
                QualityBackground = s.CyanFill,
                QualityText = s.Cyan,
            },
            Nav = new NavTokens
            {
                NormalText = s.TextDim,
                SelectedText = s.Text,
                NormalIcon = s.TextDim,
                SelectedIcon = s.Accent,
                HoverBackground = s.HoverBackground,
                SelectedBackground = s.Soft,
                SectionText = s.TextMuted,
                ItemText = s.TextDim,
                ActiveIndicator = s.Accent,
            },
            SongRow = new SongRowTokens
            {
                Background = s.Surface,
                SelectedBackground = s.Soft,
                HoverBackground = s.RowHoverBackground,
                PrimaryText = s.Text,
                SecondaryText = s.TextDim,
                Divider = s.Line,
            },
            Hero = new HeroTokens
            {
                Background = s.Surface,
                GradientFrom = s.Accent,
                GradientTo = s.GradTo,
                TitleText = Color.White,
                SubtitleText = s.WhiteText,
                Scrim = s.Scrim,
                Shadow = s.Shadow,
                ActionBackground = s.HeroActionBackground,
                ActionHoverBackground = s.HeroActionHover,
                ActionText = s.HeroActionText,
                ControlFill = s.HeroControlFill,
                ControlFillHover = s.HeroControlFillHover,
                ControlBorder = s.HeroControlBorder,
                RowActive = s.HeroRowActive,
                RowHover = s.HeroRowHover,
                RowActionBorder = s.HeroRowActionBorder,
                PillHoverAlpha = s.HeroPillHoverAlpha,
            },
            Chip = new ChipTokens
            {
                Background = s.Surface3,
                Border = s.Line,
                Text = s.TextDim,
            },
            Ambient = new AmbientTokens
            {
                BackdropTop = s.Canvas,
                BackdropBottom = s.CanvasBottom,
                GlowPrimary = s.GlowPrimary,
                GlowSecondary = s.GlowSecondary,
                GlowTertiary = s.GlowSecondary,
                Scrim = s.WhiteScrim,
                ScrimBorder = s.WhiteRim,
                ScrimText = Color.White,
                ScrimTextDim = s.WhiteText,
            },
            Surface = new SurfaceTokens
            {
                Canvas = s.Canvas,
                CanvasBottom = s.CanvasBottom,
                Panel = s.Panel,
                Base = s.Surface,
                Alt = s.Surface2,
                Active = s.Surface3,
            },
            Line = new LineTokens
            {
                Border = s.Border,
                BorderStrong = s.BorderStrong,
                Hairline = s.Line,
                HairlineStrong = s.LineStrong,
                Track = s.Track,
                Shadow = s.Shadow,
                ShadowStrong = s.ShadowStrong,
                ShadowHover = s.ShadowHover,
                Tick = s.Tick,
            },
            Accent = new AccentTokens
            {
                Primary = s.Accent,
                GradientTo = s.GradTo,
                Alt = s.AccentAlt,
                Cool = s.Cyan,
                Gold = s.Gold,
                Warm = s.Warm,
                Soft = s.Soft,
                SoftTo = s.SoftTo,
                SoftClear = s.SoftClear,
                SoftRim = s.SoftRim,
                CoolFill = s.CyanFill,
                CoolRim = s.CyanRim,
                GoldFill = s.GoldFill,
                GoldRim = s.GoldRim,
                OnPrimary = Color.White,
            },
            Text = new TextTokens
            {
                Primary = s.Text,
                Secondary = s.TextDim,
                Muted = s.TextMuted,
            },
            Field = new FieldTokens
            {
                Background = s.FieldBackground,
                Border = s.FieldBorder,
                KeycapBackground = s.FieldKeycapBackground,
                KeycapBorder = s.FieldKeycapBorder,
            },
            Popup = new PopupTokens
            {
                Background = s.PopupBackground,
                Border = s.PopupBorder,
                HoverBackground = s.PopupHoverBackground,
            },
            Segmented = new SegmentedTokens
            {
                TrackTop = s.PillTrackTop,
                TrackBottom = s.PillTrackBottom,
                TrackBorder = s.PillTrackBorder,
                ThumbTop = s.PillThumbTop,
                ThumbBottom = s.PillThumbBottom,
                ThumbBorder = s.PillThumbBorder,
                HoverFill = s.PillHoverFill,
                SelectedText = s.PillSelectedText,
                Shadow = s.PillShadow,
            },
            Effect = new EffectTokens
            {
                Scrim = s.Scrim,
                ScrimClear = s.ScrimClear,
                WhiteScrim = s.WhiteScrim,
                WhiteRim = s.WhiteRim,
                WhiteText = s.WhiteText,
                GlowPrimary = s.GlowPrimary,
                GlowSecondary = s.GlowSecondary,
                GlassTint = s.GlassTint,
                GlassRim = s.GlassRim,
                PopoverGlassTint = s.PopoverGlassTint,
                ToastFill = s.ToastFill,
                ToastBorder = s.ToastBorder,
                ToastText = s.ToastText,
                Overlay = s.Overlay,
                Like = s.Like,
                Live = s.Live,
                ChromeIcon = s.ChromeIcon,
                CardShadow = s.CardShadow,
                CardShadowHover = s.CardShadowHover,
            },
            Media = BuildMedia(s),
            Caption = new TextStyle { Color = s.TextMuted, Scale = SpicaKgTheme.ScaleFor(11f), AlignY = 0.5f },
            Body = new TextStyle { Color = s.Text, Scale = SpicaKgTheme.ScaleFor(13f), AlignY = 0.5f },
            BodyStrong = new TextStyle { Color = s.Text, Scale = SpicaKgTheme.ScaleFor(13f), AlignY = 0.5f, Bold = true },
            Title = new TextStyle { Color = s.Text, Scale = SpicaKgTheme.ScaleFor(16f), AlignY = 0.5f, Bold = true },
            Display = new TextStyle { Color = s.Text, Scale = SpicaKgTheme.ScaleFor(28f), AlignY = 0.5f, Bold = true },
        };
    }

    private static MediaTokens BuildMedia(Scheme s)
    {
        if (s.Appearance == ThemeAppearance.Light)
        {
            Color ink = s.Text;
            return new MediaTokens
            {
                WashPrimaryTarget = Color.White,
                WashSecondaryTarget = Color.White,
                WashGlowTarget = Color.White,
                WashGlowSideTarget = Color.White,
                WashPrimarySourceMix = 0f,
                WashPrimaryTargetMix = 0.80f,
                WashSecondarySourceMix = 0f,
                WashSecondaryTargetMix = 0.62f,
                WashGlowMix = 0.18f,
                WashGlowAlpha = 0.52f,
                WashGlowSideMix = 0.45f,
                WashGlowSideAlpha = 0.38f,
                SurfaceShadow = new Color(23, 35, 66, 34),
                SurfaceBorder = new Color(20, 28, 47, 22),
                CoverShadow = s.ShadowStrong,
                CoverShadowHover = s.ShadowHover,
                CoverBorder = new Color(21, 24, 33, 22),
                HaloCoverBorder = Color.White.WithAlpha(0.35f),
                CoverHoverBorder = new Color(21, 24, 33, 54),
                PlaceholderTarget = ink,
                PlaceholderHighlightMix = 0.14f,
                PlaceholderShadeMix = 0.06f,
                DetailPrimaryTarget = Color.White,
                DetailSecondaryTarget = Color.White,
                DetailPrimaryMix = 0.84f,
                DetailSecondaryMix = 0.25f,
                DetailSecondaryTargetMix = 0.70f,
                DetailGlowPrimaryTarget = Color.White,
                DetailGlowSecondaryTarget = Color.White,
                DetailGlowPrimaryMix = 0.55f,
                DetailGlowPrimaryAlpha = 0.32f,
                DetailGlowSecondaryMix = 0.35f,
                DetailGlowSecondaryAlpha = 0.28f,
                DetailInk = ink,
                DetailInkDim = ink.WithAlpha(0.66f),
                DetailInkFaint = ink.WithAlpha(0.39f),
                DetailHalo = Color.Black.WithAlpha(0.90f),
                VinylHaloRadiusFactor = 1.8f,
                VinylBaseTarget = Color.White,
                VinylBaseMix = 0.10f,
                VinylBaseAlpha = 0.88f,
                VinylEdgeBlend = 0.88f,
                VinylGroove = Color.Black,
                VinylSheenPrimary = 0.55f,
                VinylSheenSecondary = 0.40f,
                VinylControlMin = 128f,
                VinylControlMax = 180f,
                ControlInkDark = new Color(28, 28, 32),
                ControlInkLight = Color.White,
            };
        }
        return new MediaTokens
        {
            WashPrimaryTarget = new Color(40, 40, 46),
            WashSecondaryTarget = new Color(22, 22, 28),
            WashGlowTarget = Color.Black,
            WashGlowSideTarget = Color.Black,
            WashPrimarySourceMix = 1f,
            WashPrimaryTargetMix = 0.30f,
            WashSecondarySourceMix = 1f,
            WashSecondaryTargetMix = 0.66f,
            WashGlowMix = 0.25f,
            WashGlowAlpha = 0.36f,
            WashGlowSideMix = 0.50f,
            WashGlowSideAlpha = 0.30f,
            SurfaceShadow = Color.Black.WithAlpha(0.31f),
            SurfaceBorder = Color.White.WithAlpha(0.11f),
            CoverShadow = Color.Black.WithAlpha(0.43f),
            CoverShadowHover = Color.Black.WithAlpha(0.34f),
            CoverBorder = Color.White.WithAlpha(0.16f),
            HaloCoverBorder = Color.White.WithAlpha(0.10f),
            CoverHoverBorder = Color.White.WithAlpha(0.45f),
            PlaceholderTarget = Color.Black,
            PlaceholderHighlightMix = 0.14f,
            PlaceholderShadeMix = 0.12f,
            DetailPrimaryTarget = Color.Black,
            DetailSecondaryTarget = Color.Black,
            DetailPrimaryMix = 0.56f,
            DetailSecondaryMix = 0.65f,
            DetailSecondaryTargetMix = 0.82f,
            DetailGlowPrimaryTarget = Color.Black,
            DetailGlowSecondaryTarget = Color.Black,
            DetailGlowPrimaryMix = 0.40f,
            DetailGlowPrimaryAlpha = 0.28f,
            DetailGlowSecondaryMix = 0.20f,
            DetailGlowSecondaryAlpha = 0.24f,
            DetailInk = Color.White,
            DetailInkDim = Color.White.WithAlpha(0.66f),
            DetailInkFaint = Color.White.WithAlpha(0.36f),
            DetailHalo = Color.Black,
            VinylHaloRadiusFactor = 1.5f,
            VinylBaseTarget = Color.Black,
            VinylBaseMix = 0.30f,
            VinylBaseAlpha = 0.82f,
            VinylEdgeBlend = 0.82f,
            VinylGroove = Color.White,
            VinylSheenPrimary = 0.30f,
            VinylSheenSecondary = 0.20f,
            VinylControlMin = 190f,
            VinylControlMax = 235f,
            ControlInkDark = new Color(28, 28, 32),
            ControlInkLight = Color.White,
        };
    }

    private static ThemeStyles BuildStyles(Theme t)
    {
        var tok = t.ResolvedTokens;
        var p = t.Palette;
        var scale = t.TypeScale;
        var s = ThemeStyles.Create(t);
        var accent = tok.Accent;
        var surface = tok.Surface;
        var line = tok.Line;
        var text = tok.Text;

        static BoxStyle Box(Color fill, Color border, float borderWidth, float radius) => new()
        {
            Fill = fill,
            Border = border,
            BorderWidth = borderWidth,
            Radius = radius,
            Padding = 0f,
        };

        TextStyle Text(Color color, float size, bool bold = false) => new()
        {
            Color = color,
            Scale = scale.SnapScale(scale.ScaleFor(size)),
            Bold = bold,
            AlignX = 0.5f,
            AlignY = 0.5f,
        };

        s.SetButton(SpicaKgTheme.V.Icon, new ButtonStyle
        {
            Body = Look.Of(
                Box(Color.Transparent, Color.Transparent, 0f, SpicaKgTheme.Radius.Md),
                hover: Box(surface.Alt, Color.Transparent, 0f, SpicaKgTheme.Radius.Md),
                pressed: Box(surface.Active, Color.Transparent, 0f, SpicaKgTheme.Radius.Md)),
            Label = Look.Of(
                new TextStyle { Color = text.Secondary, Scale = 1f, AlignX = 0.5f, AlignY = 0.5f },
                hover: new TextStyle { Color = text.Primary, Scale = 1f, AlignX = 0.5f, AlignY = 0.5f },
                pressed: new TextStyle
                {
                    Color = Color.Lerp(text.Primary, accent.Primary, 0.55f),
                    Scale = 1f, AlignX = 0.5f, AlignY = 0.5f,
                }),
        });

        s.SetButton(SpicaKgTheme.V.Primary, new ButtonStyle
        {
            Body = Look.Of(new BoxStyle
            {
                Gradient = Gradient.Horizontal(accent.Primary, accent.GradientTo),
                Border = Color.Transparent,
                BorderWidth = 0f,
                Radius = 19f,
                Padding = 0f,
            }),
            Label = Look.Of(Text(accent.OnPrimary, 13f, bold: true)),
        });

        s.SetButton(SpicaKgTheme.V.Soft, new ButtonStyle
        {
            Body = Look.Of(
                Box(surface.Alt, line.Border, 1f, 17f),
                hover: Box(surface.Active, line.Border, 1f, 17f),
                pressed: Box(surface.Active, line.Border, 1f, 17f)),
            Label = Look.Of(Text(text.Primary, 13f, bold: true)),
        });

        s.SetMenu(SpicaKgTheme.V.SongMenu, new MenuStyle
        {
            Body = Look.Of(Box(tok.Popup.Background, tok.Popup.Border, 1f, 14f)),
            Item = Look.Of(
                Box(Color.Transparent, Color.Transparent, 0f, 8f),
                hover: Box(tok.Popup.HoverBackground, Color.Transparent, 0f, 8f),
                pressed: Box(tok.Popup.HoverBackground, Color.Transparent, 0f, 8f),
                selected: Box(tok.Popup.HoverBackground, Color.Transparent, 0f, 8f),
                disabled: Box(Color.Transparent, Color.Transparent, 0f, 8f)),
            Label = Look.Of(
                new TextStyle { Color = text.Primary, Scale = SpicaKgTheme.ScaleFor(13f), AlignX = 0f, AlignY = 0.5f },
                disabled: new TextStyle { Color = text.Secondary, Scale = SpicaKgTheme.ScaleFor(13f), AlignX = 0f, AlignY = 0.5f }),
            Divider = Look.Of(line.Hairline),
            Icon = Look.Of(text.Secondary),
        });

        s.SetNav(SpicaKgTheme.V.Nav, new NavStyle
        {
            Body = Look.Of(
                Box(Color.Transparent, Color.Transparent, 0f, 12f),
                hover: Box(tok.Nav.HoverBackground, Color.Transparent, 0f, 12f),
                selected: new BoxStyle
                {
                    Gradient = Gradient.Horizontal(accent.Soft, accent.SoftTo),
                    Border = Color.Transparent,
                    BorderWidth = 0f,
                    Radius = 12f,
                    Padding = 0f,
                }),
            Icon = Look.Of(text.Secondary, hover: text.Primary, selected: accent.Primary),
            Label = Look.Of(Text(text.Secondary, 13f),
                hover: Text(text.Primary, 13f),
                selected: Text(text.Primary, 13f)),
            Marker = Look.Of(Color.Transparent, selected: accent.Primary),
        });

        s.SetRow(SpicaKgTheme.V.Row, new RowStyle
        {
            Body = Look.Of(
                Box(Color.Transparent, Color.Transparent, 0f, 16f),
                hover: Box(tok.SongRow.HoverBackground, Color.Transparent, 0f, 16f),
                selected: Box(Color.Transparent, line.HairlineStrong, 1f, 16f)),
            Title = Look.Of(Text(text.Primary, 13f), selected: Text(text.Primary, 13f, bold: true)),
            Secondary = Look.Of(Text(text.Secondary, 12f)),
            Marker = Look.Of(accent.Primary),
        });

        s.Toast = new ToastStyle
        {
            Body = Look.Of(new BoxStyle
            {
                Fill = tok.Effect.ToastFill,
                Border = tok.Effect.ToastBorder,
                BorderWidth = 1f,
                Radius = 16f,
                Padding = 16f,
            }),
            Label = Look.Of(Text(tok.Effect.ToastText, 13f)),
            Accent = Look.Of(p.Success),
        };

        var pill = tok.Segmented;
        s.SetSegmented(SpicaKgTheme.V.Pill, new SegmentedStyle
        {
            Track = Look.Of(new BoxStyle
            {
                Gradient = Gradient.Vertical(pill.TrackTop, pill.TrackBottom),
                Border = pill.TrackBorder,
                BorderWidth = 1f,
                Radius = 14f,
                Padding = 0f,
            }),
            Thumb = Look.Of(new BoxStyle
            {
                Gradient = Gradient.Vertical(pill.ThumbTop, pill.ThumbBottom),
                Border = pill.ThumbBorder,
                BorderWidth = 1f,
                Radius = 11f,
                Padding = 0f,
            }),
            Hover = Look.Of(Box(pill.HoverFill, Color.Transparent, 0f, 11f)),
            Label = Look.Of(Text(text.Secondary, 13f),
                hover: Text(text.Primary, 13f),
                selected: Text(pill.SelectedText, 13f, bold: true)),
            Shadow = pill.Shadow,
        });

        return s;
    }
}
