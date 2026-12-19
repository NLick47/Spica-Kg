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
    private const float ScrollBarOutset = Pad - 3f; 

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

    

    
    
    

    private static string SearchSourceLabel(PlayerState s)
        => s.SearchKeyword.Length > 0 ? $"搜索 · {s.SearchKeyword}" : "搜索结果";

    private static string PlaylistSourceLabel(PlayerState s)
    {
        string name = s.OpenPlaylist?.Name ?? "";
        return name.Length > 0 ? name : "歌单";
    }

    private static string ArtistSourceLabel(PlayerState s)
    {
        string name = s.OpenArtist?.Name ?? "";
        return name.Length > 0 ? name : "歌手";
    }

    private static string AlbumSourceLabel(PlayerState s)
    {
        string name = s.OpenAlbum?.Name ?? "";
        return name.Length > 0 ? name : "专辑";
    }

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
        _songTable.Configure(_state, _rows, _playlistManage, _batchSelected);
        return _songTable.Draw(ref ui, view, r, _state, _rows, count, active, selected, emptyText,
            allowAlbum: !ReferenceEquals(_rows, _state.AlbumSongs), _playlistManage, _batchSelected);
    }

    
    
    private static Rect ScrollPage(in Rect page, float height)
    {
        var body = page.Deflate(Pad, 0f).Inset(0f, 18f, 0f, 0f);
        return body.Take(body.W, height);
    }

    
    private static float ScrollViewHeight(in Rect page) => page.H - 30f - BarH - BarMargin - 10f;

    private const float DiscoverShelfCardW = 172f;
    private const float DiscoverShelfCardH = 220f;
    private const float DiscoverShelfCover = 156f;
    private const float DiscoverShelfGap = 4f;
    private const float DiscoverShelfH = 232f;
    private const float DiscoverRankH = 112f;
    private const float DiscoverRankGap = 12f;
    private const float DiscoverHeroH = 292f;
    private const float DiscoverTopGap = 16f;
    private const float DiscoverCardGap = 14f;
    private const float DiscoverChannelCardH = 184f;

    private const float RecommendedTagH = 28f;
    private const float RecommendedTagGapX = 8f;
    private const float RecommendedTagGapY = 6f;
    private const int RecommendedTagLimit = 12;
    private readonly record struct RecommendedTagPill(string Label, float X, float Y, float W);

    private readonly List<string> _recommendedTags = new();
    private readonly List<RecommendedTagPill> _recommendedTagPills = new();
    private Playlist[]? _recommendedTagSource;
    private float _recommendedTagWidth = -1f;
    private float _recommendedTagsHeight;
    private Playlist[]? _recommendedViewSource;
    private string _recommendedViewFilter = "\0";
    private string _recommendedViewTag = "\0";
    private int _recommendedViewSort = -1;
    private int[] _recommendedVisibleIndices = [];
    private Playlist[] _recommendedVisible = [];

    private static readonly string[] DiscoverTrackLabels = ["01", "02", "03", "04", "05"];

    // 亮色模式下按封面主色生成的标题色可能偏亮，必要时向深色文字收敛以保证可读性。
    private static Color ReadableLightInk(Color tint, Color ink, float mix, float maxLuminance)
    {
        Color result = Color.Lerp(tint, ink, mix);
        float lum = ColorTone.Luminance(result);
        if (lum <= maxLuminance) return result;
        float target = ColorTone.Luminance(ink);
        float t = Math.Clamp((lum - maxLuminance) / MathF.Max(0.01f, lum - target), 0f, 1f);
        return Color.Lerp(result, ink, t);
    }

    private void DrawDiscover(ref Ui ui, in Rect c)
    {
        float viewH = ScrollViewHeight(c);
        using (ui.Column(ScrollPage(c, viewH), gap: 0f))
        using (ui.ScrollView("discover", viewH, _discoverContent, ScrollBarOutset)) { }
    }

    
    private void DrawDiscoverContent(ref Ui ui)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        var pls = s.Playlists;
        var ranks = s.Ranks;
        var channels = s.Channels;
        if (channels.Length > 0) s.DiscoverChannel = Math.Clamp(s.DiscoverChannel, 0, channels.Length - 1);
        Rect area = ui.Context.VisibleRect;
        float w = area.W;

        ui.Line(4f);

        
        Rect head = ui.Line(34f);
        ui.TextFit("探索发现", new Rect(head.X, head.Y, MathF.Max(0f, head.W - 72f), head.H),
            Txt(tok.BodyStrong.Color, 22f, bold: true, letterSpacing: 0.2f));
        bool light = SpicaKgTheme.IsLight;
        float shuffleW = ui.MeasureText("换一批", SpicaKgTheme.ScaleFor(12f)) + 18f;
        var shuffle = new Rect(head.Right - shuffleW, head.CenterY - 14f, shuffleW, 28f);
        var shuffleSt = ui.Action(DiscoverIdBase + 60, shuffle, focusRadius: 14f);
        if (shuffleSt.HoverT > 0.01f)
            ui.Box(shuffle, Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, shuffleSt.HoverT), 14f));
        Color shuffleInk = light ? tok.Table.SecondaryText : tok.Nav.SectionText;
        ui.Text("换一批", shuffle, Txt(Color.Lerp(shuffleInk, tok.Table.RowText, shuffleSt.HoverT), 12f, alignX: 0.5f));
        if (Pressed(shuffleSt) && channels.Length > 1)
            s.DiscoverChannel = (s.DiscoverChannel + 1) % channels.Length;

        if (channels.Length > 0)
        {
            ui.Line(14f);
            int active = s.DiscoverChannel;
            float rightW = Math.Clamp(w * 0.36f, 260f, 350f);
            if (w >= 680f)
            {
                Span<Rect> cells = stackalloc Rect[2];
                ui.Row(ui.Line(DiscoverHeroH), DiscoverTopGap,
                    [SizeSpec.FillRemaining(), SizeSpec.Fixed(rightW)], cells);
                DrawDiscoverHero(ref ui, cells[0], channels, active);
                DrawDiscoverRisingPanel(ref ui, cells[1], s);
            }
            else
            {
                DrawDiscoverHero(ref ui, ui.Line(DiscoverHeroH), channels, active);
                ui.Line(12f);
                DrawDiscoverRisingPanel(ref ui, ui.Line(250f), s);
            }
        }

        if (pls.Length > 0)
        {
            ui.Line(22f);
            _discoverShelfTarget = Math.Clamp(_discoverShelfTarget, 0f, DiscoverShelfMaxOffset(pls.Length, w));
            DrawDiscoverPlaylistHead(ref ui, ui.Line(28f), pls.Length, tok);
            ui.Line(6f);
            DrawDiscoverShelf(ref ui, ui.Line(DiscoverShelfH), pls);
        }

        if (channels.Length > 1)
        {
            int active = s.DiscoverChannel;
            int cardCount = Math.Min(3, channels.Length - 1);
            int cols = Math.Min(cardCount, w >= 760f ? 3 : 2);
            int rows = (cardCount + cols - 1) / cols;
            ui.Line(22f);
            DrawDiscoverTitle(ref ui, ui.Line(24f), "推荐频道", tok);
            ui.Line(8f);
            var grid = new GridLayout(ui.Line(rows * DiscoverChannelCardH + Math.Max(0, rows - 1) * DiscoverCardGap),
                cols, DiscoverCardGap, DiscoverChannelCardH);
            for (int k = 0; k < cardCount; k++)
            {
                var card = grid.Cell(k);
                if (!ui.IsVisible(card)) continue;
                DrawDiscoverChannelCard(ref ui, card, channels, (active + 1 + k) % channels.Length, k);
            }
        }

        if (ranks.Length > 0)
        {
            ui.Line(22f);
            DrawDiscoverTitle(ref ui, ui.Line(24f), "榜单精选", tok);
            ui.Line(8f);
            int cols = w >= 760f ? 3 : 2;
            int rows = (ranks.Length + cols - 1) / cols;
            var grid = new GridLayout(ui.Line(rows * DiscoverRankH + Math.Max(0, rows - 1) * DiscoverRankGap),
                cols, DiscoverRankGap, DiscoverRankH);
            for (int j = 0; j < ranks.Length; j++)
            {
                var card = grid.Cell(j);
                if (!ui.IsVisible(card)) continue;
                DrawDiscoverRankCard(ref ui, card, ranks[j], j);
            }
        }
        ui.Line(12f);
    }

    private static void DrawDiscoverTitle(ref Ui ui, in Rect head, string title, ThemeTokens tok)
    {
        ui.Text(title, new Rect(head.X, head.Y, MathF.Min(head.W, 220f), head.H),
            Txt(tok.BodyStrong.Color, 18f, bold: true, letterSpacing: 0.2f));
    }

    
    private static bool TryGetRisingRank(PlayerState s, out Rank rank)
    {
        var ranks = s.Ranks;
        for (int i = 0; i < ranks.Length; i++)
            if (string.Equals(ranks[i].Name, "飙升榜", StringComparison.Ordinal) || ranks[i].Name == "上升最快")
            {
                rank = ranks[i];
                return true;
            }
        if (ranks.Length > 2)
        {
            rank = ranks[2];
            return true;
        }
        rank = null!;
        return false;
    }

    private void DrawDiscoverRisingPanel(ref Ui ui, in Rect panel, PlayerState s)
    {
        var tok = ui.Theme.ResolvedTokens;
        ui.Box(panel, Outline(tok.Card.Background, tok.Card.Border, 20f));
        if (!TryGetRisingRank(s, out var rank)) return;
        int[] rankTracks = s.TracksOf(rank.SongIds);
        ui.Text("飙升榜", new Rect(panel.X + 18f, panel.Y + 15f, MathF.Max(0f, panel.W - 36f), 22f),
            Txt(tok.BodyStrong.Color, 14f, bold: true, letterSpacing: 0.1f));

        float top = panel.Y + 46f;
        float rowH = MathF.Min(40f, MathF.Max(28f, (panel.Bottom - 12f - top) / 5f));
        Color hoverBg = tok.Nav.HoverBackground;
        int shown = 0;
        for (int i = 0; i < rank.SongIds.Length && shown < 5; i++)
        {
            int track = s.IndexOf(rank.SongIds[i]);
            if ((uint)track >= (uint)s.SongCount) continue;
            var song = s[track];
            var row = new Rect(panel.X + 8f, top + shown * rowH, panel.W - 16f, rowH);
            var st = ui.Action(DiscoverIdBase + 80 + shown, row, focusRadius: 10f);
            bool playing = track == s.Playing;
            if (playing)
                ui.Box(row, Fill(tok.Nav.SelectedBackground, 10f));
            else if (st.HoverT > 0.01f)
                ui.Box(row, Fill(Color.Lerp(Color.Transparent, hoverBg, st.HoverT), 10f));

            ui.Text(DiscoverTrackLabels[shown], new Rect(row.X + 10f, row.Y, 22f, row.H),
                Txt(shown == 0 || playing ? tok.Nav.ActiveIndicator : tok.Nav.SectionText, 11f, bold: shown == 0 || playing));
            float textX = row.X + 34f;
            float textW = MathF.Max(0f, row.W - 44f);
            Color titleInk = playing ? tok.Nav.ActiveIndicator : tok.Table.RowText;
            ui.TextFit(song.Title, new Rect(textX, row.Y + 4f, textW, 17f), Txt(titleInk, 12.5f, bold: playing));
            ui.TextFit(song.Artist, new Rect(textX, row.Y + 21f, textW, 14f), Txt(tok.Table.SecondaryText, 10.5f));
            if (Pressed(st))
            {
                int at = Array.IndexOf(rankTracks, track);
                if (at >= 0) _store.PlayFrom(rankTracks, at, rank.Name);
                else _store.Play(track);
            }
            shown++;
        }
    }

    
    private void DrawDiscoverHero(ref Ui ui, in Rect hero, DiscoverChannel[] channels, int active)
    {
        var s = _state;
        var ch = channels[active];
        bool light = SpicaKgTheme.IsLight;
        string coverKey = ch.Songs.Length > 0 ? ch.Songs[0].Cover : "";
        var cover = coverKey.Length > 0 ? _ctx.Cover(coverKey, CoverRole.Hero) : null;
        var wash = HeroWash(coverKey);
        Color bgA = ui.AnimColor(AnimIdBase + 401, wash.BgA, 0.20f);
        Color bgB = ui.AnimColor(AnimIdBase + 402, wash.BgB, 0.20f);
        Color glowTop = ui.AnimColor(AnimIdBase + 403, wash.GlowTop, 0.20f);
        Color glowSide = ui.AnimColor(AnimIdBase + 404, wash.GlowSide, 0.20f);
        var tone = ColorTone.OnMedia(bgB);
        var ink = tone.Ink;
        var dim = tone.InkDim;
        float swap = ui.KeyFade(DiscoverIdBase + 41, ch.Id, 0.28f);

        const float Radius = 20f;
        ui.Shadow(hero, Radius, light ? new Color(18, 22, 34, 30) : new Color(0, 0, 0, 80));
        using (ui.ClipRounded(hero, Radius))
        {
            ui.GradientRect(hero, Gradient.Diagonal(bgA, bgB));
            ui.GlowEllipse(hero.X + hero.W * 0.88f, hero.Y - hero.H * 0.18f,
                hero.W * 0.42f, hero.H * 0.95f, glowTop);
            ui.GlowEllipse(hero.X, hero.Y + hero.H * 1.12f,
                hero.W * 0.38f, hero.H * 0.90f, glowSide);
        }

        const float Pad = 20f;
        float coverSize = hero.W >= 540f ? 188f : hero.W >= 450f ? 164f : 136f;
        var coverRect = new Rect(hero.X + Pad, hero.Y + (hero.H - coverSize) * 0.5f, coverSize, coverSize);
        const float CoverRadius = 16f;
        var coverSt = ui.Action(DiscoverIdBase + 21, coverRect, focusRadius: CoverRadius);
        ui.Shadow(coverRect, CoverRadius, light ? new Color(18, 22, 34, 64) : new Color(0, 0, 0, 110));
        bool coverFading = ui.CrossFadeImage(DiscoverIdBase + 40, coverRect, cover, WidgetId.Hash(coverKey), 0.32f);
        if (!coverFading && cover is null)
        {
            // 用不透明渐变盖住阴影中心，避免亮色模式下出现一块发灰的方形阴影。
            Color coverFrom = Color.Lerp(bgA, Color.White, 0.12f);
            Color coverTo = Color.Lerp(bgB, light ? new Color(30, 30, 34) : Color.Black, light ? 0.04f : 0.12f);
            ui.Box(coverRect, new BoxStyle
            {
                Gradient = Gradient.Diagonal(coverFrom, coverTo),
                Border = Color.Transparent, BorderWidth = 0f, Radius = CoverRadius, Padding = 0f,
            });
            ui.Icon(IconId.Music, coverRect.Center(44f, 44f), dim);
        }
        if (coverSt.HoverT > 0.01f)
        {
            ui.Box(coverRect, Fill(Color.Black.WithAlpha(0.34f * coverSt.HoverT), CoverRadius));
            ui.Text("播放", coverRect, Txt(Color.White.WithAlpha(coverSt.HoverT), 13f, bold: true, alignX: 0.5f));
        }
        ui.Box(coverRect, Outline(Color.Transparent,
            Color.White.WithAlpha(light ? 0.35f : 0.16f), CoverRadius));

        float infoX = coverRect.Right + 20f;
        float infoRight = hero.Right - Pad;
        float infoW = MathF.Max(0f, infoRight - infoX);
        float top = hero.Y + Pad;
        float btnW = MathF.Max(76f, ui.MeasureText("播放全部", SpicaKgTheme.ScaleFor(12f), 0f, bold: true) + 24f);
        var playBtn = new Rect(infoRight - btnW, top, btnW, 30f);
        var btnSt = ui.Action(DiscoverIdBase + 20, playBtn, focusRadius: 15f);
        using (ui.PushOpacity(swap))
        {
            float titleW = MathF.Max(0f, infoW - btnW - 10f);
            ui.TextFit(ch.Title, new Rect(infoX, top, titleW, 30f),
                Txt(ink, 22f, bold: true, letterSpacing: 0.2f));
        }
        using (ui.PushTransform(playBtn, 1f - 0.035f * btnSt.PressT))
        {
            var bg = light
                ? Color.Lerp(new Color(30, 30, 34), new Color(48, 48, 54), btnSt.HoverT)
                : Color.Lerp(Color.White, new Color(237, 237, 242), btnSt.HoverT);
            ui.Box(playBtn, Fill(bg, 15f));
            ui.Text("播放全部", playBtn, Txt(light ? Color.White : new Color(21, 21, 25), 12f, bold: true, alignX: 0.5f));
        }

        var channelTracks = s.ChannelTracks[active];
        int previews = Math.Min(4, channelTracks.Length);
        float listTop = top + 30f + 14f;
        const float RowH = 40f;
        using (ui.PushOpacity(swap))
        {
            for (int k = 0; k < previews; k++)
            {
                int track = channelTracks[k];
                if ((uint)track >= (uint)s.SongCount) continue;
                var song = s[track];
                var row = new Rect(infoX, listTop + k * RowH, infoW, RowH);
                var rowSt = ui.Action(DiscoverIdBase + 10 + k, row, focusRadius: 9f);
                if (rowSt.HoverT > 0.01f)
                {
                    Color hot = Color.White.WithAlpha((light ? 0.34f : 0.09f) * rowSt.HoverT);
                    ui.Box(new Rect(row.X - 6f, row.Y + 1f, row.W + 12f, row.H - 2f), Fill(hot, 9f));
                }
                ui.Text(DiscoverTrackLabels[k], new Rect(row.X + 8f, row.Y, 22f, row.H), Txt(dim, 11f));
                float titleX = row.X + 32f;
                float rightLimit = row.Right - 8f;
                float artistW = MathF.Min(ui.MeasureText(song.Artist, SpicaKgTheme.ScaleFor(11.5f)), 138f);
                float artistX = rightLimit - artistW;
                float titleW = MathF.Max(40f, artistX - 8f - titleX);
                ui.TextFit(song.Title, new Rect(titleX, row.Y, titleW, row.H), Txt(ink, 13f, bold: true));
                if (artistW > 12f && titleW > 76f)
                    ui.TextFit(song.Artist, new Rect(artistX, row.Y, artistW, row.H), Txt(dim, 11.5f));
                if (Pressed(rowSt)) _store.PlayFrom(channelTracks, k, ch.Title);
            }
        }
        if (channelTracks.Length > 0 && (Pressed(btnSt) || Pressed(coverSt)))
            _store.PlayAll(channelTracks, ch.Title);

        ui.Box(hero, Outline(Color.Transparent, light ? new Color(30, 30, 34, 18) : Color.White.WithAlpha(0.11f), Radius));
    }

    
    private void DrawDiscoverChannelCard(ref Ui ui, in Rect card, DiscoverChannel[] channels, int channelIndex, int slot)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        var ch = channels[channelIndex];
        bool light = SpicaKgTheme.IsLight;
        int cardId = DiscoverIdBase + 500 + slot;
        var cardSt = ui.Action(cardId, card, focusRadius: 18f);
        float hover = cardSt.HoverT;
        var r = card.Offset(0f, -2f * hover);
        string coverKey = ch.Songs.Length > 0 ? ch.Songs[0].Cover : "";
        var palette = _assets.Palette(coverKey);
        Color tint = palette?.Top ?? SpicaKgTheme.Accent;
        Color bg = Color.Lerp(tok.Card.Background, tint, light ? 0.10f : 0.13f);
        Color bgHover = Color.Lerp(bg, tint, light ? 0.14f : 0.22f);
        ui.Box(r, Outline(Color.Lerp(bg, bgHover, hover),
            Color.Lerp(tok.Card.Border, SpicaKgTheme.LineStrong, hover * 0.7f), 18f));

        const float Pad = 14f;
        var coverRect = new Rect(r.X + Pad, r.Y + Pad, 78f, 78f);
        var cover = coverKey.Length > 0 ? _ctx.Cover(coverKey, CoverRole.Card) : null;
        if (cover is { } img) ui.Image(img, coverRect);
        else
        {
            Color coverFrom = Color.Lerp(tok.Card.Background, tint, light ? 0.22f : 0.30f);
            Color coverTo = Color.Lerp(tok.Card.Background, tint, light ? 0.36f : 0.42f);
            ui.Box(coverRect, Grad(coverFrom, coverTo, 14f));
            Color iconInk = light
                ? ReadableLightInk(tint, tok.BodyStrong.Color, 0.55f, 0.36f)
                : Color.Lerp(tint, Color.White, 0.55f);
            ui.Icon(IconId.Music, coverRect.Center(28f, 28f), iconInk);
        }

        float x = coverRect.Right + 12f;
        float w = MathF.Max(0f, r.Right - Pad - x);
        Color titleInk = light
            ? ReadableLightInk(tint, tok.BodyStrong.Color, 0.45f, 0.32f)
            : Color.Lerp(tint, Color.White, 0.42f);
        if (!light && titleInk.R + titleInk.G + titleInk.B < 360)
            titleInk = Color.Lerp(titleInk, Color.White, 0.35f);
        ui.TextFit(ch.Title, new Rect(x, r.Y + Pad, w, 22f), Txt(titleInk, 17f, bold: true, letterSpacing: 0.2f));

        int previews = Math.Min(3, ch.Songs.Length);
        float sy = r.Y + Pad + 27f;
        for (int k = 0; k < previews; k++)
        {
            var song = ch.Songs[k];
            ui.TextFit(song.Title, new Rect(x, sy, w, 16f), Txt(tok.Table.RowText, 12f, bold: true));
            ui.TextFit(song.Artist, new Rect(x, sy + 16f, w, 14f), Txt(tok.Table.SecondaryText, 10.5f));
            sy += 32f;
        }

        float playW = MathF.Max(48f, ui.MeasureText("播放全部", SpicaKgTheme.ScaleFor(12f), 0f, bold: true) + 12f);
        var playRect = new Rect(r.Right - Pad - playW, r.Bottom - Pad - 22f, playW, 22f);
        using (ui.PriorityOver(cardId))
        {
            var playSt = ui.Action(DiscoverIdBase + 520 + slot, playRect, focusRadius: 8f);
            if (playSt.HoverT > 0.01f)
                ui.Box(playRect, Fill(Color.Lerp(Color.Transparent,
                    light ? Color.White.WithAlpha(0.55f) : tok.Nav.HoverBackground, playSt.HoverT), 8f));
            ui.Text("播放全部", playRect, Txt(Color.Lerp(titleInk, tok.BodyStrong.Color, playSt.HoverT * 0.4f), 12f,
                bold: true, alignX: 1f));
            if (Pressed(playSt) && s.ChannelTracks[channelIndex].Length > 0)
                _store.PlayAll(s.ChannelTracks[channelIndex], ch.Title);
        }
        if (Pressed(cardSt)) s.DiscoverChannel = channelIndex;
    }

    
    private (Color BgA, Color BgB, Color GlowTop, Color GlowSide) HeroWash(string coverKey)
    {
        bool light = SpicaKgTheme.IsLight;
        var palette = _assets.Palette(coverKey);
        var vivid = palette?.Top ?? SpicaKgTheme.Accent;
        var second = palette?.Bottom ?? SpicaKgTheme.GradTo;
        var baseTone = Color.Lerp(second, SpicaKgTheme.AccentAlt, 0.22f);
        if (light)
        {
            return (
                Color.Lerp(vivid, Color.White, 0.86f),
                Color.Lerp(baseTone, Color.White, 0.70f),
                Color.Lerp(vivid, Color.White, 0.28f).WithAlpha(0.55f),
                Color.Lerp(vivid, Color.White, 0.55f).WithAlpha(0.38f));
        }
        return (
            Color.Lerp(baseTone, new Color(40, 40, 46), 0.30f),
            Color.Lerp(second, new Color(22, 22, 28), 0.66f),
            Color.Lerp(vivid, Color.Black, 0.25f).WithAlpha(0.36f),
            Color.Lerp(vivid, Color.Black, 0.50f).WithAlpha(0.30f));
    }

    private static float DiscoverShelfMaxOffset(int count, float viewW)
        => count <= 0 ? 0f : MathF.Max(0f, count * (DiscoverShelfCardW + DiscoverShelfGap) - DiscoverShelfGap - viewW);

    private void DrawDiscoverPlaylistHead(ref Ui ui, in Rect head, int count, ThemeTokens tok)
    {
        bool light = SpicaKgTheme.IsLight;
        float titleW = ui.MeasureText("推荐歌单", SpicaKgTheme.ScaleFor(18f), 0.2f, bold: true) + 1f;
        ui.Text("推荐歌单", head.Take(titleW, head.H), Txt(tok.BodyStrong.Color, 18f, bold: true, letterSpacing: 0.2f));

        float maxOffset = DiscoverShelfMaxOffset(count, head.W);
        float step = MathF.Max(220f, head.W * 0.72f);
        const float Arrow = 30f;
        var next = new Rect(head.Right - Arrow, head.CenterY - Arrow * 0.5f, Arrow, Arrow);
        var prev = new Rect(next.X - 8f - Arrow, head.CenterY - Arrow * 0.5f, Arrow, Arrow);
        float moreW = ui.MeasureText("更多", SpicaKgTheme.ScaleFor(12f)) + 20f;
        var more = new Rect(prev.X - 12f - moreW, head.CenterY - 14f, moreW, 28f);

        if (DrawDiscoverShelfArrow(ref ui, DiscoverIdBase + 30, prev, IconId.ChevronLeft, _discoverShelfTarget > 0.5f))
            _discoverShelfTarget = MathF.Max(0f, _discoverShelfTarget - step);
        if (DrawDiscoverShelfArrow(ref ui, DiscoverIdBase + 31, next, IconId.ChevronRight, _discoverShelfTarget < maxOffset - 0.5f))
            _discoverShelfTarget = MathF.Min(maxOffset, _discoverShelfTarget + step);

        var moreSt = ui.Action(DiscoverIdBase + 32, more, focusRadius: 14f);
        if (moreSt.HoverT > 0.01f)
            ui.Box(more, Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, moreSt.HoverT), 14f));
        Color moreInk = light ? tok.Table.SecondaryText : tok.Nav.SectionText;
        ui.Text("更多", more, Txt(Color.Lerp(moreInk, tok.Table.RowText, moreSt.HoverT), 12f, alignX: 0.5f));
        if (Pressed(moreSt)) _state.Page = Page.RecommendedPlaylists;
    }

    
    private static bool DrawDiscoverShelfArrow(ref Ui ui, int id, in Rect r, IconId icon, bool enabled)
    {
        var tok = ui.Theme.ResolvedTokens;
        bool light = SpicaKgTheme.IsLight;
        var st = ui.Action(id, r, focusable: enabled, focusRadius: r.H * 0.5f);
        using (ui.PushTransform(r, 1f - 0.08f * st.PressT))
        {
            var fill = light
                ? Color.Lerp(new Color(0, 0, 0, 9), new Color(0, 0, 0, 20), st.HoverT)
                : Color.Lerp(Color.White.WithAlpha(0.055f), Color.White.WithAlpha(0.125f), st.HoverT);
            var rim = light
                ? Color.Lerp(new Color(0, 0, 0, 26), new Color(0, 0, 0, 51), st.HoverT)
                : Color.Lerp(Color.White.WithAlpha(0.12f), Color.White.WithAlpha(0.22f), st.HoverT);
            ui.Box(r, Outline(fill, rim, r.H * 0.5f));
            var ink = Color.Lerp(tok.Nav.ItemText, tok.Table.RowText, st.HoverT);
            ui.Icon(icon, r.Center(16f, 16f), enabled ? ink : ink.WithAlpha(0.32f));
        }
        return enabled && (st.Clicked || st.Activated);
    }

    
    private void DrawDiscoverShelf(ref Ui ui, in Rect shelf, Playlist[] pls)
    {
        float maxOffset = DiscoverShelfMaxOffset(pls.Length, shelf.W);
        _discoverShelfTarget = Math.Clamp(_discoverShelfTarget, 0f, maxOffset);

        if (!ui.Context.MeasureOnly && ui.Hit(shelf))
        {
            float wheel = ui.Context.Input.WheelPixelsX;
            if (MathF.Abs(wheel) > 0.01f)
                _discoverShelfTarget = Math.Clamp(_discoverShelfTarget + wheel, 0f, maxOffset);
        }

        float offset = ui.AnimValue(AnimIdBase + 450, _discoverShelfTarget, 0.10f);
        offset = Math.Clamp(offset, 0f, maxOffset);

        using (ui.Clip(shelf))
        {
            float cardY = shelf.Y + 4f;
            for (int i = 0; i < pls.Length; i++)
            {
                float cardX = shelf.X + i * (DiscoverShelfCardW + DiscoverShelfGap) - offset;
                if (cardX + DiscoverShelfCardW < shelf.X || cardX > shelf.Right) continue;
                DrawDiscoverPlaylistCard(ref ui, new Rect(cardX, cardY, DiscoverShelfCardW, DiscoverShelfCardH), pls[i], i);
            }
        }
    }

    private void DrawDiscoverPlaylistCard(ref Ui ui, in Rect card, Playlist p, int index)
    {
        var tok = ui.Theme.ResolvedTokens;
        bool light = SpicaKgTheme.IsLight;
        int cardId = DiscoverIdBase + 100 + index;
        var cardSt = ui.Action(cardId, card, focusRadius: 18f);
        float hover = cardSt.HoverT;
        var r = card.Offset(0f, -2f * hover);
        if (hover > 0.01f)
        {
            if (light) ui.Shadow(r, 18f, tok.Card.Shadow.MultiplyAlpha(0.45f * hover));
            Color hoverBg = light ? tok.Card.Background : tok.Nav.HoverBackground;
            ui.Box(r, Fill(Color.Lerp(Color.Transparent, hoverBg, hover), 18f));
        }

        const float Pad = 8f;
        const float CoverRadius = 14f;
        var coverRect = new Rect(r.X + Pad, r.Y + Pad, DiscoverShelfCover, DiscoverShelfCover);
        string coverKey = _ctx.PlaylistCoverSource(_state, p);
        if (coverKey.Length > 0 && _ctx.Cover(coverKey, CoverRole.Card) is { } img) ui.Image(img, coverRect);
        else PlaylistCard.DrawPlaceholder(ref ui, coverRect, p, CoverRadius);

        if (p.Plays > 0)
        {
            float pw = ui.MeasureText($"{FormatCount(p.Plays)} 播放", SpicaKgTheme.ScaleFor(11f), 0f, bold: true) + 14f;
            var pill = new Rect(coverRect.X + 8f, coverRect.Bottom - 28f, pw, 20f);
            ui.Box(pill, Fill(Color.Black.WithAlpha(0.55f), 10f));
            ui.Text($"{FormatCount(p.Plays)} 播放", pill, Txt(Color.White, 11f, bold: true, alignX: 0.5f));
        }

        float titleTop = coverRect.Bottom + 9f;
        string title = p.Name.Replace('\n', ' ').Replace('\r', ' ');
        string owner = p.Owner.Replace('\n', ' ').Replace('\r', ' ');
        ui.TextFit(title, new Rect(r.X + 10f, titleTop, r.W - 20f, 19f), Txt(tok.Table.RowText, 13f, bold: true));
        ui.TextFit(owner, new Rect(r.X + 10f, titleTop + 22f, r.W - 20f, 16f), Txt(tok.Table.SecondaryText, 12f));

        var fab = new Rect(coverRect.Right - 44f, coverRect.Bottom - 44f, 36f, 36f);
        using var fabPriority = ui.PriorityOver(cardId);
        var fabSt = ui.Action(DiscoverIdBase + 200 + index, fab, focusRadius: 18f);
        if (hover > 0.01f)
        {
            float scale = 0.9f + 0.1f * hover - 0.05f * fabSt.PressT + 0.06f * fabSt.HoverT;
            using (ui.PushTransform(fab, scale))
            {
                ui.Box(fab, Fill(SpicaKgTheme.Accent.WithAlpha(hover), 18f));
                ui.Icon(IconId.Play, fab.Center(15f, 15f), Color.White.WithAlpha(hover));
            }
        }
        if (Pressed(fabSt)) _store.OpenPlaylist(p, play: true);
        else if (Pressed(cardSt)) _store.OpenPlaylist(p);
    }

    
    private void DrawDiscoverRankCard(ref Ui ui, in Rect card, Rank rank, int j)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        int cardId = PageIdBase + 360 + j;
        var cardSt = ui.Action(cardId, card, focusRadius: 16f);
        float hover = cardSt.HoverT;
        var r = card.Offset(0f, -1.5f * hover);
        if (hover > 0.01f) ui.Shadow(r, 16f, tok.Card.Shadow.MultiplyAlpha(hover));
        ui.Box(r, Outline(
            Color.Lerp(tok.Card.Background, tok.Nav.HoverBackground, 0.35f * hover),
            Color.Lerp(tok.Card.Border, SpicaKgTheme.LineStrong, hover), 16f));

        const float Pad = 12f;
        float coverSize = r.H - Pad * 2f;
        var coverRect = new Rect(r.X + Pad, r.Y + Pad, coverSize, coverSize);
        int firstTrack = rank.SongIds.Length > 0 ? s.IndexOf(rank.SongIds[0]) : -1;
        string coverKey = firstTrack >= 0 ? s[firstTrack].Cover : "";
        if (coverKey.Length > 0 && _ctx.Cover(coverKey, CoverRole.Card) is { } img) ui.Image(img, coverRect);
        else
        {
            ui.Box(coverRect, Fill(SpicaKgTheme.Surface3, 12f));
            ui.Icon(IconId.Music, coverRect.Center(28f, 28f), tok.Nav.SectionText);
        }

        float textX = coverRect.Right + Pad;
        float textW = MathF.Max(0f, r.Right - Pad - textX);
        float btnW = MathF.Max(42f, ui.MeasureText("播放", SpicaKgTheme.ScaleFor(11f), 0f, bold: true) + 18f);
        var playRect = new Rect(r.Right - Pad - btnW, r.Y + Pad, btnW, 24f);
        ui.TextFit(rank.Name, new Rect(textX, r.Y + Pad, MathF.Max(30f, playRect.X - 8f - textX), 22f),
            Txt(tok.BodyStrong.Color, 14f, bold: true, letterSpacing: 0.1f));

        using (ui.PriorityOver(cardId))
        {
            var playSt = ui.Action(PageIdBase + 380 + j, playRect, focusRadius: 12f);
            ui.Box(playRect, Outline(
                Color.Lerp(SpicaKgTheme.Surface2, SpicaKgTheme.Surface3, playSt.HoverT), tok.Chip.Border, 12f));
            ui.Text("播放", playRect, Txt(Color.Lerp(tok.Chip.Text, tok.Table.RowText, playSt.HoverT), 11f, bold: true, alignX: 0.5f));
            if (Pressed(playSt)) _store.PlayAll(s.TracksOf(rank.SongIds), rank.Name);

            const float RowH = 17f;
            const float RowGap = 4f;
            float rowsY = r.Y + Pad + 26f;
            for (int k = 0; k < rank.SongIds.Length && k < 3; k++)
            {
                int track = s.IndexOf(rank.SongIds[k]);
                if (track < 0) continue;
                var song = s[track];
                var row = new Rect(textX, rowsY + k * (RowH + RowGap), textW, RowH);
                var rowSt = ui.Action(Interaction.Mix(PageIdBase + 300, j * 8 + k), row, focusRadius: 6f, drawFocusRing: false);
                if (rowSt.HoverT > 0.01f)
                    ui.Box(new Rect(row.X - 4f, row.Y, row.W + 8f, row.H),
                        Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, rowSt.HoverT), 6f));
                ui.Text($"{k + 1:00}", new Rect(row.X, row.Y, 18f, row.H),
                    Txt(k == 0 ? tok.Nav.ActiveIndicator : tok.Nav.SectionText, 11f, bold: true));
                ui.TextFit(song.Title, new Rect(row.X + 20f, row.Y, MathF.Max(0f, row.W - 20f), row.H),
                    Txt(tok.Table.SecondaryText, 12f));
                if (Pressed(rowSt))
                {
                    int[] rankTracks = s.TracksOf(rank.SongIds);
                    int at = Array.IndexOf(rankTracks, track);
                    if (at >= 0) _store.PlayFrom(rankTracks, at, rank.Name);
                    else _store.Play(track);
                }
            }
        }
        if (Pressed(cardSt)) _store.PlayAll(s.TracksOf(rank.SongIds), rank.Name);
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
            var band = new Rect(area.X, area.Y, area.W, bandH);
            var table = new Rect(area.X, area.Y + bandH, area.W, area.H - bandH);

            _activeTable = _history;
            _songTable.Configure(s, s.History, _playlistManage, _batchSelected);
            _history.RowCount = count;
            _history.ActiveRow = s.History.IndexOf(s.Playing);
            _history.SelectedRow = s.History.Selected;
            
            SongTable.LayoutColumns(_history, table.W, playTime: true);
            
            _history.ScrollBarOutset = ScrollBarOutset;
            ui.Table(_history, table);
            if (empty)
                ui.Text(s.HistoryTotal == 0 ? "还没有播放记录" : "没有匹配的歌曲", table.Slice(40f, 24f),
                    Txt(tok.Nav.SectionText, 13f, alignX: 0.5f));
            else
                DrawHistoryBand(ref ui, band);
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
            PlaylistCard.DrawGrid(ref ui, _ctx, s, fav, favArea, PageIdBase + 200);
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
        PlaylistCard.DrawGrid(ref ui, _ctx, s, first, firstArea, PageIdBase + 100);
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

        RebuildRecommendedTags(ref ui, s, w);
        if (s.RecommendedTag.Length > 0 && !_recommendedTags.Contains(s.RecommendedTag))
            s.RecommendedTag = "";
        RebuildRecommendedVisible(s);
        SyncRecommendedRecords(s);

        var visible = _recommendedVisible;
        int total = s.Playlists.Length;
        string keyword = s.RecommendedFilter.Trim();
        bool filtering = keyword.Length > 0 || s.RecommendedTag.Length > 0;

        ui.Line(6f);
        Rect head = ui.Line(48f);
        ui.TextFit("推荐歌单", new Rect(head.X, head.Y, head.W, 30f),
            Txt(tok.BodyStrong.Color, 22f, bold: true, letterSpacing: 0.2f));
        string subtitle = total == 0
            ? "发现更多好歌单"
            : filtering
                ? $"筛选后 {visible.Length} / {total} 个歌单"
                : $"根据你的口味推荐 · 共 {total} 个歌单";
        ui.TextFit(subtitle, new Rect(head.X, head.Y + 29f, head.W, 18f),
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
            PlaylistCard.DrawRecommendedGrid(ref ui, _ctx, s, visible, grid,
                RecommendedIdBase + 1000, RecommendedIdBase + 5000);
        }
        ui.Line(16f);
    }

    private void RebuildRecommendedTags(ref Ui ui, PlayerState s, float width)
    {
        if (ReferenceEquals(_recommendedTagSource, s.Playlists)
            && MathF.Abs(_recommendedTagWidth - width) < 0.5f)
            return;
        _recommendedTagSource = s.Playlists;
        _recommendedTagWidth = width;
        _recommendedTags.Clear();

        if (s.Playlists.Length > 0)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < s.Playlists.Length; i++)
            {
                var tags = s.Playlists[i].Tags;
                for (int j = 0; j < tags.Length; j++)
                {
                    string tag = tags[j];
                    if (tag.Length == 0) continue;
                    counts.TryGetValue(tag, out int n);
                    counts[tag] = n + 1;
                }
            }

            var ranked = new List<KeyValuePair<string, int>>(counts);
            ranked.Sort(static (a, b) =>
            {
                int byCount = b.Value.CompareTo(a.Value);
                return byCount != 0 ? byCount : string.CompareOrdinal(a.Key, b.Key);
            });
            int take = Math.Min(RecommendedTagLimit, ranked.Count);
            for (int i = 0; i < take; i++) _recommendedTags.Add(ranked[i].Key);
        }

        _recommendedTagPills.Clear();
        _recommendedTagsHeight = 0f;
        if (_recommendedTags.Count == 0) return;

        float x = 0f, y = 0f;
        float scale = SpicaKgTheme.ScaleFor(12f);
        PlaceRecommendedTagPill(ref ui, width, scale, "全部", ref x, ref y);
        for (int i = 0; i < _recommendedTags.Count; i++)
            PlaceRecommendedTagPill(ref ui, width, scale, _recommendedTags[i], ref x, ref y);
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

    private void RebuildRecommendedVisible(PlayerState s)
    {
        if (ReferenceEquals(_recommendedViewSource, s.Playlists)
            && _recommendedViewSort == s.RecommendedSort
            && string.Equals(_recommendedViewFilter, s.RecommendedFilter, StringComparison.Ordinal)
            && string.Equals(_recommendedViewTag, s.RecommendedTag, StringComparison.Ordinal))
            return;
        _recommendedViewSource = s.Playlists;
        _recommendedViewSort = s.RecommendedSort;
        _recommendedViewFilter = s.RecommendedFilter;
        _recommendedViewTag = s.RecommendedTag;

        string keyword = s.RecommendedFilter.Trim();
        string tag = s.RecommendedTag;
        var items = new List<(Playlist Playlist, int Index)>(s.Playlists.Length);
        for (int i = 0; i < s.Playlists.Length; i++)
        {
            var p = s.Playlists[i];
            if (tag.Length > 0 && !HasPlaylistTag(p.Tags, tag)) continue;
            if (keyword.Length > 0 && !PlaylistMatches(p, keyword)) continue;
            items.Add((p, i));
        }

        if (s.RecommendedSort != 0 && items.Count > 1)
        {
            int sort = s.RecommendedSort;
            items.Sort((a, b) =>
            {
                int primary = sort switch
                {
                    1 => b.Playlist.Plays.CompareTo(a.Playlist.Plays),
                    2 => b.Playlist.Favorites.CompareTo(a.Playlist.Favorites),
                    _ => 0,
                };
                return primary != 0 ? primary : a.Index.CompareTo(b.Index);
            });
        }

        var next = new Playlist[items.Count];
        var nextIndices = new int[items.Count];
        for (int i = 0; i < next.Length; i++)
        {
            next[i] = items[i].Playlist;
            nextIndices[i] = items[i].Index;
        }
        _recommendedVisible = next;
        _recommendedVisibleIndices = nextIndices;
    }

    private void SyncRecommendedRecords(PlayerState s)
    {
        for (int i = 0; i < _recommendedVisibleIndices.Length; i++)
        {
            var p = s.Playlists[_recommendedVisibleIndices[i]];
            if (!ReferenceEquals(_recommendedVisible[i], p)) _recommendedVisible[i] = p;
        }
    }

    private static bool HasPlaylistTag(string[] tags, string tag)
    {
        for (int i = 0; i < tags.Length; i++)
            if (string.Equals(tags[i], tag, StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool PlaylistMatches(Playlist p, string keyword)
    {
        if (p.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)) return true;
        if (p.Owner.Contains(keyword, StringComparison.OrdinalIgnoreCase)) return true;
        for (int i = 0; i < p.Tags.Length; i++)
            if (p.Tags[i].Contains(keyword, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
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
                        if (s.SearchResults.Count > 0) _store.PlayAll(s.SearchResults.Tracks, SearchSourceLabel(s));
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
            ui.TextFit(SingleLine(p.Name), new Rect(row.X + 76f, row.Y + 14f, MathF.Max(80f, row.W - 90f), 22f),
                Txt(tok.BodyStrong.Color, 14f, bold: true));
            ui.TextFit(SingleLine(p.Owner), new Rect(row.X + 76f, row.Y + 40f, MathF.Max(80f, row.W - 90f), 18f),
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
            ui.TextFit(SingleLine(a.Name), new Rect(row.X + 76f, row.Y + 14f, MathF.Max(80f, row.W - 90f), 22f),
                Txt(tok.BodyStrong.Color, 14f, bold: true));
            if (a.PublishDate.Length > 0)
                ui.TextFit($"{SingleLine(a.Artist)} · {a.PublishDate}",
                    new Rect(row.X + 76f, row.Y + 40f, MathF.Max(80f, row.W - 90f), 18f),
                    Txt(tok.Table.SecondaryText, 12f));
            else
                ui.TextFit(SingleLine(a.Artist), new Rect(row.X + 76f, row.Y + 40f, MathF.Max(80f, row.W - 90f), 18f),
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
            ui.TextFit(SingleLine(a.Name), new Rect(row.X + 76f, row.Y + 14f, MathF.Max(80f, row.W - 90f), 22f),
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
                    ui.TextLine(SingleLine(p?.Owner ?? ""), 13f, tok.Table.SecondaryText, SpicaKgTheme.Size.Inline);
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
                    if (s.PlaylistSongs.Count > 0) _store.PlayAll(s.PlaylistSongs.Tracks, PlaylistSourceLabel(s));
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
                                _songMenuOpen = false;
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
    private const int FmDislikeId = PageIdBase + 62;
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
            else ui.TextFit($"{FmModeLabels[mode]}频道 · {songs.Count} 首推荐", metaRect, metaStyle);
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
            string countLabel = CountChip(songs.Count);
            float pillW = ui.MeasureText(countLabel, SpicaKgTheme.ScaleFor(11f), 0f, bold: true) + 14f;
            var pill = new Rect(sectionHead.X + secTitleW + 8f, sectionHead.CenterY - 9f, pillW, 18f);
            ui.Box(pill, Fill(tok.Chip.Background, 9f));
            ui.Text(countLabel, pill, Txt(tok.Chip.Text, 11f, bold: true, alignX: 0.5f));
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
        var wash = HeroWash(coverKey);
        Color bgA = ui.AnimColor(FmWashBase + 0, wash.BgA, 0.20f);
        Color bgB = ui.AnimColor(FmWashBase + 1, wash.BgB, 0.20f);
        Color glowTop = ui.AnimColor(FmWashBase + 2, wash.GlowTop, 0.20f);
        Color glowSide = ui.AnimColor(FmWashBase + 3, wash.GlowSide, 0.20f);
        var tone = ColorTone.OnMedia(wash.BgB);
        var ink = tone.Ink;
        var dim = tone.InkDim;
        var faint = tone.InkFaint;

        float swap = ui.KeyFade(FmSwapFadeId, hasSong ? featuredTrack : -1, 0.28f);

        const float Radius = SpicaKgTheme.Radius.Hero;
        ui.Shadow(hero, Radius, light ? new Color(18, 22, 34, 30) : new Color(0, 0, 0, 80));
        using (ui.ClipRounded(hero, Radius))
        {
            ui.GradientRect(hero, Gradient.Diagonal(bgA, bgB));
            ui.GlowEllipse(hero.X + hero.W * 0.88f, hero.Y - hero.H * 0.18f,
                hero.W * 0.39f, hero.H * 0.93f, glowTop);
            ui.GlowEllipse(hero.X, hero.Y + hero.H * 1.12f,
                hero.W * 0.37f, hero.H * 0.875f, glowSide);
        }

        float coverSize = compact ? 148f : wide ? 184f : 168f;
        float coverPad = compact ? 14f : 16f;
        var coverRect = new Rect(hero.X + coverPad, hero.Y + coverPad, coverSize, coverSize);
        float coverRadius = coverSize * _assets.CoverLgCornerRatio(coverKey);
        var coverSt = busy ? default : ui.Action(FmCoverId, coverRect, focusRadius: coverRadius);
        ui.Shadow(coverRect, coverRadius, light ? new Color(18, 22, 34, 64) : new Color(0, 0, 0, 110));
        bool coverFading = ui.CrossFadeImage(FmCoverFadeId, coverRect, cover, hasSong ? WidgetId.Hash(coverKey) : 0, 0.32f);
        if (!coverFading && cover is null)
        {
            // 用不透明渐变填充占位封面，避免亮色模式下只透出阴影中心的灰色方块。
            Color coverFrom = Color.Lerp(bgA, Color.White, 0.12f);
            Color coverTo = Color.Lerp(bgB, light ? new Color(30, 30, 34) : Color.Black, light ? 0.04f : 0.12f);
            ui.Box(coverRect, new BoxStyle
            {
                Gradient = Gradient.Diagonal(coverFrom, coverTo),
                Border = Color.Transparent, BorderWidth = 0f, Radius = coverRadius, Padding = 0f,
            });
            ui.Icon(IconId.Music, coverRect.Center(38f, 38f), dim);
        }

        string primaryLabel = busy ? "更新中" : inFm ? (s.IsPlaying ? "暂停" : "继续播放") : "开始收听";
        if (!busy && coverSt.HoverT > 0.01f)
        {
            ui.Box(coverRect, Fill(Color.Black.WithAlpha(0.44f * coverSt.HoverT), coverRadius));
            ui.Text(primaryLabel, coverRect, Txt(Color.White.WithAlpha(coverSt.HoverT), 13f, bold: true,
                alignX: 0.5f, letterSpacing: 1f));
        }
        ui.Box(coverRect, Outline(Color.Transparent,
            light ? Color.White.WithAlpha(0.35f) : Color.White.WithAlpha(0.10f), coverRadius));
        if (!busy && (coverSt.Clicked || coverSt.Activated)) ToggleFmPlayback(inFm);

        float infoLeft = hero.X + (compact ? 178f : wide ? 228f : 212f);
        float infoRightInset = compact ? 16f : wide ? 24f : 20f;
        var info = new Rect(infoLeft, hero.Y + 16f,
            MathF.Max(0f, hero.Right - infoRightInset - infoLeft), hero.H - 32f);

        using (ui.PushOpacity(swap))
        {
            float tagW = ui.MeasureText("PRIVATE FM", SpicaKgTheme.ScaleFor(11f), 0.3f, bold: true) + 16f;
            var tagRect = new Rect(info.X, info.Y, tagW, 19f);
            ui.Box(tagRect, Outline(tone.ChipFill, tone.ChipBorder, 10f));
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
                ui.Context.RequestWakeAt(now + 1.0 / 60.0);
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
                ui.Text($"{pos + 1:00} / {count:00}", new Rect(indexX, info.Y, MathF.Max(0f, info.Right - indexX), 19f),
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
                ui.TextFit($"{song.Artist} · {song.Album}", new Rect(info.X, subY, info.W, 17f), Txt(dim, 12f));
            }
        }

        
        const float BtnH = 34f;
        float primaryW = MathF.Max(94f, ui.MeasureText(primaryLabel, SpicaKgTheme.ScaleFor(13f), 0f, bold: true) + 32f);
        float refreshW = MathF.Max(74f, ui.MeasureText("换一批", SpicaKgTheme.ScaleFor(13f), 0f, bold: true) + 28f);
        float dislikeW = MathF.Max(74f, ui.MeasureText("不喜欢", SpicaKgTheme.ScaleFor(13f), 0f, bold: true) + 28f);
        float btnY = info.Bottom - BtnH;
        var primaryRect = new Rect(info.Right - primaryW, btnY, primaryW, BtnH);
        var refreshRect = new Rect(primaryRect.X - 8f - refreshW, btnY, refreshW, BtnH);
        var dislikeRect = new Rect(refreshRect.X - 8f - dislikeW, btnY, dislikeW, BtnH);

        bool canDislike = !busy && inFm;
        bool dislikeClicked = DrawFmGhostButton(ref ui, FmDislikeId, dislikeRect, "不喜欢", canDislike, danger: true, light, ink);
        bool refreshClicked = DrawFmGhostButton(ref ui, FmRefreshId, refreshRect, "换一批", !busy, danger: false, light, ink);
        bool playClicked = DrawFmPrimaryButton(ref ui, primaryRect, primaryLabel, !busy, light);
        if (playClicked) ToggleFmPlayback(inFm);
        if (refreshClicked)
        {
            _fmLoadingNote = "正在换一批…";
            _store.RefreshPersonalFm();
        }
        if (dislikeClicked)
        {
            _fmLoadingNote = "已收到反馈，正在换一批…";
            _store.DislikePersonalFm();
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
            ui.Text($"{index + 1:00}", new Rect(numX, row.Y, numW, row.H),
                Txt(tok.Table.IndexText, 11f, bold: true, alignX: 0.5f, letterSpacing: 0.2f));

        var coverRect = new Rect(coverX, cy - CoverSize * 0.5f, CoverSize, CoverSize);
        if (song.Cover.Length > 0 && _ctx.Cover(song.Cover, CoverRole.Thumb) is { } coverImg) ui.Image(coverImg, coverRect);
        else ui.Box(coverRect, Fill(SpicaKgTheme.Surface3, 9f));

        float titleY = cy - 17.5f;
        float titleRoom = MathF.Max(0f, titleW);
        float titleFull = ui.MeasureText(song.Title, SpicaKgTheme.ScaleFor(13f));
        float badgeW = BadgeWidth(ref ui, song.Quality);
        if (song.Vip) badgeW += 6f + BadgeWidth(ref ui, "VIP");
        float titleMax = MathF.Max(titleRoom * 0.6f, titleRoom - badgeW - 8f);
        ui.TextFit(song.Title, new Rect(titleX, titleY, MathF.Min(titleMax, titleRoom), 19f),
            Txt(active ? tok.Nav.ActiveIndicator : tok.Table.RowText, 13f, bold: active));
        float bx = titleX + MathF.Min(titleFull, titleMax) + 8f;
        if (song.Quality.Length > 0 && bx + BadgeWidth(ref ui, song.Quality) <= titleX + titleRoom)
        {
            bool hiRes = string.Equals(song.Quality, "Hi-Res", StringComparison.OrdinalIgnoreCase);
            bx += DrawBadge(ref ui, song.Quality, bx, titleY + 0.5f,
                hiRes ? SpicaKgTheme.CyanFill : tok.Chip.Background,
                hiRes ? SpicaKgTheme.CyanRim : Color.Transparent,
                hiRes ? SpicaKgTheme.Cyan : tok.Chip.Text) + 6f;
        }
        if (song.Vip && bx + BadgeWidth(ref ui, "VIP") <= titleX + titleRoom)
            DrawBadge(ref ui, "VIP", bx, titleY + 0.5f, SpicaKgTheme.GoldFill, SpicaKgTheme.GoldRim, SpicaKgTheme.Gold);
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

    private static bool DrawFmPrimaryButton(ref Ui ui, in Rect r, string label, bool enabled, bool light)
    {
        Color ink = light ? Color.White : new Color(21, 21, 25);
        if (!enabled)
        {
            Color bgOff = (light ? new Color(30, 30, 34) : Color.White).MultiplyAlpha(0.38f);
            ui.Box(r, Fill(bgOff, r.H * 0.5f));
            ui.Text(label, r, Txt(ink.MultiplyAlpha(0.38f), 13f, bold: true, alignX: 0.5f));
            return false;
        }
        var st = ui.Action(FmPlayId, r, focusRadius: r.H * 0.5f);
        using (ui.PushTransform(r, 1f - 0.035f * st.PressT))
        {
            var bg = light
                ? Color.Lerp(new Color(30, 30, 34), new Color(48, 48, 54), st.HoverT)
                : Color.Lerp(Color.White, new Color(237, 237, 242), st.HoverT);
            ui.Box(r, Fill(bg, r.H * 0.5f));
            ui.Text(label, r, Txt(ink, 13f, bold: true, alignX: 0.5f));
        }
        return st.Clicked || st.Activated;
    }

    private static bool DrawFmGhostButton(ref Ui ui, int id, in Rect r, string label, bool enabled, bool danger,
        bool light, in Color ink)
    {
        Color bg, bgHot, rim, text;
        if (danger)
        {
            bg = light ? Color.White.WithAlpha(0.50f) : new Color(255, 92, 122, 31);
            bgHot = light ? Color.White.WithAlpha(0.72f) : new Color(255, 92, 122, 51);
            rim = light ? new Color(180, 30, 45, 77) : new Color(255, 92, 122, 107);
            text = light ? new Color(179, 36, 58) : new Color(255, 176, 191);
        }
        else
        {
            bg = light ? Color.White.WithAlpha(0.50f) : Color.White.WithAlpha(0.10f);
            bgHot = light ? Color.White.WithAlpha(0.72f) : Color.White.WithAlpha(0.16f);
            rim = light ? new Color(30, 30, 34, 51) : Color.White.WithAlpha(0.26f);
            text = ink;
        }
        if (!enabled)
        {
            ui.Box(r, Outline(bg.MultiplyAlpha(0.38f), rim.MultiplyAlpha(0.38f), r.H * 0.5f));
            ui.Text(label, r, Txt(text.MultiplyAlpha(0.38f), 13f, bold: true, alignX: 0.5f));
            return false;
        }
        var st = ui.Action(id, r, focusRadius: r.H * 0.5f);
        using (ui.PushTransform(r, 1f - 0.035f * st.PressT))
        {
            ui.Box(r, Outline(Color.Lerp(bg, bgHot, st.HoverT), rim, r.H * 0.5f));
            ui.Text(label, r, Txt(text, 13f, bold: true, alignX: 0.5f));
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

    
    private string _artistMeta = "";
    private string _artistMetaId = "";
    private string _artistMetaBirthday = "";
    private int _artistMetaSongs = -1;
    private int _artistMetaAlbums = -1;

    private string ArtistMeta(PlayerState s, Artist? a)
    {
        string id = a?.Id ?? "";
        string birthday = a?.Birthday ?? "";
        if (_artistMetaSongs == s.ArtistSongs.Count && _artistMetaAlbums == s.ArtistAlbums.Length
            && _artistMetaId == id && _artistMetaBirthday == birthday)
            return _artistMeta;
        _artistMetaId = id;
        _artistMetaBirthday = birthday;
        _artistMetaSongs = s.ArtistSongs.Count;
        _artistMetaAlbums = s.ArtistAlbums.Length;
        _artistMeta = birthday.Length > 0
            ? $"生日 {birthday} · {s.ArtistSongs.Count} 首 · {s.ArtistAlbums.Length} 张专辑"
            : $"{s.ArtistSongs.Count} 首 · {s.ArtistAlbums.Length} 张专辑";
        return _artistMeta;
    }

    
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
        var wash = HeroWash(avatarKey);
        Color bgA = ui.AnimColor(ArtistWashBase + 0, wash.BgA, 0.20f);
        Color bgB = ui.AnimColor(ArtistWashBase + 1, wash.BgB, 0.20f);
        Color glowTop = ui.AnimColor(ArtistWashBase + 2, wash.GlowTop, 0.20f);
        Color glowSide = ui.AnimColor(ArtistWashBase + 3, wash.GlowSide, 0.20f);
        var tone = ColorTone.OnMedia(wash.BgB);
        var ink = tone.Ink;
        var dim = tone.InkDim;

        const float Radius = SpicaKgTheme.Radius.Xl;
        ui.Shadow(hero, Radius, light ? new Color(18, 22, 34, 30) : new Color(0, 0, 0, 80));
        using (ui.ClipRounded(hero, Radius))
        {
            ui.GradientRect(hero, Gradient.Diagonal(bgA, bgB));
            ui.GlowEllipse(hero.X + hero.W * 0.88f, hero.Y - hero.H * 0.18f,
                hero.W * 0.42f, hero.H * 0.95f, glowTop);
            ui.GlowEllipse(hero.X, hero.Y + hero.H * 1.12f,
                hero.W * 0.38f, hero.H * 0.90f, glowSide);
        }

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
                string meta = ArtistMeta(s, a);
                if (meta.Length > 0)
                    ui.TextFit(meta, new Rect(infoX, top + nameH + metaGap, infoW, 17f), Txt(dim, 12f));
            }
        }

        if (DrawArtistPlayButton(ref ui, playRect, playH, playFont, light))
        {
            if (s.ArtistSongs.Count > 0) _store.PlayAll(s.ArtistSongs.Tracks, ArtistSourceLabel(s));
            else ui.Notice("没有可播放的歌曲");
        }
    }

    private static bool DrawArtistPlayButton(ref Ui ui, in Rect r, float h, float fontSize, bool light)
    {
        Color ink = light ? Color.White : new Color(21, 21, 25);
        var st = ui.Action(ArtistPlayId, r, focusRadius: h * 0.5f);
        using (ui.PushTransform(r, 1f - 0.035f * st.PressT))
        {
            var bg = light
                ? Color.Lerp(new Color(30, 30, 34), new Color(48, 48, 54), st.HoverT)
                : Color.Lerp(Color.White, new Color(237, 237, 242), st.HoverT);
            ui.Box(r, Fill(bg, h * 0.5f));
            const float IconSize = 14f;
            float textW = ui.MeasureText("播放全部", SpicaKgTheme.ScaleFor(fontSize), 0f, bold: true);
            float contentW = IconSize + 6f + textW;
            float x = r.CenterX - contentW * 0.5f;
            ui.Icon(IconId.Play, new Rect(x, r.CenterY - IconSize * 0.5f, IconSize, IconSize), ink);
            ui.Text("播放全部", new Rect(x + IconSize + 6f, r.Y, textW, r.H), Txt(ink, fontSize, bold: true));
        }
        return st.Clicked || st.Activated;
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
                        ui.Chip($"{s.AlbumSongs.Count} 首", tok.Chip.Background, tok.Nav.SectionText);
                }
            }

            using (ui.Column(cells[2], gap: SpicaKgTheme.Space.Sm))
            {
                if (Pressed(ui.PrimaryButton(PageIdBase + 30, "播放全部", IconId.Play)))
                {
                    if (s.AlbumSongs.Count > 0) _store.PlayAll(s.AlbumSongs.Tracks, AlbumSourceLabel(s));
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
