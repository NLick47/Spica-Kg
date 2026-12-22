using System;
using Spica.Abstractions;
using Spica.Runtime;
using Spica.Widgets;

namespace SpicaKg.UI;


internal static class BarButtons
{
    
    internal static ButtonStyle ToggleStyle(in ThemeTokens tok, bool active, float radius, in Color? activeInk = null)
    {
        if (active)
        {
            Color ink = activeInk ?? tok.Nav.ActiveIndicator;
            var normal = Outline(ink.WithAlpha(0.14f), ink.WithAlpha(0.45f), radius);
            var hover = Outline(ink.WithAlpha(0.22f), ink.WithAlpha(0.75f), radius);
            var pressed = Outline(ink.WithAlpha(0.30f), ink.WithAlpha(0.75f), radius);
            return new ButtonStyle { Body = Look.Of(normal, hover: hover, pressed: pressed) };
        }
        var normalBox = Fill(Color.Transparent, radius);
        var hoverBox = Fill(tok.Nav.HoverBackground, radius);
        return new ButtonStyle { Body = Look.Of(normalBox, hover: hoverBox, pressed: hoverBox) };
    }

    internal static WidgetState IconButton(ref Ui ui, int id, in Rect r, IconId icon, bool active, float iconSize,
        in Color? activeInk = null)
    {
        var tok = ui.Theme.ResolvedTokens;
        var style = ToggleStyle(tok, active, 10f, activeInk);
        if (active) return ui.IconButton(id, icon, r, style, iconSize, activeInk ?? tok.Nav.ActiveIndicator);
        style = style with
        {
            Label = Look.Of(
                new TextStyle { Color = tok.Nav.NormalIcon, Scale = 1f, AlignX = 0.5f, AlignY = 0.5f },
                hover: new TextStyle { Color = tok.Nav.SelectedText, Scale = 1f, AlignX = 0.5f, AlignY = 0.5f },
                pressed: new TextStyle { Color = tok.Nav.SelectedText, Scale = 1f, AlignX = 0.5f, AlignY = 0.5f }),
        };
        return ui.IconButton(id, icon, r, style, iconSize);
    }

    
    
    internal static WidgetState LikeButton(ref Ui ui, int id, in Rect r, bool liked, double popAt, float iconSize = 20f)
    {
        var tok = ui.Theme.ResolvedTokens;
        float radius = r.H * 0.5f;
        var st = ui.Action(id, r, focusRadius: radius, drawFocusRing: false);
        Color like = tok.Effect.Like;
        Color hoverFill = liked ? like.WithAlpha(0.16f) : tok.Nav.HoverBackground;
        if (st.HoverT > 0.01f)
            ui.Box(r, Fill(Color.Lerp(Color.Transparent, hoverFill, st.HoverT), radius));
        Color ink = liked
            ? like
            : Color.Lerp(tok.Nav.NormalIcon, tok.Nav.SelectedText, st.HoverT);
        float pop = ui.Anim(popAt, 0.28f);
        float bump = pop < 1f ? MathF.Max(0f, MathF.Sin(MathF.PI * pop)) : 0f;
        var iconRect = r.Center(iconSize, iconSize);
        var icon = liked ? IconId.LikeFilled : IconId.Like;
        if (bump > 0.01f)
        {
            using (ui.PushTransform(iconRect, 1f + 0.16f * bump, 0f, st.PressT * 1.25f))
                ui.Icon(icon, iconRect, ink);
        }
        else ui.Icon(icon, iconRect.Offset(0f, st.PressT * 1.25f), ink);
        if (st.Focused) ui.WidgetFocusRing(r, radius);
        return st;
    }

    
    internal static WidgetState TextButton(ref Ui ui, int id, in Rect r, string label, bool active)
    {
        var tok = ui.Theme.ResolvedTokens;
        var style = ToggleStyle(tok, active, 10f);
        float scale = SpicaKgTheme.ScaleFor(14f);
        Color normalInk = active ? tok.Nav.ActiveIndicator : tok.Nav.NormalIcon;
        Color hoverInk = active ? tok.Nav.ActiveIndicator : tok.Nav.SelectedText;
        style = style with
        {
            Label = Look.Of(
                new TextStyle { Color = normalInk, Scale = scale, Bold = true, AlignX = 0.5f, AlignY = 0.5f },
                hover: new TextStyle { Color = hoverInk, Scale = scale, Bold = true, AlignX = 0.5f, AlignY = 0.5f },
                pressed: new TextStyle { Color = hoverInk, Scale = scale, Bold = true, AlignX = 0.5f, AlignY = 0.5f }),
        };
        return ui.Button(id, label, r, style, new ButtonOptions { Radius = 10f, CenterLabel = true });
    }
}
