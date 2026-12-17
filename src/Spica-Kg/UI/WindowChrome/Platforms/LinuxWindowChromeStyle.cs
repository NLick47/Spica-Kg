using System.Collections.Generic;
using Spica.Runtime;

namespace SpicaKg.UI.WindowChrome;

internal sealed class LinuxWindowChromeStyle : WindowChromeStyle
{
    private static readonly CaptionButtonKind[] Buttons =
    [
        CaptionButtonKind.Minimize,
        CaptionButtonKind.Maximize,
        CaptionButtonKind.Close,
    ];

    public override bool DrawsAppFrame => true;

    public override IReadOnlyList<CaptionButtonKind> CaptionButtons => Buttons;
}
