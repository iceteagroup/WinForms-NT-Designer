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
    ///  The theme the designer's editors are drawn in, as the IDE is: the designer's own light or dark theme
    ///  (Themes/designer-light.json, designer-dark.json), which follow Visual Studio's and VS Code's. The form
    ///  theme of the toolbar (<see cref="Application.SetTheme(string?)"/>) is the designed forms' alone.
    /// </summary>
    public static string EditorThemeName(ThemeKind theme) => theme == ThemeKind.Dark ? "designer-dark" : "designer-light";

    /// <summary>
    ///  Draws an editor (its frame or dialog, the controls in it, its popups and the dialogs it shows) in the client's
    ///  theme, whatever theme the designed forms have. A winforms-nt without themes of parts of the user interface
    ///  (before 1.0.0-preview.11) draws it in the forms' theme, as before. No editor shows a size grip: a dialog that can
    ///  be sized is sized by its borders. UI thread.
    /// </summary>
    public static void ApplyToEditor(Form editor, ThemeKind theme)
    {
        editor.SizeGripStyle = SizeGripStyle.Hide;
        try
        {
            SetPartTheme(editor, EditorThemeName(theme));
        }
        catch (MissingMethodException)
        {
            // The project's winforms-nt has no Application.SetTheme(Control, Stream).
        }
    }

    // Apart, so that a winforms-nt without the method fails here, where ApplyToEditor catches it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SetPartTheme(Control control, string theme)
    {
        using Stream json = typeof(SurfaceTheme).Assembly.GetManifestResourceStream($"Themes/{theme}.json")!;
        Application.SetTheme(control, json);
    }
}
