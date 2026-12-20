using System;
using System.Collections.Generic;
using Spica.Runtime;

namespace SpicaKg.UI.WindowChrome;

internal abstract class WindowChromeStyle
{
    public static WindowChromeStyle Current { get; } = CreateCurrent();

    private static WindowChromeStyle CreateCurrent()
    {
        if (OperatingSystem.IsWindows()) return new WindowsWindowChromeStyle();
        if (OperatingSystem.IsMacOS()) return new MacWindowChromeStyle();
        return new LinuxWindowChromeStyle();
    }

    public abstract bool DrawsAppFrame { get; }

    public virtual float CornerRadius => 0f;

    public virtual bool TransparentWindow => false;

    public virtual IReadOnlyList<CaptionButtonKind> CaptionButtons => Array.Empty<CaptionButtonKind>();
}
