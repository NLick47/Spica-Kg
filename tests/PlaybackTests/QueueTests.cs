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
    private static void QueueNavigationTests()
    {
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

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(3));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.Next();
            store.Next();
            store.Next();
            store.Prev();
            Check(CurrentId(store) == "s2", "跨轮次边界上一曲回到上一首");
            store.Next();
            Check(CurrentId(store) == "s0", "跨轮次回退后下一首回到轮次起点");
            store.Next();
            Check(CurrentId(store) == "s1", "跨轮次回退后继续下一首");
            store.Next();
            Check(CurrentId(store) == "s2", "跨轮次回退后顺序完整不重复");
        }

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

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(3));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            int[] results = [player.IndexOf("s2"), player.IndexOf("s0"), player.IndexOf("s1")];
            store.PlayFrom(results, 1, "搜索");
            Check(CurrentId(store) == "s0" && player.ContextLabel == "搜索",
                "搜索结果作为独立播放上下文");
            store.Next();
            Check(CurrentId(store) == "s1", "搜索结果下一首按搜索列表顺序");
            store.Prev();
            Check(CurrentId(store) == "s0", "搜索歌曲上一曲回到刚播放的搜索歌");
            store.Prev();
            Check(CurrentId(store) == "s2", "搜索列表首曲上一曲回绕到末首");
        }
    }

    private static void QueueOrderTests()
    {
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayAll(player.Daily.Tracks);
            store.RemoveQueueAt(0);
            store.Next();
            Check(CurrentId(store) == "s2", "移除队列后的下一首");
            store.Next();
            Check(CurrentId(store) == "s3", "继续播放后面的歌曲");
            store.Next();
            Check(CurrentId(store) == "s0", "播完一轮回到第一首");
            store.Next();
            Check(CurrentId(store) == "s2", "下一轮不再播放已从队列移除的歌曲");
        }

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

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.PlayQueueAt(1);
            Check(CurrentId(store) == "s2" && player.QueueCount == 1 && player.QueueAt(0) == player.IndexOf("s3"),
                "队列点播从选中曲目开始并丢弃前面项");
            store.Next();
            Check(CurrentId(store) == "s3", "队列点播后继续后续项");
            store.Next();
            Check(CurrentId(store) == "s0", "队列点播后回绕到上下文开头");
            store.Next();
            Check(CurrentId(store) == "s2", "被跳过的队列项后续不再出现");
        }

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.MoveQueue(2, 0);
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

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.MoveQueue(2, 0);
            store.Next();
            store.Next();
            store.Prev();
            Check(CurrentId(store) == "s3", "移动队列后上一曲回到上一首");
            store.Next();
            Check(CurrentId(store) == "s1", "移动队列后上一曲再下一曲回到原曲");
        }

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
    }

    private static void QueueModeTests()
    {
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

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(6));
            var firstNext = new HashSet<string>();
            for (int round = 0; round < 24; round++)
            {
                var store = NewStore(backend, new ScriptedAudioPlayer());
                var player = store.Player!;
                store.PlayAll(player.Daily.Tracks);
                store.CycleMode();
                store.CycleMode();
                store.Next();
                firstNext.Add(CurrentId(store));
            }
            Check(firstNext.Count > 1, "切到随机播放后待播顺序已打乱", $"distinct={firstNext.Count}");
        }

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
    }

    private static void ManualQueueTests()
    {
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(3));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            int extra = player.AddSong(MakeSong("x", "Extra"));
            store.PlayFrom(player.Daily.Tracks, 0);
            store.AddToQueue(extra);
            Check(player.QueueCount == 3 && player.ManualQueueCount == 1 && player.ContextQueueCount == 2
                && player.QueueAt(0) == extra,
                "手动追加曲目进入优先的手动队列");
            store.AddToQueue(extra);
            Check(player.ManualQueueCount == 2, "手动队列允许重复添加同一首歌");
            store.AddToQueue(player.IndexOf("s1"));
            Check(player.ManualQueueCount == 3 && player.ContextQueueCount == 1
                && player.QueueAt(2) == player.IndexOf("s1"),
                "上下文内曲目也可加入手动队列，并移出本轮上下文槽位");
            store.Next();
            Check(CurrentId(store) == "x", "手动队列优先播放第一首追加曲");
            store.Next();
            Check(CurrentId(store) == "x", "手动队列按顺序播放重复追加曲");
            store.Next();
            Check(CurrentId(store) == "s1", "手动队列播完后继续播放上下文曲目");
            store.Next();
            Check(CurrentId(store) == "s2", "上下文队列保持原顺序");
            store.Next();
            Check(CurrentId(store) == "s0", "上下文一轮结束后循环回绕");
        }

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            int extra = player.AddSong(MakeSong("x", "Extra"));
            store.PlayFrom(player.Daily.Tracks, 0, "每日推荐");
            store.AddToQueue(extra);
            store.PlayFrom(player.Daily.Tracks, 2, "新列表");
            Check(player.ManualQueueCount == 1 && player.QueueAt(0) == extra
                && player.ContextLabel == "新列表",
                "切换播放上下文后保留手动队列并更新来源标签");
            store.Next();
            Check(CurrentId(store) == "x", "新上下文后仍先播放手动队列");
            store.Next();
            Check(CurrentId(store) == "s3", "手动队列后按新上下文继续");
            store.Next();
            Check(CurrentId(store) == "s0", "新上下文按新列表顺序继续");
        }

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(3));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            int extra = player.AddSong(MakeSong("x", "Extra"));
            store.PlayFrom(player.Daily.Tracks, 0);
            store.AddToQueue(extra);
            store.ClearManualQueue();
            Check(player.ManualQueueCount == 0 && player.ContextQueueCount == 2 && player.QueueCount == 2,
                "清空手动队列只清手动部分");
            store.Next();
            Check(CurrentId(store) == "s1", "清空手动队列后仍按上下文继续播放");
            store.Next();
            Check(CurrentId(store) == "s2", "清空手动队列后上下文顺序不变");
        }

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
            store.CycleMode();
            Check(player.ManualQueueCount == 2
                && player.QueueAt(0) == front && player.QueueAt(1) == tail,
                "切换单曲循环保留手动队首/队尾");
            store.CycleMode();
            Check(player.ManualQueueCount == 2
                && player.QueueAt(0) == front && player.QueueAt(1) == tail,
                "切到随机播放保留手动队首/队尾");

            var sequential = new LocalState([], [], PlayMode.Sequential, 0.72f);
            var seqStore = NewStore(backend, new ScriptedAudioPlayer(), sequential);
            var seqPlayer = seqStore.Player!;
            seqStore.PlayFrom(seqPlayer.Daily.Tracks, 2);
            seqPlayer.SetMode(PlayMode.Loop);
            Check(seqPlayer.QueueCount == 3, "顺序切换列表循环后补齐回绕项", seqPlayer.QueueCount.ToString());
            seqStore.Next();
            Check(CurrentId(seqStore) == "s3", "切换循环后下一首仍按顺序");
            seqStore.Next();
            Check(CurrentId(seqStore) == "s0", "切换循环后补齐列表开头回绕");
        }

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.PlayNext(player.IndexOf("s2"));
            var seq = new List<string>();
            for (int i = 0; i < 8; i++)
            {
                store.Next();
                seq.Add(CurrentId(store));
            }
            Check(string.Join(",", seq) == "s2,s1,s3,s0,s1,s2,s3,s0",
                "下一首播放只提前本轮，下一轮回到原位置", string.Join(",", seq));
        }

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.PlayNext(player.IndexOf("s2"));
            store.CycleMode();
            var seen = new HashSet<int>();
            bool unique = true;
            for (int i = 0; i < player.QueueCount; i++)
                if (!seen.Add(player.QueueAt(i))) unique = false;
            Check(unique && player.QueueCount == 3 && player.QueueAt(0) == player.IndexOf("s2"),
                "下一首播放后切换单曲模式不重复排队", player.QueueCount.ToString());
            store.CycleMode();
            seen.Clear();
            unique = true;
            for (int i = 0; i < player.QueueCount; i++)
                if (!seen.Add(player.QueueAt(i))) unique = false;
            Check(unique && player.QueueCount == 3 && player.QueueAt(0) == player.IndexOf("s2"),
                "下一首播放后切换随机模式不重复排队", player.QueueCount.ToString());
        }

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.PlayNext(player.IndexOf("s2"));
            store.MoveQueue(2, 1);
            var seq = new List<string>();
            for (int i = 0; i < 7; i++)
            {
                store.Next();
                seq.Add(CurrentId(store));
            }
            Check(string.Join(",", seq) == "s2,s3,s1,s0,s2,s3,s1",
                "下一首播放后移动队列顺序正确且不重复", string.Join(",", seq));
        }

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.PlayNext(player.IndexOf("s2"));
            store.RemoveQueueAt(0);
            Check(player.ManualQueueCount == 0 && player.ContextQueueCount == 2,
                "移除手动队列项保留上下文队列");
            store.Next();
            Check(CurrentId(store) == "s1", "取消下一首播放后正常继续上下文");
            store.Next();
            Check(CurrentId(store) == "s3", "取消下一首播放后上下文顺序完整");
            store.Next();
            Check(CurrentId(store) == "s0", "上下文回绕到起始曲");
            store.Next();
            Check(CurrentId(store) == "s1", "回绕后继续上下文顺序");
            store.Next();
            Check(CurrentId(store) == "s2", "被取消提前播放的曲目下一轮回到原位置");
        }

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.AddAllToQueue(player.Daily.Tracks);
            Check(player.ManualQueueCount == 3 && player.ContextQueueCount == 0
                && store.TakeNotice() is { } notice && notice.Contains("3"),
                "整列表追加到手动队列并提示数量");
            var seq = new List<string>();
            for (int i = 0; i < 4; i++)
            {
                store.Next();
                seq.Add(CurrentId(store));
            }
            Check(string.Join(",", seq) == "s1,s2,s3,s0",
                "整列表追加后按顺序播放并回到上下文起点", string.Join(",", seq));
        }

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var local = new MemoryLocalStateStore();
            var store = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
            store.Start();
            WaitFor(store, () => store.Content == LoadState.Ready, "手动队列快照内容就绪");
            var player = store.Player!;
            int extra = player.AddSong(MakeSong("x", "Extra"));
            store.PlayFrom(player.Daily.Tracks, 0, "测试歌单");
            store.PlayNext(player.IndexOf("s2"));
            store.AddToQueue(extra);
            store.Flush(force: true);
            var snapshot = local.Load().Playback;
            Check(snapshot is not null && snapshot.ContextLabel == "测试歌单"
                && snapshot.ManualQueue.Length == 2
                && snapshot.ContextQueue.Length == 2
                && snapshot.ManualQueue[0].SuppressContextSlot
                && !snapshot.ManualQueue[1].SuppressContextSlot,
                "手动队列与上下文抑制关系写入快照");

            string path = Path.Combine(Path.GetTempPath(), $"spica-manual-snapshot-{Environment.ProcessId}.json");
            try
            {
                var fileStore = new FileLocalStateStore(path);
                fileStore.Save(local.Load());
                fileStore.Flush();
                var loaded = fileStore.Load().Playback;
                Check(loaded is not null && loaded.ContextLabel == "测试歌单"
                    && loaded.ManualQueue.Length == 2
                    && loaded.ContextQueue.Length == 2
                    && loaded.ManualQueue[0].SuppressContextSlot,
                    "手动队列快照写入文件并读回");
            }
            finally
            {
                try { File.Delete(path); } catch { }
                try { File.Delete(Path.ChangeExtension(path, ".songs.json")); } catch { }
            }

            var restored = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
            restored.Start();
            WaitFor(restored, () => restored.Content == LoadState.Ready, "手动队列快照恢复就绪");
            var rp = restored.Player!;
            Check(rp.ContextLabel == "测试歌单" && rp.ManualQueueCount == 2 && rp.ContextQueueCount == 2,
                "重启后恢复上下文来源与两类待播队列");
            restored.Next();
            Check(CurrentId(restored) == "s2", "重启后优先播放手动队首");
            restored.Next();
            Check(CurrentId(restored) == "x", "重启后继续播放手动队尾");
            restored.Next();
            Check(CurrentId(restored) == "s1", "重启后继续上下文队列");
            restored.Next();
            Check(CurrentId(restored) == "s3", "重启后上下文顺序保持");
        }
    }

    private static void ManualQueueLimitTests()
    {
        var backend = new FakeBackend();
        backend.UseSongs(MakeSongs(3));
        var store = NewStore(backend, new ScriptedAudioPlayer());
        var player = store.Player!;
        int extra = player.AddSong(MakeSong("x", "Extra"));
        store.PlayFrom(player.Daily.Tracks, 0);
        int contextTrack = player.IndexOf("s1");
        int contextQueued = player.ContextQueueCount;

        for (int i = 0; i < PlayerState.MaxManualQueue; i++) store.AddToQueue(extra);
        Check(player.ManualQueueCount == PlayerState.MaxManualQueue, "手动队列可达到上限",
            player.ManualQueueCount.ToString());
        store.AddToQueue(extra);
        Check(player.ManualQueueCount == PlayerState.MaxManualQueue
            && store.TakeNotice() is { } full && full.Contains("已满"),
            "手动队列达到上限后拒绝追加");
        store.PlayNext(contextTrack);
        Check(player.ManualQueueCount == PlayerState.MaxManualQueue && player.QueueAt(0) == extra
            && player.ContextQueueCount == contextQueued
            && store.TakeNotice() is { } playFull && playFull.Contains("已满"),
            "手动队列满时下一首播放新曲目被拒绝且不影响上下文队列");
        store.PlayNext(extra);
        Check(player.ManualQueueCount == 1 && player.QueueAt(0) == extra,
            "手动队列满时下一首播放已有曲目仍可前置");

        store.ClearManualQueue();
        int[] batch = new int[PlayerState.MaxManualQueue + 10];
        Array.Fill(batch, extra);
        store.AddAllToQueue(batch);
        Check(player.ManualQueueCount == PlayerState.MaxManualQueue
            && store.TakeNotice() is { } partial
            && partial.Contains(PlayerState.MaxManualQueue.ToString()) && partial.Contains("上限"),
            "批量入队到上限后停止并提示数量");
        store.AddAllToQueue(batch);
        Check(player.ManualQueueCount == PlayerState.MaxManualQueue
            && store.TakeNotice() is { } batchFull && batchFull.Contains("已满"),
            "批量入队已满时不再追加");

        var savedSong = MakeSong("cap", "Cap Song");
        var manual = new QueueEntrySnapshot[PlayerState.MaxManualQueue + 10];
        Array.Fill(manual, new QueueEntrySnapshot(0, false));
        var saved = new LocalState([], [], PlayMode.Loop, 0.72f)
        {
            Playback = new PlaybackSnapshot([savedSong], [], [], manual, [], [], [], 0,
                PlayMode.Loop, 10f, false),
        };
        var local = new MemoryLocalStateStore();
        local.Save(saved);
        var capBackend = new FakeBackend();
        capBackend.UseSongs(MakeSongs(1));
        var restored = new AppStore(capBackend, new NullSessions(), local, new ScriptedAudioPlayer());
        restored.Start();
        WaitFor(restored, () => restored.Content == LoadState.Ready, "手动队列超限快照恢复就绪");
        Check(restored.Player!.ManualQueueCount == PlayerState.MaxManualQueue
            && restored.Player.QueueCount == PlayerState.MaxManualQueue,
            "恢复超过上限的手动队列时截断到上限");
    }

    private static void QueuePersistenceTests()
    {
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var local = new MemoryLocalStateStore();
            var store = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
            store.Start();
            WaitFor(store, () => store.Content == LoadState.Ready, "快照测试内容就绪");
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.Next();
            store.Next();
            store.Prev();
            store.Flush(force: true);
            var snapshot = local.Load().Playback;
            Check(snapshot is not null && snapshot.ManualQueue.Length == 0 && snapshot.ContextQueue.Length == 3 && snapshot.Songs.Length >= 1,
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
                fileStore.Flush();
                var loaded = fileStore.Load();
                Check(loaded.Playback is not null
                    && loaded.Playback.ManualQueue.Length == 0
                    && loaded.Playback.ContextQueue.Length == 3
                    && loaded.Playback.Playing >= 0
                    && loaded.Playback.Songs.Length >= 1,
                    "播放快照可写入文件并读回");
            }
            finally
            {
                try { File.Delete(path); } catch { }
                try { File.Delete(Path.ChangeExtension(path, ".songs.json")); } catch { }
            }
        }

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
            store.Next();
            store.Next();
            store.Prev();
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

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.AddToQueue(1);
            store.AddToQueue(2);
            Check(player.Playing < 0 && player.QueueCount == 2, "空闲状态可加入队列");
            store.TogglePlay();
            Check(CurrentId(store) == "s1" && player.QueueCount == 1,
                "空闲状态点播放先播队列首曲", $"current={CurrentId(store)} queue={player.QueueCount}");
            store.Next();
            Check(CurrentId(store) == "s2", "空闲队列继续播放下一首");
        }

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var local = new MemoryLocalStateStore();
            var store = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
            store.Start();
            WaitFor(store, () => store.Content == LoadState.Ready, "空闲队列持久化内容就绪");
            var player = store.Player!;
            store.AddToQueue(1);
            store.AddToQueue(2);
            store.Flush(force: true);
            var saved = local.Load().Playback;
            Check(saved is not null && saved.Playing == -1 && saved.ManualQueue.Length == 2 && saved.ContextQueue.Length == 0,
                "空闲队列入队后写入播放快照");

            var restored = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
            restored.Start();
            WaitFor(restored, () => restored.Content == LoadState.Ready, "空闲队列恢复内容就绪");
            var restoredPlayer = restored.Player!;
            Check(restoredPlayer.Playing < 0 && restoredPlayer.QueueCount == 2
                && restoredPlayer[restoredPlayer.QueueAt(0)].Id == "s1"
                && restoredPlayer[restoredPlayer.QueueAt(1)].Id == "s2",
                "重启后恢复空闲队列");
            restored.TogglePlay();
            Check(CurrentId(restored) == "s1" && restoredPlayer.QueueCount == 1,
                "恢复的空闲队列点播放可正常开始");
            restored.Next();
            Check(CurrentId(restored) == "s2", "恢复的空闲队列继续播放后续曲目");
        }
    }

    private static void ContextSelectionSurvivesSnapshotRestore()
    {
        var backend = new FakeBackend();
        backend.UseSongs(MakeSongs(4));
        string path = Path.Combine(Path.GetTempPath(), $"spica-context-mask-{Environment.ProcessId}.json");
        string songsPath = Path.ChangeExtension(path, ".songs.json");
        try
        {
            var local = new FileLocalStateStore(path);
            var store = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
            store.Start();
            WaitFor(store, () => store.Content == LoadState.Ready, "选择掩码快照测试内容就绪");
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.PlayNext(player.IndexOf("s2"));
            store.Next();
            Check(CurrentId(store) == "s2" && player.ContextQueueCount == 2,
                "选择掩码前置：手动提前播放上下文曲目后剩余队列保持原序");
            store.Flush(force: true);
            var loaded = local.Load().Playback;
            Check(loaded is not null && loaded.ContextQueue.Length == 2,
                "选择掩码从压缩表示重建派生队列");

            var restored = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
            restored.Start();
            WaitFor(restored, () => restored.Content == LoadState.Ready, "选择掩码快照恢复就绪");
            Check(CurrentId(restored) == "s2" && restored.Player!.ContextQueueCount == 2,
                "重启后保留手动提前播放后的上下文剩余队列");
            restored.Next();
            Check(CurrentId(restored) == "s1", "掩码恢复后先播原队列首项");
            restored.Next();
            Check(CurrentId(restored) == "s3", "掩码恢复后继续原队列次项");
            restored.Next();
            Check(CurrentId(restored) == "s0", "掩码恢复后上下文正常回绕");
        }
        finally
        {
            try { File.Delete(path); } catch { }
            try { File.Delete(songsPath); } catch { }
        }
    }

    private static void PlaybackErrorTests()
    {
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

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            backend.FailingSongIds.Add("s1");
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            store.PlayFrom(player.Daily.Tracks, 0);
            store.Next();
            WaitFor(store, () => CurrentId(store) == "s2", "无法播放时跳过 s1");
            store.Next();
            Check(CurrentId(store) == "s3", "跳过无法播放曲目后继续后续曲目");
            store.Next();
            Check(CurrentId(store) == "s0", "跳过曲目后本轮正常回绕");
            store.Next();
            Check(CurrentId(store) == "s2", "下一轮不再重试已跳过的无法播放曲目",
                CurrentId(store));
        }
    }

    private static void TemporaryPlaybackTests()
    {
        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            int extra = player.AddSong(MakeSong("x", "Extra"));
            store.PlayFrom(player.Daily.Tracks, 0, "歌单");
            store.Next();
            store.PlayTemporary(extra);
            Check(player.IsTemporary && CurrentId(store) == "x" && player.ContextLabel == "歌单"
                && player.ContextQueueCount == 2,
                "临时点播不替换当前播放上下文");
            store.Next();
            Check(!player.IsTemporary && CurrentId(store) == "s2",
                "临时点播结束后恢复上下文下一首");
            store.Prev();
            Check(CurrentId(store) == "x", "临时点播进入上一曲历史");
            store.Prev();
            Check(CurrentId(store) == "s1", "临时点播上一曲回到被打断的歌曲");
            store.Next();
            Check(CurrentId(store) == "x", "从被打断的歌曲下一曲回到临时点播");
            store.Next();
            Check(CurrentId(store) == "s2", "临时点播之后下一曲继续原上下文");

            store.PlayTemporary(extra);
            store.Prev();
            Check(CurrentId(store) == "s2" && !player.IsTemporary,
                "临时点播中上一曲回到被打断的歌曲");
        }

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var store = NewStore(backend, new ScriptedAudioPlayer());
            var player = store.Player!;
            int extra = player.AddSong(MakeSong("x", "Extra"));
            store.PlayFrom(player.Daily.Tracks, 0);
            store.CycleMode();
            store.PlayTemporary(extra);
            int next = player.TakeNext(manual: false);
            Check(next == player.IndexOf("s0") && !player.IsTemporary,
                "单曲循环下临时点播结束回到原上下文曲目");
        }

        {
            var backend = new FakeBackend();
            backend.UseSongs(MakeSongs(4));
            var local = new MemoryLocalStateStore();
            var store = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
            store.Start();
            WaitFor(store, () => store.Content == LoadState.Ready, "临时点播快照内容就绪");
            var player = store.Player!;
            int extra = player.AddSong(MakeSong("x", "Extra"));
            store.PlayFrom(player.Daily.Tracks, 0, "歌单");
            store.PlayTemporary(extra);
            store.Flush(force: true);
            var snapshot = local.Load().Playback;
            Check(snapshot is not null && snapshot.IsTemporary && snapshot.ResumeAnchor >= 0,
                "临时点播状态与恢复锚点写入快照");
            string snapshotPath = Path.Combine(Path.GetTempPath(), $"spica-temp-snapshot-{Environment.ProcessId}.json");
            try
            {
                var fileStore = new FileLocalStateStore(snapshotPath);
                fileStore.Save(local.Load());
                fileStore.Flush();
                var loaded = fileStore.Load().Playback;
                Check(loaded is not null && loaded.IsTemporary && loaded.ResumeAnchor >= 0,
                    "临时点播快照写入文件并读回");
            }
            finally
            {
                try { File.Delete(snapshotPath); } catch { }
                try { File.Delete(Path.ChangeExtension(snapshotPath, ".songs.json")); } catch { }
            }
            var restored = new AppStore(backend, new NullSessions(), local, new ScriptedAudioPlayer());
            restored.Start();
            WaitFor(restored, () => restored.Content == LoadState.Ready, "临时点播快照恢复就绪");
            Check(restored.Player!.IsTemporary && CurrentId(restored) == "x"
                && restored.Player.ContextLabel == "歌单",
                "重启后保持临时点播与挂起上下文");
            restored.Next();
            Check(!restored.Player.IsTemporary && CurrentId(restored) == "s1",
                "重启后临时点播结束继续原上下文");
        }
    }

    private static void QualitySwitchTransactionTests()
    {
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
            float frozenAt = player.Position;
            store.SetQuality("320");
            Check(store.Quality == "320", "音质切换先乐观提交显示");
            WaitFor(store, () => backend.LastQuality == "320", "音质切换请求发出");
            Check(player.Loading && audio.LoadCount == loadsBefore
                && audio.State != PlaybackState.Playing
                && MathF.Abs(player.Position - frozenAt) < 0.001f,
                "音质切换取地址期间停止旧音源并冻结规范时间");
            backend.ReleaseUrlFailure();
            WaitFor(store, () => store.Quality == "flac", "音质切换失败回滚偏好");
            WaitStep(store, () => audio.State == PlaybackState.Playing && player.IsPlaying,
                "音质切换失败恢复旧音源播放");
            Check(CurrentId(store) == "id1" && audio.LoadCount == loadsBefore + 1
                && audio.LastStartAt is { } failedStart && Math.Abs(failedStart - frozenAt) < 0.002,
                "音质切换失败不切歌并从冻结位置恢复旧音源");
            Check(store.TakeNotice() is { } failed && failed.Contains("无法切换"), "音质切换失败给出提示");
            store.Flush(force: true);
            Check(local.Load().Quality == "flac", "音质切换失败恢复持久化偏好");

            int loadsAfterFailure = audio.LoadCount;
            backend.HoldUrl = true;
            float before128 = player.Position;
            store.SetQuality("128");
            Check(player.Loading && audio.State != PlaybackState.Playing
                && MathF.Abs(player.Position - before128) < 0.001f,
                "切换标准音质立即进入冻结准备态");
            WaitFor(store, () => backend.LastQuality == "128", "切换标准音质请求");
            backend.ReleaseUrl();
            WaitFor(store, () => audio.LoadCount == loadsAfterFailure + 1, "音质切换成功后重新加载");
            WaitStep(store, () => audio.State == PlaybackState.Playing && player.IsPlaying,
                "标准音质开始播放");
            Check(store.Quality == "128" && audio.LastStartAt is { } start128
                && Math.Abs(start128 - before128) < 0.002,
                "音质切换成功更新偏好并从冻结位置继续");
            store.Flush(force: true);
            Check(local.Load().Quality == "128", "音质切换成功落盘");

            int loadsAfter128 = audio.LoadCount;
            backend.HoldUrl = true;
            float beforeFlac = player.Position;
            store.SetQuality("flac");
            WaitFor(store, () => backend.LastQuality == "flac", "切换无损请求");
            backend.ReleaseUrl(actualQuality: "320");
            WaitFor(store, () => audio.LoadCount == loadsAfter128 + 1, "降级回退后重新加载");
            Check(audio.LastStartAt is { } startFlac && Math.Abs(startFlac - beforeFlac) < 0.002,
                "降级回退也从同一冻结位置加载");
            Check(store.Quality == "flac" && store.TakeNotice() is { } degraded
                && degraded.Contains("无损") && degraded.Contains("高品"),
                "后端音质降级保留偏好并提示实际音质");
            WaitStep(store, () => audio.State == PlaybackState.Playing && player.IsPlaying,
                "降级音源开始播放");

            int loadsBeforeError = audio.LoadCount;
            backend.HoldUrl = true;
            float beforeHigh = player.Position;
            store.SetQuality("high");
            Check(store.Quality == "high", "音质异常测试前置：乐观提交 Hi-Res");
            WaitFor(store, () => backend.LastQuality == "high", "Hi-Res 请求发出");
            backend.ReleaseUrlException("timeout");
            WaitFor(store, () => store.Quality == "flac", "音质请求异常回滚偏好");
            WaitStep(store, () => audio.State == PlaybackState.Playing && player.IsPlaying,
                "音质请求异常恢复旧音源");
            Check(audio.LoadCount == loadsBeforeError + 1 && CurrentId(store) == "id1"
                && audio.LastStartAt is { } failedHighStart
                && Math.Abs(failedHighStart - beforeHigh) < 0.002
                && store.TakeNotice() is { } errorNotice && errorNotice.Contains("网络异常"),
                "音质请求异常回滚偏好并从冻结位置恢复并提示网络异常");
        }
    }

    private static void DegradedSourceQualityRecoveryReportsActualQuality()
    {
        var session = new AuthSession("42", "tok", "", DateTimeOffset.MaxValue,
            new UserProfile("42", "测试", "测"), "state");
        var backend = new FakeBackend
        {
            RestoreSession = session,
            UrlForQuality = q => q == "128" ? "bad" : "good-" + q,
            HoldUrl = true,
        };
        var local = new MemoryLocalStateStore();
        local.Save(new LocalState([], [], PlayMode.Loop, 0.72f) { Quality = "flac" });
        var audio = new ScriptedAudioPlayer { ReadyFrames = 2, SeekFrames = 1, FailUrl = "bad" };
        var store = new AppStore(backend, new StaticSessions(session), local, audio);
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "降级音源回滚测试内容就绪");
        var player = store.Player!;
        store.Play(0);
        WaitFor(store, () => backend.LastQuality == "flac", "降级音源初始取流请求发出");
        backend.ReleaseUrl(actualQuality: "320");
        WaitStep(store, () => audio.State == PlaybackState.Playing && audio.LastUrl == "good-flac",
            "降级音源按实际音质开始播放");
        Step(store, 2);
        int loads = audio.LoadCount;
        float frozenAt = player.Position;

        backend.HoldUrl = true;
        store.SetQuality("128");
        WaitFor(store, () => backend.LastQuality == "128", "降级音源切换请求发出");
        backend.ReleaseUrl();
        WaitStep(store, () => audio.State == PlaybackState.Playing && audio.LastUrl == "good-flac"
            && audio.LoadCount >= loads + 2, "降级音源加载失败恢复旧源播放");
        Check(store.Quality == "flac" && store.TakeNotice() is { } notice
            && notice.Contains("加载失败") && notice.Contains("已恢复高品"),
            "回滚提示使用旧音源实际音质而不是偏好档位");
        Check(CurrentId(store) == "id1" && audio.LastStartAt is { } start
            && Math.Abs(start - frozenAt) < 0.002,
            "降级音源回滚从冻结位置继续");
    }

    private static void OverlappingQualitySwitchRestoresConfirmedSource()
    {
        var session = new AuthSession("42", "tok", "", DateTimeOffset.MaxValue,
            new UserProfile("42", "测试", "测"), "state");
        var backend = new FakeBackend
        {
            RestoreSession = session,
            UrlForQuality = q => q == "128" ? "bad" : "url-" + q,
        };
        var local = new MemoryLocalStateStore();
        local.Save(new LocalState([], [], PlayMode.Loop, 0.72f) { Quality = "flac" });
        var audio = new ScriptedAudioPlayer { ReadyFrames = 3, SeekFrames = 1, FailUrl = "bad" };
        var store = new AppStore(backend, new StaticSessions(session), local, audio);
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "连续切音质测试内容就绪");
        var player = store.Player!;
        store.Play(0);
        WaitStep(store, () => audio.State == PlaybackState.Playing && audio.LastUrl == "url-flac",
            "连续切音质测试初始无损播放");
        int loads = audio.LoadCount;

        backend.HoldUrl = true;
        store.SetQuality("320");
        WaitFor(store, () => backend.LastQuality == "320" && backend.PlayUrlCalls == 2,
            "连续切音质第一次请求发出");
        backend.ReleaseUrl();
        WaitFor(store, () => audio.LoadCount == loads + 1 && audio.LastUrl == "url-320",
            "第一次切换音源已挂接但尚未进入播放");
        Check(store.Quality == "320" && player.Loading, "第一次切换挂在未确认的播放准备中");

        backend.HoldUrl = true;
        store.SetQuality("128");
        WaitFor(store, () => backend.LastQuality == "128" && backend.PlayUrlCalls == 3,
            "连续切音质第二次请求发出");
        backend.ReleaseUrl();
        WaitStep(store, () => audio.State == PlaybackState.Playing && audio.LastUrl == "url-flac"
            && audio.LoadCount == loads + 3, "第二次切换加载失败回滚到最初的确认音源");
        Check(store.Quality == "flac" && player.IsPlaying,
            "连续切换失败恢复确认偏好与播放状态");
        Check(store.TakeNotice() is { } notice && notice.Contains("标准加载失败") && notice.Contains("已恢复无损"),
            "连续切换失败按确认音源提示恢复");
    }
}
