using System;
using System.Collections.Generic;
using Spica.Abstractions;
using Spica.Runtime;
using Spica.Widgets;
using SpicaKg.App;
using SpicaKg.Backend;

namespace SpicaKg.UI;



internal sealed class SongTable
{
    internal const float RowHeight = 58f;
    internal const float HeaderHeight = 30f;
    private const float RowKeySize = 30f;
    private const float RowKeyIcon = 18f;

    private readonly AppStore _store;
    private readonly ViewContext _view;
    private readonly Action<int, Rect, Playlist?> _openMenu;
    private PlayerState _state = null!;
    private SongList _rows = null!;
    private bool _playlistManage;
    private HashSet<int>? _batchSelected;
    private int _activateRow = -1;

    internal SongList Rows => _rows;

    internal static readonly TableColumn[] Columns =
    [
        TableColumn.Fixed("", 72f) with { Padding = 0f },                          
        TableColumn.Fixed("歌曲", 300f) with { Padding = 16f },                     
        TableColumn.Fixed("", 42f) with { Padding = 0f },                          
        TableColumn.Fixed("", 45f) with { Padding = 0f },                          
        TableColumn.Fixed("", 0f) with { Padding = 0f },                           
        TableColumn.Fixed("专辑", 280f) with { Padding = 0f },                      
        TableColumn.Fixed("时长", 60f, TableAlign.Right) with { Padding = 20f },    
        TableColumn.Fixed("", 60f) with { Padding = 0f },                          
    ];

    
    
    
    internal static void LayoutColumns(TableView view, float w, bool allowAlbum = true, bool playTime = false)
    {
        var cols = view.Columns;
        const float CoverW = 72f;
        const float HeartW = 42f;
        const float AddW = 45f;
        const float MinTitleW = 140f;
        const float MinAlbumW = 80f;
        const float MaxAlbumW = 360f;
        const float MinGap = 16f;
        float tailW = playTime ? 124f : 120f;

        float available = w - (CoverW + HeartW + AddW + tailW);
        bool showAlbum = false;
        float albumW = 0f;
        float titleW = MathF.Max(MinTitleW, available * 0.36f);
        float gap = 0f;

        if (allowAlbum && available >= MinTitleW + MinAlbumW + MinGap)
        {
            albumW = Math.Clamp(w * 0.34f, MinAlbumW, MaxAlbumW);
            float maxAlbum = available - titleW - MinGap;
            if (maxAlbum < MinAlbumW)
            {
                titleW = MathF.Max(MinTitleW, available - MinAlbumW - MinGap);
                maxAlbum = available - titleW - MinGap;
            }
            albumW = MathF.Min(albumW, maxAlbum);
            showAlbum = albumW >= MinAlbumW;
            if (showAlbum) gap = MathF.Max(MinGap, available - titleW - albumW);
            else { albumW = 0f; gap = 0f; }
        }
        if (!showAlbum) titleW = available;

        cols[1] = cols[1] with { Width = MathF.Max(0f, titleW) };
        cols[4] = cols[4] with { Width = gap };
        cols[5] = cols[5] with
        {
            Width = MathF.Max(0f, albumW),
            Header = showAlbum ? "专辑" : "",
        };
        cols[7] = playTime
            ? TableColumn.Fixed("", 64f, TableAlign.Right) with { Padding = 20f }
            : TableColumn.Fixed("", 60f) with { Padding = 0f };
    }

    internal SongTable(AppStore store, in ViewContext view, Action<int, Rect, Playlist?> openMenu)
    {
        _store = store;
        _view = view;
        _openMenu = openMenu;
    }

    internal TableView CreateTable(int interactionId, float bottomInset) => new()
    {
        Columns = (TableColumn[])Columns.Clone(),
        RowHeight = RowHeight,
        BottomInset = bottomInset,
        HeaderHeight = HeaderHeight,
        RowRenderer = DrawRow,
        InteractionId = interactionId,
        RowSeparators = false,
        HoverBackground = Color.Transparent,
        SelectedBackground = Color.Transparent,
        DividerColor = Color.Transparent,
        OnRowClicked = OnRowClicked,
    };

    internal Rect Draw(ref Ui ui, TableView view, in Rect r, PlayerState state, SongList rows, int count, int active, int selected,
        string emptyText, bool allowAlbum, bool playlistManage, HashSet<int>? batchSelected,
        bool playTime = false, float bandHeight = 0f)
    {
        if (r.H <= 60f) return r;
        _state = state;
        _rows = rows;
        _playlistManage = playlistManage;
        _batchSelected = batchSelected;
        var tok = ui.Theme.ResolvedTokens;
        view.HeaderTextStyle = Txt(tok.Table.HeaderText, 11f);
        view.RowCount = count;
        view.ActiveRow = active;
        view.SelectedRow = selected;

        var table = bandHeight > 0f
            ? new Rect(r.X, r.Y + bandHeight, r.W, r.H - bandHeight)
            : r;
        LayoutColumns(view, table.W, allowAlbum, playTime);

        view.ScrollBarOutset = SpicaKgView.ScrollBarOutset;
        _activateRow = -1;
        ui.Table(view, table);
        rows.Selected = view.SelectedRow;
        if (count == 0)
            ui.Text(emptyText, table.Slice(40f, 24f), Txt(tok.Nav.SectionText, 13f, alignX: 0.5f));
        return table;
    }

    
    internal static void ForwardWheel(ref Ui ui, in Rect page, in Rect table, TableView view)
        => ui.ForwardWheel(view, page, table);

    private void OnRowClicked(int row)
    {
        if ((uint)row >= (uint)_rows.Count) return;
        _rows.Selected = row;
        int track = _rows[row];
        if (_playlistManage && ReferenceEquals(_rows, _state.PlaylistView))
        {
            if (!_batchSelected!.Add(track)) _batchSelected!.Remove(track);
            return;
        }
        bool activate = _activateRow == row;
        _activateRow = -1;
        if (activate) PlayFromRow(row);
    }

    private void PlayFromRow(int row)
    {
        if ((uint)row >= (uint)_rows.Count) return;
        int track = _rows[row];
        var s = _state;
        if (track == s.Playing) return;

        if (ReferenceEquals(_rows, s.SearchResults))
        {
            _store.PlayTemporary(track);
            return;
        }
        if (ReferenceEquals(_rows, s.PlaylistView))
        {
            int at = s.PlaylistSongs.IndexOf(track);
            if (at >= 0)
            {
                _store.PlayFrom(s.PlaylistSongs.Tracks, at, s.PlaylistSourceLabel);
                return;
            }
        }
        else if (ReferenceEquals(_rows, s.Daily))
        {
            var tracks = s.FullDailyTracks;
            int at = IndexOf(tracks, track);
            if (at >= 0)
            {
                _store.PlayFrom(tracks, at, "每日推荐");
                return;
            }
        }
        else if (ReferenceEquals(_rows, s.History))
        {
            _store.PlayTemporary(track);
            return;
        }

        string source = ReferenceEquals(_rows, s.SearchResults)
            ? s.SearchSourceLabel
            : ReferenceEquals(_rows, s.PlaylistView)
                ? s.PlaylistSourceLabel
                : ReferenceEquals(_rows, s.AlbumSongs)
                    ? s.AlbumSourceLabel
                    : ReferenceEquals(_rows, s.ArtistSongs)
                        ? s.ArtistSourceLabel
                        : ReferenceEquals(_rows, s.FmSongs) ? s.FmSourceLabel : "";
        _store.PlayFrom(_rows.Tracks, row, source);
    }

    private static int IndexOf(ReadOnlySpan<int> tracks, int track)
    {
        for (int i = 0; i < tracks.Length; i++)
            if (tracks[i] == track) return i;
        return -1;
    }

        internal void DrawRow(ref Ui ui, TableView view, in TableRowInfo row)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        using var rowScope = ui.Variant(SpicaKgTheme.V.Row);
        var rowSkin = ui.Context.Styles.Row();
        int track = _rows[row.Index];
        var song = s[track];
        bool playing = track == s.Playing;
        float y = row.Row.Y, h = row.Row.H;
        int rowId = Interaction.Mix(view.InteractionId, row.Index);
        using var rowPriority = ui.PriorityOver(rowId);

        bool managing = _playlistManage && ReferenceEquals(_rows, s.PlaylistView);
        bool batchSelected = managing && _batchSelected!.Contains(track);
        if (!managing && (row.DoubleClicked
            || (ui.Context.Input.EnterPressed && ui.Context.FocusedId == rowId)))
            _activateRow = row.Index;

        var rb = row.Row.Inset(6f, 3f, 6f, 3f);
        if (playing) ui.Box(rb, Grad(SpicaKgTheme.Soft, SpicaKgTheme.SoftClear, 16f));
        else if (row.HoverT > 0.01f)
            ui.Box(rb, rowSkin.Body.Hover with { Fill = rowSkin.Body.Hover.Fill.WithAlpha(row.HoverT) });
        if (row.Selected && !playing) ui.Box(rb, rowSkin.Body.Selected);
        if (batchSelected)
            ui.Box(rb, Outline(SpicaKgTheme.Soft, SpicaKgTheme.Accent.WithAlpha(0.45f), 16f));

        
        TableLayout layout = view.Layout;
        bool showAlbum = layout.IsVisible(5);
        var coverCol = layout.CellRect(row.Index, 0);
        var titleCol = layout.CellRect(row.Index, 1);
        var likeCol = layout.CellRect(row.Index, 2);
        var addCol = layout.CellRect(row.Index, 3);
        var albumCol = layout.CellRect(row.Index, 5);
        var durCol = layout.CellRect(row.Index, 6);

        
        
        bool albumPage = ReferenceEquals(_rows, s.AlbumSongs);
        bool artistPage = ReferenceEquals(_rows, s.ArtistSongs);
        var coverRect = coverCol.Inset(22f, (h - 40f) * 0.5f, 10f, (h - 40f) * 0.5f);
        if (albumPage)
        {
            ui.TextNumber(row.Index + 1, coverRect,
                Txt(playing ? tok.Nav.ActiveIndicator : tok.Table.SecondaryText, 14f, bold: playing, alignX: 0.5f));
        }
        else if (_view.Cover(song.Cover, CoverRole.Thumb) is { } cover) ui.Image(cover, coverRect);
        else ui.Box(coverRect, Fill(SpicaKgTheme.Surface3, SpicaKgTheme.Radius.Md));
        if (playing && !row.Hovered && !albumPage)
        {
            var badge = new Rect(coverRect.X + 3f, coverRect.Bottom - 19f, 16f, 16f);
            ui.Box(badge, Fill(Color.Black.WithAlpha(0.55f), 5f));
            PlayingBars(ref ui, badge.CenterX, badge.CenterY, Color.White, s.IsPlaying,
                width: 2f, step: 3.5f, minH: 2.5f, maxH: 8.5f);
        }
        if (managing)
        {
            if (row.Hovered)
                ui.Box(coverRect, Fill(Color.Black.WithAlpha(0.35f), SpicaKgTheme.Radius.Md));
            var check = coverRect.Center(24f, 24f);
            if (batchSelected)
            {
                ui.FillCircle(check.CenterX, check.CenterY, 11f, SpicaKgTheme.Accent);
                ui.Icon(IconId.Check, check.Center(14f, 14f), Color.White);
            }
            else
            {
                ui.FillCircle(check.CenterX, check.CenterY, 11f, Color.Black.WithAlpha(0.28f));
                ui.StrokeCircle(check.CenterX, check.CenterY, 10f, 1.5f, Color.White);
            }
        }
        else
        {
            var playSt = ui.Action(Interaction.Mix(rowId, 3), coverRect, focusRadius: 12f, drawFocusRing: false);
            if (row.Hovered)
            {
                ui.Box(coverRect, Fill(Color.Black.WithAlpha(0.45f), SpicaKgTheme.Radius.Md));
                if (playing && s.Loading) DrawSpinner(ref ui, coverRect.CenterX, coverRect.CenterY, 7f, Color.White);
                else ui.Icon(playing && s.IsPlaying ? IconId.Pause : IconId.Play,
                    coverRect.Center(20f, 20f), Color.White);
            }
            if ((playSt.Clicked && !playSt.DoubleClicked) || playSt.Activated)
            {
                if (playing) _store.TogglePlay();
                else PlayFromRow(row.Index);
            }
        }

        
        
        float tx = titleCol.X;
        float room = titleCol.W - 20f;
        float limit = tx + room;
        float qualityBadgeW = BadgeWidth(ref ui, song.Quality);
        float vipBadgeW = song.Vip ? BadgeWidth(ref ui, "VIP") : 0f;
        float badgesW = qualityBadgeW;
        if (song.Vip) badgesW += 6f + vipBadgeW;
        float titleMax = MathF.Max(room * 0.6f, room - badgesW - 8f);
        float titleW = ui.MeasureText(song.Title, SpicaKgTheme.ScaleFor(13f));

        float titleY = artistPage ? (h - 21f) * 0.5f : 8f;
        float badgeY = artistPage ? (h - 18f) * 0.5f : 10f;
        ui.TextFit(song.Title, titleCol.Slice(titleY, 21f).Take(titleMax, 21f),
            Txt(playing ? tok.Nav.ActiveIndicator : rowSkin.Title.Normal.Color, 13f, bold: playing));
        float bx = tx + MathF.Min(titleW, titleMax) + 8f;
        bool hiRes = string.Equals(song.Quality, "Hi-Res", StringComparison.OrdinalIgnoreCase);
        if (bx + qualityBadgeW <= limit)
        {
            bx += DrawBadge(ref ui, song.Quality, bx, y + badgeY,
                hiRes ? SpicaKgTheme.CyanFill : tok.Chip.Background,
                hiRes ? SpicaKgTheme.CyanRim : Color.Transparent,
                hiRes ? SpicaKgTheme.Cyan : tok.Chip.Text, qualityBadgeW) + 6f;
        }
        if (song.Vip && bx + vipBadgeW <= limit)
            DrawBadge(ref ui, "VIP", bx, y + badgeY, SpicaKgTheme.GoldFill, SpicaKgTheme.GoldRim,
                SpicaKgTheme.Gold, vipBadgeW);

        
        if (!artistPage)
        {
            Rect subLine = titleCol.Slice(30f, 18f);
            float artistMax = MathF.Max(40f, titleCol.W - 42f);
            if (song.ArtistId.Length > 0)
            {
                var artistRect = subLine.Take(artistMax, 18f);
                var artistSt = ui.Action(Interaction.Mix(rowId, 5), artistRect, focusRadius: 8f,
                    drawFocusRing: false);
                ui.TextFit(song.Artist, artistRect,
                    Txt(Color.Lerp(rowSkin.Secondary.Normal.Color, tok.Nav.SelectedText, artistSt.HoverT), 12f));
                if (artistSt.Clicked || artistSt.Activated) _store.OpenArtist(song.ArtistId);
            }
            else ui.TextFit(song.Artist, subLine.Take(artistMax, 18f), Txt(rowSkin.Secondary.Normal.Color, 12f));
        }
        if (showAlbum)
        {
            var albumText = albumCol.Inset(2f, 0f, 10f, 0f);
            if (song.AlbumId.Length > 0)
            {
                var albumSt = ui.Action(Interaction.Mix(rowId, 4), albumCol, focusRadius: 8f,
                    drawFocusRing: false);
                ui.TextFit(song.Album, albumText,
                    Txt(Color.Lerp(rowSkin.Secondary.Normal.Color, tok.Nav.SelectedText, albumSt.HoverT), 12f));
                if (albumSt.Clicked || albumSt.Activated) _store.OpenAlbum(song.AlbumId);
            }
            else ui.TextFit(song.Album, albumText, Txt(rowSkin.Secondary.Normal.Color, 12f));
        }

        ui.TextTime(song.Duration, durCol.Inset(0f, 0f, 10f, 0f),
            Txt(rowSkin.Secondary.Normal.Color, 12f, alignX: 1f));

        
        if (ReferenceEquals(_rows, s.History))
            ui.Text(s.HistoryTime(row.Index), layout.CellRect(row.Index, 7).Inset(0f, 0f, 10f, 0f),
                Txt(rowSkin.Secondary.Normal.Color, 12f, alignX: 1f));

        
        
        if (!managing)
        {
            float bt = (h - RowKeySize) * 0.5f;
            var likeRect = new Rect(likeCol.X + 6f, y + bt, RowKeySize, RowKeySize);
            var nextRect = new Rect(addCol.X + 12f, y + bt, RowKeySize, RowKeySize);
            bool liked = s.IsLiked(track);

            var likeSt = ui.Action(Interaction.Mix(rowId, 1), likeRect, focusRadius: RowKeySize * 0.5f, drawFocusRing: false);
            if (likeSt.HoverT > 0.01f)
                ui.Box(likeRect, Fill(Color.Lerp(Color.Transparent, SpicaKgTheme.Surface3, likeSt.HoverT), RowKeySize * 0.5f));
            ui.Icon(liked ? IconId.LikeFilled : IconId.Like, likeRect.Center(RowKeyIcon, RowKeyIcon),
                liked ? SpicaKgTheme.Like : Color.Lerp(tok.Nav.NormalIcon, tok.Nav.SelectedText, likeSt.HoverT));
            if (likeSt.Clicked || likeSt.Activated) _store.ToggleLike(track);

            var nextSt = ui.Action(Interaction.Mix(rowId, 2), nextRect, focusRadius: RowKeySize * 0.5f, drawFocusRing: false);
            if (nextSt.HoverT > 0.01f)
                ui.Box(nextRect, Fill(Color.Lerp(Color.Transparent, SpicaKgTheme.Surface3, nextSt.HoverT), RowKeySize * 0.5f));
            ui.Icon(IconId.QueueAdd, nextRect.Center(RowKeyIcon, RowKeyIcon),
                Color.Lerp(tok.Nav.NormalIcon, tok.Nav.SelectedText, nextSt.HoverT));
            
            var input = ui.Context.Input;
            if ((nextSt.Clicked || nextSt.Activated)
                || (input.RightPressed && row.Row.Contains(input.MouseX, input.MouseY)))
            {
                var anchor = nextSt.Clicked || nextSt.Activated
                    ? nextRect : new Rect(input.MouseX - 4f, input.MouseY - 4f, 8f, 8f);
                var playlist = s.Page == Page.Playlist && s.OpenPlaylist is { } open && s.IsOwnPlaylist(open)
                    ? open : null;
                _openMenu(track, anchor, playlist);
            }
        }
    }
}
