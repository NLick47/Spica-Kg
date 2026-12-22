using System;
using Spica.Abstractions;
using Spica.Runtime;
using Spica.Widgets;
using SpicaKg.App;
using SpicaKg.Backend;
using SpicaKg.Backend.Kugou;

namespace SpicaKg.UI;

internal sealed partial class SpicaKgView
{
    private const int SettingsIdBase = 0x3C00_0000;
    private const int SettingsAnimIdBase = 0x3C00_1000;
    private const float SettingsPad = 18f;
    private const float SettingsRowH = 66f;
    private const float SettingsStackedRowH = 102f;
    private const float SettingsSwitchW = 40f;
    private const float SettingsSwitchH = 22f;
    private const float SettingsButtonW = 96f;
    private const float SettingsButtonH = 34f;
    private const int CoverCacheMinMB = CoverCacheOptions.MinMaxMB;
    private const int CoverCacheMaxMB = CoverCacheOptions.MaxMaxMB;
    private const int CoverCacheStepMB = 64;

    private static readonly string[] ThemeModeLabels = ["跟随系统", "浅色", "深色"];
    private static readonly string[] FrameRateLabels = ["不限制", "30", "60", "90", "120", "144"];
    private static readonly string[] QualityLabels = ["标准", "高品", "无损", "Hi-Res"];

    private readonly record struct SettingsSkin(
        Color Ink,
        Color InkSecondary,
        Color InkMuted,
        Color AccentA,
        Color AccentB,
        Color CardFill,
        Color CardBorder,
        Color CardShadow,
        Color PanelFill,
        Color PanelBorder,
        Color Divider);

    private static SettingsSkin ActiveSkin
    {
        get
        {
            bool light = SpicaKgTheme.IsLight;
            return new SettingsSkin(
                Ink: SpicaKgTheme.Text,
                InkSecondary: SpicaKgTheme.TextDim,
                InkMuted: SpicaKgTheme.TextMuted,
                AccentA: SpicaKgTheme.Accent,
                AccentB: SpicaKgTheme.GradTo,
                CardFill: SpicaKgTheme.Surface,
                CardBorder: light ? new Color(214, 220, 232) : SpicaKgTheme.Line,
                CardShadow: light ? new Color(24, 32, 48, 22) : SpicaKgTheme.Shadow.WithAlpha(0.22f),
                PanelFill: SpicaKgTheme.Surface2,
                PanelBorder: light ? new Color(204, 212, 226) : new Color(72, 73, 82),
                Divider: light ? new Color(226, 231, 240) : SpicaKgTheme.Line);
        }
    }

    private CoverCacheUsage _settingsCache;
    private bool _coverCacheLimitDragging;
    private int _coverCacheLimitPreviewMB = 512;
    private double _settingsShownAt = -10;
    private double _settingsCacheRefreshUntil = -10;
    private double _settingsClearArmedAt = -10;

    private void DrawSettings(ref Ui ui, in Rect c)
    {
        double now = ui.Context.Now;
        if (now - _settingsShownAt > 0.5
            || (now < _settingsCacheRefreshUntil && now - _settingsShownAt > 0.25))
            RefreshSettingsCacheUsage();
        if (now < _settingsCacheRefreshUntil)
            ui.Context.RequestWakeAt(now + 0.25);
        _settingsShownAt = now;
        float viewH = ScrollViewHeight(c);
        using (ui.Column(ScrollPage(c, viewH), gap: 0f))
        using (ui.ScrollView("settings", viewH, _settingsContent, ScrollBarOutset)) { }
    }

    private void RefreshSettingsCacheUsage() => _settingsCache = LocalData.MeasureCoverCache();

    private void SetThemeWithRift(bool? theme, in Rect origin, UiContext context)
    {
        if (_store.ThemeLight == theme) return;
        bool currentLight = SpicaKgTheme.IsLight;
        bool targetLight = theme ?? context.SystemColorScheme == ColorScheme.Light;
        _store.SetThemeLight(theme);
        if (targetLight == currentLight) return;
        if (!context.AnimationsEnabled || context.SystemReduceMotion) return;
        if (targetLight)
            _requestThemeRift?.Invoke(0.6f, origin.CenterX, origin.CenterY, 0f, 0f, false);
        else
            _requestThemeRift?.Invoke(0.6f, origin.CenterX, origin.CenterY, 0f, 1f, true);
    }

    private void DrawSettingsContent(ref Ui ui)
    {
        var store = _store;
        var skin = ActiveSkin;
        float w = ui.Context.VisibleRect.W;
        bool wide = w >= 460f;

        DrawSettingsHeader(ref ui);

        DrawSectionTitle(ref ui, "外观", skin);
        {
            float rowH = wide ? SettingsRowH : SettingsStackedRowH;
            Rect card = SettingsCardLine(ref ui, rowH * 2f);
            int theme = store.ThemeLight switch { true => 1, false => 2, _ => 0 };
            int picked = SettingsPillChoice(ref ui, SettingsRowRect(card, 0f, rowH), wide,
                "settings-theme", ThemeModeLabels, theme, true,
                "主题", "选择界面配色，或跟随系统设置", out Rect themeControl);
            if (picked != theme)
                SetThemeWithRift(picked switch { 0 => null, 1 => true, _ => false }, themeControl, ui.Context);
            SettingsRowDivider(ref ui, card, rowH);
            int frameRate = Array.IndexOf(AppStore.FrameRateOptions, store.FrameRateLimit);
            if (frameRate < 0) frameRate = 0;
            int framePicked = SettingsPillChoice(ref ui, SettingsRowRect(card, rowH, rowH), wide,
                "settings-frame-rate", FrameRateLabels, frameRate, true,
                "帧率上限", "不限制时跟随屏幕刷新率，其余为帧/秒上限", out _);
            if (framePicked != frameRate)
                store.SetFrameRateLimit(AppStore.FrameRateOptions[framePicked]);
        }

        DrawSectionTitle(ref ui, "播放", skin);
        {
            float rowH = wide ? SettingsRowH : SettingsStackedRowH;
            Rect card = SettingsCardLine(ref ui, rowH);
            int quality = 0;
            for (int i = 0; i < QualityTier.Ordered.Length; i++)
                if (QualityTier.Ordered[i] == store.Quality)
                {
                    quality = i;
                    break;
                }
            string subtitle = store.IsSignedIn ? "调整新播放歌曲的默认音质" : "登录后可调整默认音质";
            int picked = SettingsPillChoice(ref ui, SettingsRowRect(card, 0f, rowH), wide,
                "settings-quality", QualityLabels, quality, store.IsSignedIn,
                "默认音质", subtitle, out _);
            if (picked != quality) store.SetQuality(QualityTier.Ordered[picked]);
        }

        DrawSectionTitle(ref ui, "系统", skin);
        {
            Rect card = SettingsCardLine(ref ui, SettingsRowH);
            if (SettingsSwitchRow(ref ui, SettingsIdBase + 6, SettingsAnimIdBase + 6,
                    SettingsRowRect(card, 0f, SettingsRowH),
                    "启动时检查更新", "发现新版本时提示并前往下载", store.CheckUpdates))
                store.SetCheckUpdates(!store.CheckUpdates);
        }

        DrawSectionTitle(ref ui, "存储", skin);
        DrawStorageSection(ref ui, skin);

        DrawSectionTitle(ref ui, "账号", skin);
        {
            const float rowH = 74f;
            Rect card = SettingsCardLine(ref ui, rowH);
            Rect row = SettingsRowRect(card, 0f, rowH);
            var auth = store.Auth;
            var avatar = new Rect(row.X + SettingsPad, row.CenterY - 17f, 34f, 34f);
            ui.Box(avatar, new BoxStyle
            {
                Gradient = Gradient.Horizontal(SpicaKgTheme.Cyan, SpicaKgTheme.AccentAlt),
                Border = Color.Transparent,
                BorderWidth = 0f,
                Radius = 17f,
                Padding = 0f,
            });
            var face = _ctx.Cover(auth?.User.Avatar ?? "", CoverRole.Avatar);
            if (face is { } faceRect)
            {
                using (ui.ClipRounded(avatar, 17f))
                    ui.Image(faceRect, avatar);
            }
            else if (auth is { } session && session.User.AvatarText.Length > 0)
                ui.Text(session.User.AvatarText, avatar, Txt(Color.White, 12f, bold: true, alignX: 0.5f));
            else
                ui.Icon(IconId.User, avatar.Center(20f, 20f), Color.White);

            float textX = avatar.Right + 13f;
            float textW = MathF.Max(0f, row.Right - SettingsPad - SettingsButtonW - 16f - textX);
            string title = auth?.User.Nickname ?? "未登录";
            string subtitle = auth is null ? "登录后同步歌单与喜欢" : "已登录酷狗概念版";
            ui.TextFit(title, new Rect(textX, row.Y + 15f, textW, 20f), Txt(skin.Ink, 13.5f, bold: true));
            ui.TextFit(subtitle, new Rect(textX, row.Y + 36f, textW, 18f), Txt(skin.InkSecondary, 12f));
            Rect accountRect = new(row.Right - SettingsPad - SettingsButtonW, row.CenterY - SettingsButtonH * 0.5f,
                SettingsButtonW, SettingsButtonH);
            if (SettingsButton(ref ui, SettingsIdBase + 12, accountRect, auth is null ? "扫码登录" : "退出登录"))
            {
                if (auth is null) OpenLogin();
                else store.SignOut();
            }
        }

        DrawSectionTitle(ref ui, "关于", skin);
        {
            const float rowH = 66f;
            Rect card = SettingsCardLine(ref ui, rowH * 2f);
            var updater = _updater;
            UpdateCheckState state = updater?.State ?? UpdateCheckState.Idle;
            string? latest = updater?.Version;
            bool hasUpdate = latest is { Length: > 0 };
            if (state == UpdateCheckState.Checking) ui.Context.RequestWakeAt(ui.Context.Now + 0.1);
            string updateSubtitle;
            string updateButton;
            bool updatePrimary = false;
            bool updateEnabled = true;
            if (state == UpdateCheckState.Checking)
            {
                updateSubtitle = "正在检查更新…";
                updateButton = "检查中…";
                updateEnabled = false;
            }
            else if (hasUpdate)
            {
                updateSubtitle = $"发现新版本 v{latest}";
                updateButton = "前往下载";
                updatePrimary = true;
            }
            else if (state == UpdateCheckState.UpToDate)
            {
                updateSubtitle = "当前已是最新版本";
                updateButton = "检查更新";
            }
            else if (state == UpdateCheckState.Failed)
            {
                updateSubtitle = updater?.ErrorMessage ?? "检查更新失败";
                updateButton = "检查更新";
            }
            else
            {
                updateSubtitle = "检查是否有新版本";
                updateButton = "检查更新";
            }
            Rect updateRow = SettingsRowRect(card, 0f, rowH);
            float updateTextW = MathF.Max(0f, updateRow.W - SettingsPad * 2f - SettingsButtonW - 16f);
            SettingsRowText(ref ui, updateRow, "软件更新", updateSubtitle, updateTextW);
            Rect updateRect = new(updateRow.Right - SettingsPad - SettingsButtonW,
                updateRow.CenterY - SettingsButtonH * 0.5f, SettingsButtonW, SettingsButtonH);
            if (SettingsButton(ref ui, SettingsIdBase + 16, updateRect, updateButton,
                    primary: updatePrimary, enabled: updateEnabled))
            {
                if (hasUpdate)
                {
                    if (updater!.OpenReleasePage() is { } error) ui.Notice(error);
                }
                else if (updater is null || !updater.CheckNow())
                {
                    ui.Notice(updater?.ErrorMessage ?? "无法检查更新");
                }
            }

            SettingsRowDivider(ref ui, card, rowH);
            Rect aboutRow = SettingsRowRect(card, rowH, rowH);
            string current = updater?.CurrentVersionText is { Length: > 0 } versionText
                ? $"当前版本 {versionText}"
                : "本地开发构建";
            float aboutTextW = MathF.Max(0f, aboutRow.W - SettingsPad * 2f - SettingsButtonW - 16f);
            SettingsRowText(ref ui, aboutRow, "Spica-Kg", current, aboutTextW);
            Rect aboutRect = new(aboutRow.Right - SettingsPad - SettingsButtonW,
                aboutRow.CenterY - SettingsButtonH * 0.5f, SettingsButtonW, SettingsButtonH);
            if (SettingsButton(ref ui, SettingsIdBase + 13, aboutRect, "项目主页"))
            {
                if ((updater?.OpenProjectPage() ?? "无法打开项目主页") is { } error) ui.Notice(error);
            }
        }

        ui.Line(24f);
    }

    private static void DrawSettingsHeader(ref Ui ui)
    {
        var tok = ui.Theme.ResolvedTokens;
        ui.Line(8f);
        Rect head = ui.Line(58f);
        ui.TextFit("设置", new Rect(head.X, head.Y, head.W, 32f),
            Txt(tok.BodyStrong.Color, 22f, bold: true, letterSpacing: 0.2f));
        ui.TextFit("外观、播放、更新与本地数据", new Rect(head.X, head.Y + 32f, head.W, 18f),
            Txt(tok.Nav.SectionText, 12f));
        ui.Line(4f);
    }

    private static void DrawSectionTitle(ref Ui ui, string label, SettingsSkin skin)
    {
        ui.Line(14f);
        Rect r = ui.Line(22f);
        ui.TextFit(label, new Rect(r.X + 2f, r.Y, MathF.Max(0f, r.W - 4f), r.H),
            Txt(skin.InkSecondary, 12f, bold: true, letterSpacing: 0.25f));
        ui.Line(8f);
    }

    private static Rect SettingsCardLine(ref Ui ui, float height)
    {
        var skin = ActiveSkin;
        bool light = SpicaKgTheme.IsLight;
        Rect card = ui.Line(height);
        if (light) ui.Shadow(card, 16f, skin.CardShadow, 10f, 3f);
        ui.Box(card, Outline(skin.CardFill, skin.CardBorder, 16f));
        return card;
    }

    private static Rect SettingsRowRect(in Rect card, float offsetY, float height)
        => new(card.X, card.Y + offsetY, card.W, height);

    private static void SettingsRowDivider(ref Ui ui, in Rect card, float offsetY)
    {
        var skin = ActiveSkin;
        ui.Hairline(card.X + SettingsPad, card.Y + offsetY, MathF.Max(0f, card.W - SettingsPad * 2f),
            vertical: false, skin.Divider);
    }

    private static void SettingsRowText(ref Ui ui, in Rect row, string title, string subtitle, float textW)
    {
        var skin = ActiveSkin;
        float x = row.X + SettingsPad;
        ui.TextFit(title, new Rect(x, row.Y + 13f, textW, 20f), Txt(skin.Ink, 13.5f, bold: true));
        ui.TextFit(subtitle, new Rect(x, row.Y + 34f, textW, 18f), Txt(skin.InkSecondary, 12f));
    }

    private static int SettingsPillChoice(ref Ui ui, in Rect row, bool wide, string inputId,
        ReadOnlySpan<string> labels, int selected, bool enabled, string title, string subtitle, out Rect control)
    {
        float controlW = ui.PillTabsWidth(labels);
        float textX = row.X + SettingsPad;
        control = wide
            ? new Rect(row.Right - SettingsPad - controlW, row.CenterY - 14f, controlW, 28f)
            : new Rect(textX, row.Y + 58f, controlW, 28f);
        float textW = wide
            ? MathF.Max(0f, control.X - 16f - textX)
            : MathF.Max(0f, row.W - SettingsPad * 2f);
        SettingsRowText(ref ui, row, title, subtitle, textW);
        using (ui.Column(control, gap: 0f))
        {
            if (enabled) return ui.PillTabs(inputId, labels, selected);
            using (ui.NoInteraction())
            using (ui.PushOpacity(0.55f))
                return ui.PillTabs(inputId, labels, selected);
        }
    }

    private void DrawStorageSection(ref Ui ui, SettingsSkin skin)
    {
        var store = _store;
        bool wide = ui.Context.VisibleRect.W >= 460f;
        float limitRowH = wide ? SettingsRowH : SettingsStackedRowH;
        float height = SettingsRowH * 3f + limitRowH;
        Rect card = SettingsCardLine(ref ui, height);
        float y = 0f;

        if (SettingsSwitchRow(ref ui, SettingsIdBase + 7, SettingsAnimIdBase + 7,
                SettingsRowRect(card, y, SettingsRowH),
                "封面缓存", "本地保存封面图片，减少重复下载", store.CoverCacheEnabled))
            ToggleCoverCache(ref ui);
        y += SettingsRowH;
        SettingsRowDivider(ref ui, card, y);

        DrawCacheLimitRow(ref ui, SettingsRowRect(card, y, limitRowH), wide, skin);
        y += limitRowH;
        SettingsRowDivider(ref ui, card, y);

        Rect cacheRow = SettingsRowRect(card, y, SettingsRowH);
        bool armed = ui.Context.Now - _settingsClearArmedAt < 3.0;
        if (armed) ui.Context.RequestWakeAt(_settingsClearArmedAt + 3.0);
        string cacheText = !store.CoverCacheEnabled
            ? (_settingsCache.Files > 0
                ? $"已关闭，仍有 {FormatCacheBytes(_settingsCache.Bytes)} 旧缓存"
                : "缓存已关闭")
            : _settingsCache.Files > 0
                ? $"占用 {FormatCacheBytes(_settingsCache.Bytes)} · {_settingsCache.Files} 个文件"
                : "暂无缓存文件";
        float textW = MathF.Max(0f, cacheRow.W - SettingsPad * 2f - SettingsButtonW - 16f);
        SettingsRowText(ref ui, cacheRow, "缓存占用", cacheText, textW);
        Rect clearRect = new(cacheRow.Right - SettingsPad - SettingsButtonW,
            cacheRow.CenterY - SettingsButtonH * 0.5f, SettingsButtonW, SettingsButtonH);
        if (SettingsButton(ref ui, SettingsIdBase + 10, clearRect, armed ? "确认清理" : "清理"))
        {
            if (armed)
            {
                int removed = _store.ClearCoverCache();
                _assets.ReleaseAllCovers();
                RefreshSettingsCacheUsage();
                _settingsCacheRefreshUntil = ui.Context.Now + 1.5;
                _settingsClearArmedAt = -10;
                ui.Notice(removed > 0 ? $"已清理 {removed} 个封面缓存文件" : "没有可清理的封面缓存");
            }
            else _settingsClearArmedAt = ui.Context.Now;
        }
        y += SettingsRowH;
        SettingsRowDivider(ref ui, card, y);

        Rect dataRow = SettingsRowRect(card, y, SettingsRowH);
        SettingsRowText(ref ui, dataRow, "数据目录", "打开本地数据文件夹", textW);
        Rect openRect = new(dataRow.Right - SettingsPad - SettingsButtonW,
            dataRow.CenterY - SettingsButtonH * 0.5f, SettingsButtonW, SettingsButtonH);
        if (SettingsButton(ref ui, SettingsIdBase + 11, openRect, "打开目录"))
        {
            if (LocalData.OpenDataDirectory() is { } error) ui.Notice(error);
        }
    }

    private void ToggleCoverCache(ref Ui ui)
    {
        if (!_store.CanConfigureCoverCache)
        {
            ui.Notice("当前音源不支持封面缓存设置");
            return;
        }
        bool next = !_store.CoverCacheEnabled;
        bool saved = _store.SetCoverCacheEnabled(next);
        _settingsClearArmedAt = -10;
        _assets.ReleaseAllCovers();
        RefreshSettingsCacheUsage();
        _settingsCacheRefreshUntil = ui.Context.Now + 1.5;
        string notice = next ? "已开启封面缓存" : "已关闭封面缓存并清理已有缓存";
        if (!saved) notice += "，但设置保存失败";
        ui.Notice(notice);
    }

    private void DrawCacheLimitRow(ref Ui ui, in Rect row, bool wide, SettingsSkin skin)
    {
        int currentLimit = _store.CoverCacheLimitMB;
        int shownLimit = _coverCacheLimitDragging ? _coverCacheLimitPreviewMB : currentLimit;
        const float LabelW = 62f;
        const float LabelGap = 12f;
        float trackW = wide ? 190f : MathF.Max(90f, row.W - SettingsPad * 2f - LabelW - LabelGap);
        float trackX = wide
            ? row.Right - SettingsPad - LabelW - LabelGap - trackW
            : row.X + SettingsPad;
        float controlCy = wide ? row.CenterY : row.Y + 72f;
        Rect limitHit = new(trackX - 10f, controlCy - 16f, trackW + 20f, 32f);
        var limitSt = ui.Action(SettingsIdBase + 8, limitHit, focusRadius: 16f, drawFocusRing: false);
        if (limitSt.Hovered || limitSt.Held) Interaction.SetCursor(ui.Context, CursorShape.ResizeH);
        if (limitSt.Held)
        {
            float t = Math.Clamp((ui.Context.Input.MouseX - trackX) / MathF.Max(1f, trackW), 0f, 1f);
            int steps = (CoverCacheMaxMB - CoverCacheMinMB) / CoverCacheStepMB;
            _coverCacheLimitPreviewMB = CoverCacheMinMB + (int)MathF.Round(t * steps) * CoverCacheStepMB;
            _coverCacheLimitDragging = true;
            shownLimit = _coverCacheLimitPreviewMB;
        }
        else if (_coverCacheLimitDragging)
        {
            _coverCacheLimitDragging = false;
            int commit = _coverCacheLimitPreviewMB;
            if (commit != currentLimit)
            {
                bool saved = _store.SetCoverCacheLimitMB(commit);
                RefreshSettingsCacheUsage();
                _settingsCacheRefreshUntil = ui.Context.Now + 1.5;
                string notice = $"缓存上限已设为 {FormatCacheLimit(commit)}";
                ui.Notice(saved ? notice : notice + "，但设置保存失败");
            }
            shownLimit = _store.CoverCacheLimitMB;
        }
        else if (limitSt.Focused && (ui.Context.Input.LeftPressedKey || ui.Context.Input.RightPressedKey))
        {
            int delta = ui.Context.Input.RightPressedKey ? CoverCacheStepMB : -CoverCacheStepMB;
            int next = Math.Clamp(currentLimit + delta, CoverCacheMinMB, CoverCacheMaxMB);
            if (next != currentLimit)
            {
                _store.SetCoverCacheLimitMB(next);
                RefreshSettingsCacheUsage();
                _settingsCacheRefreshUntil = ui.Context.Now + 1.5;
            }
            shownLimit = _store.CoverCacheLimitMB;
        }

        float textW = wide
            ? MathF.Max(0f, trackX - 16f - (row.X + SettingsPad))
            : MathF.Max(0f, row.W - SettingsPad * 2f);
        SettingsRowText(ref ui, row, "缓存上限", "超出后自动清理较旧文件", textW);

        var tok = ui.Theme.ResolvedTokens;
        float limitT = Math.Clamp((shownLimit - CoverCacheMinMB) / (float)(CoverCacheMaxMB - CoverCacheMinMB), 0f, 1f);
        float hoverT = MathF.Max(limitSt.HoverT, limitSt.PressT);
        float trackH = 4f + 2f * hoverT;
        var track = new Rect(trackX, controlCy - trackH * 0.5f, trackW, trackH);
        ui.Box(track, Fill(tok.Player.ProgressTrack, trackH * 0.5f));
        if (limitT > 0.001f)
            ui.Box(new Rect(trackX, track.Y, MathF.Max(trackH, trackW * limitT), trackH),
                Grad(skin.AccentA, skin.AccentB, trackH * 0.5f));

        float thumbX = trackX + trackW * limitT;
        float thumbR = 5f + 1.5f * limitSt.HoverT + 1f * limitSt.PressT;
        if (limitSt.HoverT > 0.01f || limitSt.Held)
            ui.FillCircle(thumbX, controlCy, thumbR + 5f,
                tok.Nav.ActiveIndicator.WithAlpha(0.14f + 0.10f * limitSt.HoverT));
        ui.FillCircle(thumbX, controlCy + 0.5f, thumbR + 1f, Color.Black.WithAlpha(SpicaKgTheme.IsLight ? 0.14f : 0.28f));
        ui.FillCircle(thumbX, controlCy, thumbR + 1.2f, tok.Nav.ActiveIndicator);
        ui.FillCircle(thumbX, controlCy, MathF.Max(0.5f, thumbR - 0.8f), tok.Player.Thumb);

        Rect valueRect = new(trackX + trackW + LabelGap, controlCy - 10f, LabelW, 20f);
        ui.Text(FormatCacheLimit(shownLimit), valueRect,
            Txt(skin.Ink, 12f, bold: true, alignX: 1f));
        if (limitSt.Focused)
            Interaction.DrawFocusRing(ui.Context, ref ui, new Rect(trackX - 6f, controlCy - 13f, trackW + 12f, 26f), 13f);
    }

    private static bool SettingsSwitchRow(ref Ui ui, int id, int animId, in Rect row,
        string title, string subtitle, bool on)
    {
        var skin = ActiveSkin;
        var st = ui.Action(id, row, focusRadius: 12f);
        if (st.HoverT > 0.01f)
            ui.Box(row.Inset(4f, 4f, 4f, 4f), Fill(Color.Lerp(Color.Transparent,
                SpicaKgTheme.Surface3.WithAlpha(0.55f), st.HoverT), 10f));
        float textW = MathF.Max(0f, row.W - SettingsPad * 2f - SettingsSwitchW - 16f);
        SettingsRowText(ref ui, row, title, subtitle, textW);
        var sw = new Rect(row.Right - SettingsPad - SettingsSwitchW, row.CenterY - SettingsSwitchH * 0.5f,
            SettingsSwitchW, SettingsSwitchH);
        SettingsSwitch(ref ui, animId, sw, on);
        return st.Clicked || st.Activated;
    }

    private static void SettingsSwitch(ref Ui ui, int animId, in Rect sw, bool on)
    {
        var tok = ui.Theme.ResolvedTokens;
        float t = ui.AnimValue(animId, on ? 1f : 0f, 0.08f);
        Color off = tok.Chip.Background;
        Color from = Color.Lerp(off, SpicaKgTheme.Accent, t);
        Color to = Color.Lerp(off, SpicaKgTheme.GradTo, t);
        Color rim = Color.Lerp(tok.Chip.Border, SpicaKgTheme.Accent, t);
        if (t > 0.01f)
            ui.Shadow(sw, sw.H * 0.5f, SpicaKgTheme.Accent.WithAlpha(0.22f * t), 3f, 1f);
        ui.Box(sw, new BoxStyle
        {
            Gradient = Gradient.Horizontal(from, to),
            Border = rim,
            BorderWidth = 1f,
            Radius = sw.H * 0.5f,
            Padding = 0f,
        });
        const float KnobRadius = 8f;
        float knobX = sw.X + 3f + KnobRadius + t * (sw.W - 6f - KnobRadius * 2f);
        ui.FillCircle(knobX, sw.CenterY + 0.5f, KnobRadius, Color.Black.WithAlpha(0.22f));
        ui.FillCircle(knobX, sw.CenterY, KnobRadius, Color.White);
    }

    private static bool SettingsButton(ref Ui ui, int id, in Rect r, string label, bool primary = false,
        bool enabled = true)
    {
        var skin = ActiveSkin;
        var tok = ui.Theme.ResolvedTokens;
        float radius = r.H * 0.5f;
        if (!enabled)
        {
            ui.Box(r, Outline(SpicaKgTheme.Surface2.WithAlpha(0.6f), skin.PanelBorder.WithAlpha(0.55f), radius));
            ui.Text(label, r, Txt(skin.InkMuted.WithAlpha(0.7f), 13f, bold: true, alignX: 0.5f));
            return false;
        }
        var st = ui.Action(id, r, focusRadius: radius);
        using (ui.PushTransform(r, 1f - 0.025f * st.PressT))
        {
            if (primary)
            {
                Color from = Color.Lerp(skin.AccentA, skin.AccentB, st.HoverT * 0.25f);
                Color to = Color.Lerp(skin.AccentB, skin.AccentA, st.HoverT * 0.15f);
                ui.Shadow(r, radius, SpicaKgTheme.Accent.WithAlpha(0.20f + 0.10f * st.HoverT), 4f, 1.5f);
                ui.Box(r, new BoxStyle
                {
                    Gradient = Gradient.Horizontal(from, to),
                    Border = Color.Transparent,
                    BorderWidth = 0f,
                    Radius = radius,
                    Padding = 0f,
                });
                ui.Text(label, r, Txt(Color.White, 13f, bold: true, alignX: 0.5f));
            }
            else
            {
                Color fill = Color.Lerp(SpicaKgTheme.Surface2, SpicaKgTheme.Surface3, st.HoverT);
                Color rim = Color.Lerp(skin.PanelBorder, tok.Chip.Border, st.HoverT * 0.5f);
                ui.Box(r, Outline(fill, rim, radius));
                ui.Text(label, r, Txt(skin.Ink, 13f, bold: true, alignX: 0.5f));
            }
        }
        return st.Clicked || st.Activated;
    }

    private static string FormatCacheBytes(long bytes)
    {
        if (bytes <= 0) return "0 MB";
        const double KB = 1024d;
        const double MB = KB * 1024d;
        const double GB = MB * 1024d;
        if (bytes >= GB) return $"{bytes / GB:0.0} GB";
        if (bytes >= MB) return $"{bytes / MB:0.0} MB";
        if (bytes >= KB) return $"{bytes / KB:0} KB";
        return $"{bytes} B";
    }

    private static string FormatCacheLimit(int limitMB)
    {
        if (limitMB < 1024) return $"{limitMB} MB";
        double gb = limitMB / 1024d;
        return Math.Abs(gb - Math.Round(gb)) < 0.001d ? $"{gb:0} GB" : $"{gb:0.#} GB";
    }
}
