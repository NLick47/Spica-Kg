using System;
using Spica.Abstractions;
using Spica.Runtime;
using Spica.Widgets;
using SpicaKg.App;
using SpicaKg.Backend;

namespace SpicaKg.UI;



internal sealed partial class SpicaKgView
{
    private const int LoginIdBase = unchecked((int)0x8000_0000);
    private const int QrQuiet = 4;                
    private const float LoginCardW = 268f;
    private const float LoginPad = 18f;

    // 二维码必须保持白底深码，属于内容编码配色，不随应用主题变化
    private static readonly Color QrPaper = new(255, 255, 255);
    private static readonly Color QrInk = new(16, 17, 24);
    private static readonly Color QrVeil = new(255, 255, 255, 214);

    public void OpenLogin() => OpenOverlay(Overlay.Login);

    private void CloseLogin()
    {
        if (_overlay == Overlay.Login) CloseOverlay();
    }

    private void DrawGate(ref Ui ui, float w, float h)
    {
        float cx = w * 0.5f, cy = h * 0.5f;
        if (_store.Content == LoadState.Failed)
        {
            var tok = ui.Theme.ResolvedTokens;
            ui.Text(_store.ContentError ?? "内容加载失败", CenterBlock(cx, cy - 36f, 560f, 24f),
                Txt(ui.Theme.Palette.Danger, 13f, alignX: 0.5f));
            var retry = CenterBlock(cx, cy + 4f, 120f, 38f);
            var st = ui.Action(LoginIdBase + 30, retry, focusRadius: 19f);
            ui.Box(retry, Grad(tok.Accent.Primary, tok.Accent.GradientTo, 19f));
            ui.Text("重试", retry, Txt(tok.Accent.OnPrimary, 13f, bold: true, alignX: 0.5f));
            if (st.Clicked || st.Activated) _store.Reload();
            return;
        }

        DrawSpinner(ref ui, cx, cy - 14f, 14f);
        ui.Text("正在加载内容…", CenterBlock(cx, cy + 14f, 320f, 22f),
            Txt(ui.Theme.ResolvedTokens.Table.SecondaryText, 13f, alignX: 0.5f));
    }

    
    private static Rect CenterBlock(float cx, float y, float w, float h) => new(cx - w * 0.5f, y, w, h);

    private PopoverResult DrawLogin(ref Ui ui)
    {
        Rect anchor = ui.RectOf("account-row");
        float h = LoginPad + 26f + 14f + SpicaKgTheme.Size.Qr + 14f + 20f + LoginPad;
        var options = PopoverOptions.Default with
        {
            Width = LoginCardW,
            Height = h,
            Side = PopoverSide.Right,
            Align = PopoverAlign.End,
            Offset = 10f,
            Margin = 12f,
            Slide = 10f,
            Glass = SpicaKgTheme.PopoverGlass(ui.Theme.ResolvedTokens),
            Modal = false,
            ExemptAnchor = true,
            EnterSeconds = 0.16f,
            ExitSeconds = 0.12f,
        };
        bool open = _overlay == Overlay.Login;
        var result = ui.Popover(LoginIdBase + 50, ref open, anchor, options, _loginContent);
        if (_overlay == Overlay.Login && !open) CloseOverlay();
        return result;
    }

    private void DrawLoginContent(ref Ui ui, in Rect card)
    {
        var store = _store;
        var tok = ui.Theme.ResolvedTokens;

        
        
        Rect body = card.Deflate(LoginPad, LoginPad);
        var title = body.Take(body.W - 30f, 26f);
        ui.Text("扫码登录", title, Txt(tok.BodyStrong.Color, 15f, bold: true));
        var close = title.RightOf(26f, 4f);
        var closeSt = ui.Action(LoginIdBase + 3, close, focusRadius: 12f);
        ui.Icon(IconId.Close, close.Center(16f, 16f),
            Color.Lerp(tok.Nav.NormalIcon, tok.Nav.ActiveIndicator, closeSt.HoverT));
        if (closeSt.Clicked || closeSt.Activated)
        {
            CloseLogin();
            return;
        }

        
        Rect qrBand = body.Slice(title.H + 14f, SpicaKgTheme.Size.Qr);
        var qr = qrBand.Center(SpicaKgTheme.Size.Qr, SpicaKgTheme.Size.Qr);
        bool stale = store.QrError is not null || store.QrState == QrLoginState.Expired;
        var qrSt = ui.Action(LoginIdBase + 40, qr, focusRadius: SpicaKgTheme.Radius.Lg);
        ui.Box(qr, Fill(QrPaper, SpicaKgTheme.Radius.Lg));
        if (store.Qr is { } ticket) DrawQr(ref ui, qr, ticket);
        if (store.QrLoading) DrawSpinner(ref ui, qr.CenterX, qr.CenterY, 14f);
        if (stale)
        {
            ui.Box(qr, Fill(QrVeil, SpicaKgTheme.Radius.Lg));
            ui.Text("点击刷新", qr, Txt(QrInk, 13f, bold: true, alignX: 0.5f));
            if (qrSt.Clicked || qrSt.Activated) store.StartQrLogin();
        }

        string message = store.QrError is { } error ? error
            : store.QrLoading ? "正在获取二维码…"
            : store.QrState == QrLoginState.Expired ? "二维码已过期，点击二维码刷新"
            : store.QrState == QrLoginState.Scanned ? "扫码成功，请在手机上确认"
            : store.QrMessage ?? "请使用酷狗概念版 App 扫码登录";
        
        ui.TextFit(message, qrBand.Below(20f, 14f),
            Txt(store.QrError is not null ? ui.Theme.Palette.Danger : tok.Table.SecondaryText, 12f, alignX: 0.5f));
    }

    
    
    private static void DrawQr(ref Ui ui, in Rect r, QrLoginTicket ticket)
    {
        int n = ticket.Size;
        float dpi = ui.Context.DpiScale > 0f ? ui.Context.DpiScale : 1f;
        float cell = MathF.Floor(r.W * dpi / (n + QrQuiet * 2)) / dpi;
        float total = cell * (n + QrQuiet * 2);
        
        float x0 = MathF.Round((r.X + (r.W - total) * 0.5f) * dpi) / dpi + QrQuiet * cell;
        float y0 = MathF.Round((r.Y + (r.H - total) * 0.5f) * dpi) / dpi + QrQuiet * cell;

        ReadOnlySpan<char> modules = ticket.Modules;
        for (int row = 0; row < n; row++)
        {
            int start = -1;
            for (int col = 0; col <= n; col++)
            {
                bool dark = col < n && modules[row * n + col] == '1';
                if (dark)
                {
                    if (start < 0) start = col;
                    continue;
                }
                if (start < 0) continue;
                ui.Fill(new Rect(x0 + start * cell, y0 + row * cell, (col - start) * cell, cell), QrInk);
                start = -1;
            }
        }
    }
}
