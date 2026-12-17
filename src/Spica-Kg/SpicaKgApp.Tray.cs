using System;
using System.Collections.Generic;
using System.Threading;
using Spica.Hosting;
using Spica.Runtime;
using SpicaKg.App;
using SpicaKg.UI;

namespace SpicaKg;

internal sealed partial class SpicaKgApp
{
    private ITrayIcon? _tray;
    private TrayMenu? _trayMenu;
    private readonly Queue<Action> _trayCommands = new();
    private string? _lastTrayToolTip;
    private bool _hideToTrayRequested;
    private bool _trayHintShown;
    private bool _exitRequested;

    private void SetupTray(HostServices services)
    {
        if (services.Headless || services.Platform is not { } platform) return;
        _tray = platform.CreateTrayIcon(new TrayIconOptions
        {
            ToolTip = "Spica-Kg",
            IconPainter = TrayIconArt.Render,
            ContextMenuRequested = OnTrayContextMenu,
            Activated = () => PostTray(ShowMainWindow),
        });
        if (_tray is null) return;

        _trayMenu = new TrayMenu(_store, _assets, platform,
            () => _services?.Window.Visible ?? false,
            () => PostTray(ToggleMainWindow),
            () => PostTray(RequestExitFromTray));
        _trayMenu.Attach(services.OpenSatellite(new SatelliteOptions
        {
            Title = "Spica-Kg 托盘菜单",
            Width = TrayMenu.WindowWidth,
            Height = TrayMenu.WindowHeight,
            AtlasSize = 1024,
            Images = true,
            Transparent = true,
            AlwaysOnTop = true,
            Utility = true,
            Focusable = true,
            X = 0,
            Y = 0,
        }, _trayMenu));
        services.Window.OnCloseRequested = OnWindowCloseRequested;
    }

    private void OnTrayContextMenu(int x, int y)
    {
        // 还在 WndProc 事件分发里：只登记，通知收起和菜单打开都放到主循环 Update
        _trayMenu?.RequestOpen(x, y);
        PostTray(() => _tray?.HideNotification());
    }

    // 关闭按钮/Alt+F4 先把关闭请求拦下来，真正隐藏放到 Update 里做，避免在事件分发里重入窗口操作
    private bool OnWindowCloseRequested()
    {
        if (_tray is null || _exitRequested) return false;
        _hideToTrayRequested = true;
        return true;
    }

    private void PostTray(Action command)
    {
        lock (_trayCommands) _trayCommands.Enqueue(command);
    }

    private void DrainTrayCommands()
    {
        while (true)
        {
            Action? command;
            lock (_trayCommands)
            {
                if (_trayCommands.Count == 0) break;
                command = _trayCommands.Dequeue();
            }
            try { command(); }
            catch (Exception ex) { Console.Error.WriteLine("[tray] " + ex.Message); }
        }
    }

    private void UpdateTray()
    {
        DrainTrayCommands();
        if (_services is null) return;
        if (_hideToTrayRequested)
        {
            _hideToTrayRequested = false;
            HideMainWindowToTray(notify: true);
        }
        if (_tray is null) return;
        // 主窗口隐藏后宿主不再调用 Draw，异步结果需要在这里落到 Store
        if (!_services.Window.Visible) _store.Pump();
        string toolTip = BuildTrayToolTip();
        if (string.Equals(toolTip, _lastTrayToolTip, StringComparison.Ordinal)) return;
        _lastTrayToolTip = toolTip;
        _tray.SetToolTip(toolTip);
    }

    private void HideMainWindowToTray(bool notify)
    {
        if (_services is null) return;
        if (_tray is null)
        {
            _services.Window.ShouldClose = true;
            return;
        }
        _services.Window.Visible = false;
        if (!notify || _trayHintShown) return;
        _trayHintShown = true;
        _tray.ShowNotification("Spica-Kg", "已最小化到托盘，仍在后台运行。单击托盘图标可恢复窗口。");
    }

    private void ShowMainWindow()
    {
        if (_services is null) return;
        _services.Window.Visible = true;
        _services.Window.Activate();
        Volatile.Write(ref _wakeFlag, 1);
    }

    private void ToggleMainWindow()
    {
        if (_services is null) return;
        if (_services.Window.Visible) HideMainWindowToTray(notify: false);
        else ShowMainWindow();
    }

    private void RequestExitFromTray()
    {
        _exitRequested = true;
        if (_services is not null) _services.Window.ShouldClose = true;
    }

    private string BuildTrayToolTip()
    {
        var player = _store.Player;
        if (_store.Content != LoadState.Ready || player is null
            || ReferenceEquals(player, PlayerState.Empty) || player.Playing < 0)
            return "Spica-Kg";
        var current = player.Current;
        string title = current.Title.Length > 0 ? current.Title : "Spica-Kg";
        string state = player.IsPlaying ? "" : " · 已暂停";
        string text = current.Artist.Length > 0
            ? $"{title} - {current.Artist}{state}"
            : $"{title}{state}";
        if (text.Length > 100) text = text[..99] + "…";
        return "Spica-Kg · " + text;
    }

    private void ShutdownTray()
    {
        _tray?.Dispose();
        _tray = null;
        _trayMenu = null;
        if (_services is not null) _services.Window.OnCloseRequested = null;
    }
}
