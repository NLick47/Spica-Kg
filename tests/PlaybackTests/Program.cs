using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SpicaKg;
using SpicaKg.App;
using SpicaKg.Backend;
using SpicaKg.Playback;

internal static class Program
{
    private static int _failures;

    private static void Check(bool ok, string name, string? detail = null)
    {
        if (ok)
        {
            Console.WriteLine("ok   " + name);
        }
        else
        {
            Console.WriteLine("FAIL " + name + (string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")"));
            _failures++;
        }
    }

    private static int Main()
    {
        RestoredTrackResumesAtSavedPosition();
        SeekDuringPrepareUpdatesTarget();
        PauseDuringPrepareUsesIntent();
        SeekWhilePlayingNeverBacktracks();
        RestoredNearEndStartsFromZero();
        NavigationBugs();
        PlaybackRefinementTests();
        SearchHistoryRules();
        DesktopLyricsPrefs();
        QualityFallbackByAuth();
        AutoCheckInOncePerDay();
        AudioPlayerSelection();
        AppUpdateCheckerTests();
        if (OperatingSystem.IsMacOS()) MacPlayerSeeksBeforePlaying();
        if (OperatingSystem.IsMacOS()) MacNowPlayingUpdates();
        if (OperatingSystem.IsWindows()) WindowsPlayerSeeksBeforePlaying();
        Console.WriteLine(_failures == 0 ? "all playback tests passed" : $"{_failures} failure(s)");
        return _failures == 0 ? 0 : 1;
    }

    private static Song MakeSong(int duration = 240) => new(
        "id1", "Test Song", "Artist", "Album", duration, "", "320K", "", "", 0, false, "hash1");

    private static Song MakeSong(string id, string title, int duration = 240) => new(
        id, title, "Artist", "Album", duration, "", "320K", "", "", 0, false, "hash-" + id);

    private static Song[] MakeSongs(int count)
    {
        var songs = new Song[count];
        for (int i = 0; i < count; i++)
            songs[i] = MakeSong("s" + i, "Song " + i);
        return songs;
    }

    private static string CurrentId(AppStore store) => store.Player!.Current.Id;

    private static void NavigationBugs()
    {
        // 上一曲历史栈：不能回退时又把当前歌压回历史，导致在 B/C 之间来回跳
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(3));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;

            store.PlayFrom(player.Daily.Tracks, 0);
            store.Next();
            store.Next();
            Check(CurrentId(store) == "s2", "历史栈测试前置：连续下一曲到第三首");
            store.Prev();
            Check(CurrentId(store) == "s1", "上一曲回到上一首");
            store.Prev();
            Check(CurrentId(store) == "s0", "连续上一曲继续回退而不是来回跳");
            store.Prev();
            Check(CurrentId(store) == "s2", "历史栈为空后按循环上下文回绕到最后一首");
        }

        // PlayFrom 从中间点播：下一曲应按列表先后顺序走，而不是跳回第一首
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;

            store.PlayFrom(player.Daily.Tracks, 2);
            Check(CurrentId(store) == "s2", "PlayFrom 从列表中间点播");
            store.Next();
            Check(CurrentId(store) == "s3", "中间点播后下一曲是列表下一首");
            store.Next();
            Check(CurrentId(store) == "s0", "播到列表末尾后回绕到第一首");
            store.Next();
            Check(CurrentId(store) == "s1", "回绕后继续按列表顺序播放");
            store.Next();
            Check(CurrentId(store) == "s2", "完整走完一轮回到起始歌曲");
        }

        // 没有注册到页面列表的临时上下文（频道/榜单）也要能正确回绕，不能跳到全局曲库顺序
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            int x = player.AddSong(MakeSong("x", "Channel X"));
            int y = player.AddSong(MakeSong("y", "Channel Y"));
            int z = player.AddSong(MakeSong("z", "Channel Z"));

            store.PlayAll([x, y, z]);
            Check(CurrentId(store) == "x", "临时上下文从第一首开始");
            store.Next();
            Check(CurrentId(store) == "y", "临时上下文下一曲按上下文走");
            store.Next();
            Check(CurrentId(store) == "z", "临时上下文继续按上下文走");
            store.Next();
            Check(CurrentId(store) == "x", "临时上下文播完后在上下文内回绕");
        }

        // 直接 Play(track) 不能沿用上一份上下文的队列
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;

            store.PlayAll(player.Daily.Tracks);
            int d = player.IndexOf("s3");
            store.Play(d);
            Check(player.QueueCount == 0, "无上下文直接播放单曲时清空旧队列");
            store.Next();
            Check(CurrentId(store) == "s3", "单曲上下文下一曲不跳进旧列表");
        }

        // 随机播放：播放列表不能按原始顺序排队，且一轮内每首都要轮到
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(6));
            var saved = new LocalState([], [], PlayMode.Shuffle, 0.72f);
            var store = NewStore(backend, new ScriptedAudioPlayer(), saved);
            var player = store.Player!;
            Check(player.Mode == PlayMode.Shuffle, "随机播放模式从状态恢复");

            var firstNext = new HashSet<string>();
            for (int round = 0; round < 24; round++)
            {
                store.PlayAll(player.Daily.Tracks);
                var seen = new HashSet<string> { CurrentId(store) };
                store.Next();
                firstNext.Add(CurrentId(store));
                seen.Add(CurrentId(store));
                for (int i = 1; i < 6; i++)
                {
                    store.Next();
                    seen.Add(CurrentId(store));
                }
                if (seen.Count != 6)
                {
                    Check(false, "随机播放一轮内覆盖全部歌曲", $"round={round} seen={seen.Count}");
                    break;
                }
                if (round == 23)
                    Check(true, "随机播放一轮内覆盖全部歌曲");
            }
            Check(firstNext.Count > 1, "随机播放首曲不是固定按列表顺序", $"distinct={firstNext.Count}");
        }

        // 常规模式切到随机播放时也要打乱当前待播队列
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(6));
            var firstNext = new HashSet<string>();
            for (int round = 0; round < 24; round++)
            {
                var store = NewStore(backend, new ScriptedAudioPlayer());
                var player = store.Player!;
                store.PlayAll(player.Daily.Tracks);
                store.CycleMode(); // Loop -> Single
                store.CycleMode(); // Single -> Shuffle
                store.Next();
                firstNext.Add(CurrentId(store));
            }
            Check(firstNext.Count > 1, "切到随机播放后待播顺序已打乱", $"distinct={firstNext.Count}");
        }

        // 自动跳过无法播放的歌曲时，不应把失败歌曲压进上一曲历史
        {
            var backend = new FakeBackend();
            var songs = MakeSongs(3);
            backend.UseSongs(songs);
            backend.FailingSongIds.Add("s1");
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;

            store.PlayFrom(player.Daily.Tracks, 0);
            store.Next();
            WaitFor(store, () => CurrentId(store) == "s2", "无法播放时跳到下一首");
            store.Prev();
            Check(CurrentId(store) == "s0", "失败跳过的歌曲不进入上一曲历史");
        }

        // Sequential 模式下第一首按上一曲应保持当前歌曲
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(3));
            var saved = new LocalState([], [], PlayMode.Sequential, 0.72f);
            var store = NewStore(backend, new ScriptedAudioPlayer(), saved);
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.Prev();
            Check(CurrentId(store) == "s0", "顺序播放第一首按上一曲不跳到列表末尾");
        }

        // Sequential 模式从中间点播：只向后播到列表末尾，不应回绕到列表开头
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var saved = new LocalState([], [], PlayMode.Sequential, 0.72f);
            var store = NewStore(backend, new ScriptedAudioPlayer(), saved);
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 2);
            Check(CurrentId(store) == "s2", "顺序播放从中间点播");
            store.Next();
            Check(CurrentId(store) == "s3", "顺序播放继续到列表最后一首");
            store.Next();
            Check(CurrentId(store) == "s3", "顺序播放播到最后一首后停住不回绕");
        }

        // 从待播队列移除的歌曲，下一轮循环不应再出现
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayAll(player.Daily.Tracks);
            store.RemoveQueueAt(0); // 移除 B
            store.Next();
            Check(CurrentId(store) == "s2", "移除队列后的下一首");
            store.Next();
            Check(CurrentId(store) == "s3", "继续播放后面的歌曲");
            store.Next();
            Check(CurrentId(store) == "s0", "播完一轮回到第一首");
            store.Next();
            Check(CurrentId(store) == "s2", "下一轮不再播放已从队列移除的歌曲");
        }

        // 下一首播放会移动歌曲位置，本轮后续不应再重复出现
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayAll(player.Daily.Tracks);
            int c = player.IndexOf("s2");
            store.PlayNext(c);
            var sequence = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                store.Next();
                sequence.Add(CurrentId(store));
            }
            Check(string.Join(",", sequence) == "s2,s1,s3,s0,s1",
                "下一首播放把歌曲移到当前之后且本轮不再重复", string.Join(",", sequence));
        }
    }

    private static void PlaybackRefinementTests()
    {
        // 上一曲永远直接切歌：即使当前位置超过 3 秒，也不能先回开头
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(3));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.Seek(5f);
            Check(player.Position > 3f, "上一曲测试前置：当前位置超过 3 秒", player.Position.ToString());
            store.Prev();
            Check(CurrentId(store) == "s2", "超过 3 秒点上一曲也直接切歌");
        }

        // 上一曲后下一首优先走前进历史
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.Next();
            store.Prev();
            Check(CurrentId(store) == "s0", "上一曲回到上一首");
            store.Next();
            Check(CurrentId(store) == "s1", "上一曲后再下一首回到原曲而不是跳过");
        }

        // 首曲按上一曲回绕末尾后，下一首继续按循环顺序走
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(3));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.Prev();
            Check(CurrentId(store) == "s2", "首曲上一曲回绕到列表末尾");
            store.Next();
            Check(CurrentId(store) == "s0", "回绕后下一首回到列表开头");
            store.Next();
            Check(CurrentId(store) == "s1", "回绕后继续按循环顺序前进");
            store.Next();
            Check(CurrentId(store) == "s2", "回绕后再次走完一轮");
        }

        // 跨轮次边界按上一曲后，下一首继续按循环顺序且不重复/遗漏
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(3));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.Next(); // s1
            store.Next(); // s2
            store.Next(); // s0（进入下一轮）
            store.Prev();
            Check(CurrentId(store) == "s2", "跨轮次边界上一曲回到上一首");
            store.Next();
            Check(CurrentId(store) == "s0", "跨轮次回退后下一首回到轮次起点");
            store.Next();
            Check(CurrentId(store) == "s1", "跨轮次回退后继续下一首");
            store.Next();
            Check(CurrentId(store) == "s2", "跨轮次回退后顺序完整不重复");
        }

        // 新上下文清空历史，上一曲回到新列表的上一首
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.Next();
            store.PlayFrom(player.Daily.Tracks, 2);
            store.Prev();
            Check(CurrentId(store) == "s1", "新上下文上一曲回到新列表上一首");
        }

        // ClearQueue 必须真正停止自动续播和手动下一首
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.ClearQueue();
            Check(player.QueueCount == 0 && player.QueueCleared, "清空队列后队列计数为 0");
            Check(player.TakeNext(false) == -1 && player.TakeNext(true) == -1,
                "清空队列后不再从旧上下文续播");
            store.Next();
            Check(CurrentId(store) == "s0" && store.TakeNotice() is { } notice && notice.Contains("队列已清空"),
                "清空队列后点下一首给出提示且不切歌");
        }

        // 从队列中间点播：前面条目被丢弃且之后不再重复出现
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.PlayQueueAt(1); // 点播 s2，丢弃 s1
            Check(CurrentId(store) == "s2" && player.QueueCount == 1 && player.QueueAt(0) == player.IndexOf("s3"),
                "队列点播从选中曲目开始并丢弃前面项");
            store.Next();
            Check(CurrentId(store) == "s3", "队列点播后继续后续项");
            store.Next();
            Check(CurrentId(store) == "s0", "队列点播后回绕到上下文开头");
            store.Next();
            Check(CurrentId(store) == "s2", "被跳过的队列项后续不再出现");
        }

        // 队列移动本轮生效，下一轮恢复上下文顺序
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.MoveQueue(2, 0); // [s3, s1, s2]
            store.Next();
            Check(CurrentId(store) == "s3", "移动队列后首先播放移动项");
            store.Next();
            Check(CurrentId(store) == "s1", "继续按移动后的顺序播放");
            store.Next();
            Check(CurrentId(store) == "s2", "移动队列本轮顺序保持");
            store.Next();
            Check(CurrentId(store) == "s0", "移动队列后下一轮回到第一首");
            store.Next();
            Check(CurrentId(store) == "s3", "移动队列后的顺序保留到下一轮");
        }

        // 移动队列后按上一曲再下一曲能回到原曲
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.MoveQueue(2, 0); // [s3, s1, s2]
            store.Next(); // s3
            store.Next(); // s1
            store.Prev();
            Check(CurrentId(store) == "s3", "移动队列后上一曲回到上一首");
            store.Next();
            Check(CurrentId(store) == "s1", "移动队列后上一曲再下一曲回到原曲");
        }

        // 大列表不再被 256 上限截断
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(300));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            player.PlayAll(player.Daily.Tracks);
            Check(player.QueueCount == 299, "300 首列表队列完整入队", player.QueueCount.ToString());
            bool ordered = true;
            for (int i = 1; i < 300; i++)
            {
                int next = player.TakeNext();
                if (next != i) { ordered = false; break; }
            }
            Check(ordered, "300 首列表按顺序完整走完一轮");
            Check(player.TakeNext() == 0, "大列表一轮结束后回绕到起始曲");
        }

        // AddToQueue 支持上下文外的曲目，并拒绝重复/上下文内曲目
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(3));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            int extra = player.AddSong(MakeSong("x", "Extra"));
            store.PlayFrom(player.Daily.Tracks, 0);
            store.AddToQueue(extra);
            Check(player.QueueCount == 3 && player.QueueAt(2) == extra && player.QueueOriginAt(2) == QueueOrigin.ManualTail,
                "添加上下文外曲目到队尾");
            store.AddToQueue(extra);
            Check(store.TakeNotice() is { } dup && dup.Contains("已在播放队列中"), "重复添加队列给出提示");
            store.AddToQueue(player.IndexOf("s1"));
            Check(store.TakeNotice() is { } inContext && inContext.Contains("已在播放队列中"),
                "上下文内曲目不能再重复手动入队");
            store.Next(); // s1
            store.Next(); // s2
            store.Next(); // extra
            Check(CurrentId(store) == "x", "手动追加曲目在队尾播放");
            store.Next();
            Check(CurrentId(store) == "s0", "手动追加曲目之后回到循环上下文");
        }

        // 模式切换保留手动队列，并正确增删回绕项
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            int front = player.AddSong(MakeSong("front", "Front"));
            int tail = player.AddSong(MakeSong("tail", "Tail"));
            store.PlayFrom(player.Daily.Tracks, 0);
            store.PlayNext(front);
            store.AddToQueue(tail);
            store.CycleMode(); // Loop -> Single
            Check(player.QueueAt(0) == front && player.QueueAt(player.QueueCount - 1) == tail
                && player.QueueOriginAt(0) == QueueOrigin.ManualFront
                && player.QueueOriginAt(player.QueueCount - 1) == QueueOrigin.ManualTail,
                "切换单曲循环保留手动队首/队尾");
            store.CycleMode(); // Single -> Shuffle
            Check(player.QueueAt(0) == front && player.QueueAt(player.QueueCount - 1) == tail,
                "切到随机播放保留手动队首/队尾");

            var sequential = new LocalState([], [], PlayMode.Sequential, 0.72f);
            var seqStore = NewStore(backend, new ScriptedAudioPlayer(), sequential);
            var seqPlayer = seqStore.Player!;
            seqStore.PlayFrom(seqPlayer.Daily.Tracks, 2); // s2, upcoming [s3]
            seqPlayer.SetMode(PlayMode.Loop);
            Check(seqPlayer.QueueCount == 3, "顺序切换列表循环后补齐回绕项", seqPlayer.QueueCount.ToString());
            seqStore.Next();
            Check(CurrentId(seqStore) == "s3", "切换循环后下一首仍按顺序");
            seqStore.Next();
            Check(CurrentId(seqStore) == "s0", "切换循环后补齐列表开头回绕");
        }

        // 快照恢复：当前曲、进度、正向/反向历史、待播队列一致
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var local = new MemoryLocalStateStore();
            var store = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
            store.Start();
            WaitFor(store, () => store.Content == LoadState.Ready, "快照测试内容就绪");
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.Next(); // s1
            store.Next(); // s2
            store.Prev(); // s1，后续队列按上下文重建为 [s2, s3, s0]
            store.Flush(force: true);
            var snapshot = local.Load().Playback;
            Check(snapshot is not null && snapshot.Upcoming.Length == 3 && snapshot.Songs.Length >= 1,
                "播放快照写入状态");
            var restored = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
            restored.Start();
            WaitFor(restored, () => restored.Content == LoadState.Ready, "快照恢复内容就绪");
            Check(CurrentId(restored) == "s1", "快照恢复当前曲目");
            Check(restored.Player!.QueueCount == 3, "快照恢复待播队列");
            restored.Next();
            Check(CurrentId(restored) == "s2", "快照恢复后继续队列");
            restored.Next();
            Check(CurrentId(restored) == "s3", "快照恢复后继续后续项");
            restored.Next();
            Check(CurrentId(restored) == "s0", "快照恢复后循环回绕");
            restored.Next();
            Check(CurrentId(restored) == "s1", "快照恢复后继续循环");

            string path = Path.Combine(Path.GetTempPath(), $"spica-playback-snapshot-{Environment.ProcessId}.json");
            try
            {
                var fileStore = new FileLocalStateStore(path);
                fileStore.Save(local.Load());
                var loaded = fileStore.Load();
                Check(loaded.Playback is not null
                    && loaded.Playback.Upcoming.Length == 3
                    && loaded.Playback.Playing >= 0
                    && loaded.Playback.Songs.Length >= 1,
                    "播放快照可写入文件并读回");
            }
            finally
            {
                try { File.Delete(path); } catch { }
            }
        }

        // 快照恢复：非上下文曲目的前进/后退历史
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(3));
            var local = new MemoryLocalStateStore();
            var store = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
            store.Start();
            WaitFor(store, () => store.Content == LoadState.Ready, "前进历史快照内容就绪");
            var player = store.Player!;
            int extra = player.AddSong(MakeSong("x", "Extra"));
            store.PlayFrom(player.Daily.Tracks, 0);
            store.PlayNext(extra);
            store.Next(); // extra（手动曲目）
            store.Next(); // s1
            store.Prev(); // 回到 extra，s1 进入前进历史
            Check(CurrentId(store) == "x", "手动曲目上一曲回到手动曲目");
            store.Flush(force: true);
            var restored = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
            restored.Start();
            WaitFor(restored, () => restored.Content == LoadState.Ready, "前进历史快照恢复就绪");
            Check(CurrentId(restored) == "x", "快照恢复手动当前曲目");
            restored.Next();
            Check(CurrentId(restored) == "s1", "快照恢复前进历史到上下文曲目");
            restored.Next();
            Check(CurrentId(restored) == "s2", "快照恢复后继续上下文队列");
            restored.Next();
            Check(CurrentId(restored) == "s0", "快照恢复后上下文循环");
        }

        // 音质切换事务化：失败保持原播放与原偏好，不跳歌
        {
            var session = new AuthSession("42", "tok", "", DateTimeOffset.MaxValue,
                new UserProfile("42", "测试", "测"), "state");
            var backend = new FakeBackend { RestoreSession = session };
            var local = new MemoryLocalStateStore();
            local.Save(new LocalState([], [], PlayMode.Loop, 0.72f) { Quality = "flac" });
            var audio = new ScriptedAudioPlayer();
            var store = new AppStore(backend, new StaticSessions(session), local, audio);
            store.Start();
            WaitFor(store, () => store.Content == LoadState.Ready, "音质测试内容就绪");
            var player = store.Player!;
            store.Play(0);
            WaitStep(store, () => audio.LoadCount == 1 && audio.State == PlaybackState.Playing
                && backend.LastQuality == "flac", "初始无损加载播放");
            int loadsBefore = audio.LoadCount;

            backend.HoldUrl = true;
            store.SetQuality("320");
            Check(player.Quality == "320", "音质切换先乐观提交显示");
            WaitFor(store, () => backend.LastQuality == "320", "音质切换请求发出");
            Check(audio.LoadCount == loadsBefore && audio.State == PlaybackState.Playing,
                "音质切换取地址期间保持原播放不动");
            backend.ReleaseUrlFailure();
            WaitFor(store, () => player.Quality == "flac", "音质切换失败回滚偏好");
            Check(CurrentId(store) == "id1" && audio.LoadCount == loadsBefore,
                "音质切换失败不切歌且不重新加载");
            Check(store.TakeNotice() is { } failed && failed.Contains("无法切换"), "音质切换失败给出提示");
            store.Flush(force: true);
            Check(local.Load().Quality == "flac", "音质切换失败恢复持久化偏好");

            backend.HoldUrl = true;
            store.SetQuality("128");
            WaitFor(store, () => backend.LastQuality == "128", "切换标准音质请求");
            backend.ReleaseUrl();
            WaitFor(store, () => audio.LoadCount == loadsBefore + 1, "音质切换成功后重新加载");
            Check(player.Quality == "128", "音质切换成功更新偏好");
            store.Flush(force: true);
            Check(local.Load().Quality == "128", "音质切换成功落盘");

            // 后端回退到低音质：保留用户偏好，提示实际降级
            backend.HoldUrl = true;
            store.SetQuality("flac");
            WaitFor(store, () => backend.LastQuality == "flac", "切换无损请求");
            backend.ReleaseUrl(actualQuality: "320");
            WaitFor(store, () => audio.LoadCount == loadsBefore + 2, "降级回退后重新加载");
            Check(player.Quality == "flac" && store.TakeNotice() is { } degraded
                && degraded.Contains("无损") && degraded.Contains("高品"),
                "后端音质降级保留偏好并提示实际音质");

            // 音质解析抛异常时同样回滚，不破坏当前播放
            backend.HoldUrl = true;
            store.SetQuality("high");
            Check(player.Quality == "high", "音质异常测试前置：乐观提交 Hi-Res");
            WaitFor(store, () => backend.LastQuality == "high", "Hi-Res 请求发出");
            int loadsBeforeError = audio.LoadCount;
            backend.ReleaseUrlException("timeout");
            WaitFor(store, () => player.Quality == "flac", "音质请求异常回滚偏好");
            Check(audio.LoadCount == loadsBeforeError && CurrentId(store) == "id1"
                && store.TakeNotice() is { } errorNotice && errorNotice.Contains("网络异常"),
                "音质请求异常不切歌不重载并提示网络异常");
        }
    }

    private static LyricLine[] MakeLyrics() =>
    [
        new LyricLine(0, "line0"),
        new LyricLine(100, "line100"),
        new LyricLine(150, "line150"),
        new LyricLine(200, "line200"),
        new LyricLine(230, "line230"),
    ];

    private static AppStore NewStore(FakeBackend backend, ScriptedAudioPlayer audio, LocalState? saved = null)
    {
        var local = new MemoryLocalStateStore();
        if (saved is not null) local.Save(saved);
        var store = new AppStore(backend, new NullSessions(), local, audio);
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "content ready");
        return store;
    }

    private static void WaitFor(AppStore store, Func<bool> condition, string what, int timeoutMs = 3000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException($"等待超时：{what}");
            Thread.Sleep(2);
            store.Pump();
        }
        store.Pump();
    }

    private static void Step(AppStore store, int frames = 1)
    {
        for (int i = 0; i < frames; i++)
        {
            store.Update();
            store.Pump();
        }
    }

    private static void WaitStep(AppStore store, Func<bool> condition, string what, int timeoutMs = 3000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException($"等待超时：{what}");
            Thread.Sleep(2);
            Step(store);
        }
    }

    
    private static void RestoredTrackResumesAtSavedPosition()
    {
        var backend = new FakeBackend();
        var song = MakeSong();
        var saved = new LocalState([], [], PlayMode.Loop, 0.72f)
        {
            Playback = new PlaybackSnapshot([song], [0], [0], [], [], [], 0, PlayMode.Loop, 134.6f, true),
        };
        var audio = new ScriptedAudioPlayer();
        var store = NewStore(backend, audio, saved);
        var player = store.Player!;

        Check(player.Playing == 0 && MathF.Abs(player.Position - 134.6f) < 0.001f
            && !player.IsPlaying && !player.Loading, "退出恢复后停在保存位置但不自动出声");
        Check(audio.LoadCount == 0, "退出恢复不会提前加载音频");

        store.TogglePlay();
        Check(player.Loading && player.IsPlaying, "点播放后进入播放准备状态");
        WaitFor(store, () => audio.LoadCount == 1, "加载音频");
        Check(audio.LastStartAt is { } start && Math.Abs(start - 134.6) < 0.001, "加载目标等于保存位置");
        Check(audio.LastAutoPlay == true, "加载期间保持播放意图");

        bool alwaysSynced = true;
        bool reachedPlaying = false;
        for (int i = 0; i < 60; i++)
        {
            Step(store);
            if (MathF.Abs(player.Position - (float)audio.Position) > 0.002f) alwaysSynced = false;
            if (player.LyricIndex() != ExpectedLyric(audio.Position)) alwaysSynced = false;
            if (audio.State == PlaybackState.Playing && !reachedPlaying)
                reachedPlaying = audio.Position >= 134.6;
        }
        Check(alwaysSynced, "加载到播放的每一帧歌词时间都等于音频时间");
        Check(reachedPlaying && player.Position > 134.6f, "播放从保存位置继续前进");
    }

    
    private static void SeekDuringPrepareUpdatesTarget()
    {
        var backend = new FakeBackend { HoldUrl = true };
        var audio = new ScriptedAudioPlayer();
        var store = NewStore(backend, audio);
        store.Play(0);
        Step(store, 2);
        Check(store.Player!.Position == 0f && audio.LoadCount == 0, "取地址中尚未加载音频");

        store.Seek(50f);
        Check(MathF.Abs(store.Player.Position - 50f) < 0.001f, "取地址中拖动进度立即改变唯一时间");
        Check(audio.LoadCount == 0, "取地址中只记录目标，不直接操作音频");

        backend.ReleaseUrl();
        WaitFor(store, () => audio.LoadCount == 1, "URL 到达后加载音频");
        Check(audio.LastStartAt is { } start && Math.Abs(start - 50) < 0.001, "加载目标是最新的拖动位置");
        Check(audio.LastAutoPlay == true, "拖动进度不改变播放意图");
        Step(store, 40);
        Check(audio.State == PlaybackState.Playing && store.Player.Position >= 50f, "从最新目标位置开始出声");
    }

    private static void PauseDuringPrepareUsesIntent()
    {
        var backend = new FakeBackend { HoldUrl = true };
        var audio = new ScriptedAudioPlayer();
        var store = NewStore(backend, audio);
        store.Play(0);
        Step(store, 1);
        store.TogglePlay(); 
        Check(!store.Player!.IsPlaying && store.Player.Loading, "取地址中可以取消自动播放意图");
        backend.ReleaseUrl();
        WaitFor(store, () => audio.LoadCount == 1, "URL 到达");
        Check(audio.LastAutoPlay == false, "取消自动播放后不直接出声");
        Step(store, 20);
        Check(audio.State == PlaybackState.Paused && !store.Player.IsPlaying && !store.Player.Loading,
            "加载完成后停在起点且不播放");
        store.TogglePlay();
        Step(store, 10);
        Check(audio.State == PlaybackState.Playing && store.Player.IsPlaying, "再次点播放从暂停位置继续");
    }

    
    private static void SeekWhilePlayingNeverBacktracks()
    {
        var backend = new FakeBackend();
        var audio = new ScriptedAudioPlayer { ReadyFrames = 2, SeekFrames = 4 };
        var store = NewStore(backend, audio);
        store.Play(0);
        WaitStep(store, () => audio.State == PlaybackState.Playing, "开始播放");
        Step(store, 10);
        var player = store.Player!;
        float before = player.Position;
        Check(before > 0f, "播放进度在前进");

        store.Seek(200f);
        bool synced = MathF.Abs(player.Position - (float)audio.Position) < 0.001f && MathF.Abs(player.Position - 200f) < 0.001f;
        bool backtracked = false;
        bool resumed = false;
        for (int i = 0; i < 30; i++)
        {
            Step(store);
            if (MathF.Abs(player.Position - (float)audio.Position) > 0.002f) synced = false;
            if (player.LyricIndex() != ExpectedLyric(audio.Position)) synced = false;
            if (player.Position < 200f - 0.002f) backtracked = true;
            if (audio.State == PlaybackState.Playing && audio.Position > 200.05) resumed = true;
        }
        Check(synced, "拖动后的每一帧歌词时间都等于音频时间");
        Check(!backtracked, "定位过程中时间不会跳回旧位置");
        Check(resumed, "定位完成后从目标位置继续播放");
    }

    private static void RestoredNearEndStartsFromZero()
    {
        var backend = new FakeBackend(60);
        var song = backend.Song;
        var saved = new LocalState([], [], PlayMode.Loop, 0.72f)
        {
            Playback = new PlaybackSnapshot([song], [0], [0], [], [], [], 0, PlayMode.Loop, 59.8f, true),
        };
        var audio = new ScriptedAudioPlayer();
        var store = NewStore(backend, audio, saved);
        store.TogglePlay();
        WaitFor(store, () => audio.LoadCount == 1, "恢复位置接近结尾时加载音频");
        Check(audio.LastStartAt is { } start && Math.Abs(start) < 0.001, "恢复位置接近结尾时从头播放");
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
            "旧状态缺省字段使用默认字号与翻译开关");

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

    private static void QualityFallbackByAuth()
    {
        var local = new MemoryLocalStateStore();
        local.Save(new LocalState([], [], PlayMode.Loop, 0.72f) { Quality = "flac" });
        var backend = new FakeBackend();
        var store = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "未登录内容就绪");
        Check(store.Player!.Quality == "128", "未登录时显示并播放标准音质");
        store.Play(0);
        WaitFor(store, () => backend.LastQuality is not null, "未登录获取播放地址");
        Check(backend.LastQuality == "128", "未登录请求标准音质");

        store.SetQuality("flac");
        Check(store.Player.Quality == "128" && store.TakeNotice() is { } locked && locked.Contains("登录"),
            "未登录切换高音质被拦截并提示登录");
        store.Flush(force: true);
        Check(local.Load().Quality == "flac", "未登录保留已保存的高音质偏好");

        var session = new AuthSession("42", "tok", "", DateTimeOffset.MaxValue,
            new UserProfile("42", "测试", "测"), "state");
        var signedBackend = new FakeBackend { RestoreSession = session };
        var signed = new AppStore(signedBackend, new StaticSessions(session), local, new ScriptedAudioPlayer());
        signed.Start();
        WaitFor(signed, () => signed.Content == LoadState.Ready, "登录后内容就绪");
        Check(signed.Player!.Quality == "flac", "登录后恢复高音质偏好");
        signed.Play(0);
        WaitFor(signed, () => signedBackend.LastQuality is not null, "登录后获取播放地址");
        Check(signedBackend.LastQuality == "flac", "登录后请求无损音质");

        signed.SetQuality("320");
        Check(signed.Player.Quality == "320", "登录后可切换音质");
        signed.Flush(force: true);
        Check(local.Load().Quality == "320", "登录后音质偏好落盘");

        signed.SignOut();
        WaitFor(signed, () => signed.Content == LoadState.Ready && signed.Player is { Quality: "128" },
            "退出登录降回标准音质");
        signed.Flush(force: true);
        Check(local.Load().Quality == "320", "退出登录不覆盖高音质偏好");
    }

    private static void AutoCheckInOncePerDay()
    {
        var session = new AuthSession("42", "tok", "", DateTimeOffset.MaxValue,
            new UserProfile("42", "测试", "测"), "state");
        var backend = new FakeBackend { RestoreSession = session };
        var local = new MemoryLocalStateStore();
        var store = new AppStore(backend, new StaticSessions(session), local, new ScriptedAudioPlayer());
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready && store.CheckInDay.Length == 10, "自动签到完成");

        Check(backend.CheckInCalls == 1, "恢复登录后自动签到一次", backend.CheckInCalls.ToString());
        Check(store.CheckedInToday && store.CheckInResult.Contains("+24"), "签到结果记录为今日已完成");
        Check(store.TakeNotice() is { } notice && notice.Contains("+24"), "首次签到成功给出提示");
        store.Flush(force: true);
        var persisted = local.Load();
        Check(persisted.CheckInDay == store.CheckInDay && persisted.CheckInUserId == "42"
            && persisted.CheckInResult == store.CheckInResult, "签到日期、账号与结果落盘");

        var backend2 = new FakeBackend { RestoreSession = session };
        var store2 = new AppStore(backend2, new StaticSessions(session), local, new ScriptedAudioPlayer());
        store2.Start();
        WaitFor(store2, () => store2.Content == LoadState.Ready, "第二次启动内容就绪");
        Step(store2, 3);
        Check(backend2.CheckInCalls == 0, "同一天重复启动不重复签到", backend2.CheckInCalls.ToString());
    }

    private static int ExpectedLyric(double position)
    {
        var lines = MakeLyrics();
        int k = 0;
        for (int i = 0; i < lines.Length; i++)
            if (lines[i].Time <= position) k = i;
        return k;
    }

    
    private static void AudioPlayerSelection()
    {
        string? saved = Environment.GetEnvironmentVariable("SPICA_KG_AUDIO");
        try
        {
            Environment.SetEnvironmentVariable("SPICA_KG_AUDIO", null);
            using (var player = AudioPlayerFactory.Create(headless: true, fixture: false, null))
                Check(player is VirtualAudioPlayer, "离屏模式选择虚拟播放器");
            using (var player = AudioPlayerFactory.Create(headless: false, fixture: true, null))
                Check(player is VirtualAudioPlayer, "fixture 模式选择虚拟播放器");

            Environment.SetEnvironmentVariable("SPICA_KG_AUDIO", "virtual");
            using (var player = AudioPlayerFactory.Create(headless: false, fixture: false, null))
                Check(player is VirtualAudioPlayer, "SPICA_KG_AUDIO=virtual 强制虚拟播放器");

            if (OperatingSystem.IsWindows())
            {
                Environment.SetEnvironmentVariable("SPICA_KG_AUDIO", "windows");
                using (var player = AudioPlayerFactory.Create(headless: false, fixture: false, null))
                    Check(player is WindowsAudioPlayer, "Windows 可显式选择 Media Foundation 播放器");
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("SPICA_KG_AUDIO", saved);
        }
    }

    private static void MacNowPlayingUpdates()
    {
        var session = MacNowPlayingSession.TryCreate(null);
        Check(session is { Available: true }, "macOS Now Playing 会话创建");
        if (session is null) return;

        IntPtr commandCenter = ObjC.Send(ObjC.Class("MPRemoteCommandCenter"), ObjC.Selector("sharedCommandCenter"));
        Check(ObjC.SendBoolResult(ObjC.Send(commandCenter, ObjC.Selector("playCommand")), ObjC.Selector("hasTargets"))
            && ObjC.SendBoolResult(ObjC.Send(commandCenter, ObjC.Selector("togglePlayPauseCommand")), ObjC.Selector("hasTargets"))
            && ObjC.SendBoolResult(ObjC.Send(commandCenter, ObjC.Selector("changePlaybackPositionCommand")), ObjC.Selector("hasTargets")),
            "macOS Now Playing 注册远程命令目标");
        Check(!ObjC.SendBoolResult(ObjC.Send(commandCenter, ObjC.Selector("stopCommand")), ObjC.Selector("isEnabled")),
            "macOS Now Playing 关闭不支持的停止命令");
        double uptime = ObjC.SendDoubleResult(
            ObjC.Send(ObjC.Class("NSProcessInfo"), ObjC.Selector("processInfo")), ObjC.Selector("systemUptime"));
        Check(uptime > 0, "objc_msgSend double 返回值");

        string pngPath = Path.Combine(Path.GetTempPath(), "spica-nowplaying-test.png");
        File.WriteAllBytes(pngPath, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAIAAAAlC+aJAAAAgElEQVR4nNXOQREAIAzAsFJdKEEnAhGxB9coyLr7UCZxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEidxEufvwNQDdNwBylZPSEUAAAAASUVORK5CYII="));
        try
        {
            IntPtr center = ObjC.Send(ObjC.Class("MPNowPlayingInfoCenter"), ObjC.Selector("defaultCenter"));
            var infoSel = ObjC.Selector("nowPlayingInfo");
            var stateSel = ObjC.Selector("playbackState");
            var track = new MediaTrack("song-1", "测试歌曲", "测试歌手", "测试专辑", "", pngPath);
            session.Update(new MediaSnapshot(true, true, false, 12, 180, track));
            IntPtr info = ObjC.Send(center, infoSel);
            IntPtr artwork = info != IntPtr.Zero
                ? ObjC.Send(info, ObjC.Selector("objectForKey:"), ObjC.NsStringFrom("artwork"))
                : IntPtr.Zero;
            IntPtr artworkImage = artwork != IntPtr.Zero
                ? ObjC.SendCGSizeArg(artwork, ObjC.Selector("imageWithSize:"), new CGSize { Width = 256, Height = 256 })
                : IntPtr.Zero;
            Check(info != IntPtr.Zero && artwork != IntPtr.Zero && artworkImage != IntPtr.Zero
                && ObjC.SendIntegerResult(center, stateSel) == 1,
                "macOS Now Playing 写入元数据/封面并进入播放态");
            session.Update(new MediaSnapshot(true, false, false, 30, 180, track));
            Check(ObjC.SendIntegerResult(center, stateSel) == 2, "macOS Now Playing 暂停态同步");
            session.Update(new MediaSnapshot(true, true, true, 30, 180, track));
            Check(ObjC.SendIntegerResult(center, stateSel) == 2, "macOS Now Playing 缓冲态不误报播放");
            session.Update(new MediaSnapshot(false, false, false, 0, 0, null));
            Check(ObjC.Send(center, infoSel) == IntPtr.Zero
                && ObjC.SendIntegerResult(center, stateSel) == 3,
                "macOS Now Playing 停止后清空信息");
            Check(session.Available, "macOS Now Playing 更新后仍可用");
        }
        finally
        {
            session.Dispose();
            try { File.Delete(pngPath); } catch { }
        }
        Check(!session.Available, "macOS Now Playing 释放后不可用");
    }

    private static void MacPlayerSeeksBeforePlaying()
    {
        string path = Path.Combine(Path.GetTempPath(), $"spica-playback-test-{Environment.ProcessId}.wav");
        try
        {
            WriteSilentWav(path, seconds: 3, sampleRate: 8000);
            using var player = new MacAudioPlayer();
            player.Load(new Uri(path).AbsoluteUri, 3.0, 1.2, autoPlay: true);
            Check(Math.Abs(player.Position - 1.2) < 0.001, "mac 播放器加载即报告目标位置");
            bool sawPlaying = false;
            bool jumpedBack = false;
            bool syncedDuringLoading = true;
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 2500)
            {
                player.Pump();
                if (player.State == PlaybackState.Playing)
                {
                    sawPlaying = true;
                    if (player.Position < 1.195) jumpedBack = true;
                }
                else if (player.State == PlaybackState.Loading)
                {
                    if (Math.Abs(player.Position - 1.2) > 0.001) syncedDuringLoading = false;
                }
                if (sawPlaying && player.Position > 1.35) break;
                Thread.Sleep(8);
            }
            Check(sawPlaying && !jumpedBack, "mac 定位完成后才播放，不先从头出声再跳");
            Check(syncedDuringLoading, "mac 加载定位期间位置保持目标值");

            player.Seek(0.4);
            Check(Math.Abs(player.Position - 0.4) < 0.001, "mac 拖动后立即报告目标位置");
            bool leakedOldPosition = false;
            bool resumedFromTarget = false;
            sw.Restart();
            while (sw.ElapsedMilliseconds < 1800)
            {
                player.Pump();
                if (player.State == PlaybackState.Playing || player.State == PlaybackState.Loading)
                {
                    if (player.Position > 0.9) leakedOldPosition = true;
                    if (player.State == PlaybackState.Playing && player.Position > 0.55) resumedFromTarget = true;
                }
                if (resumedFromTarget) break;
                Thread.Sleep(8);
            }
            Check(!leakedOldPosition, "mac 定位过程中不会停在旧位置播放");
            Check(resumedFromTarget, "mac 定位完成后从目标位置继续播放");
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL mac player test: " + ex.Message);
            _failures++;
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    private static void WindowsPlayerSeeksBeforePlaying()
    {
        string path = Path.Combine(Path.GetTempPath(), $"spica-playback-test-{Environment.ProcessId}.wav");
        try
        {
            WriteSilentWav(path, seconds: 3, sampleRate: 44100);
            using var player = new WindowsAudioPlayer();
            player.Volume = 0.5f;
            string uri = new Uri(path).AbsoluteUri;
            player.Load(uri, 3.0, 1.2, autoPlay: true);
            Check(Math.Abs(player.Position - 1.2) < 0.001, "win 播放器加载即报告目标位置",
                $"position={player.Position}");
            bool sawPlaying = false;
            bool jumpedBack = false;
            bool syncedDuringLoading = true;
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 3000)
            {
                player.Pump();
                if (player.State == PlaybackState.Failed)
                {
                    Check(false, "win 播放器加载失败", player.Error);
                    return;
                }
                if (player.State == PlaybackState.Playing)
                {
                    sawPlaying = true;
                    if (player.Position < 1.195) jumpedBack = true;
                }
                else if (player.State == PlaybackState.Loading)
                {
                    if (Math.Abs(player.Position - 1.2) > 0.001) syncedDuringLoading = false;
                }
                if (sawPlaying && player.Position > 1.35) break;
                Thread.Sleep(8);
            }
            Check(sawPlaying && !jumpedBack, "win 定位完成后才播放，不先从头出声再跳",
                $"state={player.State} pos={player.Position:F3} err={player.Error}");
            Check(syncedDuringLoading, "win 加载定位期间位置保持目标值");
            Check(Math.Abs(player.Duration - 3.0) < 0.05, "win 读取到音频时长", player.Duration.ToString("F3"));
            Check(Math.Abs(player.Volume - 0.5f) < 0.001f, "win 音量设置生效");

            player.Pause();
            sw.Restart();
            while (sw.ElapsedMilliseconds < 1000 && player.State != PlaybackState.Paused)
            {
                player.Pump();
                Thread.Sleep(8);
            }
            Check(player.State == PlaybackState.Paused, "win 暂停进入 Paused", $"state={player.State}");
            double pausedAt = player.Position;
            for (int i = 0; i < 10; i++) { player.Pump(); Thread.Sleep(8); }
            Check(player.State == PlaybackState.Paused && Math.Abs(player.Position - pausedAt) < 0.05,
                "win 暂停后进度停止", $"pos={player.Position:F3} pausedAt={pausedAt:F3}");

            player.Play();
            sw.Restart();
            bool resumedPlaying = false;
            while (sw.ElapsedMilliseconds < 1500)
            {
                player.Pump();
                if (player.State == PlaybackState.Playing && player.Position > pausedAt + 0.05)
                {
                    resumedPlaying = true;
                    break;
                }
                Thread.Sleep(8);
            }
            Check(resumedPlaying, "win 暂停后继续播放", $"state={player.State} pos={player.Position:F3}");

            player.Seek(0.4);
            Check(Math.Abs(player.Position - 0.4) < 0.001, "win 拖动后立即报告目标位置");
            bool leakedOldPosition = false;
            bool resumedFromTarget = false;
            sw.Restart();
            while (sw.ElapsedMilliseconds < 1800)
            {
                player.Pump();
                if (player.State == PlaybackState.Failed)
                {
                    Check(false, "win 定位失败", player.Error);
                    return;
                }
                if (player.State == PlaybackState.Playing || player.State == PlaybackState.Loading)
                {
                    if (player.Position > 0.9) leakedOldPosition = true;
                    if (player.State == PlaybackState.Playing && player.Position > 0.55) resumedFromTarget = true;
                }
                if (resumedFromTarget) break;
                Thread.Sleep(8);
            }
            Check(!leakedOldPosition, "win 定位过程中不会停在旧位置播放");
            Check(resumedFromTarget, "win 定位完成后从目标位置继续播放",
                $"state={player.State} pos={player.Position:F3} err={player.Error}");

            player.Load(uri, 3.0, 1.0, autoPlay: false);
            sw.Restart();
            while (sw.ElapsedMilliseconds < 1500 && player.State == PlaybackState.Loading)
            {
                player.Pump();
                Thread.Sleep(8);
            }
            Check(player.State == PlaybackState.Paused && Math.Abs(player.Position - 1.0) < 0.05,
                "win 不自动播放时停在目标位置", $"state={player.State} pos={player.Position:F3} err={player.Error}");
            player.Play();
            sw.Restart();
            bool playedFromPausedLoad = false;
            while (sw.ElapsedMilliseconds < 1500)
            {
                player.Pump();
                if (player.State == PlaybackState.Playing && player.Position > 1.05)
                {
                    playedFromPausedLoad = true;
                    break;
                }
                Thread.Sleep(8);
            }
            Check(playedFromPausedLoad, "win 暂停加载后再点播放能从目标位置出声",
                $"state={player.State} pos={player.Position:F3} err={player.Error}");

            player.Seek(2.9);
            sw.Restart();
            bool reachedEnd = false;
            while (sw.ElapsedMilliseconds < 1500)
            {
                player.Pump();
                if (player.State == PlaybackState.Ended) { reachedEnd = true; break; }
                Thread.Sleep(8);
            }
            Check(reachedEnd, "win 播到结尾进入 Ended", $"state={player.State} pos={player.Position:F3} err={player.Error}");

            using var bad = new WindowsAudioPlayer();
            string missing = Path.Combine(Path.GetTempPath(), $"spica-missing-{Environment.ProcessId}.wav");
            bad.Load(new Uri(missing).AbsoluteUri, 3.0, 0, autoPlay: true);
            sw.Restart();
            bool failedWithoutCrash = false;
            while (sw.ElapsedMilliseconds < 3000)
            {
                bad.Pump();
                if (bad.State == PlaybackState.Failed)
                {
                    failedWithoutCrash = true;
                    break;
                }
                Thread.Sleep(8);
            }
            Check(failedWithoutCrash && !string.IsNullOrEmpty(bad.Error), "win 无效地址进入 Failed",
                $"state={bad.State} err={bad.Error}");
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL win player test: " + ex.Message);
            _failures++;
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    private static bool WaitForUpdateVersion(AppUpdateChecker checker, string version, int timeoutMs = 3000)
    {
        var sw = Stopwatch.StartNew();
        while (checker.Version != version)
        {
            if (sw.ElapsedMilliseconds > timeoutMs) return false;
            Thread.Sleep(10);
        }
        return true;
    }

    private static void AppUpdateCheckerTests()
    {
        Check(AppUpdateChecker.TryParseVersion("v1.2.3", out var parsedVersion) && parsedVersion == new Version(1, 2, 3),
            "更新版本号解析");
        Check(!AppUpdateChecker.TryParseVersion("1.2", out _) && !AppUpdateChecker.TryParseVersion("1.2.3+abc", out _),
            "更新版本拒绝非三段版本号或带源码后缀");

        using var handler = new UpdateCheckHandler();
        using var http = new HttpClient(handler);
        using (var checker = new AppUpdateChecker("0.1.0", "https://update.test/latest", http))
        {
            checker.Start();
            Check(WaitForUpdateVersion(checker, "0.2.0"), "启动检查发现新版本");
        }
        using (var same = new AppUpdateChecker("0.2.0", "https://update.test/latest", http))
        {
            same.Start();
            Check(!WaitForUpdateVersion(same, "0.2.0", 300), "已是最新版本时不显示更新");
            Check(same.Version is null, "已是最新版本时更新版本为空");
        }
        using (var older = new AppUpdateChecker("0.3.0", "https://update.test/latest", http))
        {
            older.Start();
            Check(!WaitForUpdateVersion(older, "0.2.0", 300), "本地版本更新时不提示旧版本");
        }
    }

    private sealed class UpdateCheckHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string path = request.RequestUri?.AbsolutePath ?? "";
            if (path.EndsWith("/latest", StringComparison.Ordinal))
            {
                const string json = """{"tag_name":"v0.2.0","html_url":"https://github.com/NLick47/Spica-Kg/releases/tag/v0.2.0"}""";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static void WriteSilentWav(string path, int seconds, int sampleRate)
    {
        int dataBytes = seconds * sampleRate * 2;
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + dataBytes);
        writer.Write("WAVE"u8.ToArray());
        writer.Write("fmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(sampleRate);
        writer.Write(sampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8.ToArray());
        writer.Write(dataBytes);
        writer.Write(new byte[dataBytes]);
    }
}


internal sealed class ScriptedAudioPlayer : IAudioPlayer
{
    public PlaybackState State { get; private set; } = PlaybackState.Idle;
    public string? Error => null;
    public double Position { get; private set; }
    public double Duration { get; private set; }
    public float Volume { get; set; } = 0.72f;

    public int ReadyFrames = 3;
    public int SeekFrames = 2;
    public int LoadCount;
    public double? LastStartAt;
    public bool? LastAutoPlay;
    public int SeekCount;

    private bool _wantPlaying;
    private bool _positioned;
    private int _readyIn;
    private int _seekIn;
    private double _seekTarget;

    public void Load(string url, double durationHint, double startAt, bool autoPlay)
    {
        LoadCount++;
        LastStartAt = startAt;
        LastAutoPlay = autoPlay;
        Duration = durationHint;
        Position = startAt;
        State = PlaybackState.Loading;
        _wantPlaying = autoPlay;
        _positioned = startAt <= 0.0005;
        _readyIn = ReadyFrames;
        _seekIn = _positioned ? 0 : SeekFrames;
        _seekTarget = startAt;
    }

    public void Play()
    {
        _wantPlaying = true;
        if (State == PlaybackState.Paused) State = PlaybackState.Playing;
    }

    public void Pause()
    {
        _wantPlaying = false;
        if (State == PlaybackState.Playing) State = PlaybackState.Paused;
    }

    public void Seek(double seconds)
    {
        SeekCount++;
        Position = seconds;
        if (State == PlaybackState.Idle) return;
        if (_readyIn > 0)
        {
            _seekTarget = seconds;
            _positioned = seconds <= 0.0005;
            return;
        }
        if (State == PlaybackState.Ended && _wantPlaying) State = PlaybackState.Playing;
        _seekTarget = seconds;
        _seekIn = SeekFrames;
        _positioned = false;
        State = PlaybackState.Loading;
    }

    public void Stop()
    {
        State = PlaybackState.Idle;
        Position = 0;
        _wantPlaying = false;
        _positioned = false;
    }

    public void Pump()
    {
        if (State == PlaybackState.Idle || State == PlaybackState.Ended || State == PlaybackState.Failed) return;
        if (_readyIn > 0)
        {
            _readyIn--;
            if (_readyIn > 0) return;
            if (!_positioned)
            {
                _seekIn = SeekFrames;
                if (SeekFrames > 0) return;
                Position = _seekTarget;
                _positioned = true;
            }
            State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
            return;
        }
        if (!_positioned)
        {
            if (_seekIn > 0)
            {
                _seekIn--;
                if (_seekIn > 0) return;
            }
            Position = _seekTarget;
            _positioned = true;
            State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
            return;
        }
        if (State != PlaybackState.Playing) return;
        Position += 0.016;
        if (Duration > 0 && Position >= Duration)
        {
            Position = Duration;
            State = PlaybackState.Ended;
        }
    }

    public void Dispose() => Stop();
}

internal sealed class FakeBackend : IMusicBackend
{
    private TaskCompletionSource<PlayUrlResult?>? _urlGate;
    public bool HoldUrl
    {
        get => _urlGate is not null;
        set
        {
            if (value) _urlGate = new TaskCompletionSource<PlayUrlResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
            else _urlGate = null;
        }
    }

    public string Name => "fake";

    public FakeBackend(int duration = 240)
    {
        Song = new Song("id1", "Test Song", "Artist", "Album", duration, "", "320K", "", "", 0, false, "hash1");
        CatalogSongs.Add(Song);
        DailySongs.Add(Song);
    }

    public Song Song { get; }
    public List<Song> CatalogSongs { get; } = new();
    public List<Song> DailySongs { get; } = new();
    public HashSet<string> FailingSongIds { get; } = new();

    public void UseSongs(params Song[] songs)
    {
        CatalogSongs.Clear();
        DailySongs.Clear();
        CatalogSongs.AddRange(songs);
        DailySongs.AddRange(songs);
    }

    public void ReleaseUrl(string? actualQuality = null)
    {
        var gate = _urlGate;
        _urlGate = null;
        gate?.TrySetResult(new PlayUrlResult("http://fake/audio", actualQuality ?? LastQuality ?? "128"));
    }

    public void ReleaseUrlFailure()
    {
        var gate = _urlGate;
        _urlGate = null;
        gate?.TrySetResult(null);
    }

    public void ReleaseUrlException(string message = "network failed")
    {
        var gate = _urlGate;
        _urlGate = null;
        gate?.TrySetException(new InvalidOperationException(message));
    }

    public Task<QrLoginTicket> CreateQrLoginAsync(CancellationToken ct = default) => throw new NotImplementedException();
    public Task<QrLoginStatus> PollQrLoginAsync(string key, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<AuthSession?> RestoreAsync(AuthSession session, CancellationToken ct = default)
        => Task.FromResult(RestoreSession is not null && session.UserId == RestoreSession.UserId ? RestoreSession : null);
    public void CommitSession(AuthSession session) { }
    public Task SignOutAsync(CancellationToken ct = default) => Task.CompletedTask;

    public AuthSession? RestoreSession { get; set; }
    private int _checkInCalls;
    public int CheckInCalls => Volatile.Read(ref _checkInCalls);
    public DailyCheckInResult CheckInResponse { get; set; } = new(
        Claimed: true, AlreadyClaimed: false, Upgraded: true, AlreadyUpgraded: false,
        UpgradeHours: 24, ClaimMessage: "已领取今日 VIP", UpgradeMessage: "概念版 VIP +24 小时");

    public Task<DailyCheckInResult> CheckInAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref _checkInCalls);
        return Task.FromResult(CheckInResponse);
    }

    public Task<Catalog> GetCatalogAsync(CancellationToken ct = default) => Task.FromResult(new Catalog(
        CatalogSongs.ToArray(), [], [], [], [], [], new Dictionary<string, LyricLine[]>()));

    public Task<DiscoverChannel[]> GetDiscoverChannelsAsync(CancellationToken ct = default)
        => Task.FromResult(Array.Empty<DiscoverChannel>());
    public Task<DiscoverChannel[]> GetDiscoverChannelsAsync(int start, int count, int songsPerChannel, CancellationToken ct = default)
        => Task.FromResult(Array.Empty<DiscoverChannel>());

    public Task<string?> FetchCoverAsync(string cover, int pixels, CancellationToken ct = default) => Task.FromResult<string?>(null);

    public Task<Playlist[]> GetRecommendedPlaylistsAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<Playlist>());
    public Task<Playlist[]> GetUserPlaylistsAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<Playlist>());
    public Task<RankData> GetRanksAsync(CancellationToken ct = default) => Task.FromResult(new RankData([], []));
    public Task<RankData> GetRanksAsync(int start, int count, int pageSize, CancellationToken ct = default) => Task.FromResult(new RankData([], []));
    public Task<HistoryEntry[]> GetPlayHistoryAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<HistoryEntry>());
    public Task<string[]> GetLikedSongIdsAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<string>());

    public Task<DailyRecommend> GetDailyRecommendAsync(CancellationToken ct = default)
        => Task.FromResult(new DailyRecommend("date", "title", DailySongs.ToArray()));

    public Task<PersonalFmResult> GetPersonalFmAsync(string mode = "normal", string action = "play", Song? current = null,
        int playtimeSeconds = 0, bool isOverplay = false, int remainCount = 0, CancellationToken ct = default)
        => throw new NotImplementedException();

    private string? _lastQuality;
    private int _playUrlCalls;
    public string? LastQuality => Volatile.Read(ref _lastQuality);
    public int PlayUrlCalls => Volatile.Read(ref _playUrlCalls);

    public async Task<PlayUrlResult?> GetPlayUrlAsync(Song song, string quality, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _playUrlCalls);
        Volatile.Write(ref _lastQuality, quality);
        if (FailingSongIds.Contains(song.Id)) return null;
        if (_urlGate is not { } gate) return new PlayUrlResult("http://fake/audio", quality);
        var canceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = ct.Register(static state =>
            ((TaskCompletionSource<bool>)state!).TrySetResult(true), canceled);
        var completed = await Task.WhenAny(gate.Task, canceled.Task).ConfigureAwait(false);
        if (completed != gate.Task) throw new OperationCanceledException(ct);
        return await gate.Task.ConfigureAwait(false);
    }

    public Task<LyricLine[]> GetLyricsAsync(Song song, CancellationToken ct = default)
        => Task.FromResult(new[]
        {
            new LyricLine(0, "line0"), new LyricLine(100, "line100"), new LyricLine(150, "line150"),
            new LyricLine(200, "line200"), new LyricLine(230, "line230"),
        });

    public Task<Song[]> SearchAsync(string keyword, CancellationToken ct = default) => Task.FromResult(Array.Empty<Song>());
    public Task<Playlist[]> SearchPlaylistsAsync(string keyword, CancellationToken ct = default) => Task.FromResult(Array.Empty<Playlist>());
    public Task<Album[]> SearchAlbumsAsync(string keyword, CancellationToken ct = default) => Task.FromResult(Array.Empty<Album>());
    public Task<Artist[]> SearchArtistsAsync(string keyword, CancellationToken ct = default) => Task.FromResult(Array.Empty<Artist>());
    public Task<string[]> GetSearchTipsAsync(string keyword, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<string[]> GetHotSearchAsync(CancellationToken ct = default) => throw new NotImplementedException();
    public Task<Song[]> GetPlaylistSongsAsync(Playlist playlist, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<string?> GetPlaylistCoverAsync(Playlist playlist, CancellationToken ct = default) => Task.FromResult<string?>(null);
    public Task<bool> SetLikedAsync(Song song, bool liked, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<Playlist?> CreatePlaylistAsync(string name, CancellationToken ct = default) => throw new NotImplementedException();
    public Task AddSongToPlaylistAsync(Playlist playlist, Song song, CancellationToken ct = default) => throw new NotImplementedException();
    public Task RemoveSongFromPlaylistAsync(Playlist playlist, Song song, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<Playlist?> CollectPlaylistAsync(Playlist playlist, CancellationToken ct = default) => throw new NotImplementedException();
    public Task UncollectPlaylistAsync(Playlist playlist, CancellationToken ct = default) => throw new NotImplementedException();
    public Task DeletePlaylistAsync(Playlist playlist, CancellationToken ct = default) => throw new NotImplementedException();
    public Task ReportPlayedAsync(Song song, DateTimeOffset playedAt, CancellationToken ct = default) => Task.CompletedTask;
    public Task<AlbumDetail> GetAlbumAsync(string albumId, CancellationToken ct = default) => throw new NotImplementedException();
    public Task CollectAlbumAsync(Album album, CancellationToken ct = default) => throw new NotImplementedException();
    public Task UncollectAlbumAsync(Album album, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<ArtistDetail> GetArtistAsync(string artistId, CancellationToken ct = default) => throw new NotImplementedException();
}

internal sealed class NullSessions : ISessionStore
{
    public Task<AuthSession?> LoadAsync(CancellationToken ct = default) => Task.FromResult<AuthSession?>(null);
    public Task SaveAsync(AuthSession session, CancellationToken ct = default) => Task.CompletedTask;
    public Task ClearAsync(CancellationToken ct = default) => Task.CompletedTask;
}

internal sealed class StaticSessions : ISessionStore
{
    private readonly AuthSession? _session;

    public StaticSessions(AuthSession? session) => _session = session;

    public Task<AuthSession?> LoadAsync(CancellationToken ct = default) => Task.FromResult(_session);
    public Task SaveAsync(AuthSession session, CancellationToken ct = default) => Task.CompletedTask;
    public Task ClearAsync(CancellationToken ct = default) => Task.CompletedTask;
}
