using System;
using Spica.Abstractions;
using Spica.Runtime;
using Spica.Widgets;
using SpicaKg.App;

namespace SpicaKg.UI;



internal static class SpicaKgTheme
{
    public static readonly TypeScale Type = TypeScale.Default;

    public static float ScaleFor(float size) => Type.ScaleFor(size);

    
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

    
    public static readonly Color QrPaper = new(255, 255, 255);
    public static readonly Color QrInk = new(16, 17, 24);
    public static readonly Color QrVeil = new(255, 255, 255, 214);

    
    private readonly record struct Scheme(
        Color Accent, Color GradTo, Color AccentAlt, Color Cyan, Color Gold, Color Warm,
        Color Soft, Color SoftTo, Color SoftClear, Color SoftRim,
        Color CyanFill, Color CyanRim, Color GoldFill, Color GoldRim,
        Color Line, Color LineStrong, Color Track, Color Shadow,
        Color Canvas, Color CanvasBottom, Color Panel, Color Surface, Color Surface2, Color Surface3,
        Color Border, Color BorderStrong,
        Color Text, Color TextDim, Color TextMuted,
        Color Scrim, Color ScrimClear,
        Color WhiteScrim, Color WhiteRim, Color WhiteText,
        Color GlowPrimary, Color GlowSecondary,
        Color Danger, Color Warning, Color Success, Color Like, Color Live, Color Overlay,
        Color GlassTint, Color GlassRim, Color ToastFill, Color ToastBorder, Color ToastText);

    
    
    private static readonly Scheme Dark = new(
        Accent: new(10, 132, 255), GradTo: new(64, 196, 255), AccentAlt: new(94, 92, 230),
        Cyan: new(95, 212, 255), Gold: new(233, 185, 73), Warm: new(255, 132, 96),
        Soft: new(10, 132, 255, 46), SoftTo: new(94, 92, 230, 26), SoftClear: new(10, 132, 255, 0), SoftRim: new(10, 132, 255, 128),
        CyanFill: new(95, 212, 255, 36), CyanRim: new(95, 212, 255, 110),
        GoldFill: new(233, 185, 73, 36), GoldRim: new(233, 185, 73, 120),
        Line: new(255, 255, 255, 22), LineStrong: new(255, 255, 255, 42), Track: new(255, 255, 255, 48), Shadow: new(0, 0, 0, 112),
        Canvas: new(39, 39, 43), CanvasBottom: new(35, 35, 39), Panel: new(30, 30, 34),
        Surface: new(51, 51, 56), Surface2: new(61, 61, 67), Surface3: new(77, 77, 84),
        Border: new(67, 67, 74), BorderStrong: new(100, 100, 110),
        Text: new(250, 250, 252), TextDim: new(188, 189, 197), TextMuted: new(148, 150, 160),
        Scrim: new(19, 20, 25, 232), ScrimClear: new(19, 20, 25, 0),
        WhiteScrim: new(255, 255, 255, 36), WhiteRim: new(255, 255, 255, 66), WhiteText: new(255, 255, 255, 224),
        GlowPrimary: new(10, 132, 255, 0), GlowSecondary: new(94, 92, 230, 0),
        Danger: new(255, 92, 122), Warning: new(255, 186, 92), Success: new(86, 216, 160),
        Like: new(255, 94, 125), Live: new(116, 240, 180), Overlay: new(14, 15, 20, 140),
        GlassTint: new(39, 39, 44, 158), GlassRim: new(255, 255, 255, 34),
        ToastFill: new(54, 57, 66, 246), ToastBorder: new(255, 255, 255, 40), ToastText: new(248, 249, 252));

    
    
    private static readonly Scheme Light = new(
        Accent: new(0, 122, 255), GradTo: new(64, 170, 255), AccentAlt: new(94, 92, 230),
        Cyan: new(0, 150, 200), Gold: new(206, 150, 30), Warm: new(236, 112, 60),
        Soft: new(0, 122, 255, 30), SoftTo: new(94, 92, 230, 16), SoftClear: new(0, 122, 255, 0), SoftRim: new(0, 122, 255, 110),
        CyanFill: new(0, 150, 200, 26), CyanRim: new(0, 150, 200, 90),
        GoldFill: new(206, 150, 30, 28), GoldRim: new(206, 150, 30, 110),
        Line: new(0, 0, 0, 18), LineStrong: new(0, 0, 0, 34), Track: new(0, 0, 0, 28), Shadow: new(18, 22, 34, 54),
        Canvas: new(238, 240, 245), CanvasBottom: new(228, 231, 238), Panel: new(247, 248, 251),
        Surface: new(255, 255, 255), Surface2: new(236, 238, 244), Surface3: new(222, 226, 235),
        Border: new(206, 210, 220), BorderStrong: new(168, 174, 188),
        Text: new(26, 28, 36), TextDim: new(92, 97, 110), TextMuted: new(122, 127, 140),
        Scrim: new(10, 11, 18, 240), ScrimClear: new(10, 11, 18, 0),
        WhiteScrim: new(255, 255, 255, 31), WhiteRim: new(255, 255, 255, 61), WhiteText: new(255, 255, 255, 214),
        GlowPrimary: new(0, 122, 255, 0), GlowSecondary: new(94, 92, 230, 0),
        Danger: new(255, 59, 48), Warning: new(255, 149, 0), Success: new(52, 199, 89),
        Like: new(229, 53, 90), Live: new(11, 157, 110), Overlay: new(10, 12, 20, 110),
        GlassTint: new(250, 251, 253, 212), GlassRim: new(0, 0, 0, 30),
        ToastFill: new(32, 35, 44, 240), ToastBorder: new(255, 255, 255, 34), ToastText: new(250, 250, 252));

    private static readonly Color[] RankFromDark = [Dark.Accent, Dark.Cyan, Dark.Gold];
    private static readonly Color[] RankToDark = [Dark.GradTo, Dark.AccentAlt, Dark.Warm];
    private static readonly Color[] RankFromLight = [Light.Accent, Light.Cyan, Light.Gold];
    private static readonly Color[] RankToLight = [Light.GradTo, Light.AccentAlt, Light.Warm];

    private static Scheme _current = Dark;
    private static Color[] _rankFrom = RankFromDark;
    private static Color[] _rankTo = RankToDark;

    
    public static bool IsLight { get; private set; }

    
    public static void Use(ColorScheme scheme)
    {
        bool light = scheme == ColorScheme.Light;
        IsLight = light;
        _current = light ? Light : Dark;
        _rankFrom = light ? RankFromLight : RankFromDark;
        _rankTo = light ? RankToLight : RankToDark;
    }

    
    public static Color Accent => _current.Accent;
    public static Color GradTo => _current.GradTo;
    public static Color AccentAlt => _current.AccentAlt;
    public static Color Cyan => _current.Cyan;
    public static Color Gold => _current.Gold;

    
    public static Color[] RankFrom => _rankFrom;
    public static Color[] RankTo => _rankTo;

    
    public static Color Like => _current.Like;
    public static Color Live => _current.Live;

    
    public static Color Soft => _current.Soft;
    public static Color SoftTo => _current.SoftTo;
    public static Color SoftClear => _current.SoftClear;
    public static Color SoftRim => _current.SoftRim;
    public static Color CyanFill => _current.CyanFill;
    public static Color CyanRim => _current.CyanRim;
    public static Color GoldFill => _current.GoldFill;
    public static Color GoldRim => _current.GoldRim;
    public static Color Line => _current.Line;
    public static Color LineStrong => _current.LineStrong;
    public static Color Track => _current.Track;
    public static Color Shadow => _current.Shadow;
    public static Color ToastBorder => _current.ToastBorder;

    
    public static Color Canvas => _current.Canvas;
    public static Color CanvasBottom => _current.CanvasBottom;
    public static Color Panel => _current.Panel;
    public static Color Surface => _current.Surface;
    public static Color Surface2 => _current.Surface2;
    public static Color Surface3 => _current.Surface3;
    public static Color Text => _current.Text;
    public static Color TextDim => _current.TextDim;
    public static Color TextMuted => _current.TextMuted;

    
    public static Color GlowPrimary => _current.GlowPrimary;
    public static Color GlowSecondary => _current.GlowSecondary;

    
    public static GlassStyle BarGlass => new()
    {
        Tint = _current.GlassTint, Border = _current.GlassRim, BorderWidth = 1f,
        Radius = 16f, Shadow = _current.Shadow,
    };

    public static GlassStyle PopoverGlass => new()
    {
        Tint = new Color(_current.GlassTint.R, _current.GlassTint.G, _current.GlassTint.B, IsLight ? (byte)232 : (byte)204),
        Border = _current.GlassRim, BorderWidth = 1f, Radius = 16f, Shadow = _current.Shadow,
    };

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

    public static Theme Create(ColorScheme scheme)
    {
        var c = scheme == ColorScheme.Light ? Light : Dark;

        var palette = new Palette
        {
            Background = c.Canvas,
            Surface = c.Surface,
            SurfaceRaised = c.Surface,
            SurfaceSunken = c.Canvas,
            SurfaceHover = c.Surface2,
            SurfaceActive = c.Surface3,
            Border = c.Border,
            BorderStrong = c.BorderStrong,
            Text = c.Text,
            TextDim = c.TextDim,
            TextDisabled = c.TextMuted,
            Accent = c.Accent,
            AccentHover = c.GradTo,
            AccentText = Color.White,
            Danger = c.Danger,
            Warning = c.Warning,
            Success = c.Success,
            Shadow = c.Shadow,
            Overlay = c.Overlay,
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

        
        Color hoverBg = scheme == ColorScheme.Light ? new Color(230, 233, 240) : c.Surface2;

        var tokens = new ThemeTokens
        {
            SidebarBackground = c.Panel,
            HeaderBackground = scheme == ColorScheme.Light ? c.Panel : c.Canvas,   
            Divider = c.Line,
            Card = new CardTokens
            {
                Background = c.Surface,
                Border = c.Line,
                SelectedBackground = c.Soft,
                HoverBackground = hoverBg,
                Shadow = c.Shadow,
            },
            Table = new TableTokens
            {
                HeaderText = c.TextMuted,
                RowText = c.Text,
                SecondaryText = c.TextDim,
                IndexText = c.TextMuted,
                Divider = c.Line,
                SelectedRow = c.Surface3,
                HoverRow = hoverBg,
            },
            Player = new PlayerTokens
            {
                Background = c.Panel,
                Border = c.Line,
                PrimaryText = c.Text,
                SecondaryText = c.TextDim,
                Accent = c.Accent,
                Track = c.Track,
                TrackFill = c.Accent,
                PrimaryButtonBackground = c.Accent,
                OnPrimaryButton = Color.White,
                GlassTop = c.Panel,
                GlassBottom = c.Panel,
                GlassRim = c.LineStrong,
                ProgressTrack = c.Track,
                ProgressFill = c.Accent,
                Thumb = Color.White,
                QualityBackground = c.CyanFill,
                QualityText = c.Cyan,
            },
            Nav = new NavTokens
            {
                NormalText = c.TextDim,
                SelectedText = c.Text,
                NormalIcon = c.TextDim,
                SelectedIcon = c.Accent,
                HoverBackground = hoverBg,
                SelectedBackground = c.Soft,
                SectionText = c.TextMuted,
                ItemText = c.TextDim,
                ActiveIndicator = c.Accent,
            },
            SongRow = new SongRowTokens
            {
                Background = c.Surface,
                SelectedBackground = c.Soft,
                HoverBackground = hoverBg,
                PrimaryText = c.Text,
                SecondaryText = c.TextDim,
                Divider = c.Line,
            },
            Hero = new HeroTokens
            {
                Background = c.Surface,
                GradientFrom = c.Accent,
                GradientTo = c.GradTo,
                TitleText = Color.White,
                SubtitleText = c.WhiteText,
                Scrim = c.Scrim,
                Shadow = c.Shadow,
            },
            Chip = new ChipTokens
            {
                Background = c.Surface3,
                Border = c.Line,
                Text = c.TextDim,
            },
            Ambient = new AmbientTokens
            {
                BackdropTop = c.Canvas,
                BackdropBottom = c.CanvasBottom,
                GlowPrimary = c.GlowPrimary,
                GlowSecondary = c.GlowSecondary,
                GlowTertiary = c.GlowSecondary,
                Scrim = c.WhiteScrim,
                ScrimBorder = c.WhiteRim,
                ScrimText = Color.White,
                ScrimTextDim = c.WhiteText,
            },
            Caption = new TextStyle { Color = c.TextMuted, Scale = ScaleFor(11f), AlignY = 0.5f },
            Body = new TextStyle { Color = c.Text, Scale = ScaleFor(13f), AlignY = 0.5f },
            BodyStrong = new TextStyle { Color = c.Text, Scale = ScaleFor(13f), AlignY = 0.5f, Bold = true },
            Title = new TextStyle { Color = c.Text, Scale = ScaleFor(16f), AlignY = 0.5f, Bold = true },
            Display = new TextStyle { Color = c.Text, Scale = ScaleFor(28f), AlignY = 0.5f, Bold = true },
        };

        
        var motion = Motion.Snappy;
        return Theme.From(palette, metrics, motion, scheme == ColorScheme.Light ? "Spica-Kg Light" : "Spica-Kg Dark", tokens, Type)
            .WithStyles(t => BuildStyles(t, c, scheme == ColorScheme.Light, hoverBg));
    }

    private static ThemeStyles BuildStyles(Theme t, Scheme c, bool light, Color hoverBg)
    {
        var s = ThemeStyles.Create(t);
        var scale = t.TypeScale;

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

        s.SetButton(V.Icon, new ButtonStyle
        {
            Body = Look.Of(
                Box(Color.Transparent, Color.Transparent, 0f, Radius.Md),
                hover: Box(c.Surface2, Color.Transparent, 0f, Radius.Md),
                pressed: Box(c.Surface3, Color.Transparent, 0f, Radius.Md)),
            Label = Look.Of(
                new TextStyle { Color = c.TextDim, Scale = 1f, AlignX = 0.5f, AlignY = 0.5f },
                hover: new TextStyle { Color = c.Text, Scale = 1f, AlignX = 0.5f, AlignY = 0.5f },
                pressed: new TextStyle { Color = Color.Lerp(c.Text, c.Accent, 0.55f), Scale = 1f, AlignX = 0.5f, AlignY = 0.5f }),
        });

        s.SetButton(V.Primary, new ButtonStyle
        {
            Body = Look.Of(new BoxStyle
            {
                Gradient = Gradient.Horizontal(c.Accent, c.GradTo),
                Border = Color.Transparent, BorderWidth = 0f, Radius = 19f, Padding = 0f,
            }),
            Label = Look.Of(Text(Color.White, 13f, bold: true)),
        });

        s.SetButton(V.Soft, new ButtonStyle
        {
            Body = Look.Of(
                Box(c.Surface2, c.Border, 1f, 17f),
                hover: Box(c.Surface3, c.Border, 1f, 17f),
                pressed: Box(c.Surface3, c.Border, 1f, 17f)),
            Label = Look.Of(Text(c.Text, 13f, bold: true)),
        });

        s.SetMenu(V.SongMenu, new MenuStyle
        {
            Body = Look.Of(Box(c.Surface2, c.Line, 1f, 14f)),
            Item = Look.Of(
                Box(Color.Transparent, Color.Transparent, 0f, 8f),
                hover: Box(c.Surface3, Color.Transparent, 0f, 8f),
                pressed: Box(c.Surface3, Color.Transparent, 0f, 8f),
                selected: Box(c.Surface3, Color.Transparent, 0f, 8f),
                disabled: Box(Color.Transparent, Color.Transparent, 0f, 8f)),
            Label = Look.Of(
                new TextStyle { Color = c.Text, Scale = ScaleFor(13f), AlignX = 0f, AlignY = 0.5f },
                disabled: new TextStyle { Color = c.TextDim, Scale = ScaleFor(13f), AlignX = 0f, AlignY = 0.5f }),
            Divider = Look.Of(c.Line),
            Icon = Look.Of(c.TextDim),
        });

        s.SetNav(V.Nav, new NavStyle
        {
            Body = Look.Of(
                Box(Color.Transparent, Color.Transparent, 0f, 12f),
                hover: Box(c.Surface2, Color.Transparent, 0f, 12f),
                selected: new BoxStyle
                {
                    Gradient = Gradient.Horizontal(c.Soft, c.SoftTo),
                    Border = Color.Transparent, BorderWidth = 0f, Radius = 12f, Padding = 0f,
                }),
            Icon = Look.Of(c.TextDim, hover: c.Text, selected: c.Accent),
            Label = Look.Of(Text(c.TextDim, 13f),
                hover: Text(c.Text, 13f),
                selected: Text(c.Text, 13f)),
            Marker = Look.Of(Color.Transparent, selected: c.Accent),
        });

        Color rowHoverBg = light ? new Color(220, 223, 231) : hoverBg;
        s.SetRow(V.Row, new RowStyle
        {
            Body = Look.Of(
                Box(Color.Transparent, Color.Transparent, 0f, 16f),
                hover: Box(rowHoverBg, Color.Transparent, 0f, 16f),
                selected: Box(Color.Transparent, c.LineStrong, 1f, 16f)),
            Title = Look.Of(Text(c.Text, 13f), selected: Text(c.Text, 13f, bold: true)),
            Secondary = Look.Of(Text(c.TextDim, 12f)),
            Marker = Look.Of(c.Accent),
        });

        s.Toast = new ToastStyle
        {
            Body = Look.Of(new BoxStyle
            {
                Fill = c.ToastFill,
                Border = c.ToastBorder,
                BorderWidth = 1f,
                Radius = 16f,
                Padding = 16f,
            }),
            Label = Look.Of(Text(c.ToastText, 13f)),
            Accent = Look.Of(c.Success),
        };

        Color pillTrackTop = light ? new Color(232, 236, 244) : new Color(37, 37, 42);
        Color pillTrackBottom = light ? new Color(239, 242, 248) : new Color(45, 45, 51);
        Color pillThumbTop = light ? Color.White : new Color(80, 89, 110);
        Color pillThumbBottom = light ? new Color(245, 249, 255) : new Color(59, 66, 84);
        s.SetSegmented(V.Pill, new SegmentedStyle
        {
            Track = Look.Of(new BoxStyle
            {
                Gradient = Gradient.Vertical(pillTrackTop, pillTrackBottom),
                Border = light ? new Color(213, 220, 233) : new Color(255, 255, 255, 20),
                BorderWidth = 1f,
                Radius = 14f,
                Padding = 0f,
            }),
            Thumb = Look.Of(new BoxStyle
            {
                Gradient = Gradient.Vertical(pillThumbTop, pillThumbBottom),
                Border = light ? new Color(0, 122, 255, 42) : new Color(112, 168, 255, 96),
                BorderWidth = 1f,
                Radius = 11f,
                Padding = 0f,
            }),
            Hover = Look.Of(Box(light ? new Color(255, 255, 255, 120) : new Color(255, 255, 255, 24),
                Color.Transparent, 0f, 11f)),
            Label = Look.Of(Text(c.TextDim, 13f),
                hover: Text(c.Text, 13f),
                selected: Text(light ? Color.Lerp(c.Accent, c.Text, 0.18f) : Color.White, 13f, bold: true)),
            Shadow = light ? new Color(20, 46, 96, 34) : new Color(0, 0, 0, 96),
        });

        return s;
    }
}
