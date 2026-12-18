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
    
    public PlayerState? Player { get; private set; } = PlayerState.Empty;

    
    private int _trackRequest;               
    private int _unplayable;                 
    private int _searchRequest;
    private int _suggestRequest;
    private CancellationTokenSource? _suggestCancel;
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

    
    public bool SidebarCollapsed { get; private set; }
    public bool LyricsPanel { get; private set; }
    public bool LyricsTranslation { get; private set; }
    public bool DesktopLyrics { get; private set; }
    public bool DesktopLyricsLocked { get; private set; }
    public int DesktopLyricsX { get; private set; } = -1;
    public int DesktopLyricsY { get; private set; } = -1;
    public float DesktopLyricsFontSize { get; private set; } = DesktopLyricsFont.DefaultSize;
    public bool DesktopLyricsTranslation { get; private set; } = true;
    public bool? ThemeLight { get; private set; }
    private LocalState _prefs = LocalState.Empty;

    
    private LoadState _mineState = LoadState.Idle;
    private LoadState _recommendedPlaylistsState = LoadState.Idle;
    private LoadState _channelsState = LoadState.Idle;
    private LoadState _ranksState = LoadState.Idle;
    private LoadState _historyState = LoadState.Idle;
    private bool _discoverRestStarted;

    
    private readonly HashSet<(string Cover, CoverSlot Slot)> _coverRequests = new();
    
    private readonly HashSet<string> _playlistCoverRequests = new(StringComparer.Ordinal);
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
        while (_pending.TryDequeue(out var apply)) apply();
    }


    

    private void Run(Func<CancellationToken, Task<Action>> work, Action<Exception> onError)
    {
        Interlocked.Increment(ref _pendingRequests);
        _ = Task.Run(async () =>
        {
            try
            {
                var apply = await work(CancellationToken.None).ConfigureAwait(false);
                Post(apply);
            }
            catch (Exception ex)
            {
                Post(() => onError(ex));
            }
            finally
            {
                Interlocked.Decrement(ref _pendingRequests);
                Wake?.Invoke();
            }
        });
    }

    private void Post(Action apply)
    {
        _pending.Enqueue(apply);
        Wake?.Invoke();
    }

    private static string Describe(Exception ex)
        => ex is BackendException ? ex.Message : $"网络异常：{ex.Message}";
}
