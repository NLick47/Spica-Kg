using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SpicaKg.Backend;
using SpicaKg.Playback;

namespace SpicaKg.App;

public sealed partial class AppStore
{
    

    
    public void Start()
    {
        _prefs = _local.Load();
        _preferredQuality = QualityTier.Normalize(_prefs.Quality);
        _prefs = _prefs with { Quality = _preferredQuality };
        SidebarCollapsed = _prefs.SidebarCollapsed;
        LyricsPanel = _prefs.LyricsPanel;
        LyricsTranslation = _prefs.LyricsTranslation;
        DesktopLyrics = _prefs.DesktopLyrics;
        DesktopLyricsLocked = _prefs.DesktopLyricsLocked;
        DesktopLyricsX = _prefs.DesktopLyricsX;
        DesktopLyricsY = _prefs.DesktopLyricsY;
        DesktopLyricsFontSize = DesktopLyricsFont.Normalize(_prefs.DesktopLyricsFontSize);
        DesktopLyricsTranslation = _prefs.DesktopLyricsTranslation;
        ThemeLight = _prefs.ThemeLight;
        _searchHistory = NormalizeSearchHistory(_prefs.SearchHistory);
        InitCheckIn();

        Run(async _ =>
        {
            
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var ct = timeout.Token;
            var saved = await _sessions.LoadAsync(ct).ConfigureAwait(false);
            var session = saved is null ? null : await _backend.RestoreAsync(saved, ct).ConfigureAwait(false);
            return () =>
            {
                Auth = session;
                if (session is not null)
                {
                    RequestAvatar(session);
                    TryStartDailyCheckIn();
                }
                LoadContent();
            };
        }, _ => LoadContent());
    }

    
    public void StartQrLogin()
    {
        int generation = ++_qrGeneration;
        var cancel = ReplaceCancel(ref _qrCancel);
        var ct = cancel.Token;
        Qr = null;
        QrLoading = true;
        QrError = null;
        QrMessage = null;
        QrState = QrLoginState.WaitingScan;

        RunDetached("qr login", async () =>
        {
            try
            {
                var ticket = await _backend.CreateQrLoginAsync(ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                Post(() =>
                {
                    if (generation != _qrGeneration) return;
                    Qr = ticket;
                    QrLoading = false;
                });

                while (generation == Volatile.Read(ref _qrGeneration) && !ct.IsCancellationRequested)
                {
                    var status = await _backend.PollQrLoginAsync(ticket.Key, ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    Post(() => ApplyQr(status, generation));
                    if (status.State is QrLoginState.Expired or QrLoginState.Success) break;
                    await Task.Delay(QrPollMs, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                Post(() =>
                {
                    if (generation != _qrGeneration) return;
                    QrLoading = false;
                    QrError = Describe(ex);
                });
            }
        });
    }

    
    public void StopQrLogin()
    {
        _qrGeneration++;
        _qrCancel?.Cancel();
        _qrCancel = null;
        Qr = null;
        QrLoading = false;
        QrError = null;
        QrMessage = null;
    }

    private void ApplyQr(QrLoginStatus status, int generation)
    {
        if (generation != _qrGeneration) return;
        QrState = status.State;
        QrMessage = status.Message;
        if (status.State == QrLoginState.Success && status.Session is not null)
            SignIn(status.Session, generation);
    }

    
    public void SignOut()
    {
        if (Auth is null) return;
        Flush();
        StopQrLogin();
        Auth = null;
        _checkInAttemptKey = "";
        var leaving = GuardAsync("sign out", async () =>
        {
            try
            {
                await _backend.SignOutAsync().ConfigureAwait(false);
                await _sessions.ClearAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Store] sign-out failed: {ex.Message}");
            }
        });
        LoadContent(leaving);
    }

    public void Reload() => LoadContent();

    private void SignIn(AuthSession session, int generation)
    {
        if (generation != _qrGeneration) return;
        _qrGeneration++;
        _qrCancel?.Cancel();
        _qrCancel = null;
        try
        {
            _backend.CommitSession(session);
        }
        catch (Exception ex)
        {
            QrLoading = false;
            QrError = Describe(ex);
            return;
        }
        Qr = null;
        QrLoading = false;
        QrError = null;
        QrMessage = null;
        Auth = session;
        RequestAvatar(session);
        _ = GuardAsync("session save", () => _sessions.SaveAsync(session));
        TryStartDailyCheckIn();
        LoadContent();
    }

}
