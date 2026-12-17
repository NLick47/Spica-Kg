using System;
using System.IO;
using Spica.Hosting;

namespace SpicaKg;

internal static class Program
{
    private static readonly HostOptions Options = new()
    {
        MinWindowWidth = 800,
        MinWindowHeight = 560,
    };

    private static void Main(string[] args)
    {
        try
        {
            
            int record = Array.IndexOf(args, "--record-snapshot");
            if (record >= 0)
            {
                string dir = record + 1 < args.Length ? args[record + 1] : Path.Combine("src", "Spica-Kg", "Data");
                SpicaKg.Backend.Fixture.SnapshotRecorder.RecordAsync(dir).GetAwaiter().GetResult();
                return;
            }

            var app = new SpicaKgApp();

#if DEBUG
            if (Spica.Recording.InputRecorder.TryCreate() is { } recorder)
            {
                AppHost.Run(app, Options, sink: recorder);
                return;
            }
#endif

            AppHost.Run(app, Options);
        }
        catch (Exception ex)
        {
            
            Console.Error.WriteLine("[fatal] " + ex);
            Environment.ExitCode = 1;
        }
    }
}
