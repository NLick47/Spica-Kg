using System;
using System.Collections.Generic;
using System.IO;
using Spica.Abstractions;
using Spica.Runtime;
using Spica.Widgets;
using SpicaKg.App;
using SpicaKg.Backend;
using SpicaKg.UI.WindowChrome;

namespace SpicaKg.UI;




internal sealed partial class SpicaKgView
{
    public const float SidebarMinW = 80f;
    public const float TopBarH = 72f;


    private static readonly ResponsiveValue<float> SidebarWidths = new(180f, 200f, 220f);
    private static readonly ResponsiveValue<float> PanelWidths = new(260f, 300f, 336f);
    public const float BarH = 76f;
    public const float BarMargin = 12f;
    public const float Pad = 24f;

    private const int NavIdBase = 0x1000_0000;
    private const int PlaylistIdBase = 0x1100_0000;
    private const int TopBarIdBase = 0x2000_0000;
    private const int ThemeToggleId = TopBarIdBase + 23;
    private const int UpdateIconId = TopBarIdBase + 24;
    private const int MiniModeToggleId = TopBarIdBase + 25;
    private const int PageIdBase = 0x3800_0000;
    private const int DiscoverIdBase = 0x3900_0000;
    private const int ArtistIdBase = 0x3A00_0000;
    private const int RecommendedIdBase = 0x3B00_0000;
    private const int PanelIdBase = 0x4000_0000;
    private const int PlayerIdBase = 0x5000_0000;
    private const int DetailIdBase = 0x6000_0000;
    private const float VinylLabelRatio = 0.70f;
    private const float VinylBandRatio = 0.725f;
    private const int TableDailyId = 0x7000_0001;
    private const int TableHistoryId = 0x7000_0002;
    private const int TableSearchId = 0x7000_0003;
    private const int TablePlaylistId = 0x7000_0004;
    private const int TableAlbumId = 0x7000_0005;
    private const int TableArtistId = 0x7000_0006;
    private const int AnimIdBase = 0x7800_0000;
    private const int ThemeSwapAnimId = AnimIdBase + 440;
    private const int PlaylistDialogIdBase = unchecked((int)0x8B00_0000);
    private const int SongMenuIdBase = unchecked((int)0x8C00_0000);
    private const int SearchResultIdBase = unchecked((int)0x8D00_0000);
    private const int QueueIdBase = unchecked((int)0x8E00_0000);
    private const int DeleteDialogIdBase = unchecked((int)0x8F00_0000);

    private readonly AppStore _store;
    private readonly ViewAssets _assets;
    private readonly IThemeCatalog _themes;
    private readonly ViewContext _ctx;
    private readonly AppUpdateChecker? _updater;
    private readonly Action<float, float, float, float, float, bool>? _requestThemeRift;
    private readonly Action? _enterMiniMode;
    private readonly AppWindowChrome _windowChrome = new();
    private readonly bool _offscreen;
    private readonly TableView _daily;
    private readonly TableView _history;
    private readonly TableView _search;
    private readonly TableView _playlist;
    private readonly TableView _album;
    private readonly TableView _artist;
    private readonly SongTable _songTable;


    private readonly UiFrame _discoverContent;
    private readonly UiFrame _discoverDetailContent;
    private readonly UiFrame _recommendedPlaylistsContent;
    private readonly UiFrame _fmContent;
    private readonly UiFrame _artistAlbumsContent;
    private readonly UiFrame _playlistsContent;
    private readonly UiFrame _searchPlaylistsContent;
    private readonly UiFrame _searchAlbumsContent;
    private readonly UiFrame _searchArtistsContent;
    private readonly UiFrame _queueListContent;
    private readonly UiFrame _settingsContent;


    private PlayerState _state = null!;


    private SongList _rows = null!;


    private enum Overlay { None, Search, SongMenu, Login, Queue, Volume, Quality, PlaylistDialog, DeleteDialog }
    private Overlay _overlay;
    private bool _queueContextExpanded;
    private readonly PopoverContent _queuePopoverContent;
    private bool ModalOverlay => _overlay is Overlay.PlaylistDialog or Overlay.DeleteDialog or Overlay.SongMenu;

    private bool IsOverlay(Overlay overlay) => _overlay == overlay;

    private void OpenOverlay(Overlay overlay)
    {
        if (_overlay == overlay) return;
        CloseOverlay();
        _overlay = overlay;
        if (overlay == Overlay.Login) _store.StartQrLogin();
        else if (overlay == Overlay.Search) _searchPick = -1;
    }

    private void CloseOverlay()
    {
        var closing = _overlay;
        if (closing == Overlay.None) return;
        _overlay = Overlay.None;
        if (closing == Overlay.Login) _store.StopQrLogin();
        else if (closing == Overlay.PlaylistDialog) CleanupPlaylistDialog();
        else if (closing == Overlay.Search) _searchPick = -1;
    }

    private void ToggleOverlay(Overlay overlay)
    {
        if (_overlay == overlay) CloseOverlay();
        else OpenOverlay(overlay);
    }




    private int _lyricActive = -1;


    private string? _failNotice;


    private int _lyricSong = -1;


    private double _lyricEnterAt = -10;


    private double _likePopAt = -10;


    private readonly LyricLayout _panelLyricLayout = new();
    private readonly LyricLayout _detailLyricLayout = new();


    private TableView? _activeTable;


    private double _historyArmedAt = -10;


    private string _fmLoadingNote = "正在为你调频…";


    private float _discoverAlbumShelfTarget;
    private float _discoverPlaylistShelfTarget;
    private string _discoverPlaylistShelfTag = "\0";
    private readonly List<Playlist> _discoverVisiblePlaylists = new();


    private bool _volumeBeside;
    private readonly PopoverContent _volumePopoverContent;


    private readonly PopoverContent _qualityPopoverContent;


    private string _playlistName = "";
    private int _playlistDialogTrack = -1;
    private bool _focusPlaylistName;
    private readonly DialogContent _playlistDialogContent;


    private Playlist? _deletePlaylistTarget;
    private readonly DialogContent _deleteDialogContent;


    private bool _playlistManage;
    private string _managePlaylistId = "";
    private readonly HashSet<int> _batchSelected = new();


    private enum SongMenuCommand { None, AddToQueue, PlayNext, AddNewPlaylist, AddToPlaylist, RemoveFromPlaylist }

    private int _songMenuTrack = -1;
    private Rect _songMenuAnchor;
    private Playlist? _songMenuPlaylist;
    private SongMenuCommand _songMenuCommand;
    private int _songMenuCommandIndex;
    private Playlist? _songMenuLabelSource;
    private string _songMenuLabelName = "";
    private string _songMenuRemoveLabel = "";
    private readonly MenuEntry[] _songMenuEntries = new MenuEntry[18];
    private readonly Playlist?[] _songMenuTargets = new Playlist?[8];
    private readonly Action[] _songMenuPlaylistActions = new Action[8];
    private readonly Action _songMenuAddQueueAction;
    private readonly Action _songMenuPlayNextAction;
    private readonly Action _songMenuAddNewAction;
    private readonly Action _songMenuRemoveAction;


    private readonly PopoverContent _searchPopoverContent;
    private int _searchPick = -1;
    private bool _searchHadFocus;
    private readonly PopoverContent _loginContent;


    private Page _detailReturn = Page.Daily;


    private double _detailActiveAt;

    private sealed class SeekDragState
    {
        public bool Active;
        public float Progress;
        public float Duration;
        public int Track = -1;
        public bool OwnerSeen;

        public void Commit(AppStore store, PlayerState state)
        {
            if (!Active) return;
            float progress = Progress;
            float duration = Duration;
            int track = Track;
            Reset();
            if (duration > 0f && state.Playing == track) store.Seek(progress * duration);
        }

        public void Reset()
        {
            Active = false;
            Progress = 0f;
            Duration = 0f;
            Track = -1;
            OwnerSeen = false;
        }
    }

    private readonly Dictionary<int, SeekDragState> _seekDrags = new();

    private SeekDragState SeekState(int id)
    {
        if (!_seekDrags.TryGetValue(id, out var state))
        {
            state = new SeekDragState();
            _seekDrags[id] = state;
        }
        return state;
    }

    private void CommitAllScrubs()
    {
        if (_state is null) return;
        foreach (var state in _seekDrags.Values)
            if (state.Active) state.Commit(_store, _state);
    }

    private void CommitUnseenScrubs()
    {
        if (_state is null) return;
        foreach (var state in _seekDrags.Values)
            if (state.Active && !state.OwnerSeen) state.Commit(_store, _state);
    }

    private float _detailMouseX = -1f, _detailMouseY = -1f;

    private string _detailTitle = "";
    private double _detailTitleAt;


    private Song? _detailBarSong;
    private string _detailBarTitle = "";


    private TransitionState _detailTransition;
    private Color _detailA, _detailB, _detailVivid;
    private MediaTokens _detailMedia;

    private bool _vinylPrimed;
    private float _vinylAngle;


    private static readonly string? TraceScroll = Environment.GetEnvironmentVariable("SPICA_KG_SCROLL_TRACE");
    private float _traceLastY = -1f;


    private string _coverKey = "", _coverPrev = "";
    private double _coverFadeAt = -10;
    private bool _coverFading;


    private readonly record struct NavEntry(Page Page, Playlist? Playlist, string Keyword,
        string AlbumId = "", string ArtistId = "");

    private readonly List<NavEntry> _nav = new();
    private int _navIndex = -1;
    private PlayerState? _navPlayer;

    public SpicaKgView(AppStore store, ViewAssets assets, IThemeCatalog themes, bool offscreen,
        Action<float, float, float, float, float, bool>? requestThemeRift = null,
        AppUpdateChecker? updater = null, Action? enterMiniMode = null)
    {
        _store = store;
        _assets = assets;
        _themes = themes;
        _ctx = new ViewContext(store, assets);
        _offscreen = offscreen;
        _updater = updater;
        _requestThemeRift = requestThemeRift;
        _enterMiniMode = enterMiniMode;
        _songTable = new SongTable(store, _ctx, OpenSongMenu);
        _daily = MakeTable(TableDailyId);
        _history = MakeTable(TableHistoryId);

        _history.HeaderHeight = 0f;
        _search = MakeTable(TableSearchId);
        _playlist = MakeTable(TablePlaylistId);
        _album = MakeTable(TableAlbumId);
        _artist = MakeTable(TableArtistId);

        _artist.BottomInset = 0f;
        _discoverContent = DrawDiscoverContent;
        _discoverDetailContent = DrawDiscoverDetailContent;
        _recommendedPlaylistsContent = DrawRecommendedPlaylistsContent;
        _fmContent = DrawFmContent;
        _artistAlbumsContent = DrawArtistAlbumsContent;
        _playlistsContent = DrawPlaylistsContent;
        _searchPlaylistsContent = DrawSearchPlaylistsContent;
        _searchAlbumsContent = DrawSearchAlbumsContent;
        _searchArtistsContent = DrawSearchArtistsContent;
        _queueListContent = DrawQueueListContent;
        _settingsContent = DrawSettingsContent;
        _playlistDialogContent = DrawPlaylistDialog;
        _deleteDialogContent = DrawDeletePlaylistDialog;
        _volumePopoverContent = DrawVolumePopoverContent;
        _qualityPopoverContent = DrawQualityPopoverContent;
        _queuePopoverContent = DrawQueuePopoverContent;
        _searchPopoverContent = DrawSearchSuggestContent;
        _loginContent = DrawLoginContent;
        _songMenuAddQueueAction = () => _songMenuCommand = SongMenuCommand.AddToQueue;
        _songMenuPlayNextAction = () => _songMenuCommand = SongMenuCommand.PlayNext;
        _songMenuAddNewAction = () => _songMenuCommand = SongMenuCommand.AddNewPlaylist;
        _songMenuRemoveAction = () => _songMenuCommand = SongMenuCommand.RemoveFromPlaylist;
        for (int i = 0; i < _songMenuPlaylistActions.Length; i++)
        {
            int index = i;
            _songMenuPlaylistActions[index] = () =>
            {
                _songMenuCommand = SongMenuCommand.AddToPlaylist;
                _songMenuCommandIndex = index;
            };
        }
    }

    private void OpenSongMenu(int track, Rect anchor, Playlist? playlist)
    {
        OpenOverlay(Overlay.SongMenu);
        _songMenuTrack = track;
        _songMenuAnchor = anchor;
        _songMenuPlaylist = playlist;
        if (playlist is not null)
        {
            if (!ReferenceEquals(_songMenuLabelSource, playlist) || !string.Equals(_songMenuLabelName, playlist.Name, StringComparison.Ordinal))
            {
                _songMenuLabelSource = playlist;
                _songMenuLabelName = playlist.Name;
                _songMenuRemoveLabel = $"从「{Kit.SingleLine(playlist.Name)}」移除";
            }
        }
        else
        {
            _songMenuLabelSource = null;
            _songMenuLabelName = "";
            _songMenuRemoveLabel = "";
        }
    }


    private TableView MakeTable(int id) => _songTable.CreateTable(id, BarH + BarMargin + 10f);

    public void Draw(ref Ui ui)
    {
        ui.HandleFocusNavigation();
        _store.Pump();
        foreach (var seek in _seekDrags.Values) seek.OwnerSeen = false;
        float w = ui.Context.ViewportW, h = ui.Context.ViewportH;
        var frame = new Rect(0f, 0f, w, h);
        DrawBackdrop(ref ui, w, h);

        var player = _store.Player;
        if (ReferenceEquals(player, PlayerState.Empty) && _store.Content == LoadState.Failed)
        {
            DrawGate(ref ui, w, h);
            DragRegion(ref ui, _windowChrome.TrimDragRegion(frame, w));
        }
        else DrawScene(ref ui, frame, player, w, h);

        CommitUnseenScrubs();
        _windowChrome.Draw(ref ui);
    }

    private void DrawScene(ref Ui ui, in Rect frame, PlayerState player, float w, float h)
    {
        _state = player;
        if (!_store.IsSignedIn && player.Page == Page.Fm) player.Page = Page.Daily;
        if (player.Page != Page.Discover && player.DiscoverDetailOpen) player.CloseDiscoverDetail();
        if (ui.Context.Input.FocusLost) CommitAllScrubs();
        TrackNavigation();
        HandleKeys(ref ui);
        if (_store.TakeNotice() is { } notice) ui.Notice(notice);

        ui.Context.HitClip = null;
        if (_overlay == Overlay.Login && _store.IsSignedIn) CloseOverlay();
        if (player.Page == Page.Now && player.Playing < 0) CloseDetail(ref ui);
        bool detail = player.Page == Page.Now;
        if (detail && _overlay is Overlay.Search or Overlay.SongMenu or Overlay.Queue) CloseOverlay();
        var detailTr = ui.Transition(ref _detailTransition, detail,
            0.34f, 0.26f, EaseKind.OutCubic, EaseKind.InCubic);
        bool detailClosing = !detail && detailTr.Visible;
        if (detailTr.Animating) ui.Action(DetailIdBase + 30, frame, focusable: false);

        if (!detail || detailTr.Animating)
            DrawMainWorkspace(ref ui, frame, player, w, h);
        if (detail || detailTr.Visible)
        {
            float y0 = (1f - detailTr.Value) * h;
            DrawDetail(ref ui, frame.Offset(0f, y0));
        }
        DrawOverlays(ref ui, w, h, detail || detailClosing);
        // 播放时底栏进度与时间标签需要更新：10Hz 对 4 分钟长、几百像素宽的进度条已足够平滑。
        // 逐字歌词 / 黑胶 / 悬停等需要更高帧率的控件各自在自己的绘制里请求。
        if (player.IsPlaying) ui.Context.RequestWakeAt(ui.Context.Now + 1.0 / 10.0);
    }

    private void DrawMainWorkspace(ref Ui ui, in Rect frame, PlayerState player, float w, float h)
    {
        float sideTarget = _store.SidebarCollapsed ? SidebarMinW : SidebarWidths.For(ui.Context.SizeClass);
        float sideW = ui.AnimValue(AnimIdBase + 200, sideTarget, 0.07f);
        bool lyricsVisible = _store.LyricsPanel && player.Playing >= 0;
        float panelTarget = lyricsVisible ? PanelWidths.For(ui.Context.SizeClass) : 0f;
        float panelW = ui.AnimValue(AnimIdBase + 201, panelTarget, 0.08f);
        var main = frame.Inset(sideW, 0f, panelW, 0f);

        ui.Context.HitClip = frame.Inset(0f, 0f, 0f, BarH + BarMargin);
        DrawSidebar(ref ui, sideW, h);
        DrawTopBar(ref ui, sideW, w - panelW);
        DragRegion(ref ui, _windowChrome.TrimDragRegion(main.Take(main.W, TopBarH), w));

        var content = main.Inset(0f, TopBarH, 0f, 0f);
        if (content.W > 160f)
        {
            using (ui.Clip(content))
            {
                if (_store.ShowPageSkeleton(player.Page))
                    Skeleton.Draw(ref ui, _state, content);
                else
                {
                    switch (player.Page)
                    {
                        case Page.Daily: DrawDaily(ref ui, content); break;
                        case Page.Discover: DrawDiscover(ref ui, content); break;
                        case Page.RecommendedPlaylists: DrawRecommendedPlaylists(ref ui, content); break;
                        case Page.History: DrawHistory(ref ui, content); break;
                        case Page.Playlists: DrawPlaylists(ref ui, content); break;
                        case Page.Search: DrawSearch(ref ui, content); break;
                        case Page.Playlist: DrawPlaylist(ref ui, content); break;
                        case Page.Album: DrawAlbum(ref ui, content); break;
                        case Page.Artist: DrawArtist(ref ui, content); break;
                        case Page.Fm: DrawFm(ref ui, content); break;
                        case Page.Settings: DrawSettings(ref ui, content); break;
                    }
                }
            }
        }

        if (panelW > 1f)
        {
            var lyricsPanel = RightPart(frame, panelW);
            DrawPanel(ref ui, lyricsPanel, panelTarget);
            DragRegion(ref ui, _windowChrome.TrimDragRegion(lyricsPanel.Take(panelW, 10f), w));
        }

        if (TraceScroll is { } traceFile && _activeTable is { } traced
            && (traced.Scroll.Goal is not null || MathF.Abs(traced.Scroll.Y - _traceLastY) > 0.01f))
        {
            File.AppendAllText(traceFile,
                $"[scroll] now={ui.Context.Now:F3} dt={(ui.Context.Now - ui.Context.PrevNow) * 1000:F1}ms y={traced.Scroll.Y:F1} goal={(traced.Scroll.Goal?.ToString("F1") ?? "-")}\n");
            _traceLastY = traced.Scroll.Y;
        }

        ui.Context.HitClip = null;
        var bar = BarRect(w, h);
        ui.Anchor("player-bar", bar);
        DrawBottomBar(ref ui, bar);
        DrawContentError(ref ui, sideW, w);
    }

    private void DrawOverlays(ref Ui ui, float w, float h, bool detail)
    {
        DrawSongMenu(ref ui, w, h);
        var loginResult = DrawLogin(ref ui);
        if (loginResult.Dismissed) CloseLogin();
        DrawSearchSuggest(ref ui, w, h);
        DrawVolumePopover(ref ui, detail);
        DrawQualityPopover(ref ui, w, detail);
        DrawQueuePanel(ref ui, w, h);

        var popoverGlass = SpicaKgTheme.PopoverGlass(ui.Theme.ResolvedTokens);
        var playlistOptions = DialogOptions.New with
        {
            Width = 360f,
            Height = 176f,
            Glass = popoverGlass,
            Scrim = Color.Black.WithAlpha(0.45f),
            EnterSeconds = 0.18f,
            ExitSeconds = 0.14f,
        };
        bool playlistOpen = _overlay == Overlay.PlaylistDialog;
        ui.Dialog(PlaylistDialogIdBase, ref playlistOpen, playlistOptions, _playlistDialogContent);
        if (_overlay == Overlay.PlaylistDialog && !playlistOpen) CloseOverlay();

        var deleteOptions = DialogOptions.New with
        {
            Width = 372f,
            Height = 188f,
            Glass = popoverGlass,
            Scrim = Color.Black.WithAlpha(0.45f),
            EnterSeconds = 0.18f,
            ExitSeconds = 0.14f,
        };
        bool deleteOpen = _overlay == Overlay.DeleteDialog;
        var deleteResult = ui.Dialog(DeleteDialogIdBase, ref deleteOpen, deleteOptions, _deleteDialogContent);
        if (_overlay == Overlay.DeleteDialog && !deleteOpen) CloseOverlay();
        if (!deleteResult.Visible) _deletePlaylistTarget = null;
    }

    private void HandleKeys(ref Ui ui)
    {
        var ctx = ui.Context;
        var input = ctx.Input;
        if (ModalOverlay) return;
        if (!input.Preedit.IsEmpty) return;

        if (ui.Shortcut(KeyCode.K, KeyModifiers.Primary, allowInTextInput: true))
        {
            ctx.FocusedId = WidgetId.Hash("search");
            ctx.CaretPos = _state.Search.Length;
            ctx.SelectionStart = ctx.CaretPos;
        }

        if (input.EscapePressed)
        {
            if (_overlay != Overlay.None) CloseOverlay();
            else if (_state.Page == Page.Now) CloseDetail(ref ui);
            else if (_state.Page == Page.Discover && _state.DiscoverDetailOpen) _state.CloseDiscoverDetail();
            else ctx.FocusedId = 0;
        }

        if (ui.Shortcut(KeyCode.Left))
        {
            _detailActiveAt = ctx.Now;
            StepNavigation(-1);
        }
        if (ui.Shortcut(KeyCode.Right))
        {
            _detailActiveAt = ctx.Now;
            StepNavigation(1);
        }
        if (ui.Shortcut(KeyCode.Space))
        {
            _detailActiveAt = ctx.Now;
            _store.TogglePlay();
            ctx.FocusedId = 0;
        }
    }

    private void StepNavigation(int step)
    {
        if (_state.Page == Page.Discover)
        {
            int n = _state.DiscoverCards.Length;
            if (n > 0 && !_state.DiscoverDetailOpen)
                _state.DiscoverCardIndex = (_state.DiscoverCardIndex + step + n) % n;
        }
        else _store.SeekBy(step * 5f);
    }

    private void DrawContentError(ref Ui ui, float sideW, float w)
    {
        if (_store.Content != LoadState.Failed)
        {
            _failNotice = null;
            return;
        }
        if (_failNotice != _store.ContentError)
        {
            _failNotice = _store.ContentError;
            ui.Notice(_store.ContentError ?? "内容加载失败");
        }

        var bar = new Rect(sideW + 16f, ui.RectOf("player-bar").Y - 50f, MathF.Max(0f, w - sideW - 32f), 38f);
        if (bar.W < 220f) return;
        var danger = ui.Theme.Palette.Danger;
        ui.Box(bar, Fill(danger.WithAlpha(0.14f), 12f));
        ui.TextFit(_store.ContentError ?? "内容加载失败",
            bar.Inset(12f, 0f, 96f, 0f), Txt(danger, 12f));
        var retry = new Rect(bar.Right - 78f, bar.Y + 7f, 66f, 24f);
        var st = ui.Action(PageIdBase + 9, retry, focusRadius: 12f);
        ui.Box(retry, Outline(Color.Transparent, danger, 12f));
        ui.Text("重试", retry, Txt(danger, 12f, bold: true, alignX: 0.5f));
        if (st.Clicked || st.Activated) _store.Reload();
    }

    private static void DrawBackdrop(ref Ui ui, float w, float h)
    {
        var amb = ui.Theme.ResolvedTokens.Ambient;
        ui.GradientRect(new Rect(0f, 0f, w, h), Gradient.Vertical(amb.BackdropTop, amb.BackdropBottom));
        ui.Glow(new Rect(w - 620f, -320f, 760f, 640f), amb.GlowPrimary);
        ui.Glow(new Rect(-300f, h - 300f, 680f, 600f), amb.GlowSecondary);
    }

    private void OpenDetail(ref Ui ui)
    {
        if (_state.Page == Page.Now) return;
        _detailReturn = _state.Page;
        if (_overlay is Overlay.Queue or Overlay.Volume or Overlay.Quality) CloseOverlay();
        _detailActiveAt = ui.Context.Now;
        _detailTitleAt = ui.Context.Now;
        _state.Page = Page.Now;
    }

    internal void SnapDetailOpen() => _detailTransition.Snap(true);


    private void CloseDetail(ref Ui ui)
    {
        if (_state.Page != Page.Now) return;
        if (_overlay is Overlay.Volume or Overlay.Quality) CloseOverlay();
        _state.Page = _detailReturn == Page.Now ? Page.Daily : _detailReturn;
    }



    private readonly record struct NavItem(int Id, Page Page, string Label, IconId Icon);

    private static readonly NavItem[] NavItems =
    [
        new(NavIdBase + 0, Page.Daily, "每日推荐", IconId.Home),
        new(NavIdBase + 1, Page.Discover, "探索发现", IconId.Compass),
        new(NavIdBase + 2, Page.Fm, "私人 FM", IconId.Radio),
        new(NavIdBase + 3, Page.History, "播放历史", IconId.History),
        new(NavIdBase + 4, Page.Playlists, "歌单", IconId.Playlist),
    ];

    private static readonly NavItem SettingsNavItem =
        new(NavIdBase + 5, Page.Settings, "设置", IconId.Settings);


    private void DrawSidebar(ref Ui ui, float sideW, float h)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        using var navScope = ui.Variant(SpicaKgTheme.V.Nav);
        var nav = ui.Context.Styles.Nav();
        float maxSide = SidebarWidths.For(ui.Context.SizeClass);
        float t = maxSide > SidebarMinW
            ? Math.Clamp((sideW - SidebarMinW) / (maxSide - SidebarMinW), 0f, 1f)
            : 0f;
        float bottom = h - BarH - BarMargin;
        var panel = new Rect(0f, 0f, sideW, h);

        ui.Fill(panel, tok.SidebarBackground);
        ui.Hairline(sideW, 0f, h, vertical: true, tok.Divider);

        using (ui.Clip(panel))
        {

            var column = panel.Inset(12f, 0f, 12f, 0f);


            var userRow = AccountRow(sideW);
            ui.Anchor("account-row", userRow);
            var auth = _store.Auth;
            bool signedIn = auth is not null;
            var rowSt = ui.Action(NavIdBase + 19, userRow, focusRadius: 12f);
            if (!signedIn && rowSt.HoverT > 0.01f)
                ui.Box(userRow, nav.Body.Hover with { Fill = nav.Body.Hover.Fill.WithAlpha(rowSt.HoverT) });
            var avatar = IconSlot(userRow, 28f, 8f, t);
            ui.Box(avatar, new BoxStyle
            {
                Gradient = Gradient.Horizontal(tok.Accent.Cool, tok.Accent.Alt),
                Border = Color.Transparent, BorderWidth = 0f, Radius = 14f, Padding = 0f,
            });
            var face = _ctx.Cover(auth?.User.Avatar ?? "", CoverRole.Avatar);
            if (face is { } faceRect)
            {
                using (ui.ClipRounded(avatar, avatar.W * 0.5f))
                    ui.Image(faceRect, avatar);
            }
            else if (auth is { } session && session.User.AvatarText.Length > 0)
                ui.Text(session.User.AvatarText, avatar, Txt(tok.Accent.OnPrimary, 12f, bold: true, alignX: 0.5f));
            else
                ui.Icon(IconId.User, avatar.Center(20f, 20f), tok.Accent.OnPrimary);
            if (t > 0.02f)
                ui.TextFit(auth?.User.Nickname ?? "未登录",
                    new Rect(avatar.Right + 8f, userRow.Y, MathF.Max(0f, maxSide - 116f), userRow.H),
                    Txt(tok.Table.RowText.WithAlpha(t), 12f));

            bool rowClicked = !signedIn && (rowSt.Clicked || rowSt.Activated);
            if (t > 0.5f)
            {
                float pillAlpha = Ease.SmoothStep(Math.Clamp((t - 0.5f) / 0.35f, 0f, 1f));
                using (ui.PushOpacity(pillAlpha))
                {
                    var pill = userRow.Inset(userRow.W - 44f, 6f, 0f, 6f);
                    using var rowPriority = ui.PriorityOver(NavIdBase + 19);
                    var pillSt = ui.Action(NavIdBase + 20, pill, focusRadius: 12f);
                    if (pillSt.HoverT > 0.01f)
                        ui.Box(pill, Fill(tok.Nav.HoverBackground.WithAlpha(pillSt.HoverT), 12f));
                    ui.Text((signedIn ? "退出" : "登录").AsSpan(), pill,
                        Txt(Color.Lerp(tok.Chip.Text, tok.Table.RowText, pillSt.HoverT), 11f, alignX: 0.5f));
                    if (pillSt.Clicked || pillSt.Activated)
                    {
                        if (signedIn) _store.SignOut();
                        else OpenLogin();
                    }
                    else if (rowClicked) ToggleLogin();
                }
            }
            else if (rowClicked) ToggleLogin();

            float y = userRow.Bottom + 10f;
            y = DrawSectionLabel(ref ui, "发现", column, y, t);
            y = DrawNavItem(ref ui, in NavItems[0], column, y, t, maxSide);
            y = DrawNavItem(ref ui, in NavItems[1], column, y, t, maxSide);
            if (signedIn) y = DrawNavItem(ref ui, in NavItems[2], column, y, t, maxSide);
            y = DrawSectionLabel(ref ui, "资料库", column, y, t);
            y = DrawNavItem(ref ui, in NavItems[3], column, y, t, maxSide);
            y = DrawNavItem(ref ui, in NavItems[4], column, y, t, maxSide);
            if (signedIn && s.Mine.Length > 0) y = DrawSectionLabel(ref ui, "我的歌单", column, y, t);


            const float NewH = 34f;
            const float FoldH = 34f;
            const float SettingsH = 38f;
            float foldTop = bottom - 12f - FoldH;
            float settingsTop = foldTop - 4f - SettingsH;
            float newTop = signedIn ? settingsTop - NewH - 4f : settingsTop;


            float listBottom = newTop - 10f;
            var row = column.Slice(y, 40f);
            for (int i = 0; signedIn && i < s.Mine.Length && row.Bottom <= listBottom; i++)
            {
                var p = s.Mine[i];
                var st = ui.Action(PlaylistIdBase + i, row, focusRadius: 12f);
                if (st.HoverT > 0.01f)
                    ui.Box(row, nav.Body.Hover with { Fill = nav.Body.Hover.Fill.WithAlpha(st.HoverT) });
                var thumb = IconSlot(row, 28f, 8f, t);
                string cover = _ctx.PlaylistCoverSource(_state, p);
                if (cover.Length > 0 && _ctx.Cover(cover, CoverRole.Thumb) is { } img)
                {
                    using (ui.ClipRounded(thumb, 7f))
                        ui.Image(img, thumb);
                }
                else
                {
                    using (ui.ClipRounded(thumb, 7f))
                        PlaylistCard.DrawPlaceholder(ref ui, thumb, p, 7f);
                }
                if (t > 0.02f)
                {
                    var rowLabel = Interaction.ResolveAnimated(nav.Label,
                        new VisualState { Hovered = st.Hovered }, st.HoverT, st.PressT);
                    ui.TextFit(Kit.SingleLine(p.Name), RowText(row, 46f, MathF.Max(0f, maxSide - 78f)),
                        rowLabel with { Color = rowLabel.Color.WithAlpha(t), AlignX = 0f });
                }
                else
                    ui.TooltipFor(PlaylistIdBase + i, Kit.SingleLine(p.Name), row, st.Hovered, OverlayWidgets.TooltipPlacement.Right);
                if (st.Clicked || st.Activated) _store.OpenPlaylist(p);
                row = row.Below(40f, 2f);
            }

            if (signedIn)
            {

                var newRect = column.Slice(newTop, NewH);
                var newSt = ui.Action(NavIdBase + 21, newRect, focusRadius: 12f);
                var newFill = Color.Lerp(tok.Nav.HoverBackground.WithAlpha(0.35f),
                    tok.Nav.HoverBackground.WithAlpha(0.9f), newSt.HoverT);
                var newRim = Color.Lerp(Color.Transparent, tok.Line.HairlineStrong, newSt.HoverT);
                ui.Box(newRect, Outline(newFill, newRim, 12f));
                var newInk = Color.Lerp(tok.Chip.Text, tok.Table.RowText, newSt.HoverT);
                ui.Icon(IconId.Add, IconSlot(newRect, 20f, 8f, t), newInk);
                if (t > 0.02f)
                    ui.TextFit("新建歌单", RowText(newRect, 38f, MathF.Max(0f, maxSide - 70f)),
                        Txt(newInk.WithAlpha(t), 13f));
                else
                    ui.TooltipFor(NavIdBase + 21, "新建歌单", newRect, newSt.Hovered, OverlayWidgets.TooltipPlacement.Right);
                if (newSt.Clicked || newSt.Activated) StartCreatePlaylist(ref ui);
            }

            DrawNavItem(ref ui, in SettingsNavItem, column, settingsTop, t, maxSide);
            DrawSidebarFold(ref ui, column.Slice(foldTop, FoldH), t);
        }


        float left = ui.Context.Chrome.SystemButtonRegion.Right;
        DragRegion(ref ui, _windowChrome.TrimDragRegion(
            new Rect(left, 0f, MathF.Max(0f, sideW - left), AccountRow(sideW).Y - 2f),
            ui.Context.ViewportW));
    }

    private void ToggleLogin() => ToggleOverlay(Overlay.Login);


    private static Rect AccountRow(float sideW) => new(12f, 34f, sideW - 24f, 36f);

    private static float DrawSectionLabel(ref Ui ui, string label, in Rect column, float y, float t)
    {
        if (t > 0.05f)
            ui.Text(label.AsSpan(), column.Slice(y + 14f, 16f).Inset(8f, 0f, 8f, 0f),
                Txt(ui.Theme.ResolvedTokens.Nav.SectionText.WithAlpha(t), 11f, letterSpacing: 0.3f));
        return y + Mix(14f, 38f, t);
    }



    private void DrawSidebarFold(ref Ui ui, in Rect row, float t)
    {
        var tok = ui.Theme.ResolvedTokens;
        const float Hit = 34f;
        var hit = new Rect(Mix(SidebarMinW * 0.5f - Hit * 0.5f, row.X + 2f, t), row.CenterY - Hit * 0.5f, Hit, Hit);
        int id = NavIdBase + 22;
        var st = ui.Action(id, hit, focusRadius: Hit * 0.5f);

        if (st.HoverT > 0.01f)
        {
            var rim = Color.Lerp(Color.Transparent, tok.Chip.Border, st.HoverT);
            var navSkin = ui.Context.Styles.Nav();
            var fill = navSkin.Body.Hover.Fill.WithAlpha(st.HoverT);
            ui.Box(hit, Outline(fill, rim, Hit * 0.5f));
        }

        var ink = Interaction.ResolveAnimated(ui.Context.Styles.Nav().Icon,
            new VisualState { Hovered = st.Hovered }, st.HoverT, st.PressT);
        float spin = (1f - t) * MathF.PI;
        if (spin < 0.01f) spin = 0f;
        else if (spin > MathF.PI - 0.01f) spin = MathF.PI;
        ui.Icon(IconId.ChevronLeft, hit.Center(18f, 18f), ink, rotation: spin);

        if (st.Clicked || st.Activated) _store.SetSidebarCollapsed(!_store.SidebarCollapsed);
    }

    private float DrawNavItem(ref Ui ui, in NavItem item, in Rect column, float y, float t, float maxSide)
    {
        var s = _state;
        bool selected = s.Page == item.Page
            || (item.Page == Page.Discover && s.Page == Page.RecommendedPlaylists);
        var row = column.Slice(y, 38f);
        var st = ui.Action(item.Id, row, focusRadius: 12f);


        float selectT = ui.AnimValue(AnimIdBase + 300 + (item.Id - NavIdBase), selected ? 1f : 0f, 0.06f);

        var skin = ui.Context.Styles.Nav();
        var state = new VisualState { Hovered = st.Hovered, Pressed = st.Held, Selected = selected };
        var body = Interaction.ResolveAnimated(skin.Body, state, st.HoverT, st.PressT, selectT);
        if (body.Fill.A > 0 || body.Gradient.HasValue) ui.Box(row, body);


        float press = st.PressT * 0.8f;
        var iconInk = Interaction.ResolveAnimated(skin.Icon, state, st.HoverT, st.PressT, selectT);
        ui.Icon(item.Icon, IconSlot(row, 20f, 8f, t).Offset(press, press), iconInk);
        var textInk = Interaction.ResolveAnimated(skin.Label, state, st.HoverT, st.PressT, selectT);
        if (t > 0.02f)
            ui.TextFit(item.Label, RowText(row, 38f, MathF.Max(0f, maxSide - 70f)),
                textInk with { Color = textInk.Color.WithAlpha(t), AlignX = 0f });
        else
            ui.TooltipFor(item.Id, item.Label, row, st.Hovered, OverlayWidgets.TooltipPlacement.Right);

        if (st.Clicked || st.Activated) s.Page = item.Page;
        return y + 40f;
    }




    private void TrackNavigation()
    {
        var s = _state;
        if (!ReferenceEquals(s, _navPlayer))
        {

            _navPlayer = s;
            _nav.Clear();
            _navIndex = -1;
        }
        if (s.Page == Page.Now) return;

        var now = new NavEntry(s.Page, s.Page == Page.Playlist ? s.OpenPlaylist : null,
            s.Page == Page.Search ? s.SearchKeyword : "",
            s.Page == Page.Album ? s.AlbumId : "",
            s.Page == Page.Artist ? s.ArtistId : "");
        if (_navIndex >= 0 && _nav[_navIndex] == now) return;


        if (_navIndex < _nav.Count - 1) _nav.RemoveRange(_navIndex + 1, _nav.Count - _navIndex - 1);
        _nav.Add(now);
        if (_nav.Count > 60) _nav.RemoveAt(0);
        _navIndex = _nav.Count - 1;
    }


    private void Navigate(int step)
    {
        int target = _navIndex + step;
        if (target < 0 || target >= _nav.Count) return;
        _navIndex = target;

        var e = _nav[target];
        if (e.Page == Page.Playlist && e.Playlist is not null) _store.OpenPlaylist(e.Playlist);
        else if (e.Page == Page.Album && e.AlbumId.Length > 0) _store.OpenAlbum(e.AlbumId);
        else if (e.Page == Page.Artist && e.ArtistId.Length > 0) _store.OpenArtist(e.ArtistId);
        else if (e.Page == Page.Search && e.Keyword.Length > 0) _store.Search(e.Keyword);
        else _state.Page = e.Page;
    }



    private void DrawTopBar(ref Ui ui, float sideW, float w)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;


        var bar = new Rect(sideW, 0f, w - sideW, TopBarH);
        ui.Fill(bar, tok.HeaderBackground);
        ui.Hairline(bar.X, bar.Bottom, bar.W, vertical: false, tok.Divider);
        float captionReserve = _windowChrome.TopBarRightReserve(bar, ui.Context.ViewportW);


        var back = bar.Inset(14f, 20f, 0f, 0f).Take(32f, 32f);
        var fwd = back.RightOf(32f, 4f);

        for (int dir = -1; dir <= 1; dir += 2)
        {
            var b = dir < 0 ? back : fwd;
            bool discoverBack = dir < 0 && s.Page == Page.Discover && s.DiscoverDetailOpen;
            bool can = discoverBack || (dir < 0 ? _navIndex > 0 : _navIndex < _nav.Count - 1);
            var st = ui.Action(TopBarIdBase + 30 + dir, b, focusRadius: 16f);
            if (can && st.HoverT > 0.01f)
                ui.Box(b, Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, st.HoverT), 16f));
            ui.Icon(dir < 0 ? IconId.ChevronLeft : IconId.ChevronRight, b.Center(18f, 18f),
                can ? tok.Nav.NormalIcon : tok.Nav.SectionText.WithAlpha(0.45f));
            if (can && (st.Clicked || st.Activated))
            {
                if (discoverBack) s.CloseDiscoverDetail();
                else Navigate(dir);
            }
        }


        const float SearchX = 98f;
        const float SearchW = 260f;
        const float TopToggleSize = 32f;
        const float TopToggleInset = 14f;
        const float TopToggleGap = 8f;
        float searchW = MathF.Min(SearchW,
            MathF.Max(160f, bar.W - SearchX - captionReserve - TopToggleInset
                - TopToggleSize * 2f - TopToggleGap * 2f));
        var search = bar.Inset(SearchX, 22f, 0f, 0f).Take(searchW, 36f);
        ui.Anchor("search", search);
        bool focused = ui.Context.FocusedId == WidgetId.Hash("search");
        float focusT = ui.AnimValue(TopBarIdBase + 20, focused ? 1f : 0f, 0.075f);
        float hoverT = ui.AnimValue(TopBarIdBase + 21, ui.Hit(search) ? 1f : 0f, 0.06f);
        Color searchFill = tok.Field.Background;
        Color searchBorder = Color.Lerp(tok.Field.Border, tok.Nav.NormalIcon, hoverT * 0.35f);
        ui.Shadow(search, 18f, tok.Effect.CardShadow, 8f, 2f);
        ui.Box(search, Outline(searchFill, Color.Lerp(searchBorder, tok.Nav.ActiveIndicator, focusT), 18f));
        ui.Icon(IconId.Search, search.Inset(11f, 9f, 0f, 0f).Take(18f, 18f),
            Color.Lerp(tok.Nav.SectionText, tok.Nav.NormalIcon, MathF.Max(focusT, hoverT * 0.5f)));

        string before = s.Search;
        bool hasText = before.Length > 0;
        bool composing = !ui.Context.Input.Preedit.IsEmpty;
        var inputSt = ui.Input("search", ref s.Search, search.Inset(34f, 0f, hasText ? 34f : 46f, 0f),
            "搜索歌曲、歌单或命令", enabled: true,
            style: new BoxStyle { Fill = Color.Transparent, Border = Color.Transparent, BorderWidth = 0f, Radius = 0f, Padding = 0f },
            focusRing: false);
        if (focused && ui.Context.KeyboardNavActive) Interaction.DrawFocusRing(ui.Context, ref ui, search, 18f);

        if (hasText)
        {

            var clear = search.Inset(search.W - 32f, 7f, 10f, 7f);
            var clearSt = ui.Action(TopBarIdBase + 22, clear, focusable: false);
            if (clearSt.HoverT > 0.01f)
                ui.Box(clear, Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, clearSt.HoverT), 11f));
            ui.Icon(IconId.Close, clear.Center(14f, 14f),
                Color.Lerp(tok.Nav.SectionText, tok.Nav.NormalIcon, clearSt.HoverT));
            if (clearSt.Clicked)
            {
                s.Search = "";
                _searchPick = -1;
                _store.RequestSearchTips("");
            }
        }
        else if (!focused)
        {
            var kbd = search.Inset(search.W - 40f, 8f, 10f, 8f);
            ui.Box(kbd, Outline(tok.Field.KeycapBackground, tok.Field.KeycapBorder, 6f));
            ui.Text("⌘K", kbd, Txt(tok.Nav.NormalText, 11f, bold: true, alignX: 0.5f));
        }


        var input = ui.Context.Input;
        bool changed = !string.Equals(before, s.Search, StringComparison.Ordinal);
        if (changed)
        {
            _searchPick = -1;
            if (focused)
            {
                OpenOverlay(Overlay.Search);
                _store.RequestSearchTips(s.Search);
            }
        }

        if (focused)
        {
            bool empty = s.Search.Trim().Length == 0;
            var words = empty ? _store.HotSearch : _store.SearchTips;
            int historyCount = empty ? Math.Min(_store.SearchHistory.Length, 10) : 0;
            int pickCount = historyCount + Math.Min(words.Length, 8);
            if (!composing)
            {
                if ((input.UpPressedKey || input.DownPressedKey) && !IsOverlay(Overlay.Search)) OpenSearch(ref ui);
                if (IsOverlay(Overlay.Search) && pickCount > 0)
                {
                    if (input.DownPressedKey) _searchPick = Math.Min(_searchPick + 1, pickCount - 1);
                    else if (input.UpPressedKey) _searchPick = Math.Max(_searchPick - 1, -1);
                }
                if (input.EnterPressed)
                {
                    string keyword = s.Search;
                    if (IsOverlay(Overlay.Search) && _searchPick >= 0 && _searchPick < pickCount)
                        keyword = _searchPick < historyCount
                            ? _store.SearchHistory[_searchPick]
                            : words[_searchPick - historyCount];
                    SubmitSearch(keyword);
                }
            }
        }


        if (focused && (!_searchHadFocus || inputSt.Clicked)) OpenSearch(ref ui);
        if (!focused && IsOverlay(Overlay.Search)) CloseOverlay();
        _searchHadFocus = focused;

        var themeBtn = DrawThemeToggle(ref ui, bar, captionReserve);
        var miniBtn = DrawMiniModeToggle(ref ui, bar, themeBtn);
        DrawUpdateIcon(ref ui, bar, miniBtn);
    }


    private Rect DrawMiniModeToggle(ref Ui ui, in Rect bar, in Rect themeBtn)
    {
        var tok = ui.Theme.ResolvedTokens;
        const float Size = 32f, Gap = 8f;
        var btn = new Rect(themeBtn.X - Gap - Size, themeBtn.Y, Size, Size);
        var st = ui.Action(MiniModeToggleId, btn, focusRadius: Size * 0.5f);
        if (st.HoverT > 0.01f)
            ui.Box(btn, Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground.WithAlpha(0.9f), st.HoverT), Size * 0.5f));

        var ink = Color.Lerp(tok.Nav.SectionText.WithAlpha(0.72f), tok.Table.RowText, st.HoverT);
        float press = st.PressT * 0.8f;
        ui.Icon(IconId.DockBottom, btn.Center(17f, 17f).Offset(press, press), ink);
        ui.TooltipFor(MiniModeToggleId, "小窗口模式", btn, st.Hovered, OverlayWidgets.TooltipPlacement.Left);

        if (st.Clicked || st.Activated)
        {
            if (_overlay is Overlay.Queue or Overlay.Volume or Overlay.Quality) CloseOverlay();
            _enterMiniMode?.Invoke();
        }
        return btn;
    }


    private void DrawUpdateIcon(ref Ui ui, in Rect bar, in Rect rightBtn)
    {
        if (_updater?.Version is not { Length: > 0 } version) return;

        var tok = ui.Theme.ResolvedTokens;
        const float Size = 32f, Gap = 8f;
        var btn = new Rect(rightBtn.X - Gap - Size, rightBtn.Y, Size, Size);
        var st = ui.Action(UpdateIconId, btn, focusRadius: Size * 0.5f);
        if (st.HoverT > 0.01f)
            ui.Box(btn, Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground.WithAlpha(0.9f), st.HoverT), Size * 0.5f));

        Color accent = tok.Nav.ActiveIndicator;
        Color ink = Color.Lerp(accent, tok.Table.RowText, st.HoverT * 0.25f);
        ui.Icon(IconId.Download, btn.Center(18f, 18f).Offset(st.PressT * 1.25f, st.PressT * 1.25f), ink);
        ui.FillCircle(btn.X + 23f, btn.Y + 9f, 3f, accent);
        ui.TooltipFor(UpdateIconId, $"发现新版本 v{version}，点击前往下载",
            btn, st.Hovered, OverlayWidgets.TooltipPlacement.Below);

        if (st.Clicked || st.Activated)
        {
            string? error = _updater.OpenReleasePage();
            if (error is not null) ui.Notice(error);
        }
    }

    private Rect DrawThemeToggle(ref Ui ui, in Rect bar, float rightReserve = 0f)
    {
        var tok = ui.Theme.ResolvedTokens;
        const float Size = 32f;
        var btn = new Rect(bar.Right - rightReserve - 14f - Size, bar.Y + (TopBarH - Size) * 0.5f, Size, Size);
        var st = ui.Action(ThemeToggleId, btn, focusRadius: Size * 0.5f);
        if (st.HoverT > 0.01f)
            ui.Box(btn, Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground.WithAlpha(0.9f), st.HoverT), Size * 0.5f));

        bool light = ui.Theme.IsLight;
        float swap = ui.AnimValue(ThemeSwapAnimId, light ? 1f : 0f, 0.045f);
        var ink = Color.Lerp(tok.Nav.SectionText.WithAlpha(0.72f), tok.Table.RowText, st.HoverT);
        float press = st.PressT * 0.8f;
        var iconRect = btn.Center(17f, 17f).Offset(press, press);
        if (swap < 0.995f)
            ui.Icon(IconId.Sun, iconRect, ink.MultiplyAlpha(1f - swap), rotation: swap * 1.2f);
        if (swap > 0.005f)
            ui.Icon(IconId.Moon, iconRect, ink.MultiplyAlpha(swap), rotation: -(1f - swap) * 1.2f);

        ui.TooltipFor(ThemeToggleId, light ? "切换到暗色" : "切换到浅色",
            btn, st.Hovered, OverlayWidgets.TooltipPlacement.Left);

        if (st.Clicked || st.Activated)
        {
            bool targetLight = !light;
            _store.SetTheme(targetLight ? AppThemes.Light : AppThemes.Dark);
            RequestThemeRift(targetLight, btn, ui.Context);
        }
        return btn;
    }




    private void OpenSearch(ref Ui ui)
    {
        if (IsOverlay(Overlay.Search)) return;
        OpenOverlay(Overlay.Search);
        _searchPick = -1;
        _store.RequestHotSearch();
        string text = _state.Search.Trim();
        if (text.Length > 0 && _store.SearchTips.Length == 0 && !_store.SearchTipsLoading)
            _store.RequestSearchTips(text);
    }


    private void SubmitSearch(string keyword)
    {
        if (IsOverlay(Overlay.Search)) CloseOverlay();
        _searchPick = -1;
        keyword = keyword.Trim();
        if (keyword.Length == 0) return;
        _state.Search = keyword;
        _store.Search(keyword);
    }

    private PopoverResult DrawSearchSuggest(ref Ui ui, float w, float h)
    {
        var s = _state;
        Rect anchor = ui.RectOf("search");
        bool hot = s.Search.Trim().Length == 0;
        var words = hot ? _store.HotSearch : _store.SearchTips;
        const float Pad = 10f, RowH = 34f, ChipH = 28f, Gap = 8f, SectionGap = 12f;
        int tips = Math.Min(words.Length, 8);
        int hotRows = (tips + 1) / 2;
        int history = hot ? Math.Min(_store.SearchHistory.Length, 10) : 0;
        int historyRows = (history + 1) / 2;
        float bodyH;
        if (!hot)
        {
            bodyH = tips == 0 ? RowH : tips * RowH;
        }
        else
        {
            bodyH = history == 0 ? 0f : 24f + historyRows * ChipH + (historyRows - 1) * Gap;
            if (tips > 0)
            {
                if (bodyH > 0f) bodyH += SectionGap;
                bodyH += 24f + hotRows * ChipH + (hotRows - 1) * Gap;
            }
            if (bodyH == 0f) bodyH = 24f;
        }
        float popW = MathF.Min(MathF.Max(anchor.W, 300f), MathF.Max(180f, w - 16f));
        float maxH = MathF.Max(60f, h - 12f - anchor.Bottom - 6f);
        float popH = MathF.Min(Pad * 2f + bodyH, maxH);
        var popTok = ui.Theme.ResolvedTokens;
        var options = PopoverOptions.Default with
        {
            Width = popW,
            Height = popH,
            Side = PopoverSide.Below,
            Align = PopoverAlign.Start,
            Offset = 6f,
            Margin = 8f,
            Slide = 6f,
            Panel = Outline(popTok.Popup.Background, popTok.Popup.Border, 16f),
            ExemptAnchor = true,
            Modal = false,
            EnterSeconds = 0.16f,
            ExitSeconds = 0.12f,
        };
        bool open = IsOverlay(Overlay.Search);
        var result = ui.Popover(PlayerIdBase + 63, ref open, anchor, options, _searchPopoverContent);
        if (IsOverlay(Overlay.Search) && !open) CloseOverlay();
        if (result.Dismissed) _searchPick = -1;
        return result;
    }

    private void DrawSearchSuggestContent(ref Ui ui, in Rect pop)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        const float Pad = 10f, RowH = 34f, ChipH = 28f, Gap = 8f, SectionGap = 12f;
        bool hot = s.Search.Trim().Length == 0;
        var words = hot ? _store.HotSearch : _store.SearchTips;
        int tips = Math.Min(words.Length, 8);
        using (ui.Clip(pop))
        {
            if (hot)
            {
                var history = _store.SearchHistory;
                int historyCount = Math.Min(history.Length, 10);
                float chipW = (pop.W - Pad * 2f - Gap) * 0.5f;
                float y = pop.Y + Pad;
                bool clearClicked = false;

                if (historyCount > 0)
                {
                    var head = new Rect(pop.X + Pad, y, pop.W - Pad * 2f, 24f);
                    ui.Text("搜索历史", head, Txt(tok.Nav.SectionText, 11f, bold: true));

                    var clear = new Rect(head.Right - 44f, y, 44f, 24f);
                    var clearSt = ui.Action(TopBarIdBase + 120, clear, focusRadius: 8f, focusable: false);
                    if (clearSt.HoverT > 0.01f)
                        ui.Box(clear, Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, clearSt.HoverT), 8f));
                    ui.Text("清空", clear, Txt(Color.Lerp(tok.Nav.SectionText, tok.Nav.NormalText, clearSt.HoverT),
                        11f, bold: true, alignX: 0.5f));
                    clearClicked = clearSt.Clicked;
                    y += 24f;

                    for (int i = 0; i < historyCount; i++)
                    {
                        var cell = new Rect(pop.X + Pad + i % 2 * (chipW + Gap),
                            y + i / 2 * (ChipH + Gap), chipW, ChipH);
                        var st = ui.Action(TopBarIdBase + 100 + i, cell, focusRadius: ChipH * 0.5f, focusable: false);
                        float on = MathF.Max(st.HoverT, _searchPick == i ? 1f : 0f);
                        var fill = Color.Lerp(tok.Chip.Background, tok.Nav.SelectedText, 0.10f * on);
                        ui.Box(cell, Outline(fill, tok.Chip.Border, ChipH * 0.5f));
                        ui.TextFit(history[i], cell.Inset(14f, 0f, 14f, 0f), Txt(tok.Nav.NormalText, 12f));
                        if (st.Clicked) SubmitSearch(history[i]);
                    }
                    int historyRows = (historyCount + 1) / 2;
                    y += historyRows * ChipH + (historyRows - 1) * Gap;
                }

                if (tips == 0)
                {
                    if (historyCount == 0)
                        ui.TextFit("输入关键词搜索歌曲", new Rect(pop.X + Pad, y, pop.W - Pad * 2f, 24f),
                            Txt(tok.Nav.SectionText, 12f));
                    if (clearClicked) { _store.ClearSearchHistory(); _searchPick = -1; }
                    return;
                }

                if (historyCount > 0) y += SectionGap;
                var hotHead = new Rect(pop.X + Pad, y, pop.W - Pad * 2f, 24f);
                ui.Text("热门搜索", hotHead, Txt(tok.Nav.SectionText, 11f, bold: true));

                for (int i = 0; i < tips; i++)
                {
                    var cell = new Rect(pop.X + Pad + i % 2 * (chipW + Gap),
                        hotHead.Bottom + i / 2 * (ChipH + Gap), chipW, ChipH);
                    var st = ui.Action(TopBarIdBase + 80 + i, cell, focusRadius: ChipH * 0.5f, focusable: false);
                    float on = MathF.Max(st.HoverT, _searchPick == historyCount + i ? 1f : 0f);
                    var fill = Color.Lerp(tok.Chip.Background, tok.Nav.SelectedText, 0.10f * on);
                    ui.Box(cell, Outline(fill, tok.Chip.Border, ChipH * 0.5f));
                    ui.TextFit(words[i], cell.Inset(14f, 0f, 14f, 0f), Txt(tok.Nav.NormalText, 12f));
                    if (st.Clicked) SubmitSearch(words[i]);
                }
                if (clearClicked) { _store.ClearSearchHistory(); _searchPick = -1; }
                return;
            }

            if (tips == 0)
            {
                var hintRect = new Rect(pop.X + Pad, pop.Y + Pad, pop.W - Pad * 2f, RowH);
                if (_store.SearchTipsLoading) ui.TextFit("正在联想…", hintRect, Txt(tok.Nav.SectionText, 12f));
                else ui.TextFit($"按回车搜索「{s.Search.Trim()}」", hintRect, Txt(tok.Nav.SectionText, 12f));
                return;
            }

            for (int i = 0; i < tips; i++)
            {
                var row = new Rect(pop.X + 6f, pop.Y + Pad + i * RowH, pop.W - 12f, RowH);
                var st = ui.Action(TopBarIdBase + 60 + i, row, focusRadius: 8f,
                    focusable: false, drawFocusRing: false);
                float on = MathF.Max(st.HoverT, _searchPick == i ? 1f : 0f);
                if (on > 0.01f)
                    ui.Box(row, Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, on), 8f));
                ui.Icon(IconId.Search, new Rect(row.X + 10f, row.CenterY - 7f, 14f, 14f), tok.Nav.SectionText);
                ui.TextFit(words[i], row.Inset(32f, 0f, 12f, 0f), Txt(tok.Nav.NormalText, 13f));
                if (st.Clicked) SubmitSearch(words[i]);
            }
        }
    }




    private void DrawPanel(ref Ui ui, in Rect panel, float panelTarget)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        var cur = s.Current;

        using (ui.Clip(panel))
        {
            ui.Fill(panel, tok.SidebarBackground);
            ui.Hairline(panel.X, 0f, panel.H, vertical: true, tok.Divider);

            bool customFrame = _windowChrome.DrawsAppFrame;
            float headerTop = customFrame ? 10f : 20f;
            var np = panel.Inset(16f, headerTop, 0f, 0f).Take(52f, 52f);
            var npSt = ui.Action(PanelIdBase + 0, np, focusRadius: 14f);
            FadeCover(ref ui, np, cur.Cover, CoverRole.Thumb, tok.Surface.Alt, SpicaKgTheme.Radius.Md);
            if (cur.Cover.Length == 0 && !_coverFading)
                ui.Icon(IconId.Music, np.Center(22f, 22f), tok.Nav.SectionText);
            if (npSt.HoverT > 0.01f)
                ui.Box(np, Outline(Color.Transparent,
                    ui.Theme.App().Media.CoverHoverBorder.MultiplyAlpha(npSt.HoverT), 14f));

            if ((npSt.Clicked || npSt.Activated) && s.Playing >= 0) OpenDetail(ref ui);

            float metaRightInset = customFrame ? _windowChrome.CaptionReserve + 8f : 16f;
            float metaW = MathF.Max(0f, panel.W - 16f - 52f - 12f - metaRightInset);

            var meta = np.RightOf(metaW, 12f);
            ui.TextFit(cur.Title, meta.Inset(0f, 4f, 0f, 0f).Take(metaW, 22f),
                Txt(ui.Theme.App().Player.PrimaryText, 14f, bold: true));
            ui.TextFit(s.Playing >= 0 ? cur.Artist : "选一首歌开始播放",
                meta.Inset(0f, 28f, 0f, 0f).Take(metaW, 18f), Txt(ui.Theme.App().Player.SecondaryText, 12f));

            var body = panel.Inset(10f, customFrame ? 82f : 92f, 10f, BarH + BarMargin + 10f);
            if (body.H > 60f && s.Playing >= 0)
            {

                float lyricWidth = panelTarget > 1f
                    ? MathF.Max(1f, panelTarget - 44f)
                    : (_panelLyricLayout.Width > 0f ? _panelLyricLayout.Width : MathF.Max(1f, body.W - 24f));
                DrawLyrics(ref ui, body, new LyricInk(tok.Table.RowText, tok.Table.RowText,
                    tok.Table.SecondaryText, tok.Table.SecondaryText), _panelLyricLayout,
                    layoutWidth: lyricWidth);
            }
        }
    }


    private readonly record struct LyricInk(Color Active, Color TranslationActive, Color Idle, Color Past);


    private sealed class LyricLayout
    {
        public LyricLine[] Lines = [];
        public float Width = -1f, Zoom, Dpi;
        public bool ShowTranslation;
        public int Version;
        public int Rendered;
        public float[] Tops = [];
        public float[] Heights = [];
        public byte[] OrigRows = [];
        public byte[] TransRows = [];
        public float OrigRowStep;
        public float TransRowStep;
        public float TransGap;

        public void EnsureCapacity(int count)
        {
            if (Tops.Length >= count) return;
            int capacity = Math.Max(count, 16);
            Tops = new float[capacity];
            Heights = new float[capacity];
            OrigRows = new byte[capacity];
            TransRows = new byte[capacity];
        }
    }


    private static float LyricRowStep(ref Ui ui, float logicalSize, bool bold)
    {
        float scale = SpicaKgTheme.ScaleFor(logicalSize);
        var glyphs = ui.Context.ResolveFont(ui.Theme.Metrics.FontSize * scale, bold, out float residual);
        return glyphs is null ? logicalSize * 1.35f : glyphs.LineHeight * residual;
    }


    private static int LyricWrappedRows(ref Ui ui, ReadOnlySpan<char> text, float width, float logicalSize, bool bold)
    {
        if (text.IsEmpty || width <= 0f) return 1;
        float scale = SpicaKgTheme.ScaleFor(logicalSize);
        var glyphs = ui.Context.ResolveFont(ui.Theme.Metrics.FontSize * scale, bold, out float residual);
        if (glyphs is null) return 1;
        Span<TextLayout.Line> lines = stackalloc TextLayout.Line[64];
        int count = TextLayout.Wrap(glyphs, text, width, residual, 0f, lines);
        return count > 0 ? count : 1;
    }


    private static void EnsureLyricLayout(ref Ui ui, LyricLayout layout, LyricLine[] lines,
        float width, float zoom, bool showTranslation)
    {
        float dpi = ui.Context.DpiScale;
        if (ReferenceEquals(layout.Lines, lines) && layout.Width == width && layout.Zoom == zoom
            && layout.ShowTranslation == showTranslation && layout.Dpi == dpi)
            return;

        layout.Lines = lines;
        layout.Width = width;
        layout.Zoom = zoom;
        layout.ShowTranslation = showTranslation;
        layout.Dpi = dpi;
        int n = lines.Length;
        layout.EnsureCapacity(n);

        float size = SpicaKgTheme.Lyric.Size * zoom;
        float transSize = SpicaKgTheme.Lyric.TranslationSize * zoom;

        float origRowStep = MathF.Max(LyricRowStep(ref ui, size, false), LyricRowStep(ref ui, size, true));
        float transRowStep = MathF.Max(LyricRowStep(ref ui, transSize, false), LyricRowStep(ref ui, transSize, true));
        if (origRowStep <= 0f) origRowStep = size * 1.35f;
        if (transRowStep <= 0f) transRowStep = transSize * 1.35f;
        float transGap = SpicaKgTheme.Lyric.TranslationGap * zoom;
        float blockGap = SpicaKgTheme.Lyric.BlockGap * zoom;
        layout.OrigRowStep = origRowStep;
        layout.TransRowStep = transRowStep;
        layout.TransGap = transGap;

        float cursor = 0f;
        for (int i = 0; i < n; i++)
        {
            var line = lines[i];
            int origRows = Math.Max(
                LyricWrappedRows(ref ui, line.Text, width, size, false),
                LyricWrappedRows(ref ui, line.Text, width, size, true));
            int transRows = 0;
            if (showTranslation && line.Translation is { Length: > 0 } translation)
            {
                transRows = Math.Max(
                    LyricWrappedRows(ref ui, translation, width, transSize, false),
                    LyricWrappedRows(ref ui, translation, width, transSize, true));
            }
            if (origRows > 255) origRows = 255;
            if (transRows > 255) transRows = 255;
            layout.OrigRows[i] = (byte)origRows;
            layout.TransRows[i] = (byte)transRows;
            layout.Tops[i] = cursor;
            float height = origRows * origRowStep + (transRows > 0 ? transGap + transRows * transRowStep : 0f);
            layout.Heights[i] = height;
            cursor += height + blockGap;
        }
        layout.Version++;
    }





    private void DrawLyrics(ref Ui ui, in Rect body, in LyricInk ink, LyricLayout layout, float zoom = 1f, int idBase = AnimIdBase, float padX = 12f, float layoutWidth = 0f)
    {
        var s = _state;
        var lines = s.LyricsOf(s.Playing);
        int n = lines.Length;
        if (n == 0) return;
        int active = s.LyricIndex();
        float x = body.X + padX, w = body.W - padX * 2f;
        float measureWidth = layoutWidth > 0f ? layoutWidth : w;
        bool showTranslation = _store.LyricsTranslation && Kit.HasAnyTranslation(lines);
        EnsureLyricLayout(ref ui, layout, lines, measureWidth, zoom, showTranslation);
        float textW = layout.Width > 0f ? layout.Width : measureWidth;
        float size = SpicaKgTheme.Lyric.Size * zoom;
        float transSize = SpicaKgTheme.Lyric.TranslationSize * zoom;

        float activeCenter = layout.Tops[active] + layout.Heights[active] * 0.5f;
        float spanH = MathF.Max(1f, layout.Heights[active] + SpicaKgTheme.Lyric.BlockGap * zoom);
        bool relayout = layout.Rendered != layout.Version;
        layout.Rendered = layout.Version;

        if (s.Playing != _lyricSong)
        {
            _lyricSong = s.Playing;
            _lyricActive = active;
            _lyricEnterAt = ui.Context.Now;
            s.LyricBias = 0f;
            ui.SetSpringValue(idBase + 2000, activeCenter - spanH * SpicaKgTheme.Lyric.EntranceLines);
            ui.SetAnimValue(idBase + 2001, 0f);
        }
        else if (relayout)
        {

            s.LyricBias = 0f;
            ui.SetSpringValue(idBase + 2000, activeCenter);
            ui.SetAnimValue(idBase + 2001, 0f);
        }

        if (active != _lyricActive)
        {

            if (Math.Abs(active - _lyricActive) > 2) ui.SetSpringValue(idBase + 2000, activeCenter);
            _lyricActive = active;
            s.LyricBias = 0f;
        }


        float anchor = body.Y + body.H * SpicaKgTheme.Lyric.Anchor;


        float firstCenter = layout.Tops[0] + layout.Heights[0] * 0.5f;
        float lastCenter = layout.Tops[n - 1] + layout.Heights[n - 1] * 0.5f;
        float maxBias = MathF.Max(0f, activeCenter - firstCenter);
        float minBias = -MathF.Max(0f, lastCenter - activeCenter);
        float wheel = ui.Context.Input.ScrollPixelsY(ui.Theme.Metrics.ScrollWheelPixels);
        if (ui.Hit(body) && wheel != 0f)
        {
            s.LyricBias = Math.Clamp(s.LyricBias + wheel, minBias, maxBias);
            ui.Context.RequestWakeAt(ui.Context.Now);
        }
        s.LyricBias = Math.Clamp(s.LyricBias, minBias, maxBias);

        float scroll = ui.SpringValue(idBase + 2000, activeCenter, SpicaKgTheme.Lyric.Stiffness, SpicaKgTheme.Lyric.Damping);
        float bias = ui.AnimValue(idBase + 2001, s.LyricBias, 0.06f);
        float enter = ui.Anim(_lyricEnterAt, SpicaKgTheme.Lyric.EntranceSeconds);
        float originY = anchor - scroll + bias;
        float fadeLen = MathF.Max(1f, body.H * 0.15f);

        using (ui.Clip(body))
        {
            for (int i = 0; i < n; i++)
            {
                float y = originY + layout.Tops[i];
                float blockH = layout.Heights[i];
                if (y > body.Bottom + spanH) break;
                if (y + blockH < body.Y - spanH) continue;


                float offsetY = layout.Tops[i] + blockH * 0.5f - scroll;
                float far = i == active ? 0f : MathF.Min(1f, MathF.Abs(offsetY) / (spanH * SpicaKgTheme.Lyric.FadeLines));
                float lineCenter = y + blockH * 0.5f;
                float edge = MathF.Min(Ease.SmoothStep(Math.Clamp((lineCenter - body.Y) / fadeLen, 0f, 1f)),
                    Ease.SmoothStep(Math.Clamp((body.Bottom - lineCenter) / fadeLen, 0f, 1f)));
                float alpha = (SpicaKgTheme.Lyric.MinAlpha + (1f - SpicaKgTheme.Lyric.MinAlpha) * (1f - far)) * edge * enter;
                float scale = 1f - (1f - SpicaKgTheme.Lyric.InactiveScale) * far;
                if (alpha < 0.01f) continue;

                var r = new Rect(x, y, w, blockH);
                var st = ui.Interact(Interaction.Mix(idBase + 100, i), r, focusable: false);
                if (st.Clicked)
                {
                    _store.Seek((float)lines[i].Time);
                    s.LyricBias = 0f;
                }

                float textH = layout.OrigRows[i] * layout.OrigRowStep;
                var textRect = new Rect(x, y, textW, textH);
                Color idle = i < active ? ink.Past : ink.Idle;
                string text = lines[i].Text;
                if (i == active)
                {



                    float cursor = MathF.Min(s.LyricCursor(active), text.Length);

                    ui.Text(text.AsSpan(), textRect,
                        Txt(ink.Active.MultiplyAlpha(alpha * SpicaKgTheme.Lyric.UnsungAlpha), size, bold: true) with { Zoom = scale },
                        cursor + SpicaKgTheme.Lyric.SoftEdge - 1f, ink.Active.MultiplyAlpha(alpha), soft: SpicaKgTheme.Lyric.SoftEdge);
                }
                else
                {
                    ui.Text(text.AsSpan(), textRect, Txt(idle.MultiplyAlpha(alpha), size) with { Zoom = scale });
                }

                int transRows = layout.TransRows[i];
                if (transRows > 0 && lines[i].Translation is { Length: > 0 } translation)
                {
                    var transRect = new Rect(x, y + textH + layout.TransGap, textW, transRows * layout.TransRowStep);
                    Color transInk = i == active
                        ? ink.TranslationActive.MultiplyAlpha(alpha)
                        : idle.MultiplyAlpha(alpha * SpicaKgTheme.Lyric.TranslationAlpha);
                    ui.Text(translation.AsSpan(), transRect,
                        Txt(transInk, transSize, bold: i == active) with { Zoom = scale });
                }
            }
        }
        // 逐字填充随播放进度连续推进：只有歌词可见且正在播放时才需要高帧率
        if (s.IsPlaying && ui.Context.AnimationsEnabled)
            ui.Context.RequestWakeAt(ui.Context.Now);
    }





    private static Rect BarRect(float w, float h) => new(BarMargin, h - BarH - BarMargin, w - BarMargin * 2f, BarH);

    private void DrawBottomBar(ref Ui ui, in Rect bar)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        ui.Glass(bar, SpicaKgTheme.BarGlass(tok));
        using (ui.Clip(bar))
        {
            float cy = bar.Y + 33f;
            DrawBottomBarUtilities(ref ui, bar, cy, tok, s);
            DrawBottomBarTransport(ref ui, bar, cy, tok, s, s.Current);
        }
    }

    private void DrawBottomBarUtilities(ref Ui ui, in Rect bar, float cy, ThemeTokens tok, PlayerState s)
    {
        const float UtilSize = 34f, UtilGap = 6f, QualityGap = 10f;
        var lyr = new Rect(bar.Right - 12f - UtilSize, cy - UtilSize * 0.5f, UtilSize, UtilSize);
        bool lyricsOpen = _store.LyricsPanel && s.Playing >= 0;
        var lyrSt = BarButtons.IconButton(ref ui, PlayerIdBase + 28, lyr, IconId.Lyrics, lyricsOpen, 20f);
        ui.TooltipFor(PlayerIdBase + 28, lyricsOpen ? "关闭歌词栏" : "显示歌词栏", lyr, lyrSt.Hovered,
            OverlayWidgets.TooltipPlacement.Auto);
        if (Pressed(lyrSt))
        {
            if (_overlay is Overlay.Queue or Overlay.Volume or Overlay.Quality) CloseOverlay();
            if (s.Playing < 0) ui.Notice("先播放一首歌");
            else _store.SetLyricsPanel(!_store.LyricsPanel);
        }

        var desk = new Rect(lyr.X - UtilGap - UtilSize, cy - UtilSize * 0.5f, UtilSize, UtilSize);
        ui.Anchor("player-desktop-lyrics", desk);
        bool deskLocked = _store.DesktopLyricsLocked;
        bool deskOn = _store.DesktopLyrics;
        var deskSt = deskLocked
            ? BarButtons.IconButton(ref ui, PlayerIdBase + 33, desk, IconId.Lock, deskOn, 20f)
            : BarButtons.TextButton(ref ui, PlayerIdBase + 33, desk, "词", deskOn);
        ui.TooltipFor(PlayerIdBase + 33,
            deskLocked ? "关闭桌面歌词（已锁定）" : deskOn ? "关闭桌面歌词" : "开启桌面歌词",
            desk, deskSt.Hovered, OverlayWidgets.TooltipPlacement.Auto);
        if (Pressed(deskSt)) ToggleDesktopLyrics(ref ui);

        var queueBtn = new Rect(desk.X - UtilGap - UtilSize, cy - UtilSize * 0.5f, UtilSize, UtilSize);
        ui.Anchor("player-queue", queueBtn);
        var queueSt = BarButtons.IconButton(ref ui, PlayerIdBase + 34, queueBtn, IconId.Queue, IsOverlay(Overlay.Queue), 20f);
        int manualCount = s.ManualQueueCount;
        if (manualCount > 0)
        {
            var queueBadge = new Rect(queueBtn.Right - 14f, queueBtn.Y + 2f, 14f, 14f);
            ui.Box(queueBadge, Fill(tok.Accent.Primary, 7f));
            ui.Text(manualCount > 99 ? "99" : CountLabel(manualCount), queueBadge,
                Txt(tok.Accent.OnPrimary, 9f, bold: true, alignX: 0.5f));
        }
        if (queueSt.Hovered)
        {
            string queueTip = manualCount > 0
                ? $"播放队列 · 手动待播 {manualCount} 首"
                : s.ContextQueueCount > 0 ? $"播放队列 · 播放来源：{QueueSourceLabel(s)}" : "播放队列";
            ui.TooltipFor(PlayerIdBase + 34, queueTip, queueBtn, true, OverlayWidgets.TooltipPlacement.Auto);
        }
        else ui.TooltipFor(PlayerIdBase + 34, ReadOnlySpan<char>.Empty, queueBtn, false, OverlayWidgets.TooltipPlacement.Auto);
        if (Pressed(queueSt)) ToggleQueue(ref ui);

        string quality = _store.Quality;
        string tierLabel = QualityTier.Label(quality);
        float tierW = MathF.Max(48f, ui.MeasureText(tierLabel, SpicaKgTheme.ScaleFor(12f)) + 22f);
        var tier = new Rect(queueBtn.X - QualityGap - tierW, cy - 14f, tierW, 28f);
        ui.Anchor("player-quality", tier);
        ui.Fill(new Rect(queueBtn.X - QualityGap * 0.5f, cy - 9f, 1f, 18f), tok.Nav.SectionText.WithAlpha(0.28f));
        bool tierOn = quality != QualityTier.Standard;
        var tierSt = ui.Action(PlayerIdBase + 32, tier, focusRadius: 9f);
        Color tierInk = tierOn ? tok.Nav.ActiveIndicator : tok.Nav.NormalIcon;
        if (tierOn)
        {
            float hot = MathF.Max(tierSt.HoverT, tierSt.PressT * 0.7f);
            ui.Box(tier, Outline(tok.Nav.ActiveIndicator.WithAlpha(0.14f + 0.08f * hot + 0.08f * tierSt.PressT),
                tok.Nav.ActiveIndicator.WithAlpha(0.45f + 0.3f * hot), 9f));
        }
        else
        {
            float hot = MathF.Max(tierSt.HoverT, tierSt.PressT);
            ui.Box(tier, Outline(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, hot),
                Color.Lerp(tok.Chip.Border, tok.Nav.NormalIcon, tierSt.HoverT), 9f));
            tierInk = Color.Lerp(tok.Nav.NormalIcon, tok.Nav.SelectedText, tierSt.HoverT);
        }
        ui.Text(tierLabel, tier, Txt(tierInk, 12f, bold: true, alignX: 0.5f));
        if (tierSt.Hovered)
        {
            string tierTip = _store.IsSignedIn ? $"音质 · {tierLabel}" : $"音质 · {tierLabel}（登录后可切换）";
            ui.TooltipFor(PlayerIdBase + 32, tierTip, tier, true, OverlayWidgets.TooltipPlacement.Auto);
        }
        else ui.TooltipFor(PlayerIdBase + 32, ReadOnlySpan<char>.Empty, tier, false, OverlayWidgets.TooltipPlacement.Auto);
        if (Pressed(tierSt)) ToggleQuality(ref ui);
    }

    private void DrawBottomBarTransport(ref Ui ui, in Rect bar, float cy, ThemeTokens tok, PlayerState s, Song cur)
    {
        const float UtilSize = 34f;
        const float GroupHalf = 118f, TimeGap = 8f, TimeW = 40f;
        const float LeftFixed = 126f, SideOff = GroupHalf - 17f, TransportOff = 54f;
        var cover = new Rect(bar.X + 12f, cy - 26f, 52f, 52f);
        var coverSt = ui.Action(PlayerIdBase + 20, cover, focusRadius: 12f);
        FadeCover(ref ui, cover, cur.Cover, CoverRole.Thumb, tok.Surface.Alt, SpicaKgTheme.Radius.Md);
        if (cur.Cover.Length == 0 && !_coverFading)
            ui.Icon(IconId.Music, cover.Center(22f, 22f), tok.Nav.SectionText);
        if (coverSt.HoverT > 0.01f)
            ui.Box(cover, Outline(Color.Transparent,
                ui.Theme.App().Media.CoverHoverBorder.MultiplyAlpha(coverSt.HoverT), 12f));
        if ((coverSt.Clicked || coverSt.Activated) && s.Playing >= 0) OpenDetail(ref ui);

        float cx = bar.CenterX;
        float metaX = cover.Right + 12f;
        float colHalf = Math.Clamp(bar.W * 0.5f - LeftFixed - 60f, GroupHalf, GroupHalf + TimeGap + TimeW);
        float metaW = Math.Clamp(bar.W * 0.5f - colHalf - LeftFixed, 0f, 280f);
        var meta = new Rect(metaX, cy - 20.5f, metaW, 41f);
        var titleRect = meta.Slice(0f, 22f);
        var subRect = meta.Slice(23f, 18f);
        if (metaW >= 60f)
        {
            ui.TextFit(cur.Title, titleRect, Txt(ui.Theme.App().Player.PrimaryText, 14f, bold: true));
            if (s.Playing >= 0)
            {
                var sub = new TextBuffer(ui.Context, cur.Artist.Length + cur.Album.Length + 8);
                sub.Append(cur.Artist);
                sub.Append(" · ");
                sub.Append(cur.Album);
                ui.TextFit(sub.Text, subRect, Txt(ui.Theme.App().Player.SecondaryText, 12f));
            }
            else ui.TextFit("选一首歌开始播放", subRect, Txt(ui.Theme.App().Player.SecondaryText, 12f));
        }

        float leftEnd = metaX + (metaW >= 60f
            ? MathF.Min(ui.MeasureText(cur.Title, SpicaKgTheme.ScaleFor(14f), 0f, bold: true), metaW) + 2f
            : metaW);
        if (s.Playing >= 0)
        {
            bool liked = s.IsLiked(s.Playing);
            var likeSt = BarButtons.LikeButton(ref ui, PlayerIdBase + 21,
                OnRow(leftEnd, titleRect.CenterY, UtilSize, UtilSize), liked, _likePopAt);
            if (likeSt.Clicked || likeSt.Activated)
            {
                _store.ToggleLike(s.Playing);
                _likePopAt = ui.Context.Now;
            }
        }

        var modeRect = Around(cx - SideOff, cy, 34f, 34f);
        var modeSt = BarButtons.IconButton(ref ui, PlayerIdBase + 31, modeRect, Kit.ModeIcon(s.Mode), s.Mode != PlayMode.Loop, 22f);
        ui.TooltipFor(PlayerIdBase + 31, ModeLabel(s.Mode), modeRect, modeSt.Hovered,
            OverlayWidgets.TooltipPlacement.Auto);
        if (modeSt.Clicked || modeSt.Activated) CyclePlayMode();
        var prevSt = TransportBtn(ref ui, PlayerIdBase + 22, IconId.Previous, Around(cx - TransportOff, cy, 40f, 40f));
        if (prevSt.Clicked || prevSt.Activated) _store.Prev();
        var nextSt = TransportBtn(ref ui, PlayerIdBase + 23, IconId.Next, Around(cx + TransportOff, cy, 40f, 40f));
        if (nextSt.Clicked || nextSt.Activated) _store.Next();

        var volRect = Around(cx + SideOff, cy, 34f, 34f);
        ui.Anchor("player-volume", volRect);
        var volSt = BarButtons.IconButton(ref ui, PlayerIdBase + 30, volRect,
            s.Volume <= 0.001f ? IconId.VolumeOff : IconId.Volume, IsOverlay(Overlay.Volume), 22f);
        ui.TooltipFor(PlayerIdBase + 30, IsOverlay(Overlay.Volume) ? "收起音量" : "音量", volRect, volSt.Hovered,
            OverlayWidgets.TooltipPlacement.Auto);
        if (Pressed(volSt)) ToggleVolume(ref ui);

        float shown = DisplayPosition(s, PlayerIdBase + 25);
        float progress = cur.Duration > 0f ? Math.Clamp(shown / cur.Duration, 0f, 1f) : 0f;
        var hitSt = DrawHitButton(ref ui, PlayerIdBase + 24, Around(cx, cy, 44f, 44f), progress);
        if (hitSt.Clicked || hitSt.Activated) _store.TogglePlay();

        float sy = bar.Bottom - 13f;
        float pw = Math.Clamp(2f * colHalf - 2f * (TimeGap + TimeW), 60f, GroupHalf * 2f);
        var seekLine = Around(cx, sy, pw, 18f);
        progress = DrawSeek(ref ui, PlayerIdBase + 25, seekLine.X, sy, seekLine.W, progress);
        shown = cur.Duration > 0f ? progress * cur.Duration : s.Position;
        ui.TextTime(shown, seekLine.LeftOf(TimeW, TimeGap), Txt(ui.Theme.App().Player.SecondaryText, 11f, alignX: 1f));
        ui.TextTime(cur.Duration, seekLine.RightOf(TimeW, TimeGap), Txt(ui.Theme.App().Player.SecondaryText, 11f));
    }

    private static (string Label, float Width) MeasureQualityChip(ref Ui ui, string quality)
    {
        string label = QualityTier.Label(quality);
        float width = MathF.Max(48f, ui.MeasureText(label, SpicaKgTheme.ScaleFor(12f)) + 22f);
        return (label, width);
    }

    private WidgetState DrawQualityToggle(ref Ui ui, int id, in Rect r, in Color accent, in Color inkDim,
        in Color inkFaint, float show, float radius)
    {
        bool on = _store.Quality != QualityTier.Standard;
        var st = ui.Action(id, r, focusRadius: radius);
        DrawToggleBox(ref ui, r, st, on, accent, inkDim, inkFaint, show, radius);
        Color ink = on ? accent : Color.Lerp(inkFaint, inkDim, st.HoverT);
        ui.Text(QualityTier.Label(_store.Quality), r, Txt(ink, 12f, bold: true, alignX: 0.5f));
        return st;
    }

    private WidgetState DrawDesktopLyricsToggle(ref Ui ui, int id, in Rect r, in Color accent, in Color inkDim,
        in Color inkFaint, float show, float radius)
    {
        bool on = _store.DesktopLyrics;
        var st = ui.Action(id, r, focusRadius: radius);
        DrawToggleBox(ref ui, r, st, on, accent, inkDim, inkFaint, show, radius);
        Color ink = on ? accent : Color.Lerp(inkFaint, inkDim, st.HoverT);
        if (_store.DesktopLyricsLocked) ui.Icon(IconId.Lock, r.Center(20f, 20f), ink);
        else ui.Text("词", r, Txt(ink, 14f, bold: true, alignX: 0.5f));
        return st;
    }

    private WidgetState DrawVolumeToggle(ref Ui ui, int id, in Rect r, in Color accent, in Color inkDim,
        in Color inkFaint, in Color hoverInk, float show, float radius)
    {
        bool on = IsOverlay(Overlay.Volume);
        var st = ui.Action(id, r, focusRadius: radius);
        if (on)
        {
            float hot = MathF.Max(st.HoverT, st.PressT * 0.7f);
            ui.Box(r, Outline(accent.WithAlpha((0.16f + 0.08f * hot) * show),
                accent.WithAlpha((0.45f + 0.28f * hot) * show), radius));
        }
        else
        {
            float hover = MathF.Max(st.HoverT, st.PressT);
            if (hover > 0.01f) ui.Box(r, Fill(inkDim.MultiplyAlpha(0.14f * hover), radius));
        }
        Color ink = on ? accent : Color.Lerp(inkDim, hoverInk, st.HoverT);
        ui.Icon(_state.Volume <= 0.001f ? IconId.VolumeOff : IconId.Volume, r.Center(22f, 22f), ink);
        return st;
    }

    private void ToggleVolume(ref Ui ui) => ToggleOverlay(Overlay.Volume);

    private void ToggleQuality(ref Ui ui) => ToggleOverlay(Overlay.Quality);


    private void ToggleDesktopLyrics(ref Ui ui)
    {
        if (_overlay is Overlay.Queue or Overlay.Volume or Overlay.Quality) CloseOverlay();
        _store.SetDesktopLyrics(!_store.DesktopLyrics);
    }

    private void ToggleQueue(ref Ui ui) => ToggleOverlay(Overlay.Queue);

    private void StartCreatePlaylist(ref Ui ui, int track = -1)
    {
        if (!_store.IsSignedIn) return;
        _deletePlaylistTarget = null;
        OpenOverlay(Overlay.PlaylistDialog);
        _playlistName = "";
        _playlistDialogTrack = track;
        _focusPlaylistName = true;
    }

    private void StartDeletePlaylist(ref Ui ui, Playlist playlist)
    {
        OpenOverlay(Overlay.DeleteDialog);
        _deletePlaylistTarget = playlist;
    }

    private void CleanupPlaylistDialog()
    {
        _playlistName = "";
        _playlistDialogTrack = -1;
    }

    private void ClosePlaylistDialog(ref Ui ui)
    {
        if (_overlay == Overlay.PlaylistDialog) CloseOverlay();
        else CleanupPlaylistDialog();
    }

    private void CloseDeletePlaylistDialog()
    {
        if (_overlay == Overlay.DeleteDialog) CloseOverlay();
    }

    private void SubmitCreatePlaylist(ref Ui ui)
    {
        string name = _playlistName.Trim();
        if (name.Length == 0)
        {
            ui.Notice("请输入歌单名称");
            return;
        }
        int track = _playlistDialogTrack;
        ClosePlaylistDialog(ref ui);
        _store.CreatePlaylist(name, track);
    }

    private void DrawPlaylistDialog(ref Ui ui, in Rect card)
    {
        var tok = ui.Theme.ResolvedTokens;
        var input = ui.Context.Input;
        bool composing = !input.Preedit.IsEmpty;
        Rect body = card.Deflate(18f, 18f);
        var title = body.Take(body.W, 24f);
        ui.Text("新建歌单", title, Txt(tok.BodyStrong.Color, 15f, bold: true));
        var field = body.Slice(36f, 38f);
        if (_focusPlaylistName)
        {
            ui.Context.FocusedId = WidgetId.Hash("playlist-name");
            _focusPlaylistName = false;
        }
        bool enter = ui.Context.FocusedId == WidgetId.Hash("playlist-name")
            && input.EnterPressed && !composing;
        ui.Input("playlist-name", ref _playlistName, field, "请输入歌单名称", enabled: true);

        float btnY = card.Bottom - 18f - 36f;
        const float CreateW = 96f, CancelW = 84f;
        var createRect = new Rect(card.Right - 18f - CreateW, btnY, CreateW, 36f);
        var cancelRect = new Rect(createRect.X - 8f - CancelW, btnY, CancelW, 36f);

        var cancelSt = ui.Action(PlaylistDialogIdBase + 3, cancelRect, focusRadius: 18f);
        ui.Box(cancelRect, Outline(Color.Lerp(tok.Surface.Alt, tok.Surface.Active, cancelSt.HoverT), tok.Chip.Border, 18f));
        ui.Text("取消", cancelRect, Txt(tok.Table.RowText, 13f, bold: true, alignX: 0.5f));
        if (cancelSt.Clicked || cancelSt.Activated)
        {
            ClosePlaylistDialog(ref ui);
            return;
        }

        var okSt = ui.Action(PlaylistDialogIdBase + 4, createRect, focusRadius: 18f);
        ui.Box(createRect, Grad(tok.Accent.Primary, tok.Accent.GradientTo, 18f));
        ui.Text("创建", createRect, Txt(tok.Accent.OnPrimary, 13f, bold: true, alignX: 0.5f));
        if (okSt.Clicked || okSt.Activated || enter) SubmitCreatePlaylist(ref ui);
    }

    private void DrawDeletePlaylistDialog(ref Ui ui, in Rect card)
    {
        if (_deletePlaylistTarget is not { } target) return;
        var tok = ui.Theme.ResolvedTokens;
        Rect body = card.Deflate(18f, 18f);
        ui.Text("删除歌单", body.Take(body.W, 24f), Txt(tok.BodyStrong.Color, 15f, bold: true));
        ui.TextFit($"确定删除「{target.Name}」吗？删除后无法恢复，歌单里的歌曲不会从账号中删除。",
            body.Slice(38f, 48f), Txt(tok.Table.SecondaryText, 12f));

        float btnY = card.Bottom - 18f - 36f;
        const float DeleteW = 92f, CancelW = 84f;
        var deleteRect = new Rect(card.Right - 18f - DeleteW, btnY, DeleteW, 36f);
        var cancelRect = new Rect(deleteRect.X - 8f - CancelW, btnY, CancelW, 36f);

        var cancelSt = ui.Action(DeleteDialogIdBase + 1, cancelRect, focusRadius: 18f);
        ui.Box(cancelRect, Outline(Color.Lerp(tok.Surface.Alt, tok.Surface.Active, cancelSt.HoverT), tok.Chip.Border, 18f));
        ui.Text("取消", cancelRect, Txt(tok.Table.RowText, 13f, bold: true, alignX: 0.5f));
        if (cancelSt.Clicked || cancelSt.Activated)
        {
            CloseDeletePlaylistDialog();
            return;
        }

        var deleteSt = ui.Action(DeleteDialogIdBase + 2, deleteRect, focusRadius: 18f);
        var danger = ui.Theme.Palette.Danger;
        ui.Box(deleteRect, Fill(Color.Lerp(danger.WithAlpha(0.82f), danger, deleteSt.HoverT), 18f));
        ui.Text("删除", deleteRect, Txt(tok.Accent.OnPrimary, 13f, bold: true, alignX: 0.5f));
        if (deleteSt.Clicked || deleteSt.Activated)
        {
            var target2 = _deletePlaylistTarget;
            CloseDeletePlaylistDialog();
            _playlistManage = false;
            _batchSelected.Clear();
            if (target2 is not null) _store.DeletePlaylist(target2);
        }
    }


    private PopoverResult DrawSongMenu(ref Ui ui, float w, float h)
    {
        var s = _state;
        bool songMenuOpen = IsOverlay(Overlay.SongMenu);
        if (songMenuOpen && (uint)_songMenuTrack >= (uint)s.SongCount)
        {
            CloseOverlay();
            songMenuOpen = false;
        }
        var input = ui.Context.Input;
        if (songMenuOpen && (input.WheelNotches != 0f || input.WheelPixelsY != 0f))
        {
            CloseOverlay();
            songMenuOpen = false;
        }

        var tok = ui.Theme.ResolvedTokens;
        var danger = ui.Theme.Palette.Danger;
        bool signedIn = _store.IsSignedIn;
        int playlistCount = Math.Min(signedIn ? s.Mine.Length : 0, 8);
        int n = 0;
        _songMenuEntries[n++] = new MenuEntry("添加到播放队列", _songMenuAddQueueAction, icon: IconId.Queue);
        _songMenuEntries[n++] = new MenuEntry("下一首播放", _songMenuPlayNextAction, icon: IconId.PlayCircle);
        if (signedIn)
        {
            _songMenuEntries[n++] = new MenuEntry("", separator: true);
            _songMenuEntries[n++] = new MenuEntry("添加到新歌单", _songMenuAddNewAction, icon: IconId.Add, framedIcon: true);
            _songMenuEntries[n++] = new MenuEntry("", separator: true);
            if (playlistCount == 0)
            {
                _songMenuEntries[n++] = new MenuEntry("还没有歌单，先新建一个",
                    action: null, enabled: false, textColor: tok.Nav.SectionText);
            }
            else
            {
                for (int i = 0; i < playlistCount; i++)
                {
                    var target = s.Mine[i];
                    _songMenuTargets[i] = target;
                    _songMenuEntries[n++] = new MenuEntry(Kit.SingleLine(target.Name), _songMenuPlaylistActions[i]);
                }
            }
        }
        if (_songMenuPlaylist is not null)
        {
            _songMenuEntries[n++] = new MenuEntry("", separator: true);
            _songMenuEntries[n++] = new MenuEntry(_songMenuRemoveLabel, _songMenuRemoveAction,
                icon: IconId.Trash, textColor: danger, iconColor: danger);
        }

        var options = PopupMenuOptions.Default with
        {
            Width = 236f,
            RowHeight = 36f,
            PaddingY = 8f,
            SidePadding = 6f,
            SeparatorHeight = 9f,
            IconSize = 18f,
            IconInset = 14f,
            TextInset = 44f,
            TextRightPad = 12f,
            Radius = 14f,
            HoverRadius = 8f,
            Side = PopoverSide.Auto,
            Align = PopoverAlign.Center,
            Offset = 4f,
            Margin = 8f,
            Slide = 6f,
            EnterSeconds = 0.14f,
            ExitSeconds = 0.10f,
        };
        PopoverResult result;
        using (ui.Variant(SpicaKgTheme.V.SongMenu))
            result = ui.PopupMenu(SongMenuIdBase + 997, ref songMenuOpen, _songMenuAnchor,
                _songMenuEntries.AsMemory(0, n), options);
        if (IsOverlay(Overlay.SongMenu) && !songMenuOpen) CloseOverlay();

        switch (_songMenuCommand)
        {
            case SongMenuCommand.AddToQueue:
                _store.AddToQueue(_songMenuTrack);
                break;
            case SongMenuCommand.PlayNext:
                _store.PlayNext(_songMenuTrack);
                break;
            case SongMenuCommand.AddNewPlaylist:
                StartCreatePlaylist(ref ui, _songMenuTrack);
                break;
            case SongMenuCommand.AddToPlaylist:
                if ((uint)_songMenuCommandIndex < (uint)_songMenuTargets.Length
                    && _songMenuTargets[_songMenuCommandIndex] is { } target)
                    _store.AddToPlaylist(_songMenuTrack, target);
                break;
            case SongMenuCommand.RemoveFromPlaylist:
                if (_songMenuPlaylist is { } removeFrom)
                    _store.RemoveFromPlaylist(_songMenuTrack, removeFrom);
                break;
        }
        _songMenuCommand = SongMenuCommand.None;
        return result;
    }


    private PopoverResult DrawVolumePopover(ref Ui ui, bool beside)
    {
        _volumeBeside = beside;
        Rect anchor = ui.RectOf(beside ? "detail-volume" : "player-volume");
        var options = PopoverOptions.Default with
        {
            Width = 236f,
            Height = 56f,
            Side = beside ? PopoverSide.Right : PopoverSide.Auto,
            Align = beside ? PopoverAlign.Center : PopoverAlign.End,
            Offset = beside ? 10f : 12f,
            Margin = 12f,
            Slide = 10f,
            Glass = SpicaKgTheme.PopoverGlass(ui.Theme.ResolvedTokens),
            Modal = false,
            ExemptAnchor = true,
            EnterSeconds = 0.18f,
            ExitSeconds = 0.14f,
        };
        bool open = IsOverlay(Overlay.Volume);
        var result = ui.Popover(PlayerIdBase + 60, ref open, anchor, options, _volumePopoverContent);
        if (IsOverlay(Overlay.Volume) && !open) CloseOverlay();
        return result;
    }

    private void DrawVolumePopoverContent(ref Ui ui, in Rect pop)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;

        var icon = OnRow(pop.X + 16f, pop.CenterY, 20f, 20f);
        ui.Icon(s.Volume <= 0.001f ? IconId.VolumeOff : IconId.Volume, icon, tok.Nav.NormalIcon);
        DrawVolume(ref ui, PlayerIdBase + 29, icon.Right + 14f, pop.CenterY, 116f);
        ui.TextPercent(s.Volume, RightPart(pop, 54f).Inset(0f, 0f, 16f, 0f), Txt(tok.Table.SecondaryText, 12f, alignX: 1f));
    }


    private PopoverResult DrawQueuePanel(ref Ui ui, float w, float h)
    {
        var s = _state;
        const float PanelWMax = 388f, Pad = 14f, HeaderH = 26f, CurrentH = 58f, SectionH = 22f, RowH = 54f;
        Rect bar = ui.RectOf("player-bar");
        float panelW = MathF.Min(PanelWMax, MathF.Max(280f, w - 24f));
        float maxH = MathF.Max(220f, bar.Y - 18f);
        float fixedH = Pad + HeaderH + 10f + CurrentH + 10f + SectionH + Pad;
        int manualCount = s.ManualQueueCount;
        int sections = (manualCount > 0 ? 1 : 0) + (s.ContextQueueCount > 0 ? 1 : 0);
        int contextRows = _queueContextExpanded ? s.ContextQueueCount : 0;
        int rows = Math.Clamp(manualCount + contextRows + sections, 1, 9);
        float listH = MathF.Min(rows * RowH, MathF.Max(RowH, maxH - fixedH));
        float panelH = MathF.Min(maxH, fixedH + listH);
        var queueBtn = ui.RectOf("player-queue");
        var queueAnchor = new Rect(queueBtn.X, bar.Y, MathF.Max(0f, bar.Right - 12f - queueBtn.X), bar.H);
        var options = PopoverOptions.Default with
        {
            Width = panelW,
            Height = panelH,
            Side = PopoverSide.Above,
            Align = PopoverAlign.End,
            Offset = 10f,
            Margin = 12f,
            Slide = 8f,
            Glass = SpicaKgTheme.PopoverGlass(ui.Theme.ResolvedTokens),
            Modal = false,
            ExemptAnchor = true,
            EnterSeconds = 0.16f,
            ExitSeconds = 0.14f,
        };
        bool open = IsOverlay(Overlay.Queue);
        var result = ui.Popover(QueueIdBase + 900, ref open, queueAnchor, options, _queuePopoverContent);
        if (IsOverlay(Overlay.Queue) && !open) CloseOverlay();
        return result;
    }

    private void DrawQueuePopoverContent(ref Ui ui, in Rect pop)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        const float Pad = 14f, HeaderH = 26f, CurrentH = 58f, SectionH = 22f;

        using (ui.Clip(pop))
        {
            float cx = pop.X + Pad, cw = pop.W - Pad * 2f;
            float top = pop.Y + Pad;
            var header = new Rect(cx, top, cw, HeaderH);
            ui.Text("播放队列", new Rect(cx, top, cw - 66f, HeaderH),
                Txt(tok.BodyStrong.Color, 16f, bold: true));

            bool canClear = s.QueueCount > 0;
            var clear = new Rect(header.Right - 62f, top + 2f, 62f, 24f);
            var clearSt = ui.Action(QueueIdBase + 10, clear, focusRadius: 12f);
            if (canClear && clearSt.HoverT > 0.01f)
                ui.Box(clear, Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, clearSt.HoverT), 12f));
            ui.Text("清空", clear, Txt(canClear
                ? Color.Lerp(tok.Nav.NormalText, tok.Nav.SelectedText, clearSt.HoverT)
                : tok.Nav.SectionText.WithAlpha(0.45f), 12f, bold: canClear, alignX: 0.5f));
            if (canClear && (clearSt.Clicked || clearSt.Activated)) _store.ClearQueue();

            float cardY = top + HeaderH + 10f;
            var currentCard = new Rect(cx, cardY, cw, CurrentH);
            ui.Box(currentCard, Outline(tok.Surface.Alt, tok.Chip.Border, 12f));
            if (s.Playing >= 0)
            {
                var song = s.Current;
                var cover = new Rect(currentCard.X + 10f, currentCard.Y + 9f, 40f, 40f);
                if (_ctx.Cover(song.Cover, CoverRole.Thumb) is { } img) ui.Image(img, cover);
                else ui.Box(cover, Fill(tok.Surface.Active, 8f));
                float textX = cover.Right + 10f;
                float durW = 40f;
                float textW = MathF.Max(40f, currentCard.Right - 10f - durW - 8f - textX);
                ui.Text("正在播放", new Rect(textX, currentCard.Y + 6f, textW, 14f),
                    Txt(tok.Nav.ActiveIndicator, 10f, bold: true));
                ui.TextFit(song.Title, new Rect(textX, currentCard.Y + 21f, textW, 18f),
                    Txt(ui.Theme.App().Player.PrimaryText, 13f, bold: true));
                ui.TextFit(song.Artist, new Rect(textX, currentCard.Y + 38f, textW, 15f),
                    Txt(ui.Theme.App().Player.SecondaryText, 11f));
                ui.TextTime(song.Duration, new Rect(currentCard.Right - 10f - durW, currentCard.Y + 22f, durW, 18f),
                    Txt(tok.Table.SecondaryText, 11f, alignX: 1f));
            }
            else ui.Text("还没有正在播放的歌曲", currentCard, Txt(tok.Nav.SectionText, 12f, alignX: 0.5f));

            float secY = cardY + CurrentH + 10f;
            var sec = new Rect(cx, secY, cw, SectionH);
            ui.Text("接下来", sec, Txt(tok.Nav.SectionText, 11f, bold: true));

            float listY = secY + SectionH;
            var listRect = new Rect(cx, listY, cw, MathF.Max(0f, pop.Bottom - Pad - listY));
            if (listRect.H >= 20f)
            {
                using (ui.Column(listRect, gap: 0f))
                using (ui.ScrollView("queue-list", listRect.H, _queueListContent)) { }
            }
        }
    }

    private void DrawQueueListContent(ref Ui ui)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        if (s.QueueCount == 0)
        {
            var empty = ui.Line(64f);
            ui.Text("还没有下一首，点歌曲旁的 + 添加", empty,
                Txt(tok.Nav.SectionText, 12f, alignX: 0.5f));
            return;
        }

        int manualCount = s.ManualQueueCount;
        int contextCount = s.ContextQueueCount;
        int playAt = -1, removeAt = -1, moveFrom = -1, moveTo = -1;
        bool clearManual = false;
        const float GroupHeaderH = 24f;
        if (manualCount > 0)
        {
            var head = ui.Line(GroupHeaderH);
            if (ui.IsVisible(head))
            {
                ui.Text("手动待播", new Rect(head.X + 4f, head.Y, 120f, head.H),
                    Txt(tok.Nav.SectionText, 11f, bold: true));
                var manualMeta = new TextBuffer(ui.Context, 32);
                manualMeta.Append(manualCount);
                manualMeta.Append("/");
                manualMeta.Append(PlayerState.MaxManualQueue);
                manualMeta.Append(" 首");
                if (manualCount >= PlayerState.MaxManualQueue) manualMeta.Append(" · 已满");
                ui.Text(manualMeta.Text,
                    new Rect(head.X + 66f, head.Y, MathF.Max(80f, head.W - 66f - 70f), head.H),
                    Txt(tok.Nav.SectionText, 10.5f));
                var clearRect = new Rect(head.Right - 64f, head.Y, 64f, head.H);
                var clearSt = ui.Action(Interaction.Mix(QueueIdBase + 104, 0), clearRect, focusRadius: 8f,
                    focusable: false, drawFocusRing: false);
                ui.Text("清空手动", clearRect,
                    Txt(Color.Lerp(tok.Nav.SectionText, tok.Nav.SelectedText, clearSt.HoverT), 11f, alignX: 1f));
                if (clearSt.Clicked || clearSt.Activated) clearManual = true;
            }
            for (int i = 0; i < manualCount; i++)
                DrawQueueRow(ref ui, s, i, i > 0, i + 1 < manualCount, ref playAt, ref removeAt, ref moveFrom, ref moveTo);
        }

        if (contextCount > 0)
        {
            var head = ui.Line(34f);
            bool expanded = _queueContextExpanded;
            if (ui.IsVisible(head))
            {
                var st = ui.Action(Interaction.Mix(QueueIdBase + 105, 0), head, focusRadius: 10f,
                    focusable: false, drawFocusRing: false);
                if (st.HoverT > 0.01f)
                    ui.Box(head.Inset(0f, 2f, 0f, 2f),
                        Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, st.HoverT), 8f));
                string sourceLabel = s.ContextLabel.Length > 0 ? s.ContextLabel : "当前列表";
                var contextTitle = new TextBuffer(ui.Context, sourceLabel.Length + 32);
                contextTitle.Append("播放来源：");
                contextTitle.Append(sourceLabel);
                contextTitle.Append(" · 剩余 ");
                contextTitle.Append(contextCount);
                contextTitle.Append(" 首");
                ui.TextFit(contextTitle.Text,
                    new Rect(head.X + 4f, head.Y, MathF.Max(40f, head.W - 28f), head.H),
                    Txt(tok.Nav.SectionText, 11f, bold: true));
                ui.Icon(expanded ? IconId.ChevronUp : IconId.ChevronDown,
                    new Rect(head.Right - 20f, head.CenterY - 8f, 16f, 16f), tok.Nav.SectionText);
                if (st.Clicked || st.Activated)
                {
                    _queueContextExpanded = !_queueContextExpanded;
                    expanded = _queueContextExpanded;
                }
            }
            if (expanded)
            {
                for (int i = 0; i < contextCount; i++)
                {
                    int index = manualCount + i;
                    DrawQueueRow(ref ui, s, index, i > 0, i + 1 < contextCount,
                        ref playAt, ref removeAt, ref moveFrom, ref moveTo);
                }
            }
        }

        if (clearManual) _store.ClearManualQueue();
        else if (removeAt >= 0) _store.RemoveQueueAt(removeAt);
        else if (moveFrom >= 0) _store.MoveQueue(moveFrom, moveTo);
        else if (playAt >= 0) _store.PlayQueueAt(playAt);
    }

    private void DrawQueueRow(ref Ui ui, PlayerState s, int index, bool canUp, bool canDown,
        ref int playAt, ref int removeAt, ref int moveFrom, ref int moveTo)
    {
        var tok = ui.Theme.ResolvedTokens;
        var row = ui.Line(54f);
        int track = s.QueueAt(index);
        if ((uint)track >= (uint)s.SongCount) return;
        if (!ui.IsVisible(row)) return;
        var song = s[track];
        int rowId = Interaction.Mix(QueueIdBase + 100, index);
        var st = ui.Action(rowId, row, focusRadius: 10f, focusable: false, drawFocusRing: false);
        using var rowPriority = ui.PriorityOver(rowId);
        if (st.HoverT > 0.01f)
            ui.Box(row.Inset(0f, 1f, 0f, 1f),
                Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, st.HoverT), 10f));
        if (st.Clicked || st.Activated) playAt = index;

        var cover = new Rect(row.X + 4f, row.Y + 8f, 38f, 38f);
        if (_ctx.Cover(song.Cover, CoverRole.Thumb) is { } img) ui.Image(img, cover);
        else ui.Box(cover, Fill(tok.Surface.Active, 8f));

        const float Btn = 26f;
        float removeX = row.Right - 4f - Btn;
        float downX = removeX - 2f - Btn;
        float upX = downX - 2f - Btn;
        const float DurW = 36f;
        float durX = upX - 4f - DurW;
        float textX = cover.Right + 10f;
        float textW = MathF.Max(30f, durX - 6f - textX);
        ui.TextFit(song.Title, new Rect(textX, row.Y + 6f, textW, 18f),
            Txt(tok.Table.RowText, 12f));
        ui.TextFit(song.Artist, new Rect(textX, row.Y + 26f, textW, 16f),
            Txt(tok.Table.SecondaryText, 11f));
        ui.TextTime(song.Duration, new Rect(durX, row.Y + 18f, DurW, 18f),
            Txt(tok.Table.SecondaryText, 11f, alignX: 1f));

        float by = row.CenterY - Btn * 0.5f;
        var upRect = new Rect(upX, by, Btn, Btn);
        var upSt = ui.Action(Interaction.Mix(QueueIdBase + 101, index), upRect, focusRadius: 8f,
            focusable: false, drawFocusRing: false);
        if (canUp && upSt.HoverT > 0.01f)
            ui.Box(upRect, Fill(Color.Lerp(Color.Transparent, tok.Surface.Active, upSt.HoverT), 8f));
        ui.Icon(IconId.ChevronUp, upRect.Center(14f, 14f),
            canUp ? tok.Nav.NormalIcon : tok.Nav.SectionText.WithAlpha(0.35f));
        if (canUp && (upSt.Clicked || upSt.Activated)) { moveFrom = index; moveTo = index - 1; }

        var downRect = new Rect(downX, by, Btn, Btn);
        var downSt = ui.Action(Interaction.Mix(QueueIdBase + 102, index), downRect, focusRadius: 8f,
            focusable: false, drawFocusRing: false);
        if (canDown && downSt.HoverT > 0.01f)
            ui.Box(downRect, Fill(Color.Lerp(Color.Transparent, tok.Surface.Active, downSt.HoverT), 8f));
        ui.Icon(IconId.ChevronDown, downRect.Center(14f, 14f),
            canDown ? tok.Nav.NormalIcon : tok.Nav.SectionText.WithAlpha(0.35f));
        if (canDown && (downSt.Clicked || downSt.Activated)) { moveFrom = index; moveTo = index + 1; }

        var removeRect = new Rect(removeX, by, Btn, Btn);
        var removeSt = ui.Action(Interaction.Mix(QueueIdBase + 103, index), removeRect, focusRadius: 8f,
            focusable: false, drawFocusRing: false);
        if (removeSt.HoverT > 0.01f)
            ui.Box(removeRect, Fill(Color.Lerp(Color.Transparent, tok.Surface.Active, removeSt.HoverT), 8f));
        ui.Icon(IconId.Close, removeRect.Center(12f, 12f),
            Color.Lerp(tok.Nav.NormalIcon, tok.Nav.SelectedText, removeSt.HoverT));
        if (removeSt.Clicked || removeSt.Activated) removeAt = index;
    }

    private PopoverResult DrawQualityPopover(ref Ui ui, float w, bool detail)
    {
        const float RowH = 30f, PadY = 5f, HintH = 26f;
        Rect anchor = ui.RectOf(detail ? "detail-quality" : "player-quality");
        float popW = MathF.Max(136f, anchor.W);
        float popH = RowH * QualityTier.Ordered.Length + PadY * 2f + (_store.IsSignedIn ? 0f : HintH);
        var options = PopoverOptions.Default with
        {
            Width = popW,
            Height = popH,
            Side = PopoverSide.Auto,
            Align = PopoverAlign.End,
            Offset = 8f,
            Margin = 12f,
            Slide = 8f,
            Glass = SpicaKgTheme.PopoverGlass(ui.Theme.ResolvedTokens),
            Modal = false,
            ExemptAnchor = true,
            EnterSeconds = 0.18f,
            ExitSeconds = 0.14f,
        };
        bool open = IsOverlay(Overlay.Quality);
        var result = ui.Popover(DetailIdBase + 45, ref open, anchor, options, _qualityPopoverContent);
        if (IsOverlay(Overlay.Quality) && !open) CloseOverlay();
        return result;
    }

    private void DrawQualityPopoverContent(ref Ui ui, in Rect pop)
    {
        var tok = ui.Theme.ResolvedTokens;
        bool signedIn = _store.IsSignedIn;
        string active = _store.Quality;
        const float RowH = 30f, PadY = 5f, HintH = 26f;
        for (int i = 0; i < QualityTier.Ordered.Length; i++)
        {
            string tier = QualityTier.Ordered[i];
            bool locked = !signedIn && tier != QualityTier.Standard;
            bool on = tier == active;
            var row = new Rect(pop.X + 5f, pop.Y + PadY + i * RowH, pop.W - 10f, RowH);
            var st = ui.Action(DetailIdBase + 40 + i, row, focusRadius: 8f, drawFocusRing: false);
            float hover = locked ? 0f : MathF.Max(st.HoverT, on ? 1f : 0f);
            if (hover > 0.01f)
                ui.Box(row, Fill(Color.Lerp(Color.Transparent, tok.Nav.HoverBackground, hover), 8f));
            Color ink = locked
                ? tok.Nav.SectionText.MultiplyAlpha(0.65f)
                : on ? tok.Nav.SelectedText : tok.Nav.SectionText;
            ui.Text(QualityTier.Label(tier), row.Inset(12f, 0f, 26f, 0f),
                Txt(ink, 12f, bold: on));
            if (on)
                ui.Icon(IconId.Check, RightPart(row, 24f).Inset(0f, 7f, 9f, 7f), tok.Nav.ActiveIndicator);
            else if (locked)
                ui.Icon(IconId.Lock, RightPart(row, 24f).Inset(4f, 7f, 9f, 7f),
                    tok.Nav.SectionText.MultiplyAlpha(0.55f));
            if (st.Clicked || st.Activated)
            {
                _store.SetQuality(tier);
                if (IsOverlay(Overlay.Quality)) CloseOverlay();
            }
        }
        if (!signedIn)
        {
            var hint = new Rect(pop.X + 5f, pop.Y + PadY + RowH * QualityTier.Ordered.Length, pop.W - 10f, HintH);
            ui.Fill(new Rect(hint.X + 8f, hint.Y, hint.W - 16f, 1f), tok.Nav.SectionText.MultiplyAlpha(0.25f));
            ui.Text("登录后可切换高音质", new Rect(hint.X, hint.Y + 2f, hint.W, hint.H - 2f),
                Txt(tok.Nav.SectionText, 11f, alignX: 0.5f));
        }
    }




    private WidgetState TransportBtn(ref Ui ui, int id, IconId icon, in Rect r, Color? color = null, Color? hover = null)
    {
        var tok = ui.Theme.ResolvedTokens;
        float radius = r.H * 0.5f;
        var normal = Fill(Color.Transparent, radius);
        var active = Fill(hover ?? tok.Nav.HoverBackground, radius);
        var style = new ButtonStyle { Body = Look.Of(normal, hover: active, pressed: active) };
        return ui.IconButton(id, icon, r, style, 22f, color ?? ui.Theme.App().Player.PrimaryText);
    }



    private WidgetState DrawHitButton(ref Ui ui, int id, in Rect r, float progress, Color? accent = null, Color? onAccent = null)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        float cx = r.CenterX, cy = r.CenterY, radius = r.W * 0.5f;
        var st = ui.Action(id, r, focusRadius: radius);
        Color ring = accent ?? tok.Nav.ActiveIndicator;
        Color glyph = onAccent ?? tok.Accent.OnPrimary;

        float ringR = radius - 1.25f;
        ui.StrokeCircle(cx, cy, ringR, 2.5f, accent is { } a0 ? a0.WithAlpha(0.22f) : ui.Theme.App().Player.ProgressTrack);
        if (progress > 0.002f)
            ui.StrokeArc(cx, cy, ringR, -MathF.PI * 0.5f, -MathF.PI * 0.5f + MathF.Tau * progress, 2.5f, ring);

        if (st.HoverT > 0.01f)
            ui.StrokeCircle(cx, cy, radius * (1.75f - 0.75f * st.HoverT), 2f, ring.WithAlpha(0.75f * st.HoverT));

        float inset = r.W >= 56f ? 9f : 7f;
        float coreR = (radius - inset) * (1f + 0.06f * st.HoverT - 0.12f * st.PressT);

        var core = r.Center(coreR * 2f, coreR * 2f);
        if (accent is { } fill) ui.Box(core, Fill(fill, coreR));
        else ui.Box(core, Grad(tok.Accent.Primary, tok.Accent.GradientTo, coreR));
        if (s.Loading) DrawSpinner(ref ui, cx, cy, coreR * 0.5f, glyph);
        else
        {

            float icon = coreR * 1.34f;
            ui.Icon(s.IsPlaying ? IconId.Pause : IconId.Play,
                core.Center(icon, icon), glyph);
        }
        return st;
    }


    private float DisplayPosition(PlayerState s, int seekId)
        => _seekDrags.TryGetValue(seekId, out var drag) && drag.Active && drag.Duration > 0f
            ? drag.Progress * drag.Duration
            : s.Position;

    public void OnHidden()
    {
        CommitAllScrubs();
        _detailMouseX = -1f;
        _detailMouseY = -1f;
        _traceLastY = -1f;
    }

    private WidgetState SeekDrag(ref Ui ui, int id, float x, float y, float w, ref float progress, float hitH = 22f)
    {
        var s = _state;
        float duration = s.Current.Duration;
        var drag = SeekState(id);
        if (drag.Active)
        {
            drag.OwnerSeen = true;
            progress = drag.Progress;
        }
        else
            progress = duration > 0f ? Math.Clamp(s.Position / duration, 0f, 1f) : 0f;

        var hit = OnRow(x, y, w, hitH);
        float step = duration > 0f ? 5f / duration : 0.01f;
        var st = ui.SliderInput(id, ref progress, hit, focusable: true, step: step);
        if (st.Held)
        {
            drag.Active = true;
            drag.Progress = progress;
            drag.Duration = duration;
            drag.Track = s.Playing;
            drag.OwnerSeen = true;
        }
        else if (drag.Active)
        {
            drag.Commit(_store, s);
        }
        else if (st.Focused && (ui.Context.Input.LeftPressedKey || ui.Context.Input.RightPressedKey))
        {
            if (duration > 0f) _store.Seek(progress * duration);
        }
        if (st.Focused) Interaction.DrawFocusRing(ui.Context, ref ui, hit, 8f);
        return st;
    }


    private float DrawSeek(ref Ui ui, int id, float x, float y, float w, float progress)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        var input = ui.Context.Input;

        var st = SeekDrag(ref ui, id, x, y, w, ref progress, 16f);

        float t = MathF.Max(st.HoverT, st.PressT);
        float trackH = 3f + 3f * t;

        var track = OnRow(x, y, w, trackH);
        ui.Box(track, Fill(ui.Theme.App().Player.ProgressTrack, trackH * 0.5f));
        if (progress > 0.001f)
            ui.Box(track.Take(MathF.Max(trackH, w * progress), trackH),
                Grad(tok.Accent.Primary, tok.Accent.GradientTo, trackH * 0.5f));
        if (t > 0.01f)
        {

            Color tick = tok.Line.Tick.MultiplyAlpha(t);
            for (int i = 1; i < 40; i++)
                ui.FillCircle(x + w * i / 40f, y, 1f, tick);
        }


        float kx = x + w * progress;
        float kr = 3.5f + 1.5f * st.HoverT + 2f * st.PressT;
        if (st.PressT > 0.01f) ui.FillCircle(kx, y, kr + 8f, tok.Nav.ActiveIndicator.WithAlpha(0.22f * st.PressT));
        ui.FillCircle(kx, y, kr + 2f * t, tok.Nav.ActiveIndicator);
        ui.FillCircle(kx, y, (kr - 1f) * t, ui.Theme.App().Player.Thumb);

        if (t > 0.01f)
        {
            float hx = st.Held ? kx : Math.Clamp(input.MouseX, x, x + w);
            float hp = st.Held ? progress : (hx - x) / w;
            const float TipW = 48f;
            var tip = new Rect(Math.Clamp(hx - TipW * 0.5f, x - 8f, x + w - TipW + 8f), y - 34f, TipW, 20f);
            ui.Box(tip, Fill(tok.Table.RowText, 8f));
            ui.TextTime(hp * s.Current.Duration, tip, Txt(ui.Theme.Palette.Background, 11f, alignX: 0.5f));
        }
        return progress;
    }


    private float DrawDetailSeek(ref Ui ui, int id, float x, float y, float w, float progress, in Color accent, in Color ink)
    {
        var st = SeekDrag(ref ui, id, x, y, w, ref progress);
        float t = MathF.Max(st.HoverT, st.PressT);
        float trackH = 3f + 2f * t;
        var track = OnRow(x, y, w, trackH);
        ui.Box(track, Fill(ink.WithAlpha(0.16f), trackH * 0.5f));
        if (progress > 0.001f)
            ui.Box(track.Take(MathF.Max(trackH, w * progress), trackH), Fill(accent, trackH * 0.5f));
        ui.FillCircle(x + w * progress, y, 4f + 3f * t, accent);
        return progress;
    }

    private void DrawVolume(ref Ui ui, int id, float x, float y, float w)
    {
        var s = _state;
        var tok = ui.Theme.ResolvedTokens;
        var hit = OnRow(x, y, w, 22f);
        float volume = s.Volume;
        var st = ui.SliderInput(id, ref volume, hit, focusable: false, step: 0f);
        if (st.Held) _store.SetVolume(volume);

        float t = MathF.Max(st.HoverT, st.PressT);
        float trackH = 4f + 2f * t;
        var track = OnRow(x, y, w, trackH);
        ui.Box(track, Fill(ui.Theme.App().Player.ProgressTrack, trackH * 0.5f));
        if (volume > 0.001f)
            ui.Box(track.Take(MathF.Max(trackH, w * volume), trackH),
                Grad(tok.Accent.Primary, tok.Accent.GradientTo, trackH * 0.5f));
        if (t > 0.01f)
        {
            float kr = 6f + 2f * st.PressT;
            ui.FillCircle(x + w * volume, y, kr + 3f, tok.Nav.ActiveIndicator);
            ui.FillCircle(x + w * volume, y, kr, ui.Theme.App().Player.Thumb);
        }
    }






    private readonly record struct DetailPalette(Color Ink, Color InkDim, Color InkFaint, Color Control,
        Color OnControl, float VinylX, float VinylY, float VinylR, Rect Halo);

    private DetailPalette PrepareDetailBackdrop(ref Ui ui, in Rect page, Song cur)
    {
        float w = page.W, h = page.H, y0 = page.Y;
        var tok = ui.Theme.ResolvedTokens;
        var media = ui.Theme.App().Media;
        _detailMedia = media;
        var palette = _assets.Palette(cur.Cover);
        Color top = BoostChroma(palette?.Top ?? tok.Accent.Primary, 1.55f);
        Color bottom = BoostChroma(palette?.Bottom ?? tok.Accent.GradientTo, 1.4f);
        bool darkKey = Chroma(bottom) > Chroma(top) * 1.15f;
        Color vivid = darkKey ? bottom : top;
        Color second = darkKey ? top : bottom;

        Color bgFrom = Color.Lerp(vivid, media.DetailPrimaryTarget, media.DetailPrimaryMix);
        Color bgTo = Color.Lerp(Color.Lerp(vivid, second, media.DetailSecondaryMix),
            media.DetailSecondaryTarget, media.DetailSecondaryTargetMix);
        Color ink = media.DetailInk;
        Color inkDim = media.DetailInkDim;
        Color inkFaint = media.DetailInkFaint;

        _detailA = ui.AnimColor(AnimIdBase + 230, bgFrom, 0.22f);
        _detailB = ui.AnimColor(AnimIdBase + 231, bgTo, 0.22f);
        _detailVivid = ui.AnimColor(AnimIdBase + 232, vivid, 0.22f);
        vivid = _detailVivid;
        Color control = ControlAccent(vivid, media.VinylControlMin, media.VinylControlMax);
        Color onControl = Luminance(control) > 0.42f ? media.ControlInkDark : media.ControlInkLight;

        ui.GradientRect(page, Gradient.Diagonal(_detailA, _detailB));
        ui.Glow(new Rect(-w * 0.25f, y0 + h * 0.35f, w * 1.0f, h * 1.0f),
            Color.Lerp(vivid, media.DetailGlowPrimaryTarget, media.DetailGlowPrimaryMix)
                .WithAlpha(media.DetailGlowPrimaryAlpha));
        ui.Glow(new Rect(w * 0.35f, y0 - h * 0.3f, w * 0.9f, h * 0.9f),
            Color.Lerp(vivid, media.DetailGlowSecondaryTarget, media.DetailGlowSecondaryMix)
                .WithAlpha(media.DetailGlowSecondaryAlpha));

        var sys = ui.Context.Chrome.SystemButtonRegion;
        var close = new Rect(MathF.Max(sys.Right + 6f, 74f), y0 + MathF.Max(6f, sys.CenterY - 15f), 30f, 30f);
        var closeSt = ui.Action(DetailIdBase + 0, close, focusRadius: 15f);
        if (closeSt.HoverT > 0.01f) ui.Box(close, Fill(ink.WithAlpha(0.08f * closeSt.HoverT), 15f));
        ui.Icon(IconId.ChevronDown, close.Center(18f, 18f), inkDim);
        if (closeSt.Clicked || closeSt.Activated) CloseDetail(ref ui);
        DragRegion(ref ui, _windowChrome.TrimDragRegion(
            new Rect(close.Right + 8f, y0, MathF.Max(0f, w - close.Right - 16f), 40f), w));

        const float VinylInset = 14f;
        float vinylR = MathF.Min(w * 0.26f, h * 0.36f);
        float innerR = vinylR * VinylLabelRatio;
        float vinylX = w - innerR - VinylInset;
        float vinylY = y0 + innerR + VinylInset;
        float haloR = vinylR * media.VinylHaloRadiusFactor;
        var halo = new Rect(vinylX - haloR, vinylY - haloR + vinylR * 0.06f, haloR * 2f, haloR * 2f);
        return new DetailPalette(ink, inkDim, inkFaint, control, onControl, vinylX, vinylY, vinylR, halo);
    }

    private float UpdateDetailVisibility(ref Ui ui, in Rect page)
    {
        var input = ui.Context.Input;
        bool moved = MathF.Abs(input.MouseX - _detailMouseX) > 0.01f || MathF.Abs(input.MouseY - _detailMouseY) > 0.01f;
        _detailMouseX = input.MouseX;
        _detailMouseY = input.MouseY;
        if (moved || input.WheelNotches != 0f || input.WheelPixelsY != 0f || input.WheelPixelsX != 0f || ui.Context.ActiveId != 0
            || input.EnterPressed || input.SpacePressed || input.EscapePressed
            || input.LeftPressedKey || input.RightPressedKey)
            _detailActiveAt = ui.Context.Now;
        double idle = ui.Context.Now - _detailActiveAt;
        var controls = page.Slice(page.H - 100f, 100f);
        if (idle < 3.0) ui.Context.RequestWakeAt(ui.Context.Now + (3.0 - idle) + 0.5);
        return ui.AnimValue(AnimIdBase + 220,
            idle < 3.0 || IsOverlay(Overlay.Quality) || ui.Hit(controls) ? 1f : 0f, 0.12f);
    }

    private void DrawDetail(ref Ui ui, in Rect page)
    {
        var s = _state;
        var cur = s.Current;
        float w = page.W, h = page.H, y0 = page.Y;
        var pal = PrepareDetailBackdrop(ref ui, page, cur);
        if (s.Playing < 0) return;

        DrawVinyl(ref ui, pal.VinylX, pal.VinylY, pal.VinylR, pal.Halo, _detailVivid, _detailMedia);
        if (y0 == 0f && !_offscreen) DrawEdgeBlend(ref ui, w, h, pal.VinylX, pal.VinylY, pal.VinylR, pal.Halo);
        float show = UpdateDetailVisibility(ref ui, page);

        const float Left = 108f;
        const float Top = 100f;
        var column = new Rect(Left, y0 + Top, w * 0.5f, 0f);
        ui.TextFit(cur.Title, column.Slice(0f, 34f), Txt(pal.Ink, 22f, bold: true));
        ui.TextFit(cur.Artist, column.Slice(36f, 24f), Txt(pal.InkDim, 14f));

        var lyrics = column.Slice(84f, h - (Top + 84f) - 132f + 64f * (1f - show));
        float bodyW = MathF.Min(560f, w * 0.46f);
        bodyW = MathF.Min(bodyW, MathF.Max(220f, (pal.VinylX - pal.VinylR) - 16f - Left));
        var body = lyrics.Take(bodyW, lyrics.H);
        if (body.H > 80f)
            DrawLyrics(ref ui, body, new LyricInk(pal.Ink, pal.Ink.MultiplyAlpha(0.78f), pal.InkDim, pal.InkFaint),
                _detailLyricLayout, zoom: 1.25f, idBase: DetailIdBase, padX: 0f);

        float cx = w * 0.5f;
        float rowY = y0 + h - 62f, row2Y = y0 + h - 28f;
        var volRect = OnRow(cx + 92f, rowY, 36f, 36f);
        ui.Anchor("detail-volume", volRect);
        if (show < 0.02f)
        {
            _detailTitleAt = ui.Context.Now;
            return;
        }
        DrawDetailControls(ref ui, s, cur, w, rowY, row2Y, volRect, show, pal);
    }

    private void DrawDetailControls(ref Ui ui, PlayerState s, Song cur, float w, float rowY, float row2Y,
        in Rect volRect, float show, in DetailPalette pal)
    {
        Color ink = pal.Ink.MultiplyAlpha(show);
        Color inkDim = pal.InkDim.MultiplyAlpha(show);
        Color inkFaint = pal.InkFaint.MultiplyAlpha(show);
        Color accent = pal.Control.WithAlpha(0.86f * show);
        Color onControl = pal.OnControl;
        float cx = w * 0.5f;

        float shown = DisplayPosition(s, DetailIdBase + 5);
        float progress = cur.Duration > 0f ? Math.Clamp(shown / cur.Duration, 0f, 1f) : 0f;

        float titleRoom = MathF.Min(280f, MathF.Max(60f, cx - 170f - 24f));
        if (!ReferenceEquals(_detailBarSong, cur))
        {
            _detailBarSong = cur;
            _detailBarTitle = $"{cur.Title} — {cur.Artist}";
        }
        string titleText = _detailBarTitle;
        float titleFullW = ui.MeasureText(titleText, SpicaKgTheme.ScaleFor(13f));
        float titleW = MathF.Min(titleFullW, titleRoom);
        DrawMarqueeTitle(ref ui, titleText, 24f, rowY, titleRoom, titleFullW, ink);

        bool liked = s.IsLiked(s.Playing);
        var likeSt = DetailIcon(ref ui, DetailIdBase + 1, liked ? IconId.LikeFilled : IconId.Like,
            OnRow(24f + titleW + 4f, rowY, 32f, 32f),
            liked ? ui.Theme.ResolvedTokens.Effect.Like.MultiplyAlpha(show) : inkDim);
        if (likeSt.Clicked || likeSt.Activated) _store.ToggleLike(s.Playing);

        var exitRect = OnRow(24f, row2Y, 32f, 32f);
        var exitSt = DetailExitButton(ref ui, exitRect, ink);
        ui.TooltipFor(DetailIdBase + 15, "退出全屏", exitRect, exitSt.Hovered, OverlayWidgets.TooltipPlacement.Auto);
        if (exitSt.Clicked || exitSt.Activated) CloseDetail(ref ui);

        var modeRect = OnRow(cx - 128f, rowY, 36f, 36f);
        var modeSt = ui.Action(DetailIdBase + 6, modeRect, focusRadius: 18f);
        bool modeActive = s.Mode != PlayMode.Loop;
        if (modeActive)
        {
            float hot = MathF.Max(modeSt.HoverT, modeSt.PressT * 0.7f);
            ui.Box(modeRect, Outline(accent.WithAlpha((0.16f + 0.08f * hot) * show),
                accent.WithAlpha((0.45f + 0.28f * hot) * show), 10f));
        }
        else if (modeSt.HoverT > 0.01f)
            ui.Box(modeRect, Fill(inkDim.MultiplyAlpha(0.16f * modeSt.HoverT), modeRect.H * 0.5f));
        float modePress = modeSt.PressT * 1.25f;
        ui.Icon(Kit.ModeIcon(s.Mode), modeRect.Center(22f, 22f).Offset(modePress, modePress), modeActive ? accent : inkDim);
        if (modeSt.Clicked || modeSt.Activated) CyclePlayMode();

        var prevSt = TransportBtn(ref ui, DetailIdBase + 7, IconId.Previous, OnRow(cx - 76f, rowY, 40f, 40f), ink, ink.WithAlpha(0.10f * show));
        if (prevSt.Clicked || prevSt.Activated) _store.Prev();
        var nextSt = TransportBtn(ref ui, DetailIdBase + 8, IconId.Next, OnRow(cx + 36f, rowY, 40f, 40f), ink, ink.WithAlpha(0.10f * show));
        if (nextSt.Clicked || nextSt.Activated) _store.Next();
        var hitSt = DrawHitButton(ref ui, DetailIdBase + 9, OnRow(cx - 22f, rowY, 44f, 44f), progress, accent, onAccent: onControl.WithAlpha(show));
        if (hitSt.Clicked || hitSt.Activated) _store.TogglePlay();

        var volSt = DrawVolumeToggle(ref ui, DetailIdBase + 10, volRect, accent, inkDim, inkFaint, ink, show, 10f);
        if (volSt.Clicked || volSt.Activated) ToggleVolume(ref ui);

        float pw = Math.Clamp(w * 0.36f, 160f, 460f);
        progress = DrawDetailSeek(ref ui, DetailIdBase + 5, cx - pw * 0.5f, row2Y, pw, progress, accent, ink);
        shown = cur.Duration > 0f ? progress * cur.Duration : s.Position;
        ui.TextTime(shown, OnRow(cx - pw * 0.5f - 50f, row2Y, 38f, 18f), Txt(inkDim, 12f, alignX: 1f));
        ui.TextTime(cur.Duration, OnRow(cx + pw * 0.5f + 12f, row2Y, 38f, 18f), Txt(inkDim, 12f));
        DrawDetailUtilityButtons(ref ui, s, w, rowY, accent, inkDim, inkFaint, ink, show);
    }

    private void DrawDetailUtilityButtons(ref Ui ui, PlayerState s, float w, float rowY,
        in Color accent, in Color inkDim, in Color inkFaint, in Color ink, float show)
    {
        const float UtilSize = 34f, UtilGap = 6f, QualityGap = 10f;
        var desk = OnRow(w - 24f - UtilSize, rowY, UtilSize, UtilSize);
        var deskSt = DrawDesktopLyricsToggle(ref ui, DetailIdBase + 13, desk, accent, inkDim, inkFaint, show, 10f);
        if (deskSt.Clicked || deskSt.Activated) ToggleDesktopLyrics(ref ui);

        float groupX = desk.X;
        if (Kit.HasAnyTranslation(s.LyricsOf(s.Playing)))
        {
            var trans = OnRow(desk.X - UtilGap - UtilSize, rowY, UtilSize, UtilSize);
            bool transOn = _store.LyricsTranslation;
            var transSt = ui.Action(DetailIdBase + 14, trans, focusRadius: 10f);
            DrawToggleBox(ref ui, trans, transSt, transOn, accent, inkDim, inkFaint, show, 10f);
            Color transInk = transOn ? accent : Color.Lerp(inkFaint, inkDim, transSt.HoverT);
            ui.Text("译", trans, Txt(transInk, 14f, bold: true, alignX: 0.5f));
            if (transSt.Clicked || transSt.Activated) _store.SetLyricsTranslation(!_store.LyricsTranslation);
            groupX = trans.X;
        }

        var (_, tierW) = MeasureQualityChip(ref ui, _store.Quality);
        var tier = new Rect(groupX - QualityGap - tierW, rowY - 14f, tierW, 28f);
        ui.Anchor("detail-quality", tier);
        ui.Fill(new Rect(groupX - QualityGap * 0.5f, rowY - 9f, 1f, 18f), inkFaint.MultiplyAlpha(0.6f));
        var tierSt = DrawQualityToggle(ref ui, DetailIdBase + 2, tier, accent, inkDim, inkFaint, show, 9f);
        if (tierSt.Clicked || tierSt.Activated) ToggleQuality(ref ui);
    }

    private void DrawMarqueeTitle(ref Ui ui, string text, float x, float centerY, float width, float textW, in Color ink)
    {
        var area = OnRow(x, centerY, width, 24f);
        var style = Txt(ink, 13f) with { AlignX = 0f, NoWrap = true };
        const float Pause = 1.4f, Speed = 36f, Gap = 64f;
        bool scrolling = textW > width + 0.5f;
        float offset = 0f;
        if (scrolling)
        {
            if (!string.Equals(_detailTitle, text, StringComparison.Ordinal))
            {
                _detailTitle = text;
                _detailTitleAt = ui.Context.Now;
            }
            float travel = textW + Gap;
            if (ui.Context.AnimationsEnabled)
            {
                float period = Pause + travel / Speed;
                float t = (float)((ui.Context.Now - _detailTitleAt) % period);
                if (t > Pause) offset = MathF.Min(travel, (t - Pause) * Speed);
                // 跑马灯跟随显示刷新节拍
                ui.Context.RequestWakeAt(ui.Context.Now);
            }
        }

        float drawW = MathF.Max(width, textW);
        using (ui.Clip(area))
        {
            ui.Text(text, new Rect(area.X - offset, area.Y, drawW, area.H), style);
            if (!scrolling) return;
            float copyX = area.X - offset + textW + Gap;
            if (copyX < area.Right)
                ui.Text(text, new Rect(copyX, area.Y, drawW, area.H), style);
        }
    }


    private static void DrawToggleBox(ref Ui ui, in Rect r, WidgetState st, bool active,
        in Color accent, in Color inkDim, in Color inkFaint, float show, float radius)
    {
        if (active)
        {
            float hot = MathF.Max(st.HoverT, st.PressT * 0.7f);
            ui.Box(r, Outline(accent.WithAlpha((0.16f + 0.08f * hot) * show),
                accent.WithAlpha((0.45f + 0.28f * hot) * show), radius));
            return;
        }
        float hover = MathF.Max(st.HoverT, st.PressT) * show;
        ui.Box(r, Outline(hover > 0.01f ? inkDim.WithAlpha(0.14f * hover) : Color.Transparent,
            inkFaint, radius));
    }



    private readonly record struct EdgeRun(Rect Rect, Color Color);
    private readonly List<EdgeRun> _edgeRuns = new();
    private bool _edgeRunsValid;
    private float _edgeW, _edgeH, _edgeVinylX, _edgeVinylY, _edgeVinylR;
    private Rect _edgeHalo;
    private MediaTokens _edgeMedia;
    private Color _edgeA, _edgeB, _edgeVivid;

    private void DrawEdgeBlend(ref Ui ui, float w, float h, float vinylX, float vinylY, float vinylR, in Rect halo)
    {
        if (!_edgeRunsValid || _edgeW != w || _edgeH != h || _edgeVinylX != vinylX || _edgeVinylY != vinylY
            || _edgeVinylR != vinylR || !_edgeMedia.Equals(_detailMedia) || _edgeA != _detailA || _edgeB != _detailB
            || _edgeVivid != _detailVivid || !SameRect(_edgeHalo, halo))
        {
            BuildEdgeRuns(w, h, vinylX, vinylY, vinylR, halo);
            _edgeW = w; _edgeH = h; _edgeVinylX = vinylX; _edgeVinylY = vinylY; _edgeVinylR = vinylR;
            _edgeHalo = halo; _edgeMedia = _detailMedia;
            _edgeA = _detailA; _edgeB = _detailB; _edgeVivid = _detailVivid;
            _edgeRunsValid = true;
        }
        for (int i = 0; i < _edgeRuns.Count; i++)
        {
            var run = _edgeRuns[i];
            ui.Fill(run.Rect, run.Color);
        }
    }

    private void BuildEdgeRuns(float w, float h, float vinylX, float vinylY, float vinylR, in Rect halo)
    {
        _edgeRuns.Clear();
        const float Step = 8f;
        float labelR = vinylR * VinylLabelRatio, labelSq = labelR * labelR;
        for (float x = 0f; x < w; x += Step)
        {
            float seg = MathF.Min(Step, w - x), mid = x + seg * 0.5f;
            if (!InsideCircle(mid, 0.5f, vinylX, vinylY, labelSq))
                AddEdgeRun(new Rect(x, 0f, seg, 1f), EdgeColor(DetailBackdrop(mid, 0.5f, w, h, vinylX, vinylY, vinylR, halo)));
            if (!InsideCircle(mid, h - 0.5f, vinylX, vinylY, labelSq))
                AddEdgeRun(new Rect(x, h - 1f, seg, 1f), EdgeColor(DetailBackdrop(mid, h - 0.5f, w, h, vinylX, vinylY, vinylR, halo)));
        }
        for (float y = 1f; y < h - 1f; y += Step)
        {
            float seg = MathF.Min(Step, h - 1f - y), mid = y + seg * 0.5f;
            if (!InsideCircle(0.5f, mid, vinylX, vinylY, labelSq))
                AddEdgeRun(new Rect(0f, y, 1f, seg), EdgeColor(DetailBackdrop(0.5f, mid, w, h, vinylX, vinylY, vinylR, halo)));
            if (!InsideCircle(w - 0.5f, mid, vinylX, vinylY, labelSq))
                AddEdgeRun(new Rect(w - 1f, y, 1f, seg), EdgeColor(DetailBackdrop(w - 0.5f, mid, w, h, vinylX, vinylY, vinylR, halo)));
        }
    }

    private void AddEdgeRun(in Rect rect, in Color color)
    {
        if (rect.W <= 0f || rect.H <= 0f) return;
        if (_edgeRuns.Count > 0)
        {
            var last = _edgeRuns[^1];
            if (last.Color == color)
            {
                if (last.Rect.Y == rect.Y && last.Rect.H == rect.H && MathF.Abs(last.Rect.Right - rect.X) < 0.001f)
                {
                    _edgeRuns[^1] = new EdgeRun(new Rect(last.Rect.X, last.Rect.Y, last.Rect.W + rect.W, last.Rect.H), color);
                    return;
                }
                if (last.Rect.X == rect.X && last.Rect.W == rect.W && MathF.Abs(last.Rect.Bottom - rect.Y) < 0.001f)
                {
                    _edgeRuns[^1] = new EdgeRun(new Rect(last.Rect.X, last.Rect.Y, last.Rect.W, last.Rect.H + rect.H), color);
                    return;
                }
            }
        }
        _edgeRuns.Add(new EdgeRun(rect, color));
    }

    private static bool SameRect(in Rect a, in Rect b) => a.X == b.X && a.Y == b.Y && a.W == b.W && a.H == b.H;

    private static bool InsideCircle(float x, float y, float cx, float cy, float radiusSq)
    {
        float dx = x - cx, dy = y - cy;
        return dx * dx + dy * dy < radiusSq;
    }


    private static Color EdgeColor(in Color page)
    {
        const float EdgeRim = 0.2f;
        float k = 1f / (1f - EdgeRim);
        return new Color(
            (byte)Math.Clamp((page.R - 255f * EdgeRim) * k + 0.5f, 0f, 255f),
            (byte)Math.Clamp((page.G - 255f * EdgeRim) * k + 0.5f, 0f, 255f),
            (byte)Math.Clamp((page.B - 255f * EdgeRim) * k + 0.5f, 0f, 255f));
    }



    private Color DetailBackdrop(float x, float y, float w, float h, float vinylX, float vinylY, float vinylR, in Rect halo)
    {
        var media = _detailMedia;
        Color c = Gradient.Diagonal(_detailA, _detailB).At(x / w, y / h);
        c = BlendGlow(c, x, y, new Rect(-w * 0.25f, h * 0.35f, w, h),
            Color.Lerp(_detailVivid, media.DetailGlowPrimaryTarget, media.DetailGlowPrimaryMix)
                .WithAlpha(media.DetailGlowPrimaryAlpha));
        c = BlendGlow(c, x, y, new Rect(w * 0.35f, -h * 0.3f, w * 0.9f, h * 0.9f),
            Color.Lerp(_detailVivid, media.DetailGlowSecondaryTarget, media.DetailGlowSecondaryMix)
                .WithAlpha(media.DetailGlowSecondaryAlpha));
        c = BlendGlow(c, x, y, halo, media.DetailHalo);
        float dx = x - vinylX, dy = y - vinylY, d = MathF.Sqrt(dx * dx + dy * dy);
        if (d >= vinylR) return c;

        Color vivid = _detailVivid;
        c = Color.Lerp(c, Color.Lerp(vivid, media.VinylBaseTarget, media.VinylBaseMix), media.VinylEdgeBlend);
        if (d > vinylR * (VinylBandRatio - 0.025f) && d < vinylR * (VinylBandRatio + 0.025f))
            c = Color.Lerp(c, Color.Lerp(vivid, Color.Black, 0.25f), Feathered(0.5f));
        float sheen = vinylR * 0.35f, offset = vinylR * 0.45f;
        c = BlendGlow(c, x, y, new Rect(vinylX - offset - sheen, vinylY - offset - sheen, sheen * 2f, sheen * 2f),
            Color.White.WithAlpha(media.VinylSheenPrimary));
        c = BlendGlow(c, x, y, new Rect(vinylX + offset - sheen, vinylY + offset - sheen, sheen * 2f, sheen * 2f),
            Color.White.WithAlpha(media.VinylSheenSecondary));
        if (d < vinylR * VinylLabelRatio + 4f) c = Color.Lerp(vivid, Color.Black, 0.3f);
        return c;
    }


    private static Color BlendGlow(in Color dst, float x, float y, in Rect r, in Color glow)
    {
        float dx = (x - r.X) / r.W * 2f - 1f, dy = (y - r.Y) / r.H * 2f - 1f;
        float d = MathF.Sqrt(dx * dx + dy * dy);
        if (d >= 1f) return dst;
        float a = (1f - d) * (1f - d) * glow.A / 255f, k = 1f - a;
        return new Color(
            (byte)(dst.R * k + glow.R * a + 0.5f),
            (byte)(dst.G * k + glow.G * a + 0.5f),
            (byte)(dst.B * k + glow.B * a + 0.5f));
    }


    private static float Feathered(float alpha) => 1f - (1f - 0.25f * alpha) * (1f - 0.667f * alpha) * (1f - alpha);


    private WidgetState DetailIcon(ref Ui ui, int id, IconId icon, in Rect r, in Color color, float iconSize = 20f)
    {
        float radius = r.H * 0.5f;
        var normal = Fill(Color.Transparent, radius);
        var hover = Fill(color.MultiplyAlpha(0.14f), radius);
        var style = new ButtonStyle { Body = Look.Of(normal, hover: hover, pressed: hover) };
        return ui.IconButton(id, icon, r, style, iconSize, color);
    }


    private WidgetState DetailExitButton(ref Ui ui, in Rect r, in Color color)
    {
        float radius = r.H * 0.5f;
        var st = ui.Action(DetailIdBase + 15, r, focusRadius: radius);
        if (st.HoverT > 0.01f)
            ui.Box(r, Fill(color.MultiplyAlpha(0.14f * st.HoverT), radius));
        float press = st.PressT * 1.25f;
        DrawExitGlyph(ref ui, r.Center(22f, 22f).Offset(press, press), color);
        return st;
    }


    private static void DrawExitGlyph(ref Ui ui, in Rect box, in Color color)
    {
        float k = box.W / 24f, x = box.X, y = box.Y, stroke = 2f * k;
        ui.Line(x + 15.5f * k, y + 3.5f * k, x + 15.5f * k, y + 9f * k, stroke, color);
        ui.Line(x + 15.5f * k, y + 9f * k, x + 21f * k, y + 9f * k, stroke, color);
        ui.Line(x + 3f * k, y + 15f * k, x + 8.5f * k, y + 15f * k, stroke, color);
        ui.Line(x + 8.5f * k, y + 15f * k, x + 8.5f * k, y + 20.5f * k, stroke, color);
        float cap = stroke * 0.5f;
        ui.FillCircle(x + 15.5f * k, y + 3.5f * k, cap, color);
        ui.FillCircle(x + 15.5f * k, y + 9f * k, cap, color);
        ui.FillCircle(x + 21f * k, y + 9f * k, cap, color);
        ui.FillCircle(x + 3f * k, y + 15f * k, cap, color);
        ui.FillCircle(x + 8.5f * k, y + 15f * k, cap, color);
        ui.FillCircle(x + 8.5f * k, y + 20.5f * k, cap, color);
    }



    private void DrawVinyl(ref Ui ui, float cx, float cy, float radius, in Rect halo, in Color vivid, in MediaTokens media)
    {
        var s = _state;
        var accent = ui.Theme.ResolvedTokens.Accent;
        float dt = (float)(ui.Context.Now - ui.Context.PrevNow);
        if (!_vinylPrimed)
        {
            _vinylPrimed = true;
            ui.SetAnimValue(AnimIdBase + 234, 0f);
        }
        if (ui.Context.AnimationsEnabled)
        {
            float speed = ui.AnimValue(AnimIdBase + 234, s.IsPlaying ? 1f : 0f, 0.3f);

            _vinylAngle += speed * (MathF.Tau / 20f) * dt;
            if (_vinylAngle > MathF.Tau) _vinylAngle -= MathF.Tau;
            // 播放/加减速期间唱片在转：动画值停稳后自动不再请求
            if (s.IsPlaying) ui.Context.RequestWakeAt(ui.Context.Now);
        }

        ui.Glow(halo, media.DetailHalo);

        ui.FillCircle(cx, cy, radius,
            Color.Lerp(vivid, media.VinylBaseTarget, media.VinylBaseMix).WithAlpha(media.VinylBaseAlpha));
        Color groove = media.VinylGroove;
        const int RingSegments = 96;
        for (int i = 0; i < 14; i++)
            ui.StrokeArc(cx, cy, radius * (0.77f + 0.20f * i / 13f), 0f, MathF.Tau, 1f,
                groove.WithAlpha(i % 2 == 0 ? 0.09f : 0.045f), RingSegments);
        ui.StrokeArc(cx, cy, radius * VinylBandRatio, 0f, MathF.Tau, radius * 0.05f,
            Color.Lerp(vivid, Color.Black, 0.25f).WithAlpha(0.5f), RingSegments);
        ui.StrokeArc(cx, cy, radius - 1f, 0f, MathF.Tau, 2f, Color.White.WithAlpha(0.5f), RingSegments);



        float sheen = radius * 0.35f, offset = radius * 0.45f;
        ui.Glow(new Rect(cx - offset - sheen, cy - offset - sheen, sheen * 2f, sheen * 2f),
            Color.White.WithAlpha(media.VinylSheenPrimary));
        ui.Glow(new Rect(cx + offset - sheen, cy + offset - sheen, sheen * 2f, sheen * 2f),
            Color.White.WithAlpha(media.VinylSheenSecondary));


        float label = radius * VinylLabelRatio;
        ui.FillCircle(cx, cy, label + 4f, Color.Lerp(vivid, Color.Black, 0.3f));
        float fade = TrackCover(ref ui, s.Current.Cover);
        var oldLabel = _coverFading ? _ctx.Cover(_coverPrev, CoverRole.Hero) : null;
        var labelCover = _ctx.Cover(s.Current.Cover, CoverRole.Hero);
        if (oldLabel is { } old || labelCover is not null)
        {
            using (ui.ClipRounded(new Rect(cx - label, cy - label, label * 2f, label * 2f), label))
            {
                if (oldLabel is { } oldImg)
                    DrawVinylLabel(ref ui, oldImg, cx, cy, label, _vinylAngle, Color.White);
                if (labelCover is { } img)
                    DrawVinylLabel(ref ui, img, cx, cy, label, _vinylAngle, _coverFading ? Color.White.WithAlpha(fade) : Color.White);
            }
        }
        else
        {
            ui.FillCircle(cx, cy, label, Color.Lerp(accent.Primary, accent.GradientTo, 0.5f).WithAlpha(_coverFading ? fade : 1f));
        }
        ui.StrokeArc(cx, cy, label, 0f, MathF.Tau, 1.5f, Color.White.WithAlpha(0.4f), RingSegments);
        ui.FillCircle(cx, cy, 4f, Color.Lerp(vivid, Color.Black, 0.55f));
    }


    private static void DrawVinylLabel(ref Ui ui, in AtlasRect img, float cx, float cy, float half, float angle, in Color tint)
    {
        float c = MathF.Cos(angle), sn = MathF.Sin(angle);
        ui.PushTextureCorners(img,
            cx - half * c + half * sn, cy - half * sn - half * c,
            cx + half * c + half * sn, cy + half * sn - half * c,
            cx + half * c - half * sn, cy + half * sn + half * c,
            cx - half * c - half * sn, cy - half * sn + half * c,
            tint);
    }


    private void FadeCover(ref Ui ui, in Rect rect, string cover, CoverRole role, in Color placeholder, float radius)
    {
        float t = TrackCover(ref ui, cover);
        if (_coverFading && _ctx.Cover(_coverPrev, role) is { } old) ui.Image(old, rect);
        if (_ctx.Cover(cover, role) is { } img) ui.Image(img, rect, _coverFading ? Color.White.WithAlpha(t) : Color.White);
        else ui.Box(rect, Fill(placeholder.WithAlpha(_coverFading ? t : 1f), radius));
    }


    private float TrackCover(ref Ui ui, string cover)
    {
        if (!string.Equals(cover, _coverKey, StringComparison.Ordinal))
        {
            _coverPrev = _coverKey;
            _coverKey = cover;
            _coverFadeAt = ui.Context.Now;
        }
        float t = ui.Anim(_coverFadeAt, 0.32f);
        _coverFading = t < 1f && _coverPrev.Length > 0;
        return t;
    }





    private static Color BoostChroma(in Color c, float amount)
    {
        float l = c.R * 0.299f + c.G * 0.587f + c.B * 0.114f;
        return new Color(
            (byte)Math.Clamp(l + (c.R - l) * amount + 0.5f, 0f, 255f),
            (byte)Math.Clamp(l + (c.G - l) * amount + 0.5f, 0f, 255f),
            (byte)Math.Clamp(l + (c.B - l) * amount + 0.5f, 0f, 255f));
    }

    private static int Chroma(in Color c)
        => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));



    private static Color ControlAccent(in Color c, float minValue, float maxValue)
    {
        float r = c.R, g = c.G, b = c.B;
        float max = MathF.Max(r, MathF.Max(g, b)), min = MathF.Min(r, MathF.Min(g, b));
        if (max < 1f) return c;
        float v = Math.Clamp(max, minValue, maxValue);
        float k = v / max;
        r *= k; g *= k; b *= k; min *= k;
        float sat = Math.Clamp(1f - min / v, 0.5f, 0.85f);
        float floor = v * (1f - sat);
        float gain = v - min > 0.01f ? v * sat / (v - min) : 0f;
        return new Color((byte)(floor + (r - min) * gain + 0.5f), (byte)(floor + (g - min) * gain + 0.5f),
            (byte)(floor + (b - min) * gain + 0.5f));
    }


    private static float Luminance(in Color c)
        => 0.2126f * MathF.Pow(c.R / 255f, 2.2f) + 0.7152f * MathF.Pow(c.G / 255f, 2.2f) + 0.0722f * MathF.Pow(c.B / 255f, 2.2f);

    private static float Mix(float a, float b, float t) => a + (b - a) * t;


    private static Rect IconSlot(in Rect row, float size, float pad, float t)
        => new(Mix(SidebarMinW * 0.5f - size * 0.5f, row.X + pad, t),
            row.CenterY - size * 0.5f, size, size);

    private static string ModeLabel(PlayMode mode) => mode switch
    {
        PlayMode.Single => "单曲循环",
        PlayMode.Shuffle => "随机播放",
        PlayMode.Sequential => "顺序播放",
        _ => "列表循环",
    };

    private void CyclePlayMode() => _store.CycleMode();




    private static readonly string[] IndexLabels = MakeIndexLabels();

    private static string[] MakeIndexLabels()
    {
        var labels = new string[100];
        for (int i = 0; i < labels.Length; i++) labels[i] = (i + 1).ToString();
        return labels;
    }

    private static string QueueSourceLabel(PlayerState s)
        => s.ContextLabel.Length > 0 ? s.ContextLabel : "当前列表";

    private static string IndexLabel(int index)
        => (uint)index < (uint)IndexLabels.Length ? IndexLabels[index] : (index + 1).ToString();


    private static string CountLabel(int count) => count <= 0 ? "0" : IndexLabel(count - 1);
}
