using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpicaKg.Backend.Kugou;

internal readonly record struct PlayUrlResponseInfo(
    bool HasUrl, string Url, int Status, int ErrorCode, string Message);

public sealed class KugouMusicBackend : IMusicBackend, ICoverCacheControl, IDisposable
{
    private readonly object _stateGate = new();
    private readonly SemaphoreSlim _accountStateGate = new(1, 1);
    private KugouWireSession? _wire;
    private readonly SemaphoreSlim _coverSlots = new(6, 6);

    private KugouWireSession GetWire()
    {
        lock (_stateGate)
        {
            if (_wire is null) OpenLocked("{}");
            return _wire!;
        }
    }

    private bool IsSignedIn()
    {
        lock (_stateGate) return _wire is { IsSignedIn: true };
    }

    private bool HasSessionLocked => _wire is { IsSignedIn: true };

    private KugouWireSession RequireLoginLocked()
    {
        if (!HasSessionLocked || _wire is not { } wire)
            throw new BackendException("请先登录");
        return wire;
    }

    private void EnsureSessionLocked(KugouWireSession wire)
    {
        if (!ReferenceEquals(_wire, wire) || !HasSessionLocked)
            throw new BackendException("登录状态已变化，请重试");
    }

    private void CloseWire(KugouWireSession wire)
    {
        lock (_stateGate)
        {
            if (ReferenceEquals(_wire, wire))
            {
                _wire = null;
                ResetSessionStateLocked();
            }
        }
        wire.Dispose();
    }

    private void ResetSessionStateLocked()
    {
        _stateVersion++;
        _userAuth = "";
        _likeListId = "2";
        _likeCollectionId = "";
        _likeFileIds.Clear();
        _playlistListIds.Clear();
        _collectedAlbumListIds.Clear();
        _collectedAlbumNames.Clear();
    }

    private long _stateVersion;

    private string UserId
    {
        get { lock (_stateGate) return _wire?.UserId ?? "0"; }
    }

    private string Token
    {
        get { lock (_stateGate) return _wire?.Token ?? ""; }
    }

    private string _userAuth = "";
    private string _likeListId = "2";
    private string _likeCollectionId = "";
    private readonly Dictionary<string, long> _likeFileIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _playlistListIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _collectedAlbumListIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _collectedAlbumNames = new(StringComparer.Ordinal);

    private readonly string _coverCacheDir = CoverCacheLocation.DefaultDirectory;
    private readonly CoverCacheOptions _cacheOptions;
    private readonly CoverCacheJanitor _cacheJanitor;
    private readonly CoverCacheJanitor _tempCacheJanitor;
    private readonly object _coverCacheSettingsGate = new();
    private readonly string _tempCoverDir = Path.Combine(Path.GetTempPath(), "Spica-Kg", "covers-" + Guid.NewGuid().ToString("N"));
    private volatile bool _coverCacheEnabled;
    private int _coverCleanupArmed;

    public KugouMusicBackend()
    {
        _cacheOptions = CoverCacheOptions.Load();
        _coverCacheEnabled = _cacheOptions.Enabled;
        _cacheJanitor = new CoverCacheJanitor(_coverCacheDir, _cacheOptions);
        _tempCacheJanitor = new CoverCacheJanitor(_tempCoverDir, new CoverCacheOptions
        {
            Enabled = true,
            Cleanup = CoverCacheOptions.ModeAuto,
            MaxMB = 256,
            KeepMB = 192,
            MaxFiles = 1500,
            KeepFiles = 1125,
            TtlDays = 0,
            RecentProtectDays = 0,
            RemoveLegacy = false,
        }, cleanupLegacy: false);
        CleanupStaleTempCoverDirs();
    }

    public bool CoverCacheEnabled => _coverCacheEnabled;

    public int CoverCacheLimitMB => _cacheOptions.MaxMB;

    public bool SetCoverCache(bool enabled, int maxMB)
    {
        bool saved;
        lock (_coverCacheSettingsGate)
        {
            _cacheJanitor.UpdateUserSettings(enabled, maxMB);
            _coverCacheEnabled = enabled;
            if (!enabled) CoverCacheLocation.ClearManagedFiles(_coverCacheDir);
            saved = _cacheOptions.Save();
        }
        if (enabled) _ = Task.Run(_cacheJanitor.CleanupOnStartup);
        return saved;
    }

    public int ClearCoverCache()
    {
        lock (_coverCacheSettingsGate)
            return CoverCacheLocation.ClearManagedFiles(_coverCacheDir);
    }


    private static readonly (int Id, string Name, string Subtitle)[] RankList =
    [
        (8888, "TOP500", "热度总榜"),
        (31308, "内地榜", "华语热门"),
        (6666, "飙升榜", "上升最快"),
        (74534, "新歌榜", "新歌速递"),
        (51341, "民谣榜", "民谣精选"),
        (59900, "纯音乐榜", "纯音乐"),
    ];
    
    private static readonly (int Id, string Title, string Tab)[] DiscoverCardList =
    [
        (3101, "概念er新推", "概念er新推"),
        (3005, "潮流尝鲜", "潮流尝鲜"),
        (3004, "小众宝藏佳作", "小众宝藏"),
        (3001, "私人专属好歌", "私人专属"),
        (3102, "", "相似延展"),
        (3006, "VIP 专属推荐", "无损甄选"),
    ];

    private static readonly (string Key, string Label, int RankId)[] DiscoverNewSongTabs =
    [
        ("all", "全部", 0),
        ("chinese", "华语", 21608),
        ("eu", "欧美", 28),
    ];

    public string Name => "酷狗概念版";


    public async Task<QrLoginTicket> CreateQrLoginAsync(CancellationToken ct = default)
    {
        var wire = GetWire();
        using var doc = await wire.QrKeyAsync(ct).ConfigureAwait(false);
        var root = doc.RootElement;

        string key = Text(root, "key");
        int size = root.TryGetProperty("size", out var value) && value.TryGetInt32(out int n) ? n : 0;
        string modules = Text(root, "modules");
        if (key.Length == 0 || size <= 0 || modules.Length != size * size)
            throw new BackendException(Failure(root, "获取二维码失败"));

        return new QrLoginTicket(key, size, modules);
    }

    public async Task<QrLoginStatus> PollQrLoginAsync(string key, CancellationToken ct = default)
    {
        var wire = GetWire();
        using var doc = await wire.QrStatusAsync(key, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var root = doc.RootElement;
        if (Status(root) != 1 || !root.TryGetProperty("data", out var data))
            throw new BackendException(Failure(root, "查询扫码状态失败"));

        int state = data.TryGetProperty("status", out var value) && value.TryGetInt32(out int n) ? n : -1;
        string token = Text(data, "token");
        if (state == 4 && token.Length > 0)
        {
            var session = await BuildPendingSessionAsync(wire, data, token, Nickname(data), Picture(data), ct)
                .ConfigureAwait(false);
            return new QrLoginStatus(QrLoginState.Success, session, null);
        }
        return state switch
        {
            0 => new QrLoginStatus(QrLoginState.Expired, null, null),
            1 => new QrLoginStatus(QrLoginState.WaitingScan, null, null),
            2 => new QrLoginStatus(QrLoginState.Scanned, null, null),
            4 => new QrLoginStatus(QrLoginState.Scanned, null, null),
            _ => throw new BackendException($"未知的扫码状态（{state}）"),
        };
    }

    public async Task<AuthSession?> RestoreAsync(AuthSession session, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(session.BackendState))
            return null;

        KugouWireSession wire;
        lock (_stateGate) wire = OpenLocked(session.BackendState);
        try
        {
            using var doc = await wire.RefreshAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var root = doc.RootElement;
            if (Status(root) != 1)
            {
                CloseWire(wire);
                return null;
            }
            var restored = BuildSession(wire, Nickname(root) ?? session.User.Nickname, Picture(root) ?? session.User.Avatar);
            if (restored is null)
            {
                CloseWire(wire);
                return null;
            }
            return restored;
        }
        catch
        {
            CloseWire(wire);
            throw;
        }
    }

    public void CommitSession(AuthSession session)
    {
        if (session.Token.Length == 0 || session.UserId.Length == 0 || session.UserId == "0"
            || string.IsNullOrEmpty(session.BackendState))
            throw new BackendException("登录会话无效");

        KugouWireSession? wire;
        bool invalid = false;
        lock (_stateGate)
        {
            wire = OpenLocked(session.BackendState);
            if (!wire.IsSignedIn)
            {
                _wire = null;
                ResetSessionStateLocked();
                invalid = true;
            }
        }
        if (invalid)
        {
            wire.Dispose();
            throw new BackendException("登录会话无效");
        }
    }

    public Task SignOutAsync(CancellationToken ct = default)
    {
        KugouWireSession? wire;
        lock (_stateGate)
        {
            wire = _wire;
            _wire = null;
            ResetSessionStateLocked();
        }
        wire?.Dispose();
        return Task.CompletedTask;
    }

    public async Task<DailyCheckInResult> CheckInAsync(CancellationToken ct = default)
    {
        KugouWireSession wire;
        lock (_stateGate)
        {
            wire = RequireLoginLocked();
        }

        try
        {
            using var doc = await wire.RequestAsync(DailyVipClaimSpec(), ct).ConfigureAwait(false);
            var (claimed, alreadyClaimed, message) = ParseClaimResult(doc.RootElement);
            return new DailyCheckInResult(claimed, alreadyClaimed, message);
        }
        catch (BackendException ex)
        {
            return new DailyCheckInResult(false, false, $"领取今日 VIP 失败：{ex.Message}");
        }
    }

    internal static WireRequest DailyVipClaimSpec()
        => new Spec("POST", "/youth/v1/recharge/receive_vip_listen_song").Build();

    internal static (bool New, bool Already, string Message) ParseClaimResult(JsonElement root)
    {
        if (Status(root) == 1) return (true, false, "已领取今日 VIP");
        if (ErrorCode(root) == 131001) return (false, true, "今日已领取");
        if (ErrorCode(root) == 130011)
        {
            string message = Text(root, "error_msg");
            return (false, false, message.Length > 0 ? message : "没有听歌记录");
        }
        return (false, false, Failure(root, "领取今日 VIP 失败"));
    }

    public async Task<Catalog> GetCatalogAsync(CancellationToken ct = default)
    {
        var wire = GetWire();
        var (ranks, songs, detail) = await FetchRanksAsync(wire, 0, 0, 10, ct).ConfigureAwait(false);

        Playlist[] playlists = [];
        try
        {
            playlists = await FetchPlaylistsAsync(wire, ct).ConfigureAwait(false);
        }
        catch (BackendException ex)
        {
            if (detail.Length == 0) detail = ex.Message;
            Console.Error.WriteLine($"[Kugou] playlists failed: {ex.Message}");
        }

        Playlist[] mine = [];
        string[] liked = [];
        HistoryEntry[] history = [];
        if (IsSignedIn())
        {
            try
            {
                mine = await FetchUserPlaylistsAsync(ct).ConfigureAwait(false);
            }
            catch (BackendException ex)
            {
                Console.Error.WriteLine($"[Kugou] user playlists failed: {ex.Message}");
            }
            try
            {
                liked = await FetchLikedSongsAsync(ct).ConfigureAwait(false);
            }
            catch (BackendException ex)
            {
                Console.Error.WriteLine($"[Kugou] liked songs failed: {ex.Message}");
            }
            try
            {
                history = await FetchCloudHistoryAsync(wire, ct).ConfigureAwait(false);
            }
            catch (BackendException ex)
            {
                Console.Error.WriteLine($"[Kugou] cloud history failed: {ex.Message}");
            }
        }

        if (ranks.Count == 0 && playlists.Length == 0 && mine.Length == 0)
            throw new BackendException(detail.Length > 0 ? $"获取歌单和榜单失败：{detail}" : "获取歌单和榜单失败");
        string[] collectedAlbums;
        lock (_stateGate)
        {
            collectedAlbums = new string[_collectedAlbumListIds.Count];
            _collectedAlbumListIds.Keys.CopyTo(collectedAlbums, 0);
        }
        return new Catalog(songs.ToArray(), playlists, mine, ranks.ToArray(), history, liked,
            new Dictionary<string, LyricLine[]>(), collectedAlbums);
    }

    private async Task<(List<Rank> Ranks, List<Song> Songs, string Detail)> FetchRanksAsync(
        KugouWireSession wire, int start, int count, int pageSize, CancellationToken ct)
    {
        var songs = new List<Song>();
        var ranks = new List<Rank>();
        string detail = "";
        for (int index = 0; index < RankList.Length; index++)
        {
            if (index < start) continue;
            if (count > 0 && ranks.Count >= count) break;
            var (id, name, subtitle) = RankList[index];
            ct.ThrowIfCancellationRequested();
            try
            {
                using var doc = await wire.RequestAsync(RankSpec(id, pageSize), ct).ConfigureAwait(false);
                var root = doc.RootElement;
                if (Status(root) != 1 || !root.TryGetProperty("data", out var data)
                    || !data.TryGetProperty("songlist", out var list) || list.ValueKind != JsonValueKind.Array)
                {
                    detail = Failure(root, $"榜单 {id}");
                    continue;
                }

                var ids = new List<string>(list.GetArrayLength());
                foreach (var item in list.EnumerateArray())
                {
                    var song = MapRankSong(item);
                    if (song.Id.Length == 0) continue;
                    ids.Add(song.Id);
                    songs.Add(song);
                }
                ranks.Add(new Rank(name, subtitle, ids.ToArray()));
            }
            catch (BackendException ex)
            {
                
                detail = ex.Message;
                Console.Error.WriteLine($"[Kugou] rank {id} failed: {ex.Message}");
            }
        }
        return (ranks, songs, detail);
    }

    

    public async Task<Playlist[]> GetRecommendedPlaylistsAsync(CancellationToken ct = default)
    {
        var wire = GetWire();
        return await FetchPlaylistsAsync(wire, ct).ConfigureAwait(false);
    }

    public async Task<Playlist[]> GetUserPlaylistsAsync(CancellationToken ct = default)
    {
        if (!IsSignedIn()) return [];
        return await FetchUserPlaylistsAsync(ct).ConfigureAwait(false);
    }

    public Task<RankData> GetRanksAsync(CancellationToken ct = default)
        => GetRanksAsync(0, 0, 10, ct);

    public async Task<RankData> GetRanksAsync(int start, int count, int pageSize, CancellationToken ct = default)
    {
        var wire = GetWire();
        var (ranks, songs, detail) = await FetchRanksAsync(wire, start, count, pageSize > 0 ? pageSize : 10, ct)
            .ConfigureAwait(false);
        if (ranks.Count == 0 && detail.Length > 0) throw new BackendException($"获取榜单失败：{detail}");
        return new RankData(ranks.ToArray(), songs.ToArray());
    }

    public async Task<HistoryEntry[]> GetPlayHistoryAsync(CancellationToken ct = default)
    {
        KugouWireSession? wire;
        lock (_stateGate)
            wire = _wire is { IsSignedIn: true } current ? current : null;
        if (wire is null) return [];
        return await FetchCloudHistoryAsync(wire, ct).ConfigureAwait(false);
    }

    public async Task<string[]> GetLikedSongIdsAsync(CancellationToken ct = default)
    {
        if (!IsSignedIn()) return [];
        return await FetchLikedSongsAsync(ct).ConfigureAwait(false);
    }

    public async Task<DiscoverFeed> GetDiscoverFeedAsync(CancellationToken ct = default)
    {
        var wire = GetWire();
        var cardsTask = FetchDiscoverCardsAsync(wire, ct);
        var boxesTask = FetchDiscoverBlindBoxesAsync(wire, ct);
        var newSongsTask = FetchDiscoverNewSongsAsync(wire, ct);
        var albumsTask = FetchDiscoverAlbumsAsync(wire, ct);
        await Task.WhenAll((Task)cardsTask, (Task)boxesTask, (Task)newSongsTask, (Task)albumsTask).ConfigureAwait(false);
        var cards = await cardsTask.ConfigureAwait(false);
        var boxes = await boxesTask.ConfigureAwait(false);
        var newSongs = await newSongsTask.ConfigureAwait(false);
        var albums = await albumsTask.ConfigureAwait(false);
        if (cards.Length == 0 && boxes.Length == 0 && newSongs.Length == 0 && albums.Length == 0)
            throw new BackendException("获取探索发现失败");
        return new DiscoverFeed(cards, boxes, newSongs, albums);
    }

    private static async Task<DiscoverCard[]> FetchDiscoverCardsAsync(KugouWireSession wire, CancellationToken ct)
    {
        string clienttime = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var tasks = new Task<DiscoverCard?>[DiscoverCardList.Length];
        for (int i = 0; i < DiscoverCardList.Length; i++)
        {
            var spec = DiscoverCardList[i];
            tasks[i] = FetchDiscoverCardAsync(wire, spec.Id, spec.Title, spec.Tab, 8, clienttime, ct);
        }
        var fetched = await Task.WhenAll(tasks).ConfigureAwait(false);
        var cards = new List<DiscoverCard>(fetched.Length);
        foreach (var card in fetched)
            if (card is not null) cards.Add(card);
        return cards.ToArray();
    }

    private static async Task<DiscoverCard?> FetchDiscoverCardAsync(KugouWireSession wire, int cardId,
        string fallbackTitle, string tab, int pageSize, string clienttime, CancellationToken ct)
    {
        try
        {
            using var doc = await wire.RequestAsync(
                DiscoverCardSpec(wire, cardId, pageSize, clienttime), ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (Status(root) != 1
                || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("song_list", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                Console.Error.WriteLine($"[Kugou] discover card {cardId} failed: {Failure(root, "获取推荐卡片失败")}");
                return null;
            }
            var songs = CollectDiscoverSongs(list, pageSize);
            if (songs.Length == 0) return null;
            string apiTitle = Text(data, "card_info", "card_title");
            string title = fallbackTitle.Length > 0 ? fallbackTitle : apiTitle;
            if (title.Length == 0) title = "推荐";
            return new DiscoverCard(cardId, title, tab, songs);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Kugou] discover card {cardId} failed: {ex.Message}");
            return null;
        }
    }

    private static async Task<DiscoverBlindBox[]> FetchDiscoverBlindBoxesAsync(KugouWireSession wire, CancellationToken ct)
    {
        const int Calls = 5;
        long baseTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var tasks = new Task<DiscoverBlindTag[]>[Calls];
        for (int i = 0; i < Calls; i++)
        {
            string clienttime = (baseTime + i).ToString(CultureInfo.InvariantCulture);
            tasks[i] = FetchDiscoverBlindTagCallAsync(wire, clienttime, ct);
        }
        var fetched = await Task.WhenAll(tasks).ConfigureAwait(false);
        var tags = new List<DiscoverBlindTag>(8);
        var seen = new HashSet<int>();
        foreach (var group in fetched)
        {
            foreach (var tag in group)
            {
                if (!seen.Add(tag.Id)) continue;
                tags.Add(tag);
                if (tags.Count >= 8) break;
            }
            if (tags.Count >= 8) break;
        }
        if (tags.Count == 0) return [];
        int firstCount = Math.Min(4, tags.Count);
        var boxes = new List<DiscoverBlindBox>(2)
        {
            new(tags.GetRange(0, firstCount).ToArray()),
        };
        if (tags.Count > firstCount)
            boxes.Add(new DiscoverBlindBox(tags.GetRange(firstCount, tags.Count - firstCount).ToArray()));
        return boxes.ToArray();
    }

    private static async Task<DiscoverBlindTag[]> FetchDiscoverBlindTagCallAsync(KugouWireSession wire,
        string clienttime, CancellationToken ct)
    {
        try
        {
            using var doc = await wire.RequestAsync(DiscoverBlindSpec(wire, clienttime), ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (Status(root) != 1
                || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("tag_list", out var tags) || tags.ValueKind != JsonValueKind.Array)
            {
                Console.Error.WriteLine($"[Kugou] discover blind box failed: {Failure(root, "获取曲风盲盒失败")}");
                return [];
            }
            var result = new List<DiscoverBlindTag>(tags.GetArrayLength());
            foreach (var tag in tags.EnumerateArray())
            {
                string name = Text(tag, "label_name");
                if (name.Length == 0
                    || !tag.TryGetProperty("song_list", out var list) || list.ValueKind != JsonValueKind.Array)
                    continue;
                var songs = CollectDiscoverSongs(list, 6);
                if (songs.Length == 0) continue;
                result.Add(new DiscoverBlindTag(Number(tag, "label_id"), name, songs));
            }
            return result.ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Kugou] discover blind box failed: {ex.Message}");
            return [];
        }
    }

    private static async Task<DiscoverNewSongs[]> FetchDiscoverNewSongsAsync(KugouWireSession wire, CancellationToken ct)
    {
        var publishTasks = new Task<DiscoverNewSongs?>[DiscoverNewSongTabs.Length];
        for (int i = 0; i < DiscoverNewSongTabs.Length; i++)
        {
            var tab = DiscoverNewSongTabs[i];
            publishTasks[i] = FetchNewSongsPublishAsync(wire, tab.Key, tab.Label, tab.RankId, ct);
        }
        var recommendTask = FetchNewSongsRecommendAsync(wire, ct);
        var published = await Task.WhenAll(publishTasks).ConfigureAwait(false);
        var result = new List<DiscoverNewSongs>(4);
        foreach (var tab in published)
            if (tab is not null) result.Add(tab);
        var recommend = await recommendTask.ConfigureAwait(false);
        if (recommend is not null) result.Add(recommend);
        return result.ToArray();
    }

    private static async Task<DiscoverNewSongs?> FetchNewSongsPublishAsync(KugouWireSession wire, string key,
        string label, int rankId, CancellationToken ct)
    {
        try
        {
            using var doc = await wire.RequestAsync(NewSongPublishSpec(wire, rankId, 6), ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (Status(root) != 1 || !root.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Array) return null;
            var songs = new List<Song>(6);
            foreach (var item in data.EnumerateArray())
            {
                var song = MapNewsongPublishSong(item);
                if (song.Id.Length == 0 || song.Source.Length == 0) continue;
                songs.Add(song);
                if (songs.Count >= 6) break;
            }
            return songs.Count > 0 ? new DiscoverNewSongs(key, label, songs.ToArray()) : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Kugou] discover new songs {key} failed: {ex.Message}");
            return null;
        }
    }

    private static async Task<DiscoverNewSongs?> FetchNewSongsRecommendAsync(KugouWireSession wire, CancellationToken ct)
    {
        try
        {
            using var doc = await wire.RequestAsync(NewsongRecommendSpec(wire, "国风,纯音乐"), ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (Status(root) != 1
                || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Array)
                return null;
            var matched = new List<Song>(6);
            var others = new List<Song>(6);
            foreach (var item in info.EnumerateArray())
            {
                var song = MapNewsongRecommendSong(item);
                if (song.Id.Length == 0 || song.Source.Length == 0) continue;
                bool match = IsNationalOrInstrumental(item);
                if (match)
                {
                    if (matched.Count < 6) matched.Add(song);
                }
                else if (others.Count < 6)
                {
                    others.Add(song);
                }
                if (matched.Count >= 6) break;
            }
            foreach (var song in others)
            {
                if (matched.Count >= 6) break;
                if (matched.Exists(x => x.Id == song.Id)) continue;
                matched.Add(song);
            }
            return matched.Count > 0 ? new DiscoverNewSongs("acg", "国风 · 器乐", matched.ToArray()) : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Kugou] discover new songs acg failed: {ex.Message}");
            return null;
        }
    }

    private static bool IsNationalOrInstrumental(JsonElement item)
    {
        if (string.Equals(Text(item, "trans_param", "language"), "纯音乐", StringComparison.Ordinal)) return true;
        string text = Text(item, "songname") + " " + Text(item, "remark");
        return text.Contains("国风", StringComparison.Ordinal)
            || text.Contains("戏腔", StringComparison.Ordinal)
            || text.Contains("古风", StringComparison.Ordinal)
            || text.Contains("古筝", StringComparison.Ordinal)
            || text.Contains("古琴", StringComparison.Ordinal)
            || text.Contains("笛", StringComparison.Ordinal)
            || text.Contains("琵琶", StringComparison.Ordinal)
            || text.Contains("二胡", StringComparison.Ordinal)
            || text.Contains("纯音乐", StringComparison.Ordinal)
            || text.Contains("配乐", StringComparison.Ordinal);
    }

    private static async Task<Album[]> FetchDiscoverAlbumsAsync(KugouWireSession wire, CancellationToken ct)
    {
        try
        {
            using var doc = await wire.RequestAsync(NewAlbumSpec(wire), ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (Status(root) != 1 || !root.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Object) return [];
            string[] regions = ["chn", "eur", "jpn", "kor"];
            var arrays = new JsonElement[regions.Length];
            int max = 0;
            for (int r = 0; r < regions.Length; r++)
            {
                if (!data.TryGetProperty(regions[r], out var array) || array.ValueKind != JsonValueKind.Array) continue;
                arrays[r] = array;
                if (array.GetArrayLength() > max) max = array.GetArrayLength();
            }
            var albums = new List<Album>(12);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < max && albums.Count < 12; i++)
            {
                for (int r = 0; r < arrays.Length && albums.Count < 12; r++)
                {
                    if (arrays[r].ValueKind != JsonValueKind.Array || i >= arrays[r].GetArrayLength()) continue;
                    var item = arrays[r][i];
                    string id = Text(item, "albumid");
                    if (id.Length == 0 || !seen.Add(id)) continue;
                    string name = Text(item, "albumname");
                    if (name.Length == 0) continue;
                    string date = Text(item, "publishtime");
                    if (date.Length >= 10) date = date[..10];
                    albums.Add(new Album(id, name, Text(item, "singername"), Text(item, "singerid"),
                        Text(item, "imgurl"), "", date));
                }
            }
            return albums.ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Kugou] discover albums failed: {ex.Message}");
            return [];
        }
    }

    public async Task<DailyRecommend> GetDailyRecommendAsync(CancellationToken ct = default)
    {
        var wire = GetWire();
        using var doc = await wire.DailyAsync(ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (Status(root) != 1
            || !root.TryGetProperty("data", out var data)
            || !data.TryGetProperty("song_list", out var list)
            || list.ValueKind != JsonValueKind.Array)
        {
            throw new BackendException(Failure(root, "获取每日推荐失败"));
        }

        var songs = new List<Song>(list.GetArrayLength());
        foreach (var item in list.EnumerateArray()) songs.Add(MapSong(item));
        return new DailyRecommend(FormatDate(Text(data, "creation_date")), "每日推荐", songs.ToArray(),
            Text(data, "cover_img_url"));
    }

    public async Task<PersonalFmResult> GetPersonalFmAsync(string mode = "normal", string action = "play",
        Song? current = null, int playtimeSeconds = 0, bool isOverplay = false, int remainCount = 0,
        CancellationToken ct = default)
    {
        WireRequest request;
        KugouWireSession wire;
        lock (_stateGate)
        {
            wire = RequireLoginLocked();
            request = PersonalFmSpec(wire, mode, action, current, playtimeSeconds, isOverplay, remainCount);
        }
        using var doc = await wire.RequestAsync(request, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (Status(root) != 1) throw new BackendException(Failure(root, "获取私人 FM 失败"));
        var data = root.TryGetProperty("data", out var inner) && inner.ValueKind == JsonValueKind.Object
            ? inner : root;
        string responseMode = Text(data, "mode");
        if (responseMode.Length == 0) responseMode = mode;
        var songs = new List<Song>();
        if (data.TryGetProperty("song_list", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                var song = MapPersonalFmSong(item);
                if (song.Source.Length > 0) songs.Add(song);
            }
        }
        return new PersonalFmResult(songs.ToArray(), responseMode);
    }

    internal static Song MapPersonalFmSong(JsonElement item)
    {
        string hash = FirstNonEmpty(Text(item, "hash"), Text(item, "hash_128"));
        string title = Text(item, "songname");
        if (title.Length == 0) title = Text(item, "name");
        string artist = Text(item, "author_name");
        string artistId = "";
        if (item.TryGetProperty("singerinfo", out var singers)
            && singers.ValueKind == JsonValueKind.Array && singers.GetArrayLength() > 0)
        {
            var first = singers[0];
            if (artist.Length == 0)
            {
                artist = Text(first, "name");
                if (artist.Length == 0) artist = Text(first, "author_name");
            }
            artistId = Text(first, "id");
            if (artistId.Length == 0) artistId = Text(first, "singerid");
        }
        string albumId = Text(item, "album_id");
        string album = Text(item, "album_name");
        if (album.Length == 0 && item.TryGetProperty("albuminfo", out var albumInfo))
            album = Text(albumInfo, "name");
        string mixId = Text(item, "mixsongid");
        if (mixId.Length == 0) mixId = Text(item, "album_audio_id");
        string audioId = Text(item, "songid");
        if (audioId.Length == 0) audioId = Text(item, "audio_id");
        string id = audioId.Length > 0 ? audioId : mixId.Length > 0 ? mixId : hash;
        int duration = Number(item, "time_length");
        if (duration <= 0) duration = Number(item, "timelen");
        if (duration <= 0) duration = Number(item, "duration");
        if (duration > 10_000) duration /= 1000;
        string cover = Text(item, "trans_param", "union_cover");
        if (cover.Length == 0) cover = Text(item, "cover");
        cover = cover.Replace("{size}", "400");
        bool vip = Number(item, "privilege") is 1 or 10;
        return new Song(id, title.Length > 0 ? title : "未知歌曲", artist, album, duration, cover,
            "128K", "", "", 0, vip, hash, albumId, mixId, artistId);
    }

    private WireRequest PersonalFmSpec(KugouWireSession wire, string mode, string action, Song? current,
        int playtimeSeconds, bool isOverplay, int remainCount)
    {
        long clientTimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string clienttime = clientTimeMs.ToString(CultureInfo.InvariantCulture);
        string key = KugouProtocol.DefaultKey(clienttime);
        var spec = new Spec("POST", "/v2/personal_recommend", router: "persnfm.service.kugou.com")
            .Object("body")
                .Text("appid", KugouClientProfile.AppId).Number("clienttime", clientTimeMs)
                .Text("mid", wire.Mid).Text("action", action)
                .Number("recommend_source_locked", 0).Number("song_pool_id", 0).Number("callerid", 0)
                .Number("m_type", 1).Text("platform", "android").Number("area_code", 1)
                .Number("remain_songcnt", remainCount).Text("clientver", KugouClientProfile.ClientVersion)
                .Number("is_overplay", isOverplay ? 1 : 0).Text("mode", mode)
                .Text("fakem", "ca981cfc583a4c37f28d2d49000013c16a0a").Text("key", key)
                .Text("userid", UserId).Text("kguid", UserId).Text("token", Token)
                .Text("vip_type", "0");
        if (current is not null)
        {
            if (current.Source.Length > 0) spec.Text("hash", current.Source);
            if (current.Id.Length > 0) spec.Text("songid", current.Id);
            if (action == "play" && playtimeSeconds >= 0) spec.Number("playtime", playtimeSeconds);
        }
        return spec.End().Build();
    }

    public async Task<string?> FetchCoverAsync(string cover, int pixels, CancellationToken ct = default)
    {
        bool cacheEnabled = _coverCacheEnabled;
        string coverDir = cacheEnabled ? _coverCacheDir : _tempCoverDir;
        if (cacheEnabled) ArmCacheCleanup();
        
        string url = pixels > 0 ? cover.Replace("{size}", pixels.ToString(CultureInfo.InvariantCulture)) : cover;
        string path = Path.Combine(coverDir, StableHash(url) + ".png");
        if (File.Exists(path))
        {
            try { File.SetLastAccessTimeUtc(path, DateTime.UtcNow); } catch { }
            return path;
        }

        await _coverSlots.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(path))
            {
                try { File.SetLastAccessTimeUtc(path, DateTime.UtcNow); } catch { }
                return path;
            }
            try
            {
                Directory.CreateDirectory(coverDir);
                string? error = await KugouWireSession.CoverAsync(url, path, ct).ConfigureAwait(false);
                if (error is not null)
                {
                    Console.Error.WriteLine($"[Kugou] cover skipped: {error}");
                    return null;
                }
                if (cacheEnabled)
                {
                    bool movedToTemp = false;
                    lock (_coverCacheSettingsGate)
                    {
                        if (!_coverCacheEnabled)
                        {
                            string? moved = MoveCoverToTemp(path);
                            if (moved is null) return null;
                            path = moved;
                            movedToTemp = true;
                        }
                    }
                    if (movedToTemp) _tempCacheJanitor.NoteNewFile();
                    else _cacheJanitor.NoteNewFile();
                }
                else
                {
                    _tempCacheJanitor.NoteNewFile();
                }
                return path;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Kugou] cover skipped: {ex.Message}");
                return null;
            }
        }
        finally
        {
            _coverSlots.Release();
        }
    }

    private string? MoveCoverToTemp(string path)
    {
        try
        {
            Directory.CreateDirectory(_tempCoverDir);
            string target = Path.Combine(_tempCoverDir, Path.GetFileName(path));
            File.Move(path, target, overwrite: true);
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Kugou] cover cache move skipped: {ex.Message}");
            TryDeleteFile(path);
            return null;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void CleanupStaleTempCoverDirs()
    {
        string root = Path.GetDirectoryName(_tempCoverDir) ?? "";
        if (root.Length == 0 || !Directory.Exists(root)) return;
        DateTime cutoff = DateTime.UtcNow.AddDays(-1);
        try
        {
            foreach (string dir in Directory.EnumerateDirectories(root, "covers-*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var info = new DirectoryInfo(dir);
                    if (info.LastWriteTimeUtc < cutoff) info.Delete(recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void ArmCacheCleanup()
    {
        if (Interlocked.Exchange(ref _coverCleanupArmed, 1) != 0) return;
        _ = Task.Run(_cacheJanitor.CleanupOnStartup);
    }


    public async Task<PlayUrlResult?> GetPlayUrlAsync(Song song, string quality, CancellationToken ct = default)
    {
        if (song.Source.Length == 0)
            throw new BackendException($"「{song.Title}」没有可用的播放源");

        string request = QualityTier.Normalize(quality);
        bool signedIn;
        string[] qualities;
        lock (_stateGate)
        {
            signedIn = _wire is { IsSignedIn: true };
            qualities = !signedIn
                ? [KugouClientProfile.GuestQuality]
                : QualityFallbackChain(request);
        }
        int available = SongQualityRank(song.Quality);
        var wire = GetWire();

        int lastStatus = 0, lastErrorCode = 0;
        string lastMessage = "";
        bool deviceRegisterTried = false;
        foreach (string qualityName in qualities)
        {
            ct.ThrowIfCancellationRequested();
            if (QualityRank(qualityName) > available) continue;

            WireRequest spec = signedIn
                ? SignedPlayUrlSpec(song, qualityName)
                : GuestPlayUrlSpec(song, qualityName);

            async Task<JsonDocument?> TryRequestAsync()
            {
                try
                {
                    return await wire.RequestAsync(spec, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastMessage = ex.Message;
                    return null;
                }
            }

            using var doc = await TryRequestAsync().ConfigureAwait(false);
            if (doc is null) continue;
            var info = ParsePlayUrlResponse(doc.RootElement);
            if (!info.HasUrl && !wire.HasDfid && !deviceRegisterTried
                && (!signedIn || IsVerificationError(info)))
            {
                deviceRegisterTried = true;
                bool hadDfid = wire.HasDfid;
                if (await wire.EnsureDeviceRegisteredAsync(ct).ConfigureAwait(false) && !hadDfid)
                {
                    using var retryDoc = await TryRequestAsync().ConfigureAwait(false);
                    if (retryDoc is not null) info = ParsePlayUrlResponse(retryDoc.RootElement);
                }
            }
            if (info.HasUrl) return new PlayUrlResult(info.Url, qualityName);
            lastStatus = info.Status;
            lastErrorCode = info.ErrorCode;
            if (info.Message.Length > 0) lastMessage = info.Message;
        }

        if (signedIn)
        {
            var authResult = await TryAuthPlayUrlAsync(wire, song, qualities, available, ct).ConfigureAwait(false);
            if (authResult is not null) return authResult;
        }

        string reason;
        if (lastErrorCode is 20017 or 20018 or 20028 || lastMessage.Contains("验证", StringComparison.Ordinal)
            || lastMessage.Contains("登录", StringComparison.Ordinal))
            reason = "需要重新登录或完成酷狗安全验证";
        else if (lastMessage.Length > 0)
            reason = lastMessage;
        else if (lastStatus != 0 || lastErrorCode != 0)
            reason = $"版权受限或账号无权限（status={lastStatus}, error_code={lastErrorCode}）";
        else
            reason = "版权受限或暂无可用音质";
        throw new BackendException($"「{song.Title}」暂时无法播放（{reason}）");
    }

    private static bool IsVerificationError(in PlayUrlResponseInfo info)
        => info.ErrorCode is 20017 or 20018 or 20028
           || info.Message.Contains("验证", StringComparison.Ordinal);

    private async Task<PlayUrlResult?> TryAuthPlayUrlAsync(KugouWireSession wire, Song song,
        string[] qualities, int available, CancellationToken ct)
    {
        try
        {
            return await TryAuthPlayUrlCoreAsync(wire, song, qualities, available, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Kugou] auth play url fallback failed: {ex.Message}");
            return null;
        }
    }

    private async Task<PlayUrlResult?> TryAuthPlayUrlCoreAsync(KugouWireSession wire, Song song,
        string[] qualities, int available, CancellationToken ct)
    {
        lock (_stateGate)
        {
            if (!HasSessionLocked) return null;
        }

        string userAuth;
        lock (_stateGate) userAuth = _userAuth;
        if (userAuth.Length == 0)
        {
            using var verifyDoc = await wire.RequestAsync(UserVerifySpec(), ct).ConfigureAwait(false);
            var verifyRoot = verifyDoc.RootElement;
            if (Status(verifyRoot) != 1) return null;
            userAuth = Text(verifyRoot, "data", "auth");
            if (userAuth.Length == 0) return null;
            lock (_stateGate)
            {
                if (ReferenceEquals(_wire, wire)) _userAuth = userAuth;
            }
        }

        string hash = song.Source.ToLowerInvariant();
        string albumAudioId = NumericId(FirstNonEmpty(song.MixSongId, song.Id));
        string albumId = NumericId(song.AlbumId);
        using var authDoc = await wire.RequestAsync(
            TrackAuthorizationSpec(hash, albumAudioId, userAuth), ct).ConfigureAwait(false);
        var authRoot = authDoc.RootElement;
        if (Status(authRoot) != 1) return null;
        string trackAuth = Text(authRoot, "data", "auth");
        string openTime = Text(authRoot, "data", "open_time");
        if (trackAuth.Length == 0) return null;

        foreach (string qualityName in qualities)
        {
            ct.ThrowIfCancellationRequested();
            if (QualityRank(qualityName) > available) continue;
            using var doc = await wire.RequestAsync(
                AuthPlayUrlSpec(hash, qualityName, albumId, albumAudioId, trackAuth, openTime), ct)
                .ConfigureAwait(false);
            var info = ParsePlayUrlResponse(doc.RootElement);
            if (info.HasUrl) return new PlayUrlResult(info.Url, qualityName);
        }
        return null;
    }

    internal static WireRequest UserVerifySpec()
    {
        var request = new WireRequest
        {
            Method = "GET",
            Base = KugouClientProfile.FreeListenHost,
            Path = KugouClientProfile.UserVerifyPath,
            Sign = WireSign.Default,
        };
        request.Params.Add(("module_id", KugouClientProfile.FreeListenModuleId));
        return request;
    }

    internal static WireRequest TrackAuthorizationSpec(string hash, string albumAudioId, string userAuth)
    {
        var request = new WireRequest
        {
            Method = "GET",
            Base = KugouClientProfile.FreeListenHost,
            Path = KugouClientProfile.AuthorizationPath,
            Sign = WireSign.Default,
        };
        request.Params.Add(("authorization", userAuth));
        request.Params.Add(("module_id", KugouClientProfile.FreeListenModuleId));
        request.Params.Add(("album_audio_id", albumAudioId));
        request.Params.Add(("hash", hash.ToLowerInvariant()));
        return request;
    }

    internal static WireRequest AuthPlayUrlSpec(string hash, string quality, string albumId,
        string albumAudioId, string auth, string openTime)
        => TrackerPlayUrlSpec(hash.ToLowerInvariant(), quality, albumId, albumAudioId, auth, openTime);

    internal static string[] QualityFallbackChain(string requested) => requested switch
    {
        QualityTier.HiRes => ["high", "flac", "320", "128"],
        QualityTier.Lossless => ["flac", "320", "128"],
        QualityTier.High => ["320", "128"],
        _ => ["128"],
    };

    private static int QualityRank(string quality) => quality switch
    {
        "high" => 3,
        "flac" => 2,
        "320" => 1,
        _ => 0,
    };

    private static int SongQualityRank(string quality) => quality switch
    {
        "Hi-Res" => 3,
        "FLAC" => 2,
        "320K" => 1,
        _ => 0,
    };

    public async Task<LyricLine[]> GetLyricsAsync(Song song, CancellationToken ct = default)
    {
        if (song.Source.Length == 0) return Array.Empty<LyricLine>();
        var wire = GetWire();
        string keyword = $"{song.Artist} - {song.Title}";
        string id = "", accessKey = "";
        ct.ThrowIfCancellationRequested();
        try
        {
            using var doc = await wire.RequestAsync(
                LyricSearchSpec(song, keyword), ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (root.TryGetProperty("candidates", out var candidates)
                && candidates.ValueKind == JsonValueKind.Array
                && candidates.GetArrayLength() > 0)
            {
                id = Text(candidates[0], "id");
                accessKey = Text(candidates[0], "accesskey");
            }
        }
        catch (BackendException)
        {
        }
        if (id.Length == 0) return Array.Empty<LyricLine>();

        string[] formats = ["krc", "lrc"];
        foreach (string fmt in formats)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var lyricDoc = await wire.RequestAsync(
                    LyricDownloadSpec(id, accessKey, fmt), ct).ConfigureAwait(false);
                var lyricRoot = lyricDoc.RootElement;
                if (!lyricRoot.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String)
                    continue;

                string? text = DecodeLyrics(content.GetString() ?? "", fmt == "krc" && Number(lyricRoot, "contenttype") == 0);
                if (text is null) continue;
                var parsed = fmt == "krc" ? ParseKrc(text) : ParseLrc(text);
                if (parsed.Length > 0) return parsed;
            }
            catch (BackendException)
            {
            }
        }
        return Array.Empty<LyricLine>();
    }

    public async Task<Song[]> SearchAsync(string keyword, CancellationToken ct = default)
    {
        var wire = GetWire();
        using var doc = await wire.RequestAsync(SearchSpec(keyword), ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (!root.TryGetProperty("data", out var data)
            || !data.TryGetProperty("lists", out var lists)
            || lists.ValueKind != JsonValueKind.Array)
        {
            throw new BackendException(Failure(root, "搜索失败"));
        }

        var songs = new List<Song>(lists.GetArrayLength());
        foreach (var item in lists.EnumerateArray())
        {
            var song = MapSearchSong(item);
            if (song.Source.Length > 0) songs.Add(song);
        }
        return songs.ToArray();
    }

    public async Task<Playlist[]> SearchPlaylistsAsync(string keyword, CancellationToken ct = default)
    {
        keyword = keyword.Trim();
        if (keyword.Length == 0) return Array.Empty<Playlist>();
        var wire = GetWire();
        using var doc = await wire.RequestAsync(SearchSpec(keyword, "special"), ct).ConfigureAwait(false);
        return ParseSearchPlaylists(doc.RootElement);
    }

    public async Task<Album[]> SearchAlbumsAsync(string keyword, CancellationToken ct = default)
    {
        keyword = keyword.Trim();
        if (keyword.Length == 0) return Array.Empty<Album>();
        var wire = GetWire();
        using var doc = await wire.RequestAsync(SearchSpec(keyword, "album"), ct).ConfigureAwait(false);
        return ParseSearchAlbums(doc.RootElement);
    }

    public async Task<Artist[]> SearchArtistsAsync(string keyword, CancellationToken ct = default)
    {
        keyword = keyword.Trim();
        if (keyword.Length == 0) return Array.Empty<Artist>();
        var wire = GetWire();
        using var doc = await wire.RequestAsync(SearchSpec(keyword, "author"), ct).ConfigureAwait(false);
        return ParseSearchArtists(doc.RootElement);
    }

    private static JsonElement SearchList(JsonElement root)
    {
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return default;
        if (data.TryGetProperty("lists", out var lists) && lists.ValueKind == JsonValueKind.Array) return lists;
        if (data.TryGetProperty("list", out var list) && list.ValueKind == JsonValueKind.Array) return list;
        if (data.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Array) return info;
        return default;
    }

    private static Playlist[] ParseSearchPlaylists(JsonElement root)
    {
        var lists = SearchList(root);
        if (lists.ValueKind != JsonValueKind.Array) return [];
        var result = new List<Playlist>(lists.GetArrayLength());
        foreach (var item in lists.EnumerateArray())
        {
            string id = Text(item, "gid");
            if (id.Length == 0) id = Text(item, "global_collection_id");
            if (id.Length == 0) id = Text(item, "specialid");
            if (id.Length == 0) continue;
            string cover = Text(item, "img");
            if (cover.Length == 0) cover = Text(item, "flexible_cover");
            result.Add(new Playlist(id, Text(item, "specialname"), Text(item, "nickname"),
                LongNumber(item, "total_play_count"), 0, [], cover.Length > 0 ? [cover] : [], []));
        }
        return result.ToArray();
    }

    private static Album[] ParseSearchAlbums(JsonElement root)
    {
        var lists = SearchList(root);
        if (lists.ValueKind != JsonValueKind.Array) return [];
        var result = new List<Album>(lists.GetArrayLength());
        foreach (var item in lists.EnumerateArray())
        {
            string id = Text(item, "albumid");
            if (id.Length == 0) id = Text(item, "album_id");
            if (id.Length == 0) continue;
            string cover = Text(item, "img");
            if (cover.Length == 0) cover = Text(item, "sizable_cover");
            result.Add(new Album(id, Text(item, "albumname"), Text(item, "singer"), "",
                cover, Text(item, "ostremark"), Text(item, "publish_time")));
        }
        return result.ToArray();
    }

    private static Artist[] ParseSearchArtists(JsonElement root)
    {
        var lists = SearchList(root);
        if (lists.ValueKind != JsonValueKind.Array) return [];
        var result = new List<Artist>(lists.GetArrayLength());
        foreach (var item in lists.EnumerateArray())
        {
            string id = Text(item, "AuthorId");
            if (id.Length == 0) id = Text(item, "author_id");
            if (id.Length == 0) id = Text(item, "id");
            if (id.Length == 0) continue;
            string name = Text(item, "AuthorName");
            if (name.Length == 0) name = Text(item, "author_name");
            if (name.Length == 0) name = Text(item, "name");
            string avatar = Text(item, "Avatar");
            if (avatar.Length == 0) avatar = Text(item, "avatar");
            result.Add(new Artist(id, name.Length > 0 ? name : "歌手", avatar, ""));
        }
        return result.ToArray();
    }

    public async Task<string[]> GetSearchTipsAsync(string keyword, CancellationToken ct = default)
    {
        keyword = keyword.Trim();
        if (keyword.Length == 0) return Array.Empty<string>();

        var wire = GetWire();
        using var doc = await wire.RequestAsync(SearchTipsSpec(keyword), ct).ConfigureAwait(false);
        var root = doc.RootElement;
        var tips = new List<string>(8);
        if (root.TryGetProperty("data", out var groups) && groups.ValueKind == JsonValueKind.Array)
        {
            foreach (var group in groups.EnumerateArray())
            {
                if (!group.TryGetProperty("RecordDatas", out var records)
                    || records.ValueKind != JsonValueKind.Array) continue;
                foreach (var record in records.EnumerateArray())
                {
                    string hint = Text(record, "HintInfo").Trim();
                    if (hint.Length == 0 || tips.Contains(hint)) continue;
                    tips.Add(hint);
                    if (tips.Count >= 8) return tips.ToArray();
                }
            }
        }
        return tips.ToArray();
    }

    public async Task<string[]> GetHotSearchAsync(CancellationToken ct = default)
    {
        var wire = GetWire();
        using var doc = await wire.RequestAsync(HotSearchSpec(), ct).ConfigureAwait(false);
        var root = doc.RootElement;
        var words = new List<string>(8);
        if (root.TryGetProperty("data", out var data)
            && data.TryGetProperty("list", out var lists)
            && lists.ValueKind == JsonValueKind.Array)
        {
            foreach (var list in lists.EnumerateArray())
            {
                if (!list.TryGetProperty("keywords", out var keywords)
                    || keywords.ValueKind != JsonValueKind.Array) continue;
                foreach (var keyword in keywords.EnumerateArray())
                {
                    string word = Text(keyword, "keyword").Trim();
                    if (word.Length == 0 || words.Contains(word)) continue;
                    words.Add(word);
                    if (words.Count >= 8) return words.ToArray();
                }
            }
        }
        return words.ToArray();
    }

    public async Task<Song[]> GetPlaylistSongsAsync(Playlist playlist, CancellationToken ct = default)
    {
        var wire = GetWire();
        var songs = new List<Song>();
        const int pageSize = 300;
        int begin = 0;
        int total = -1;
        for (int page = 0; page < 200; page++)
        {
            ct.ThrowIfCancellationRequested();
            using var doc = await wire.RequestAsync(PlaylistSongsSpec(playlist.Id, begin, pageSize), ct)
                .ConfigureAwait(false);
            var root = doc.RootElement;
            if (!root.TryGetProperty("data", out var data)
                || !data.TryGetProperty("songs", out var list)
                || list.ValueKind != JsonValueKind.Array)
            {
                if (page == 0) throw new BackendException(Failure(root, "获取歌单歌曲失败"));
                break;
            }

            int count = list.GetArrayLength();
            if (data.TryGetProperty("count", out var totalValue) && totalValue.TryGetInt32(out int declared))
                total = declared;
            foreach (var item in list.EnumerateArray())
            {
                var song = MapPlaylistSong(item);
                if (song.Source.Length > 0) songs.Add(song);
            }
            if (count == 0) break;
            begin += count;
            if (total >= 0 ? begin >= total : count < pageSize) break;
        }
        return songs.ToArray();
    }

    public async Task<string?> GetPlaylistCoverAsync(Playlist playlist, CancellationToken ct = default)
    {
        if (playlist.Covers.Length > 0) return playlist.Covers[0];
        var wire = GetWire();
        try
        {
            using var doc = await wire.RequestAsync(PlaylistSongsSpec(playlist.Id, 0, 10), ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (!root.TryGetProperty("data", out var data)
                || !data.TryGetProperty("songs", out var list)
                || list.ValueKind != JsonValueKind.Array)
                return null;
            foreach (var item in list.EnumerateArray())
            {
                string cover = MapPlaylistSong(item).Cover;
                if (cover.Length > 0) return cover;
            }
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Kugou] playlist cover skipped: {ex.Message}");
            return null;
        }
    }

    public async Task<bool> SetLikedAsync(Song song, bool liked, CancellationToken ct = default)
    {
        string hash = song.Source.Trim();
        if (hash.Length == 0) throw new BackendException("这首歌没有在线音频标识，无法收藏");

        KugouWireSession wire;
        string likeListId;
        lock (_stateGate)
        {
            wire = RequireLoginLocked();
            likeListId = _likeListId;
        }

        if (liked)
        {
            WireRequest request;
            lock (_stateGate)
            {
                EnsureSessionLocked(wire);
                request = AddToPlaylistSpec(likeListId, song);
            }
            using var doc = await wire.RequestAsync(request, ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (Status(root) != 1) throw new BackendException(Failure(root, "收藏失败"));
            long addedId = 0;
            if (root.TryGetProperty("data", out var data)
                && data.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in info.EnumerateArray())
                {
                    if (!string.Equals(Text(item, "hash"), hash, StringComparison.OrdinalIgnoreCase)) continue;
                    long id = LongNumber(item, "fileid");
                    if (id > 0) addedId = id;
                }
            }
            lock (_stateGate)
            {
                if (ReferenceEquals(_wire, wire))
                {
                    if (addedId > 0) _likeFileIds[hash] = addedId;
                    _stateVersion++;
                }
            }
            return true;
        }

        long fileId = 0;
        lock (_stateGate)
        {
            EnsureSessionLocked(wire);
            _likeFileIds.TryGetValue(hash, out fileId);
        }
        if (fileId <= 0)
        {
            await FetchLikedSongsAsync(ct).ConfigureAwait(false);
            lock (_stateGate)
            {
                EnsureSessionLocked(wire);
                _likeFileIds.TryGetValue(hash, out fileId);
            }
        }
        if (fileId <= 0) return false;

        WireRequest removeRequest;
        lock (_stateGate)
        {
            EnsureSessionLocked(wire);
            removeRequest = RemoveFromPlaylistSpec(likeListId, fileId);
        }
        using (var doc = await wire.RequestAsync(removeRequest, ct).ConfigureAwait(false))
        {
            var root = doc.RootElement;
            if (Status(root) != 1) throw new BackendException(Failure(root, "取消收藏失败"));
        }
        lock (_stateGate)
        {
            if (ReferenceEquals(_wire, wire))
            {
                _likeFileIds.Remove(hash);
                _stateVersion++;
            }
        }
        return false;
    }

    public async Task<Playlist?> CreatePlaylistAsync(string name, CancellationToken ct = default)
    {
        name = name.Trim();
        if (name.Length == 0) throw new BackendException("请输入歌单名称");

        WireRequest request;
        KugouWireSession wire;
        lock (_stateGate)
        {
            wire = RequireLoginLocked();
            request = CreatePlaylistSpec(name);
        }
        string newListId = "", newGid = "", newGlobal = "";
        using (var doc = await wire.RequestAsync(request, ct).ConfigureAwait(false))
        {
            var root = doc.RootElement;
            if (Status(root) != 1) throw new BackendException(Failure(root, "新建歌单失败"));
            if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
            {
                newListId = Text(data, "listid");
                newGid = Text(data, "list_create_gid");
                newGlobal = Text(data, "global_collection_id");
            }
        }

        Playlist[] refreshed = [];
        try
        {
            refreshed = await FetchUserPlaylistsAsync(ct).ConfigureAwait(false);
        }
        catch (BackendException ex)
        {
            Console.Error.WriteLine($"[Kugou] refresh after create failed: {ex.Message}");
        }

        Playlist? created = null;
        foreach (var p in refreshed)
            if (string.Equals(p.Name, name, StringComparison.Ordinal)) created = p;

        if (created is null)
        {
            string id = newGid.Length > 0 ? newGid : newGlobal;
            if (id.Length == 0) return null;
            if (newListId.Length > 0)
            {
                lock (_stateGate)
                {
                    if (ReferenceEquals(_wire, wire))
                    {
                        _playlistListIds[id] = newListId;
                        _stateVersion++;
                    }
                }
            }
            created = new Playlist(id, name, "我", 0, 0, [], [], []);
        }
        return created;
    }

    public async Task AddSongToPlaylistAsync(Playlist playlist, Song song, CancellationToken ct = default)
    {
        string hash = song.Source.Trim();
        if (hash.Length == 0) throw new BackendException("这首歌没有在线音频标识，无法添加到歌单");

        KugouWireSession wire;
        lock (_stateGate)
        {
            wire = RequireLoginLocked();
        }
        string listId = await ResolveListIdAsync(playlist, ct).ConfigureAwait(false);
        bool isLike;
        WireRequest request;
        lock (_stateGate)
        {
            EnsureSessionLocked(wire);
            isLike = listId == _likeListId;
            request = AddToPlaylistSpec(listId, song);
        }
        using var doc = await wire.RequestAsync(request, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (Status(root) != 1) throw new BackendException(Failure(root, "添加到歌单失败"));
        if (isLike)
        {
            lock (_stateGate)
            {
                if (ReferenceEquals(_wire, wire))
                {
                    ReadAddedFileIds(root, hash);
                    _stateVersion++;
                }
            }
        }
    }

    public async Task RemoveSongFromPlaylistAsync(Playlist playlist, Song song, CancellationToken ct = default)
    {
        string hash = song.Source.Trim();
        if (hash.Length == 0) throw new BackendException("这首歌没有在线音频标识，无法从歌单移除");

        KugouWireSession wire;
        lock (_stateGate)
        {
            wire = RequireLoginLocked();
        }
        string listId = await ResolveListIdAsync(playlist, ct).ConfigureAwait(false);
        bool isLike;
        lock (_stateGate)
        {
            EnsureSessionLocked(wire);
            isLike = listId == _likeListId;
        }
        long fileId = 0;
        if (isLike)
        {
            lock (_stateGate)
            {
                EnsureSessionLocked(wire);
                _likeFileIds.TryGetValue(hash, out fileId);
            }
            if (fileId <= 0)
            {
                await FetchLikedSongsAsync(ct).ConfigureAwait(false);
                lock (_stateGate)
                {
                    EnsureSessionLocked(wire);
                    _likeFileIds.TryGetValue(hash, out fileId);
                }
            }
        }
        if (fileId <= 0) fileId = await FindPlaylistFileIdAsync(wire, playlist.Id, hash, ct).ConfigureAwait(false);
        if (fileId <= 0) throw new BackendException("这首歌不在该歌单里");

        WireRequest request;
        lock (_stateGate)
        {
            EnsureSessionLocked(wire);
            request = RemoveFromPlaylistSpec(listId, fileId);
        }
        using (var doc = await wire.RequestAsync(request, ct).ConfigureAwait(false))
        {
            var root = doc.RootElement;
            if (Status(root) != 1) throw new BackendException(Failure(root, "从歌单移除失败"));
        }
        if (isLike)
        {
            lock (_stateGate)
            {
                if (ReferenceEquals(_wire, wire))
                {
                    _likeFileIds.Remove(hash);
                    _stateVersion++;
                }
            }
        }
    }

    public async Task<Playlist?> CollectPlaylistAsync(Playlist playlist, CancellationToken ct = default)
    {
        if (playlist.Id.Length == 0) throw new BackendException("这个歌单没有在线标识，无法收藏");
        WireRequest request;
        KugouWireSession wire;
        lock (_stateGate)
        {
            wire = RequireLoginLocked();
            request = CollectPlaylistSpec(playlist);
        }
        using (var doc = await wire.RequestAsync(request, ct).ConfigureAwait(false))
        {
            var root = doc.RootElement;
            if (Status(root) != 1) throw new BackendException(Failure(root, "收藏歌单失败"));
        }

        lock (_stateGate) EnsureSessionLocked(wire);
        Playlist[] refreshed = [];
        try
        {
            refreshed = await FetchUserPlaylistsAsync(ct).ConfigureAwait(false);
        }
        catch (BackendException ex)
        {
            Console.Error.WriteLine($"[Kugou] refresh after collect failed: {ex.Message}");
        }
        Playlist? collected = null;
        foreach (var p in refreshed)
            if (p.Id == playlist.Id) { collected = p; break; }
        if (collected is null)
            foreach (var p in refreshed)
                if (string.Equals(p.Name, playlist.Name, StringComparison.Ordinal)) { collected = p; break; }
        collected ??= new Playlist(playlist.Id, playlist.Name, "我", 0, 0, playlist.Tags, playlist.Covers, []);
        return collected;
    }

    public async Task UncollectPlaylistAsync(Playlist playlist, CancellationToken ct = default)
    {
        KugouWireSession wire;
        lock (_stateGate)
        {
            wire = RequireLoginLocked();
        }
        string listId = await ResolveOwnedListIdAsync(playlist, ct).ConfigureAwait(false);
        lock (_stateGate) EnsureSessionLocked(wire);
        using var doc = await wire.DeletePlaylistAsync(listId, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("status", out var statusValue)
            && statusValue.TryGetInt32(out int status) && status != 1)
        {
            throw new BackendException(Failure(root, "取消收藏歌单失败"));
        }
        lock (_stateGate)
        {
            if (ReferenceEquals(_wire, wire))
            {
                _playlistListIds.Remove(playlist.Id);
                _stateVersion++;
            }
        }
    }

    public async Task DeletePlaylistAsync(Playlist playlist, CancellationToken ct = default)
    {
        KugouWireSession wire;
        lock (_stateGate)
        {
            wire = RequireLoginLocked();
        }
        string listId = await ResolveOwnedListIdAsync(playlist, ct).ConfigureAwait(false);
        lock (_stateGate) EnsureSessionLocked(wire);
        using var doc = await wire.DeletePlaylistAsync(listId, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("status", out var statusValue)
            && statusValue.TryGetInt32(out int status) && status != 1)
        {
            throw new BackendException(Failure(root, "删除歌单失败"));
        }
        lock (_stateGate)
        {
            if (ReferenceEquals(_wire, wire))
            {
                _playlistListIds.Remove(playlist.Id);
                _stateVersion++;
            }
        }
    }

    private async Task<string> ResolveOwnedListIdAsync(Playlist playlist, CancellationToken ct)
    {
        lock (_stateGate)
        {
            if (_playlistListIds.TryGetValue(playlist.Id, out var listId) && listId.Length > 0) return listId;
        }
        var refreshed = await FetchUserPlaylistsAsync(ct).ConfigureAwait(false);
        lock (_stateGate)
        {
            if (_playlistListIds.TryGetValue(playlist.Id, out var listId) && listId.Length > 0) return listId;
            foreach (var p in refreshed)
                if (string.Equals(p.Name, playlist.Name, StringComparison.Ordinal)
                    && _playlistListIds.TryGetValue(p.Id, out listId) && listId.Length > 0)
                    return listId;
        }
        throw new BackendException("账号里找不到已收藏的歌单");
    }

    public async Task ReportPlayedAsync(Song song, DateTimeOffset playedAt, CancellationToken ct = default)
    {
        long mixId = ParseLong(song.MixSongId);
        if (mixId <= 0) mixId = ParseLong(song.Id);
        if (mixId <= 0) return;
        long ot = playedAt.ToUnixTimeSeconds();
        WireRequest request;
        KugouWireSession wire;
        lock (_stateGate)
        {
            if (_wire is not { } session || !HasSessionLocked) return;
            wire = session;
            request = UploadPlayHistorySpec(mixId, ot);
        }
        using var doc = await wire.RequestAsync(request, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (Status(root) != 1) throw new BackendException(Failure(root, "上传播放历史失败"));
    }

    public async Task<AlbumDetail> GetAlbumAsync(string albumId, CancellationToken ct = default)
    {
        var wire = GetWire();
        var album = await FetchAlbumInfoAsync(wire, albumId, ct).ConfigureAwait(false);
        var songs = new List<Song>();
        const int pageSize = 50;
        int total = -1;
        for (int page = 1; page <= 50; page++)
        {
            ct.ThrowIfCancellationRequested();
            using var doc = await wire.RequestAsync(AlbumSongsSpec(albumId, page, pageSize), ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (Status(root) != 1)
            {
                if (page == 1) throw new BackendException(Failure(root, "获取专辑歌曲失败"));
                break;
            }
            var data = root.TryGetProperty("data", out var dataProp) && dataProp.ValueKind == JsonValueKind.Object
                ? dataProp : root;
            if (!data.TryGetProperty("songs", out var list) || list.ValueKind != JsonValueKind.Array) break;
            int count = list.GetArrayLength();
            if (data.TryGetProperty("total", out var totalProp) && totalProp.TryGetInt32(out int declared))
                total = declared;
            foreach (var item in list.EnumerateArray())
            {
                var song = MapAlbumSong(item);
                if (song.Source.Length > 0) songs.Add(song);
            }
            if (count == 0) break;
            if (total >= 0 ? songs.Count >= total : count < pageSize) break;
        }
        if (album.ArtistId.Length == 0 && songs.Count > 0 && songs[0].ArtistId.Length > 0)
            album = album with { ArtistId = songs[0].ArtistId };
        return new AlbumDetail(album, songs.ToArray());
    }

    public async Task<ArtistDetail> GetArtistAsync(string artistId, CancellationToken ct = default)
    {
        var wire = GetWire();
        var artist = await FetchArtistInfoAsync(wire, artistId, ct).ConfigureAwait(false);
        var songsTask = FetchArtistSongsAsync(wire, artistId, artist.Name, ct);
        var albumsTask = FetchArtistAlbumsAsync(wire, artistId, artist.Name, ct);
        await Task.WhenAll(songsTask, albumsTask).ConfigureAwait(false);
        var songs = await songsTask.ConfigureAwait(false);
        var albums = await albumsTask.ConfigureAwait(false);
        if (artist.Avatar.Length == 0 && songs.Count > 0 && songs[0].Cover.Length > 0)
            artist = artist with { Avatar = songs[0].Cover };
        return new ArtistDetail(artist, songs.ToArray(), albums.ToArray());
    }

    private static async Task<List<Song>> FetchArtistSongsAsync(KugouWireSession wire, string artistId,
        string artistName, CancellationToken ct)
    {
        var songs = new List<Song>();
        const int songPageSize = 100;
        for (int page = 1; page <= 10; page++)
        {
            ct.ThrowIfCancellationRequested();
            using var doc = await wire.RequestAsync(
                ArtistSongsSpec(artistId, page, songPageSize, wire.Mid), ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (Status(root) != 1)
            {
                if (page == 1) throw new BackendException(Failure(root, "获取歌手歌曲失败"));
                break;
            }
            if (!TryArtistPayload(root, out var list, out int total)) break;
            int count = list.GetArrayLength();
            foreach (var item in list.EnumerateArray())
            {
                var song = MapArtistSong(item, artistId, artistName);
                if (song.Source.Length > 0) songs.Add(song);
            }
            if (count == 0) break;
            if (total >= 0 ? songs.Count >= total : count < songPageSize) break;
        }
        return songs;
    }

    private static async Task<List<Album>> FetchArtistAlbumsAsync(KugouWireSession wire, string artistId,
        string artistName, CancellationToken ct)
    {
        var albums = new List<Album>();
        const int albumPageSize = 50;
        for (int page = 1; page <= 4; page++)
        {
            ct.ThrowIfCancellationRequested();
            using var doc = await wire.RequestAsync(
                ArtistAlbumsSpec(artistId, page, albumPageSize), ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (Status(root) != 1)
            {
                if (page == 1) throw new BackendException(Failure(root, "获取歌手专辑失败"));
                break;
            }
            if (!TryArtistPayload(root, out var list, out int total)) break;
            int count = list.GetArrayLength();
            foreach (var item in list.EnumerateArray())
            {
                var album = MapArtistAlbum(item, artistId, artistName);
                if (album.Id.Length > 0) albums.Add(album);
            }
            if (count == 0) break;
            if (total >= 0 ? albums.Count >= total : count < albumPageSize) break;
        }
        return albums;
    }

    private static bool TryArtistPayload(JsonElement root, out JsonElement list, out int total)
    {
        list = default;
        total = -1;
        var data = root.TryGetProperty("data", out var dataProp) ? dataProp : root;
        if (data.ValueKind == JsonValueKind.Object)
        {
            if (data.TryGetProperty("total", out var totalProp) && totalProp.TryGetInt32(out int declared)) total = declared;
            if (data.TryGetProperty("data", out var inner) && inner.ValueKind == JsonValueKind.Array) { list = inner; return true; }
            if (data.TryGetProperty("songs", out var songs) && songs.ValueKind == JsonValueKind.Array) { list = songs; return true; }
            if (data.TryGetProperty("albums", out var albums) && albums.ValueKind == JsonValueKind.Array) { list = albums; return true; }
            if (data.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Array) { list = info; return true; }
        }
        else if (data.ValueKind == JsonValueKind.Array)
        {
            list = data;
            return true;
        }
        return false;
    }

    private async Task<Artist> FetchArtistInfoAsync(KugouWireSession wire, string artistId, CancellationToken ct)
    {
        using var doc = await wire.RequestAsync(ArtistInfoSpec(artistId), ct).ConfigureAwait(false);
        var root = doc.RootElement;
        var data = root.TryGetProperty("data", out var dataProp) && dataProp.ValueKind == JsonValueKind.Object ? dataProp : root;
        string name = Text(data, "author_name");
        string avatar = Text(data, "sizable_avatar");
        if (avatar.Length == 0) avatar = Text(data, "avatar");
        if (avatar.Length == 0) avatar = Text(data, "cover");
        return new Artist(artistId, name.Length > 0 ? name : "歌手", avatar.Replace("{size}", "400"), Text(data, "birthday"));
    }

    private static Song MapArtistSong(JsonElement item, string artistId, string fallbackArtist)
    {
        string hash = FirstNonEmpty(Text(item, "hash"), Text(item, "hash_128"));
        string title = Text(item, "audio_name");
        if (title.Length == 0) title = Text(item, "songname");
        string artist = Text(item, "author_name");
        if (artist.Length == 0) artist = fallbackArtist;
        string albumId = Text(item, "album_id");
        string albumName = Text(item, "album_name");
        string mixId = Text(item, "album_audio_id");
        if (mixId.Length == 0) mixId = Text(item, "mixsongid");
        string id = mixId.Length > 0 ? mixId : hash;
        int duration = Number(item, "timelength") / 1000;
        if (duration <= 0) duration = Number(item, "timelen") / 1000;
        if (duration <= 0) duration = Number(item, "duration");
        if (duration > 10_000) duration /= 1000;
        string cover = Text(item, "trans_param", "union_cover");
        if (cover.Length == 0) cover = Text(item, "cover");
        cover = cover.Replace("{size}", "400");
        string quality = "128K";
        if (Text(item, "hash_flac").Length > 0) quality = "FLAC";
        else if (Text(item, "hash_320").Length > 0) quality = "320K";
        bool vip = Number(item, "privilege") is 1 or 10;
        return new Song(id, title.Length > 0 ? title : "未知歌曲", artist, albumName, duration, cover,
            quality, "", "", 0, vip, hash, albumId, mixId, artistId);
    }

    private static Album MapArtistAlbum(JsonElement item, string artistId, string fallbackArtist)
    {
        string id = Text(item, "album_id");
        string name = Text(item, "album_name");
        string artist = Text(item, "author_name");
        if (artist.Length == 0 && item.TryGetProperty("authors", out var authors)
            && authors.ValueKind == JsonValueKind.Array && authors.GetArrayLength() > 0)
            artist = Text(authors[0], "author_name");
        if (artist.Length == 0) artist = fallbackArtist;
        string albumArtistId = artistId;
        if (item.TryGetProperty("authors", out var arr) && arr.ValueKind == JsonValueKind.Array && arr.GetArrayLength() > 0)
        {
            string aid = Text(arr[0], "author_id");
            if (aid.Length > 0) albumArtistId = aid;
        }
        string cover = Text(item, "sizable_cover");
        if (cover.Length == 0) cover = Text(item, "cover");
        return new Album(id, name.Length > 0 ? name : "专辑", artist, albumArtistId,
            cover.Replace("{size}", "400"), Text(item, "intro"), Text(item, "publish_date"));
    }

    public async Task CollectAlbumAsync(Album album, CancellationToken ct = default)
    {
        if (album.Id.Length == 0) throw new BackendException("这个专辑没有在线标识，无法收藏");
        WireRequest request;
        KugouWireSession wire;
        lock (_stateGate)
        {
            wire = RequireLoginLocked();
            request = CollectAlbumSpec(album);
        }
        using (var doc = await wire.RequestAsync(request, ct).ConfigureAwait(false))
        {
            var root = doc.RootElement;
            if (Status(root) != 1) throw new BackendException(Failure(root, "收藏专辑失败"));
        }
        lock (_stateGate) EnsureSessionLocked(wire);
        try
        {
            await FetchUserPlaylistsAsync(ct).ConfigureAwait(false);
        }
        catch (BackendException ex)
        {
            Console.Error.WriteLine($"[Kugou] refresh after collect album failed: {ex.Message}");
        }
    }

    public async Task UncollectAlbumAsync(Album album, CancellationToken ct = default)
    {
        KugouWireSession wire;
        lock (_stateGate)
        {
            wire = RequireLoginLocked();
        }
        string listId = await ResolveCollectedAlbumListIdAsync(album, ct).ConfigureAwait(false);
        lock (_stateGate) EnsureSessionLocked(wire);
        using var doc = await wire.DeletePlaylistAsync(listId, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("status", out var statusValue)
            && statusValue.TryGetInt32(out int status) && status != 1)
        {
            throw new BackendException(Failure(root, "取消收藏专辑失败"));
        }
        lock (_stateGate)
        {
            if (ReferenceEquals(_wire, wire))
            {
                _collectedAlbumListIds.Remove(album.Id);
                if (album.Name.Length > 0) _collectedAlbumNames.Remove(album.Name);
                _stateVersion++;
            }
        }
    }

    private async Task<string> ResolveCollectedAlbumListIdAsync(Album album, CancellationToken ct)
    {
        lock (_stateGate)
        {
            if (_collectedAlbumListIds.TryGetValue(album.Id, out var listId) && listId.Length > 0) return listId;
        }
        await FetchUserPlaylistsAsync(ct).ConfigureAwait(false);
        lock (_stateGate)
        {
            if (_collectedAlbumListIds.TryGetValue(album.Id, out var listId) && listId.Length > 0) return listId;
            if (album.Name.Length > 0 && _collectedAlbumNames.TryGetValue(album.Name, out listId) && listId.Length > 0)
                return listId;
        }
        throw new BackendException("账号里找不到已收藏的专辑");
    }

    private async Task<Album> FetchAlbumInfoAsync(KugouWireSession wire, string albumId, CancellationToken ct)
    {
        using var doc = await wire.RequestAsync(AlbumInfoSpec(albumId), ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (Status(root) != 1) throw new BackendException(Failure(root, "获取专辑信息失败"));
        JsonElement data = root.TryGetProperty("data", out var dataProp) ? dataProp : root;
        if (data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0) data = data[0];
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("album_info", out var inner)
            && inner.ValueKind == JsonValueKind.Object) data = inner;

        string name = Text(data, "album_name");
        string artist = Text(data, "author_name");
        string artistId = Text(data, "author_id");
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("authors", out var authors)
            && authors.ValueKind == JsonValueKind.Array && authors.GetArrayLength() > 0)
        {
            if (artist.Length == 0) artist = Text(authors[0], "author_name");
            if (artistId.Length == 0) artistId = Text(authors[0], "author_id");
        }
        if (artistId.Length == 0) artistId = FirstSingerId(data, "authors");
        string cover = Text(data, "sizable_cover");
        if (cover.Length == 0) cover = Text(data, "cover");
        string id = Text(data, "album_id");
        if (id.Length == 0) id = albumId;
        return new Album(id, name.Length > 0 ? name : "专辑", artist, artistId,
            cover.Replace("{size}", "400"), Text(data, "intro"), Text(data, "publish_date"));
    }

    private static Song MapAlbumSong(JsonElement item)
    {
        JsonElement baseInfo = item.TryGetProperty("base", out var b) && b.ValueKind == JsonValueKind.Object ? b : item;
        JsonElement audio = item.TryGetProperty("audio_info", out var a) && a.ValueKind == JsonValueKind.Object ? a : default;
        JsonElement album = item.TryGetProperty("album_info", out var al) && al.ValueKind == JsonValueKind.Object ? al : default;

        string hash = FirstNonEmpty(Text(audio, "hash"), Text(baseInfo, "hash"), Text(audio, "hash_128"));
        string title = Text(baseInfo, "audio_name");
        if (title.Length == 0) title = Text(item, "audio_name");
        string artist = Text(baseInfo, "author_name");
        if (artist.Length == 0) artist = Text(item, "author_name");
        string artistId = FirstSingerId(item, "authors");
        if (artistId.Length == 0) artistId = Text(baseInfo, "author_id");
        string albumId = Text(baseInfo, "album_id");
        if (albumId.Length == 0) albumId = Text(item, "album_id");
        string albumName = Text(album, "album_name");
        if (albumName.Length == 0) albumName = Text(item, "album_name");
        string cover = Text(album, "cover");
        if (cover.Length == 0) cover = Text(album, "sizable_cover");
        if (cover.Length == 0) cover = Text(item, "cover");
        cover = cover.Replace("{size}", "400");

        string mixId = Text(item, "album_audio_id");
        if (mixId.Length == 0) mixId = Text(baseInfo, "album_audio_id");
        if (mixId.Length == 0) mixId = Text(item, "mixsongid");
        if (mixId.Length == 0) mixId = Text(baseInfo, "mixsongid");
        string id = mixId.Length > 0 ? mixId : hash;

        int duration = Number(audio, "duration") / 1000;
        if (duration <= 0) duration = Number(item, "timelen") / 1000;
        if (duration <= 0) duration = Number(item, "duration");
        if (duration > 10_000) duration /= 1000;

        string quality = "128K";
        if (Text(audio, "hash_flac").Length > 0) quality = "FLAC";
        else if (Text(audio, "hash_320").Length > 0) quality = "320K";
        bool vip = Number(item, "privilege") is 1 or 10;
        return new Song(id, title.Length > 0 ? title : "未知歌曲", artist, albumName, duration, cover,
            quality, "", "", 0, vip, hash, albumId, mixId, artistId);
    }

    private static string FirstSingerId(JsonElement item, string arrayName)
    {
        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty(arrayName, out var arr)
            || arr.ValueKind != JsonValueKind.Array) return "";
        foreach (var singer in arr.EnumerateArray())
        {
            string id = Text(singer, "id");
            if (id.Length == 0) id = Text(singer, "author_id");
            if (id.Length == 0) id = Text(singer, "singerid");
            if (id.Length > 0 && id != "0") return id;
        }
        return "";
    }

    private static long ParseLong(string text)
        => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) ? value : 0;

    private async Task<HistoryEntry[]> FetchCloudHistoryAsync(KugouWireSession wire, CancellationToken ct)
    {
        var entries = new List<HistoryEntry>();
        string? bp = null;
        for (int page = 0; page < 10 && entries.Count < 200; page++)
        {
            ct.ThrowIfCancellationRequested();
            WireRequest request;
            lock (_stateGate)
            {
                EnsureSessionLocked(wire);
                request = CloudHistorySpec(bp);
            }
            using var doc = await wire.RequestAsync(request, ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (Status(root) != 1)
            {
                if (page == 0) throw new BackendException(Failure(root, "获取云端播放历史失败"));
                break;
            }
            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) break;
            string nextBp = Text(data, "bp");
            bool hasMore = BoolFlag(data, "has_more") ?? !string.IsNullOrEmpty(nextBp);
            JsonElement list;
            if (!data.TryGetProperty("songs", out list) || list.ValueKind != JsonValueKind.Array)
                if (!data.TryGetProperty("list", out list) || list.ValueKind != JsonValueKind.Array)
                    break;
            int count = list.GetArrayLength();
            if (count == 0) break;
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var entry = MapCloudHistoryEntry(item);
                if (entry.Song.Id.Length == 0) continue;
                entries.Add(entry);
            }
            if (!hasMore || nextBp.Length == 0 || string.Equals(nextBp, bp, StringComparison.Ordinal)) break;
            bp = nextBp;
        }
        return entries.ToArray();
    }

    private HistoryEntry MapCloudHistoryEntry(JsonElement record)
    {
        JsonElement info = record;
        if (record.TryGetProperty("info", out var infoProp) && infoProp.ValueKind == JsonValueKind.Object) info = infoProp;
        JsonElement audio = default, album = default;
        if (info.TryGetProperty("audio_info", out var audioProp) && audioProp.ValueKind == JsonValueKind.Object) audio = audioProp;
        if (info.TryGetProperty("albuminfo", out var albumProp) && albumProp.ValueKind == JsonValueKind.Object) album = albumProp;
        else if (info.TryGetProperty("album_info", out var albumProp2) && albumProp2.ValueKind == JsonValueKind.Object) album = albumProp2;

        string rawName = Text(info, "songname");
        if (rawName.Length == 0) rawName = Text(info, "name");
        if (rawName.Length == 0) rawName = Text(info, "filename");
        if (rawName.Length == 0 && audio.ValueKind == JsonValueKind.Object) rawName = Text(audio, "songname");

        string artist = "";
        if (info.TryGetProperty("singerinfo", out var singers) && singers.ValueKind == JsonValueKind.Array && singers.GetArrayLength() > 0)
            artist = Text(singers[0], "name");
        if (artist.Length == 0) artist = Text(info, "author_name");
        if (artist.Length == 0) artist = Text(info, "singername");

        string title = rawName;
        int dash = rawName.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0)
        {
            if (artist.Length == 0) artist = rawName[..dash].Trim();
            title = rawName[(dash + 3)..].Trim();
        }

        string hash = Text(info, "hash");
        if (hash.Length == 0 && audio.ValueKind == JsonValueKind.Object) hash = Text(audio, "hash_128");
        if (hash.Length == 0 && audio.ValueKind == JsonValueKind.Object) hash = Text(audio, "hash");

        string albumName = Text(info, "album_name");
        if (albumName.Length == 0 && album.ValueKind == JsonValueKind.Object) albumName = Text(album, "name");
        string albumId = Text(info, "album_id");
        if (albumId.Length == 0 && album.ValueKind == JsonValueKind.Object) albumId = Text(album, "id");

        string cover = Text(info, "cover");
        if (cover.Length == 0) cover = Text(info, "pic");
        if (cover.Length == 0) cover = Text(info, "sizable_cover");
        if (cover.Length == 0 && album.ValueKind == JsonValueKind.Object) cover = Text(album, "sizable_cover");
        if (cover.Length == 0) cover = Text(info, "trans_param", "union_cover");
        cover = cover.Replace("{size}", "400");

        long mxid = LongNumber(record, "mxid");
        if (mxid <= 0) mxid = LongNumber(record, "mixsongid");
        if (mxid <= 0) mxid = LongNumber(info, "mixsongid");
        if (mxid <= 0) mxid = LongNumber(info, "MixSongID");
        if (mxid <= 0) mxid = LongNumber(info, "album_audio_id");
        string mixId = mxid > 0 ? mxid.ToString(CultureInfo.InvariantCulture) : "";

        long durationMs = LongNumber(info, "timelen");
        if (durationMs <= 0 && audio.ValueKind == JsonValueKind.Object) durationMs = LongNumber(audio, "timelength_128");
        if (durationMs <= 0) durationMs = LongNumber(audio, "timelen");
        int duration;
        if (durationMs > 0) duration = (int)(durationMs / 1000);
        else
        {
            duration = Number(info, "duration");
            if (duration > 10_000) duration /= 1000;
        }

        string quality = "128K";
        if (Text(info, "hash_flac").Length > 0 || Text(audio, "hash_flac").Length > 0) quality = "FLAC";
        else if (Text(info, "hash_320").Length > 0 || Text(audio, "hash_320").Length > 0) quality = "320K";

        string id = mixId.Length > 0 ? mixId : hash;
        string cloudArtistId = FirstSingerId(info, "singerinfo");
        if (cloudArtistId.Length == 0) cloudArtistId = FirstSingerId(info, "authors");
        var song = new Song(id, title.Length > 0 ? title : "未知歌曲", artist, albumName, duration, cover,
            quality, "", "", 0, Number(info, "privilege") is 1 or 10, hash, albumId, mixId, cloudArtistId);

        long ot = LongNumber(record, "ot");
        if (ot <= 0) ot = LongNumber(record, "play_time");
        if (ot <= 0) ot = LongNumber(record, "last_play_time");
        if (ot > 100_000_000_000) ot /= 1000;
        var playedAt = ot > 0 ? DateTimeOffset.FromUnixTimeSeconds(ot) : DateTimeOffset.Now;
        return new HistoryEntry(song, playedAt);
    }

    private static bool? BoolFlag(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => value.TryGetInt32(out int n) && n != 0,
            JsonValueKind.String when bool.TryParse(value.GetString(), out bool b) => b,
            JsonValueKind.String when int.TryParse(value.GetString(), out int n) => n != 0,
            _ => null,
        };
    }

    private async Task<string> ResolveListIdAsync(Playlist playlist, CancellationToken ct)
    {
        lock (_stateGate)
        {
            if (_playlistListIds.TryGetValue(playlist.Id, out var listId) && listId.Length > 0) return listId;
            if (playlist.Name == "我喜欢" && _likeListId.Length > 0) return _likeListId;
            if (!HasSessionLocked) throw new BackendException("请先登录");
        }
        await FetchUserPlaylistsAsync(ct).ConfigureAwait(false);
        lock (_stateGate)
        {
            if (_playlistListIds.TryGetValue(playlist.Id, out var listId) && listId.Length > 0) return listId;
            if (playlist.Name == "我喜欢" && _likeListId.Length > 0) return _likeListId;
        }
        throw new BackendException("找不到歌单信息，请重新加载后重试");
    }

    private async Task<long> FindPlaylistFileIdAsync(KugouWireSession wire, string collectionId, string hash,
        CancellationToken ct)
    {
        const int pageSize = 300;
        int begin = 0, total = -1;
        for (int page = 0; page < 200; page++)
        {
            ct.ThrowIfCancellationRequested();
            using var doc = await wire.RequestAsync(PlaylistSongsSpec(collectionId, begin, pageSize), ct)
                .ConfigureAwait(false);
            var root = doc.RootElement;
            if (!root.TryGetProperty("data", out var data)
                || !data.TryGetProperty("songs", out var list)
                || list.ValueKind != JsonValueKind.Array) break;
            int count = list.GetArrayLength();
            if (data.TryGetProperty("count", out var totalValue) && totalValue.TryGetInt32(out int declared))
                total = declared;
            foreach (var item in list.EnumerateArray())
            {
                if (!string.Equals(Text(item, "hash"), hash, StringComparison.OrdinalIgnoreCase)) continue;
                long fileId = LongNumber(item, "fileid");
                if (fileId > 0) return fileId;
            }
            if (count == 0) break;
            begin += count;
            if (total >= 0 ? begin >= total : count < pageSize) break;
        }
        return 0;
    }

    private void ReadAddedFileIds(JsonElement root, string hash)
    {
        if (!root.TryGetProperty("data", out var data)
            || !data.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Array) return;
        foreach (var item in info.EnumerateArray())
        {
            if (!string.Equals(Text(item, "hash"), hash, StringComparison.OrdinalIgnoreCase)) continue;
            long addedId = LongNumber(item, "fileid");
            if (addedId > 0) _likeFileIds[hash] = addedId;
        }
    }

    private async Task<Playlist[]> FetchPlaylistsAsync(KugouWireSession wire, CancellationToken ct)
    {
        WireRequest request;
        lock (_stateGate) request = SpecialSpec(wire);
        using var doc = await wire.RequestAsync(request, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (!root.TryGetProperty("data", out var data)
            || !data.TryGetProperty("special_list", out var list)
            || list.ValueKind != JsonValueKind.Array) return [];

        var playlists = new List<Playlist>(list.GetArrayLength());
        foreach (var item in list.EnumerateArray())
        {
            var playlist = MapPlaylist(item);
            if (playlist.Id.Length > 0) playlists.Add(playlist);
        }
        return playlists.ToArray();
    }

    private async Task<Playlist[]> FetchUserPlaylistsAsync(CancellationToken ct)
    {
        await _accountStateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            KugouWireSession wire;
            long version;
            string likeListId, likeCollectionId;
            lock (_stateGate)
            {
                wire = RequireLoginLocked();
                version = _stateVersion;
                likeListId = _likeListId;
                likeCollectionId = _likeCollectionId;
            }
            var playlists = new List<Playlist>();
            var playlistListIds = new Dictionary<string, string>(StringComparer.Ordinal);
            var collectedAlbumListIds = new Dictionary<string, string>(StringComparer.Ordinal);
            var collectedAlbumNames = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int page = 1; page <= 20; page++)
            {
                ct.ThrowIfCancellationRequested();
                WireRequest request;
                lock (_stateGate)
                {
                    EnsureSessionLocked(wire);
                    request = UserPlaylistsSpec(page, 100);
                }
                using var doc = await wire.RequestAsync(request, ct).ConfigureAwait(false);
                var root = doc.RootElement;
                if (Status(root) != 1)
                    throw new BackendException(Failure(root, "获取我的歌单失败"));
                if (!root.TryGetProperty("data", out var data)
                    || !data.TryGetProperty("info", out var list)
                    || list.ValueKind != JsonValueKind.Array) break;

                int count = list.GetArrayLength();
                foreach (var item in list.EnumerateArray())
                {
                    string listId = Text(item, "listid");
                    string gid = Text(item, "list_create_gid");
                    string globalId = Text(item, "global_collection_id");
                    string name = Text(item, "name");
                    int isDefault = Number(item, "is_def");
                    if (isDefault == 2 || listId == "2" || name == "我喜欢")
                    {
                        if (listId.Length > 0) likeListId = listId;
                        string likeGid = gid.Length > 0 ? gid : globalId;
                        if (likeGid.Length > 0) likeCollectionId = likeGid;
                    }
                    if (isDefault == 1) continue;

                    if (isDefault == 0 && gid.Length == 0)
                    {
                        string albumId = Text(item, "musiclib_id");
                        if (ParseLong(albumId) <= 0) albumId = Text(item, "list_create_listid");
                        if (listId.Length > 0)
                        {
                            if (ParseLong(albumId) > 0) collectedAlbumListIds[albumId] = listId;
                            if (name.Length > 0) collectedAlbumNames[name] = listId;
                        }
                        continue;
                    }

                    string id = gid.Length > 0 ? gid : globalId;
                    if (id.Length == 0) continue;
                    if (listId.Length > 0) playlistListIds[id] = listId;
                    string cover = Text(item, "pic");
                    if (cover.Length == 0) cover = Text(item, "cover");
                    if (cover.Length == 0) cover = Text(item, "img");
                    if (cover.Length == 0) cover = Text(item, "sizable_cover");
                    cover = cover.Replace("{size}", "400");
                    string owner = Text(item, "list_create_username");
                    if (owner.Length == 0) owner = "我";
                    string display = isDefault == 2 ? "我喜欢" : name.Length > 0 ? name : "未命名歌单";
                    playlists.Add(new Playlist(id, display, owner, 0, 0, [], cover.Length > 0 ? [cover] : [], []));
                }
                if (count < 100) break;
            }
            lock (_stateGate)
            {
                if (ReferenceEquals(_wire, wire) && version == _stateVersion)
                {
                    _likeListId = likeListId;
                    _likeCollectionId = likeCollectionId;
                    _playlistListIds.Clear();
                    foreach (var pair in playlistListIds) _playlistListIds[pair.Key] = pair.Value;
                    _collectedAlbumListIds.Clear();
                    foreach (var pair in collectedAlbumListIds) _collectedAlbumListIds[pair.Key] = pair.Value;
                    _collectedAlbumNames.Clear();
                    foreach (var pair in collectedAlbumNames) _collectedAlbumNames[pair.Key] = pair.Value;
                    _stateVersion++;
                }
            }
            return playlists.ToArray();
        }
        finally
        {
            _accountStateGate.Release();
        }
    }

    private async Task<string[]> FetchLikedSongsAsync(CancellationToken ct)
    {
        await _accountStateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            KugouWireSession wire;
            long version;
            string collectionId;
            lock (_stateGate)
            {
                wire = RequireLoginLocked();
                version = _stateVersion;
                collectionId = _likeCollectionId;
            }
            if (collectionId.Length == 0)
            {
                lock (_stateGate)
                {
                    if (ReferenceEquals(_wire, wire) && version == _stateVersion)
                    {
                        _likeFileIds.Clear();
                        _stateVersion++;
                    }
                }
                return [];
            }

            var hashes = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var fileIds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            const int pageSize = 300;
            int begin = 0;
            int total = -1;
            for (int page = 0; page < 200; page++)
            {
                ct.ThrowIfCancellationRequested();
                lock (_stateGate) EnsureSessionLocked(wire);
                using var doc = await wire.RequestAsync(
                    PlaylistSongsSpec(collectionId, begin, pageSize), ct).ConfigureAwait(false);
                var root = doc.RootElement;
                if (!root.TryGetProperty("data", out var data)
                    || !data.TryGetProperty("songs", out var list)
                    || list.ValueKind != JsonValueKind.Array)
                {
                    if (page == 0) throw new BackendException(Failure(root, "获取我喜欢失败"));
                    break;
                }

                int count = list.GetArrayLength();
                if (data.TryGetProperty("count", out var totalValue) && totalValue.TryGetInt32(out int declared))
                    total = declared;
                foreach (var item in list.EnumerateArray())
                {
                    string hash = Text(item, "hash").Trim();
                    if (hash.Length == 0) continue;
                    if (seen.Add(hash)) hashes.Add(hash);
                    long fileId = LongNumber(item, "fileid");
                    if (fileId > 0) fileIds[hash] = fileId;
                }
                if (count == 0) break;
                begin += count;
                if (total >= 0 ? begin >= total : count < pageSize) break;
            }
            lock (_stateGate)
            {
                if (ReferenceEquals(_wire, wire) && version == _stateVersion)
                {
                    _likeFileIds.Clear();
                    foreach (var pair in fileIds) _likeFileIds[pair.Key] = pair.Value;
                    _stateVersion++;
                }
            }
            return hashes.ToArray();
        }
        finally
        {
            _accountStateGate.Release();
        }
    }

    
    private static string StableHash(string text)
    {
        ulong hash = 14695981039346656037;
        foreach (char c in text)
        {
            hash ^= c;
            hash *= 1099511628211;
        }
        return hash.ToString("x16");
    }

    public void Dispose()
    {
        KugouWireSession? wire;
        lock (_stateGate)
        {
            wire = _wire;
            _wire = null;
        }
        wire?.Dispose();
        _coverSlots.Dispose();
        _accountStateGate.Dispose();
        try
        {
            if (Directory.Exists(_tempCoverDir)) Directory.Delete(_tempCoverDir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private KugouWireSession OpenLocked(string stateJson)
    {
        _wire?.Dispose();
        var wire = new KugouWireSession(stateJson);
        _wire = wire;
        ResetSessionStateLocked();
        return wire;
    }

    private AuthSession? BuildSession(KugouWireSession wire, string? nickname, string? avatar)
    {
        string state = wire.StateJson();
        string userId = wire.UserId;
        string token = wire.Token;
        if (string.IsNullOrEmpty(nickname)) nickname = "酷狗用户";

        lock (_stateGate)
        {
            if (!ReferenceEquals(_wire, wire)) return null;
        }

        var user = new UserProfile(userId, nickname, nickname[..1], avatar);
        return new AuthSession(userId, token, "", DateTimeOffset.Now.AddDays(30), user, state);
    }

    private static async Task<AuthSession> BuildPendingSessionAsync(KugouWireSession wire, JsonElement data,
        string token, string? nickname, string? avatar, CancellationToken ct)
    {
        string userId = Text(data, "userid");
        if (userId.Length == 0) userId = "0";
        string pendingState = wire.StateJsonWith(userId, token);
        using var pending = new KugouWireSession(pendingState);
        try
        {
            using var ignored = await pending.RefreshAsync(ct).ConfigureAwait(false);
        }
        catch (BackendException)
        {
        }
        ct.ThrowIfCancellationRequested();
        string state = pending.StateJson();
        using var stateDoc = JsonDocument.Parse(state);
        var root = stateDoc.RootElement;
        userId = Text(root, "userid");
        if (userId.Length == 0) userId = "0";
        token = Text(root, "token");
        if (string.IsNullOrEmpty(nickname)) nickname = "酷狗用户";
        var user = new UserProfile(userId, nickname, nickname[..1], avatar);
        return new AuthSession(userId, token, "", DateTimeOffset.Now.AddDays(30), user, state);
    }

    
    private static string? Nickname(JsonElement element)
        => UserText(element, "nickname");

    private static string? Picture(JsonElement element)
        => UserText(element, "pic");

    private static string? UserText(JsonElement element, string name)
    {
        if (element.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object) element = data;
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }


    private static Song MapSong(JsonElement item)
    {
        string id = Text(item, "album_audio_id");
        if (id.Length == 0) id = Text(item, "mixsongid");
        string hash = FirstNonEmpty(Text(item, "hash"), Text(item, "hash_128"));
        if (id.Length == 0) id = hash;

        string quality = Text(item, "hash_flac").Length > 0 ? "FLAC"
            : Text(item, "hash_320").Length > 0 ? "320K" : "128K";
        string reason = Text(item, "rec_sub_copy_write");
        if (reason.Length == 0) reason = Text(item, "rec_copy_write");

        
        string artistId = Text(item, "author_id");
        if (artistId.Length == 0) artistId = FirstSingerId(item, "singerinfo");
        if (artistId.Length == 0) artistId = FirstSingerId(item, "authors");

        return new Song(id, Text(item, "songname"), Text(item, "author_name"), Text(item, "album_name"),
            Number(item, "time_length"), Text(item, "sizable_cover"), quality, reason, "", 0,
            Number(item, "privilege") is 1 or 10, hash, Text(item, "album_id"), Text(item, "mixsongid"),
            artistId);
    }

    private static Song MapSearchSong(JsonElement item)
    {
        string hash = FirstNonEmpty(Text(item, "FileHash"), Text(item, "HQFileHash"),
            Text(item, "SQFileHash"), Text(item, "ResFileHash"), Text(item, "Hash"));
        string id = Text(item, "MixSongID");
        if (id.Length == 0) id = hash;
        string cover = Text(item, "Image");
        if (cover.Length == 0) cover = Text(item, "trans_param", "union_cover");
        string quality = Text(item, "SQ", "Hash").Length > 0 ? "FLAC"
            : Text(item, "HQ", "Hash").Length > 0 ? "320K" : "128K";

        string searchArtistId = FirstSingerId(item, "Singers");
        if (searchArtistId.Length == 0) searchArtistId = Text(item, "SingerId");
        return new Song(id, Text(item, "OriSongName"), Text(item, "SingerName"), Text(item, "AlbumName"),
            Number(item, "Duration"), cover, quality, "", "", 0, Number(item, "AlbumPrivilege") is 1 or 10, hash,
            Text(item, "AlbumID"), Text(item, "MixSongID"), searchArtistId);
    }

    
    internal static Song MapPlaylistSong(JsonElement item)
    {
        string hash = FirstNonEmpty(Text(item, "hash"), Text(item, "hash_128"));
        string id = Text(item, "mixsongid");
        if (id.Length == 0) id = Text(item, "add_mixsongid");
        if (id.Length == 0) id = hash;

        string title = Text(item, "songname");
        string artist = "";
        if (item.TryGetProperty("singerinfo", out var singers)
            && singers.ValueKind == JsonValueKind.Array && singers.GetArrayLength() > 0)
        {
            artist = Text(singers[0], "name");
        }
        if (artist.Length == 0) artist = Text(item, "author_name");

        string rawName = FirstNonEmpty(Text(item, "name"), Text(item, "filename")).Trim();
        if (rawName.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
            rawName = rawName[..^4].Trim();
        int dash = rawName.IndexOf(" - ", StringComparison.Ordinal);
        string parsedArtist = dash > 0 ? rawName[..dash].Trim() : "";
        string parsedTitle = dash > 0 ? rawName[(dash + 3)..].Trim() : rawName;
        if (title.Length == 0) title = parsedTitle;
        if (artist.Length == 0) artist = parsedArtist;

        string album = item.TryGetProperty("albuminfo", out var info) ? Text(info, "name") : "";
        string cover = Text(item, "cover");
        if (cover.Length == 0) cover = Text(item, "trans_param", "union_cover");

        
        string quality = "128K";
        if (item.TryGetProperty("relate_goods", out var goods) && goods.ValueKind == JsonValueKind.Array)
        {
            foreach (var good in goods.EnumerateArray())
            {
                int bitrate = Number(good, "bitrate");
                if (bitrate > 800) { quality = "FLAC"; break; }
                if (bitrate >= 320) quality = "320K";
            }
        }

        string albumId = Text(item, "album_id");
        if (albumId.Length == 0 && item.TryGetProperty("albuminfo", out var albumInfo)) albumId = Text(albumInfo, "id");
        string mixId = Text(item, "mixsongid");
        if (mixId.Length == 0) mixId = Text(item, "add_mixsongid");
        string playlistArtistId = "";
        if (item.TryGetProperty("singerinfo", out var singerArr) && singerArr.ValueKind == JsonValueKind.Array
            && singerArr.GetArrayLength() > 0)
            playlistArtistId = Text(singerArr[0], "id");
        return new Song(id, title.Length > 0 ? title : "未知歌曲", artist, album, Number(item, "timelen") / 1000, cover, quality, "", "", 0,
            Number(item, "privilege") is 1 or 10, hash, albumId, mixId, playlistArtistId);
    }

    
    private static Song[] CollectDiscoverSongs(JsonElement list, int limit)
    {
        var songs = new List<Song>(Math.Min(list.GetArrayLength(), Math.Max(1, limit)));
        foreach (var item in list.EnumerateArray())
        {
            if (limit > 0 && songs.Count >= limit) break;
            var song = MapDiscoverSong(item);
            if (song.Id.Length == 0 || song.Source.Length == 0) continue;
            if (songs.Exists(x => x.Id == song.Id)) continue;
            songs.Add(song);
        }
        return songs.ToArray();
    }

    internal static Song MapDiscoverSong(JsonElement item)
    {
        JsonElement audio = item.TryGetProperty("audio_info", out var a) && a.ValueKind == JsonValueKind.Object ? a : default;
        JsonElement album = item.TryGetProperty("album_info", out var al) && al.ValueKind == JsonValueKind.Object ? al : default;
        string hash = FirstNonEmpty(Text(audio, "hash"), Text(item, "hash"), Text(audio, "hash_128"), Text(item, "hash_128"));
        string id = FirstNonEmpty(Text(item, "mixsongid"), Text(item, "album_audio_id"));
        if (id.Length == 0) id = hash;
        string title = FirstNonEmpty(Text(item, "ori_audio_name"), Text(item, "songname"));
        string artist = Text(item, "author_name");
        if (artist.Length == 0) artist = FirstArrayText(item, "authors", "author_name");
        string artistId = FirstSingerId(item, "authors");
        if (artistId.Length == 0) artistId = Text(item, "author_id");
        string quality = Text(audio, "hash_flac").Length > 0 || Text(item, "hash_flac").Length > 0 ? "FLAC"
            : Text(audio, "hash_320").Length > 0 || Text(item, "hash_320").Length > 0 ? "320K" : "128K";
        string cover = FirstNonEmpty(Text(album, "sizable_cover"), Text(item, "sizable_cover"),
            Text(item, "cover_pic"), Text(item, "trans_param", "union_cover"));
        int duration = Number(audio, "timelength_128") / 1000;
        if (duration <= 0) duration = Number(audio, "timelength") / 1000;
        if (duration <= 0) duration = NumberSeconds(item, "time_length");
        if (duration <= 0) duration = Number(item, "duration");
        bool vip = Number(audio, "privilege_128") is 1 or 10 || Number(item, "privilege") is 1 or 10;
        return new Song(id, title.Length > 0 ? title : "未知歌曲", artist,
            FirstNonEmpty(Text(album, "album_name"), Text(item, "album_name")), duration, cover, quality,
            "", "", 0, vip, hash, FirstNonEmpty(Text(album, "album_id"), Text(item, "album_id")),
            Text(item, "mixsongid"), artistId);
    }

    internal static Song MapNewsongPublishSong(JsonElement item)
    {
        string id = FirstNonEmpty(Text(item, "album_audio_id"), Text(item, "mixsongid"));
        string hash = FirstNonEmpty(Text(item, "hash"), Text(item, "hash_128"));
        if (id.Length == 0) id = hash;
        string quality = Text(item, "hash_super").Length > 0 || Text(item, "hash_flac").Length > 0 ? "FLAC"
            : Text(item, "hash_320").Length > 0 ? "320K" : "128K";
        string cover = FirstNonEmpty(Text(item, "album_sizable_cover"), Text(item, "sizable_cover"),
            Text(item, "trans_param", "union_cover"));
        int duration = Number(item, "timelength") / 1000;
        if (duration <= 0) duration = Number(item, "timelength_128") / 1000;
        if (duration <= 0) duration = NumberSeconds(item, "time_length");
        string artistId = FirstSingerId(item, "authors");
        if (artistId.Length == 0) artistId = Text(item, "author_id");
        return new Song(id, Text(item, "songname"), Text(item, "author_name"), Text(item, "album_name"),
            duration, cover, quality, "", "", 0, Number(item, "privilege") is 1 or 10, hash,
            Text(item, "album_id"), FirstNonEmpty(Text(item, "mixsongid"), id), artistId);
    }

    internal static Song MapNewsongRecommendSong(JsonElement item)
    {
        string hash = Text(item, "hash");
        string id = FirstNonEmpty(Text(item, "album_audio_id"), Text(item, "songid"));
        if (id.Length == 0) id = hash;
        string quality = Text(item, "sqhash").Length > 0 ? "FLAC"
            : FirstNonEmpty(Text(item, "320hash"), Text(item, "hash_high")).Length > 0 ? "320K" : "128K";
        string cover = FirstNonEmpty(Text(item, "cover"), Text(item, "trans_param", "union_cover"));
        string artist = Text(item, "singername");
        if (artist.Length == 0) artist = FirstArrayText(item, "authors", "author_name");
        string artistId = FirstSingerId(item, "authors");
        if (artistId.Length == 0) artistId = Text(item, "author_id");
        return new Song(id, Text(item, "songname"), artist, Text(item, "remark"),
            NumberSeconds(item, "duration"), cover, quality, "", "", 0, Number(item, "privilege") is 1 or 10,
            hash, Text(item, "album_id"), id, artistId);
    }

    private static string FirstArrayText(JsonElement item, string arrayName, string name)
    {
        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty(arrayName, out var arr)
            || arr.ValueKind != JsonValueKind.Array) return "";
        foreach (var entry in arr.EnumerateArray())
        {
            string value = Text(entry, name);
            if (value.Length > 0) return value;
        }
        return "";
    }

    private static int NumberSeconds(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value)) return 0;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number))
            return (int)Math.Round(number);
        if (value.ValueKind == JsonValueKind.String
            && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
            return (int)Math.Round(number);
        return 0;
    }

    private static Song MapRankSong(JsonElement item)
    {
        string id = Text(item, "album_audio_id");
        if (!item.TryGetProperty("audio_info", out var audio)) audio = default;
        if (!item.TryGetProperty("album_info", out var album)) album = default;
        string rankHash = FirstNonEmpty(Text(audio, "hash_128"), Text(audio, "hash"), Text(item, "hash_128"));

        string cover = Text(album, "sizable_cover");
        if (cover.Length == 0) cover = Text(item, "trans_param", "union_cover");
        string quality = Text(audio, "hash_flac").Length > 0 ? "FLAC"
            : Text(audio, "hash_320").Length > 0 ? "320K" : "128K";
        bool vip = item.TryGetProperty("privilege_download", out var privilege)
            && (Number(privilege, "privilege_320") is 1 or 10 || Number(privilege, "privilege_flac") is 1 or 10);

        string rankArtistId = FirstSingerId(item, "authors");
        if (rankArtistId.Length == 0) rankArtistId = Text(item, "author_id");
        return new Song(id, Text(item, "songname"), Text(item, "author_name"), Text(album, "album_name"),
            Number(audio, "duration_128") / 1000, cover, quality, "", "", 0, vip, rankHash,
            Text(item, "album_id"), Text(audio, "mixsongid"), rankArtistId);
    }

    
    private static Playlist MapPlaylist(JsonElement item)
    {
        string cover = Text(item, "flexible_cover");
        if (cover.Length == 0) cover = Text(item, "imgurl");

        var tags = new List<string>();
        if (item.TryGetProperty("tags", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var tag in list.EnumerateArray())
            {
                string name = Text(tag, "tag_name");
                if (name.Length > 0 && tags.Count < 3) tags.Add(name);
            }
        }

        return new Playlist(Text(item, "global_collection_id"), Text(item, "specialname"), Text(item, "nickname"),
            Number(item, "play_count"), Number(item, "collectcount"), tags.ToArray(),
            cover.Length > 0 ? [cover] : [], []);
    }

    internal static LyricLine[] ParseLrc(string lrc)
    {
        var entries = new List<(double Time, int Order, string Text)>();
        Span<double> times = stackalloc double[8];
        foreach (string raw in lrc.Split('\n'))
        {
            ReadOnlySpan<char> line = raw.AsSpan().Trim();
            int at = 0, count = 0;
            while (at < line.Length && line[at] == '[' && count < times.Length)
            {
                int close = line[at..].IndexOf(']');
                if (close <= 0 || !TryParseTime(line.Slice(at + 1, close - 1), out double tag)) break;
                times[count++] = tag;
                at += close + 1;
            }
            if (count == 0) continue;
            string text = line[at..].Trim().ToString();
            if (text.Length == 0) continue;
            for (int i = 0; i < count; i++) entries.Add((times[i], entries.Count, text));
        }
        
        entries.Sort(static (a, b) =>
        {
            int byTime = a.Time.CompareTo(b.Time);
            return byTime != 0 ? byTime : a.Order.CompareTo(b.Order);
        });
        var lines = new List<LyricLine>();
        foreach (var entry in entries)
        {
            if (lines.Count > 0 && entry.Time - lines[^1].Time <= 0.02)
            {
                var prev = lines[^1];
                if (string.IsNullOrEmpty(prev.Translation) && !string.Equals(prev.Text, entry.Text, StringComparison.Ordinal))
                    lines[^1] = prev with { Translation = entry.Text };
                continue;
            }
            lines.Add(new LyricLine(entry.Time, entry.Text));
        }
        return lines.ToArray();
    }

    
    internal static LyricLine[] ParseKrc(string krc)
    {
        string[] rawLines = krc.Split('\n');
        string?[]? translations = null;
        foreach (string raw in rawLines)
        {
            var header = raw.AsSpan().Trim();
            if (!header.StartsWith("[language:", StringComparison.Ordinal) || header[^1] != ']') continue;
            translations ??= ParseLanguageTranslations(header[10..^1].ToString());
        }

        var lines = new List<LyricLine>();
        var words = new List<LyricWord>();
        var text = new StringBuilder();
        int sourceLine = 0;
        foreach (string raw in rawLines)
        {
            ReadOnlySpan<char> line = raw.AsSpan().Trim();
            if (line.Length < 5 || line[0] != '[') continue;
            int comma = line.IndexOf(',');
            int close = line.IndexOf(']');
            if (comma <= 1 || close <= comma) continue;
            if (!int.TryParse(line[1..comma], NumberStyles.None, CultureInfo.InvariantCulture, out int startMs)
                || !int.TryParse(line[(comma + 1)..close], NumberStyles.None, CultureInfo.InvariantCulture, out int durationMs))
            {
                continue;
            }

            double start = startMs / 1000.0;
            words.Clear();
            text.Clear();
            int at = close + 1;
            while (at < line.Length)
            {
                int open = line[at..].IndexOf('<');
                if (open < 0)
                {
                    text.Append(line[at..]);
                    break;
                }
                open += at;
                
                if (open > at) text.Append(line[at..open]);

                int tagEnd = line[open..].IndexOf('>');
                if (tagEnd < 0) break;
                tagEnd += open;
                var tag = line.Slice(open + 1, tagEnd - open - 1);
                int first = tag.IndexOf(',');
                if (first <= 0 || !int.TryParse(tag[..first], NumberStyles.None, CultureInfo.InvariantCulture, out int offsetMs))
                {
                    at = tagEnd + 1;
                    continue;
                }
                var rest = tag[(first + 1)..];
                int second = rest.IndexOf(',');
                if (second <= 0 || !int.TryParse(rest[..second], NumberStyles.None, CultureInfo.InvariantCulture, out int wordMs))
                {
                    at = tagEnd + 1;
                    continue;
                }

                int next = line[(tagEnd + 1)..].IndexOf('<');
                int end = next < 0 ? line.Length : tagEnd + 1 + next;
                if (end > tagEnd + 1)
                {
                    words.Add(new LyricWord(text.Length, end - tagEnd - 1, start + offsetMs / 1000.0, wordMs / 1000.0));
                    text.Append(line[(tagEnd + 1)..end]);
                }
                at = end;
            }
            string? translation = translations is not null && sourceLine < translations.Length ? translations[sourceLine] : null;
            sourceLine++;
            if (text.Length == 0) continue;

            
            for (int i = 0; i < words.Count; i++)
            {
                var word = words[i];
                if (word.Duration > 0) continue;
                double nextStart = i + 1 < words.Count ? words[i + 1].Start : start + durationMs / 1000.0;
                words[i] = word with { Duration = Math.Max(0.08, nextStart - word.Start) };
            }
            string body = text.ToString();
            if (string.Equals(translation, body, StringComparison.Ordinal)) translation = null;
            lines.Add(new LyricLine(start, body, words.Count > 0 ? words.ToArray() : null, translation));
        }
        lines.Sort(static (a, b) => a.Time.CompareTo(b.Time));
        return lines.ToArray();
    }

    private static string?[]? ParseLanguageTranslations(string base64)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            if (!doc.RootElement.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
                return null;
            foreach (var item in content.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || Number(item, "type") != 1) continue;
                if (!item.TryGetProperty("lyricContent", out var rows) || rows.ValueKind != JsonValueKind.Array) continue;
                var result = new string?[rows.GetArrayLength()];
                int index = 0;
                foreach (var row in rows.EnumerateArray())
                {
                    string value = LanguageRowText(row);
                    if (value.Length > 0) result[index] = value;
                    index++;
                }
                return result;
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }

    private static string LanguageRowText(JsonElement row)
    {
        string text;
        if (row.ValueKind == JsonValueKind.String)
        {
            text = row.GetString() ?? "";
        }
        else if (row.ValueKind == JsonValueKind.Array)
        {
            var builder = new StringBuilder();
            foreach (var part in row.EnumerateArray())
                if (part.ValueKind == JsonValueKind.String) builder.Append(part.GetString());
            text = builder.ToString();
        }
        else
        {
            return "";
        }
        return text.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    private static readonly byte[] KrcKey = [64, 71, 97, 119, 94, 50, 116, 71, 81, 54, 49, 45, 206, 210, 110, 105];

    
    private static string? DecodeLyrics(string base64, bool encrypted)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }
        if (!encrypted) return Encoding.UTF8.GetString(bytes);
        if (bytes.Length <= 4) return null;

        for (int i = 4; i < bytes.Length; i++) bytes[i] ^= KrcKey[(i - 4) % KrcKey.Length];
        try
        {
            using var input = new MemoryStream(bytes, 4, bytes.Length - 4, writable: false);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            zlib.CopyTo(output);
            return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static bool TryParseTime(ReadOnlySpan<char> tag, out double seconds)
    {
        seconds = 0;
        int colon = tag.IndexOf(':');
        if (colon <= 0
            || !int.TryParse(tag[..colon], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes))
        {
            return false;
        }
        var rest = tag[(colon + 1)..];
        
        int split = rest.IndexOfAny('.', ':');
        if (split < 0)
        {
            if (!int.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out int whole)) return false;
            seconds = minutes * 60 + whole;
            return true;
        }
        if (!int.TryParse(rest[..split], NumberStyles.None, CultureInfo.InvariantCulture, out int sec)
            || !int.TryParse(rest[(split + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int frac))
        {
            return false;
        }
        
        int digits = rest.Length - split - 1;
        double unit = digits switch { 1 => 0.1, 2 => 0.01, 3 => 0.001, _ => 0.0001 };
        seconds = minutes * 60 + sec + frac * unit;
        return true;
    }

    private static string FormatDate(string value)
        => DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? $"{date.Month}月{date.Day}日"
            : "";

    private static string Text(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return "";
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Number => value.GetRawText(),
            _ => "",
        };
    }

    private static string Text(JsonElement element, string parent, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(parent, out var child)
            ? Text(child, name)
            : "";

    private static int Number(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return 0;
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt32(out int number) ? number : 0,
            JsonValueKind.String => int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0,
            _ => 0,
        };
    }

    private static long LongNumber(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return 0;
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt64(out long number) ? number : 0,
            JsonValueKind.String => long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) ? parsed : 0,
            _ => 0,
        };
    }

    
    
    

    internal static WireRequest GuestPlayUrlSpec(Song song, string quality)
    {
        string hash = song.Source.ToLowerInvariant();
        string albumId = NumericId(song.AlbumId);
        string albumAudioId = NumericId(FirstNonEmpty(song.MixSongId, song.Id));
        return new Spec("GET", KugouClientProfile.GuestPlayUrlPath,
                router: KugouClientProfile.GuestPlayUrlRouter, sign: "v5")
            .Object("params")
                .Text("album_id", albumId).Text("area_code", "1").Text("hash", hash)
                .Text("ssa_flag", "is_fromtrack").Text("version", KugouClientProfile.GuestProtocolVersion)
                .Text("page_id", KugouClientProfile.PageId)
                .Text("quality", quality).Text("album_audio_id", albumAudioId).Text("behavior", "play")
                .Text("pid", KugouClientProfile.Pid).Text("cmd", "26")
                .Text("pidversion", KugouClientProfile.PidVersion).Text("IsFreePart", "0")
                .Text("kcard", "0")
                .Text("ppage_id", KugouClientProfile.PPageId).Text("cdnBackup", "1").Text("module", "")
                .Text("clientver", KugouClientProfile.GuestClientVersion)
            .End()
            .Build();
    }

    internal static WireRequest SignedPlayUrlSpec(Song song, string quality)
        => TrackerPlayUrlSpec(song.Source.ToLowerInvariant(), quality, NumericId(song.AlbumId),
            NumericId(FirstNonEmpty(song.MixSongId, song.Id)));

    private static WireRequest TrackerPlayUrlSpec(string hash, string quality, string albumId,
        string albumAudioId, string? auth = null, string? openTime = null)
    {
        var spec = new Spec("GET", KugouClientProfile.TrackerPath, baseUrl: KugouClientProfile.Gateway,
                sign: "v5")
            .Object("params")
                .Text("album_id", albumId)
                .Text("album_audio_id", albumAudioId)
                .Text("area_code", "1")
                .Text("behavior", "play")
                .Text("cmd", "26")
                .Text("hash", hash)
                .Text("IsFreePart", "0")
                .Text("module", "")
                .Text("page_id", KugouClientProfile.PageId)
                .Text("pid", KugouClientProfile.Pid)
                .Text("pidversion", KugouClientProfile.PidVersion)
                .Text("ppage_id", KugouClientProfile.PPageId)
                .Text("quality", quality)
                .Text("ssa_flag", "is_fromtrack")
                .Text("version", KugouClientProfile.ProtocolVersion);
        if (auth is not null)
        {
            spec.Text("auth", auth)
                .Text("open_time", openTime ?? "")
                .Text("module_id", KugouClientProfile.FreeListenModuleId);
        }
        return spec.End().Build();
    }

    internal static PlayUrlResponseInfo ParsePlayUrlResponse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return default;
        int status = Number(root, "status");
        int errorCode = Number(root, "error_code");
        if (errorCode == 0) errorCode = Number(root, "errcode");
        string message = FirstNonEmpty(Text(root, "message"), Text(root, "error"),
            Text(root, "error_msg"), Text(root, "msg"));
        string url = FirstUrl(root, "url");
        if (url.Length == 0) url = FirstUrl(root, "backup_url");
        if (url.Length == 0 && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
        {
            url = FirstUrl(data, "url");
            if (url.Length == 0) url = FirstUrl(data, "backup_url");
        }
        bool ok = status == 1 && url.Length > 0;
        return new PlayUrlResponseInfo(ok, ok ? url : "", status, errorCode, message);
    }

    private static string FirstUrl(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value)) return "";
        if (value.ValueKind == JsonValueKind.String)
        {
            string single = value.GetString() ?? "";
            return single.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? single : "";
        }
        if (value.ValueKind != JsonValueKind.Array) return "";
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) continue;
            string text = item.GetString() ?? "";
            if (text.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return text;
        }
        return "";
    }

    private static string FirstNonEmpty(params string[] values)
    {
        for (int i = 0; i < values.Length; i++)
            if (!string.IsNullOrEmpty(values[i])) return values[i];
        return "";
    }

    private static string NumericId(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "0";
        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number) && number > 0
            ? number.ToString(CultureInfo.InvariantCulture)
            : "0";
    }

    internal static WireRequest LyricSearchSpec(Song song, string keyword)
    {
        string albumAudioId = NumericId(FirstNonEmpty(song.MixSongId, song.Id));
        return new Spec("GET", "/v1/search", baseUrl: KugouClientProfile.LyricsHost)
            .Object("params")
                .Text("album_audio_id", albumAudioId)
                .Text("appid", KugouClientProfile.AppId)
                .Text("clientver", KugouClientProfile.ClientVersion)
                .Text("duration", "0")
                .Text("hash", song.Source.ToLowerInvariant())
                .Text("keyword", keyword)
                .Text("lrctxt", "1")
                .Text("man", "no")
            .End()
            .Build();
    }

    private static WireRequest LyricDownloadSpec(string id, string accessKey, string fmt) => new Spec("GET", "/download", baseUrl: KugouClientProfile.LyricsHost)
        .Object("params")
            .Text("ver", "1").Text("client", "android").Text("id", id).Text("accesskey", accessKey)
            .Text("fmt", fmt).Text("charset", "utf8")
        .End()
        .Build();

    private static WireRequest SearchSpec(string keyword, string type = "song")
    {
        string path = type == "song" ? "/v3/search/song" : $"/v1/search/{type}";
        return new Spec("GET", path, router: "complexsearch.kugou.com")
            .Object("params")
                .Text("keyword", keyword).Text("page", "1").Text("pagesize", "30")
                .Text("platform", "AndroidFilter").Text("iscorrection", "1")
            .End()
            .Build();
    }

    private static WireRequest SearchTipsSpec(string keyword) => new Spec("GET", "/v2/getSearchTip", router: "searchtip.kugou.com")
        .Object("params")
            .Text("keyword", keyword).Text("radiotip", "1")
            .Text("AlbumTipCount", "10").Text("CorrectTipCount", "10")
            .Text("MVTipCount", "10").Text("MusicTipCount", "10")
        .End()
        .Build();

    private static WireRequest HotSearchSpec() => new Spec("GET", "/api/v3/search/hot_tab", router: "msearch.kugou.com")
        .Object("params")
            .Text("navid", "1").Text("plat", "2")
        .End()
        .Build();

    private static WireRequest PlaylistSongsSpec(string collectionId, int beginIdx = 0, int pageSize = 50)
        => new Spec("GET", "/pubsongs/v2/get_other_list_file_nofilt")
        .Object("params")
            .Text("area_code", "1").Text("begin_idx", beginIdx.ToString(CultureInfo.InvariantCulture))
            .Text("plat", "1").Text("type", "1").Text("mode", "1")
            .Text("personal_switch", "1").Text("extend_fields", "abtags,hot_cmt,popularization")
            .Text("pagesize", pageSize.ToString(CultureInfo.InvariantCulture))
            .Text("global_collection_id", collectionId)
        .End()
        .Build();

    private WireRequest UserPlaylistsSpec(int page, int pageSize) => new Spec("POST", "/v7/get_all_list",
            router: "cloudlist.service.kugou.com")
        .Object("params")
            .Text("plat", "1")
        .End()
        .Object("body")
            .Text("userid", UserId).Text("token", Token)
            .Number("total_ver", 979).Number("type", 2)
            .Number("page", page).Number("pagesize", pageSize)
        .End()
        .Build();

    private WireRequest UploadPlayHistorySpec(long mixId, long ot) => new Spec("POST", "/playhistory/v1/upload_songs")
        .Object("params")
            .Text("plat", "3")
        .End()
        .Object("body")
            .Text("token", Token).Text("userid", UserId)
            .Array("songs")
                .Object()
                    .Number("mxid", mixId).Number("op", 1).Number("ot", ot).Number("pc", 1)
                .End()
            .EndArray()
        .End()
        .Build();

    private WireRequest CloudHistorySpec(string? bp)
    {
        var spec = new Spec("POST", "/playhistory/v1/get_songs")
            .Object("body")
                .Text("token", Token).Text("userid", UserId)
                .Text("source_classify", "app").Number("to_subdivide_sr", 1);
        if (!string.IsNullOrEmpty(bp)) spec.Text("bp", bp);
        return spec.End().Build();
    }

    private static WireRequest ArtistInfoSpec(string artistId) => new Spec("POST", "/kmr/v3/author",
            router: KugouClientProfile.OpenApiRouter)
        .Object("headers").Text("kg-tid", "36").End()
        .Object("body").Text("author_id", artistId).End()
        .Build();

    private static WireRequest ArtistSongsSpec(string artistId, int page, int pageSize, string mid)
    {
        string clientTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        string key = KugouProtocol.DefaultKey(clientTime);
        return new Spec("POST", "/kmr/v1/audio_group/author", baseUrl: KugouClientProfile.OpenApiHost,
                router: KugouClientProfile.OpenApiRouter)
            .Object("headers").Text("kg-tid", "220").End()
            .Object("body")
                .Text("appid", KugouClientProfile.AppId).Text("clientver", KugouClientProfile.ClientVersion)
                .Text("mid", mid).Text("clienttime", clientTime).Text("key", key)
                .Text("author_id", artistId).Number("pagesize", pageSize).Number("page", page)
                .Number("sort", 2).Text("area_code", "all")
            .End()
            .Build();
    }

    private static WireRequest ArtistAlbumsSpec(string artistId, int page, int pageSize) => new Spec("POST", "/kmr/v1/author/albums",
            router: KugouClientProfile.OpenApiRouter)
        .Object("headers").Text("kg-tid", "36").End()
        .Object("body")
            .Text("author_id", artistId).Number("pagesize", pageSize).Number("page", page)
            .Number("sort", 1).Number("category", 1).Text("area_code", "all")
        .End()
        .Build();

    private static WireRequest AlbumInfoSpec(string albumId) => new Spec("POST", "/kmr/v2/albums",
            router: KugouClientProfile.OpenApiRouter)
        .Object("headers").Text("kg-tid", "255").End()
        .Object("body")
            .Array("data").Object().Text("album_id", albumId).End().EndArray()
            .Number("is_buy", 0)
            .Text("fields", "album_id,album_name,publish_date,sizable_cover,intro,language,is_publish,heat,type,quality,authors,exclusive,author_name,trans_param")
        .End()
        .Build();

    private static WireRequest AlbumSongsSpec(string albumId, int page, int pageSize) => new Spec("POST", "/v1/album_audio/lite",
            router: KugouClientProfile.OpenApiRouter)
        .Object("headers").Text("kg-tid", "255").End()
        .Object("body")
            .Text("album_id", albumId).Number("is_buy", 0).Number("page", page).Number("pagesize", pageSize)
        .End()
        .Build();

    private WireRequest CollectAlbumSpec(Album album)
    {
        string clientTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return new Spec("POST", "/cloudlist.service/v5/add_list")
            .Object("params")
                .Text("last_time", clientTime).Text("last_area", "gztx")
            .End()
            .Object("body")
                .Text("userid", UserId).Text("token", Token)
                .Number("total_ver", 0).Text("name", album.Name)
                .Number("type", 1).Number("source", 2).Number("is_pri", 0)
                .Text("list_create_userid", album.ArtistId.Length > 0 ? album.ArtistId : "0")
                .Text("list_create_listid", album.Id).Text("list_create_gid", "")
                .Number("from_shupinmv", 0)
            .End()
            .Build();
    }

    private WireRequest CollectPlaylistSpec(Playlist playlist)
    {
        string clientTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return new Spec("POST", "/cloudlist.service/v5/add_list")
            .Object("params")
                .Text("last_time", clientTime).Text("last_area", "gztx")
            .End()
            .Object("body")
                .Text("userid", UserId).Text("token", Token)
                .Number("total_ver", 0).Text("name", playlist.Name)
                .Number("type", 1).Number("source", 1).Number("is_pri", 0)
                .Text("list_create_userid", UserId).Text("list_create_listid", "1")
                .Text("list_create_gid", playlist.Id).Number("from_shupinmv", 0)
            .End()
            .Build();
    }

    private WireRequest CreatePlaylistSpec(string name)
    {
        string clientTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return new Spec("POST", "/cloudlist.service/v5/add_list")
            .Object("params")
                .Text("last_time", clientTime).Text("last_area", "gztx")
            .End()
            .Object("body")
                .Text("userid", UserId).Text("token", Token)
                .Number("total_ver", 0).Text("name", name).Number("type", 0).Number("source", 1)
                .Number("is_pri", 0).Text("list_create_userid", UserId)
                .Text("list_create_listid", "1").Text("list_create_gid", "").Number("from_shupinmv", 0)
            .End()
            .Build();
    }

    private WireRequest AddToPlaylistSpec(string listId, Song song)
    {
        long.TryParse(song.AlbumId, NumberStyles.Integer, CultureInfo.InvariantCulture, out long albumId);
        long.TryParse(song.MixSongId, NumberStyles.Integer, CultureInfo.InvariantCulture, out long mixId);
        string clientTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return new Spec("POST", "/cloudlist.service/v6/add_song")
            .Object("params")
                .Text("last_time", clientTime).Text("last_area", "gztx")
            .End()
            .Object("body")
                .Text("userid", UserId).Text("token", Token)
                .Text("listid", listId).Number("list_ver", 0).Number("type", 0).Number("slow_upload", 1)
                .Text("scene", "false;null")
                .Array("data")
                    .Object()
                        .Number("number", 1).Text("name", song.Title).Text("hash", song.Source)
                        .Number("size", 0).Number("sort", 0).Number("timelen", 0).Number("bitrate", 0)
                        .Number("album_id", albumId).Number("mixsongid", mixId)
                    .End()
                .EndArray()
            .End()
            .Build();
    }

    private WireRequest RemoveFromPlaylistSpec(string listId, long fileId) => new Spec("POST", "/v4/delete_songs",
            router: "cloudlist.service.kugou.com")
        .Object("body")
            .Text("userid", UserId).Text("token", Token)
            .Text("listid", listId).Number("type", 0).Number("list_ver", 0)
            .Array("data")
                .Object().Number("fileid", fileId).End()
            .EndArray()
        .End()
        .Build();

    
    internal static WireRequest DiscoverCardSpec(KugouWireSession wire, int cardId, int pageSize,
        string? clienttime = null)
    {
        clienttime ??= DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var spec = new Spec("POST", "/youth/v1/song/single_card_recommend")
            .ClearDefaults()
            .Object("params")
                .Text("area_code", "1").Text("mid", wire.Mid).Text("userid", wire.UserId)
                .Text("uuid", wire.Uuid).Text("platform", "android")
                .Text("dfid", wire.Dfid).Text("appid", KugouClientProfile.AppId)
                .Text("clientver", KugouClientProfile.ClientVersion).Text("clienttime", clienttime)
                .Text("ver", "v2").Text("module_id", "1")
                .Text("card_id", cardId.ToString(CultureInfo.InvariantCulture))
                .Text("pagesize", Math.Max(1, pageSize).ToString(CultureInfo.InvariantCulture));
        if (wire.Token.Length > 0) spec.Text("token", wire.Token);
        return spec.End()
            .Object("body")
                .Text("source_mixsong", "").Text("tagid", "").Text("u_info", "")
            .End()
            .Build();
    }

    private static WireRequest DiscoverBlindSpec(KugouWireSession wire, string clienttime)
    {
        var spec = new Spec("POST", "/youth/v1/song/tag_card_recommend")
            .ClearDefaults()
            .Object("params")
                .Text("area_code", "1").Text("mid", wire.Mid).Text("userid", wire.UserId)
                .Text("uuid", wire.Uuid).Text("platform", "android")
                .Text("dfid", wire.Dfid).Text("appid", KugouClientProfile.AppId)
                .Text("clientver", KugouClientProfile.ClientVersion).Text("clienttime", clienttime)
                .Text("ver", "v2").Text("module_id", "1");
        if (wire.Token.Length > 0) spec.Text("token", wire.Token);
        return spec.End()
            .Object("body")
                .Text("source_mixsong", "").Text("tagid", "").Text("u_info", "")
            .End()
            .Build();
    }

    private static WireRequest NewSongPublishSpec(KugouWireSession wire, int rankId, int pageSize)
    {
        int userId = int.TryParse(wire.UserId, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed : 0;
        return new Spec("POST", "/musicadservice/container/v1/newsong_publish")
            .Object("body")
                .Number("show_video", 1).Number("filter_original_remarks", 1)
                .Number("user_id", userId).Number("page", 1).Number("pagesize", pageSize)
                .Number("rank_id", rankId).Text("area_code", "1")
            .End()
            .Build();
    }

    private static WireRequest NewsongRecommendSpec(KugouWireSession wire, string tagIds)
    {
        string clienttime = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var spec = new Spec("POST", "/newsong/api/v1/recommend/index_v3")
            .ClearDefaults()
            .Object("params")
                .Text("dfid", wire.Dfid).Text("mid", wire.Mid).Text("uuid", "-")
                .Text("appid", KugouClientProfile.AppId).Text("clientver", "11621")
                .Text("clienttime", clienttime).Text("plat", "1070").Text("version", "11621")
                .Text("from", "all_tab").Text("apiver", "3").Text("refresh_type", "1")
                .Text("since_id", "0").Text("user_type", "0").Text("has_cache", "0")
                .Text("need_subscribed", "1").Text("encoding", "1").Text("area_code", "1");
        if (wire.UserId.Length > 0) spec.Text("userid", wire.UserId);
        if (wire.Token.Length > 0) spec.Text("token", wire.Token);
        return spec.Text("tag_ids", tagIds).End().ContentType("text/plain; charset=utf-8").Build();
    }

    private static WireRequest NewAlbumSpec(KugouWireSession wire) => new Spec("POST", "/musicadservice/v1/mobile_newalbum_sp")
        .Object("body")
            .Number("apiver", 20).Text("token", wire.Token).Number("page", 1)
            .Number("pagesize", 6).Number("withpriv", 1)
        .End()
        .Build();

    private static WireRequest RankSpec(int rankId, int pageSize = 10) => new Spec("POST", "/openapi/kmr/v2/rank/audio")
        .Object("headers").Text("kg-tid", "369").End()
        .Object("body")
            .Number("show_portrait_mv", 1).Number("show_type_total", 1).Number("filter_original_remarks", 1)
            .Number("area_code", 1).Number("pagesize", pageSize).Number("rank_cid", 0).Number("type", 1).Number("page", 1)
            .Number("rank_id", rankId)
        .End()
        .Build();

    private WireRequest SpecialSpec(KugouWireSession wire)
    {
        string clienttime = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        
        string key = KugouProtocol.DefaultKey(clienttime);
        return new Spec("POST", "/v2/special_recommend", router: "specialrec.service.kugou.com")
            .Object("body")
                .Text("appid", KugouClientProfile.AppId).Text("mid", wire.Mid)
                .Text("clientver", KugouClientProfile.ClientVersion).Text("platform", "android")
                .Text("clienttime", clienttime).Text("userid", UserId).Text("key", key)
                .Number("module_id", 1).Number("page", 1).Number("pagesize", 30)
                .Object("special_recommend")
                    .Number("withtag", 1).Number("withsong", 0).Number("sort", 1).Number("ugc", 1)
                    .Number("is_selected", 0).Number("withrecommend", 1).Number("area_code", 1).Number("categoryid", 0)
                .End()
                .Number("req_multi", 1).Number("retrun_min", 5).Number("return_special_falg", 1)
            .End()
            .Build();
    }

    private sealed class Spec
    {
        private readonly ArrayBufferWriter<byte> _buffer = new(256);
        private readonly Utf8JsonWriter _writer;

        public Spec(string method, string path, string? router = null, string? baseUrl = null, string sign = "default")
        {
            _writer = new Utf8JsonWriter(_buffer);
            _writer.WriteStartObject();
            _writer.WriteString("method", method);
            _writer.WriteString("path", path);
            _writer.WriteString("sign", sign);
            if (router is not null) _writer.WriteString("router", router);
            if (baseUrl is not null) _writer.WriteString("base", baseUrl);
        }

        public Spec Text(string name, string value) { _writer.WriteString(name, value); return this; }

        public Spec ClearDefaults() { _writer.WriteBoolean("clear_defaults", true); return this; }

        public Spec ContentType(string value) { _writer.WriteString("content_type", value); return this; }

        public Spec Number(string name, int value) { _writer.WriteNumber(name, value); return this; }

        public Spec Number(string name, long value) { _writer.WriteNumber(name, value); return this; }

        public Spec Object(string name) { _writer.WritePropertyName(name); _writer.WriteStartObject(); return this; }

        public Spec Object() { _writer.WriteStartObject(); return this; }

        public Spec Array(string name) { _writer.WritePropertyName(name); _writer.WriteStartArray(); return this; }

        public Spec End() { _writer.WriteEndObject(); return this; }

        public Spec EndArray() { _writer.WriteEndArray(); return this; }

        public WireRequest Build()
        {
            _writer.WriteEndObject();
            _writer.Flush();
            using var document = JsonDocument.Parse(_buffer.WrittenMemory);
            var spec = document.RootElement;
            var request = new WireRequest();
            if (spec.TryGetProperty("method", out var method) && method.ValueKind == JsonValueKind.String
                && string.Equals(method.GetString(), "POST", StringComparison.OrdinalIgnoreCase))
            {
                request.Method = "POST";
            }
            if (spec.TryGetProperty("base", out var baseUrl) && baseUrl.ValueKind == JsonValueKind.String)
                request.Base = baseUrl.GetString() ?? KugouClientProfile.Gateway;
            if (spec.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.String)
                request.Path = path.GetString() ?? "";
            if (spec.TryGetProperty("router", out var router) && router.ValueKind == JsonValueKind.String)
                request.Router = router.GetString();
            if (spec.TryGetProperty("sign", out var sign) && sign.ValueKind == JsonValueKind.String)
            {
                request.Sign = sign.GetString() switch
                {
                    "web" => WireSign.Web,
                    "v5" => WireSign.V5,
                    "none" => WireSign.None,
                    _ => WireSign.Default,
                };
            }
            if (spec.TryGetProperty("clear_defaults", out var clear) && clear.ValueKind == JsonValueKind.True)
                request.ClearDefaults = true;
            if (spec.TryGetProperty("content_type", out var contentType) && contentType.ValueKind == JsonValueKind.String)
                request.ContentType = contentType.GetString();
            if (spec.TryGetProperty("params", out var parameters) && parameters.ValueKind == JsonValueKind.Object)
            {
                var entries = new List<(string Key, string Value)>();
                foreach (var property in parameters.EnumerateObject())
                    entries.Add((property.Name, KugouProtocol.ValueText(property.Value)));
                entries.Sort(static (a, b) => string.CompareOrdinal(a.Key, b.Key));
                request.Params.AddRange(entries);
            }
            if (spec.TryGetProperty("headers", out var headers) && headers.ValueKind == JsonValueKind.Object)
            {
                var entries = new List<(string Key, string Value)>();
                foreach (var property in headers.EnumerateObject())
                    entries.Add((property.Name, KugouProtocol.ValueText(property.Value)));
                entries.Sort(static (a, b) => string.CompareOrdinal(a.Key, b.Key));
                request.Headers.AddRange(entries);
            }
            if (spec.TryGetProperty("raw_body", out var raw) && raw.ValueKind == JsonValueKind.String)
            {
                request.Body = raw.GetString();
            }
            else if (spec.TryGetProperty("body", out var body) && body.ValueKind != JsonValueKind.Null)
            {
                request.Body = KugouJson.Canonical(body);
            }
            return request;
        }
    }

    private static int Status(JsonElement root)
        => root.TryGetProperty("status", out var status) && status.TryGetInt32(out int value) ? value : 0;

    private static int ErrorCode(JsonElement root)
        => root.TryGetProperty("error_code", out var code) && code.TryGetInt32(out int value) ? value : 0;

    
    private static string Failure(JsonElement root, string fallback = "登录失败")
    {
        if (root.TryGetProperty("data", out var data))
        {
            if (data.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(data.GetString())) return data.GetString()!;
            if (data.ValueKind == JsonValueKind.Object)
            {
                foreach (string name in new[] { "message", "msg", "error_msg", "errmsg" })
                {
                    string text = Text(data, name);
                    if (text.Length > 0) return text;
                }
            }
        }
        foreach (string name in new[] { "error_msg", "errmsg", "msg", "message", "error" })
        {
            string text = Text(root, name);
            if (text.Length > 0) return text;
        }
        return $"{fallback}（status={Status(root)}）";
    }
}
