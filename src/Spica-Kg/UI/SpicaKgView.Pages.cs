using System;
using System.Collections.Generic;
using Spica.Abstractions;
using Spica.Runtime;
using Spica.Widgets;
using SpicaKg.App;
using SpicaKg.Backend;

namespace SpicaKg.UI;


internal sealed partial class SpicaKgView
{
    private const float Card = 172f;
    private const float RailArrowSize = 34f;
    private const float RailArrowGap = 12f;
    private const int RailVisibleSlots = 7;
    internal const float ScrollBarOutset = Pad - 3f;

    private static readonly string[] FilterLabels = ["全部", "ACG", "华语", "纯音乐"];
    private static readonly string[] HistoryRangeLabels = ["全部", "今天", "昨天", "近7天", "近30天", "更早"];
    private static readonly string[] SearchKindLabels = ["歌曲", "歌单", "专辑", "歌手"];
    private static readonly string[] PlaylistSortLabels = ["默认", "歌名", "歌手", "专辑"];
    private static readonly string[] RecommendedSortLabels = ["推荐", "播放最多", "收藏最多"];
    private static readonly string[] ArtistTabLabels = ["歌曲", "专辑"];
    private static readonly string[] FmModeLabels = ["红心", "小众", "速览"];
    private static readonly string[] FmModeSubtitles =
    [
        "根据你的口味持续刷新",
        "给你一点不那么主流的惊喜",
        "切到更带劲的高能推荐频道",
    ];







    private void DrawDaily(ref Ui ui, in Rect c)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        _rows = s.Daily;
        var col = c.Inset(Pad, 18f, Pad, 12f);
        using (ui.Column(col, gap: SpicaKgTheme.Space.Md))
        {

            float actionW = ButtonWidth(ref ui, "播放全部", IconId.Play);
            Span<Rect> cells = stackalloc Rect[2];
            ui.Row(ui.Line(56f), SpicaKgTheme.Space.Lg,
                [SizeSpec.FillRemaining(), SizeSpec.Fixed(actionW)], cells);
            using (ui.Column(cells[0], gap: 0f))
            {
                ui.TextLine(s.DailyTitle, 22f, tok.BodyStrong.Color, SpicaKgTheme.Size.Inline, bold: true);
                ui.TextLine("根据口味每日更新", 12f, tok.Nav.SectionText, SpicaKgTheme.Size.Inline);
            }
            using (ui.Row(cells[1], gap: 0f))
            using (ui.Align(actionW, SpicaKgTheme.Size.Control, 1f, 0.5f))
            {
                if (Pressed(ui.PrimaryButton(PageIdBase + 4, "播放全部", IconId.Play)))
                {
                    if (s.FullDailyTracks.Length > 0) _store.PlayAll(s.FullDailyTracks, "每日推荐");
                    else ui.Notice("没有可播放的歌曲");
                }
            }


            if (s.HasGroups)
            {
                using (ui.Row(ui.Line(SpicaKgTheme.Size.Inline), gap: 0f))
                {
                    int filter = ui.PillTabs("daily-filter", FilterLabels, s.Filter);
                    if (filter != s.Filter)
                    {
                        s.Filter = filter;
                        s.RebuildVisible();
                        _daily.Scroll.Reset();
                    }
                }
            }

            Rect table = DrawSongTable(ref ui, _daily, s.Daily.Count, s.Daily.IndexOf(s.Playing), s.Daily.Selected, "没有匹配的歌曲");
            SongTable.ForwardWheel(ref ui, c, table, _daily);
        }
    }


    private Rect DrawSongTable(ref Ui ui, TableView view, int count, int active, int selected, string emptyText)
    {
        Rect r = ui.Remaining();
        if (r.H <= 60f) return r;
        _activeTable = view;
        return _songTable.Draw(ref ui, view, r, _state, _rows, count, active, selected, emptyText,
            allowAlbum: !ReferenceEquals(_rows, _state.AlbumSongs), _playlistManage, _batchSelected);
    }



    private static Rect ScrollPage(in Rect page, float height)
    {
        var body = page.Deflate(Pad, 0f).Inset(0f, 18f, 0f, 0f);
        return body.Take(body.W, height);
    }


    private static float ScrollViewHeight(in Rect page) => page.H - 30f - BarH - BarMargin - 10f;

    private const float RecommendedTagH = 28f;
    private const float RecommendedTagGapX = 8f;
    private const float RecommendedTagGapY = 6f;
    private readonly record struct RecommendedTagPill(string Label, float X, float Y, float W);

    private readonly List<RecommendedTagPill> _recommendedTagPills = new();
    private string[]? _recommendedTagSource;
    private float _recommendedTagWidth = -1f;
    private float _recommendedTagsHeight;

    internal static int DiscoverShelfColumns(SizeClass sizeClass)
        => sizeClass == SizeClass.Compact ? 5 : sizeClass == SizeClass.Wide ? 8 : 7;

    private const int DiscoverWashBase = AnimIdBase + 401;
    private const int DiscoverHeroCoverFadeId = DiscoverIdBase + 40;
    private const int DiscoverHeroSwapId = DiscoverIdBase + 41;
    private const int DiscoverHeroCoverId = DiscoverIdBase + 21;
    private const int DiscoverHeroPlayId = DiscoverIdBase + 20;
    private const int DiscoverHeroViewId = DiscoverIdBase + 22;
    private const int DiscoverHeroPrevId = DiscoverIdBase + 23;
    private const int DiscoverHeroNextId = DiscoverIdBase + 24;
    private const int DiscoverRefreshId = DiscoverIdBase + 60;
    private const int DiscoverBlindRerollId = DiscoverIdBase + 25;
    private const int DiscoverBlindPlayId = DiscoverIdBase + 26;
    private const int DiscoverNewSongPlayAllId = DiscoverIdBase + 27;
    private const int DiscoverAlbumPrevId = DiscoverIdBase + 28;
    private const int DiscoverAlbumNextId = DiscoverIdBase + 29;
    private const int DiscoverPlaylistPrevId = DiscoverIdBase + 30;
    private const int DiscoverPlaylistNextId = DiscoverIdBase + 31;
    private const int DiscoverPlaylistMoreId = DiscoverIdBase + 32;
    private const int DiscoverDetailBackId = DiscoverIdBase + 33;
    private const int DiscoverDetailPlayAllId = DiscoverIdBase + 34;

    private static readonly string[] DiscoverPlaylistTagLabels = ["精选", "流行", "伤感", "古风", "网络热歌"];
    private static readonly string[] DiscoverPlaylistTagValues = ["", "流行", "伤感", "古风", "网络"];

    private void DrawDiscover(ref Ui ui, in Rect c)
    {
        _activeTable = null;
        if (_state.DiscoverDetailOpen)
        {
            DrawDiscoverDetail(ref ui, c);
            return;
        }
        float viewH = ScrollViewHeight(c);
        using (ui.Column(ScrollPage(c, viewH), gap: 0f))
        using (ui.ScrollView("discover", viewH, _discoverContent, ScrollBarOutset)) { }
    }

    private void DrawDiscoverDetail(ref Ui ui, in Rect c)
    {
        var tok = ui.Theme.ResolvedTokens;
        ui.GradientRect(c, Gradient.Vertical(tok.Ambient.BackdropTop, tok.Ambient.BackdropBottom));
        float viewH = ScrollViewHeight(c);
        using (ui.Column(ScrollPage(c, viewH), gap: 0f))
        using (ui.ScrollView("discover-detail", viewH, _discoverDetailContent, ScrollBarOutset)) { }
    }

    private void DrawDiscoverContent(ref Ui ui)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        bool compact = ui.Context.SizeClass == SizeClass.Compact;
        bool wide = ui.Context.SizeClass == SizeClass.Wide;
        bool light = SpicaKgTheme.IsLight;
        Rect area = ui.Context.VisibleRect;
        float w = area.W;

        Rect head = ui.Line(34f);
        ui.TextFit("探索发现", new Rect(head.X, head.Y, MathF.Max(0f, head.W - 96f), head.H),
            Txt(tok.BodyStrong.Color, 23f, bold: true, letterSpacing: 0.2f));
        float refreshW = MathF.Max(74f, ui.MeasureText("换一批", SpicaKgTheme.ScaleFor(12f)) + 42f);
        var refresh = new Rect(head.Right - refreshW, head.CenterY - 14f, refreshW, 28f);
        if (DrawDiscoverGhostButton(ref ui, DiscoverRefreshId, refresh, "换一批", IconId.Repeat, 12f,
                bordered: true, light, tok))
        {
            if (s.DiscoverCards.Length > 1)
                s.DiscoverCardIndex = (Math.Clamp(s.DiscoverCardIndex, 0, s.DiscoverCards.Length - 1) + 1) % s.DiscoverCards.Length;
            if (s.DiscoverBlindBoxes.Length > 1)
            {
                s.DiscoverBlindBoxIndex = (Math.Clamp(s.DiscoverBlindBoxIndex, 0, s.DiscoverBlindBoxes.Length - 1) + 1)
                    % s.DiscoverBlindBoxes.Length;
                s.DiscoverBlindTagIndex = 0;
            }
        }

        bool hasCards = s.DiscoverCards.Length > 0;
        bool hasBlind = s.DiscoverBlindBoxes.Length > 0;
        if (hasCards || hasBlind)
        {
            ui.Line(16f);
            const float TopH = 320f;
            const float TopGap = 16f;
            float rightW = Math.Clamp(w * 0.35f, 300f, 360f);
            bool stacked = compact || w < rightW + 380f + TopGap;
            if (stacked)
            {
                if (hasCards) DrawDiscoverHero(ref ui, ui.Line(TopH), s);
                if (hasCards && hasBlind) ui.Line(TopGap);
                if (hasBlind) DrawDiscoverBlindBox(ref ui, ui.Line(TopH), s, compact);
            }
            else if (hasCards && hasBlind)
            {
                Span<Rect> cells = stackalloc Rect[2];
                ui.Row(ui.Line(TopH), TopGap, [SizeSpec.FillRemaining(), SizeSpec.Fixed(rightW)], cells);
                DrawDiscoverHero(ref ui, cells[0], s);
                DrawDiscoverBlindBox(ref ui, cells[1], s, compact);
            }
            else if (hasCards)
            {
                DrawDiscoverHero(ref ui, ui.Line(TopH), s);
            }
            else
            {
                DrawDiscoverBlindBox(ref ui, ui.Line(TopH), s, compact);
            }
        }

        if (s.DiscoverNewSongs.Length > 0) DrawDiscoverNewSongs(ref ui, s, compact, wide, tok, light);
        if (s.DiscoverAlbums.Length > 0) DrawDiscoverAlbums(ref ui, s, tok, light);
        if (s.Playlists.Length > 0) DrawDiscoverPlaylists(ref ui, s, tok, light);
        if (s.Ranks.Length > 0) DrawDiscoverRanks(ref ui, s, compact, wide, tok, light);

        ui.Line(16f);
    }

    private static bool DrawDiscoverGhostButton(ref Ui ui, int id, in Rect r, string label, IconId? icon,
        float fontSize, bool bordered, bool light, ThemeTokens tok)
    {
        var st = ui.Action(id, r, focusRadius: r.H * 0.5f);
        using (ui.PushTransform(r, 1f - 0.025f * st.PressT))
        {
            if (bordered)
            {
                Color fill = Color.Lerp(Color.Transparent, tok.Card.Background, st.HoverT);
                Color border = Color.Lerp(tok.Card.Border, SpicaKgTheme.LineStrong, st.HoverT);
                ui.Box(r, Outline(fill, border, r.H * 0.5f));
            }
            else if (st.HoverT > 0.01f)
            {
                ui.Box(r, Fill(tok.Nav.HoverBackground.MultiplyAlpha(st.HoverT), r.H * 0.5f));
            }
            Color baseInk = tok.Table.SecondaryText;
            Color ink = Color.Lerp(baseInk, tok.Table.RowText, st.HoverT);
            float scale = SpicaKgTheme.ScaleFor(fontSize);
            float tw = ui.MeasureText(label, scale);
            float iw = icon.HasValue ? 13f + (tw > 0f ? 5f : 0f) : 0f;
            float x = r.X + (r.W - tw - iw) * 0.5f;
            if (icon is { } glyph)
            {
                ui.Icon(glyph, new Rect(x, r.CenterY - 6.5f, 13f, 13f), ink);
                x += 18f;
            }
            ui.Text(label, new Rect(x, r.Y, tw + 1f, r.H), Txt(ink, fontSize));
        }
        return Pressed(st);
    }

    private static bool DrawDiscoverInlineAction(ref Ui ui, int id, in Rect r, string label, IconId icon,
        float fontSize, ThemeTokens tok, bool iconRight = false)
    {
        var st = ui.Action(id, r, focusRadius: r.H * 0.5f);
        if (st.HoverT > 0.01f)
            ui.Box(r, Fill(tok.Nav.HoverBackground.MultiplyAlpha(st.HoverT), r.H * 0.5f));
        Color ink = Color.Lerp(tok.Table.SecondaryText, tok.Table.RowText, st.HoverT);
        float scale = SpicaKgTheme.ScaleFor(fontSize);
        float tw = ui.MeasureText(label, scale);
        float total = tw + 4f + 12f;
        float x = r.X + (r.W - total) * 0.5f;
        if (iconRight)
        {
            ui.Text(label, new Rect(x, r.Y, tw + 1f, r.H), Txt(ink, fontSize));
            ui.Icon(icon, new Rect(x + tw + 4f, r.CenterY - 6f, 12f, 12f), ink);
        }
        else
        {
            ui.Icon(icon, new Rect(x, r.CenterY - 6f, 12f, 12f), ink);
            ui.Text(label, new Rect(x + 16f, r.Y, tw + 1f, r.H), Txt(ink, fontSize));
        }
        return Pressed(st);
    }

    private void DrawDiscoverHero(ref Ui ui, in Rect hero, PlayerState s)
    {
        var cards = s.DiscoverCards;
        if (cards.Length == 0) return;
        int active = Math.Clamp(s.DiscoverCardIndex, 0, cards.Length - 1);
        s.DiscoverCardIndex = active;
        var card = cards[active];
        var tracks = s.DiscoverCardTracksAt(active);
        bool light = SpicaKgTheme.IsLight;
        bool wide = ui.Context.SizeClass == SizeClass.Wide;
        string coverKey = card.Songs.Length > 0 ? card.Songs[0].Cover : "";
        var cover = coverKey.Length > 0 ? _ctx.Cover(coverKey, CoverRole.Hero) : null;
        var wash = HeroView.Wash(_assets, coverKey);
        var surface = HeroView.DrawSurface(ref ui, hero, DiscoverWashBase, light, wash, SpicaKgTheme.Radius.Hero);
        var tone = ColorTone.OnMedia(surface.BgB);
        Color ink = tone.Ink;
        Color dim = tone.InkDim;
        Color faint = tone.InkFaint;
        float swap = ui.KeyFade(DiscoverHeroSwapId, active, 0.28f);

        const float PadX = 20f;
        const float PadY = 16f;
        float innerX = hero.X + PadX;
        float innerW = MathF.Max(0f, hero.W - PadX * 2f);
        float top = hero.Y + PadY;

        const float TopRowH = 26f;
        float pagerW = 26f * 2f + 4f;
        float pillsW = MathF.Max(0f, innerW - pagerW - 10f);
        float scale12 = SpicaKgTheme.ScaleFor(12f);
        float pillsTotal = 0f;
        for (int i = 0; i < cards.Length; i++)
        {
            if (i > 0) pillsTotal += 2f;
            pillsTotal += ui.MeasureText(cards[i].Tab, scale12, 0f, bold: true) + 22f;
        }
        int pickedPill;
        if (pillsTotal > pillsW)
        {
            using (ui.Clip(new Rect(innerX, top, pillsW, TopRowH)))
                pickedPill = DrawDiscoverHeroPills(ref ui, cards, innerX, top, pillsW, active, light, ink, dim, scale12);
        }
        else
        {
            pickedPill = DrawDiscoverHeroPills(ref ui, cards, innerX, top, pillsW, active, light, ink, dim, scale12);
        }
        if (pickedPill >= 0) s.DiscoverCardIndex = pickedPill;

        float pagerX = innerX + innerW - pagerW;
        var prevRect = new Rect(pagerX, top, 26f, 26f);
        var nextRect = new Rect(pagerX + 30f, top, 26f, 26f);
        if (DrawDiscoverHeroStep(ref ui, DiscoverHeroPrevId, prevRect, IconId.ChevronLeft, ink, light))
            s.DiscoverCardIndex = (active - 1 + cards.Length) % cards.Length;
        if (DrawDiscoverHeroStep(ref ui, DiscoverHeroNextId, nextRect, IconId.ChevronRight, ink, light))
            s.DiscoverCardIndex = (active + 1) % cards.Length;

        float headY = top + TopRowH + 12f;
        const float HeadH = 30f;
        float titleScale = SpicaKgTheme.ScaleFor(21f);
        float playLabelW = ui.MeasureText("播放全部", SpicaKgTheme.ScaleFor(12f));
        float playW = playLabelW + 12f + 5f + 28f;
        float viewLabelW = ui.MeasureText("查看全部", SpicaKgTheme.ScaleFor(12f));
        float viewW = viewLabelW + 2f + 13f + 20f;
        float infoRight = innerX + innerW;
        var viewRect = new Rect(infoRight - viewW, headY, viewW, HeadH);
        var playRect = new Rect(viewRect.X - 4f - playW, headY, playW, HeadH);
        using (ui.PushOpacity(swap))
        {
            ui.TextFit(Kit.SingleLine(card.Title), new Rect(innerX, headY, MathF.Max(0f, playRect.X - 12f - innerX), HeadH),
                Txt(ink, 21f, bold: true, letterSpacing: 0.2f));
        }
        if (DrawDiscoverHeroGhost(ref ui, DiscoverHeroViewId, viewRect, "查看全部", ink, dim, light))
            s.OpenDiscoverDetail(card.Title, tracks);
        if (Pressed(Kit.HeroButton(ref ui, DiscoverHeroPlayId, playRect, "播放全部", enabled: true,
                icon: IconId.Play, fontSize: 12f)))
        {
            if (tracks.Length > 0) _store.PlayAll(tracks, card.Title);
            else ui.Notice("没有可播放的歌曲");
        }

        float bodyTop = headY + HeadH + 12f;
        float bodyH = MathF.Max(0f, hero.Bottom - PadY - bodyTop);
        float coverSize = MathF.Min(bodyH, wide ? 196f : 180f);
        var coverRect = new Rect(innerX, bodyTop + (bodyH - coverSize) * 0.5f, coverSize, coverSize);
        var coverSt = ui.Action(DiscoverHeroCoverId, coverRect, focusRadius: 14f);
        ui.Shadow(coverRect, 14f, light ? new Color(18, 22, 34, 64) : new Color(0, 0, 0, 110));
        bool coverFading = ui.CrossFadeImage(DiscoverHeroCoverFadeId, coverRect, cover, WidgetId.Hash(coverKey), 0.32f);
        if (!coverFading && cover is null)
            HeroView.DrawCoverPlaceholder(ref ui, coverRect, 14f, surface.BgA, surface.BgB, light, dim, 44f);
        if (coverSt.HoverT > 0.01f)
        {
            using (ui.ClipRounded(coverRect, 14f))
                ui.Box(coverRect, Fill(Color.Black.WithAlpha(0.46f * coverSt.HoverT), 14f));
            ui.Icon(IconId.Play, coverRect.Center(28f, 28f), Color.White.WithAlpha(coverSt.HoverT));
        }
        ui.Box(coverRect, Outline(Color.Transparent,
            light ? new Color(30, 30, 34, 20) : Color.White.WithAlpha(0.16f), 14f));
        if (Pressed(coverSt))
        {
            if (tracks.Length > 0) _store.PlayAll(tracks, card.Title);
            else ui.Notice("没有可播放的歌曲");
        }

        float tracksX = coverRect.Right + 20f;
        float tracksW = MathF.Max(0f, innerX + innerW - tracksX);
        int previews = Math.Min(5, tracks.Length);
        const float RowH = 40f;
        float listH = previews * RowH;
        float listY = bodyTop + (bodyH - listH) * 0.5f;
        using (ui.PushOpacity(swap))
        {
            for (int k = 0; k < previews; k++)
            {
                int track = tracks[k];
                if ((uint)track >= (uint)s.SongCount) continue;
                var row = new Rect(tracksX - 8f, listY + k * RowH, tracksW + 16f, RowH);
                if (!ui.IsVisible(row)) continue;
                DrawDiscoverHeroRow(ref ui, row, tracks, k, track, s[track], card.Title, ink, dim, faint, light);
            }
        }
    }

    private static int DrawDiscoverHeroPills(ref Ui ui, DiscoverCard[] cards, float innerX, float top,
        float pillsW, int active, bool light, in Color ink, in Color dim, float scale12)
    {
        float px = innerX;
        for (int i = 0; i < cards.Length; i++)
        {
            float pillW = ui.MeasureText(cards[i].Tab, scale12, 0f, bold: true) + 22f;
            if (px + pillW > innerX + pillsW) break;
            var pr = new Rect(px, top, pillW, 26f);
            var st = ui.Action(DiscoverIdBase + 100 + i, pr, focusRadius: 13f);
            bool on = i == active;
            if (on) ui.Box(pr, Fill(light ? new Color(30, 30, 34) : Color.White, 13f));
            else if (st.HoverT > 0.01f)
                ui.Box(pr, Fill(ink.WithAlpha((light ? 0.07f : 0.14f) * st.HoverT), 13f));
            Color pillInk = on ? (light ? Color.White : new Color(21, 21, 25)) : Color.Lerp(dim, ink, st.HoverT);
            ui.TextFit(cards[i].Tab, new Rect(pr.X + 11f, pr.Y, MathF.Max(0f, pr.W - 22f), pr.H),
                Txt(pillInk, 12f, bold: on));
            if (Pressed(st) && !on) return i;
            px += pillW + 2f;
        }
        return -1;
    }

    private static bool DrawDiscoverHeroStep(ref Ui ui, int id, in Rect r, IconId icon, in Color ink, bool light)
    {
        var st = ui.Action(id, r, focusRadius: 13f);
        using (ui.PushTransform(r, 1f - 0.06f * st.PressT))
        {
            Color fillBase = Color.White.WithAlpha(light ? 0.58f : 0.11f);
            Color fillHover = Color.White.WithAlpha(light ? 0.85f : 0.19f);
            Color border = light ? new Color(30, 30, 34, 24) : Color.White.WithAlpha(0.16f);
            ui.Box(r, Outline(Color.Lerp(fillBase, fillHover, st.HoverT), border, 13f));
            ui.Icon(icon, r.Center(13f, 13f), ink);
        }
        return Pressed(st);
    }

    private static bool DrawDiscoverHeroGhost(ref Ui ui, int id, in Rect r, string label, in Color ink,
        in Color dim, bool light)
    {
        var st = ui.Action(id, r, focusRadius: 15f);
        if (st.HoverT > 0.01f)
        {
            Color fill = Color.White.WithAlpha((light ? 0.58f : 0.11f) * st.HoverT);
            ui.Box(r, Fill(fill, 15f));
        }
        Color color = Color.Lerp(dim, ink, st.HoverT);
        float scale = SpicaKgTheme.ScaleFor(12f);
        float tw = ui.MeasureText(label, scale);
        float total = tw + 2f + 13f;
        float x = r.X + (r.W - total) * 0.5f;
        ui.Text(label, new Rect(x, r.Y, tw + 1f, r.H), Txt(color, 12f));
        ui.Icon(IconId.ChevronRight, new Rect(x + tw + 2f, r.CenterY - 6.5f, 13f, 13f), color);
        return Pressed(st);
    }

    private void DrawDiscoverHeroRow(ref Ui ui, in Rect row, int[] tracks, int index, int track, Song song,
        string source, in Color ink, in Color dim, in Color faint, bool light)
    {
        var s = _state;
        int rowId = DiscoverIdBase + 10 + index;
        var rowSt = ui.Action(rowId, row, focusRadius: 10f);
        bool active = track == s.Playing;
        if (active) ui.Box(row, Fill(Color.White.WithAlpha(light ? 0.72f : 0.17f), 10f));
        else if (rowSt.HoverT > 0.01f)
            ui.Box(row, Fill(Color.White.WithAlpha((light ? 0.48f : 0.10f) * rowSt.HoverT), 10f));

        float x = row.X + 8f;
        float right = row.Right - 8f;
        float cy = row.CenterY;
        var thumbRect = new Rect(x, cy - 14f, 28f, 28f);
        float addX = right - 24f;
        float likeX = addX - 8f - 24f;
        float durX = likeX - 8f - 34f;
        float mainX = thumbRect.Right + 8f;
        float mainW = MathF.Max(0f, durX - 8f - mainX);

        float reveal = active ? 1f : rowSt.HoverT;
        using (ui.PriorityOver(rowId))
        {
            var coverSt = ui.Action(Interaction.Mix(rowId, 3), thumbRect, focusRadius: 7f, drawFocusRing: false);
            DrawDiscoverThumb(ref ui, thumbRect, song.Cover, 7f, MathF.Max(reveal, coverSt.HoverT), active, s.IsPlaying, 13f);
            float titleW = ui.MeasureText(Kit.SingleLine(song.Title), SpicaKgTheme.ScaleFor(12.5f), 0f, bold: true);
            float titleMax = MathF.Min(titleW + 2f, mainW);
            var titleRect = new Rect(mainX, row.Y, titleMax, row.H);
            ui.TextFit(Kit.SingleLine(song.Title), titleRect, Txt(ink, 12.5f, bold: true));
            float artistX = titleRect.Right + 6f;
            float artistW = mainW - titleMax - 6f;
            if (artistW > 16f)
                ui.TextFit(Kit.SingleLine(song.Artist), new Rect(artistX, row.Y, artistW, row.H), Txt(dim, 11.5f));
            ui.TextTime(song.Duration, new Rect(durX, row.Y, 34f, row.H), Txt(faint, 11f, alignX: 1f));

            bool liked = s.IsLiked(track);
            var likeRect = new Rect(likeX, cy - 12f, 24f, 24f);
            var likeSt = DrawDiscoverRowAction(ref ui, Interaction.Mix(rowId, 1), likeRect,
                liked ? IconId.LikeFilled : IconId.Like, liked, reveal, 14f,
                liked ? SpicaKgTheme.Like : dim, liked ? SpicaKgTheme.Like : ink,
                light ? new Color(30, 30, 34, 26) : Color.White.WithAlpha(0.14f));
            var addRect = new Rect(addX, cy - 12f, 24f, 24f);
            var addSt = DrawDiscoverRowAction(ref ui, Interaction.Mix(rowId, 2), addRect, IconId.QueueAdd, false,
                reveal, 14f, dim, ink, light ? new Color(30, 30, 34, 26) : Color.White.WithAlpha(0.14f));

            if (Pressed(coverSt) || Pressed(rowSt))
            {
                if (active) _store.TogglePlay();
                else PlayDiscoverTrack(tracks, index, source);
            }
            else if (Pressed(likeSt)) _store.ToggleLike(track);
            else if (Pressed(addSt)) _store.AddToQueue(track);
        }
    }

    private void DrawDiscoverBlindBox(ref Ui ui, in Rect panel, PlayerState s, bool compact)
    {
        var boxes = s.DiscoverBlindBoxes;
        if (boxes.Length == 0) return;
        int boxIndex = Math.Clamp(s.DiscoverBlindBoxIndex, 0, boxes.Length - 1);
        s.DiscoverBlindBoxIndex = boxIndex;
        var tags = s.DiscoverBlindTagsAt(boxIndex);
        if (tags.Length == 0) return;
        int tagIndex = Math.Clamp(s.DiscoverBlindTagIndex, 0, tags.Length - 1);
        s.DiscoverBlindTagIndex = tagIndex;
        var tag = tags[tagIndex];
        var tracks = s.DiscoverBlindTracksAt(boxIndex, tagIndex);
        var tok = ui.Theme.ResolvedTokens;
        bool light = SpicaKgTheme.IsLight;

        ui.Box(panel, Outline(tok.Card.Background, tok.Card.Border, 22f));
        using (ui.ClipRounded(panel, 22f))
            ui.GlowEllipse(panel.Right, panel.Y, panel.W * 0.62f, panel.H * 0.55f, SpicaKgTheme.Soft);

        const float PadX = 18f;
        const float PadY = 16f;
        float innerX = panel.X + PadX;
        float innerW = MathF.Max(0f, panel.W - PadX * 2f);
        float headerY = panel.Y + PadY;
        const float HeaderH = 22f;
        ui.Icon(IconId.Sparkle, new Rect(innerX, headerY + 3.5f, 15f, 15f), SpicaKgTheme.Accent);
        ui.TextFit("曲风盲盒", new Rect(innerX + 21f, headerY, MathF.Max(0f, innerW - 100f), HeaderH),
            Txt(tok.BodyStrong.Color, 15f, bold: true, letterSpacing: 0.1f));

        float rerollW = MathF.Max(66f, ui.MeasureText("换一盒", SpicaKgTheme.ScaleFor(11.5f)) + 12f + 4f + 16f);
        var reroll = new Rect(panel.Right - PadX - rerollW, headerY - 2f, rerollW, 26f);
        var rerollSt = ui.Action(DiscoverBlindRerollId, reroll, focusRadius: 13f);
        if (rerollSt.HoverT > 0.01f)
            ui.Box(reroll, Fill(tok.Nav.HoverBackground.MultiplyAlpha(rerollSt.HoverT), 13f));
        Color rerollInk = Color.Lerp(tok.Nav.SectionText, tok.Table.RowText, rerollSt.HoverT);
        float rerollTextW = ui.MeasureText("换一盒", SpicaKgTheme.ScaleFor(11.5f));
        float rerollContentW = 12f + 4f + rerollTextW;
        float rerollX = reroll.X + (reroll.W - rerollContentW) * 0.5f;
        ui.Icon(IconId.Repeat, new Rect(rerollX, reroll.CenterY - 6f, 12f, 12f), rerollInk);
        ui.Text("换一盒", new Rect(rerollX + 16f, reroll.Y, rerollTextW + 1f, reroll.H),
            Txt(rerollInk, 11.5f));
        if (Pressed(rerollSt) && boxes.Length > 1)
        {
            s.DiscoverBlindBoxIndex = (boxIndex + 1) % boxes.Length;
            s.DiscoverBlindTagIndex = 0;
            return;
        }

        float tagsY = headerY + HeaderH + 10f;
        const float TagH = 25f;
        const float TagGap = 6f;
        float tagX = innerX;
        float tagY = tagsY;
        float tagScale = SpicaKgTheme.ScaleFor(11.5f);
        for (int i = 0; i < tags.Length; i++)
        {
            var label = BlindTagLabel(tags[i].Name);
            float tw = ui.MeasureText(label, tagScale) + 20f;
            if (tagX + tw > innerX + innerW && tagX > innerX)
            {
                tagX = innerX;
                tagY += TagH + TagGap;
            }
            var tr = new Rect(tagX, tagY, tw, TagH);
            var st = ui.Action(DiscoverIdBase + 110 + i, tr, focusRadius: 12.5f);
            bool on = i == tagIndex;
            if (on)
            {
                ui.Box(tr, Outline(SpicaKgTheme.Soft, SpicaKgTheme.Accent.WithAlpha(0.45f), 12.5f));
            }
            else if (st.HoverT > 0.01f)
            {
                ui.Box(tr, Fill(tok.Nav.HoverBackground.MultiplyAlpha(st.HoverT), 12.5f));
            }
            else
            {
                ui.Box(tr, Outline(Color.Transparent, tok.Card.Border, 12.5f));
            }
            Color tagInk = on ? SpicaKgTheme.Accent : Color.Lerp(tok.Table.SecondaryText, tok.Table.RowText, st.HoverT);
            ui.Text(label, tr, Txt(tagInk, 11.5f, bold: on, alignX: 0.5f));
            if (Pressed(st) && !on) s.DiscoverBlindTagIndex = i;
            tagX += tw + TagGap;
        }
        float tagsBottom = tagY + TagH;

        const float BtnH = 30f;
        float btnY = panel.Bottom - PadY - BtnH;
        float dividerY = btnY - 10f;
        ui.Hairline(innerX, dividerY, innerW, vertical: false, tok.Divider);

        float listX = panel.X + 12f;
        float listW = MathF.Max(0f, panel.W - 24f);
        float listTop = tagsBottom + 10f;
        float listBottom = dividerY - 8f;
        int cols = compact ? 2 : 1;
        const float RowH = 38f;
        const float ColGap = 16f;
        const float RowGap = 1f;
        int rows = (tags.Length + cols - 1) / cols;
        float listH = rows * RowH + Math.Max(0, rows - 1) * RowGap;
        float firstY = listTop + MathF.Max(0f, (listBottom - listTop - listH) * 0.5f);
        float colW = (listW - (cols - 1) * ColGap) / cols;
        int shown = Math.Min(4, tags.Length);
        for (int k = 0; k < shown; k++)
        {
            int track = k < tracks.Length ? tracks[k] : -1;
            if ((uint)track >= (uint)s.SongCount) continue;
            int c = cols == 2 ? k % 2 : 0;
            int r = cols == 2 ? k / 2 : k;
            var row = new Rect(listX + c * (colW + ColGap), firstY + r * (RowH + RowGap), colW, RowH);
            if (!ui.IsVisible(row)) continue;
            DrawDiscoverBlindRow(ref ui, row, k, tracks, track, s[track], tag.Name, s, tok, light);
        }

        var btnRect = new Rect(innerX, btnY, innerW, BtnH);
        var playSt = ui.Action(DiscoverBlindPlayId, btnRect, focusRadius: 15f);
        using (ui.PushTransform(btnRect, 1f - 0.025f * playSt.PressT))
        {
            Color fill = Color.Lerp(SpicaKgTheme.Soft, SpicaKgTheme.Accent, playSt.HoverT);
            Color border = Color.Lerp(SpicaKgTheme.Accent.WithAlpha(0.45f), Color.Transparent, playSt.HoverT);
            ui.Box(btnRect, Outline(fill, border, 15f));
            Color btnInk = Color.Lerp(SpicaKgTheme.Accent, Color.White, playSt.HoverT);
            float labelScale = SpicaKgTheme.ScaleFor(11.5f);
            float tw = ui.MeasureText("播放该曲风", labelScale);
            float total = 11f + 4f + tw;
            float bx = btnRect.X + (btnRect.W - total) * 0.5f;
            ui.Icon(IconId.Play, new Rect(bx, btnRect.CenterY - 5.5f, 11f, 11f), btnInk);
            ui.Text("播放该曲风", new Rect(bx + 15f, btnRect.Y, tw + 1f, btnRect.H), Txt(btnInk, 11.5f, bold: true));
        }
        if (Pressed(playSt))
        {
            if (tracks.Length > 0) _store.PlayAll(tracks, "盲盒 · " + tag.Name);
            else ui.Notice("没有可播放的歌曲");
        }
    }

    private static ReadOnlySpan<char> BlindTagLabel(string name)
    {
        int at = name.IndexOf(" · ", StringComparison.Ordinal);
        return at > 0 ? name.AsSpan(0, at) : name.AsSpan();
    }

    private void DrawDiscoverBlindRow(ref Ui ui, in Rect row, int index, int[] tracks, int track, Song song,
        string tagName, PlayerState s, ThemeTokens tok, bool light)
    {
        int rowId = Interaction.Mix(DiscoverIdBase + 130, index);
        var rowSt = ui.Action(rowId, row, focusRadius: 9f);
        bool active = track == s.Playing;
        if (active) ui.Box(row, Fill(SpicaKgTheme.Soft, 9f));
        else if (rowSt.HoverT > 0.01f)
            ui.Box(row, Fill(tok.Nav.HoverBackground.MultiplyAlpha(rowSt.HoverT), 9f));

        float x = row.X + 7f;
        float right = row.Right - 7f;
        float cy = row.CenterY;
        var thumbRect = new Rect(x, cy - 14f, 28f, 28f);
        float addX = right - 24f;
        float likeX = addX - 6f - 24f;
        float durX = likeX - 6f - 34f;
        float infoX = thumbRect.Right + 6f;
        float infoW = MathF.Max(0f, durX - 6f - infoX);

        float reveal = active ? 1f : rowSt.HoverT;
        using (ui.PriorityOver(rowId))
        {
            var coverSt = ui.Action(Interaction.Mix(rowId, 3), thumbRect, focusRadius: 7f, drawFocusRing: false);
            DrawDiscoverThumb(ref ui, thumbRect, song.Cover, 7f, MathF.Max(reveal, coverSt.HoverT), active, s.IsPlaying, 13f);
            Color titleInk = active ? tok.Nav.ActiveIndicator : tok.Table.RowText;
            ui.TextFit(Kit.SingleLine(song.Title), new Rect(infoX, row.Y + 3f, infoW, 17f), Txt(titleInk, 12.5f, bold: true));
            ui.TextFit(Kit.SingleLine(song.Artist), new Rect(infoX, row.Y + 20f, infoW, 15f), Txt(tok.Table.SecondaryText, 11f));
            ui.TextTime(song.Duration, new Rect(durX, row.Y, 34f, row.H),
                Txt(tok.Nav.SectionText, 10.5f, alignX: 1f));

            bool liked = s.IsLiked(track);
            var likeSt = DrawDiscoverRowAction(ref ui, Interaction.Mix(rowId, 1),
                new Rect(likeX, cy - 13f, 26f, 26f), liked ? IconId.LikeFilled : IconId.Like, liked, reveal, 14f,
                liked ? SpicaKgTheme.Like : tok.Nav.SectionText, liked ? SpicaKgTheme.Like : tok.Table.RowText,
                SpicaKgTheme.Surface3);
            var addSt = DrawDiscoverRowAction(ref ui, Interaction.Mix(rowId, 2),
                new Rect(addX, cy - 13f, 26f, 26f), IconId.QueueAdd, false, reveal, 14f,
                tok.Nav.SectionText, tok.Table.RowText, SpicaKgTheme.Surface3);

            if (Pressed(coverSt) || Pressed(rowSt))
            {
                if (active) _store.TogglePlay();
                else PlayDiscoverTrack(tracks, index, "盲盒 · " + tagName);
            }
            else if (Pressed(likeSt)) _store.ToggleLike(track);
            else if (Pressed(addSt)) _store.AddToQueue(track);
        }
    }

    private void DrawDiscoverNewSongs(ref Ui ui, PlayerState s, bool compact, bool wide, ThemeTokens tok, bool light)
    {
        var groups = s.DiscoverNewSongs;
        ui.Line(26f);
        Rect head = ui.Line(28f);
        float titleW = ui.MeasureText("新歌速递", SpicaKgTheme.ScaleFor(17f), 0.1f, bold: true) + 1f;
        ui.Text("新歌速递", head.Take(titleW, head.H), Txt(tok.BodyStrong.Color, 17f, bold: true, letterSpacing: 0.1f));

        int tab = Math.Clamp(s.DiscoverNewSongTab, 0, groups.Length - 1);
        s.DiscoverNewSongTab = tab;
        float playW = ui.MeasureText("播放全部", SpicaKgTheme.ScaleFor(12f)) + 4f + 12f + 16f;
        var playRect = new Rect(head.Right - playW, head.CenterY - 13f, playW, 26f);
        float tabsRight = playRect.X - 8f;
        float tx = head.X + titleW + 14f;
        float tabScale = SpicaKgTheme.ScaleFor(12f);
        for (int i = 0; i < groups.Length; i++)
        {
            float tw = ui.MeasureText(groups[i].Label, tabScale) + 20f;
            if (tx + tw > tabsRight) break;
            var tr = new Rect(tx, head.CenterY - 13f, tw, 26f);
            var st = ui.Action(DiscoverIdBase + 150 + i, tr, focusRadius: 13f);
            bool on = i == tab;
            if (on) ui.Box(tr, Outline(tok.Card.Background, tok.Card.Border, 13f));
            else if (st.HoverT > 0.01f)
                ui.Box(tr, Fill(tok.Nav.HoverBackground.MultiplyAlpha(st.HoverT), 13f));
            Color ink = on ? tok.Table.RowText : Color.Lerp(tok.Table.SecondaryText, tok.Table.RowText, st.HoverT);
            ui.Text(groups[i].Label, tr, Txt(ink, 12f, bold: on, alignX: 0.5f));
            if (Pressed(st) && !on)
            {
                s.DiscoverNewSongTab = i;
                tab = i;
            }
            tx += tw + 2f;
        }
        var currentTracks = s.DiscoverNewSongTracksAt(tab);
        if (DrawDiscoverInlineAction(ref ui, DiscoverNewSongPlayAllId, playRect, "播放全部", IconId.Play, 12f, tok))
        {
            if (currentTracks.Length > 0) _store.PlayAll(currentTracks, "新歌速递");
            else ui.Notice("没有可播放的歌曲");
        }
        ui.Line(8f);

        var current = groups[tab];
        int cols = wide ? 3 : 2;
        int rows = (current.Songs.Length + cols - 1) / cols;
        const float RowH = 54f;
        const float ColGap = 8f;
        const float RowGap = 2f;
        Rect grid = ui.Line(rows * RowH + Math.Max(0, rows - 1) * RowGap);
        float cellW = (grid.W - ColGap * (cols - 1)) / cols;
        for (int index = 0; index < current.Songs.Length; index++)
        {
            int track = index < currentTracks.Length ? currentTracks[index] : -1;
            if ((uint)track >= (uint)s.SongCount) continue;
            int c = index % cols;
            int r = index / cols;
            var row = new Rect(grid.X + c * (cellW + ColGap), grid.Y + r * (RowH + RowGap), cellW, RowH);
            if (!ui.IsVisible(row)) continue;
            DrawDiscoverNewSongRow(ref ui, row, currentTracks, index, track, s[track], current.Label, s, tok);
        }
    }

    private void DrawDiscoverNewSongRow(ref Ui ui, in Rect row, int[] tracks, int index, int track, Song song,
        string source, PlayerState s, ThemeTokens tok)
    {
        int rowId = Interaction.Mix(DiscoverIdBase + 160, index);
        var rowSt = ui.Action(rowId, row, focusRadius: 12f);
        bool active = track == s.Playing;
        if (active) ui.Box(row, Grad(SpicaKgTheme.Soft, SpicaKgTheme.SoftClear, 12f));
        else if (rowSt.HoverT > 0.01f)
            ui.Box(row, Fill(tok.Nav.HoverBackground.MultiplyAlpha(rowSt.HoverT), 12f));

        float x = row.X + 8f;
        float right = row.Right - 8f;
        float cy = row.CenterY;
        var coverRect = new Rect(x, cy - 19f, 38f, 38f);
        float addX = right - 26f;
        float likeX = addX - 10f - 26f;
        float durX = likeX - 10f - 42f;
        float infoX = coverRect.Right + 10f;
        float infoW = MathF.Max(0f, durX - 10f - infoX);

        float reveal = active ? 1f : rowSt.HoverT;
        using (ui.PriorityOver(rowId))
        {
            var coverSt = ui.Action(Interaction.Mix(rowId, 3), coverRect, focusRadius: 9f, drawFocusRing: false);
            DrawDiscoverThumb(ref ui, coverRect, song.Cover, 9f, MathF.Max(reveal, coverSt.HoverT), active, s.IsPlaying, 14f);
            Color titleInk = active ? tok.Nav.ActiveIndicator : tok.Table.RowText;
            ui.TextFit(Kit.SingleLine(song.Title), new Rect(infoX, row.Y + 8f, infoW, 18f), Txt(titleInk, 13f, bold: true));
            string artistText = Kit.SingleLine(song.Artist);
            string albumText = Kit.SingleLine(song.Album);
            var sub = new TextBuffer(ui.Context, artistText.Length + albumText.Length + 8);
            sub.Append(artistText);
            if (albumText.Length > 0)
            {
                sub.Append(" · ");
                sub.Append(albumText);
            }
            ui.TextFit(sub.Text, new Rect(infoX, row.Y + 27f, infoW, 16f), Txt(tok.Table.SecondaryText, 11.5f));
            ui.TextTime(song.Duration, new Rect(durX, row.Y, 42f, row.H),
                Txt(tok.Nav.SectionText, 11f, alignX: 1f));

            bool liked = s.IsLiked(track);
            var likeSt = DrawDiscoverRowAction(ref ui, Interaction.Mix(rowId, 1),
                new Rect(likeX, cy - 13f, 26f, 26f), liked ? IconId.LikeFilled : IconId.Like, liked, reveal, 14f,
                liked ? SpicaKgTheme.Like : tok.Nav.SectionText, liked ? SpicaKgTheme.Like : tok.Table.RowText,
                SpicaKgTheme.Surface3);
            var addSt = DrawDiscoverRowAction(ref ui, Interaction.Mix(rowId, 2),
                new Rect(addX, cy - 13f, 26f, 26f), IconId.QueueAdd, false, reveal, 14f,
                tok.Nav.SectionText, tok.Table.RowText, SpicaKgTheme.Surface3);

            if (Pressed(coverSt) || Pressed(rowSt))
            {
                if (active) _store.TogglePlay();
                else PlayDiscoverTrack(tracks, index, source);
            }
            else if (Pressed(likeSt)) _store.ToggleLike(track);
            else if (Pressed(addSt)) _store.AddToQueue(track);
        }
    }

    private void DrawDiscoverAlbums(ref Ui ui, PlayerState s, ThemeTokens tok, bool light)
    {
        var albums = s.DiscoverAlbums;
        ui.Line(26f);
        Rect head = ui.Line(28f);
        float titleW = ui.MeasureText("新碟上架", SpicaKgTheme.ScaleFor(17f), 0.1f, bold: true) + 1f;
        ui.Text("新碟上架", head.Take(titleW, head.H), Txt(tok.BodyStrong.Color, 17f, bold: true, letterSpacing: 0.1f));

        int cols = DiscoverShelfColumns(ui.Context.SizeClass);
        const float Gap = 16f;
        float cardW = MathF.Max(80f, (head.W - Gap * (cols - 1)) / cols);
        float maxOffset = MathF.Max(0f, albums.Length * (cardW + Gap) - Gap - head.W);
        _discoverAlbumShelfTarget = Math.Clamp(_discoverAlbumShelfTarget, 0f, maxOffset);
        float step = cols * (cardW + Gap);
        var next = new Rect(head.Right - 26f, head.CenterY - 13f, 26f, 26f);
        var prev = new Rect(next.X - 4f - 26f, head.CenterY - 13f, 26f, 26f);
        if (DrawDiscoverShelfArrow(ref ui, DiscoverAlbumPrevId, prev, IconId.ChevronLeft,
                _discoverAlbumShelfTarget > 0.5f))
            _discoverAlbumShelfTarget = MathF.Max(0f, _discoverAlbumShelfTarget - step);
        if (DrawDiscoverShelfArrow(ref ui, DiscoverAlbumNextId, next, IconId.ChevronRight,
                _discoverAlbumShelfTarget < maxOffset - 0.5f))
            _discoverAlbumShelfTarget = MathF.Min(maxOffset, _discoverAlbumShelfTarget + step);
        _discoverAlbumShelfTarget = MathF.Min(_discoverAlbumShelfTarget, maxOffset);
        ui.Line(8f);

        float coverSize = cardW;
        const float TextH = 44f;
        Rect shelf = ui.Line(coverSize + TextH + 2f);
        if (!ui.Context.MeasureOnly && ui.Hit(shelf))
        {
            float wheel = ui.Context.Input.WheelPixelsX;
            if (MathF.Abs(wheel) > 0.01f)
                _discoverAlbumShelfTarget = Math.Clamp(_discoverAlbumShelfTarget + wheel, 0f, maxOffset);
        }
        float offset = Math.Clamp(ui.AnimValue(AnimIdBase + 450, _discoverAlbumShelfTarget, 0.10f), 0f, maxOffset);
        using (ui.Clip(shelf))
        {
            for (int i = 0; i < albums.Length; i++)
            {
                float x = shelf.X + i * (cardW + Gap) - offset;
                if (x + cardW < shelf.X - 8f || x > shelf.Right + 8f) continue;
                var card = new Rect(x, shelf.Y, cardW, coverSize + TextH);
                if (!ui.IsVisible(card)) continue;
                var album = albums[i];
                var st = ui.Action(DiscoverIdBase + 200 + i, card, focusRadius: 14f);
                float hover = st.HoverT;
                var coverRect = new Rect(x, shelf.Y + 1f, coverSize, coverSize);
                ui.Shadow(coverRect, 12f, tok.Card.Shadow.MultiplyAlpha(0.55f + 0.35f * hover));
                if (album.Cover.Length > 0 && _ctx.Cover(album.Cover, CoverRole.Card) is { } img)
                {
                    ui.Image(img, coverRect);
                }
                else
                {
                    ui.Box(coverRect, Fill(SpicaKgTheme.Surface2, 12f));
                    ui.Icon(IconId.Music, coverRect.Center(32f, 32f), tok.Nav.SectionText);
                }
                ui.TextFit(Kit.SingleLine(album.Name), new Rect(x + 1f, coverRect.Bottom + 9f, MathF.Max(0f, cardW - 2f), 18f),
                    Txt(Color.Lerp(tok.Table.RowText, SpicaKgTheme.Accent, hover), 13f, bold: true));
                string artistText = Kit.SingleLine(album.Artist);
                var sub = new TextBuffer(ui.Context, artistText.Length + 16);
                sub.Append(artistText);
                if (album.PublishDate.Length >= 7)
                {
                    sub.Append(" · ");
                    sub.Append(album.PublishDate.AsSpan(0, 7));
                }
                else if (album.PublishDate.Length > 0)
                {
                    sub.Append(" · ");
                    sub.Append(album.PublishDate);
                }
                ui.TextFit(sub.Text, new Rect(x + 1f, coverRect.Bottom + 28f, MathF.Max(0f, cardW - 2f), 16f),
                    Txt(tok.Table.SecondaryText, 11.5f));
                if (Pressed(st)) _store.OpenAlbum(album.Id);
            }
        }
    }

    private void DrawDiscoverPlaylists(ref Ui ui, PlayerState s, ThemeTokens tok, bool light)
    {
        string selectedTag = s.DiscoverPlaylistTag;
        int selected = Array.IndexOf(DiscoverPlaylistTagValues, selectedTag);
        if (selected < 0)
        {
            selected = 0;
            selectedTag = "";
            s.DiscoverPlaylistTag = "";
        }
        _discoverVisiblePlaylists.Clear();
        string filter = DiscoverPlaylistTagValues[selected];
        for (int i = 0; i < s.Playlists.Length; i++)
        {
            var p = s.Playlists[i];
            if (filter.Length > 0 && Array.IndexOf(p.Tags, filter) < 0) continue;
            _discoverVisiblePlaylists.Add(p);
        }
        if (!string.Equals(_discoverPlaylistShelfTag, filter, StringComparison.Ordinal))
        {
            _discoverPlaylistShelfTag = filter;
            _discoverPlaylistShelfTarget = 0f;
        }

        ui.Line(26f);
        Rect head = ui.Line(28f);
        float titleW = ui.MeasureText("推荐歌单", SpicaKgTheme.ScaleFor(17f), 0.1f, bold: true) + 1f;
        ui.Text("推荐歌单", head.Take(titleW, head.H), Txt(tok.BodyStrong.Color, 17f, bold: true, letterSpacing: 0.1f));

        int cols = DiscoverShelfColumns(ui.Context.SizeClass);
        const float Gap = 16f;
        float cardW = MathF.Max(80f, (head.W - Gap * (cols - 1)) / cols);
        int count = _discoverVisiblePlaylists.Count;
        float maxOffset = MathF.Max(0f, count * (cardW + Gap) - Gap - head.W);
        _discoverPlaylistShelfTarget = Math.Clamp(_discoverPlaylistShelfTarget, 0f, maxOffset);
        float step = cols * (cardW + Gap);
        var next = new Rect(head.Right - 26f, head.CenterY - 13f, 26f, 26f);
        var prev = new Rect(next.X - 4f - 26f, head.CenterY - 13f, 26f, 26f);
        float moreW = MathF.Max(58f, ui.MeasureText("更多", SpicaKgTheme.ScaleFor(12f)) + 4f + 12f + 16f);
        var more = new Rect(prev.X - 4f - moreW, head.CenterY - 13f, moreW, 26f);
        if (DrawDiscoverInlineAction(ref ui, DiscoverPlaylistMoreId, more, "更多", IconId.ChevronRight, 12f, tok,
                iconRight: true))
            s.Page = Page.RecommendedPlaylists;
        if (DrawDiscoverShelfArrow(ref ui, DiscoverPlaylistPrevId, prev, IconId.ChevronLeft,
                _discoverPlaylistShelfTarget > 0.5f))
            _discoverPlaylistShelfTarget = MathF.Max(0f, _discoverPlaylistShelfTarget - step);
        if (DrawDiscoverShelfArrow(ref ui, DiscoverPlaylistNextId, next, IconId.ChevronRight,
                _discoverPlaylistShelfTarget < maxOffset - 0.5f))
            _discoverPlaylistShelfTarget = MathF.Min(maxOffset, _discoverPlaylistShelfTarget + step);
        _discoverPlaylistShelfTarget = MathF.Min(_discoverPlaylistShelfTarget, maxOffset);

        float tagsRight = more.X - 8f;
        float tx = head.X + titleW + 14f;
        float tabScale = SpicaKgTheme.ScaleFor(12f);
        for (int i = 0; i < DiscoverPlaylistTagLabels.Length; i++)
        {
            float tw = ui.MeasureText(DiscoverPlaylistTagLabels[i], tabScale) + 20f;
            if (tx + tw > tagsRight) break;
            var tr = new Rect(tx, head.CenterY - 13f, tw, 26f);
            var st = ui.Action(DiscoverIdBase + 170 + i, tr, focusRadius: 13f);
            bool on = i == selected;
            if (on) ui.Box(tr, Outline(tok.Card.Background, tok.Card.Border, 13f));
            else if (st.HoverT > 0.01f)
                ui.Box(tr, Fill(tok.Nav.HoverBackground.MultiplyAlpha(st.HoverT), 13f));
            Color ink = on ? tok.Table.RowText : Color.Lerp(tok.Table.SecondaryText, tok.Table.RowText, st.HoverT);
            ui.Text(DiscoverPlaylistTagLabels[i], tr, Txt(ink, 12f, bold: on, alignX: 0.5f));
            if (Pressed(st) && !on) s.DiscoverPlaylistTag = DiscoverPlaylistTagValues[i];
            tx += tw + 2f;
        }
        ui.Line(8f);

        float coverSize = cardW;
        const float TextH = 44f;
        Rect shelf = ui.Line(coverSize + TextH + 2f);
        if (!ui.Context.MeasureOnly && ui.Hit(shelf))
        {
            float wheel = ui.Context.Input.WheelPixelsX;
            if (MathF.Abs(wheel) > 0.01f)
                _discoverPlaylistShelfTarget = Math.Clamp(_discoverPlaylistShelfTarget + wheel, 0f, maxOffset);
        }
        if (count == 0)
        {
            ui.Text("暂无该标签歌单", shelf.Take(shelf.W, 44f), Txt(tok.Nav.SectionText, 13f, alignX: 0.5f));
            return;
        }
        float offset = Math.Clamp(ui.AnimValue(AnimIdBase + 451, _discoverPlaylistShelfTarget, 0.10f), 0f, maxOffset);
        using (ui.Clip(shelf))
        {
            for (int i = 0; i < count; i++)
            {
                float x = shelf.X + i * (cardW + Gap) - offset;
                if (x + cardW < shelf.X - 8f || x > shelf.Right + 8f) continue;
                var card = new Rect(x, shelf.Y, cardW, coverSize + TextH);
                if (!ui.IsVisible(card)) continue;
                var p = _discoverVisiblePlaylists[i];
                int cardId = DiscoverIdBase + 300 + i;
                var st = ui.Action(cardId, card, focusRadius: 15f);
                float hover = st.HoverT;
                var coverRect = new Rect(x, shelf.Y + 1f, coverSize, coverSize);
                ui.Shadow(coverRect, 13f, tok.Card.Shadow.MultiplyAlpha(0.55f + 0.35f * hover));
                string coverKey = _ctx.PlaylistCoverSource(s, p);
                if (coverKey.Length > 0 && _ctx.Cover(coverKey, CoverRole.Card) is { } img)
                {
                    ui.Image(img, coverRect);
                }
                else
                {
                    PlaylistCard.DrawPlaceholder(ref ui, coverRect, p, 13f);
                }

                bool quick = false;
                var fab = new Rect(coverRect.Right - 42f, coverRect.Bottom - 42f, 34f, 34f);
                using (ui.PriorityOver(cardId))
                {
                    var fabSt = ui.Action(Interaction.Mix(cardId, 5), fab, focusRadius: 17f);
                    float alpha = MathF.Max(hover, fabSt.HoverT);
                    if (alpha > 0.01f)
                    {
                        float scale = 0.86f + 0.14f * alpha - 0.05f * fabSt.PressT + 0.06f * fabSt.HoverT;
                        using (ui.PushTransform(fab, scale))
                        {
                            ui.Shadow(fab, 17f, SpicaKgTheme.Accent.WithAlpha(0.38f * alpha));
                            ui.Box(fab, Fill(SpicaKgTheme.Accent.WithAlpha(alpha), 17f));
                            ui.Icon(IconId.Play, fab.Center(14f, 14f), Color.White.WithAlpha(alpha));
                        }
                    }
                    quick = Pressed(fabSt);
                }
                ui.TextFit(Kit.SingleLine(p.Name), new Rect(x + 1f, coverRect.Bottom + 9f, MathF.Max(0f, cardW - 2f), 18f),
                    Txt(Color.Lerp(tok.Table.RowText, SpicaKgTheme.Accent, hover), 13f, bold: true));
                string ownerText = Kit.SingleLine(p.Owner);
                var sub = new TextBuffer(ui.Context, ownerText.Length + 24);
                sub.Append(ownerText);
                if (p.Plays > 0)
                {
                    sub.Append(" · ");
                    sub.Append(FormatCount(p.Plays));
                    sub.Append(" 播放");
                }
                ui.TextFit(sub.Text, new Rect(x + 1f, coverRect.Bottom + 28f, MathF.Max(0f, cardW - 2f), 16f),
                    Txt(tok.Table.SecondaryText, 11.5f));
                if (quick) _store.OpenPlaylist(p, play: true);
                else if (Pressed(st)) _store.OpenPlaylist(p);
            }
        }
    }

    private static bool DrawDiscoverShelfArrow(ref Ui ui, int id, in Rect r, IconId icon, bool enabled)
    {
        var tok = ui.Theme.ResolvedTokens;
        var st = ui.Action(id, r, focusable: enabled, focusRadius: r.H * 0.5f);
        using (ui.PushTransform(r, 1f - 0.06f * st.PressT))
        {
            Color fill = Color.Lerp(Color.Transparent, tok.Card.Background, st.HoverT);
            Color border = Color.Lerp(tok.Card.Border, SpicaKgTheme.LineStrong, st.HoverT);
            ui.Box(r, Outline(fill, border, r.H * 0.5f));
            Color ink = Color.Lerp(tok.Table.SecondaryText, tok.Table.RowText, st.HoverT);
            ui.Icon(icon, r.Center(14f, 14f), enabled ? ink : ink.WithAlpha(0.30f));
        }
        return enabled && Pressed(st);
    }

    private void DrawDiscoverRanks(ref Ui ui, PlayerState s, bool compact, bool wide, ThemeTokens tok, bool light)
    {
        var ranks = s.Ranks;
        ui.Line(26f);
        Rect head = ui.Line(28f);
        float titleW = ui.MeasureText("榜单精选", SpicaKgTheme.ScaleFor(17f), 0.1f, bold: true) + 1f;
        ui.Text("榜单精选", head.Take(titleW, head.H), Txt(tok.BodyStrong.Color, 17f, bold: true, letterSpacing: 0.1f));
        ui.Line(8f);

        int cols = wide ? 3 : 2;
        int rows = (ranks.Length + cols - 1) / cols;
        const float CardH = 116f;
        const float Gap = 12f;
        Rect grid = ui.Line(rows * CardH + Math.Max(0, rows - 1) * Gap);
        float cellW = (grid.W - Gap * (cols - 1)) / cols;
        for (int j = 0; j < ranks.Length; j++)
        {
            int c = j % cols;
            int r = j / cols;
            var card = new Rect(grid.X + c * (cellW + Gap), grid.Y + r * (CardH + Gap), cellW, CardH);
            if (!ui.IsVisible(card)) continue;
            DrawDiscoverRankCard(ref ui, card, s, ranks[j], j, compact, tok, light);
        }
    }

    private void DrawDiscoverRankCard(ref Ui ui, in Rect card, PlayerState s, Rank rank, int j, bool compact,
        ThemeTokens tok, bool light)
    {
        int[] tracks = s.TracksOf(rank.SongIds);
        int cardId = DiscoverIdBase + 400 + j;
        var cardSt = ui.Action(cardId, card, focusRadius: 16f);
        float hover = cardSt.HoverT;
        if (hover > 0.01f)
            ui.Box(card, Fill(Color.Lerp(Color.Transparent, tok.Card.Background, hover), 16f));

        var coverRect = new Rect(card.X + 12f, card.CenterY - 46f, 92f, 92f);
        int firstTrack = tracks.Length > 0 ? tracks[0] : -1;
        string coverKey = (uint)firstTrack < (uint)s.SongCount ? s[firstTrack].Cover : "";
        ui.Shadow(coverRect, 12f, tok.Card.Shadow.MultiplyAlpha(0.55f));
        if (coverKey.Length > 0 && _ctx.Cover(coverKey, CoverRole.Card) is { } img)
        {
            ui.Image(img, coverRect);
        }
        else
        {
            ui.Box(coverRect, Fill(SpicaKgTheme.Surface2, 12f));
            ui.Icon(IconId.Music, coverRect.Center(28f, 28f), tok.Nav.SectionText);
        }

        float bodyX = coverRect.Right + 14f;
        float right = card.Right - 12f;
        float bodyW = MathF.Max(0f, right - bodyX);
        float topY = coverRect.Y;
        var playRect = new Rect(right - 24f, topY, 24f, 24f);
        float titleScale = SpicaKgTheme.ScaleFor(15f);
        string rankName = Kit.SingleLine(rank.Name);
        string rankSub = Kit.SingleLine(rank.Subtitle);
        float nameW = MathF.Min(ui.MeasureText(rankName, titleScale) + 2f, MathF.Max(30f, bodyW - 28f));
        ui.TextFit(rankName, new Rect(bodyX, topY, nameW, 22f),
            Txt(tok.BodyStrong.Color, 15f, bold: true, letterSpacing: 0.1f));
        float subX = bodyX + nameW + 6f;
        float subW = MathF.Max(0f, playRect.X - 8f - subX);
        if (subW > 18f)
            ui.TextFit(rankSub, new Rect(subX, topY + 1f, subW, 22f), Txt(tok.Nav.SectionText, 11.5f));

        bool childClicked = false;
        using (ui.PriorityOver(cardId))
        {
            var playSt = ui.Action(DiscoverIdBase + 430 + j, playRect, focusRadius: 12f);
            if (playSt.HoverT > 0.01f)
                ui.Box(playRect, Fill(SpicaKgTheme.Accent.WithAlpha(playSt.HoverT), 12f));
            else
                ui.Box(playRect, Outline(Color.Transparent, tok.Card.Border, 12f));
            Color playInk = Color.Lerp(tok.Nav.SectionText, Color.White, playSt.HoverT);
            ui.Icon(IconId.Play, playRect.Center(11f, 11f), playInk);
            if (Pressed(playSt))
            {
                childClicked = true;
                if (tracks.Length > 0) _store.PlayAll(tracks, rank.Name);
                else ui.Notice("没有可播放的歌曲");
            }

            float rowsY = topY + 26f;
            const float RowH = 22f;
            bool showArtist = !compact && bodyW >= 190f;
            int shown = Math.Min(3, rank.SongIds.Length);
            for (int k = 0; k < shown; k++)
            {
                int track = s.IndexOf(rank.SongIds[k]);
                if ((uint)track >= (uint)s.SongCount) continue;
                var song = s[track];
                var row = new Rect(bodyX, rowsY + k * RowH, bodyW, RowH);
                int rowId = Interaction.Mix(DiscoverIdBase + 460 + j, k);
                var rowSt = ui.Action(rowId, row, focusRadius: 6f);
                bool active = track == s.Playing;
                if (active) ui.Box(row, Fill(SpicaKgTheme.Soft, 6f));
                else if (rowSt.HoverT > 0.01f)
                    ui.Box(row, Fill(tok.Nav.HoverBackground.MultiplyAlpha(rowSt.HoverT), 6f));

                float cy = row.CenterY;
                float idxFade = active ? 1f : rowSt.HoverT;
                float addX = row.Right - 22f;
                float likeX = addX - 5f - 22f;
                float artistW = showArtist ? MathF.Min(72f, MathF.Max(36f, row.W * 0.24f)) : 0f;
                float artistX = likeX - 5f - artistW;
                float titleX = row.X + 22f;
                float titleW = MathF.Max(0f, artistX - 5f - titleX);

                float numberAlpha = 1f - Math.Clamp(idxFade, 0f, 1f);
                if (numberAlpha > 0.01f)
                {
                    Color numColor = k switch
                    {
                        0 => SpicaKgTheme.Accent,
                        1 => SpicaKgTheme.Cyan,
                        2 => SpicaKgTheme.Gold,
                        _ => tok.Nav.SectionText,
                    };
                    ui.Text(Kit.TwoDigitLabel(k + 1), new Rect(row.X, row.Y, 17f, row.H),
                        Txt(numColor.WithAlpha(numberAlpha), 11f, bold: true, alignX: 0.5f));
                }
                if (idxFade > 0.01f)
                {
                    var icon = active && s.IsPlaying ? IconId.Pause : IconId.Play;
                    ui.Icon(icon, new Rect(row.X, cy - 5f, 17f, 10f), SpicaKgTheme.Accent.WithAlpha(idxFade), scale: 0.72f);
                }

                ui.TextFit(Kit.SingleLine(song.Title), new Rect(titleX, row.Y, titleW, row.H),
                    Txt(active ? SpicaKgTheme.Accent : tok.Table.RowText, 12f, bold: active));
                if (artistW >= 36f)
                    ui.TextFit(Kit.SingleLine(song.Artist), new Rect(artistX, row.Y, artistW, row.H), Txt(tok.Nav.SectionText, 11f));

                float reveal = active ? 1f : rowSt.HoverT;
                WidgetState likeSt = default, addSt = default;
                using (ui.PriorityOver(rowId))
                {
                    bool liked = s.IsLiked(track);
                    likeSt = DrawDiscoverRowAction(ref ui, Interaction.Mix(rowId, 1),
                        new Rect(likeX, cy - 11f, 22f, 22f), liked ? IconId.LikeFilled : IconId.Like, liked, reveal, 12f,
                        liked ? SpicaKgTheme.Like : tok.Nav.SectionText, liked ? SpicaKgTheme.Like : tok.Table.RowText,
                        SpicaKgTheme.Surface3);
                    addSt = DrawDiscoverRowAction(ref ui, Interaction.Mix(rowId, 2),
                        new Rect(addX, cy - 11f, 22f, 22f), IconId.QueueAdd, false, reveal, 12f,
                        tok.Nav.SectionText, tok.Table.RowText, SpicaKgTheme.Surface3);
                }

                if (Pressed(likeSt))
                {
                    childClicked = true;
                    _store.ToggleLike(track);
                }
                else if (Pressed(addSt))
                {
                    childClicked = true;
                    _store.AddToQueue(track);
                }
                else if (Pressed(rowSt))
                {
                    childClicked = true;
                    int at = Array.IndexOf(tracks, track);
                    if (active) _store.TogglePlay();
                    else if (at >= 0) _store.PlayFrom(tracks, at, rank.Name);
                }
            }
        }
        if (!childClicked && Pressed(cardSt)) s.OpenDiscoverDetail(rank.Name, tracks);
    }

    private void DrawDiscoverDetailContent(ref Ui ui)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        bool light = SpicaKgTheme.IsLight;
        bool compact = ui.Context.SizeClass == SizeClass.Compact;

        Rect backLine = ui.Line(28f);
        float backW = ui.MeasureText("返回探索发现", SpicaKgTheme.ScaleFor(12f)) + 14f + 4f + 8f + 11f;
        var backRect = backLine.Take(backW, 28f);
        if (DrawDiscoverBackButton(ref ui, backRect, tok))
        {
            s.CloseDiscoverDetail();
            return;
        }
        ui.Line(14f);

        Rect head = ui.Line(104f);
        var coverRect = new Rect(head.X, head.Y, 104f, 104f);
        int firstTrack = s.DiscoverDetailTracks.Length > 0 ? s.DiscoverDetailTracks[0] : -1;
        string coverKey = (uint)firstTrack < (uint)s.SongCount ? s[firstTrack].Cover : "";
        ui.Shadow(coverRect, 14f, tok.Card.Shadow.MultiplyAlpha(0.6f));
        if (coverKey.Length > 0 && _ctx.Cover(coverKey, CoverRole.Card) is { } img)
        {
            ui.Image(img, coverRect);
        }
        else
        {
            ui.Box(coverRect, Fill(SpicaKgTheme.Surface2, 14f));
            ui.Icon(IconId.Music, coverRect.Center(38f, 38f), tok.Nav.SectionText);
        }

        float metaX = coverRect.Right + 16f;
        float metaW = MathF.Max(0f, head.Right - metaX);
        float metaY = head.Y + 18f;
        ui.TextFit(Kit.SingleLine(s.DiscoverDetailTitle), new Rect(metaX, metaY, metaW, 28f),
            Txt(tok.BodyStrong.Color, 21f, bold: true, letterSpacing: 0.2f));
        float btnW = MathF.Max(92f, ui.MeasureText("播放全部", SpicaKgTheme.ScaleFor(12f), 0f, bold: true) + 12f + 5f + 28f);
        var playRect = new Rect(metaX, metaY + 38f, btnW, 30f);
        var playSt = ui.Action(DiscoverDetailPlayAllId, playRect, focusRadius: 15f);
        using (ui.PushTransform(playRect, 1f - 0.025f * playSt.PressT))
        {
            ui.Box(playRect, Grad(SpicaKgTheme.Accent, SpicaKgTheme.GradTo, 15f));
            float labelW = ui.MeasureText("播放全部", SpicaKgTheme.ScaleFor(12f), 0f, bold: true);
            float total = 12f + 5f + labelW;
            float bx = playRect.X + (playRect.W - total) * 0.5f;
            ui.Icon(IconId.Play, new Rect(bx, playRect.CenterY - 6f, 12f, 12f), Color.White);
            ui.Text("播放全部", new Rect(bx + 17f, playRect.Y, labelW + 1f, playRect.H),
                Txt(Color.White, 12f, bold: true));
        }
        if (Pressed(playSt))
        {
            if (s.DiscoverDetailTracks.Length > 0) _store.PlayAll(s.DiscoverDetailTracks, s.DiscoverDetailTitle);
            else ui.Notice("没有可播放的歌曲");
        }
        ui.Line(14f);

        var tracks = s.DiscoverDetailTracks;
        const float RowH = 52f;
        const float RowGap = 1f;
        if (tracks.Length == 0)
        {
            ui.Text("没有可播放的歌曲", ui.Line(72f), Txt(tok.Nav.SectionText, 13f, alignX: 0.5f));
            ui.Line(16f);
            return;
        }
        Rect rows = ui.Line(tracks.Length * RowH + Math.Max(0, tracks.Length - 1) * RowGap + 16f);
        for (int i = 0; i < tracks.Length; i++)
        {
            int track = tracks[i];
            if ((uint)track >= (uint)s.SongCount) continue;
            var row = new Rect(rows.X, rows.Y + i * (RowH + RowGap), rows.W, RowH);
            if (!ui.IsVisible(row)) continue;
            DrawDiscoverDetailRow(ref ui, row, tracks, i, track, s[track], s.DiscoverDetailTitle, s, tok, light, compact);
        }
    }

    private static bool DrawDiscoverBackButton(ref Ui ui, in Rect r, ThemeTokens tok)
    {
        var st = ui.Action(DiscoverDetailBackId, r, focusRadius: 14f);
        Color fill = Color.Lerp(Color.Transparent, tok.Card.Background, st.HoverT);
        Color border = Color.Lerp(tok.Card.Border, SpicaKgTheme.LineStrong, st.HoverT);
        ui.Box(r, Outline(fill, border, 14f));
        Color ink = Color.Lerp(tok.Table.SecondaryText, tok.Table.RowText, st.HoverT);
        ui.Icon(IconId.ChevronLeft, new Rect(r.X + 8f, r.CenterY - 7f, 14f, 14f), ink);
        ui.Text("返回探索发现", new Rect(r.X + 26f, r.Y, MathF.Max(0f, r.W - 34f), r.H), Txt(ink, 12f));
        return Pressed(st);
    }

    private void DrawDiscoverDetailRow(ref Ui ui, in Rect row, int[] tracks, int index, int track, Song song,
        string source, PlayerState s, ThemeTokens tok, bool light, bool compact)
    {
        int rowId = Interaction.Mix(DiscoverIdBase + 520, index);
        var rowSt = ui.Action(rowId, row, focusRadius: 12f);
        bool active = track == s.Playing;
        if (active) ui.Box(row, Grad(SpicaKgTheme.Soft, SpicaKgTheme.SoftClear, 12f));
        else if (rowSt.HoverT > 0.01f)
            ui.Box(row, Fill(tok.Nav.HoverBackground.MultiplyAlpha(rowSt.HoverT), 12f));

        float x = row.X + 10f;
        float right = row.Right - 10f;
        float cy = row.CenterY;
        float idxX = x;
        var thumbRect = new Rect(idxX + 26f + 12f, cy - 19f, 38f, 38f);
        float addX = right - 26f;
        float likeX = addX - 12f - 26f;
        float durX = likeX - 12f - 44f;
        float titleX = thumbRect.Right + 12f;
        float albumW = compact ? Math.Clamp(row.W * 0.16f, 80f, 110f) : Math.Clamp(row.W * 0.2f, 80f, 180f);
        float albumX = durX - 12f - albumW;
        if (albumW > 0f && albumX - 12f - titleX < 120f)
        {
            albumW = 0f;
            albumX = durX;
        }
        float titleW = MathF.Max(0f, albumX - 12f - titleX);

        ui.Text(Kit.TwoDigitLabel(index + 1), new Rect(idxX, row.Y, 26f, row.H),
            Txt(active ? SpicaKgTheme.Accent : tok.Nav.SectionText, 11.5f, bold: active, alignX: 0.5f));

        float reveal = active ? 1f : rowSt.HoverT;
        using (ui.PriorityOver(rowId))
        {
            var coverSt = ui.Action(Interaction.Mix(rowId, 3), thumbRect, focusRadius: 9f, drawFocusRing: false);
            DrawDiscoverThumb(ref ui, thumbRect, song.Cover, 9f, MathF.Max(reveal, coverSt.HoverT), active, s.IsPlaying, 14f);
            Color titleInk = active ? SpicaKgTheme.Accent : tok.Table.RowText;
            ui.TextFit(Kit.SingleLine(song.Title), new Rect(titleX, row.Y + 9f, titleW, 18f), Txt(titleInk, 13f, bold: true));
            ui.TextFit(Kit.SingleLine(song.Artist), new Rect(titleX, row.Y + 27f, titleW, 16f), Txt(tok.Table.SecondaryText, 11.5f));
            if (albumW > 0f)
                ui.TextFit(Kit.SingleLine(song.Album), new Rect(albumX, row.Y, albumW, row.H), Txt(tok.Table.SecondaryText, 12f));
            ui.TextTime(song.Duration, new Rect(durX, row.Y, 44f, row.H),
                Txt(tok.Nav.SectionText, 12f, alignX: 1f));

            bool liked = s.IsLiked(track);
            var likeSt = DrawDiscoverRowAction(ref ui, Interaction.Mix(rowId, 1),
                new Rect(likeX, cy - 13f, 26f, 26f), liked ? IconId.LikeFilled : IconId.Like, liked, reveal, 14f,
                liked ? SpicaKgTheme.Like : tok.Nav.SectionText, liked ? SpicaKgTheme.Like : tok.Table.RowText,
                SpicaKgTheme.Surface3);
            var addSt = DrawDiscoverRowAction(ref ui, Interaction.Mix(rowId, 2),
                new Rect(addX, cy - 13f, 26f, 26f), IconId.QueueAdd, false, reveal, 14f,
                tok.Nav.SectionText, tok.Table.RowText, SpicaKgTheme.Surface3);

            if (Pressed(coverSt) || Pressed(rowSt))
            {
                if (active) _store.TogglePlay();
                else PlayDiscoverTrack(tracks, index, source);
            }
            else if (Pressed(likeSt)) _store.ToggleLike(track);
            else if (Pressed(addSt)) _store.AddToQueue(track);
        }
    }

    private static WidgetState DrawDiscoverRowAction(ref Ui ui, int id, in Rect r, IconId icon, bool liked,
        float reveal, float iconSize, in Color baseColor, in Color hotColor, in Color hoverBackground)
    {
        var st = ui.Action(id, r, focusRadius: r.H * 0.5f, drawFocusRing: false);
        float visibility = liked ? 1f : MathF.Max(reveal, st.HoverT);
        if (visibility <= 0.01f) return st;
        if (st.HoverT > 0.01f)
            ui.Box(r, Fill(hoverBackground.MultiplyAlpha(st.HoverT * visibility), r.H * 0.5f));
        Color color = Color.Lerp(baseColor, hotColor, st.HoverT).WithAlpha(visibility);
        ui.Icon(icon, r.Center(iconSize, iconSize), color);
        return st;
    }

    private void DrawDiscoverThumb(ref Ui ui, in Rect r, string cover, float radius, float veil, bool active,
        bool playing, float iconSize)
    {
        if (cover.Length > 0 && _ctx.Cover(cover, CoverRole.Thumb) is { } img)
        {
            ui.Image(img, r);
        }
        else
        {
            ui.Box(r, Fill(SpicaKgTheme.Surface2, radius));
        }
        if (veil <= 0.01f) return;
        ui.Box(r, Fill(Color.Black.WithAlpha(0.46f * veil), radius));
        ui.Icon(active && playing ? IconId.Pause : IconId.Play, r.Center(iconSize, iconSize),
            Color.White.WithAlpha(veil));
    }

    private void PlayDiscoverTrack(int[] tracks, int index, string source)
    {
        if ((uint)index >= (uint)tracks.Length) return;
        _store.PlayFrom(tracks, index, source);
    }


    private void DrawHistory(ref Ui ui, in Rect c)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        _rows = s.History;
        using (ui.Column(c.Inset(Pad, 18f, Pad, 12f), gap: SpicaKgTheme.Space.Md))
        {


            bool armed = ui.Context.Now - _historyArmedAt < 3.0;
            if (armed) ui.Context.RequestWakeAt(_historyArmedAt + 3.0);
            float actionsW = ButtonWidth(ref ui, "播放全部", IconId.Play) + SpicaKgTheme.Space.Sm
                + ButtonWidth(ref ui, armed ? "确认清空" : "清空");
            Span<Rect> cells = stackalloc Rect[2];
            ui.Row(ui.Line(60f), SpicaKgTheme.Space.Lg,
                [SizeSpec.FillRemaining(), SizeSpec.Fixed(actionsW)], cells);
            using (ui.Column(cells[0], gap: 0f))
            {
                ui.TextLine("播放历史", 22f, tok.BodyStrong.Color, 36f, bold: true);
                if (s.HistoryTotal > 0)
                    ui.TextLine(s.HistorySummary, 12f, tok.Nav.SectionText, 20f);
            }
            using (ui.Row(cells[1], gap: 0f))
            using (ui.Align(actionsW, SpicaKgTheme.Size.Control, 1f, 0.5f))
            using (ui.Row(gap: SpicaKgTheme.Space.Sm))
            {
                if (Pressed(ui.PrimaryButton(PageIdBase + 3, "播放全部", IconId.Play)))
                {
                    if (s.HistoryTotal > 0) _store.PlayAll(s.FullHistoryTracks(), "播放历史");
                    else ui.Notice("没有可播放的歌曲");
                }
                if (Pressed(ui.SoftButton(PageIdBase + 1, armed ? "确认清空" : "清空",
                        height: SpicaKgTheme.Size.Control)))
                {
                    if (armed)
                    {
                        _store.ClearHistory();
                        _historyArmedAt = -10;
                    }
                    else _historyArmedAt = ui.Context.Now;
                }
            }

            DrawHistoryControls(ref ui);


            Rect area = ui.Remaining();
            if (area.H <= 60f) return;
            int count = s.History.Count;
            bool empty = count == 0;
            float bandH = empty ? 0f : GroupBandH;
            _activeTable = _history;
            string emptyText = s.HistoryTotal == 0 ? "还没有播放记录" : "没有匹配的歌曲";
            Rect table = _songTable.Draw(ref ui, _history, area, s, s.History, count,
                s.History.IndexOf(s.Playing), s.History.Selected, emptyText,
                allowAlbum: true, _playlistManage, _batchSelected,
                playTime: true, bandHeight: bandH);
            if (!empty) DrawHistoryBand(ref ui, new Rect(area.X, area.Y, area.W, bandH));
            SongTable.ForwardWheel(ref ui, c, table, _history);
        }
    }

    private const float GroupBandH = 34f;


    private void DrawHistoryControls(ref Ui ui)
    {
        var s = _state;
        float rangeW = ui.PillTabsWidth(HistoryRangeLabels);
        Rect line = ui.Line(36f);
        float searchW = Math.Clamp(line.W - rangeW - SpicaKgTheme.Space.Md, 120f, 280f);
        Span<Rect> cells = stackalloc Rect[3];
        ui.Row(line, SpicaKgTheme.Space.Md,
            [SizeSpec.Fixed(searchW), SizeSpec.FillRemaining(), SizeSpec.Fixed(rangeW)], cells);

        string filter = s.HistoryFilter;
        if (DrawFilterSearch(ref ui, cells[0], "history-search", PageIdBase + 42, PageIdBase + 43,
                ref filter, "搜索历史中的歌曲"))
            s.SetHistoryFilter(filter);

        using (ui.Row(cells[2], gap: 0f))
        using (ui.Align(rangeW, SpicaKgTheme.Size.Inline, 1f, 0.5f))
        {
            int range = ui.PillTabs("history-range", HistoryRangeLabels, s.HistoryRange);
            if (range != s.HistoryRange) s.SetHistoryRange(range);
        }
    }


    private void DrawHistoryBand(ref Ui ui, in Rect band)
    {
        var s = _state;
        int count = s.History.Count;
        if (count == 0) return;
        float rowH = _history.RowHeight;
        int first = Math.Clamp((int)(_history.Scroll.Y / rowH), 0, count - 1);
        int group = s.HistoryGroupOf(first);
        float push = 0f;
        if (group + 1 < s.HistoryGroupCount)
        {

            float nextTop = s.HistoryGroupRow(group + 1) * rowH - _history.Scroll.Y;
            push = Math.Clamp(band.H - nextTop, 0f, band.H);
        }
        using (ui.Clip(band))
        {
            DrawGroupTitle(ref ui, new Rect(band.X, band.Y - push, band.W, band.H), group);
            if (push > 0f)
                DrawGroupTitle(ref ui, new Rect(band.X, band.Bottom - push, band.W, band.H), group + 1);
        }
    }

    private void DrawGroupTitle(ref Ui ui, in Rect r, int group)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        string label = s.HistoryGroupLabel(group);

        float x = r.X + 22f;
        ui.Text(label, new Rect(x, r.Y, 240f, r.H), Txt(tok.BodyStrong.Color, 13f, bold: true));
        x += ui.MeasureText(label, SpicaKgTheme.ScaleFor(13f), 0f, bold: true) + 8f;
        DrawBadge(ref ui, CountChip(s.HistoryGroupSize(group)), x, r.CenterY - 9f,
            tok.Chip.Background, Color.Transparent, tok.Nav.SectionText);
    }


    private static bool DrawFilterSearch(ref Ui ui, in Rect box, string inputId, int focusAnimId, int clearId,
        ref string text, string placeholder)
    {
        var tok = ui.Theme.ResolvedTokens;
        bool focused = ui.Context.FocusedId == WidgetId.Hash(inputId);
        float focusT = ui.AnimValue(focusAnimId, focused ? 1f : 0f, 0.075f);
        float radius = box.H * 0.5f;
        ui.Box(box, Outline(SpicaKgTheme.Surface2,
            Color.Lerp(tok.Chip.Border, tok.Nav.ActiveIndicator, focusT), radius));
        ui.Icon(IconId.Search, box.Inset(11f, (box.H - 18f) * 0.5f, 0f, 0f).Take(18f, 18f),
            Color.Lerp(tok.Nav.SectionText, tok.Nav.NormalIcon, focusT));
        string before = text;
        bool hasText = before.Length > 0;
        ui.Input(inputId, ref text, box.Inset(34f, 0f, hasText ? 34f : 12f, 0f), placeholder, enabled: true,
            style: new BoxStyle { Fill = Color.Transparent, Border = Color.Transparent, BorderWidth = 0f, Radius = 0f, Padding = 0f },
            focusRing: false);
        if (focused && ui.Context.KeyboardNavActive) Interaction.DrawFocusRing(ui.Context, ref ui, box, radius);
        if (hasText)
        {
            float pad = (box.H - 24f) * 0.5f;
            var clear = box.Inset(box.W - 32f, pad, 8f, pad);
            var clearSt = ui.Action(clearId, clear, focusable: false);
            if (clearSt.HoverT > 0.01f)
                ui.Box(clear, Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, clearSt.HoverT), 12f));
            ui.Icon(IconId.Close, clear.Center(14f, 14f),
                Color.Lerp(tok.Nav.SectionText, tok.Nav.NormalIcon, clearSt.HoverT));
            if (clearSt.Clicked) text = "";
        }
        return !string.Equals(before, text, StringComparison.Ordinal);
    }



    private void DrawPlaylists(ref Ui ui, in Rect c)
    {
        float viewH = ScrollViewHeight(c);
        using (ui.Column(ScrollPage(c, viewH), gap: 0f))
        using (ui.ScrollView("playlists", viewH, _playlistsContent, ScrollBarOutset)) { }
    }


    private void DrawPlaylistsContent(ref Ui ui)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        Rect area = ui.Context.VisibleRect;
        float x = area.X, w = area.W;


        bool mine = _store.IsSignedIn && s.Mine.Length > 0;
        string title = mine ? "我创建的" : "推荐歌单";
        Playlist[] first = mine ? s.Mine : s.Playlists;
        var fav = s.FavoritePlaylists;
        float cardH = PlaylistCard.CardHeight(w);

        ui.Line(18f);


        if (fav.Length > 0)
        {
            using (ui.Header(SectionHead(40f, 10f)))
            {
                ui.Title("收藏的歌单", SectionTitle(tok.BodyStrong.Color));
                ui.Pill($"{fav.Length}", SectionBadge(tok.Nav.SectionText, tok.Chip.Background));
            }
            Rect favArea = ui.Line(PlaylistCard.GridHeight(fav.Length, w, cardH));
            PlaylistCard.DrawGrid(ref ui, _ctx, s, fav, favArea, PageIdBase + 200, PageIdBase + 1200);
            ui.Line(26f);
        }

        using (ui.Header(SectionHead(40f, 10f)))
        {
            ui.Title(title, SectionTitle(tok.BodyStrong.Color));
            ui.Pill($"{first.Length}", SectionBadge(tok.Nav.SectionText, tok.Chip.Background));

            if (mine)
            {
                var create = ui.Trailing(108f, 34f);
                var createSt = ui.Action(PageIdBase + 2, create, focusRadius: 17f);
                ui.Box(create, Outline(Color.Lerp(SpicaKgTheme.Surface2, SpicaKgTheme.Surface3, createSt.HoverT), tok.Chip.Border, 17f));

                ui.Icon(IconId.Add, create.Inset(14f, 8f, 0f, 0f).Take(18f, 18f), tok.Table.RowText);
                ui.Text("新建歌单", create.Inset(38f, 0f, 6f, 0f), Txt(tok.Table.RowText, 13f, bold: true));
                if (createSt.Clicked || createSt.Activated) StartCreatePlaylist(ref ui);
            }
        }

        Rect firstArea = ui.Line(PlaylistCard.GridHeight(first.Length, w, cardH));
        PlaylistCard.DrawGrid(ref ui, _ctx, s, first, firstArea, PageIdBase + 100, PageIdBase + 1100);
        ui.Line(16f);
    }


    private void DrawRecommendedPlaylists(ref Ui ui, in Rect c)
    {
        float viewH = ScrollViewHeight(c);
        using (ui.Column(ScrollPage(c, viewH), gap: 0f))
        using (ui.ScrollView("recommended-playlists", viewH, _recommendedPlaylistsContent, ScrollBarOutset)) { }
    }

    private void DrawRecommendedPlaylistsContent(ref Ui ui)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        Rect area = ui.Context.VisibleRect;
        float w = area.W;

        var tags = _store.RecommendedTags(s);
        var visible = _store.RecommendedPlaylists(s);
        LayoutRecommendedTags(ref ui, tags, w);

        int total = s.Playlists.Length;
        string keyword = s.RecommendedFilter.Trim();
        bool filtering = keyword.Length > 0 || s.RecommendedTag.Length > 0;

        ui.Line(6f);
        Rect head = ui.Line(48f);
        ui.TextFit("推荐歌单", new Rect(head.X, head.Y, head.W, 30f),
            Txt(tok.BodyStrong.Color, 22f, bold: true, letterSpacing: 0.2f));
        var subtitleBuffer = new TextBuffer(ui.Context, 64);
        if (total == 0) subtitleBuffer.Append("发现更多好歌单");
        else if (filtering)
        {
            subtitleBuffer.Append("筛选后 ");
            subtitleBuffer.Append(visible.Length);
            subtitleBuffer.Append(" / ");
            subtitleBuffer.Append(total);
            subtitleBuffer.Append(" 个歌单");
        }
        else
        {
            subtitleBuffer.Append("根据你的口味推荐 · 共 ");
            subtitleBuffer.Append(total);
            subtitleBuffer.Append(" 个歌单");
        }
        ui.TextFit(subtitleBuffer.Text, new Rect(head.X, head.Y + 29f, head.W, 18f),
            Txt(tok.Nav.SectionText, 12f));

        ui.Line(12f);
        float sortW = ui.PillTabsWidth(RecommendedSortLabels);
        Rect toolbar = ui.Line(36f);
        float searchW = Math.Clamp(toolbar.W - sortW - SpicaKgTheme.Space.Md, 120f, 320f);
        Span<Rect> cells = stackalloc Rect[2];
        ui.Row(toolbar, SpicaKgTheme.Space.Md,
            [SizeSpec.Fixed(searchW), SizeSpec.FillRemaining()], cells);

        string filter = s.RecommendedFilter;
        if (DrawFilterSearch(ref ui, cells[0], "recommended-search", RecommendedIdBase + 40, RecommendedIdBase + 41,
                ref filter, "搜索歌单名、作者或标签"))
        {
            s.RecommendedFilter = filter;
            ui.Context.RequestWakeAt(ui.Context.Now + 1.0 / 60.0);
        }
        using (ui.Row(cells[1], gap: 0f))
        using (ui.Align(sortW, SpicaKgTheme.Size.Inline, 1f, 0.5f))
        {
            int sort = ui.PillTabs("recommended-sort", RecommendedSortLabels, s.RecommendedSort);
            if (sort != s.RecommendedSort)
            {
                s.RecommendedSort = Math.Clamp(sort, 0, RecommendedSortLabels.Length - 1);
                ui.Context.RequestWakeAt(ui.Context.Now + 1.0 / 60.0);
            }
        }

        ui.Line(8f);
        if (_recommendedTagsHeight > 0f)
        {
            Rect tagsArea = ui.Line(_recommendedTagsHeight);
            for (int i = 0; i < _recommendedTagPills.Count; i++)
            {
                var pill = _recommendedTagPills[i];
                var pillRect = new Rect(tagsArea.X + pill.X, tagsArea.Y + pill.Y, pill.W, RecommendedTagH);
                bool selected = pill.Label == "全部"
                    ? s.RecommendedTag.Length == 0
                    : string.Equals(pill.Label, s.RecommendedTag, StringComparison.Ordinal);
                if (DrawRecommendedTagPill(ref ui, RecommendedIdBase + 100 + i, pillRect, pill.Label, selected))
                {
                    s.RecommendedTag = pill.Label == "全部" ? "" : pill.Label;
                    ui.Context.RequestWakeAt(ui.Context.Now + 1.0 / 60.0);
                }
            }
            ui.Line(12f);
        }

        if (visible.Length == 0)
        {
            DrawRecommendedEmpty(ref ui, total, filtering);
        }
        else
        {
            float cardH = PlaylistCard.CardHeight(w);
            Rect grid = ui.Line(PlaylistCard.GridHeight(visible.Length, w, cardH));
            PlaylistCard.DrawGrid(ref ui, _ctx, s, visible, grid,
                RecommendedIdBase + 1000, RecommendedIdBase + 5000, recommended: true);
        }
        ui.Line(16f);
    }

    private void LayoutRecommendedTags(ref Ui ui, string[] tags, float width)
    {
        if (ReferenceEquals(_recommendedTagSource, tags)
            && MathF.Abs(_recommendedTagWidth - width) < 0.5f)
            return;
        _recommendedTagSource = tags;
        _recommendedTagWidth = width;
        _recommendedTagPills.Clear();
        _recommendedTagsHeight = 0f;
        if (tags.Length == 0) return;

        float x = 0f, y = 0f;
        float scale = SpicaKgTheme.ScaleFor(12f);
        PlaceRecommendedTagPill(ref ui, width, scale, "全部", ref x, ref y);
        for (int i = 0; i < tags.Length; i++)
            PlaceRecommendedTagPill(ref ui, width, scale, tags[i], ref x, ref y);
        _recommendedTagsHeight = y + RecommendedTagH;
    }

    private void PlaceRecommendedTagPill(ref Ui ui, float maxWidth, float scale, string label,
        ref float x, ref float y)
    {
        float pillW = ui.MeasureText(label, scale) + 24f;
        if (x > 0f && x + pillW > maxWidth)
        {
            x = 0f;
            y += RecommendedTagH + RecommendedTagGapY;
        }
        _recommendedTagPills.Add(new RecommendedTagPill(label, x, y, pillW));
        x += pillW + RecommendedTagGapX;
    }

    private static bool DrawRecommendedTagPill(ref Ui ui, int id, in Rect r, string label, bool selected)
    {
        var tok = ui.Theme.ResolvedTokens;
        var st = ui.Action(id, r, focusRadius: r.H * 0.5f);
        Color fill = selected
            ? Color.Lerp(tok.Nav.SelectedBackground, SpicaKgTheme.Accent, 0.16f)
            : Color.Lerp(tok.Chip.Background.WithAlpha(0.55f), tok.Nav.HoverBackground, st.HoverT);
        Color rim = selected
            ? SpicaKgTheme.Accent.WithAlpha(0.42f)
            : Color.Lerp(tok.Chip.Border.WithAlpha(0.6f), SpicaKgTheme.LineStrong, st.HoverT);
        Color ink = selected
            ? tok.BodyStrong.Color
            : Color.Lerp(tok.Nav.SectionText, tok.Table.RowText, st.HoverT);
        ui.Box(r, Outline(fill, rim, r.H * 0.5f));
        ui.Text(label, r, Txt(ink, 12f, bold: selected, alignX: 0.5f));
        return st.Clicked || st.Activated;
    }

    private void DrawRecommendedEmpty(ref Ui ui, int total, bool filtering)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        Rect box = ui.Line(168f);
        ui.Text(total == 0 ? "暂时没有推荐歌单" : "没有符合条件的歌单",
            new Rect(box.X, box.Y + 40f, box.W, 24f),
            Txt(tok.Table.SecondaryText, 13f, alignX: 0.5f));
        if (total == 0 || !filtering) return;
        float bw = MathF.Max(96f, ui.MeasureText("清除筛选", SpicaKgTheme.ScaleFor(12f)) + 32f);
        var clear = new Rect(box.CenterX - bw * 0.5f, box.Y + 78f, bw, 32f);
        if (DrawRecommendedTagPill(ref ui, RecommendedIdBase + 90, clear, "清除筛选", selected: true))
        {
            s.RecommendedFilter = "";
            s.RecommendedTag = "";
            ui.Context.RequestWakeAt(ui.Context.Now + 1.0 / 60.0);
        }
    }



    private void DrawSearch(ref Ui ui, in Rect c)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        _rows = s.SearchResults;
        using (ui.Column(c.Inset(Pad, 18f, Pad, 12f), gap: SpicaKgTheme.Space.Md))
        {
            using (ui.Row(ui.Line(SpicaKgTheme.Size.Inline), SpicaKgTheme.Space.Md))
            {
                ui.TextLine("搜索结果", 18f, tok.BodyStrong.Color, SpicaKgTheme.Size.Inline, bold: true);
                if (s.SearchKeyword.Length > 0) ui.Chip(s.SearchKeyword, tok.Chip.Background, tok.Nav.SectionText);
                if (!s.SearchLoading)
                {
                    int count = s.SearchKind switch
                    {
                        SearchKind.Playlist => s.SearchPlaylists.Length,
                        SearchKind.Album => s.SearchAlbums.Length,
                        SearchKind.Singer => s.SearchSingers.Length,
                        _ => s.SearchResults.Count,
                    };
                    ui.Chip($"{count}", tok.Chip.Background, tok.Nav.SectionText);
                }
                int kind = ui.PillTabs("search-kind", SearchKindLabels, (int)s.SearchKind);
                if (kind != (int)s.SearchKind) s.SearchKind = (SearchKind)kind;
                if (s.SearchKind == SearchKind.Song)
                {
                    if (Pressed(ui.SoftButton(PageIdBase + 20, "播放全部", IconId.Play, height: SpicaKgTheme.Size.Inline)))
                    {
                        if (s.SearchResults.Count > 0) _store.PlayAll(s.SearchResults.Tracks, s.SearchSourceLabel);
                        else ui.Notice("没有可播放的歌曲");
                    }
                    if (Pressed(ui.SoftButton(PageIdBase + 21, "加入队列", IconId.Queue, height: SpicaKgTheme.Size.Inline)))
                    {
                        if (s.SearchResults.Count > 0) _store.AddAllToQueue(s.SearchResults.Tracks);
                        else ui.Notice("没有可添加的歌曲");
                    }
                }
            }

            if (s.SearchLoading) { DrawListStatus(ref ui, "正在搜索…", null); return; }
            if (s.SearchError is { } error) { DrawListStatus(ref ui, null, error); return; }

            switch (s.SearchKind)
            {
                case SearchKind.Playlist:
                    if (s.SearchPlaylists.Length == 0) { DrawSearchEmpty(ref ui, "没有找到相关歌单"); break; }
                    using (ui.ScrollView("search-playlists", SearchListViewHeight(c), _searchPlaylistsContent, ScrollBarOutset)) { }
                    break;
                case SearchKind.Album:
                    if (s.SearchAlbums.Length == 0) { DrawSearchEmpty(ref ui, "没有找到相关专辑"); break; }
                    using (ui.ScrollView("search-albums", SearchListViewHeight(c), _searchAlbumsContent, ScrollBarOutset)) { }
                    break;
                case SearchKind.Singer:
                    if (s.SearchSingers.Length == 0) { DrawSearchEmpty(ref ui, "没有找到相关歌手"); break; }
                    using (ui.ScrollView("search-artists", SearchListViewHeight(c), _searchArtistsContent, ScrollBarOutset)) { }
                    break;
                default:
                    Rect table = DrawSongTable(ref ui, _search, s.SearchResults.Count,
                        s.SearchResults.IndexOf(s.Playing), s.SearchResults.Selected, "没有找到相关歌曲");
                    SongTable.ForwardWheel(ref ui, c, table, _search);
                    break;
            }
        }
    }

    private static float SearchListViewHeight(in Rect page)
        => MathF.Max(60f, ScrollViewHeight(page) - SpicaKgTheme.Size.Inline - SpicaKgTheme.Space.Md);

    private void DrawSearchEmpty(ref Ui ui, string message)
    {
        var tok = ui.Theme.ResolvedTokens;
        Rect r = ui.Remaining();
        if (r.H > 60f)
            ui.Text(message, r.Slice(MathF.Min(80f, r.H * 0.25f), 22f),
                Txt(tok.Table.SecondaryText, 13f, alignX: 0.5f));
    }

    private void DrawSearchPlaylistsContent(ref Ui ui)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        for (int i = 0; i < s.SearchPlaylists.Length; i++)
        {
            var p = s.SearchPlaylists[i];
            Rect row = ui.Line(76f);
            if (!ui.IsVisible(row)) continue;
            var st = ui.Action(SearchResultIdBase + i, row, focusRadius: 14f);
            if (st.HoverT > 0.01f)
                ui.Box(row.Inset(0f, 4f, 0f, 4f),
                    Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, st.HoverT), 12f));
            var cover = new Rect(row.X + 8f, row.Y + 10f, 56f, 56f);
            PlaylistCard.DrawCover(ref ui, _ctx, s, cover, p, CoverRole.Thumb, SpicaKgTheme.Radius.Md);
            ui.TextFit(Kit.SingleLine(p.Name), new Rect(row.X + 76f, row.Y + 14f, MathF.Max(80f, row.W - 90f), 22f),
                Txt(tok.BodyStrong.Color, 14f, bold: true));
            ui.TextFit(Kit.SingleLine(p.Owner), new Rect(row.X + 76f, row.Y + 40f, MathF.Max(80f, row.W - 90f), 18f),
                Txt(tok.Table.SecondaryText, 12f));
            if (st.Clicked || st.Activated) _store.OpenPlaylist(p);
        }
    }

    private void DrawSearchAlbumsContent(ref Ui ui)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        for (int i = 0; i < s.SearchAlbums.Length; i++)
        {
            var a = s.SearchAlbums[i];
            Rect row = ui.Line(76f);
            if (!ui.IsVisible(row)) continue;
            var st = ui.Action(SearchResultIdBase + 100 + i, row, focusRadius: 14f);
            if (st.HoverT > 0.01f)
                ui.Box(row.Inset(0f, 4f, 0f, 4f),
                    Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, st.HoverT), 12f));
            var cover = new Rect(row.X + 8f, row.Y + 10f, 56f, 56f);
            if (a.Cover.Length > 0 && _ctx.Cover(a.Cover, CoverRole.Thumb) is { } img) ui.Image(img, cover);
            else ui.Box(cover, Fill(SpicaKgTheme.Surface3, SpicaKgTheme.Radius.Md));
            ui.TextFit(Kit.SingleLine(a.Name), new Rect(row.X + 76f, row.Y + 14f, MathF.Max(80f, row.W - 90f), 22f),
                Txt(tok.BodyStrong.Color, 14f, bold: true));
            if (a.PublishDate.Length > 0)
                ui.TextFit($"{Kit.SingleLine(a.Artist)} · {a.PublishDate}",
                    new Rect(row.X + 76f, row.Y + 40f, MathF.Max(80f, row.W - 90f), 18f),
                    Txt(tok.Table.SecondaryText, 12f));
            else
                ui.TextFit(Kit.SingleLine(a.Artist), new Rect(row.X + 76f, row.Y + 40f, MathF.Max(80f, row.W - 90f), 18f),
                    Txt(tok.Table.SecondaryText, 12f));
            if (st.Clicked || st.Activated) _store.OpenAlbum(a.Id);
        }
    }

    private void DrawSearchArtistsContent(ref Ui ui)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        for (int i = 0; i < s.SearchSingers.Length; i++)
        {
            var a = s.SearchSingers[i];
            Rect row = ui.Line(76f);
            if (!ui.IsVisible(row)) continue;
            var st = ui.Action(SearchResultIdBase + 200 + i, row, focusRadius: 14f);
            if (st.HoverT > 0.01f)
                ui.Box(row.Inset(0f, 4f, 0f, 4f),
                    Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, st.HoverT), 12f));
            var avatar = new Rect(row.X + 8f, row.Y + 10f, 56f, 56f);
            if (a.Avatar.Length > 0 && _ctx.Cover(a.Avatar, CoverRole.Thumb) is { } img)
            {
                using (ui.ClipRounded(avatar, 28f)) ui.Image(img, avatar);
            }
            else ui.Box(avatar, Fill(SpicaKgTheme.Surface3, 28f));
            ui.TextFit(Kit.SingleLine(a.Name), new Rect(row.X + 76f, row.Y + 14f, MathF.Max(80f, row.W - 90f), 22f),
                Txt(tok.BodyStrong.Color, 14f, bold: true));
            ui.TextFit("歌手", new Rect(row.X + 76f, row.Y + 40f, MathF.Max(80f, row.W - 90f), 18f),
                Txt(tok.Table.SecondaryText, 12f));
            if (st.Clicked || st.Activated) _store.OpenArtist(a.Id);
        }
    }



    private void DrawPlaylist(ref Ui ui, in Rect c)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        var p = s.OpenPlaylist;
        _rows = s.PlaylistView;
        bool owned = p is not null && s.IsOwnPlaylist(p);
        if (_playlistManage && (!owned || s.Page != Page.Playlist || p!.Id != _managePlaylistId))
        {
            _playlistManage = false;
            _batchSelected.Clear();
        }
        using (ui.Column(c.Inset(Pad, 18f, Pad, 12f), gap: SpicaKgTheme.Space.Md))
        {

            const float HeadH = 124f;
            const float ActionW = 180f;
            Span<Rect> cells = stackalloc Rect[3];
            ui.Row(ui.Line(HeadH), SpicaKgTheme.Space.Lg,
                [SizeSpec.Fixed(HeadH), SizeSpec.FillRemaining(), SizeSpec.Fixed(ActionW)], cells);

            if (p is not null)
                PlaylistCard.DrawCover(ref ui, _ctx, s, cells[0], p, CoverRole.Card, SpicaKgTheme.Radius.Lg, includeOpen: true);
            else ui.Box(cells[0], Fill(SpicaKgTheme.Surface3, SpicaKgTheme.Radius.Lg));

            using (ui.Column(cells[1], gap: 0f))
            {
                ui.TextLine(p?.Name ?? "歌单", 22f, tok.BodyStrong.Color, 34f, bold: true);
                ui.Line(4f);
                using (ui.Row(gap: SpicaKgTheme.Space.Sm))
                {
                    ui.TextLine(Kit.SingleLine(p?.Owner ?? ""), 13f, tok.Table.SecondaryText, SpicaKgTheme.Size.Inline);
                    if (!s.PlaylistLoading)
                    {
                        if (s.PlaylistFilter.Trim().Length > 0)
                            ui.Chip($"{CountLabel(s.PlaylistView.Count)}/{CountLabel(s.PlaylistSongs.Count)} 首",
                                tok.Chip.Background, tok.Nav.SectionText);
                        else ui.Chip(CountChip(s.PlaylistSongs.Count), tok.Chip.Background, tok.Nav.SectionText);
                    }
                    if (p is not null && p.Plays > 0) ui.Chip($"{FormatCount(p.Plays)} 次播放", tok.Chip.Background, tok.Nav.SectionText);
                    if (!s.PlaylistLoading && s.PlaylistSeconds > 0)
                        ui.Chip(FormatSpan(s.PlaylistSeconds), tok.Chip.Background, tok.Nav.SectionText);
                }
                ui.Line(8f);
                using (ui.Row(gap: SpicaKgTheme.Space.Sm))
                {
                    if (p is not null)
                        foreach (var tag in p.Tags) ui.Chip(tag, tok.Chip.Background, tok.Chip.Text);
                }
            }

            using (ui.Column(cells[2], gap: SpicaKgTheme.Space.Sm))
            {
                if (Pressed(ui.PrimaryButton(PageIdBase + 30, "播放全部", IconId.Play)))
                {
                    if (s.PlaylistSongs.Count > 0) _store.PlayAll(s.PlaylistSongs.Tracks, s.PlaylistSourceLabel);
                    else ui.Notice("没有可播放的歌曲");
                }
                if (owned && p is not null)
                {
                    using (ui.Row(gap: 6f))
                    {
                        if (Pressed(ui.SoftButton(PageIdBase + 31, _playlistManage ? "完成" : "管理", height: 34f)))
                        {
                            if (_playlistManage)
                            {
                                _playlistManage = false;
                                _batchSelected.Clear();
                            }
                            else
                            {
                                _playlistManage = true;
                                _managePlaylistId = p.Id;
                                _batchSelected.Clear();
                                if (_overlay == Overlay.SongMenu) CloseOverlay();
                            }
                        }
                        if (Pressed(ui.SoftButton(PageIdBase + 32, "删除", height: 34f)))
                            StartDeletePlaylist(ref ui, p);
                    }
                }

                if (p is not null && p.Name != "我喜欢" && (!owned || s.IsFavorite(p)))
                {
                    bool fav = s.IsFavorite(p);
                    if (Pressed(ui.SoftButton(PageIdBase + 33, fav ? "已收藏" : "收藏",
                            fav ? IconId.LikeFilled : IconId.Like, height: 34f)))
                        _store.ToggleFavorite(p);
                }
            }

            DrawPlaylistControls(ref ui);
            if (_playlistManage && p is not null) DrawPlaylistManageBar(ref ui, p);

            if (s.PlaylistLoading) DrawListStatus(ref ui, "正在加载歌单…", null);
            else if (s.PlaylistError is { } error) DrawListStatus(ref ui, null, error);
            else
            {
                Rect table = DrawSongTable(ref ui, _playlist, s.PlaylistView.Count, s.PlaylistView.IndexOf(s.Playing), s.PlaylistView.Selected,
                    s.PlaylistFilter.Trim().Length > 0 ? "没有匹配的歌曲" : "这个歌单里还没有歌");
                SongTable.ForwardWheel(ref ui, c, table, _playlist);
            }
        }
    }

    private void DrawPlaylistControls(ref Ui ui)
    {
        var s = _state;
        float sortW = ui.PillTabsWidth(PlaylistSortLabels);
        Rect line = ui.Line(36f);
        float searchW = Math.Clamp(line.W - sortW - SpicaKgTheme.Space.Md, 120f, 280f);
        Span<Rect> cells = stackalloc Rect[3];
        ui.Row(line, SpicaKgTheme.Space.Md,
            [SizeSpec.Fixed(searchW), SizeSpec.FillRemaining(), SizeSpec.Fixed(sortW)], cells);

        string filter = s.PlaylistFilter;
        if (DrawFilterSearch(ref ui, cells[0], "playlist-search", PageIdBase + 41, PageIdBase + 40,
                ref filter, "搜索歌单内歌曲"))
        {
            s.SetPlaylistFilter(filter);
            _batchSelected.Clear();
        }

        using (ui.Row(cells[2], gap: 0f))
        using (ui.Align(sortW, SpicaKgTheme.Size.Inline, 1f, 0.5f))
        {
            int sort = ui.PillTabs("playlist-sort", PlaylistSortLabels, s.PlaylistSort);
            if (sort != s.PlaylistSort)
            {
                _store.SetPlaylistSort(sort);
                _batchSelected.Clear();
            }
        }
    }

    private void DrawPlaylistManageBar(ref Ui ui, Playlist playlist)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        var bar = ui.Line(38f);
        ui.Box(bar, Outline(SpicaKgTheme.Surface2, tok.Chip.Border, 12f));
        int count = s.PlaylistView.Count;
        int selected = _batchSelected.Count;
        ui.Text($"已选 {selected} 首", bar.Inset(14f, 0f, 0f, 0f).Take(170f, 38f),
            Txt(tok.Nav.NormalText, 12f, bold: true));
        if (selected == 0 && count > 0)
            ui.Text("点击歌曲行勾选", bar.Inset(120f, 0f, 0f, 0f).Take(180f, 38f),
                Txt(tok.Nav.SectionText, 11f));

        bool all = count > 0 && selected >= count;
        float x = bar.Right - 10f;
        var removeRect = new Rect(x - 88f, bar.Y + 5f, 88f, 28f);
        var removeSt = SmallBarButton(ref ui, PageIdBase + 34, removeRect, "移除所选", danger: true, enabled: selected > 0);
        var queueRect = new Rect(removeRect.X - 6f - 80f, bar.Y + 5f, 80f, 28f);
        var queueSt = SmallBarButton(ref ui, PageIdBase + 36, queueRect, "加入队列", enabled: selected > 0);
        float toggleW = all ? 88f : 64f;
        var allRect = new Rect(queueRect.X - 6f - toggleW, bar.Y + 5f, toggleW, 28f);
        var allSt = SmallBarButton(ref ui, PageIdBase + 35, allRect, all ? "取消全选" : "全选", enabled: count > 0);

        if (count > 0 && (allSt.Clicked || allSt.Activated))
        {
            if (all)
            {
                _batchSelected.Clear();
            }
            else
            {
                var tracks = s.PlaylistView.Tracks;
                for (int i = 0; i < tracks.Length; i++) _batchSelected.Add(tracks[i]);
            }
        }
        if (selected > 0 && (queueSt.Clicked || queueSt.Activated))
        {
            var tracks = s.PlaylistView.Tracks;
            var chosen = new List<int>(selected);
            for (int i = 0; i < tracks.Length; i++)
                if (_batchSelected.Contains(tracks[i])) chosen.Add(tracks[i]);
            if (chosen.Count > 0) _store.AddAllToQueue(chosen.ToArray());
        }
        if (selected > 0 && (removeSt.Clicked || removeSt.Activated))
        {
            var tracks = s.PlaylistView.Tracks;
            var chosen = new List<int>(selected);
            for (int i = 0; i < tracks.Length; i++)
                if (_batchSelected.Contains(tracks[i])) chosen.Add(tracks[i]);
            if (chosen.Count > 0) _store.RemoveSongsFromPlaylist(chosen, playlist);
            _batchSelected.Clear();
        }
    }

    private WidgetState SmallBarButton(ref Ui ui, int id, in Rect r, string label, bool danger = false, bool enabled = true)
    {
        var tok = ui.Theme.ResolvedTokens;
        var st = ui.Action(id, r, focusRadius: r.H * 0.5f, focusable: false);
        Color ink = danger ? ui.Theme.Palette.Danger : tok.Nav.SelectedText;
        if (!enabled) ink = ink.WithAlpha(0.38f);
        ui.Box(r, Outline(
            Color.Lerp(SpicaKgTheme.Surface2, SpicaKgTheme.Surface3, enabled ? st.HoverT : 0f),
            danger ? ink.WithAlpha(enabled ? 0.55f : 0.25f) : tok.Chip.Border, r.H * 0.5f));
        ui.Text(label, r, Txt(ink, 12f, bold: true, alignX: 0.5f));
        return st;
    }



    private const float FmRowH = 48f;
    private const int FmCoverId = PageIdBase + 60;
    private const int FmPlayId = PageIdBase + 61;
    private const int FmRefreshId = PageIdBase + 63;
    private const int FmStationIdBase = PageIdBase + 64;
    private const int FmRowIdBase = PageIdBase + 70;
    private const int FmWashBase = AnimIdBase + 420;
    private const int FmSwapFadeId = AnimIdBase + 430;
    private const int FmCoverFadeId = AnimIdBase + 431;


    private void DrawFmContent(ref Ui ui)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        var songs = s.FmSongs;
        bool compact = ui.Context.SizeClass == SizeClass.Compact;
        bool wide = ui.Context.SizeClass == SizeClass.Wide;

        Rect area = ui.Context.VisibleRect;
        float w = area.W;
        int mode = Math.Clamp(s.FmMode, 0, FmModeLabels.Length - 1);

        ui.Line(18f);

        Rect head = ui.Line(28f);
        float titleW = ui.MeasureText("私人 FM", SpicaKgTheme.ScaleFor(22f), 0.2f, bold: true) + 1f;
        ui.Text("私人 FM", head.Take(titleW, 28f), Txt(tok.BodyStrong.Color, 22f, bold: true, letterSpacing: 0.2f));
        float metaX = head.X + titleW + 12f;
        float metaW = MathF.Max(0f, head.Right - metaX);
        if (metaW > 20f)
        {
            var metaRect = new Rect(metaX, head.Y, metaW, 28f);
            var metaStyle = Txt(tok.Nav.SectionText, 12f);
            if (s.FmLoading) ui.TextFit(_fmLoadingNote, metaRect, metaStyle);
            else if (s.FmError is { } fmError) ui.TextFit(fmError, metaRect, Txt(ui.Theme.Palette.Danger, 12f));
            else
            {
                var meta = new TextBuffer(ui.Context, 48);
                meta.Append(FmModeLabels[mode]);
                meta.Append("频道 · ");
                meta.Append(songs.Count);
                meta.Append(" 首推荐");
                ui.TextFit(meta.Text, metaRect, metaStyle);
            }
        }
        ui.Line(10f);

        float heroH = wide ? 216f : 200f;
        float stationW = compact ? 248f : wide ? 300f : 292f;
        float topGap = compact ? 14f : 16f;

        float infoLeft = compact ? 178f : wide ? 228f : 212f;
        float infoRightInset = compact ? 16f : wide ? 24f : 20f;
        float minInfoW = compact ? 288f : 300f;
        bool sideBySide = w >= stationW + topGap + infoLeft + minInfoW + infoRightInset;
        int activeIndex = s.Playing >= 0 ? songs.IndexOf(s.Playing) : -1;
        int featuredTrack = activeIndex >= 0 ? songs[activeIndex] : (songs.Count > 0 ? songs[0] : -1);
        int featuredPos = activeIndex >= 0 ? activeIndex : 0;
        if (sideBySide)
        {
            Span<Rect> cells = stackalloc Rect[2];
            ui.Row(ui.Line(heroH), topGap, [SizeSpec.FillRemaining(), SizeSpec.Fixed(stationW)], cells);
            DrawFmHero(ref ui, cells[0], featuredTrack, featuredPos, songs.Count, activeIndex);
            DrawFmStations(ref ui, cells[1], horizontal: false);
        }
        else
        {
            DrawFmHero(ref ui, ui.Line(heroH), featuredTrack, featuredPos, songs.Count, activeIndex);
            ui.Line(12f);
            DrawFmStations(ref ui, ui.Line(76f), horizontal: true);
        }
        ui.Line(16f);

        Rect sectionHead = ui.Line(24f);
        float secTitleW = ui.MeasureText("本次推荐", SpicaKgTheme.ScaleFor(18f), 0.2f, bold: true) + 1f;
        ui.Text("本次推荐", sectionHead.Take(secTitleW, 24f), Txt(tok.BodyStrong.Color, 18f, bold: true, letterSpacing: 0.2f));
        if (songs.Count > 0)
        {
            DrawBadge(ref ui, CountChip(songs.Count), sectionHead.X + secTitleW + 8f, sectionHead.CenterY - 9f,
                tok.Chip.Background, Color.Transparent, tok.Chip.Text);
        }
        ui.Line(8f);

        if (songs.Count == 0)
        {
            DrawFmEmpty(ref ui, ui.Line(132f));
            ui.Line(12f);
            return;
        }

        Rect card = ui.Line(16f + songs.Count * FmRowH);
        ui.Box(card, Outline(tok.Card.Background, tok.Card.Border, 20f));
        bool busy = s.FmLoading;
        using (ui.PushOpacity(busy ? 0.42f : 1f))
        {
            for (int i = 0; i < songs.Count; i++)
            {
                int track = songs[i];
                var row = new Rect(card.X + 8f, card.Y + 8f + i * FmRowH, MathF.Max(0f, card.W - 16f), FmRowH);
                if (!ui.IsVisible(row)) continue;
                DrawFmRow(ref ui, row, i, track, s[track], activeIndex == i, !busy);
            }
        }
        ui.Line(12f);
    }

    private void DrawFmEmpty(ref Ui ui, in Rect card)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        ui.Box(card, Outline(tok.Card.Background, tok.Card.Border, 20f));
        if (s.FmLoading)
        {
            DrawSpinner(ref ui, card.CenterX, card.CenterY - 12f, 12f);
            ui.Text("正在获取私人 FM 推荐…", new Rect(card.X, card.CenterY + 10f, card.W, 22f),
                Txt(tok.Table.SecondaryText, 13f, alignX: 0.5f));
        }
        else if (s.FmError is { } error)
        {
            ui.TextFit(error, new Rect(card.X + 40f, card.CenterY - 12f, MathF.Max(0f, card.W - 80f), 24f),
                Txt(ui.Theme.Palette.Danger, 13f, alignX: 0.5f));
        }
        else
        {
            ui.Text("暂时没有私人 FM 推荐", new Rect(card.X, card.CenterY - 12f, card.W, 24f),
                Txt(tok.Nav.SectionText, 13f, alignX: 0.5f));
        }
    }


    private void DrawFmHero(ref Ui ui, in Rect hero, int featuredTrack, int pos, int count, int activeIndex)
    {
        var s = _state;
        bool light = SpicaKgTheme.IsLight;
        bool compact = ui.Context.SizeClass == SizeClass.Compact;
        bool wide = ui.Context.SizeClass == SizeClass.Wide;
        bool busy = s.FmLoading;
        bool hasSong = (uint)featuredTrack < (uint)s.SongCount;
        Song? song = hasSong ? s[featuredTrack] : null;
        bool inFm = activeIndex >= 0;
        string coverKey = song is not null ? song.Cover : "";
        var cover = hasSong && coverKey.Length > 0 ? _ctx.Cover(coverKey, CoverRole.Hero) : null;
        var wash = HeroView.Wash(_assets, coverKey);
        var surface = HeroView.DrawSurface(ref ui, hero, FmWashBase, light, wash, SpicaKgTheme.Radius.Hero);
        var tone = ColorTone.OnMedia(wash.BgB);
        float swap = ui.KeyFade(FmSwapFadeId, hasSong ? featuredTrack : -1, 0.28f);
        string primaryLabel = busy ? "更新中" : inFm ? (s.IsPlaying ? "暂停" : "继续播放") : "开始收听";

        DrawFmHeroCover(ref ui, hero, cover, coverKey, featuredTrack, hasSong, busy, inFm, compact, wide, light,
            surface.BgA, surface.BgB, tone.InkDim, primaryLabel);

        float infoLeft = hero.X + (compact ? 178f : wide ? 228f : 212f);
        float infoRightInset = compact ? 16f : wide ? 24f : 20f;
        var info = new Rect(infoLeft, hero.Y + 16f,
            MathF.Max(0f, hero.Right - infoRightInset - infoLeft), hero.H - 32f);
        DrawFmHeroInfo(ref ui, info, s, song, pos, count, busy, hasSong, inFm, compact, wide, swap,
            tone.Ink, tone.InkDim, tone.InkFaint, tone.ChipFill, tone.ChipBorder);
        DrawFmHeroActions(ref ui, info, inFm, busy, light, tone.Ink, primaryLabel);
    }

    private void DrawFmHeroCover(ref Ui ui, in Rect hero, AtlasRect? cover, string coverKey, int featuredTrack,
        bool hasSong, bool busy, bool inFm, bool compact, bool wide, bool light,
        in Color bgA, in Color bgB, in Color dim, string primaryLabel)
    {
        float coverSize = compact ? 148f : wide ? 184f : 168f;
        float coverPad = compact ? 14f : 16f;
        var coverRect = new Rect(hero.X + coverPad, hero.Y + coverPad, coverSize, coverSize);
        float coverRadius = coverSize * _assets.CoverLgCornerRatio(coverKey);
        var coverSt = busy ? default : ui.Action(FmCoverId, coverRect, focusRadius: coverRadius);
        ui.Shadow(coverRect, coverRadius, light ? new Color(18, 22, 34, 64) : new Color(0, 0, 0, 110));
        bool coverFading = ui.CrossFadeImage(FmCoverFadeId, coverRect, cover, hasSong ? WidgetId.Hash(coverKey) : 0, 0.32f);
        if (!coverFading && cover is null)
            HeroView.DrawCoverPlaceholder(ref ui, coverRect, coverRadius, bgA, bgB, light, dim, 38f);
        if (!busy && coverSt.HoverT > 0.01f)
        {
            ui.Box(coverRect, Fill(Color.Black.WithAlpha(0.44f * coverSt.HoverT), coverRadius));
            ui.Text(primaryLabel, coverRect, Txt(Color.White.WithAlpha(coverSt.HoverT), 13f, bold: true,
                alignX: 0.5f, letterSpacing: 1f));
        }
        ui.Box(coverRect, Outline(Color.Transparent,
            light ? Color.White.WithAlpha(0.35f) : Color.White.WithAlpha(0.10f), coverRadius));
        if (!busy && Pressed(coverSt)) ToggleFmPlayback(inFm);
    }

    private void DrawFmHeroInfo(ref Ui ui, in Rect info, PlayerState s, Song? song, int pos, int count,
        bool busy, bool hasSong, bool inFm, bool compact, bool wide, float swap,
        in Color ink, in Color dim, in Color faint, in Color chipFill, in Color chipBorder)
    {
        using (ui.PushOpacity(swap))
        {
            float tagW = ui.MeasureText("PRIVATE FM", SpicaKgTheme.ScaleFor(11f), 0.3f, bold: true) + 16f;
            var tagRect = new Rect(info.X, info.Y, tagW, 19f);
            ui.Box(tagRect, Outline(chipFill, chipBorder, 10f));
            ui.Text("PRIVATE FM", tagRect, Txt(dim, 11f, bold: true, alignX: 0.5f, letterSpacing: 0.3f));
            float dotCx = tagRect.Right + 11f;
            float dotCy = info.Y + 9.5f;
            bool live = !busy && inFm && s.IsPlaying;
            bool pulse = busy || live;
            Color dotInk = pulse ? SpicaKgTheme.Live : faint;
            if (pulse && ui.Context.AnimationsEnabled)
            {
                double now = ui.Context.Now;
                float phase = (float)(now / (busy ? 0.9 : 1.8) % 1.0);
                ui.FillCircle(dotCx, dotCy, 3f + 5f * phase, dotInk.WithAlpha(0.5f * (1f - phase)));
                ui.Context.RequestWakeAt(now + 1.0 / 30.0);
            }
            ui.FillCircle(dotCx, dotCy, 3f, dotInk);
            if (busy)
            {
                float textX = tagRect.Right + 20f;
                ui.TextFit(_fmLoadingNote, new Rect(textX, info.Y, MathF.Max(0f, info.Right - textX), 19f),
                    Txt(dim, 11f, bold: true, letterSpacing: 0.3f));
            }
            else if (hasSong)
            {
                float indexX = tagRect.Right + 22f;
                ui.TextFit(Kit.PositionLabel(pos + 1, count), new Rect(indexX, info.Y, MathF.Max(0f, info.Right - indexX), 19f),
                    Txt(faint, 11f, bold: true, letterSpacing: 0.9f));
            }

            float titleY = info.Y + 24f;
            float titleSize = compact ? 23f : wide ? 28f : 26f;
            float titleH = compact ? 28f : wide ? 33f : 30f;
            string title = song is not null ? song.Title : busy ? "正在为你调频…" : "暂无推荐";
            ui.TextFit(title, new Rect(info.X, titleY, info.W, titleH),
                Txt(ink, titleSize, bold: true, letterSpacing: 0.2f));
            if (song is not null)
            {
                float subY = titleY + titleH + (compact ? 2f : 3f);
                var sub = new TextBuffer(ui.Context, song.Artist.Length + song.Album.Length + 8);
                sub.Append(song.Artist);
                sub.Append(" · ");
                sub.Append(song.Album);
                ui.TextFit(sub.Text, new Rect(info.X, subY, info.W, 17f), Txt(dim, 12f));
            }
        }
    }

    private void DrawFmHeroActions(ref Ui ui, in Rect info, bool inFm, bool busy, bool light, in Color ink,
        string primaryLabel)
    {
        const float BtnH = 34f;
        float primaryW = MathF.Max(94f, ui.MeasureText(primaryLabel, SpicaKgTheme.ScaleFor(13f), 0f, bold: true) + 32f);
        float refreshW = MathF.Max(74f, ui.MeasureText("换一批", SpicaKgTheme.ScaleFor(13f), 0f, bold: true) + 28f);
        float btnY = info.Bottom - BtnH;
        var primaryRect = new Rect(info.Right - primaryW, btnY, primaryW, BtnH);
        var refreshRect = new Rect(primaryRect.X - 8f - refreshW, btnY, refreshW, BtnH);

        bool refreshClicked = DrawFmGhostButton(ref ui, FmRefreshId, refreshRect, "换一批", !busy, light, ink);
        bool playClicked = Pressed(Kit.HeroButton(ref ui, FmPlayId, primaryRect, primaryLabel, enabled: !busy));
        if (playClicked) ToggleFmPlayback(inFm);
        if (refreshClicked)
        {
            _fmLoadingNote = "正在换一批…";
            _store.RefreshPersonalFm();
        }
    }

    private void ToggleFmPlayback(bool inFm)
    {
        if (inFm) _store.TogglePlay();
        else _store.PlayPersonalFm();
    }


    private void DrawFmStations(ref Ui ui, in Rect r, bool horizontal)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        ui.Box(r, Outline(tok.Card.Background, tok.Card.Border, 20f));
        bool enabled = !s.FmLoading;
        if (horizontal)
        {
            const float Pad = 10f, Gap = 6f;
            float cellW = MathF.Max(0f, (r.W - Pad * 2f - Gap * 2f) / 3f);
            float cellH = MathF.Max(0f, r.H - Pad * 2f);
            for (int i = 0; i < FmModeLabels.Length; i++)
                DrawFmStationButton(ref ui, new Rect(r.X + Pad + i * (cellW + Gap), r.Y + Pad, cellW, cellH), i, enabled);
            return;
        }
        var head = new Rect(r.X + 16f, r.Y + 14f, MathF.Max(0f, r.W - 32f), 22f);
        ui.Text("频道", new Rect(head.X, head.Y, head.W, head.H),
            Txt(tok.BodyStrong.Color, 14f, bold: true, letterSpacing: 0.1f));
        float listX = r.X + 12f;
        float listW = MathF.Max(0f, r.W - 24f);
        float listTop = head.Bottom + 6f;
        float listH = MathF.Max(0f, r.Bottom - 12f - listTop);
        const float ItemGap = 4f;
        float itemH = MathF.Max(0f, (listH - ItemGap * 2f) / 3f);
        for (int i = 0; i < FmModeLabels.Length; i++)
        {
            var rect = new Rect(listX, listTop + i * (itemH + ItemGap), listW, itemH);
            DrawFmStationButton(ref ui, rect, i, enabled);
        }
    }

    private void DrawFmStationButton(ref Ui ui, in Rect rect, int index, bool enabled)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        bool on = s.FmMode == index;
        var st = enabled ? ui.Action(FmStationIdBase + index, rect, focusRadius: 12f) : default;
        using (ui.PushTransform(rect, 1f - 0.015f * (enabled ? st.PressT : 0f)))
        {
            if (on) ui.Box(rect, Grad(SpicaKgTheme.Soft, SpicaKgTheme.SoftTo, 12f));
            else if (enabled && st.HoverT > 0.01f)
                ui.Box(rect, Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, st.HoverT), 12f));
            var nameColor = on ? tok.Table.RowText
                : Color.Lerp(tok.Table.SecondaryText, tok.Table.RowText, enabled ? st.HoverT : 0f);
            var descColor = on ? tok.Table.SecondaryText : tok.Nav.SectionText;
            float tx = rect.X + 10f;
            float tw = MathF.Max(0f, rect.W - 20f);
            float ty = rect.CenterY - 17f;
            ui.TextFit(FmModeLabels[index], new Rect(tx, ty, tw, 18f),
                Txt(nameColor, 13.5f, bold: true, letterSpacing: 0.1f));
            ui.TextFit(FmModeSubtitles[index], new Rect(tx, ty + 19f, tw, 15f), Txt(descColor, 11f));
        }
        if (enabled && (st.Clicked || st.Activated) && !on)
        {
            bool wasPlaying = s.IsPlaying && s.Playing >= 0 && s.FmSongs.IndexOf(s.Playing) >= 0;
            _fmLoadingNote = "正在为你调频…";
            _store.SetPersonalFmMode(index, wasPlaying);
        }
    }


    private void DrawFmRow(ref Ui ui, in Rect row, int index, int track, Song song, bool active, bool enabled)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        bool compact = ui.Context.SizeClass == SizeClass.Compact;
        int rowId = Interaction.Mix(FmRowIdBase, index);
        var rowSt = enabled ? ui.Action(rowId, row, focusRadius: 12f) : default;
        if (active) ui.Box(row, Grad(SpicaKgTheme.Soft, SpicaKgTheme.SoftClear, 12f));
        else if (enabled && rowSt.HoverT > 0.01f)
            ui.Box(row, Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, rowSt.HoverT), 12f));

        const float PadX = 8f;
        float gap = compact ? 8f : 10f;
        float numW = compact ? 24f : 26f;
        const float CoverSize = 36f;
        const float LikeW = 30f;
        const float AddW = 30f;
        float durW = compact ? 46f : 48f;
        float x = row.X + PadX;
        float right = row.Right - PadX;
        float innerW = MathF.Max(0f, right - x);
        float flex = MathF.Max(0f, innerW - (numW + CoverSize + LikeW + AddW + durW + gap * 6f));
        float titleW = flex * (1f / 1.66f);
        float albumW = MathF.Max(0f, flex - titleW);
        float cy = row.CenterY;

        float numX = x;
        float coverX = numX + numW + gap;
        float titleX = coverX + CoverSize + gap;
        float albumX = titleX + titleW + gap;
        float likeX = albumX + albumW + gap;
        float addX = likeX + LikeW + gap;
        float durX = addX + AddW + gap;

        if (active)
            PlayingBars(ref ui, numX + numW * 0.5f, cy, tok.Nav.ActiveIndicator, s.IsPlaying,
                width: 2.5f, step: 4f, minH: 4f, maxH: 12f);
        else
            ui.Text(Kit.TwoDigitLabel(index + 1), new Rect(numX, row.Y, numW, row.H),
                Txt(tok.Table.IndexText, 11f, bold: true, alignX: 0.5f, letterSpacing: 0.2f));

        var coverRect = new Rect(coverX, cy - CoverSize * 0.5f, CoverSize, CoverSize);
        if (song.Cover.Length > 0 && _ctx.Cover(song.Cover, CoverRole.Thumb) is { } coverImg) ui.Image(coverImg, coverRect);
        else ui.Box(coverRect, Fill(SpicaKgTheme.Surface3, 9f));

        float titleY = cy - 17.5f;
        float titleRoom = MathF.Max(0f, titleW);
        float titleFull = ui.MeasureText(song.Title, SpicaKgTheme.ScaleFor(13f));
        float qualityBadgeW = BadgeWidth(ref ui, song.Quality);
        float vipBadgeW = song.Vip ? BadgeWidth(ref ui, "VIP") : 0f;
        float badgeW = qualityBadgeW + (song.Vip ? 6f + vipBadgeW : 0f);
        float titleMax = MathF.Max(titleRoom * 0.6f, titleRoom - badgeW - 8f);
        ui.TextFit(song.Title, new Rect(titleX, titleY, MathF.Min(titleMax, titleRoom), 19f),
            Txt(active ? tok.Nav.ActiveIndicator : tok.Table.RowText, 13f, bold: active));
        float bx = titleX + MathF.Min(titleFull, titleMax) + 8f;
        if (song.Quality.Length > 0 && bx + qualityBadgeW <= titleX + titleRoom)
        {
            bool hiRes = string.Equals(song.Quality, "Hi-Res", StringComparison.OrdinalIgnoreCase);
            bx += DrawBadge(ref ui, song.Quality, bx, titleY + 0.5f,
                hiRes ? SpicaKgTheme.CyanFill : tok.Chip.Background,
                hiRes ? SpicaKgTheme.CyanRim : Color.Transparent,
                hiRes ? SpicaKgTheme.Cyan : tok.Chip.Text, qualityBadgeW) + 6f;
        }
        if (song.Vip && bx + vipBadgeW <= titleX + titleRoom)
            DrawBadge(ref ui, "VIP", bx, titleY + 0.5f, SpicaKgTheme.GoldFill, SpicaKgTheme.GoldRim,
                SpicaKgTheme.Gold, vipBadgeW);
        ui.TextFit(song.Artist, new Rect(titleX, titleY + 20f, titleRoom, 15f), Txt(tok.Table.SecondaryText, 12f));
        ui.TextFit(song.Album, new Rect(albumX, cy - 9f, albumW, 18f), Txt(tok.Table.SecondaryText, 12f));
        ui.TextTime(song.Duration, new Rect(durX, cy - 9f, MathF.Max(0f, durW - 4f), 18f),
            Txt(tok.Table.SecondaryText, 12f, alignX: 1f));

        if (!enabled) return;
        using var priority = ui.PriorityOver(rowId);


        if (rowSt.HoverT > 0.01f)
        {
            ui.Box(coverRect, Fill(Color.Black.WithAlpha(0.45f * rowSt.HoverT), 9f));
            ui.Icon(active && s.IsPlaying ? IconId.Pause : IconId.Play, coverRect.Center(15f, 15f),
                Color.White.WithAlpha(rowSt.HoverT));
        }
        var coverSt = ui.Action(Interaction.Mix(rowId, 3), coverRect, focusRadius: 9f, drawFocusRing: false);
        bool coverClicked = coverSt.Clicked || coverSt.Activated;

        var likeRect = new Rect(likeX, cy - 15f, LikeW, 30f);
        bool liked = s.IsLiked(track);
        var likeSt = ui.Action(Interaction.Mix(rowId, 1), likeRect, focusRadius: 15f, drawFocusRing: false);
        if (likeSt.HoverT > 0.01f)
            ui.Box(likeRect, Fill(Color.Lerp(Color.Transparent, SpicaKgTheme.Surface3, likeSt.HoverT), 15f));
        ui.Icon(liked ? IconId.LikeFilled : IconId.Like, likeRect.Center(17f, 17f),
            liked ? SpicaKgTheme.Like : Color.Lerp(tok.Nav.NormalIcon, tok.Nav.SelectedText, likeSt.HoverT));
        bool likeClicked = likeSt.Clicked || likeSt.Activated;

        var addRect = new Rect(addX, cy - 15f, AddW, 30f);
        var addSt = ui.Action(Interaction.Mix(rowId, 2), addRect, focusRadius: 15f, drawFocusRing: false);
        if (addSt.HoverT > 0.01f)
            ui.Box(addRect, Fill(Color.Lerp(Color.Transparent, SpicaKgTheme.Surface3, addSt.HoverT), 15f));
        ui.Icon(IconId.QueueAdd, addRect.Center(17f, 17f),
            Color.Lerp(tok.Nav.NormalIcon, tok.Nav.SelectedText, addSt.HoverT));
        bool addClicked = addSt.Clicked || addSt.Activated;
        var input = ui.Context.Input;
        bool rightClicked = input.RightPressed && row.Contains(input.MouseX, input.MouseY);

        if (coverClicked || likeClicked || addClicked || rightClicked)
        {
            if (coverClicked)
            {
                if (active) _store.TogglePlay();
                else PlayContextTrack(s.FmSongs, track);
            }
            else if (likeClicked) _store.ToggleLike(track);
            else if (addClicked || rightClicked)
            {
                var anchor = addClicked ? addRect : new Rect(input.MouseX - 4f, input.MouseY - 4f, 8f, 8f);
                OpenSongMenu(track, anchor, null);
            }
            return;
        }
        if (rowSt.Clicked || rowSt.Activated)
        {
            if (active) _store.TogglePlay();
            else PlayContextTrack(s.FmSongs, track);
        }
    }

    private void PlayContextTrack(SongList list, int track)
    {
        int at = list.IndexOf(track);
        if (at >= 0) _store.PlayFrom(list.Tracks, at, ReferenceEquals(list, _state.FmSongs) ? "私人 FM" : "");
        else _store.Play(track);
    }

    private static bool DrawFmGhostButton(ref Ui ui, int id, in Rect r, string label, bool enabled,
        bool light, in Color ink)
    {
        Color bg = light ? Color.White.WithAlpha(0.50f) : Color.White.WithAlpha(0.10f);
        Color bgHot = light ? Color.White.WithAlpha(0.72f) : Color.White.WithAlpha(0.16f);
        Color rim = SpicaKgTheme.LineStrong;
        if (!enabled)
        {
            ui.Box(r, Outline(bg.MultiplyAlpha(0.38f), rim.MultiplyAlpha(0.38f), r.H * 0.5f));
            ui.Text(label, r, Txt(ink.MultiplyAlpha(0.38f), 13f, bold: true, alignX: 0.5f));
            return false;
        }
        var st = ui.Action(id, r, focusRadius: r.H * 0.5f);
        using (ui.PushTransform(r, 1f - 0.035f * st.PressT))
        {
            ui.Box(r, Outline(Color.Lerp(bg, bgHot, st.HoverT), rim, r.H * 0.5f));
            ui.Text(label, r, Txt(ink, 13f, bold: true, alignX: 0.5f));
        }
        return st.Clicked || st.Activated;
    }

    private void DrawFm(ref Ui ui, in Rect c)
    {
        _activeTable = null;
        _store.EnsurePersonalFm();
        float viewH = ScrollViewHeight(c);
        using (ui.Column(ScrollPage(c, viewH), gap: 0f))
        using (ui.ScrollView("fm", viewH, _fmContent, ScrollBarOutset)) { }
    }



    private const int ArtistWashBase = AnimIdBase + 460;
    private const int ArtistPlayId = ArtistIdBase + 1;
    private const int ArtistHeroFadeId = ArtistIdBase + 50;
    private const int ArtistTabFadeId = ArtistIdBase + 51;
    private const int ArtistAvatarFadeId = ArtistIdBase + 52;


    private void DrawArtist(ref Ui ui, in Rect c)
    {
        var s = _state;
        var a = s.OpenArtist;
        _rows = s.ArtistSongs;
        bool compact = ui.Context.SizeClass == SizeClass.Compact;
        bool wide = ui.Context.SizeClass == SizeClass.Wide;

        Rect page = c.Inset(Pad, 18f, Pad, BarH + BarMargin + 22f);
        using (ui.Column(page, gap: 0f))
        {
            float heroH = compact ? 104f : wide ? 144f : 128f;
            DrawArtistHero(ref ui, ui.Line(heroH), a, s, compact, wide);

            if (s.ArtistLoading)
            {
                ui.Line(18f);
                DrawListStatus(ref ui, "正在加载歌手…", null);
                return;
            }
            if (s.ArtistError is { } error)
            {
                ui.Line(18f);
                DrawListStatus(ref ui, null, error);
                return;
            }

            ui.Line(compact ? 10f : 12f);
            using (ui.Row(ui.Line(SpicaKgTheme.Size.Inline), gap: 0f))
            {
                int tab = ui.PillTabs("artist-tab", ArtistTabLabels, s.ArtistTab);
                if (tab != s.ArtistTab) s.ArtistTab = tab;
            }
            ui.Line(10f);

            float panelFade = ui.KeyFade(ArtistTabFadeId, s.ArtistTab, 0.20f);
            using (ui.PushOpacity(panelFade))
            {
                if (s.ArtistTab == 0)
                {
                    Rect table = DrawSongTable(ref ui, _artist, s.ArtistSongs.Count,
                        s.ArtistSongs.IndexOf(s.Playing), s.ArtistSongs.Selected, "这个歌手还没有歌曲");
                    SongTable.ForwardWheel(ref ui, c, table, _artist);
                }
                else
                {
                    Rect albums = ui.Remaining();
                    if (albums.H > 40f)
                    {
                        using (ui.Column(albums, gap: 0f))
                        using (ui.ScrollView("artist-albums", albums.H, _artistAlbumsContent, ScrollBarOutset)) { }
                    }
                }
            }
        }
    }

    private void DrawArtistHero(ref Ui ui, in Rect hero, Artist? a, PlayerState s, bool compact, bool wide)
    {
        var tok = ui.Theme.ResolvedTokens;
        bool light = SpicaKgTheme.IsLight;
        string avatarKey = a?.Avatar ?? "";
        var wash = HeroView.Wash(_assets, avatarKey);
        var surface = HeroView.DrawSurface(ref ui, hero, ArtistWashBase, light, wash, SpicaKgTheme.Radius.Xl);
        var tone = ColorTone.OnMedia(wash.BgB);
        var ink = tone.Ink;
        var dim = tone.InkDim;

        float padX = compact ? 14f : wide ? 22f : 20f;
        float avatarSize = compact ? 80f : wide ? 108f : 96f;
        float gap = compact ? 12f : wide ? 20f : 18f;
        var avatarRect = new Rect(hero.X + padX, hero.CenterY - avatarSize * 0.5f, avatarSize, avatarSize);
        float avatarRadius = avatarSize * 0.5f;
        ui.Shadow(avatarRect, avatarRadius, light ? new Color(18, 22, 34, 64) : new Color(0, 0, 0, 110));
        var avatar = avatarKey.Length > 0 ? _ctx.Cover(avatarKey, CoverRole.Card) : null;
        using (ui.ClipRounded(avatarRect, avatarRadius))
        {
            bool fading = ui.CrossFadeImage(ArtistAvatarFadeId, avatarRect, avatar,
                WidgetId.Hash(avatarKey), 0.28f);
            if (!fading && avatar is null)
            {
                ui.Box(avatarRect, Fill(tok.Card.Background, avatarRadius));
                float iconSize = avatarSize * 0.36f;
                ui.Icon(IconId.User, avatarRect.Center(iconSize, iconSize), tok.Nav.SectionText);
            }
        }
        ui.Box(avatarRect, Outline(Color.Transparent,
            light ? Color.White.WithAlpha(0.35f) : Color.White.WithAlpha(0.10f), avatarRadius));

        float nameSize = compact ? 21f : wide ? 26f : 24f;
        float nameH = compact ? 27f : wide ? 32f : 30f;
        float playH = compact ? 34f : wide ? 38f : 36f;
        float playFont = compact ? 12.5f : 13f;
        float textW = ui.MeasureText("播放全部", SpicaKgTheme.ScaleFor(playFont), 0f, bold: true);
        float playW = MathF.Max(compact ? 104f : 108f, textW + 15f + 6f + (compact ? 28f : 36f));
        var playRect = new Rect(hero.Right - padX - playW, hero.CenterY - playH * 0.5f, playW, playH);
        float infoX = avatarRect.Right + gap;
        float infoW = MathF.Max(0f, playRect.X - 14f - infoX);

        float heroFade = ui.KeyFade(ArtistHeroFadeId, WidgetId.Hash(a?.Id ?? ""), 0.24f);
        using (ui.PushOpacity(heroFade))
        {
            float metaGap = compact ? 4f : 5f;
            float blockH = nameH + metaGap + 17f;
            float top = hero.CenterY - blockH * 0.5f;
            ui.TextFit(a?.Name ?? "歌手", new Rect(infoX, top, infoW, nameH),
                Txt(ink, nameSize, bold: true, letterSpacing: 0.2f));
            if (a is not null)
            {
                string meta = s.ArtistSummary(a);
                if (meta.Length > 0)
                    ui.TextFit(meta, new Rect(infoX, top + nameH + metaGap, infoW, 17f), Txt(dim, 12f));
            }
        }

        if (Pressed(Kit.HeroButton(ref ui, ArtistPlayId, playRect, "播放全部", icon: IconId.Play, fontSize: playFont)))
        {
            if (s.ArtistSongs.Count > 0) _store.PlayAll(s.ArtistSongs.Tracks, s.ArtistSourceLabel);
            else ui.Notice("没有可播放的歌曲");
        }
    }


    private void DrawArtistAlbumsContent(ref Ui ui)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        var albums = s.ArtistAlbums;
        Rect area = ui.Context.VisibleRect;
        float w = area.W;
        if (albums.Length == 0)
        {
            ui.Text("这个歌手还没有专辑", new Rect(area.X, area.Y + 72f, w, 22f),
                Txt(tok.Table.SecondaryText, 13f, alignX: 0.5f));
            return;
        }
        bool compact = ui.Context.SizeClass == SizeClass.Compact;
        int cols = compact ? 5 : 6;
        float gap = compact ? 10f : 12f;
        float cover = MathF.Max(0f, (w - gap * (cols - 1)) / cols);
        float cardH = cover + 38f;
        int rows = (albums.Length + cols - 1) / cols;
        float totalH = rows * cardH + MathF.Max(0, rows - 1) * gap + 4f;
        var grid = new GridLayout(ui.Line(totalH), cols, gap, cardH);
        for (int i = 0; i < albums.Length; i++)
        {
            var album = albums[i];
            var card = grid.Cell(i);
            if (!ui.IsVisible(card)) continue;
            var st = ui.Action(ArtistIdBase + 100 + i, card, focusRadius: SpicaKgTheme.Radius.Md);
            var r = card.Offset(0f, -3f * st.HoverT);
            using (ui.PushTransform(r, 1f - 0.02f * st.PressT))
            {
                var coverRect = new Rect(r.X, r.Y, cover, cover);
                if (st.HoverT > 0.01f)
                    ui.Shadow(coverRect, SpicaKgTheme.Radius.Md,
                        (SpicaKgTheme.IsLight ? new Color(18, 22, 34, 46) : new Color(0, 0, 0, 86)).MultiplyAlpha(st.HoverT));
                var art = album.Cover.Length > 0 ? _ctx.Cover(album.Cover, CoverRole.Card) : null;
                if (art is { } img)
                {
                    using (ui.ClipRounded(coverRect, SpicaKgTheme.Radius.Md))
                    {
                        if (st.HoverT > 0.01f)
                        {
                            using (ui.PushTransform(coverRect, 1f + 0.04f * st.HoverT))
                                ui.ImageCover(img, coverRect);
                        }
                        else ui.ImageCover(img, coverRect);
                    }
                }
                else
                {
                    ui.Box(coverRect, Fill(SpicaKgTheme.Surface3, SpicaKgTheme.Radius.Md));
                    ui.Icon(IconId.Music, coverRect.Center(28f, 28f), tok.Nav.SectionText);
                }
                ui.TextFit(album.Name, new Rect(r.X + 2f, r.Y + cover + 6f, MathF.Max(0f, cover - 4f), 17f),
                    Txt(tok.BodyStrong.Color, 12f, bold: true));
                if (album.PublishDate.Length > 0)
                    ui.TextFit(album.PublishDate, new Rect(r.X + 2f, r.Y + cover + 24f, MathF.Max(0f, cover - 4f), 14f),
                        Txt(tok.Table.SecondaryText, 11f));
            }
            if (st.Clicked || st.Activated) _store.OpenAlbum(album.Id);
        }
    }



    private void DrawAlbum(ref Ui ui, in Rect c)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        var a = s.OpenAlbum;
        _rows = s.AlbumSongs;
        using (ui.Column(c.Inset(Pad, 18f, Pad, 12f), gap: SpicaKgTheme.Space.Md))
        {
            const float HeadH = 124f;
            Span<Rect> cells = stackalloc Rect[3];
            ui.Row(ui.Line(HeadH), SpicaKgTheme.Space.Lg,
                [SizeSpec.Fixed(HeadH), SizeSpec.FillRemaining(),
                    SizeSpec.Fixed(ButtonWidth(ref ui, "播放全部", IconId.Play))], cells);

            using (ui.Row(cells[0], gap: 0f))
                ui.Cover(a is not null && a.Cover.Length > 0 ? _ctx.Cover(a.Cover, CoverRole.Card) : null, HeadH);

            using (ui.Column(cells[1], gap: 0f))
            {
                ui.TextLine(a?.Name ?? "专辑", 22f, tok.BodyStrong.Color, 34f, bold: true);
                ui.Line(4f);
                using (ui.Row(gap: SpicaKgTheme.Space.Sm))
                {
                    ui.TextLine(a?.Artist ?? "", 13f, tok.Table.SecondaryText, SpicaKgTheme.Size.Inline);
                    if (a is not null && a.PublishDate.Length > 0)
                        ui.Chip(a.PublishDate, tok.Chip.Background, tok.Nav.SectionText);
                    if (!s.AlbumLoading)
                        ui.Chip(CountChip(s.AlbumSongs.Count), tok.Chip.Background, tok.Nav.SectionText);
                }
            }

            using (ui.Column(cells[2], gap: SpicaKgTheme.Space.Sm))
            {
                if (Pressed(ui.PrimaryButton(PageIdBase + 30, "播放全部", IconId.Play)))
                {
                    if (s.AlbumSongs.Count > 0) _store.PlayAll(s.AlbumSongs.Tracks, s.AlbumSourceLabel);
                    else ui.Notice("没有可播放的歌曲");
                }
                if (a is not null)
                {
                    bool fav = s.IsFavoriteAlbum(a);
                    if (Pressed(ui.SoftButton(PageIdBase + 31, fav ? "已收藏" : "收藏",
                            fav ? IconId.LikeFilled : IconId.Like, height: 34f)))
                        _store.ToggleFavoriteAlbum(a);
                }
            }

            if (s.AlbumLoading) DrawListStatus(ref ui, "正在加载专辑…", null);
            else if (s.AlbumError is { } error) DrawListStatus(ref ui, null, error);
            else
            {
                Rect table = DrawSongTable(ref ui, _album, s.AlbumSongs.Count,
                    s.AlbumSongs.IndexOf(s.Playing), s.AlbumSongs.Selected, "这个专辑里还没有歌");
                SongTable.ForwardWheel(ref ui, c, table, _album);
            }
        }
    }


    private static void DrawListStatus(ref Ui ui, string? message, string? error)
    {
        var tok = ui.Theme.ResolvedTokens;
        Rect r = ui.Remaining();
        if (r.H <= 60f) return;

        Rect status = r.Slice(MathF.Min(80f, r.H * 0.25f), 24f);
        if (message is not null)
        {
            DrawSpinner(ref ui, r.CenterX, status.Y, 12f);
            ui.Text(message, status.Slice(24f, 22f), Txt(tok.Table.SecondaryText, 13f, alignX: 0.5f));
        }
        else if (error is not null)
        {

            ui.TextFit(error, status.Deflate(40f, 0f), Txt(ui.Theme.Palette.Danger, 13f, alignX: 0.5f));
        }
    }




    private static readonly Dictionary<long, string> CountCache = new();

    internal static string FormatCount(long value)
    {
        if (CountCache.TryGetValue(value, out var text)) return text;
        text = value >= 10000 ? $"{value / 10000f:0.0}万" : value.ToString();
        if (CountCache.Count < 64) CountCache[value] = text;
        return text;
    }

    private static readonly Dictionary<int, string> CountChipCache = new();


    private static string CountChip(int count)
    {
        if (CountChipCache.TryGetValue(count, out var text)) return text;
        text = $"{count} 首";
        if (CountChipCache.Count < 64) CountChipCache[count] = text;
        return text;
    }

    private static readonly Dictionary<int, string> SpanCache = new();


    private static string FormatSpan(int seconds)
    {
        if (SpanCache.TryGetValue(seconds, out var text)) return text;
        text = PlayerState.FormatSpan(seconds);
        if (SpanCache.Count < 64) SpanCache[seconds] = text;
        return text;
    }
}
