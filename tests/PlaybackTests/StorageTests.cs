using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpicaKg;
using SpicaKg.App;
using SpicaKg.Backend;
using SpicaKg.Playback;

internal static partial class Program
{
    private static void LocalStorageLayout()
    {
        var song = MakeSong("s1", "晴天");
        var state = new LocalState([new HistoryEntry(song, DateTimeOffset.Now)], ["s1"], PlayMode.Loop, 0.5f)
        {
            Playback = new PlaybackSnapshot([song], [0], [0], [new QueueEntrySnapshot(0, true)], [0], [0], [0],
                0, PlayMode.Shuffle, 42f, true)
            {
                ContextLabel = "测试",
                IsTemporary = true,
                ResumeAnchor = 0,
            },
        };
        string path = Path.Combine(Path.GetTempPath(), $"spica-storage-layout-{Environment.ProcessId}.json");
        string songsPath = Path.ChangeExtension(path, ".songs.json");
        try
        {
            var store = new FileLocalStateStore(path);
            store.Save(state with { Volume = 0.1f });
            store.Save(state);
            store.Flush();
            string json = File.ReadAllText(path);
            using (var doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;
                Check(root.GetProperty("Version").GetInt32() == 6, "状态文件使用新版本结构");
                Check(!root.TryGetProperty("Songs", out _), "状态文件不重复保存歌曲元数据");
                Check(!root.GetProperty("History")[0].TryGetProperty("Song", out _)
                    && root.GetProperty("History")[0].GetProperty("SongId").GetString() == "s1",
                    "历史记录只保存歌曲引用");
                var playback = root.GetProperty("Playback");
                Check(playback.GetProperty("Playing").GetString() == "s1"
                    && playback.GetProperty("ResumeAnchor").GetString() == "s1"
                    && playback.GetProperty("ContextMask").GetString() == "1"
                    && !playback.TryGetProperty("ContextQueue", out _)
                    && !playback.TryGetProperty("Songs", out _),
                    "播放快照以歌曲 Id 引用保存且不重复歌曲对象");
            }
            int songCount = 0;
            using (var songsDoc = JsonDocument.Parse(File.ReadAllText(songsPath)))
            {
                var songsRoot = songsDoc.RootElement;
                Check(songsRoot.GetProperty("Version").GetInt32() == 6, "歌曲元数据文件版本与状态文件一致");
                foreach (var _ in songsRoot.GetProperty("Songs").EnumerateObject()) songCount++;
            }
            Check(songCount == 1, "歌曲元数据按 Id 去重保存到独立文件");
            var loaded = store.Load();
            Check(MathF.Abs(loaded.Volume - 0.5f) < 0.001f, "连续保存后落盘最新快照");
            Check(loaded.History.Length == 1 && loaded.Playback is not null
                && loaded.History[0].Song.Title == "晴天"
                && ReferenceEquals(loaded.History[0].Song, loaded.Playback.Songs[0]),
                "恢复后的历史与播放快照共享同一份歌曲元数据");
            Check(loaded.Playback!.ManualQueue.Length == 1 && loaded.Playback.ManualQueue[0].SuppressContextSlot
                && loaded.Playback.ContextQueue.Length == 1 && loaded.Playback.IsTemporary
                && loaded.Playback.ResumeAnchor == 0 && loaded.Playback.ContextLabel == "测试",
                "新结构保留手动队列与临时点播状态");
        }
        finally
        {
            try { File.Delete(path); } catch { }
            try { File.Delete(songsPath); } catch { }
        }
        string legacyPath = Path.Combine(Path.GetTempPath(), $"spica-storage-legacy-{Environment.ProcessId}.json");
        try
        {
            File.WriteAllText(legacyPath, """{"Version":4,"Data":{"Volume":0.1,"History":[]}}""");
            var legacy = new FileLocalStateStore(legacyPath);
            Check(MathF.Abs(legacy.Load().Volume - 0.72f) < 0.001f, "旧版状态文件不兼容时回退默认值");
        }
        finally
        {
            try { File.Delete(legacyPath); } catch { }
        }
    }

    private static void PlaybackSnapshotWriteAmplification()
    {
        const int SongCount = 1000;
        var songs = MakeSongs(SongCount);
        var catalog = new Catalog(songs, [], [], [], [], [], new Dictionary<string, LyricLine[]>());
        var player = new PlayerState(catalog, new DailyRecommend("", "", []));
        var tracks = new int[SongCount];
        for (int i = 0; i < SongCount; i++) tracks[i] = i;
        int first = player.PlayFrom(tracks, 0, "大歌单");
        player.SetPlaying(first, recordHistory: false);
        var snapshot = player.ExportPlaybackSnapshot(30f);
        Check(snapshot is not null, "写放大测试前置：导出续播快照");
        var local = new LocalState([], [], PlayMode.Loop, 0.72f) { Playback = snapshot };
        string path = Path.Combine(Path.GetTempPath(), $"spica-write-size-{Environment.ProcessId}.json");
        string songsPath = Path.ChangeExtension(path, ".songs.json");
        try
        {
            var store = new FileLocalStateStore(path);
            store.Save(local);
            store.Flush();
            long stateBytes = new FileInfo(path).Length;
            long songsBytes = new FileInfo(songsPath).Length;
            string stateJson = File.ReadAllText(path);
            Check(!stateJson.Contains("\"Songs\"", StringComparison.Ordinal)
                && stateBytes * 3 < songsBytes,
                "续播状态写入不重复携带大歌单歌曲元数据",
                $"state={stateBytes} songs={songsBytes}");

            var loaded = store.Load();
            var restoredPlayer = new PlayerState(
                new Catalog([], [], [], [], [], [], new Dictionary<string, LyricLine[]>()),
                new DailyRecommend("", "", []), loaded);
            Check(restoredPlayer.Playing == 0 && restoredPlayer.QueueCount == SongCount - 1
                && restoredPlayer[restoredPlayer.QueueAt(0)].Id == "s1"
                && restoredPlayer[restoredPlayer.QueueAt(SongCount - 2)].Id == "s" + (SongCount - 1),
                "拆分存储后仍能完整恢复大歌单续播快照");
        }
        finally
        {
            try { File.Delete(path); } catch { }
            try { File.Delete(songsPath); } catch { }
        }
    }

    private static void SessionStorageRules()
    {
        string path = Path.Combine(Path.GetTempPath(), $"spica-session-{Environment.ProcessId}.json");
        try
        {
            var store = new FileSessionStore(path);
            var session = new AuthSession("42", "tok", "refresh", DateTimeOffset.MaxValue,
                new UserProfile("42", "测试", "测"), "state");
            store.SaveAsync(session).GetAwaiter().GetResult();
            Check(!File.Exists(path + ".tmp"), "会话保存不遗留临时文件");
            var loaded = store.LoadAsync().GetAwaiter().GetResult();
            Check(loaded is not null && loaded.UserId == "42" && loaded.Token == "tok",
                "会话保存后可读回");

            string before = File.ReadAllText(path);
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                bool canceled = false;
                try { store.SaveAsync(session with { Token = "new" }, cts.Token).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { canceled = true; }
                Check(canceled, "取消的会话保存向调用方抛出取消");
            }
            Check(File.ReadAllText(path) == before, "取消的会话保存不破坏已有会话文件");

            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                bool canceled = false;
                try { store.ClearAsync(cts.Token).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { canceled = true; }
                Check(canceled && File.Exists(path), "取消的会话清除保留文件并传出取消");
            }

            store.ClearAsync().GetAwaiter().GetResult();
            Check(!File.Exists(path) && store.LoadAsync().GetAwaiter().GetResult() is null,
                "清除会话后读回为空");
        }
        finally
        {
            try { File.Delete(path); } catch { }
            try { File.Delete(path + ".tmp"); } catch { }
        }
    }

    private static void SongMetadataRefresh()
    {
        var wrong = MakeSong("32100650", "《左手上篮》动画ED");
        var correct = MakeSong("32100650", "晴天");
        var local = new LocalState([new HistoryEntry(wrong, DateTimeOffset.Now)], [], PlayMode.Loop, 0.72f)
        {
            Playback = new PlaybackSnapshot([wrong], [0], [0], [], [], [], [], 0, PlayMode.Loop, 30f, true),
        };
        var catalog = new Catalog([], [], [], [], [], [], new Dictionary<string, LyricLine[]>());
        var player = new PlayerState(catalog, new DailyRecommend("", "", []), local);
        int track = player.IndexOf("32100650");
        Check(track >= 0 && player[track].Title == "《左手上篮》动画ED",
            "旧本地缓存中的错误标题可以加载");
        player.SetPlaylistSongs([correct]);
        Check(player[player.IndexOf("32100650")].Title == "晴天",
            "加载歌单后刷新同曲目元数据");
        Check(player.HistoryEntries[0].Song.Title == "晴天",
            "元数据刷新同步到历史记录");
        Check(player.ExportPlaybackSnapshot(30f)!.Songs[0].Title == "晴天",
            "元数据刷新同步到播放快照");

        var catalogWithCorrect = new Catalog([correct], [], [], [], [], [], new Dictionary<string, LyricLine[]>());
        var restored = new PlayerState(catalogWithCorrect, new DailyRecommend("", "", []), local);
        Check(restored[restored.IndexOf("32100650")].Title == "晴天",
            "本地历史不覆盖在线曲库的正确元数据");
        Check(restored.HistoryEntries[0].Song.Title == "晴天",
            "恢复历史时保留在线元数据");

        var flac = new Song("995881286", "小熊 (依然依然)", "金志文", "小熊 (依然依然)", 228, "", "FLAC",
            "", "", 0, true, "HASH_FLAC", "217907363", "3067");
        var qualityCatalog = new Catalog([flac], [], [], [], [], [], new Dictionary<string, LyricLine[]>());
        var qualityPlayer = new PlayerState(qualityCatalog, new DailyRecommend("", "", []));
        int sameTrack = qualityPlayer.AddSong(flac with { Quality = "128K", Source = "HASH_128" });
        Check(sameTrack == 0 && qualityPlayer[0].Quality == "FLAC" && qualityPlayer[0].Source == "HASH_FLAC",
            "私人 FM 同曲目低音质元数据不降级已有无损音质与音源");
        int upgraded = qualityPlayer.AddSong(flac with { Quality = "Hi-Res", Source = "HASH_HIRES" });
        Check(upgraded == 0 && qualityPlayer[0].Quality == "Hi-Res" && qualityPlayer[0].Source == "HASH_HIRES",
            "同曲目更高音质元数据可以升级音质与音源");
    }

    private static void SearchHistoryRules()
    {
        var backend = new FakeBackend();
        var saved = new LocalState([], [], PlayMode.Loop, 0.72f)
        {
            SearchHistory = ["  alpha  ", "ALPHA", "", "beta", "gamma", "d4", "d5", "d6", "d7", "d8", "d9", "d10", "d11"],
        };
        var local = new MemoryLocalStateStore();
        local.Save(saved);
        var store = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "content ready");

        Check(store.SearchHistory.Length == 10
            && store.SearchHistory[0] == "alpha"
            && store.SearchHistory[1] == "beta"
            && store.SearchHistory[9] == "d10",
            "启动时整理搜索历史：去空白、去重、只留最近 10 条");

        store.Search(" ALPHA ");
        WaitFor(store, () => store.Player!.SearchKeyword == "ALPHA" && !store.Player.SearchLoading, "搜索完成");
        Check(store.SearchHistory.Length == 10
            && store.SearchHistory[0] == "ALPHA"
            && store.SearchHistory[1] == "beta"
            && store.SearchHistory[9] == "d10",
            "重复搜索忽略大小写移到最前，不新增重复项");

        store.Search("新词");
        WaitFor(store, () => store.Player!.SearchKeyword == "新词" && !store.Player.SearchLoading, "新词搜索完成");
        Check(store.SearchHistory.Length == 10
            && store.SearchHistory[0] == "新词"
            && store.SearchHistory[1] == "ALPHA"
            && store.SearchHistory[9] == "d9",
            "新搜索放在最前，超过 10 条丢弃最旧的");

        store.Flush(force: true);
        var persisted = local.Load().SearchHistory;
        Check(persisted.Length == 10 && persisted[0] == "新词", "搜索历史随本机状态落盘");

        string path = Path.Combine(Path.GetTempPath(), $"spica-search-history-{Environment.ProcessId}.json");
        try
        {
            var file = new FileLocalStateStore(path);
            file.Save(saved with { SearchHistory = persisted });
            file.Flush();
            var loaded = file.Load();
            Check(loaded.SearchHistory.Length == 10 && loaded.SearchHistory[0] == "新词",
                "搜索历史写入状态文件后可读回");
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }

        store.ClearSearchHistory();
        Check(store.SearchHistory.Length == 0, "清空搜索历史");
        store.Flush(force: true);
        Check(local.Load().SearchHistory.Length == 0, "清空后的搜索历史落盘");
    }

    private static void DesktopLyricsPrefs()
    {
        Check(MathF.Abs(LocalState.Empty.DesktopLyricsFontSize - 28f) < 0.01f
            && LocalState.Empty.DesktopLyricsTranslation,
            "空状态默认使用标准字号与翻译开关");

        var backend = new FakeBackend();
        var local = new MemoryLocalStateStore();
        local.Save(new LocalState([], [], PlayMode.Loop, 0.72f)
        {
            DesktopLyricsFontSize = 999f,
            DesktopLyricsTranslation = false,
        });
        var store = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "content ready");
        Check(MathF.Abs(store.DesktopLyricsFontSize - 40f) < 0.01f, "桌面歌词字号越界时归一化到最近档位");
        Check(!store.DesktopLyricsTranslation, "桌面歌词翻译开关从本机状态恢复");

        store.SetDesktopLyricsFontSize(28f);
        store.SetDesktopLyricsFontSize(DesktopLyricsFont.Step(store.DesktopLyricsFontSize, 1));
        Check(MathF.Abs(store.DesktopLyricsFontSize - 34f) < 0.01f, "字号档位按步进切换");
        store.SetDesktopLyricsFontSize(33f);
        Check(MathF.Abs(store.DesktopLyricsFontSize - 34f) < 0.01f, "非档位字号吸附到最近档位");
        store.SetDesktopLyricsTranslation(true);
        store.Flush(force: true);
        var persisted = local.Load();
        Check(MathF.Abs(persisted.DesktopLyricsFontSize - 34f) < 0.01f && persisted.DesktopLyricsTranslation,
            "字号与翻译开关落盘");
    }

    private static void TrayLyricsPreference()
    {
        Check(LocalState.Empty.TrayLyrics, "菜单栏歌词默认显示");

        var local = new MemoryLocalStateStore();
        var store = new AppStore(new FakeBackend(), new NullSessions(), local, new ScriptedAudioPlayer());
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "content ready");
        store.SetTrayLyrics(false);
        Check(!store.TrayLyrics, "菜单栏歌词开关立即生效");
        store.Flush(force: true);
        Check(!local.Load().TrayLyrics, "隐藏菜单栏歌词随本机状态落盘");

        var restored = new AppStore(new FakeBackend(), new NullSessions(), local, new ScriptedAudioPlayer());
        restored.Start();
        WaitFor(restored, () => restored.Content == LoadState.Ready, "restored content ready");
        Check(!restored.TrayLyrics, "重启后保留隐藏菜单栏歌词设置");

        string path = Path.Combine(Path.GetTempPath(), $"spica-tray-lyrics-{Environment.ProcessId}.json");
        string songsPath = Path.ChangeExtension(path, ".songs.json");
        try
        {
            var file = new FileLocalStateStore(path);
            file.Save(new LocalState([], [], PlayMode.Loop, 0.72f) { TrayLyrics = false });
            file.Flush();
            Check(!new FileLocalStateStore(path).Load().TrayLyrics, "状态文件保存并恢复隐藏菜单栏歌词设置");

            File.WriteAllText(path, """{"Version":6,"Prefs":{}}""");
            Check(new FileLocalStateStore(path).Load().TrayLyrics, "旧状态文件缺少菜单栏歌词字段时默认显示");
        }
        finally
        {
            try { File.Delete(path); } catch { }
            try { File.Delete(songsPath); } catch { }
        }
    }

    private static void MiniWindowPrefs()
    {
        Check(LocalState.Empty.MiniAlwaysOnTop && LocalState.Empty.MiniLyricsVisible
            && LocalState.Empty.MiniX < 0 && LocalState.Empty.MiniY < 0,
            "小窗口默认置顶、显示歌词且未记录位置");

        var local = new MemoryLocalStateStore();
        var store = new AppStore(new FakeBackend(), new NullSessions(), local, new ScriptedAudioPlayer());
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "content ready");
        store.SetPlayMode(PlayMode.Sequential);
        Check(store.Player!.Mode == PlayMode.Sequential, "小窗口快捷控制可直接切换播放模式");
        store.SetPlayMode((PlayMode)99);
        Check(store.Player!.Mode == PlayMode.Sequential, "非法播放模式被忽略");
        store.SetMiniAlwaysOnTop(true);
        store.SetMiniLyricsVisible(false);
        store.SetMiniLyricsVisible(false);
        store.SetMiniPosition(120, 240);
        store.SetMiniPosition(120, 240);
        Check(store.MiniAlwaysOnTop && !store.MiniLyricsVisible && store.MiniX == 120 && store.MiniY == 240,
            "小窗口置顶、歌词显隐与位置立即生效");
        store.Flush(force: true);

        var restored = new AppStore(new FakeBackend(), new NullSessions(), local, new ScriptedAudioPlayer());
        restored.Start();
        WaitFor(restored, () => restored.Content == LoadState.Ready, "restored content ready");
        Check(restored.MiniAlwaysOnTop && !restored.MiniLyricsVisible && restored.MiniX == 120 && restored.MiniY == 240,
            "小窗口偏好随本机状态恢复");
        Check(restored.Player!.Mode == PlayMode.Sequential, "小窗口选择的播放模式随本机状态恢复");

        string path = Path.Combine(Path.GetTempPath(), $"spica-mini-{Environment.ProcessId}.json");
        string songsPath = Path.ChangeExtension(path, ".songs.json");
        try
        {
            var file = new FileLocalStateStore(path);
            file.Save(new LocalState([], [], PlayMode.Loop, 0.72f)
            {
                MiniAlwaysOnTop = true,
                MiniLyricsVisible = false,
                MiniX = 900,
                MiniY = 600,
            });
            file.Flush();
            var loaded = new FileLocalStateStore(path).Load();
            Check(loaded.MiniAlwaysOnTop && !loaded.MiniLyricsVisible
                && loaded.MiniX == 900 && loaded.MiniY == 600,
                "状态文件保存并恢复小窗口偏好");

            file.Save(new LocalState([], [], PlayMode.Loop, 0.72f) { MiniAlwaysOnTop = false });
            file.Flush();
            Check(!new FileLocalStateStore(path).Load().MiniAlwaysOnTop,
                "用户手动取消置顶后仍可持久化");

            File.WriteAllText(path, """{"Version":6,"Prefs":{}}""");
            var legacy = new FileLocalStateStore(path).Load();
            Check(legacy.MiniAlwaysOnTop && legacy.MiniLyricsVisible
                && legacy.MiniX < 0 && legacy.MiniY < 0,
                "旧状态文件缺少小窗口字段时默认置顶");
        }
        finally
        {
            try { File.Delete(path); } catch { }
            try { File.Delete(songsPath); } catch { }
        }
    }

    private static void SettingsPreferences()
    {
        Check(LocalState.Empty.CheckUpdates, "启动时检查更新默认开启");
        Check(LocalState.Empty.ThemeId is null, "主题默认跟随系统");
        Check(LocalState.Empty.FrameRateLimit == 0, "帧率上限默认不限制");

        var local = new MemoryLocalStateStore();
        var cacheBackend = new FakeBackend();
        var store = new AppStore(cacheBackend, new NullSessions(), local, new ScriptedAudioPlayer());
        Check(store.ShowPageSkeleton(Page.Daily) && !store.ShowPageSkeleton(Page.Settings),
            "设置页加载时不平铺歌曲列表骨架");
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "content ready");
        Check(store.CheckUpdates && store.ThemeId is null && store.FrameRateLimit == 0, "设置初始值来自本机状态");
        Check(store.CanConfigureCoverCache && store.CoverCacheEnabled && store.CoverCacheLimitMB == 512,
            "封面缓存设置初始值来自后端");
        Check(store.SetCoverCacheEnabled(false) && !store.CoverCacheEnabled, "封面缓存开关立即生效");
        Check(cacheBackend.CoverCacheClearCalls == 1, "关闭封面缓存时由后端清理磁盘缓存");
        Check(store.SetCoverCacheLimitMB(1024)
            && !store.CoverCacheEnabled && store.CoverCacheLimitMB == 1024, "缓存上限立即生效并保留开关状态");
        Check(store.SetCoverCacheEnabled(true)
            && store.CoverCacheEnabled && store.CoverCacheLimitMB == 1024, "重新开启缓存保留上限设置");
        Check(store.ClearCoverCache() == 0 && cacheBackend.CoverCacheClearCalls == 3, "清理封面缓存走后端统一入口");
        store.SetTheme(AppThemes.Light);
        Check(store.ThemeId == AppThemes.Light, "主题切换为浅色");
        store.SetTheme(AppThemes.Dark);
        Check(store.ThemeId == AppThemes.Dark, "主题切换为深色");
        store.SetTheme(null);
        Check(store.ThemeId is null, "主题可恢复跟随系统");
        store.SetCheckUpdates(false);
        Check(!store.CheckUpdates, "关闭启动时检查更新");
        store.SetFrameRateLimit(120);
        Check(store.FrameRateLimit == 120, "帧率上限立即生效");
        store.SetFrameRateLimit(100);
        Check(store.FrameRateLimit == 90, "非档位帧率吸附到最近档位");
        store.SetFrameRateLimit(120);
        store.Flush(force: true);
        var persisted = local.Load();
        Check(persisted.ThemeId is null && !persisted.CheckUpdates && persisted.FrameRateLimit == 120,
            "主题、更新开关与帧率上限落盘");

        string path = Path.Combine(Path.GetTempPath(), $"spica-settings-{Environment.ProcessId}.json");
        string songsPath = Path.ChangeExtension(path, ".songs.json");
        try
        {
            var file = new FileLocalStateStore(path);
            file.Save(new LocalState([], [], PlayMode.Loop, 0.72f)
            {
                ThemeId = AppThemes.Light,
                CheckUpdates = false,
                FrameRateLimit = 90,
            });
            file.Flush();
            var loaded = new FileLocalStateStore(path).Load();
            Check(loaded.ThemeId == AppThemes.Light && !loaded.CheckUpdates && loaded.FrameRateLimit == 90,
                "状态文件保存并恢复主题、更新开关与帧率上限");

            var reset = new FileLocalStateStore(path);
            reset.Save(new LocalState([], [], PlayMode.Loop, 0.72f)
            {
                ThemeId = null,
                CheckUpdates = true,
                FrameRateLimit = 0,
            });
            reset.Flush();
            var restored = new FileLocalStateStore(path).Load();
            Check(restored.ThemeId is null && restored.CheckUpdates && restored.FrameRateLimit == 0,
                "状态文件保存并恢复跟随系统、更新开关与不限制帧率");

            File.WriteAllText(path, """{"Version":6,"Prefs":{"ThemeLight":true}}""");
            var legacyLight = new FileLocalStateStore(path).Load();
            Check(legacyLight.ThemeId == AppThemes.Light, "旧浅色布尔设置迁移为浅色主题");

            File.WriteAllText(path, """{"Version":6,"Prefs":{"ThemeLight":false}}""");
            var legacyDark = new FileLocalStateStore(path).Load();
            Check(legacyDark.ThemeId == AppThemes.Dark, "旧深色布尔设置迁移为深色主题");

            File.WriteAllText(path, """{"Version":6,"Prefs":{}}""");
            var legacy = new FileLocalStateStore(path).Load();
            Check(legacy.CheckUpdates && legacy.ThemeId is null && legacy.FrameRateLimit == 0,
                "旧状态文件缺少设置字段时使用默认值");
        }
        finally
        {
            try { File.Delete(path); } catch { }
            try { File.Delete(songsPath); } catch { }
        }
    }

    private static void LocalDataCacheMaintenance()
    {
        const string Managed = "0123456789abcdef.png";
        const string ManagedTemp = "0123456789abcdef.png.123.tmp";
        string root = Path.Combine(Path.GetTempPath(), $"spica-localdata-{Environment.ProcessId}");
        string? previous = Environment.GetEnvironmentVariable("SPICA_KG_STATE_DIR");
        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            string covers = Path.Combine(root, "covers");
            Directory.CreateDirectory(covers);
            File.WriteAllBytes(Path.Combine(covers, Managed), new byte[100]);
            File.WriteAllBytes(Path.Combine(covers, ManagedTemp), new byte[10]);
            File.WriteAllBytes(Path.Combine(covers, "user-photo.png"), new byte[50]);
            Environment.SetEnvironmentVariable("SPICA_KG_STATE_DIR", root);
            Check(CoverCacheLocation.DefaultDirectory == covers, "封面缓存目录固定跟随数据目录");
            Check(CoverCacheLocation.IsManagedCoverFile(Managed) && !CoverCacheLocation.IsManagedCoverFile("user-photo.png")
                && CoverCacheLocation.IsManagedTempFile(ManagedTemp) && !CoverCacheLocation.IsManagedTempFile("user.tmp"),
                "封面缓存文件命名过滤");

            var usage = LocalData.MeasureCoverCache();
            Check(usage.Files == 1 && usage.Bytes == 100, "统计封面缓存占用忽略用户文件");
            Check(LocalData.ClearCoverCache() == 2, "清理封面缓存删除受管封面与临时文件");
            Check(File.Exists(Path.Combine(covers, "user-photo.png")), "清理封面缓存保留目录中的用户文件");
            usage = LocalData.MeasureCoverCache();
            Check(usage.Files == 0 && usage.Bytes == 0, "清理后封面缓存占用归零");
        }
        finally
        {
            Environment.SetEnvironmentVariable("SPICA_KG_STATE_DIR", previous);
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
        }
    }
}
