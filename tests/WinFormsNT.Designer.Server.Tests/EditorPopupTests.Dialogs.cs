// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Protocol.Frames;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The dialogs a streamed dialog opens itself (by D-437's mechanism): a message box, the property grid's box
///  for a value that is not valid, the modal editor of a value in a collection editor's grid. Each is a window owned
///  by the editor's dialog, streamed over it as its popups are (<c>surface/popups</c> of the editor), which takes the
///  input until it closes; the dialog under it goes on then.
/// </summary>
public sealed partial class EditorPopupTests
{
    /// <summary>
    ///  The popups of an editor once it has told <paramref name="count"/> of them: in the notifications an input
    ///  returned (<paramref name="sent"/>), or in a <c>surface/popups</c> still to come (a dialog's loop announces
    ///  them when the UI thread next takes its messages).
    /// </summary>
    private static async Task<Popup[]> OverlaysAsync(TestClient client, int editorId, int count, IEnumerable<JsonElement>? sent = null)
    {
        if (sent is not null && Popups(sent.Where(n => n.GetProperty("method").GetString() != "surface/popups" || Params(n).GetProperty("documentId").GetInt32() == editorId), editorId) is { } already && already.Length == count)
        {
            return already;
        }

        DateTime until = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < until)
        {
            JsonElement told = Params(await client.WaitForNotificationAsync("surface/popups", until - DateTime.UtcNow));
            if (told.GetProperty("documentId").GetInt32() != editorId)
            {
                continue;
            }

            Popup[] popups = [.. told.GetProperty("popups").EnumerateArray().Select(p =>
            {
                JsonElement b = p.GetProperty("bounds");
                return new Popup(p.GetProperty("surfaceId").GetInt32(), b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32());
            })];
            if (popups.Length == count)
            {
                return popups;
            }
        }

        throw new TimeoutException($"The editor {editorId} did not tell {count} popups.");
    }

    /// <summary>The modal form with a caption, read on the UI thread (inside the innermost loop).</summary>
    private static Task<T> ReadFormAsync<T>(string title, Func<Form, T> read)
        => UiThread.Current.InvokeAsync(() => read(Application.OpenForms.Cast<Form>().Last(f => f.Modal && !f.IsDisposed && f.Text == title)));

    /// <summary>
    ///  The middle of the button with a text on the form with a caption, on the surface of the editor whose dialog
    ///  has <paramref name="editorTitle"/> (the overlay is streamed in that surface's coordinates).
    /// </summary>
    private static Task<Point> ButtonOverAsync(string editorTitle, string title, string text) => UiThread.Current.InvokeAsync(() =>
    {
        Form[] forms = [.. Application.OpenForms.Cast<Form>().Where(f => !f.IsDisposed)];
        Form editor = forms.Last(f => f.Modal && f.Text == editorTitle);
        Form form = forms.Last(f => f.Text == title && f != editor);
        Button button = Descendants(form).OfType<Button>().First(b => b.Visible && b.Text.Replace("&", string.Empty, StringComparison.Ordinal) == text);
        Point corner = button.PointToScreen(Point.Empty);
        return new Point(corner.X - editor.Location.X + (button.Width / 2), corner.Y - editor.Location.Y + (button.Height / 2));
    });

    /// <summary>
    ///  A message box a dialog's code shows over it is streamed over it: a popup of the dialog's surface, with a full
    ///  frame at the dialog's scale, and a click on its button answers it: the caller gets the result, the popup is
    ///  gone, and the dialog under it takes input again and was not closed by any of it. Escape, the box's own Cancel,
    ///  answers it too. Nothing is written.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AMessageBoxOfADialog_IsStreamedOverIt_AndAnsweredByAClick(int dpr)
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            Dialog dialog = await OpenStylesAsync(client, documentId);
            await CallAsync(client, "viewport/set", new { documentId = dialog.EditorId, zoom = 1.0, dpr = (double)dpr, scrollX = 0, scrollY = 0, width = 700, height = 500 });

            // The dialog asks, as its own code would (inside its loop).
            DialogResult? answer = null;
            client.Notifications.Clear();
            UiThread.Current.Post(() =>
            {
                Form owner = Application.OpenForms.Cast<Form>().Last(f => f.Modal && !f.IsDisposed);
                answer = MessageBox.Show(owner, "Delete the column with its controls?", "Asking", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            });
            Popup box = Assert.Single(await OverlaysAsync(client, dialog.EditorId, 1));
            Assert.InRange(box.Width, 150, 600);
            Assert.InRange(box.Height, 80, 300);
            Assert.Equal(2, await ModalFormsAsync());

            // Its frames: the whole box, at the dialog's scale.
            Frame frame = await FrameAsync(client, box.SurfaceId);
            Assert.True(frame.Flags.HasFlag(FrameFlags.FullFrame));
            Assert.Equal((float)dpr, frame.Scale);
            await SaveScreenshotAsync(dialog.EditorId, $"-messagebox-{dpr}");

            // A click on OK answers it; the dialog under it is still open and takes input again.
            Point ok = await ButtonOverAsync("Column and Row Styles", "Asking", "OK");
            Assert.True(box.Bounds.Contains(ok));
            Assert.Empty(await OverlaysAsync(client, dialog.EditorId, 0, await dialog.ClickAsync(ok.X, ok.Y)));
            Assert.Equal(DialogResult.OK, await UiThread.Current.InvokeAsync(() => answer));
            Assert.Equal(1, await ModalFormsAsync());
            await DropShowAsync(dialog);
            await dialog.KeyAsync("Escape");

            // The box again, answered by Escape: Cancel, as its own close box.
            answer = null;
            client.Notifications.Clear();
            UiThread.Current.Post(() =>
            {
                Form owner = Application.OpenForms.Cast<Form>().Last(f => f.Modal && !f.IsDisposed);
                answer = MessageBox.Show(owner, "Again?", "Asking", MessageBoxButtons.OKCancel);
            });
            Assert.Single(await OverlaysAsync(client, dialog.EditorId, 1));
            Assert.Empty(await OverlaysAsync(client, dialog.EditorId, 0, await dialog.KeyAsync("Escape")));
            Assert.Equal(DialogResult.Cancel, await UiThread.Current.InvokeAsync(() => answer));
            Assert.Equal(1, await ModalFormsAsync());

            await dialog.ClickAsync("cancel");
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A value typed into the property grid of winforms-nt's collection editor that is not one of the property's
    ///  (the groups of ListGroupsForm's produceList: "x" for TitleImageIndex, a number) makes the grid show its box.
    ///  The box is streamed over the editor and answered there; it is shown again the next time.
    /// </summary>
    [Fact]
    public async Task TheGridsInvalidValueBox_InACollectionEditor_IsStreamedOverIt()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "produceList" }, name = "Groups" });
            Dialog dialog = new(this, client, opened.GetProperty("editorDocumentId").GetInt32());
            await CallAsync(client, "viewport/set", new { documentId = dialog.EditorId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width = 700, height = 500 });
            string editorTitle = await dialog.ReadAsync(d => d.Text);
            static GridItem? Find(GridItem item, string label) => item.Label == label ? item : item.GridItems.Cast<GridItem>().Select(i => Find(i, label)).FirstOrDefault(i => i is not null);
            for (int round = 0; round < 2; round++)
            {
                await ReadFormAsync(editorTitle, d =>
                {
                    PropertyGrid grid = Grid(d);
                    GridItem root = grid.SelectedGridItem!;
                    while (root.Parent is not null)
                    {
                        root = root.Parent;
                    }

                    grid.Focus();
                    grid.SelectedGridItem = Find(root, "TitleImageIndex") ?? throw new InvalidOperationException("No TitleImageIndex row.");
                    return true;
                });
                await dialog.KeyAsync("x");
                Popup box = Assert.Single(await OverlaysAsync(client, dialog.EditorId, 1, await dialog.KeyAsync("Enter")));
                Assert.Equal(2, await ModalFormsAsync());
                await FrameAsync(client, box.SurfaceId);
                await SaveScreenshotAsync(dialog.EditorId, "-griderror");

                // Cancel: the value is as it was.
                string boxTitle = await UiThread.Current.InvokeAsync(() => Application.OpenForms.Cast<Form>().Last(f => f.Modal && !f.IsDisposed).Text);
                Point cancel = await ButtonOverAsync(editorTitle, boxTitle, "Cancel");
                Assert.True(box.Bounds.Contains(cancel));
                Assert.Empty(await OverlaysAsync(client, dialog.EditorId, 0, await dialog.ClickAsync(cancel.X, cancel.Y)));
                Assert.Equal(1, await ModalFormsAsync());
                Assert.Equal("-1", await ReadFormAsync(editorTitle, d => Convert.ToString(Grid(d).SelectedGridItem!.Value)!));
            }

            await CallAsync(client, "document/close", new { documentId = dialog.EditorId });
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  The modal editor of a value in a collection editor's property grid (the items of ListGroupsForm's plainList:
    ///  an item's Font, opened by F4 on its row as the row's button opens it): the font dialog is streamed over the
    ///  collection editor and takes the pointer and the keys until it closes; a list of the font dialog drops down
    ///  over it, a popup after it. Cancel leaves the item's font, and the collection editor goes on: the font dialog
    ///  opens once more and is answered OK, then the collection editor is cancelled, and nothing is written.
    /// </summary>
    [Fact]
    public async Task AValuesModalEditor_FromACollectionEditorsGrid_IsStreamedOverIt()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "plainList" }, name = "Items" });
            Dialog dialog = new(this, client, opened.GetProperty("editorDocumentId").GetInt32());
            await CallAsync(client, "viewport/set", new { documentId = dialog.EditorId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width = 700, height = 500 });
            string editorTitle = await dialog.ReadAsync(d => d.Text);
            static GridItem? Find(GridItem item, string label) => item.Label == label ? item : item.GridItems.Cast<GridItem>().Select(i => Find(i, label)).FirstOrDefault(i => i is not null);
            string font = await ReadFormAsync(editorTitle, d =>
            {
                PropertyGrid grid = Grid(d);
                GridItem root = grid.SelectedGridItem!;
                while (root.Parent is not null)
                {
                    root = root.Parent;
                }

                GridItem row = Find(root, "Font") ?? throw new InvalidOperationException("No Font row.");
                grid.Focus();
                grid.SelectedGridItem = row;
                return Convert.ToString(row.Value)!;
            });

            Popup fontDialog = Assert.Single(await OverlaysAsync(client, dialog.EditorId, 1, await dialog.KeyAsync("F4")));
            Assert.Equal(2, await ModalFormsAsync());
            string fontTitle = await UiThread.Current.InvokeAsync(() => Application.OpenForms.Cast<Form>().Last(f => f.Modal && !f.IsDisposed).Text);
            Assert.Equal("Font", fontTitle);
            await FrameAsync(client, fontDialog.SurfaceId);
            await SaveScreenshotAsync(dialog.EditorId, "-fontdialog");

            // The font dialog's own input: a combo box of it drops its list, a popup over the font dialog.
            Rectangle? box = await UiThread.Current.InvokeAsync(() =>
            {
                Form[] forms = [.. Application.OpenForms.Cast<Form>().Where(f => !f.IsDisposed)];
                Form editor = forms.Last(f => f.Modal && f.Text == editorTitle);
                Form f = forms.Last(f => f.Modal && f.Text == fontTitle);
                ComboBox? combo = Descendants(f).OfType<ComboBox>().FirstOrDefault(c => c.Visible && c.Enabled && c.DropDownStyle != ComboBoxStyle.Simple);
                if (combo is null)
                {
                    return (Rectangle?)null;
                }

                Point corner = combo.PointToScreen(Point.Empty);
                return new Rectangle(corner.X - editor.Location.X, corner.Y - editor.Location.Y, combo.Width, combo.Height);
            });
            if (box is { } combo)
            {
                Popup[] dropped = await OverlaysAsync(client, dialog.EditorId, 2, await dialog.ClickAsync(combo.Right - 8, combo.Y + (combo.Height / 2)));
                Assert.Equal(fontDialog.SurfaceId, dropped[0].SurfaceId);
                Assert.Equal(fontDialog.SurfaceId, Assert.Single(await OverlaysAsync(client, dialog.EditorId, 1, await dialog.KeyAsync("Escape"))).SurfaceId);
                Assert.Equal(2, await ModalFormsAsync());
            }

            Point cancel = await ButtonOverAsync(editorTitle, fontTitle, "Cancel");
            Assert.Empty(await OverlaysAsync(client, dialog.EditorId, 0, await dialog.ClickAsync(cancel.X, cancel.Y)));
            Assert.Equal(1, await ModalFormsAsync());
            Assert.Equal(font, await ReadFormAsync(editorTitle, d => Convert.ToString(Grid(d).SelectedGridItem!.Value)!));

            // The collection editor takes input again: the dialog opens once more and is answered OK.
            Assert.Single(await OverlaysAsync(client, dialog.EditorId, 1, await dialog.KeyAsync("F4")));
            Point ok = await ButtonOverAsync(editorTitle, fontTitle, "OK");
            Assert.Empty(await OverlaysAsync(client, dialog.EditorId, 0, await dialog.ClickAsync(ok.X, ok.Y)));
            Assert.Equal(1, await ModalFormsAsync());

            await CallAsync(client, "document/close", new { documentId = dialog.EditorId });
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  The editor is closed, and the session ends, while a dialog is open over it (a Yes/No message box over the
    ///  Styles dialog, with the box's loop inside the dialog's): both loops end, no form is left, the editor is told
    ///  as closed and not committed, and the session goes on.
    /// </summary>
    [Fact]
    public async Task ClosingTheEditor_AndEndingTheSession_UnderAnOpenDialog_LeaveNothingBehind()
    {
        async Task GoneAsync()
        {
            DateTime until = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < until && await ModalFormsAsync() != 0)
            {
                await Task.Delay(50);
            }

            Assert.Equal(0, await ModalFormsAsync());
        }

        async Task<Dialog> OpenBothAsync(TestClient client, int documentId)
        {
            Dialog dialog = await OpenStylesAsync(client, documentId);
            await CallAsync(client, "viewport/set", new { documentId = dialog.EditorId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width = 700, height = 500 });
            client.Notifications.Clear();
            UiThread.Current.Post(() => MessageBox.Show(Application.OpenForms.Cast<Form>().Last(f => f.Modal && !f.IsDisposed), "Sure?", "Asking", MessageBoxButtons.YesNo));
            Assert.Single(await OverlaysAsync(client, dialog.EditorId, 1));
            Assert.Equal(2, await ModalFormsAsync());
            return dialog;
        }

        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            Dialog dialog = await OpenBothAsync(client, documentId);

            // The editor under it is closed: the box goes with it, and the editor ends uncommitted.
            await CallAsync(client, "document/close", new { documentId = dialog.EditorId });
            JsonElement closed = Params(await client.WaitForNotificationAsync("editor/closed"));
            Assert.Equal((dialog.EditorId, false), (closed.GetProperty("editorDocumentId").GetInt32(), closed.GetProperty("committed").GetBoolean()));
            await GoneAsync();
            Assert.Equal(original, Text(documentId));

            // The session goes on, and ends with both open.
            await OpenBothAsync(client, documentId);
        }

        await GoneAsync();
    }
}
