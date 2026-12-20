using System.Collections.Generic;
using Spica.Runtime;

namespace SpicaKg.UI.WindowChrome;

internal sealed class WindowsWindowChromeStyle : WindowChromeStyle
{
    public const float WindowRadius = 14f;

    private static readonly CaptionButtonKind[] Buttons =
    [
        CaptionButtonKind.Minimize,
        CaptionButtonKind.Maximize,
        CaptionButtonKind.Close,
    ];

    public override bool DrawsAppFrame => true;

    public override float CornerRadius => WindowRadius;

    public override bool TransparentWindow => true;

    public override IReadOnlyList<CaptionButtonKind> CaptionButtons => Buttons;
}
