using System;

namespace SpicaKg.Playback;

public sealed class PlaybackClock
{
    private enum Phase { Idle, Preparing, Starting, Live, Failed }

    private const double PositionEpsilon = 0.0005;
    private const double SeekSettleTolerance = 0.05;
    private const int PlaybackGraceTicks = 4;
    private const int ReconcileRetryTicks = 12;
    internal const long AudioLoadTimeoutMs = 15_000;

    private readonly IAudioPlayer _audio;
    private readonly Func<long> _nowMs;
    private Phase _phase = Phase.Idle;
    private double _anchor;
    private double _sourceOffset;
    private double _lastLivePosition;
    private bool _wantPlaying;
    private bool _seeking;
    private int _mismatchTicks;
    private int _reconcileAttempts;
    private long _loadStartedAtMs;
    private string? _failureError;

    public PlaybackClock(IAudioPlayer audio) : this(audio, static () => Environment.TickCount64)
    {
    }

    internal PlaybackClock(IAudioPlayer audio, Func<long> nowMs)
    {
        _audio = audio;
        _nowMs = nowMs;
    }

    public string? Error => _failureError ?? _audio.Error;

    public bool IsLive => _phase == Phase.Live;
    public bool IsPreparing => _phase is Phase.Preparing or Phase.Starting;
    public bool HasSource => _phase is Phase.Starting or Phase.Live;
    public bool WantsPlaying => _wantPlaying;
    public bool Ended => _phase == Phase.Live && _audio.State == PlaybackState.Ended;
    public bool Failed => _phase == Phase.Failed;

    public float Position
    {
        get
        {
            if (_phase != Phase.Live) return (float)_anchor;
            if (_audio.State == PlaybackState.Loading) return (float)_lastLivePosition;
            return (float)CanonicalFromSource(_audio.Position, _lastLivePosition);
        }
    }

    public bool Loading => _phase is Phase.Preparing or Phase.Starting
        || (_phase == Phase.Live && _audio.State == PlaybackState.Loading);

    public bool IsPlaying => _phase switch
    {
        Phase.Preparing or Phase.Starting => _wantPlaying,
        Phase.Live => _wantPlaying && _audio.State is not (PlaybackState.Ended or PlaybackState.Failed),
        _ => false,
    };

    public void Freeze(double position)
    {
        _audio.Stop();
        ResetTo(Phase.Idle, position, 0, false);
    }

    public void Begin(double startAt, bool play)
    {
        _audio.Stop();
        ResetTo(Phase.Preparing, startAt, 0, play);
    }

    public void Attach(string url, double durationHint, double sourceOffset = 0)
        => LoadSource(url, durationHint, sourceOffset, null);

    public void ReplaceSource(string url, double durationHint, double sourceOffset = 0, bool? play = null)
        => LoadSource(url, durationHint, sourceOffset, play);

    public void Play()
    {
        _wantPlaying = true;
        if (HasSource) _audio.Play();
    }

    public void Pause()
    {
        _wantPlaying = false;
        if (HasSource) _audio.Pause();
    }

    public void Seek(double seconds)
    {
        seconds = ClampCanonical(seconds);
        bool attached = HasSource;
        if (attached)
        {
            _phase = Phase.Starting;
            _seeking = true;
            _failureError = null;
        }
        else
        {
            ResetSeek();
        }

        _anchor = seconds;
        _lastLivePosition = seconds;
        _loadStartedAtMs = _nowMs();
        ResetReconcile();
        if (attached)
            _audio.Seek(SourceFromCanonical(seconds, _sourceOffset));
    }

    public void Tick()
    {
        _audio.Pump();
        switch (_phase)
        {
            case Phase.Starting:
                double clamped = ClampCanonical(_anchor);
                if (clamped < _anchor)
                {
                    _anchor = clamped;
                    _lastLivePosition = clamped;
                }
                if (_audio.State is PlaybackState.Loading or PlaybackState.Idle
                    && _nowMs() - _loadStartedAtMs >= AudioLoadTimeoutMs)
                {
                    Fail("加载超时");
                    break;
                }
                switch (_audio.State)
                {
                    case PlaybackState.Playing:
                        if (TargetReached()) BecomeLive(playing: true);
                        else ReconcilePreparing(playing: true);
                        break;
                    case PlaybackState.Paused:
                        if (TargetReached()) BecomeLive(playing: false);
                        else ReconcilePreparing(playing: false);
                        break;
                    case PlaybackState.Ended:
                        BecomeLive(playing: false);
                        _wantPlaying = false;
                        break;
                    case PlaybackState.Failed:
                        FailPreparing();
                        break;
                }
                break;
            case Phase.Live:
                if (_audio.State == PlaybackState.Failed)
                {
                    Fail(_audio.Error ?? "播放失败");
                }
                else
                {
                    double position = CurrentCanonical();
                    if (double.IsFinite(position)) _lastLivePosition = position;
                }
                break;
        }
    }

    private void LoadSource(string url, double durationHint, double sourceOffset, bool? play)
    {
        double position = _phase == Phase.Live ? CurrentCanonical() : _anchor;
        bool wantPlay = play ?? (_phase == Phase.Live ? IsPlaying : _wantPlaying);
        ResetTo(Phase.Starting, position, sourceOffset, wantPlay);
        _audio.Load(url, durationHint, SourceFromCanonical(_anchor, _sourceOffset), wantPlay);
    }

    private void ResetTo(Phase phase, double position, double sourceOffset, bool wantPlaying)
    {
        _phase = phase;
        _anchor = Math.Max(0, position);
        _sourceOffset = sourceOffset;
        _wantPlaying = wantPlaying;
        _lastLivePosition = _anchor;
        _loadStartedAtMs = _nowMs();
        _failureError = null;
        ResetSeek();
        ResetReconcile();
    }

    private bool TargetReached()
    {
        double target = SourceFromCanonical(_anchor, _sourceOffset);
        double actual = _audio.Position;
        if (!double.IsFinite(actual)) return false;
        if (!_seeking) return actual + PositionEpsilon >= target;
        return Math.Abs(actual - target) <= SeekSettleTolerance;
    }

    private void ReconcilePreparing(bool playing)
    {
        double target = SourceFromCanonical(_anchor, _sourceOffset);
        if (!playing)
        {
            if (_reconcileAttempts == 0)
            {
                RequestReconcileSeek(target);
                return;
            }
            if (++_mismatchTicks >= ReconcileRetryTicks) FailPreparing();
            return;
        }

        if (_mismatchTicks < PlaybackGraceTicks)
        {
            _mismatchTicks++;
            return;
        }
        if (_reconcileAttempts == 0)
        {
            RequestReconcileSeek(target);
            return;
        }
        if (++_mismatchTicks >= ReconcileRetryTicks) FailPreparing();
    }

    private void RequestReconcileSeek(double target)
    {
        _reconcileAttempts++;
        _mismatchTicks = 0;
        _audio.Seek(target);
    }

    private void FailPreparing() => Fail(_audio.Error ?? "无法定位到目标播放进度");

    private void Fail(string message)
    {
        double position = _phase == Phase.Live ? _lastLivePosition : _anchor;
        ResetTo(Phase.Failed, position, 0, _wantPlaying);
        _failureError = message;
    }

    private void BecomeLive(bool playing)
    {
        _phase = Phase.Live;
        _wantPlaying = playing;
        double position = CanonicalFromSource(_audio.Position, _anchor);
        if (double.IsFinite(position) && position >= 0) _anchor = position;
        _lastLivePosition = _anchor;
        ResetSeek();
        ResetReconcile();
    }

    private double CurrentCanonical()
    {
        if (_phase == Phase.Live && _audio.State == PlaybackState.Loading)
            return _lastLivePosition;
        double source = _audio.Position;
        return double.IsFinite(source)
            ? CanonicalFromSource(source, _lastLivePosition)
            : _lastLivePosition;
    }

    private double ClampCanonical(double position)
    {
        if (double.IsNaN(position) || position < 0) position = 0;
        if (!HasSource) return position;
        double duration = _audio.Duration;
        if (!double.IsFinite(duration) || duration <= 0) return position;
        double max = duration + _sourceOffset;
        if (max < 0) max = 0;
        return position > max ? max : position;
    }

    private static double SourceFromCanonical(double canonical, double sourceOffset)
    {
        double source = canonical - sourceOffset;
        return source > 0 ? source : 0;
    }

    private double CanonicalFromSource(double sourceTime, double fallback)
    {
        if (!double.IsFinite(sourceTime)) return fallback;
        double canonical = sourceTime + _sourceOffset;
        return canonical >= 0 ? canonical : 0;
    }

    private void ResetSeek()
    {
        _seeking = false;
    }

    private void ResetReconcile()
    {
        _mismatchTicks = 0;
        _reconcileAttempts = 0;
    }
}
