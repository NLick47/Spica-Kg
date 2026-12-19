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

    private static void MacClockSeekStaysSynced()
    {
        string path = Path.Combine(Path.GetTempPath(), $"spica-clock-seek-{Environment.ProcessId}.wav");
        try
        {
            WriteSilentWav(path, seconds: 4, sampleRate: 8000);
            using var player = new MacAudioPlayer();
            var clock = new PlaybackClock(player);
            clock.Begin(0, true);
            clock.Attach(new Uri(path).AbsoluteUri, 4.0);
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 2500 && (!clock.IsLive || clock.Position < 0.25f))
            {
                clock.Tick();
                Thread.Sleep(8);
            }
            Check(clock.IsLive && MathF.Abs(clock.Position - (float)player.Position) < 0.02f,
                "mac 真实播放器起播后时钟与播放器位置一致");

            clock.Seek(1.2f);
            Check(clock.IsPreparing && MathF.Abs(clock.Position - 1.2f) < 0.001f,
                "mac 真实播放器定位期间时钟冻结在目标");
            sw.Restart();
            bool settled = false;
            while (sw.ElapsedMilliseconds < 2000)
            {
                clock.Tick();
                if (clock.IsLive && MathF.Abs(clock.Position - 1.2f) < 0.2f)
                {
                    settled = true;
                    break;
                }
                Thread.Sleep(8);
            }
            Check(settled && MathF.Abs(clock.Position - (float)player.Position) < 0.02f,
                "mac 真实播放器定位完成后时钟与播放器位置一致",
                $"state={clock.IsLive} pos={clock.Position:F3} audio={player.Position:F3} audioState={player.State}");

            clock.Seek(0.6f);
            clock.Seek(1.8f);
            sw.Restart();
            bool doubleSettled = false;
            while (sw.ElapsedMilliseconds < 2000)
            {
                clock.Tick();
                if (clock.IsLive && MathF.Abs(clock.Position - 1.8f) < 0.2f)
                {
                    doubleSettled = true;
                    break;
                }
                Thread.Sleep(8);
            }
            Check(doubleSettled && MathF.Abs(clock.Position - (float)player.Position) < 0.02f,
                "mac 真实播放器连续定位后时钟与播放器位置一致",
                $"state={clock.IsLive} pos={clock.Position:F3} audio={player.Position:F3} audioState={player.State}");
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL mac clock seek test: " + ex.Message);
            _failures++;
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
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

    private static void WindowsClockSeeksStaySynced()
    {
        string path = Path.Combine(Path.GetTempPath(), $"spica-clock-seek-{Environment.ProcessId}.wav");
        try
        {
            WriteSilentWav(path, seconds: 3, sampleRate: 44100);
            using var player = new WindowsAudioPlayer();
            var clock = new PlaybackClock(player);
            clock.Begin(0, true);
            clock.Attach(new Uri(path).AbsoluteUri, 4.0);
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 3000 && (!clock.IsLive || clock.Position < 0.25f))
            {
                clock.Tick();
                Thread.Sleep(8);
            }
            Check(clock.IsLive && MathF.Abs(clock.Position - (float)player.Position) < 0.02f,
                "win 真实播放器起播后时钟与播放器位置一致");

            clock.Seek(1.2f);
            Check(clock.IsPreparing && MathF.Abs(clock.Position - 1.2f) < 0.001f,
                "win 真实播放器定位期间时钟冻结在目标");
            sw.Restart();
            bool settled = false;
            while (sw.ElapsedMilliseconds < 2000)
            {
                clock.Tick();
                if (clock.IsLive && MathF.Abs(clock.Position - 1.2f) < 0.2f)
                {
                    settled = true;
                    break;
                }
                Thread.Sleep(8);
            }
            Check(settled && MathF.Abs(clock.Position - (float)player.Position) < 0.02f,
                "win 真实播放器定位完成后时钟与播放器位置一致",
                $"state={clock.IsLive} pos={clock.Position:F3} audio={player.Position:F3} audioState={player.State}");

            clock.Pause();
            sw.Restart();
            while (sw.ElapsedMilliseconds < 1000 && player.State != PlaybackState.Paused)
            {
                clock.Tick();
                Thread.Sleep(8);
            }
            clock.Seek(3.5f);
            bool endSettled = false;
            sw.Restart();
            while (sw.ElapsedMilliseconds < 2000)
            {
                clock.Tick();
                if (clock.IsLive || clock.Failed) { endSettled = true; break; }
                Thread.Sleep(8);
            }
            Check(endSettled && clock.IsLive && !clock.Failed
                && MathF.Abs(clock.Position - (float)player.Position) < 0.02f
                && clock.Position <= 3.01f && clock.Position >= 2.9f,
                "win 暂停定位到元数据末尾之后按真实时长收敛而不失败",
                $"state={clock.IsLive} failed={clock.Failed} pos={clock.Position:F3} audio={player.Position:F3} err={clock.Error}");

            using var pausedPlayer = new WindowsAudioPlayer();
            var paused = new PlaybackClock(pausedPlayer);
            paused.Begin(3.5, false);
            paused.Attach(new Uri(path).AbsoluteUri, 4.0);
            sw.Restart();
            bool loadSettled = false;
            while (sw.ElapsedMilliseconds < 2000)
            {
                paused.Tick();
                if (paused.IsLive || paused.Failed) { loadSettled = true; break; }
                Thread.Sleep(8);
            }
            Check(loadSettled && paused.IsLive && !paused.Failed && !paused.IsPlaying
                && paused.Position <= 3.01f && paused.Position >= 2.9f,
                "win 暂停加载元数据末段位置按真实时长收敛",
                $"state={paused.IsLive} failed={paused.Failed} pos={paused.Position:F3} err={paused.Error}");
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL win clock seek test: " + ex.Message);
            _failures++;
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    private static void MacTrayTextEncoding()
    {
        NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");
        nint text = Spica.Platform.MacObjC.StringFrom("歌词\0尾");
        ulong length = Spica.Platform.MacObjC.MsgUlong(text, Spica.Platform.MacObjC.Sel("length"));
        Check(length == 4, "macOS 托盘字符串保留 NUL 后的完整 UTF-16 长度", $"length={length}");

        nint empty = Spica.Platform.MacObjC.StringFrom("");
        Check(Spica.Platform.MacObjC.MsgUlong(empty, Spica.Platform.MacObjC.Sel("length")) == 0,
            "macOS 空字符串构造长度为零");

        nint owned = Spica.Platform.MacObjC.NewNSString("a\0b");
        ulong ownedLength = Spica.Platform.MacObjC.MsgUlong(owned, Spica.Platform.MacObjC.Sel("length"));
        Spica.Platform.MacObjC.Release(owned);
        Check(ownedLength == 3, "macOS 所有权字符串保留 NUL 后的完整长度", $"length={ownedLength}");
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
