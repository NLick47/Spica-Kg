using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Spica.Abstractions;
using Spica.Runtime;
using Spica.Widgets;
using SpicaKg.App;
using SpicaKg.Backend;

namespace SpicaKg.UI;

internal static class Kit
{
    private static readonly string[] TwoDigitLabels = MakeTwoDigitLabels();

    private static string[] MakeTwoDigitLabels()
    {
        var labels = new string[100];
        for (int i = 0; i < labels.Length; i++) labels[i] = $"{i:00}";
        return labels;
    }

    internal static string TwoDigitLabel(int value)
        => (uint)value < (uint)TwoDigitLabels.Length ? TwoDigitLabels[value] : value.ToString("00");

    private static readonly Dictionary<(int Position, int Count), string> PositionLabels = new();

    internal static string PositionLabel(int position, int count)
    {
        var key = (position, count);
        if (PositionLabels.TryGetValue(key, out string? label)) return label;
        label = $"{position:00} / {count:00}";
        if (PositionLabels.Count < 64) PositionLabels[key] = label;
        return label;
    }

    internal static int WriteNumber(Span<char> buffer, int offset, int value, int minDigits)
    {
        if (value < 0) value = 0;
        Span<char> digits = stackalloc char[10];
        int count = 0;
        do
        {
            digits[count++] = (char)('0' + value % 10);
            value /= 10;
        } while (value > 0);
        while (count < minDigits) digits[count++] = '0';
        for (int i = count - 1; i >= 0; i--) buffer[offset++] = digits[i];
        return offset;
    }

    internal static string SingleLine(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (text.IndexOfAny('\n', '\r') < 0) return text;
        return text.Replace('\n', ' ').Replace('\r', ' ');
    }

    internal static bool HasAnyTranslation(LyricLine[] lines)
    {
        for (int i = 0; i < lines.Length; i++)
            if (lines[i].Translation is { Length: > 0 }) return true;
        return false;
    }

    internal static IconId ModeIcon(PlayMode mode) => mode switch
    {
        PlayMode.Shuffle => IconId.Shuffle,
        PlayMode.Single => IconId.RepeatOne,
        PlayMode.Sequential => IconId.List,
        _ => IconId.Repeat,
    };

    internal static TextStyle Txt(Color color, float size, bool bold = false, float alignX = 0f, float letterSpacing = 0f) => new()
    {
        Color = color,
        Scale = SpicaKgTheme.ScaleFor(size),
        AlignX = alignX,
        AlignY = 0.5f,
        Bold = bold,
        LetterSpacing = letterSpacing,
    };

    internal static BoxStyle Fill(Color color, float radius) => new()
    {
        Fill = color,
        Border = Color.Transparent,
        BorderWidth = 0f,
        Radius = radius,
        Padding = 0f,
    };

    internal static BoxStyle Outline(Color fill, Color border, float radius) => new()
    {
        Fill = fill,
        Border = border,
        BorderWidth = 1f,
        Radius = radius,
        Padding = 0f,
    };

    internal static BoxStyle Grad(Color from, Color to, float radius) => new()
    {
        Gradient = Gradient.Horizontal(from, to),
        Border = Color.Transparent,
        BorderWidth = 0f,
        Radius = radius,
        Padding = 0f,
    };

    internal static float BadgeWidth(ref Ui ui, string label)
        => ui.MeasureText(label, SpicaKgTheme.ScaleFor(11f), 0f, bold: true) + 14f;

    
    internal static float DrawBadge(ref Ui ui, string label, float x, float y, Color fill, Color rim, Color text)
        => DrawBadge(ref ui, label, x, y, fill, rim, text, BadgeWidth(ref ui, label));

    internal static float DrawBadge(ref Ui ui, string label, float x, float y, Color fill, Color rim, Color text,
        float width)
    {
        var r = new Rect(x, y, width, 18f);
        ui.Box(r, Outline(fill, rim, 9f));
        ui.Text(label, r, Txt(text, 11f, bold: true, alignX: 0.5f));
        return width;
    }

    
    internal static bool Pressed(WidgetState st) => st.Clicked || st.Activated;

    internal static WidgetState HeroButton(ref Ui ui, int id, in Rect r, string label, bool enabled = true,
        IconId? icon = null, float fontSize = 13f, in Color? inkOverride = null)
    {
        bool light = SpicaKgTheme.IsLight;
        Color ink = inkOverride ?? (light ? Color.White : new Color(21, 21, 25));
        if (!enabled)
        {
            Color off = (light ? new Color(30, 30, 34) : Color.White).MultiplyAlpha(0.38f);
            ui.Box(r, Fill(off, r.H * 0.5f));
            ui.Text(label, r, Txt(ink.MultiplyAlpha(0.38f), fontSize, bold: true, alignX: 0.5f));
            return default;
        }
        var st = ui.Action(id, r, focusRadius: r.H * 0.5f);
        using (ui.PushTransform(r, 1f - 0.035f * st.PressT))
        {
            var bg = light
                ? Color.Lerp(new Color(30, 30, 34), new Color(48, 48, 54), st.HoverT)
                : Color.Lerp(Color.White, new Color(237, 237, 242), st.HoverT);
            ui.Box(r, Fill(bg, r.H * 0.5f));
            if (icon is { } glyph)
            {
                const float IconSize = 14f;
                float textW = ui.MeasureText(label, SpicaKgTheme.ScaleFor(fontSize), 0f, bold: true);
                float contentW = IconSize + 6f + textW;
                float x = r.CenterX - contentW * 0.5f;
                ui.Icon(glyph, new Rect(x, r.CenterY - IconSize * 0.5f, IconSize, IconSize), ink);
                ui.Text(label, new Rect(x + IconSize + 6f, r.Y, textW, r.H), Txt(ink, fontSize, bold: true));
            }
            else ui.Text(label, r, Txt(ink, fontSize, bold: true, alignX: 0.5f));
        }
        return st;
    }

    
    internal static void DragRegion(ref Ui ui, in Rect r) => ui.CaptionDragRegion(r);

    

    
    
    internal static HeaderStyle SectionHead(float height, float gap)
        => new(height, band: 28f, gap, pad: SpicaKgTheme.Space.Xs);

    internal static TextStyle SectionTitle(Color color) => Txt(color, 18f, bold: true);

    internal static PillStyle SectionBadge(Color text, Color fill)
        => new(Txt(text, 11f, bold: true, alignX: 0.5f),
            Outline(fill, Color.Transparent, 9f), height: 18f, padX: 7f);

    

    extension(ref Ui ui)
    {
        
        internal Rect Box(float width, float height)
        {
            var ctx = ui.Context;
            if (ctx.LayoutDepth == 0) return new Rect(0f, 0f, MathF.Max(0f, width), height);
            bool inRow = ctx.LayoutStack[ctx.LayoutDepth - 1].IsRow;
            var w = !inRow && width < 0f
                ? SizeSpec.FillRemaining()
                : SizeSpec.Fixed(MathF.Max(0f, width));
            return ui.Slot(w, SizeSpec.Fixed(height)).Rect;
        }

        
        internal Rect Line(float height) => ui.Box(-1f, height);

        
        internal Rect Remaining() => ui.Slot(SizeSpec.FillRemaining(), SizeSpec.FillRemaining()).Rect;

        

        
        internal void TextLine(string text, float size, Color color, float height, bool bold = false, float letterSpacing = 0f)
        {
            var ctx = ui.Context;
            bool inRow = ctx.LayoutDepth > 0 && ctx.LayoutStack[ctx.LayoutDepth - 1].IsRow;
            var style = Txt(color, size, bold, letterSpacing: letterSpacing);
            if (inRow)
            {
                Rect slot = ui.Box(ui.MeasureText(text, SpicaKgTheme.ScaleFor(size), letterSpacing, bold) + 1f, height);
                ui.TextFit(text, slot, style);
            }
            else
            {
                Rect r = ui.Line(height);
                ui.TextFit(text, r, style);
            }
        }

        
        internal void Cover(AtlasRect? image, float size)
        {
            Rect r = ui.Box(size, size);
            if (image is { } img) ui.Image(img, r);
            else ui.Box(r, Fill(SpicaKgTheme.Surface3, SpicaKgTheme.Radius.Md));
        }

        
        internal void Dot(Color color, float size = 7f)
        {
            Rect r = ui.Box(size, SpicaKgTheme.Size.Inline);
            ui.FillCircle(r.CenterX, r.CenterY, size * 0.5f, color);
        }

        
        internal void Notice(string message) => ui.Toast(message, SpicaKgTheme.ToastBorder);

        

        
        internal void Chip([InterpolatedStringHandlerArgument("ui")] TextHandler h,
            Color fill, Color text, Color rim = default)
            => ui.Chip((ReadOnlySpan<char>)h.Text, fill, text, rim);

        internal void Chip(ReadOnlySpan<char> label, Color fill, Color text, Color rim = default)
        {
            float w = ui.MeasureText(label, SpicaKgTheme.ScaleFor(11f), 0f, bold: true) + 14f;
            Rect slot = ui.Box(w, SpicaKgTheme.Size.Inline);
            var r = new Rect(slot.X, slot.CenterY - 10f, w, 20f);
            ui.Box(r, Outline(fill, rim, 10f));
            ui.Text(label, r, Txt(text, 11f, bold: true, alignX: 0.5f));
        }

        
        internal float PillTabsWidth(ReadOnlySpan<string> labels)
        {
            using (ui.Variant(SpicaKgTheme.V.Pill))
                return ui.SegmentedWidth(labels, inset: 3f);
        }

        
        internal int PillTabs(string id, ReadOnlySpan<string> labels, int selected)
        {
            using (ui.Variant(SpicaKgTheme.V.Pill))
                return ui.Segmented(id, labels, selected, height: SpicaKgTheme.Size.Inline, inset: 3f);
        }

        
        internal WidgetState PrimaryButton(int id, string label, IconId? icon = null, float height = SpicaKgTheme.Size.Control)
        {
            using (ui.Variant(SpicaKgTheme.V.Primary))
            {
                var skin = ui.Context.Styles.Button();
                var options = new ButtonOptions
                {
                    Icon = icon,
                    IconSize = 16f,
                    IconGap = 6f,
                    PadX = 20f,
                    Radius = height * 0.5f,
                    HoverScale = 0.04f,
                    PressScale = 0.05f,
                };
                Rect r = ui.Box(ui.ButtonWidth(label, options), height);
                return ui.Button(id, label, r, skin, options);
            }
        }

        
        internal WidgetState SoftButton(int id, string label, IconId? icon = null, float height = 34f)
        {
            using (ui.Variant(SpicaKgTheme.V.Soft))
            {
                var skin = ui.Context.Styles.Button();
                var options = new ButtonOptions
                {
                    Icon = icon,
                    IconSize = 16f,
                    IconGap = 6f,
                    PadX = 20f,
                    Radius = height * 0.5f,
                };
                Rect r = ui.Box(ui.ButtonWidth(label, options), height);
                return ui.Button(id, label, r, skin, options);
            }
        }

        internal WidgetState GlyphButton(int id, IconId icon, Rect r, float iconSize = 0f, Color? tint = null)
        {
            using (ui.Variant(SpicaKgTheme.V.Icon))
                return ui.IconButton(id, icon, r, iconSize: iconSize, tint: tint);
        }

    }

    
    internal static void DrawSpinner(ref Ui ui, float cx, float cy, float radius, Color? color = null)
    {
        bool animating = ui.Context.AnimationsEnabled;
        float a = animating ? (float)(ui.Context.Now * 4.5 % MathF.Tau) : 0f;
        ui.StrokeCircle(cx, cy, radius, 2.5f, SpicaKgTheme.Track);
        ui.StrokeArc(cx, cy, radius, a, a + 2.0f, 2.5f, color ?? ui.Theme.ResolvedTokens.Nav.ActiveIndicator);
        if (animating) ui.Context.RequestWakeAt(ui.Context.Now + 1.0 / 20.0);
    }

    
    internal static void PlayingBars(ref Ui ui, float cx, float cy, in Color color, bool playing,
        float width = 3f, float step = 5f, float minH = 3f, float maxH = 12f)
    {
        double now = ui.Context.Now;
        bool animating = ui.Context.AnimationsEnabled;
        float left = cx - (step * 2f + width) * 0.5f;
        for (int i = 0; i < 3; i++)
        {
            float k = playing
                ? animating ? 0.5f + 0.5f * MathF.Sin((float)(now * (5.0 + i * 1.7) + i * 1.3)) : 0.5f
                : 0.3f;
            float bh = minH + (maxH - minH) * k;
            ui.Fill(new Rect(left + i * step, cy - bh * 0.5f, width, bh), color);
        }
        // 暂停时是静止的三条短柱：不请求帧，否则带当前歌曲行的页面暂停后也会每帧重画
        if (animating && playing) ui.Context.RequestWakeAt(now + 1.0 / 15.0);
    }

    
    internal static float ButtonWidth(ref Ui ui, string label, IconId? icon = null)
    {
        var options = new ButtonOptions { Icon = icon, IconSize = 16f, IconGap = 6f, PadX = 20f };
        using (ui.Variant(SpicaKgTheme.V.Soft))
            return ui.ButtonWidth(label, options);
    }
}
