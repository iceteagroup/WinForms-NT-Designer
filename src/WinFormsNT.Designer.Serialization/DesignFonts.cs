// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;

namespace WinFormsNT.Designer.Serialization;

/// <summary>
///  The family a font was asked for, as the source writes it. Where a family is not installed the machine
///  draws another, and the font may say so: System.Drawing.Managed keeps the requested name in
///  <see cref="Font.OriginalFontName"/> ("Segoe UI" drawn in Liberation Sans), but winforms-nt gives a control whose
///  font asks for Segoe UI, where Segoe UI is not installed, the same font in Selawik, the family it bundles with
///  Segoe UI's metrics, and that font's requested name is Selawik. Neither stand-in is what the form asked for: a
///  form designed on Linux or macOS must not have its Segoe UI rewritten.
/// </summary>
public static class DesignFonts
{
    /// <summary>
    ///  winforms-nt's own family object for Segoe UI where Segoe UI is not installed (its bundled Selawik, the family of
    ///  its default font); null where Segoe UI is installed (nothing is substituted then).
    /// </summary>
    private static readonly Lazy<FontFamily?> s_standIn = new(() =>
    {
        FontFamily family = Control.DefaultFont.FontFamily;
        return string.Equals(family.Name, "Segoe UI", StringComparison.OrdinalIgnoreCase) ? null : family;
    });

    /// <summary>
    ///  The family to write for <paramref name="font"/>: the one it was asked for; Segoe UI for a font winforms-nt made
    ///  in its stand-in family. That is the very family object winforms-nt substitutes with, so a font that asked for
    ///  Selawik itself (installed or not) is a font of another family object, and is written as Selawik.
    /// </summary>
    public static string RequestedFamily(Font font)
        => s_standIn.Value is { } standIn && ReferenceEquals(font.FontFamily, standIn) ? "Segoe UI" : font.OriginalFontName ?? font.Name;

    /// <summary>
    ///  A font's text as its converter writes it ("Segoe UI, 9pt, style=Bold"), with the requested family in place of
    ///  the one drawn (<see cref="RequestedFamily"/>); any other text as it is.
    /// </summary>
    public static string? WithRequestedFamily(object? value, string? text)
    {
        if (value is not Font font || text is null)
        {
            return text;
        }

        string requested = RequestedFamily(font);
        return !string.Equals(requested, font.Name, StringComparison.Ordinal) && text.StartsWith(font.Name, StringComparison.Ordinal)
            ? requested + text[font.Name.Length..]
            : text;
    }
}
