using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpicaKg.Playback;





public sealed unsafe class MacAudioPlayer : IAudioPlayer
{
    private IntPtr _player;
    private IntPtr _item;
    private string _url = "";
    private float _volume = 0.72f;

    private bool _wantPlaying;
    private bool _started;          
    private bool _positioned;       
    private bool _seeking;          
    private int _seekGen;           
    private int _seekDoneGen;
    private bool _seekDoneFinished;
    private double _desired;        
    private double _seekingTarget;  
    private double _positionFloor;  
    private double _position;       

    private IntPtr _block;
    private readonly GCHandle _selfHandle;

    private static readonly IntPtr SeekInvoke =
        (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte, void>)&OnSeekInvoke;

    public MacAudioPlayer()
    {
        _selfHandle = GCHandle.Alloc(this);
        _block = ObjCBlock.Allocate();
    }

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
            if (_player != IntPtr.Zero) ObjC.SendFloat(_player, ObjC.SetVolume, _volume);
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
        _seekGen++;
        _seekDoneGen = 0;
        _seekDoneFinished = false;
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

        
        IntPtr pool = ObjC.Send(ObjC.NsAutoreleasePool, ObjC.New);
        try
        {
            IntPtr nsUrl = ObjC.Send(ObjC.NsUrl, ObjC.UrlWithString, ObjC.NsStringFrom(url));
            if (nsUrl == IntPtr.Zero)
            {
                Fail("播放地址无效");
                return;
            }
            IntPtr asset = ObjC.Send(ObjC.AvUrlAsset, ObjC.AssetWithUrl, nsUrl, ObjC.PreciseTimingOptions());
            IntPtr item = ObjC.Send(ObjC.AvPlayerItem, ObjC.PlayerItemWithAsset, asset);
            IntPtr player = ObjC.Send(ObjC.AvPlayer, ObjC.PlayerWithItem, item);
            if (item == IntPtr.Zero || player == IntPtr.Zero)
            {
                Fail("无法创建播放器");
                return;
            }

            ObjC.Send(item, ObjC.Retain);
            ObjC.Send(player, ObjC.Retain);
            _item = item;
            _player = player;
            ObjC.SendFloat(player, ObjC.SetVolume, _volume);
        }
        finally
        {
            ObjC.Send(pool, ObjC.Drain);
        }
    }

    public void Play()
    {
        _wantPlaying = true;
        if (_player == IntPtr.Zero) return;
        if (State == PlaybackState.Ended)
        {
            
            Load(_url, Duration, 0, true);
            return;
        }
        
        if (!_positioned || _seeking) return;
        if (ObjC.SendIntegerResult(_item, ObjC.Status) != 1) return;
        if (State == PlaybackState.Paused) State = PlaybackState.Loading;
        ObjC.Send(_player, ObjC.Play);
        _started = true;
    }

    public void Pause()
    {
        _wantPlaying = false;
        if (_player == IntPtr.Zero) return;
        if (_seeking || !_positioned) return;
        if (ObjC.SendIntegerResult(_item, ObjC.Status) != 1) return;
        if (_started) ObjC.Send(_player, ObjC.Pause);
        if (State == PlaybackState.Playing) State = PlaybackState.Paused;
    }

    public void Seek(double seconds)
    {
        double target = ClampPosition(seconds);
        _desired = target;
        _position = target;
        if (_player == IntPtr.Zero) return;
        
        if (_seeking) return;
        if (!_positioned || ObjC.SendIntegerResult(_item, ObjC.Status) != 1)
        {
            
            return;
        }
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
        _seekGen++;
        _seekDoneGen = 0;
        _seekDoneFinished = false;
        _url = "";
    }

    public void Pump()
    {
        if (_player == IntPtr.Zero) return;
        using var pool = AutoreleasePoolScope.Enter();
        ObjC.Pump(0.004);

        
        long status = ObjC.SendIntegerResult(_item, ObjC.Status);
        if (status == 2)
        {
            Fail(DescribeError());
            return;
        }
        if (status != 1) return;

        if (Volatile.Read(ref _seekDoneGen) != 0) ProcessSeekCompletion();
        if (State == PlaybackState.Failed) return;

        if (!_positioned)
        {
            if (_seeking)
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

        if (_seeking)
        {
            State = PlaybackState.Loading;
            _position = _desired;
            return;
        }

        double duration = ObjC.Seconds(ObjC.SendTimeResult(_item, ObjC.Duration));
        if (duration > 0) Duration = duration;
        double current = ObjC.Seconds(ObjC.SendTimeResult(_player, ObjC.CurrentTime));

        if (_wantPlaying && !_started)
        {
            ObjC.Send(_player, ObjC.Play);
            _started = true;
            State = PlaybackState.Loading;
            _position = Math.Max(current, _positionFloor);
            return;
        }

        if (!_wantPlaying)
        {
            _position = current;
            State = PlaybackState.Paused;
            return;
        }

        long control = ObjC.SendIntegerResult(_player, ObjC.TimeControlStatus);
        if (control == 2)
        {
            _position = current;
            State = PlaybackState.Playing;
            return;
        }
        _position = Math.Max(current, _positionFloor);

        if (control == 0 && ObjC.SendFloatResult(_player, ObjC.Rate) == 0f
            && Duration > 0 && _position >= Duration - 0.35)
        {
            State = PlaybackState.Ended;
            return;
        }
        State = PlaybackState.Loading;
    }

    public void Dispose()
    {
        Stop();
        if (_block != IntPtr.Zero)
        {
            ObjCBlock.Free(_block);
            _block = IntPtr.Zero;
        }
    }

    private void BeginSeek(double target)
    {
        _seeking = true;
        _seekingTarget = target;
        _position = target;
        _positioned = false;
        _seekGen++;
        _seekDoneGen = 0;
        _seekDoneFinished = false;
        
        if (_started && _wantPlaying) ObjC.Send(_player, ObjC.Pause);
        State = PlaybackState.Loading;
        ObjCBlock.Prepare(_block, SeekInvoke, GCHandle.ToIntPtr(_selfHandle), _seekGen);
        ObjC.SeekExact(_player, target, _block);
    }

    private void ProcessSeekCompletion()
    {
        int gen = Interlocked.Exchange(ref _seekDoneGen, 0);
        bool finished = Volatile.Read(ref _seekDoneFinished);
        if (!_seeking || gen != _seekGen)
        {
            return;
        }
        _seeking = false;
        if (!finished)
        {
            Fail("定位失败");
            return;
        }
        if (Math.Abs(_desired - _seekingTarget) > 0.0005)
        {
            
            BeginSeek(_desired);
            return;
        }
        double target = _seekingTarget;
        if (Duration > 0 && target > Duration) target = Duration;
        _positioned = true;
        _positionFloor = target;
        _position = target;
        if (_wantPlaying)
        {
            ObjC.Send(_player, ObjC.Play);
            _started = true;
            State = PlaybackState.Loading;
        }
        else
        {
            State = PlaybackState.Paused;
        }
    }

    private double ClampPosition(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
        double limit = Duration > 0 ? Duration : 0;
        if (limit > 0) seconds = Math.Min(seconds, limit);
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
        _seekGen++;
        _seekDoneGen = 0;
        _seekDoneFinished = false;
    }

    private void ReleaseAudio()
    {
        if (_player != IntPtr.Zero)
        {
            ObjC.Send(_player, ObjC.Pause);
            ObjC.Send(_player, ObjC.Release);
            _player = IntPtr.Zero;
        }
        if (_item != IntPtr.Zero)
        {
            ObjC.Send(_item, ObjC.Release);
            _item = IntPtr.Zero;
        }
    }

    private string DescribeError()
    {
        IntPtr error = ObjC.Send(_item, ObjC.Error);
        if (error == IntPtr.Zero) return "播放失败";
        string description = ObjC.StringFrom(ObjC.Send(error, ObjC.LocalizedDescription));
        string reason = ObjC.StringFrom(ObjC.Send(error, ObjC.LocalizedFailureReason));
        if (description.Length == 0) return reason.Length > 0 ? reason : "播放失败";
        return reason.Length > 0 && reason != description ? $"{description}（{reason}）" : description;
    }

    private void OnSeekDone(int token, bool finished)
    {
        if (token != Volatile.Read(ref _seekGen)) return;
        Volatile.Write(ref _seekDoneFinished, finished);
        Interlocked.Exchange(ref _seekDoneGen, token);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSeekInvoke(IntPtr block, byte finished)
    {
        if (GCHandle.FromIntPtr(ObjCBlock.Owner(block)).Target is not MacAudioPlayer player) return;
        player.OnSeekDone(ObjCBlock.Token(block), finished != 0);
    }
}
