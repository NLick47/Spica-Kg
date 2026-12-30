using System;
using System.Runtime;
using Spica.Hosting;
using SpicaKg.UI;

namespace SpicaKg;

internal sealed partial class SpicaKgApp
{
    private const int HiddenReclaimDelayMs = 2000;

    private SecondaryWindow? _lyricsWindow;
    private long _hiddenReclaimAt;

    private void EnsureDesktopLyricsWindow()
    {
        if (_services is null || _lyrics is null) return;
        bool want = _store.DesktopLyrics && _store.Player is { Playing: >= 0 };
        if (want && _lyricsWindow is null)
        {
            var lyricMetrics = SpicaKgTheme.DesktopLyric.MetricsFor(_store.DesktopLyricsFontSize);
            var window = _services.OpenWindow(new SecondaryWindowOptions
            {
                Title = "Spica-Kg 桌面歌词",
                Width = Math.Max(1, (int)MathF.Round(lyricMetrics.Width)),
                Height = Math.Max(1, (int)MathF.Round(lyricMetrics.Height)),
                AtlasSize = 2048,
                Transparent = true,
                AlwaysOnTop = true,
                Focusable = false,
                Utility = true,
                X = _store.DesktopLyricsX >= 0 ? _store.DesktopLyricsX : null,
                Y = _store.DesktopLyricsY >= 0 ? _store.DesktopLyricsY : null,
            }, _lyrics);
            _lyricsWindow = window;
        }
        else if (want && _lyricsWindow is { IsSuspended: true } suspendedLyrics)
        {
            suspendedLyrics.Resume();
            _services.RequestFrame();
        }
        else if (!want && _lyricsWindow is not null)
        {
            _lyricsWindow.Dispose();
            _lyricsWindow = null;
        }
    }

    private void OnMainWindowHidden()
    {
        if (_services is null) return;
        _hiddenReclaimAt = Environment.TickCount64 + HiddenReclaimDelayMs;
        _pendingTransition?.Dispose();
        _pendingTransition = null;
        _view.OnHidden();
        int releasedCovers = _services.IsMainWindowSuspended
            ? 0
            : _assets.TrimUnusedSince(_services.ImageStore.CurrentFrame);
        EnsureDesktopLyricsWindow();
        if (_trace)
        {
            Console.WriteLine($"[reclaim] hide coversReleased={releasedCovers} " +
                              $"cache={_services.ImageDecodeCache.Bytes / 1024}KB " +
                              $"mem={GC.GetTotalMemory(false) / 1048576}MB ws={Environment.WorkingSet / 1048576}MB");
        }
    }

    private void OnMainWindowShown()
    {
        _hiddenReclaimAt = 0;
    }

    private void UpdateHiddenReclaim()
    {
        if (_services is null || _hiddenReclaimAt == 0) return;
        if (_services.Window.Visible || _miniActive)
        {
            _hiddenReclaimAt = 0;
            return;
        }
        if (Environment.TickCount64 < _hiddenReclaimAt) return;
        _hiddenReclaimAt = 0;
        EnsureDesktopLyricsWindow();
        long before = GC.GetTotalMemory(false);
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        if (_trace)
        {
            long after = GC.GetTotalMemory(false);
            Console.WriteLine($"[reclaim] idle mem {before / 1048576}MB -> {after / 1048576}MB " +
                              $"ws={Environment.WorkingSet / 1048576}MB covers={_assets.LoadedCovers}");
        }
    }
}
