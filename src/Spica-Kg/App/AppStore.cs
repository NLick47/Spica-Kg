using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SpicaKg.Backend;
using SpicaKg.Playback;

namespace SpicaKg.App;

public enum LoadState { Idle, Loading, Ready, Failed }


public enum CoverSlot { Small, Large, Avatar }





public sealed partial class AppStore
{
    private readonly IMusicBackend _backend;
    private readonly ISessionStore _sessions;
    private readonly ILocalStateStore _local;
    private readonly IAudioPlayer _audio;
    private readonly PlaybackClock _clock;
    private readonly ConcurrentQueue<Action> _pending = new();
    private int _generation;                 

    
    public AuthSession? Auth { get; private set; }

    
    private const int QrPollMs = 2000;
    private int _qrGeneration;               
    public QrLoginTicket? Qr { get; private set; }
    public bool QrLoading { get; private set; }
    public QrLoginState QrState { get; private set; } = QrLoginState.WaitingScan;
    public string? QrMessage { get; private set; }     
    public string? QrError { get; private set; }

    
    public LoadState Content { get; private set; } = LoadState.Idle;
    public string? ContentError { get; private set; }
    
    public PlayerState Player { get; private set; } = PlayerState.Empty;

    
    private int _trackRequest;               
    private int _qualityRequest;
    private CancellationTokenSource? _qualityCancel;
    private int _unplayable;                 
    private int _searchRequest;
    private int _suggestRequest;
    private CancellationTokenSource? _suggestCancel;
    private CancellationTokenSource? _searchCancel;
    private CancellationTokenSource? _albumCancel;
    private CancellationTokenSource? _artistCancel;
    private CancellationTokenSource? _playlistCancel;
    private CancellationTokenSource? _trackCancel;
    private CancellationTokenSource? _contentCancel;
    private CancellationTokenSource? _fmCancel;
    private CancellationTokenSource? _qrCancel;
    private bool _hotRequested;
    private string[] _searchHistory = [];
    private int _playlistRequest;
    private int _albumRequest;
    private int _artistRequest;
    private int _fmRequest;
    private bool _playWhenLoaded;            
    private int _historyUploadTrack = -1;     
    private bool _historyUploadSent;
    private bool _localDirty;
    private long _lastLocalSave;
    public string? Notice { get; private set; }   

    
    public bool HasPendingRequests => Volatile.Read(ref _pendingRequests) > 0;

    
    private LocalState _prefs = LocalState.Empty;

    public bool SidebarCollapsed => _prefs.SidebarCollapsed;
    public bool LyricsPanel => _prefs.LyricsPanel;
    public bool LyricsTranslation => _prefs.LyricsTranslation;
    public bool DesktopLyrics => _prefs.DesktopLyrics;
    public bool TrayLyrics => _prefs.TrayLyrics;
    public bool DesktopLyricsLocked => _prefs.DesktopLyricsLocked;
    public int DesktopLyricsX => _prefs.DesktopLyricsX;
    public int DesktopLyricsY => _prefs.DesktopLyricsY;
    public float DesktopLyricsFontSize => _prefs.DesktopLyricsFontSize;
    public bool DesktopLyricsTranslation => _prefs.DesktopLyricsTranslation;
    public bool MiniAlwaysOnTop => _prefs.MiniAlwaysOnTop;
    public bool MiniLyricsVisible => _prefs.MiniLyricsVisible;
    public int MiniX => _prefs.MiniX;
    public int MiniY => _prefs.MiniY;
    public string? ThemeId => _prefs.ThemeId;
    public bool CheckUpdates => _prefs.CheckUpdates;
    public int FrameRateLimit => _prefs.FrameRateLimit;
    public string Quality => IsSignedIn ? _prefs.Quality : QualityTier.Standard;

    private const int DefaultCoverCacheLimitMB = 512;
    public bool CanConfigureCoverCache => _backend is ICoverCacheControl;
    public bool CoverCacheEnabled => (_backend as ICoverCacheControl)?.CoverCacheEnabled ?? false;
    public int CoverCacheLimitMB => (_backend as ICoverCacheControl)?.CoverCacheLimitMB ?? DefaultCoverCacheLimitMB;

    public bool SetCoverCacheEnabled(bool enabled)
    {
        if (_backend is not ICoverCacheControl control) return false;
        if (control.CoverCacheEnabled == enabled) return true;
        return control.SetCoverCache(enabled, control.CoverCacheLimitMB);
    }

    public bool SetCoverCacheLimitMB(int maxMB)
    {
        if (_backend is not ICoverCacheControl control) return false;
        if (control.CoverCacheLimitMB == maxMB) return true;
        return control.SetCoverCache(control.CoverCacheEnabled, maxMB);
    }

    public int ClearCoverCache()
        => (_backend as ICoverCacheControl)?.ClearCoverCache() ?? 0;

    
    private LoadState _mineState = LoadState.Idle;
    private LoadState _recommendedPlaylistsState = LoadState.Idle;
    private LoadState _discoverState = LoadState.Idle;
    private LoadState _ranksState = LoadState.Idle;
    private LoadState _historyState = LoadState.Idle;

    
    private readonly HashSet<(string Cover, CoverSlot Slot)> _coverRequests = new();
    private readonly Dictionary<(string Cover, CoverSlot Slot), long> _coverFailureUntil = new();
    private const long CoverFailureBackoffMs = 30_000;
    private const int MaxCoverFailures = 256;
    
    private readonly HashSet<string> _playlistCoverRequests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _playlistCoverFailures = new(StringComparer.Ordinal);
    private int _pendingRequests;

    
    public event Action<string, string, CoverSlot>? CoverReady;

    public bool IsSignedIn => Auth is not null;

    
    public event Action? Wake;

    public AppStore(IMusicBackend backend, ISessionStore sessions, ILocalStateStore local, IAudioPlayer audio)
    {
        _backend = backend;
        _sessions = sessions;
        _local = local;
        _audio = audio;
        _clock = new PlaybackClock(audio);
    }

    public void Pump()
    {
        while (_pending.TryDequeue(out var apply))
        {
            try
            {
                apply();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Store] pending update failed: {ex.Message}");
            }
        }
    }


    

    private static async Task GuardAsync(string label, Func<Task> work)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Store] {label} failed: {ex.Message}");
        }
    }

    private void RunDetached(string label, Func<Task> work)
        => _ = Task.Run(() => GuardAsync(label, work));

    private void Run(Func<CancellationToken, Task<Action>> work, Action<Exception> onError,
        CancellationToken ct = default)
        => RunTracked("request", () => RunCore(work, onError, ct));

    private void RunTracked(string label, Func<Task> work)
    {
        Interlocked.Increment(ref _pendingRequests);
        RunDetached(label, async () =>
        {
            try
            {
                await work().ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Decrement(ref _pendingRequests);
                NotifyWake();
            }
        });
    }

    private bool IsCurrent(PlayerState player) => ReferenceEquals(player, Player);

    private bool IsCurrent(PlayerState player, int generation)
        => generation == _generation && ReferenceEquals(player, Player);

    private bool IsCurrent(PlayerState player, int request, int currentRequest)
        => request == currentRequest && ReferenceEquals(player, Player);

    private async Task RunCore(Func<CancellationToken, Task<Action>> work, Action<Exception> onError,
        CancellationToken ct)
    {
        try
        {
            var apply = await work(ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) return;
            Post(() =>
            {
                if (!ct.IsCancellationRequested) apply();
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Post(() =>
            {
                if (!ct.IsCancellationRequested) onError(ex);
            });
        }
    }

    private static CancellationTokenSource ReplaceCancel(ref CancellationTokenSource? slot)
    {
        slot?.Cancel();
        var next = new CancellationTokenSource();
        slot = next;
        return next;
    }

    private void CancelRequests()
    {
        _contentCancel?.Cancel();
        _contentCancel = null;
        _trackCancel?.Cancel();
        _trackCancel = null;
        _qualityCancel?.Cancel();
        _qualityCancel = null;
        _searchCancel?.Cancel();
        _searchCancel = null;
        _albumCancel?.Cancel();
        _albumCancel = null;
        _artistCancel?.Cancel();
        _artistCancel = null;
        _playlistCancel?.Cancel();
        _playlistCancel = null;
        _fmCancel?.Cancel();
        _fmCancel = null;
        _suggestCancel?.Cancel();
        _suggestCancel = null;
        _searchRequest++;
        _albumRequest++;
        _artistRequest++;
        _playlistRequest++;
        _fmRequest++;
        _suggestRequest++;
        _trackRequest++;
        _qualityRequest++;
        SearchTipsLoading = false;
    }

    private static void RecordFailure<TKey>(Dictionary<TKey, long> failures, TKey key, long now)
        where TKey : notnull
    {
        if (failures.Count >= MaxCoverFailures)
        {
            List<TKey>? expired = null;
            foreach (var pair in failures)
                if (pair.Value <= now) (expired ??= new List<TKey>()).Add(pair.Key);
            if (expired is not null)
                for (int i = 0; i < expired.Count; i++) failures.Remove(expired[i]);
            if (failures.Count >= MaxCoverFailures) failures.Clear();
        }
        failures[key] = now + CoverFailureBackoffMs;
    }

    private void Post(Action apply)
    {
        _pending.Enqueue(apply);
        NotifyWake();
    }

    private void NotifyWake()
    {
        try
        {
            Wake?.Invoke();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Store] wake failed: {ex.Message}");
        }
    }

    private static string Describe(Exception ex)
        => ex switch
        {
            BackendException => ex.Message,
            OperationCanceledException => "请求超时，请重试",
            _ => $"网络异常：{ex.Message}",
        };
}
