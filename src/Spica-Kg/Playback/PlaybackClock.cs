using System;

namespace SpicaKg.Playback;










public sealed class PlaybackClock
{
    private enum Phase { Idle, Restored, Preparing, Live, Failed }

    private readonly IAudioPlayer _audio;
    private Phase _phase = Phase.Idle;
    private double _anchor;
    private double _positionFloor;
    private bool _wantPlaying;
    private bool _attached;

    public PlaybackClock(IAudioPlayer audio) => _audio = audio;

    public string? Error => _audio.Error;

    public bool IsLive => _phase == Phase.Live;
    public bool IsPreparing => _phase == Phase.Preparing;
    public bool Ended => _phase == Phase.Live && _audio.State == PlaybackState.Ended;
    public bool Failed => _phase == Phase.Failed;

    
    public float Position
    {
        get
        {
            if (_phase != Phase.Live) return (float)_anchor;
            double position = _audio.Position;
            if (!double.IsFinite(position) || position < _positionFloor) position = _positionFloor;
            else _positionFloor = position;
            return (float)position;
        }
    }

    public bool Loading => _phase == Phase.Preparing
        || (_phase == Phase.Live && _audio.State == PlaybackState.Loading);

    public bool IsPlaying => _phase switch
    {
        Phase.Preparing => _wantPlaying,
        Phase.Live => _wantPlaying && _audio.State != PlaybackState.Ended,
        _ => false,
    };

    
    public void Hold(double position)
    {
        _audio.Stop();
        _phase = Phase.Restored;
        _anchor = Math.Max(0, position);
        _positionFloor = _anchor;
        _wantPlaying = false;
        _attached = false;
    }

    public void Reset()
    {
        _phase = Phase.Idle;
        _anchor = 0;
        _positionFloor = 0;
        _wantPlaying = false;
        _attached = false;
    }

    public void Restore(double position)
    {
        _phase = Phase.Restored;
        _anchor = Math.Max(0, position);
        _positionFloor = _anchor;
        _wantPlaying = false;
        _attached = false;
    }

    
    public void Begin(double startAt, bool play)
    {
        _audio.Stop();
        _phase = Phase.Preparing;
        _anchor = Math.Max(0, startAt);
        _positionFloor = _anchor;
        _wantPlaying = play;
        _attached = false;
    }

    
    public void Attach(string url, double durationHint)
    {
        _attached = true;
        _positionFloor = _anchor;
        _audio.Load(url, durationHint, _anchor, _wantPlaying);
    }

    public void ReplaceSource(string url, double durationHint)
    {
        double position = Position;
        bool play = IsPlaying;
        _phase = Phase.Preparing;
        _anchor = position;
        _positionFloor = position;
        _wantPlaying = play;
        _attached = true;
        _audio.Load(url, durationHint, position, play);
    }

    
    public void CancelPrepare()
    {
        _audio.Stop();
        _phase = Phase.Restored;
        _positionFloor = _anchor;
        _wantPlaying = false;
        _attached = false;
    }

    public void Play()
    {
        _wantPlaying = true;
        if (_attached) _audio.Play();
    }

    public void Pause()
    {
        _wantPlaying = false;
        if (_attached) _audio.Pause();
    }

    
    public void Seek(double seconds)
    {
        seconds = Math.Max(0, seconds);
        _anchor = seconds;
        _positionFloor = seconds;
        if (_phase == Phase.Live)
        {
            _audio.Seek(seconds);
            return;
        }
        if (_phase == Phase.Preparing && _attached) _audio.Seek(seconds);
    }

    public void Tick()
    {
        _audio.Pump();
        switch (_phase)
        {
            case Phase.Preparing:
                switch (_audio.State)
                {
                    case PlaybackState.Playing:
                        _phase = Phase.Live;
                        _wantPlaying = true;
                        break;
                    case PlaybackState.Paused:
                        _phase = Phase.Live;
                        _wantPlaying = false;
                        break;
                    case PlaybackState.Ended:
                        _phase = Phase.Live;
                        _wantPlaying = false;
                        break;
                    case PlaybackState.Failed:
                        _anchor = _positionFloor;
                        _phase = Phase.Failed;
                        break;
                }
                break;
            case Phase.Live:
                if (_audio.State == PlaybackState.Failed)
                {
                    _anchor = Position;
                    _phase = Phase.Failed;
                }
                break;
        }
    }
}
