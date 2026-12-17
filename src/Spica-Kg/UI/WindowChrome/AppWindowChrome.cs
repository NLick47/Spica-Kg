using System;
using System.Collections.Generic;
using Spica.Abstractions;
using Spica.Runtime;
using Spica.Widgets;

namespace SpicaKg.UI.WindowChrome;

// App 侧自绘窗口装饰：主窗口右上角窗口按钮和窗口外边框。
// 窗口按钮直接画在主窗口顶栏/标题栏层上，不使用悬浮胶囊或阴影；
// 位置只由视口尺寸决定，不随歌词栏、侧栏等应用布局变化。
internal sealed class AppWindowChrome
{
    private const float ButtonSize = 34f;
    private const float ButtonGap = 2f;
    private const float RightInset = 8f;

    private const int ButtonIdBase = 0x2600_0000;

    private readonly WindowChromeStyle _style;
    private readonly float _captionReserve;

    public AppWindowChrome() : this(WindowChromeStyle.Current)
    {
    }

    internal AppWindowChrome(WindowChromeStyle style)
    {
        _style = style;
        int count = style.CaptionButtons.Count;
        _captionReserve = style.DrawsAppFrame && count > 0
            ? ButtonSize * count + ButtonGap * (count - 1) + RightInset
            : 0f;
    }

    public bool DrawsAppFrame => _style.DrawsAppFrame;

    // 右上角窗口按钮占用的总宽度（含右侧留白），歌词栏等右侧内容需要避开它。
    public float CaptionReserve => _captionReserve;

    // TopBar 只有和右上角窗口按钮重叠的那段需要让出宽度；歌词栏展开后 TopBar 缩短到它左侧，不再额外留白。
    public float TopBarRightReserve(in Rect bar, float viewportW)
    {
        if (_captionReserve <= 0f) return 0f;
        float captionLeft = viewportW - _captionReserve;
        return MathF.Max(0f, bar.Right - captionLeft);
    }

    // 标题栏拖拽区域避开右上角窗口按钮，避免按钮点击被拖动逻辑吞掉。
    public Rect TrimDragRegion(in Rect r, float viewportW)
    {
        if (_captionReserve <= 0f) return r;
        float captionLeft = viewportW - _captionReserve;
        if (r.Right <= captionLeft) return r;
        return new Rect(r.X, r.Y, MathF.Max(0f, captionLeft - r.X), r.H);
    }

    public void Draw(ref Ui ui)
    {
        if (!_style.DrawsAppFrame) return;
        float w = ui.Context.ViewportW, h = ui.Context.ViewportH;
        DrawCaptionButtons(ref ui, w);
        DrawBorder(ref ui, w, h);
    }

    private void DrawCaptionButtons(ref Ui ui, float viewportW)
    {
        var buttons = _style.CaptionButtons;
        if (buttons.Count == 0 || _captionReserve <= 0f) return;

        var ctx = ui.Context;
        var chrome = ctx.Chrome;
        var tok = ui.Theme.ResolvedTokens;
        bool light = SpicaKgTheme.IsLight;
        float y = MathF.Round((SpicaKgView.TopBarH - ButtonSize) * 0.5f);
        float groupX = viewportW - _captionReserve;

        // 直接使用顶栏/标题栏自身的背景，hover 时只画按钮圆形底色。
        var normalInk = tok.Table.RowText.WithAlpha(light ? 0.62f : 0.68f);
        var activeInk = tok.Table.RowText;
        var hoverFill = tok.Nav.HoverBackground.WithAlpha(0.9f);
        var danger = ui.Theme.Palette.Danger;
        bool maximized = ctx.Chrome.IsMaximized;

        for (int i = 0; i < buttons.Count; i++)
        {
            var kind = buttons[i];
            var icon = IconFor(kind, maximized);
            int id = ButtonIdBase + i;
            var r = new Rect(groupX + i * (ButtonSize + ButtonGap), y, ButtonSize, ButtonSize);
            var st = ui.Action(id, r, focusable: false, focusRadius: ButtonSize * 0.5f);
            if (st.Hovered || st.Held) Interaction.SetCursor(ctx, CursorShape.Arrow);

            float hot = MathF.Max(st.HoverT, st.PressT * 0.75f);
            if (hot > 0.01f)
            {
                var fill = kind == CaptionButtonKind.Close
                    ? Color.Lerp(Color.Transparent, danger, hot)
                    : Color.Lerp(Color.Transparent, hoverFill, hot);
                ui.Box(r, Fill(fill, ButtonSize * 0.5f));
            }

            var ink = Color.Lerp(normalInk, activeInk, st.HoverT);
            if (kind == CaptionButtonKind.Close)
                ink = Color.Lerp(ink, Color.White, Math.Clamp(st.HoverT * 1.8f, 0f, 1f));
            float press = st.PressT * 0.6f;
            ui.Icon(icon, r.Center(18f, 18f).Offset(press, press), ink);

            if (!ctx.MeasureOnly) chrome.AddSystemButtonRegion(kind, r);
            ui.TooltipFor(id, Tooltip(kind, maximized), r, st.Hovered, OverlayWidgets.TooltipPlacement.Auto);

            if (st.Clicked || st.Activated)
            {
                if (kind == CaptionButtonKind.Minimize) chrome.Minimize();
                else if (kind == CaptionButtonKind.Maximize) chrome.ToggleMaximize();
                else if (kind == CaptionButtonKind.Close) chrome.Close();
            }
        }
    }

    private void DrawBorder(ref Ui ui, float w, float h)
    {
        var line = SpicaKgTheme.IsLight
            ? new Color(0, 0, 0, 46)
            : new Color(255, 255, 255, 46);
        ui.Box(new Rect(0f, 0f, w, h), new BoxStyle
        {
            Fill = Color.Transparent,
            Border = line,
            BorderWidth = 1f,
            Radius = _style.CornerRadius,
            Padding = 0f,
        });
    }

    private static IconId IconFor(CaptionButtonKind kind, bool maximized) => kind switch
    {
        CaptionButtonKind.Minimize => IconId.Minimize,
        CaptionButtonKind.Maximize => maximized ? IconId.Restore : IconId.Maximize,
        CaptionButtonKind.Close => IconId.Close,
        _ => IconId.None,
    };

    private static string Tooltip(CaptionButtonKind kind, bool maximized) => kind switch
    {
        CaptionButtonKind.Minimize => "最小化",
        CaptionButtonKind.Maximize => maximized ? "还原" : "最大化",
        CaptionButtonKind.Close => "关闭",
        _ => "",
    };
}
