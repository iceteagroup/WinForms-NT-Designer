// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Globalization;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>The design-area color behind the form, per client theme (frames are composited over it).</summary>
public static class SurfaceTheme
{
    public static Color Background(ThemeKind theme) => theme switch
    {
        ThemeKind.Dark => Color.FromArgb(0x25, 0x25, 0x26),
        ThemeKind.HighContrast => Color.FromArgb(0x00, 0x00, 0x00),
        _ => Color.FromArgb(0xF0, 0xF0, 0xF0),
    };

    public static string BackgroundHex(ThemeKind theme)
    {
        Color c = Background(theme);
        return string.Create(CultureInfo.InvariantCulture, $"#{c.R:x2}{c.G:x2}{c.B:x2}");
    }
}
