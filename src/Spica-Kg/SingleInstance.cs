using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Threading;

namespace SpicaKg;

internal sealed class SingleInstance : IDisposable
{
    private const string MutexPrefix = "Spica-Kg.SingleInstance.";
    private const string PipePrefix = "Spica-Kg.Activate.";
    private const int PipeConnectTimeoutMs = 1500;

    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _listener;
    private readonly string _pipeName;
    private bool _disposed;

    private SingleInstance(Mutex mutex, string pipeName, Action activate)
    {
        _mutex = mutex;
        _pipeName = pipeName;
        _listener = new Thread(() => Listen(activate))
        {
            IsBackground = true,
            Name = "Spica-Kg single instance",
        };
        _listener.Start();
    }

    public static SingleInstance? TryAcquire(Action activate, out bool alreadyRunning)
    {
        alreadyRunning = false;
        string suffix = InstanceSuffix();
        Mutex? mutex = null;
        bool acquired = false;
        try
        {
            mutex = new Mutex(false, MutexPrefix + suffix);
            try
            {
                acquired = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (!acquired)
            {
                mutex.Dispose();
                mutex = null;
                alreadyRunning = true;
                NotifyExisting(PipePrefix + suffix);
                return null;
            }

            return new SingleInstance(mutex, PipePrefix + suffix, activate);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[single-instance] " + ex.Message);
            if (acquired && mutex is not null)
            {
                try { mutex.ReleaseMutex(); }
                catch (ApplicationException) { }
            }
            mutex?.Dispose();
            return null;
        }
    }

    private static string InstanceSuffix()
    {
        ulong hash = 14695981039346656037UL;
        AddText(ref hash, Environment.UserName);
        if (OperatingSystem.IsWindows())
        {
            try { AddInt(ref hash, Process.GetCurrentProcess().SessionId); }
            catch { }
        }
        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    private static void AddText(ref ulong hash, string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            hash ^= text[i];
            hash *= 1099511628211UL;
        }
    }

    private static void AddInt(ref ulong hash, int value)
    {
        hash ^= (uint)value;
        hash *= 1099511628211UL;
    }

    private static void NotifyExisting(string pipeName)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out);
            client.Connect(PipeConnectTimeoutMs);
            client.WriteByte(1);
            client.Flush();
        }
        catch (TimeoutException)
        {
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[single-instance] notify failed: " + ex.Message);
        }
    }

    private void Listen(Action activate)
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                using var server = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                try
                {
                    server.WaitForConnectionAsync(_cts.Token).GetAwaiter().GetResult();
                    if (server.ReadByte() >= 0) activate();
                    server.Disconnect();
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (IOException) when (_cts.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("[single-instance] " + ex.Message);
                    Thread.Sleep(200);
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[single-instance] listener stopped: " + ex.Message);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        if (_listener.Join(500)) _cts.Dispose();
        try { _mutex.ReleaseMutex(); }
        catch (ApplicationException) { }
        _mutex.Dispose();
    }
}
