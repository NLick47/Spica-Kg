using System;

namespace SpicaKg.Playback;

// Windows 原生播放器：Media Foundation Media Engine 负责网络流加载、解码与音频输出。
// 这里只维护 IAudioPlayer 的播放/定位状态机，与 MacAudioPlayer 的行为约定保持一致；
// 平台互操作细节隔离在 MediaFoundationInterop 中。
// 与 PlaybackClock/AppStore 一样是 UI 线程对象，不跨线程并发调用。
public sealed unsafe class WindowsAudioPlayer : IAudioPlayer
{
    private nint _engine;
    private nint _notify;
    private bool _runtimeHeld;
    private string _url = "";
    private float _volume = 0.72f;

    private bool _wantPlaying;
    private bool _started;
    private bool _positioned;
    private bool _seeking;
    private double _desired;
    private double _seekingTarget;
    private double _positionFloor;
    private double _position;

    public PlaybackState State { get; private set; } = PlaybackState.Idle;
    public string? Error { get; private set; }
    public double Position => _position;
    public double Duration { get; private set; }

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 1f);
            if (_engine != 0) MediaFoundationInterop.Vtbl(_engine)->SetVolume(_engine, _volume);
        }
    }

    public void Load(string url, double durationHint, double startAt, bool autoPlay)
    {
        ReleaseAudio();
        Error = null;
        Duration = durationHint;
        _wantPlaying = autoPlay;
        _started = false;
        _positioned = false;
        _seeking = false;
        _desired = ClampPosition(startAt);
        _seekingTarget = _desired;
        _positionFloor = _desired;
        _position = _desired;
        _url = url;
        State = PlaybackState.Loading;
        if (url.Length == 0)
        {
            Fail("没有播放地址");
            return;
        }

        try
        {
            if (!_runtimeHeld)
            {
                MediaFoundationInterop.AcquireRuntime();
                _runtimeHeld = true;
            }
            if (_notify == 0) _notify = MediaFoundationInterop.CreateNotify();
            _engine = MediaFoundationInterop.CreateEngine(_notify);
            var api = MediaFoundationInterop.Vtbl(_engine);
            api->SetVolume(_engine, _volume);
            int hr = MediaFoundationInterop.SetSource(_engine, url);
            if (hr < 0)
            {
                Fail($"无法打开播放地址 (0x{hr:X8})");
                return;
            }
            hr = api->Load(_engine);
            if (hr < 0) Fail($"无法加载音频 (0x{hr:X8})");
        }
        catch (Exception ex)
        {
            Fail(ex.Message);
        }
    }

    public void Play()
    {
        _wantPlaying = true;
        if (_engine == 0) return;
        if (State == PlaybackState.Ended)
        {
            Load(_url, Duration, 0, true);
            return;
        }
        if (!_positioned || _seeking) return;
        if (State == PlaybackState.Paused) State = PlaybackState.Loading;
        MediaFoundationInterop.Vtbl(_engine)->Play(_engine);
        _started = true;
    }

    public void Pause()
    {
        _wantPlaying = false;
        if (_engine == 0) return;
        if (_seeking || !_positioned) return;
        if (_started) MediaFoundationInterop.Vtbl(_engine)->Pause(_engine);
        if (State == PlaybackState.Playing) State = PlaybackState.Paused;
    }

    public void Seek(double seconds)
    {
        double target = ClampPosition(seconds);
        _desired = target;
        _position = target;
        if (_engine == 0) return;
        if (_seeking || !_positioned) return;
        BeginSeek(target);
    }

    public void Stop()
    {
        ReleaseAudio();
        State = PlaybackState.Idle;
        Error = null;
        _position = 0;
        _positionFloor = 0;
        _desired = 0;
        _seekingTarget = 0;
        _wantPlaying = false;
        _started = false;
        _positioned = false;
        _seeking = false;
        _url = "";
    }

    public void Pump()
    {
        if (_engine == 0) return;
        var api = MediaFoundationInterop.Vtbl(_engine);

        if (MediaFoundationInterop.TryGetError(_engine, out ushort errorCode, out _))
        {
            Fail(DescribeError(errorCode));
            return;
        }

        ushort ready = api->GetReadyState(_engine);
        if (!_positioned)
        {
            if (_seeking)
            {
                State = PlaybackState.Loading;
                _position = _desired;
                if (api->IsSeeking(_engine) != 0) return;

                _seeking = false;
                if (Math.Abs(_desired - _seekingTarget) > 0.0005)
                {
                    BeginSeek(_desired);
                    return;
                }

                UpdateDuration(api);
                double target = _seekingTarget;
                if (Duration > 0 && target > Duration) target = Duration;
                _positioned = true;
                _positionFloor = target;
                _position = target;
                if (_wantPlaying)
                {
                    api->Play(_engine);
                    _started = true;
                    State = PlaybackState.Loading;
                }
                else
                {
                    State = PlaybackState.Paused;
                }
                return;
            }

            if (ready < 1)
            {
                State = PlaybackState.Loading;
                _position = _desired;
                return;
            }

            if (_desired > 0.0005)
            {
                BeginSeek(_desired);
                return;
            }

            _positioned = true;
            _position = 0;
            _positionFloor = 0;
        }

        UpdateDuration(api);
        double current = api->GetCurrentTime(_engine);
        if (double.IsNaN(current) || current < 0) current = 0;

        if (_wantPlaying && !_started)
        {
            api->Play(_engine);
            _started = true;
            State = PlaybackState.Loading;
            _position = Math.Max(current, _positionFloor);
            return;
        }

        if (api->IsEnded(_engine) != 0)
        {
            _position = current;
            State = PlaybackState.Ended;
            return;
        }
        if (!_wantPlaying)
        {
            _position = current;
            State = PlaybackState.Paused;
            return;
        }
        if (api->IsPaused(_engine) == 0 && ready >= 2)
        {
            _position = current;
            State = PlaybackState.Playing;
            return;
        }
        if (api->IsPaused(_engine) != 0 && Duration > 0 && current >= Duration - 0.35)
        {
            _position = current;
            State = PlaybackState.Ended;
            return;
        }
        _position = Math.Max(current, _positionFloor);
        State = PlaybackState.Loading;
    }

    public void Dispose()
    {
        Stop();
        if (_notify != 0)
        {
            MediaFoundationInterop.DestroyNotify(_notify);
            _notify = 0;
        }
        if (_runtimeHeld)
        {
            MediaFoundationInterop.ReleaseRuntime();
            _runtimeHeld = false;
        }
    }

    private void BeginSeek(double target)
    {
        _seeking = true;
        _seekingTarget = target;
        _position = target;
        _positioned = false;
        var api = MediaFoundationInterop.Vtbl(_engine);
        if (_started && _wantPlaying) api->Pause(_engine);
        _started = false;
        State = PlaybackState.Loading;
        int hr = api->SetCurrentTime(_engine, target);
        if (hr < 0) Fail("定位失败");
    }

    private void UpdateDuration(IMFMediaEngineVtbl* api)
    {
        double duration = api->GetDuration(_engine);
        if (duration > 0 && !double.IsNaN(duration) && !double.IsInfinity(duration)) Duration = duration;
    }

    private double ClampPosition(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
        double limit = Duration > 0 ? Duration : 0;
        if (double.IsPositiveInfinity(seconds)) seconds = limit;
        else if (limit > 0) seconds = Math.Min(seconds, limit);
        return seconds;
    }

    private void Fail(string message)
    {
        ReleaseAudio();
        State = PlaybackState.Failed;
        Error = message;
        _wantPlaying = false;
        _started = false;
        _seeking = false;
    }

    private void ReleaseAudio()
    {
        if (_engine != 0)
        {
            MediaFoundationInterop.DestroyEngine(_engine);
            _engine = 0;
        }
    }

    private static string DescribeError(ushort code) => code switch
    {
        1 => "播放被中止",
        2 => "网络错误",
        3 => "解码失败",
        4 => "不支持的音频格式",
        5 => "受保护的音频无法播放",
        _ => "播放失败",
    };
}
