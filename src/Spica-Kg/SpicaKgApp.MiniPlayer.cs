using System;
using Spica.Hosting;
using SpicaKg.App;
using SpicaKg.UI;

namespace SpicaKg;

internal sealed partial class SpicaKgApp
{
    private readonly bool _startupMini = Environment.GetEnvironmentVariable("SPICA_KG_MINI") is not null;
    private SecondaryWindow? _miniWindow;
    private MiniPlayer? _miniPlayer;
    private bool _miniActive;
    private bool _miniWindowOnTop;
    private long _nextMiniCreateAt;

    private void EnterMiniMode()
    {
        if (_services is null) return;
        _miniActive = true;
        if (_services.Window.Visible)
        {
            _services.Window.Visible = false;
            OnMainWindowHidden();
        }
        UpdateMiniWindow();
        _services.RequestFrame();
    }

    private void CloseMiniWindow()
    {
        _miniPlayer = null;
        if (_miniWindow is not { } window) return;
        _miniWindow = null;
        window.Visible = false;
        window.Dispose();
    }

    private void ExitMiniModeToMainCore()
    {
        _miniActive = false;
        CloseMiniWindow();
    }

    private void ReopenPrimaryWindow()
    {
        if (_services is null) return;
        if (_miniActive)
        {
            UpdateMiniWindow();
            if (_miniWindow is not null)
            {
                _miniWindow.Visible = true;
                _miniWindow.Activate();
            }
            _services.RequestFrame();
            return;
        }
        ShowMainWindow();
    }

    private void CloseMiniWindowFromUser()
    {
        if (_tray is null)
        {
            ShowMainWindow();
            return;
        }
        _miniActive = false;
        CloseMiniWindow();
        if (_services is not null && !_services.Window.Visible) OnMainWindowHidden();
    }

    private void ToggleMiniMode()
    {
        if (_services is null) return;
        if (_miniActive) ShowMainWindow();
        else EnterMiniMode();
    }

    private void UpdateMiniWindow()
    {
        if (_services is null) return;
        if (!_miniActive)
        {
            if (_miniWindow is not null) CloseMiniWindow();
            return;
        }
        if (_miniWindow is not null && _miniWindowOnTop != _store.MiniAlwaysOnTop)
        {
            _miniWindowOnTop = _store.MiniAlwaysOnTop;
            _miniWindow.SetAlwaysOnTop(_miniWindowOnTop);
        }
        EnsureMiniWindow();
    }

    private void EnsureMiniWindow()
    {
        if (_services is null || !_miniActive || _miniWindow is not null) return;
        if (Environment.TickCount64 < _nextMiniCreateAt) return;
        bool onTop = _store.MiniAlwaysOnTop;
        var player = new MiniPlayer(_store, _assets, _services.Platform,
            () => PostTray(ShowMainWindow),
            () => PostTray(CloseMiniWindowFromUser));
        var options = new SecondaryWindowOptions
        {
            Title = "Spica-Kg 小窗口",
            Width = (int)MathF.Round(MiniPlayer.WindowWidth),
            Height = (int)MathF.Round(MiniPlayer.WindowHeightFor(_store.MiniLyricsVisible)),
            AtlasSize = 1024,
            Images = true,
            Transparent = true,
            AlwaysOnTop = onTop,
            Focusable = true,
            Utility = true,
        };
        SecondaryWindow window;
        try
        {
            window = _services.OpenWindow(options, player);
        }
        catch (Exception ex)
        {
            _nextMiniCreateAt = Environment.TickCount64 + 1000;
            Console.Error.WriteLine("[mini] create failed: " + ex.Message);
            return;
        }
        _nextMiniCreateAt = 0;
        _miniPlayer = player;
        _miniWindow = window;
        _miniWindowOnTop = onTop;
        window.Visible = true;
        window.Activate();
    }
}
