// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;

namespace WinFormsNT.Design.Designers;

/// <summary>Where controls draw their first line of text: the baselines of their snaplines.</summary>
internal static class TextLayout
{
    /// <summary>The baseline snapline at <paramref name="textTop"/> plus the font's ascent; it wins over edges within reach.</summary>
    public static SnapLine Baseline(Control control, int textTop) => new(SnapLineType.Baseline, textTop + Ascent(control.Font)) { Priority = SnapLinePriority.High };

    /// <summary>The text's top for a text vertically centered in the control.</summary>
    public static int Centered(Control control) => (control.Height - control.Font.Height) / 2;

    public static int BorderTop(BorderStyle style) => style switch
    {
        BorderStyle.Fixed3D => 2,
        BorderStyle.FixedSingle => 1,
        _ => 0,
    };

    /// <summary>The text's top in a box of <paramref name="height"/>, by the vertical part of the alignment.</summary>
    public static int Aligned(ContentAlignment alignment, int height, int textHeight) => alignment switch
    {
        ContentAlignment.TopLeft or ContentAlignment.TopCenter or ContentAlignment.TopRight => 0,
        ContentAlignment.BottomLeft or ContentAlignment.BottomCenter or ContentAlignment.BottomRight => height - textHeight,
        _ => (height - textHeight) / 2,
    };

    /// <summary>The font's ascent in pixels: its line height scaled by the family's ascent over its line spacing.</summary>
    private static int Ascent(Font font)
    {
        FontFamily family = font.FontFamily;
        int spacing = family.GetLineSpacing(font.Style);
        return spacing == 0 ? font.Height : (int)Math.Round(font.Height * (double)family.GetCellAscent(font.Style) / spacing);
    }
}
