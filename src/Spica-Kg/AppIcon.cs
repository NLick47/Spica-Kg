using System;
using System.IO;
using Spica.Hosting;

namespace SpicaKg;

internal static class AppIcon
{
    private const string MacResourceName = "SpicaKg.Assets.Icons.app-512.png";

    public static void Apply(HostServices services)
    {
        if (services.Platform is null) return;
        try
        {
            using Stream? stream = typeof(AppIcon).Assembly.GetManifestResourceStream(MacResourceName);
            if (stream is null) return;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            services.Platform.SetApplicationIcon(memory.ToArray());
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[app-icon] " + ex.Message);
        }
    }
}
