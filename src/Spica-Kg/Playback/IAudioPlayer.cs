using System;

namespace SpicaKg.Playback;

public enum PlaybackState { Idle, Loading, Playing, Paused, Ended, Failed }










public interface IAudioPlayer : IDisposable
{
    PlaybackState State { get; }

    
    string? Error { get; }

    
    double Position { get; }

    
    double Duration { get; }

    float Volume { get; set; }

    
    
    void Load(string url, double durationHint, double startAt, bool autoPlay);
    void Play();
    void Pause();
    
    void Seek(double seconds);
    void Stop();

    
    void Pump();
}
