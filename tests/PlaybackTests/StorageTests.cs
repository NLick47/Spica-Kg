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
                int songCount = 0;
                foreach (var _ in root.GetProperty("Songs").EnumerateObject()) songCount++;
                Check(root.GetProperty("Version").GetInt32() == 5, "状态文件使用新版本结构");
                Check(songCount == 1, "歌曲元数据按 Id 去重保存");
                Check(!root.GetProperty("History")[0].TryGetProperty("Song", out _)
                    && root.GetProperty("History")[0].GetProperty("SongId").GetString() == "s1",
                    "历史记录只保存歌曲引用");
                var playback = root.GetProperty("Playback");
                Check(playback.GetProperty("Playing").GetString() == "s1"
                    && playback.GetProperty("ResumeAnchor").GetString() == "s1"
                    && !playback.TryGetProperty("Songs", out _),
                    "播放快照以歌曲 Id 引用保存且不重复歌曲对象");
            }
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
}
