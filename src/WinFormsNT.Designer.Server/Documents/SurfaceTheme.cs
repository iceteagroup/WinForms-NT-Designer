// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The design-area color behind the form, per client theme (frames are composited over it), and the theme of the
///  designer's own editors (drop-downs and dialogs).
/// </summary>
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

    /// <summary>
    ///  The winforms-nt theme the designer's editors are drawn in: the light or the dark theme, as the IDE is. The form
    ///  theme of the toolbar (<see cref="Application.SetTheme(string?)"/>) is the designed forms' alone.
    /// </summary>
    public static string EditorThemeName(ThemeKind theme) => theme == ThemeKind.Dark ? "windows11-dark" : "windows11-light";

    /// <summary>
    ///  Draws an editor (its frame or dialog, the controls in it, its popups and the dialogs it shows) in the client's
    ///  theme, whatever theme the designed forms have. A winforms-nt without themes of parts of the user interface
    ///  (before 1.0.0-preview.11) draws it in the forms' theme, as before. UI thread.
    /// </summary>
    public static void ApplyToEditor(Form editor, ThemeKind theme)
    {
        try
        {
            SetPartTheme(editor, EditorThemeName(theme));
        }
        catch (MissingMethodException)
        {
            // The project's winforms-nt has no Application.SetTheme(Control, string).
        }
    }

    // Apart, so that a winforms-nt without the method fails here, where ApplyToEditor catches it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SetPartTheme(Control control, string theme) => Application.SetTheme(control, theme);
}
