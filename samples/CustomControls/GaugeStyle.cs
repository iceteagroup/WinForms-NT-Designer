using System.Drawing;

namespace CustomControls;

/// <summary>The gauge's colors. The project system test edits FillColor and rebuilds to prove the reload.</summary>
public static class GaugeStyle
{
    public static Color TrackColor => Color.FromArgb(0x30, 0x30, 0x30);

    public static Color FillColor => Color.FromArgb(0x00, 0x7A, 0xCC);
}
