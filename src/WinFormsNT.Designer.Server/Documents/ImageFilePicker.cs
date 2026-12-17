// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The Open dialog of the designer's image editors (Select Resource's Import..., the image list's Add), as is usual:
///  winforms-nt's file dialog with the image file types, starting in the project's folder. Over a window of the
///  system it is the system's own Open dialog (winforms-nt's NativeUI.Dialogs, Native by default: Windows, macOS,
///  Linux with the XDG desktop portal); over a streamed editor it is streamed over it, as the editor's popups are.
/// </summary>
internal static class ImageFilePicker
{
    /// <summary>The image files the usual pickers offer, SVG with them (the designer draws SVG), then all files.</summary>
    public const string Filter = "All Image Files|*.bmp;*.gif;*.jpg;*.jpeg;*.png;*.ico;*.svg;*.emf;*.wmf;*.tif;*.tiff|All Files|*.*";

    /// <summary>
    ///  Whether the Open dialog can be shown over an editor: always, since a dialog over a streamed editor is streamed
    ///  over it and one over a window of the system is one too. UI thread.
    /// </summary>
    public static bool Available => true;

    /// <summary>The files chosen (none when cancelled). UI thread, from the editor's dialog, its owner.</summary>
    public static string[] Choose(IWin32Window owner, string? folder, bool multiple)
    {
        using OpenFileDialog dialog = new()
        {
            Filter = Filter,
            Multiselect = multiple,
            CheckFileExists = true,
            RestoreDirectory = true,
        };
        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
        {
            dialog.InitialDirectory = folder;
        }

        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileNames : [];
    }
}
