using System;
using System.Diagnostics;

namespace SpicaKg.Playback;


public sealed class VirtualAudioPlayer : IAudioPlayer
{
    private const double ReadyDelay = 0.35;
    private long _lastStamp;
    private double _readyIn;
    private bool _wantPlaying;

    private readonly Func<double>? _clock;
    private double _lastClock;

    public VirtualAudioPlayer(Func<double>? clock = null) => _clock = clock;

    public PlaybackState State { get; private set; } = PlaybackState.Idle;
    public string? Error => null;
    public double Position { get; private set; }
    public double Duration { get; private set; }
    public float Volume { get; set; } = 0.72f;

    public void Load(string url, double durationHint, double startAt, bool autoPlay)
    {
        Duration = durationHint;
        Position = Clamp(startAt);
        State = PlaybackState.Loading;
        _wantPlaying = autoPlay;
        _readyIn = ReadyDelay;
        ResetClock();
    }

    public void Play()
    {
        _wantPlaying = true;
        switch (State)
        {
            case PlaybackState.Paused: State = PlaybackState.Playing; break;
            case PlaybackState.Ended: Position = 0; State = PlaybackState.Playing; break;
        }
        ResetClock();
    }

    public void Pause()
    {
        _wantPlaying = false;
        if (State == PlaybackState.Playing) State = PlaybackState.Paused;
    }

    public void Seek(double seconds)
    {
        Position = Clamp(seconds);
        if (State == PlaybackState.Ended)
            State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
        ResetClock();
    }

    public void Stop()
    {
        State = PlaybackState.Idle;
        Position = 0;
        _wantPlaying = false;
    }

    public void Pump()
    {
        double dt;
        if (_clock is null)
        {
            long now = Stopwatch.GetTimestamp();
            dt = (now - _lastStamp) / (double)Stopwatch.Frequency;
            _lastStamp = now;
        }
        else
        {
            double now = _clock();
            dt = now - _lastClock;
            _lastClock = now;
        }
        if (dt < 0 || dt > 1) dt = 0;

        if (State == PlaybackState.Loading)
        {
            _readyIn -= dt;
            if (_readyIn <= 0) State = _wantPlaying ? PlaybackState.Playing : PlaybackState.Paused;
            return;
        }
        if (State != PlaybackState.Playing) return;

        Position = Clamp(Position + dt);
        if (Duration > 0 && Position >= Duration)
        {
            Position = Duration;
            State = PlaybackState.Ended;
        }
    }

    public void Dispose() => Stop();

    private double Clamp(double seconds)
    {
        if (Duration > 0) seconds = Math.Min(seconds, Duration);
        return Math.Max(0, seconds);
    }

    private void ResetClock()
    {
        _lastStamp = Stopwatch.GetTimestamp();
        _lastClock = _clock?.Invoke() ?? 0;
    }
}
