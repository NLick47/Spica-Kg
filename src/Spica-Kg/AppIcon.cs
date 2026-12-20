using System;
using System.IO;
using SpicaKg.Playback;

namespace SpicaKg;

internal static class AppIcon
{
    private const string MacResourceName = "SpicaKg.Assets.Icons.app-512.png";

    public static void Apply()
    {
        if (!OperatingSystem.IsMacOS()) return;
        try
        {
            using Stream? stream = typeof(AppIcon).Assembly.GetManifestResourceStream(MacResourceName);
            if (stream is null) return;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            MacAppIcon.SetIcon(memory.ToArray());
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[app-icon] " + ex.Message);
        }
    }
}
