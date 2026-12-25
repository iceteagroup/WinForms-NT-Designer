// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Where the controls of an open editor are, for the tests that drive one through its surface's input: found by
///  their name, their text or their kind in the editor's form, so a test does not hold the editor's layout. The
///  points are in the form's client area; a dialog's client area is inside its surface (see <see cref="ClientOrigin"/>).
/// </summary>
internal static class EditorControls
{
    private static Task<T> ReadAsync<T>(Func<T> read) => Core.Platform.UiThread.Current.InvokeAsync(read);

    /// <summary>The editor's form: the dialog shown last, else the frame of the drop-down shown last.</summary>
    private static Form EditorForm()
        => Application.OpenForms.Cast<Form>().LastOrDefault(f => f.Modal && !f.IsDisposed) ?? Application.OpenForms.Cast<Form>().Last(f => !f.IsDisposed);

    private static IEnumerable<Control> Descendants(Control control)
        => control.Controls.Cast<Control>().SelectMany(c => Descendants(c).Prepend(c));

    private static Point InForm(Control control, Point point)
    {
        for (Control? c = control; c is not null and not Form; c = c.Parent)
        {
            point.Offset(c.Location);
        }

        return point;
    }

    /// <summary>Where a dialog's client area begins in its surface (the frame's border and the caption above it), given the surface's size.</summary>
    public static Task<Point> ClientOrigin(int surfaceWidth, int surfaceHeight)
        => ReadAsync(() =>
        {
            Size client = EditorForm().ClientSize;
            int left = (surfaceWidth - client.Width) / 2;
            return new Point(left, surfaceHeight - client.Height - left);
        });

    /// <summary>The middle of the button with this text (an access key's ampersand aside).</summary>
    public static Task<Point> Button(string text)
        => ReadAsync(() =>
        {
            Control button = Descendants(EditorForm()).First(c => c is ButtonBase && c.Visible && c.Text.Replace("&", "", StringComparison.Ordinal) == text);
            return InForm(button, new Point(button.Width / 2, button.Height / 2));
        });

    /// <summary>The middle of an item of the form's first list box (a collection editor's members).</summary>
    public static Task<Point> ListItem(int index)
        => ReadAsync(() =>
        {
            ListBox list = Descendants(EditorForm()).OfType<ListBox>().First(l => l.Visible);
            Rectangle item = list.GetItemRectangle(index);
            return InForm(list, new Point(item.X + Math.Min(40, item.Width / 2), item.Y + (item.Height / 2)));
        });

    /// <summary>The middle of the color with this name in the color editor's visible list (its System or Web tab).</summary>
    public static Task<Point> ColorItem(string name)
        => ReadAsync(() =>
        {
            ListBox list = Descendants(EditorForm()).OfType<ListBox>().First(l => l.Visible && l.Items.Cast<object>().Any(i => i is Color c && c.Name == name));
            int index = list.Items.Cast<object>().ToList().FindIndex(i => i is Color c && c.Name == name);
            Rectangle item = list.GetItemRectangle(index);
            return InForm(list, new Point(item.X + Math.Min(40, item.Width / 2), item.Y + (item.Height / 2)));
        });

    /// <summary>The items of the form's first list box, as it shows them.</summary>
    public static Task<int> ListCount() => ReadAsync(() => Descendants(EditorForm()).OfType<ListBox>().First(l => l.Visible).Items.Count);

    /// <summary>
    ///  The middle of the open editor's control with this name: winforms-nt names the parts of its editors' dialogs
    ///  ("ok", "cancel", "add", "remove", "up", "down", "addRoot", "addChild", "strings"...).
    /// </summary>
    public static Task<Point> Part(string name)
        => ReadAsync(() =>
        {
            Control control = EditorForm().Controls.Find(name, searchAllChildren: true).First(c => c.Visible);
            return InForm(control, new Point(control.Width / 2, control.Height / 2));
        });

    /// <summary>
    ///  Changes something in the open editor's form, on the UI thread, as the user would in the dialog: winforms-nt's
    ///  Tree Node Editor edits copies of the nodes, which OK puts in the tree.
    /// </summary>
    public static Task InEditorAsync(Action<Form> change) => ReadAsync(() =>
    {
        change(EditorForm());
        return true;
    });

    /// <summary>
    ///  The Open dialog an editor shows (Import..., Add): waits for winforms-nt's file dialog, types the
    ///  file's full path in its name box and presses its Open button, as the user would. Its controls have no names: its
    ///  name box and its OK button are found by their fields (the dialog is winforms-nt's internal NTFileDialogForm).
    /// </summary>
    public static async Task ChooseFileAsync(string path)
    {
        Form? open = null;
        for (int i = 0; i < 400 && open is null; i++)
        {
            await Task.Delay(25);
            open = await ReadAsync(() => Application.OpenForms.Cast<Form>().LastOrDefault(f => f.GetType().Name == "NTFileDialogForm" && f.Visible && !f.IsDisposed));
        }

        if (open is null)
        {
            throw new InvalidOperationException("The editor showed no Open dialog.");
        }

        Core.Platform.UiThread.Current.Post(() =>
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            ((TextBox)open.GetType().GetField("_name", flags)!.GetValue(open)!).Text = path;
            ((Button)open.GetType().GetField("_ok", flags)!.GetValue(open)!).PerformClick();
        });

        // Closed, and the host has found it closed: these tests send no popups version, so a press is taken to be
        // made on what the server last found, and a user's next click comes after the page was told it closed.
        for (int i = 0; i < 400 && await ReadAsync(() => !open.IsDisposed && open.Visible); i++)
        {
            await Task.Delay(25);
        }

        await Task.Delay(100);
    }

    /// <summary>The middle of the control with this name.</summary>
    public static Task<Point> Named(string name)
        => ReadAsync(() =>
        {
            Control control = Application.OpenForms.Cast<Form>().SelectMany(f => f.Controls.Find(name, searchAllChildren: true)).Last();
            return InForm(control, new Point(control.Width / 2, control.Height / 2));
        });

    /// <summary>The text of the editor's form (a dialog's caption).</summary>
    public static Task<string> Caption() => ReadAsync(() => EditorForm().Text);
}
