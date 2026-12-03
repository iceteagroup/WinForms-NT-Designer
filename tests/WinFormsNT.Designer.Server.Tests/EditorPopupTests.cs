// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Server.Mcp;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The popups of a streamed dialog's controls: a combo box's list, a date picker's calendar, a menu. They
///  are popup windows of the design platform owned by the dialog's window, announced with the editor's id
///  (<c>surface/popups</c>) after the input that opened them and streamed as surfaces of their own, as a designed
///  form's drop-downs are; unlike those they take the editor's input. Driven here through the Show box of the
///  Column and Row Styles dialog (LayoutGridForm's tableLayoutPanel1: two columns, three rows) and the boxes of the
///  Font dialog, as a user's page drives them.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed partial class EditorPopupTests : FormServerTests
{
    private const string Table = "tableLayoutPanel1";

    private sealed record Popup(int SurfaceId, int X, int Y, int Width, int Height)
    {
        public Rectangle Bounds => new(X, Y, Width, Height);
    }

    /// <summary>An open dialog editor: its controls by name or type, and the input of its surface.</summary>
    private sealed class Dialog(EditorPopupTests tests, TestClient client, int editorId)
    {
        public int EditorId => editorId;

        public TestClient Client => client;

        private static Form Form => Application.OpenForms.Cast<Form>().Last(f => f.Modal && !f.IsDisposed && f.GetType().Name != "NTFileDialogForm");

        /// <summary>Reads the dialog on the UI thread (inside its own loop).</summary>
        public Task<T> ReadAsync<T>(Func<Form, T> read) => UiThread.Current.InvokeAsync(() => read(Form));

        public static Control Named(Form dialog, string name) => dialog.Controls.Find(name, searchAllChildren: true).Single();

        /// <summary>A control's bounds on the editor's surface (the dialog's window, with its frame and title bar).</summary>
        public Task<Rectangle> BoundsAsync(Func<Form, Control> find) => ReadAsync(d =>
        {
            Control control = find(d);
            Point corner = control.PointToScreen(Point.Empty);
            return new Rectangle(corner.X - d.Location.X, corner.Y - d.Location.Y, control.Width, control.Height);
        });

        public Task<Rectangle> BoundsAsync(string name) => BoundsAsync(d => Named(d, name));

        /// <summary>
        ///  The change of the popups the page says it had applied (<c>popupsVersion</c>); null: not said, and
        ///  the server takes the page to show what it was last told.
        /// </summary>
        public int? PopupsVersion { get; set; }

        /// <summary>One pointer event; returns the notifications it sent (they arrive before its answer).</summary>
        public async Task<List<JsonElement>> PointerAsync(string kind, double x, double y, double deltaY = 0)
        {
            client.Notifications.Clear();
            await tests.CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x, y }, button = kind is "move" or "wheel" ? "none" : "left", modifiers = new { ctrl = false, shift = false, alt = false, meta = false }, clickCount = 1, deltaX = 0, deltaY, popupsVersion = PopupsVersion });
            return [.. client.Notifications];
        }

        /// <summary>A click at a point of the editor's surface; returns the notifications of the press and the release.</summary>
        public async Task<List<JsonElement>> ClickAsync(double x, double y)
            => [.. await PointerAsync("down", x, y), .. await PointerAsync("up", x, y)];

        /// <summary>A click on a button that opens the Open dialog (in a loop of its own): the file is chosen there.</summary>
        public async Task ClickOpeningFileAsync(string name, string path)
        {
            Rectangle bounds = await BoundsAsync(name);
            double x = bounds.X + (bounds.Width / 2), y = bounds.Y + (bounds.Height / 2);
            await PointerAsync("down", x, y);
            Task up = tests.CallAsync(client, "input/pointer", new { documentId = editorId, kind = "up", position = new { x, y }, button = "left", modifiers = new { ctrl = false, shift = false, alt = false, meta = false }, clickCount = 1, deltaX = 0, deltaY = 0 });
            await EditorControls.ChooseFileAsync(path);
            await up;
        }

        public async Task<List<JsonElement>> ClickAsync(string name)
        {
            Rectangle bounds = await BoundsAsync(name);
            return await ClickAsync(bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2));
        }

        public async Task<List<JsonElement>> KeyAsync(string key)
        {
            client.Notifications.Clear();
            foreach (string kind in new[] { "down", "up" })
            {
                await tests.CallAsync(client, "input/key", new { documentId = editorId, kind, key, code = key, modifiers = new { ctrl = false, shift = false, alt = false, meta = false } });
            }

            return [.. client.Notifications];
        }

        public Task<string> TextAsync(string name) => ReadAsync(d => Named(d, name).Text);

        public Task<bool> DroppedAsync(string name) => ReadAsync(d => ((ComboBox)Named(d, name)).DroppedDown);

        public Task<int> TracksAsync() => ReadAsync(d => ((ListView)Named(d, "tracks")).Items.Count);
    }

    /// <summary>The popups of the last <c>surface/popups</c> among the notifications (it names the editor), or null when none was sent.</summary>
    private static Popup[]? Popups(IEnumerable<JsonElement> notifications, int editorId)
    {
        JsonElement[] sent = [.. notifications.Where(n => n.GetProperty("method").GetString() == "surface/popups")];
        if (sent.Length == 0)
        {
            return null;
        }

        JsonElement last = Params(sent[^1]);
        Assert.Equal(editorId, last.GetProperty("documentId").GetInt32());
        return [.. last.GetProperty("popups").EnumerateArray().Select(p =>
        {
            JsonElement b = p.GetProperty("bounds");
            return new Popup(p.GetProperty("surfaceId").GetInt32(), b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32());
        })];
    }

    /// <summary>The number of the last <c>surface/popups</c> among the notifications.</summary>
    private static int PopupsVersion(IEnumerable<JsonElement> notifications)
        => Params(notifications.Last(n => n.GetProperty("method").GetString() == "surface/popups")).GetProperty("version").GetInt32();

    private async Task<Dialog> OpenStylesAsync(TestClient client, int documentId, bool rows = false)
    {
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { Table }, name = rows ? "RowStyles" : "ColumnStyles" });
        Dialog dialog = new(this, client, opened.GetProperty("editorDocumentId").GetInt32());
        Assert.Equal("Column and Row Styles", await dialog.ReadAsync(d => d.Text));
        return dialog;
    }

    /// <summary>Opens the Show box by a click and returns its list: one popup, announced by the click.</summary>
    private static async Task<Popup> DropShowAsync(Dialog dialog)
    {
        Popup popup = Assert.Single(Popups(await dialog.ClickAsync("axis"), dialog.EditorId)!);
        Assert.True(await dialog.DroppedAsync("axis"));
        return popup;
    }

    /// <summary>The middle of an entry of a list of <paramref name="count"/> entries that fills its popup (a one pixel border around them).</summary>
    private static Point Entry(Popup list, int index, int count)
    {
        int height = (list.Height - 2) / count;
        return new Point(list.X + (list.Width / 2), list.Y + 1 + (height * index) + (height / 2));
    }

    /// <summary>The next frame of a surface, acknowledged; frames of other surfaces that come before it are acknowledged too.</summary>
    private static async Task<Frame> FrameAsync(TestClient client, int surfaceId)
    {
        while (true)
        {
            Frame frame = Frame.Decode(await client.ReceiveFrameAsync(TimeSpan.FromSeconds(30)));
            await client.SendAsync($$$"""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":{{{frame.DocumentId}}},"seq":{{{frame.FrameSeq}}}}}""");
            if (frame.DocumentId == (uint)surfaceId)
            {
                return frame;
            }
        }
    }

    private static async Task<bool> ClosedAsync(TestClient client)
        => Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean();

    /// <summary>The visible popup windows of an editor's window.</summary>
    private Task<int> PopupWindowsAsync(int editorId) => UiThread.Current.InvokeAsync(() =>
    {
        DesignDocument? editor = _server.Documents.Find(editorId);
        return editor is null ? 0 : DocumentHost.PopupWindows(UiThread.Current.Platform.Windows, editor.Window).Count;
    });

    /// <summary>With EDITOR_POPUP_SCREENSHOT set to a .png path: the editor's surface with its popups drawn over it, to look at.</summary>
    private async Task SaveScreenshotAsync(int editorId, string suffix)
    {
        if (Environment.GetEnvironmentVariable("EDITOR_POPUP_SCREENSHOT") is not { Length: > 0 } path)
        {
            return;
        }

        await Task.Delay(500);
        path = Path.ChangeExtension(path, null) + suffix + Path.GetExtension(path);
        byte[] png = await UiThread.Current.InvokeAsync(() =>
        {
            DesignDocument surface = _server.Documents.Find(editorId)!;
            float scale = surface.Window.Scale;

            // Where a popup's pixels go among the editor's (device pixels of the editor's scale).
            Point Place(PopupSurface popup) => new((int)Math.Round((popup.Bounds.X - surface.Window.Bounds.X) * scale), (int)Math.Round((popup.Bounds.Y - surface.Window.Bounds.Y) * scale));
            Rectangle all = new(Point.Empty, surface.Pixels.Size);
            foreach (PopupSurface popup in surface.Popups)
            {
                all = Rectangle.Union(all, new Rectangle(Place(popup), popup.Pixels.Size));
            }

            byte[] rgba = new byte[all.Width * all.Height * 4];
            Array.Fill(rgba, (byte)255);
            void Draw(Core.Rendering.SurfacePixels pixels, Point at)
            {
                Size s = pixels.Size;
                byte[] own = new byte[s.Width * s.Height * 4];
                pixels.CopyTo(new Rectangle(Point.Empty, s), own);
                for (int y = 0; y < s.Height; y++)
                {
                    for (int x = 0; x < s.Width; x++)
                    {
                        int from = ((y * s.Width) + x) * 4, to = (((y + at.Y - all.Y) * all.Width) + x + at.X - all.X) * 4;
                        if (own[from + 3] != 0)
                        {
                            Buffer.BlockCopy(own, from, rgba, to, 4);
                        }
                    }
                }
            }

            Draw(surface.Pixels, Point.Empty);
            foreach (PopupSurface popup in surface.Popups)
            {
                Draw(popup.Pixels, Place(popup));
            }

            return McpDesigner.Png(rgba, all.Size);
        });
        await File.WriteAllBytesAsync(path, png);
    }

    /// <summary>
    ///  A click on the Show box opens its list: a popup surface of the editor, under the box and as wide, with a frame
    ///  of its own (the whole list, at the editor's scale). A click on an entry sets the box and closes the list; the
    ///  dialog shows the rows and is still open. Nothing is written by any of it.
    /// </summary>
    [Fact]
    public async Task AComboBoxOfADialog_OpensAPopupSurface_AndAClickOnAnEntryChoosesIt()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            Dialog dialog = await OpenStylesAsync(client, documentId);
            await CallAsync(client, "viewport/set", new { documentId = dialog.EditorId, zoom = 1.0, dpr = 2.0, scrollX = 0, scrollY = 0, width = 700, height = 500 });
            Assert.Equal(("Columns", 2), (await dialog.TextAsync("axis"), await dialog.TracksAsync()));
            Assert.Equal(0, await PopupWindowsAsync(dialog.EditorId));

            // The press opens the list (the release changes nothing more): one popup, under the box, as wide as it.
            Rectangle box = await dialog.BoundsAsync("axis");
            List<JsonElement> pressed = await dialog.PointerAsync("down", box.X + 100, box.Y + 10);
            Popup list = Assert.Single(Popups(pressed, dialog.EditorId)!);
            Assert.Null(Popups(await dialog.PointerAsync("up", box.X + 100, box.Y + 10), dialog.EditorId));
            Assert.True(await dialog.DroppedAsync("axis"));
            Assert.Equal(1, await PopupWindowsAsync(dialog.EditorId));
            Assert.Equal((box.X, box.Bottom, box.Width), (list.X, list.Y, list.Width));
            Assert.InRange(list.Height, 20, 60);
            Assert.NotEqual(dialog.EditorId, list.SurfaceId);
            Assert.NotEqual(documentId, list.SurfaceId);

            // Its frame: the whole list at the editor's scale (a device pixel ratio of 2), with pixels that show.
            Frame frame = await FrameAsync(client, list.SurfaceId);
            Assert.True(frame.Flags.HasFlag(FrameFlags.FullFrame));
            Assert.Equal(2f, frame.Scale);
            FrameRect rect = Assert.Single(frame.Rects);
            Assert.Equal((0, 0, list.Width * 2, list.Height * 2), (rect.X, rect.Y, rect.Width, rect.Height));
            await SaveScreenshotAsync(dialog.EditorId, "-open");

            // A move over the list changes no popup; a click on Rows chooses it and closes the list.
            Point rows = Entry(list, 1, 2);
            Assert.Null(Popups(await dialog.PointerAsync("move", rows.X, rows.Y), dialog.EditorId));
            Assert.Empty(Popups(await dialog.ClickAsync(rows.X, rows.Y), dialog.EditorId)!);
            Assert.False(await dialog.DroppedAsync("axis"));
            Assert.Equal(0, await PopupWindowsAsync(dialog.EditorId));
            Assert.Equal(("Rows", 3), (await dialog.TextAsync("axis"), await dialog.TracksAsync()));

            // Opened again it is a new surface; the entry the box shows chosen again changes nothing.
            Popup again = await DropShowAsync(dialog);
            Assert.NotEqual(list.SurfaceId, again.SurfaceId);
            Assert.Equal(list.Bounds, again.Bounds);
            Point columns = Entry(again, 0, 2);
            Assert.Empty(Popups(await dialog.ClickAsync(columns.X, columns.Y), dialog.EditorId)!);
            Assert.Equal(("Columns", 2), (await dialog.TextAsync("axis"), await dialog.TracksAsync()));

            await dialog.ClickAsync("cancel");
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  Escape closes the open list and nothing else: the box keeps its entry and the dialog stays open (a second
    ///  Escape is the dialog's Cancel). The keys choose in the open list: Down and Enter take the next entry.
    /// </summary>
    [Fact]
    public async Task Escape_ClosesTheList_NotTheDialog_AndTheKeysChooseInIt()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            Dialog dialog = await OpenStylesAsync(client, documentId);
            await DropShowAsync(dialog);
            Assert.Empty(Popups(await dialog.KeyAsync("Escape"), dialog.EditorId)!);
            Assert.False(await dialog.DroppedAsync("axis"));
            Assert.Equal(("Columns", 2), (await dialog.TextAsync("axis"), await dialog.TracksAsync()));
            Assert.Equal(0, await PopupWindowsAsync(dialog.EditorId));
            Assert.False(await client.SeesNotificationAsync("editor/closed", TimeSpan.FromMilliseconds(300)));

            // Down in the open list, then Enter: the list closes with Rows chosen, and the dialog is still open.
            await DropShowAsync(dialog);
            Assert.Null(Popups(await dialog.KeyAsync("ArrowDown"), dialog.EditorId));
            Assert.Empty(Popups(await dialog.KeyAsync("Enter"), dialog.EditorId)!);
            Assert.Equal(("Rows", 3), (await dialog.TextAsync("axis"), await dialog.TracksAsync()));
            Assert.False(await client.SeesNotificationAsync("editor/closed", TimeSpan.FromMilliseconds(300)));

            // With no list open, Escape is the dialog's Cancel.
            await dialog.KeyAsync("Escape");
            Assert.False(await ClosedAsync(client));
        }
    }

    /// <summary>
    ///  A press outside the open list closes it, and is not a click on what is under it (as a combo box's list takes
    ///  the press that closes it): on a button of the dialog, and outside the dialog's surface altogether (the page
    ///  sends such a press for one elsewhere in it). The box keeps its entry.
    /// </summary>
    [Fact]
    public async Task APressOutside_ClosesTheList_AndIsNotAClick()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            Dialog dialog = await OpenStylesAsync(client, documentId);
            await DropShowAsync(dialog);
            Assert.Empty(Popups(await dialog.ClickAsync("add"), dialog.EditorId)!);
            Assert.False(await dialog.DroppedAsync("axis"));
            Assert.Equal(("Columns", 2), (await dialog.TextAsync("axis"), await dialog.TracksAsync()));

            // The next click on Add is one.
            Assert.Null(Popups(await dialog.ClickAsync("add"), dialog.EditorId));
            Assert.Equal(3, await dialog.TracksAsync());

            // A press that is not on the dialog at all.
            await DropShowAsync(dialog);
            Assert.Empty(Popups(await dialog.ClickAsync(-10, -10), dialog.EditorId)!);
            Assert.False(await dialog.DroppedAsync("axis"));
            Assert.Equal(("Columns", 3), (await dialog.TextAsync("axis"), await dialog.TracksAsync()));

            // A click on the box itself closes its list too (it toggles).
            await DropShowAsync(dialog);
            Assert.Empty(Popups(await dialog.ClickAsync("axis"), dialog.EditorId)!);
            Assert.False(await dialog.DroppedAsync("axis"));

            await dialog.ClickAsync("cancel");
            Assert.False(await ClosedAsync(client));
        }
    }

    /// <summary>
    ///  A dialog that closes with a list open takes the list with it: its window is gone, its stream has ended, and
    ///  the next dialog starts without popups. The box pressed and the button released over an entry chooses it (the
    ///  release goes where the press went, and the box hands it to its list).
    /// </summary>
    [Fact]
    public async Task ADialogClosedWithItsListOpen_LeavesNoPopup()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            Dialog dialog = await OpenStylesAsync(client, documentId);
            Popup list = await DropShowAsync(dialog);
            await CallAsync(client, "document/close", new { documentId = dialog.EditorId });
            Assert.False(await ClosedAsync(client));
            await UiThread.Current.InvokeAsync(() => { });
            Assert.DoesNotContain(UiThread.Current.Platform.Windows, w => w.Options.Kind == System.Windows.Forms.Platform.PlatformWindowKind.Popup && w.Visible);

            // An acknowledgement of the list's surface that comes late is nobody's, and no error.
            await client.SendAsync($$$"""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":{{{list.SurfaceId}}},"seq":1}}""");

            dialog = await OpenStylesAsync(client, documentId);
            Assert.Equal(0, await PopupWindowsAsync(dialog.EditorId));
            Rectangle box = await dialog.BoundsAsync("axis");
            Popup opened = Assert.Single(Popups(await dialog.PointerAsync("down", box.X + 100, box.Y + 10), dialog.EditorId)!);
            Point rows = Entry(opened, 1, 2);
            await dialog.PointerAsync("move", rows.X, rows.Y);
            Assert.Empty(Popups(await dialog.PointerAsync("up", rows.X, rows.Y), dialog.EditorId)!);
            Assert.Equal(("Rows", 3), (await dialog.TextAsync("axis"), await dialog.TracksAsync()));
            await dialog.ClickAsync("cancel");
            Assert.False(await ClosedAsync(client));
        }
    }

    /// <summary>
    ///  Every streamed dialog has it: the SVG tint box of the Images Collection Editor (ImageListForm's imageList1) is
    ///  a box with a text field and thirteen entries near the dialog's lower edge (it is for an SVG: one is added first). Its list reaches below the dialog's
    ///  surface, is scrolled by the wheel, and an entry clicked there, outside the editor's own bounds, is chosen.
    /// </summary>
    [Fact]
    public async Task AListThatReachesBeyondTheDialog_IsScrolledByTheWheel_AndTakesAClickThere()
    {
        File.WriteAllText(Path.Combine(_sample.Directory, "tint.svg"), """<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16"><path d="M2 2 H14 V14 Z" fill="currentColor"/></svg>""");
        (TestClient client, int documentId, _) = await OpenAsync("ImageListForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "imageList1" }, name = "Images" });
            Dialog dialog = new(this, client, opened.GetProperty("editorDocumentId").GetInt32());
            int surfaceHeight = opened.GetProperty("size").GetProperty("height").GetInt32();

            // An SVG added and selected: the tint box is for one.
            await dialog.ClickOpeningFileAsync("add", Path.Combine(_sample.Directory, "tint.svg"));  // Add: the Open dialog
            Assert.True(await dialog.ReadAsync(d => Dialog.Named(d, "tint").Enabled));
            Rectangle box = await dialog.BoundsAsync("tint");
            (int count, int most) = await dialog.ReadAsync(d => (((ComboBox)Dialog.Named(d, "tint")).Items.Count, ((ComboBox)Dialog.Named(d, "tint")).MaxDropDownItems));
            Assert.True(count > most, "The list must scroll for this test.");

            // The button at the box's right end opens the list: under the box, and lower than the dialog's surface.
            Popup list = Assert.Single(Popups(await dialog.ClickAsync(box.Right - 8, box.Y + (box.Height / 2)), dialog.EditorId)!);
            Assert.True(await dialog.DroppedAsync("tint"));
            Assert.Equal((box.X, box.Bottom), (list.X, list.Y));
            Assert.True(list.Y + list.Height > surfaceHeight, $"{list} in a surface {surfaceHeight} high");
            await FrameAsync(client, list.SurfaceId);
            await SaveScreenshotAsync(dialog.EditorId, "-tint");

            // The wheel over the list scrolls it (down: the page's positive delta) and changes no popup.
            int row = (list.Height - 2) / most;
            Point last = new(list.X + 30, list.Y + 1 + (row * (most - 1)) + (row / 2));
            Assert.True(last.Y > surfaceHeight);
            Assert.Null(Popups(await dialog.PointerAsync("wheel", last.X, last.Y, deltaY: 120), dialog.EditorId));
            await SaveScreenshotAsync(dialog.EditorId, "-tint-scrolled");

            // The last row shown, below the dialog: an entry beyond those the list first showed.
            Assert.Empty(Popups(await dialog.ClickAsync(last.X, last.Y), dialog.EditorId)!);
            (bool dropped, int index, string text) = await dialog.ReadAsync(d => (((ComboBox)Dialog.Named(d, "tint")).DroppedDown, ((ComboBox)Dialog.Named(d, "tint")).SelectedIndex, Dialog.Named(d, "tint").Text));
            Assert.False(dropped);
            Assert.InRange(index, most, count - 1);
            Assert.Equal(ImageResourceDialog.Tints[index], text);

            await CallAsync(client, "document/close", new { documentId = dialog.EditorId });
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  An editor opened from an attached view (an IDE's properties tool window) is shown there, and so are its
    ///  popups: the view that sent the click is told of the list and gets its frames, the session that opened the form
    ///  gets neither, and the view's acknowledgements and its click on an entry reach the list.
    /// </summary>
    [Fact]
    public async Task AnEditorOfAnAttachedView_HasItsPopupsThere()
    {
        (TestClient owner, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (owner)
        {
            await using TestClient view = await TestClient.ConnectAsync(_server.Port, Token);
            await view.RequestAsync(TestClient.InitializeJson);
            await CallAsync(view, "document/attach", new { documentId });
            Dialog dialog = await OpenStylesAsync(view, documentId);
            owner.Notifications.Clear();
            owner.Frames.Clear();

            Popup list = await DropShowAsync(dialog);
            Frame first = await FrameAsync(view, list.SurfaceId);
            Assert.True(first.Flags.HasFlag(FrameFlags.FullFrame));

            // The list's stream goes on after the view's acknowledgement: a move over the other entry paints it again.
            Point rows = Entry(list, 1, 2);
            await dialog.PointerAsync("move", rows.X, rows.Y);
            Frame hot = await FrameAsync(view, list.SurfaceId);
            Assert.True(hot.FrameSeq > first.FrameSeq);

            Assert.Empty(Popups(await dialog.ClickAsync(rows.X, rows.Y), dialog.EditorId)!);
            Assert.Equal(("Rows", 3), (await dialog.TextAsync("axis"), await dialog.TracksAsync()));

            // Nothing of it went to the session that opened the form.
            Assert.False(await owner.SeesNotificationAsync("surface/popups", TimeSpan.FromMilliseconds(300)));
            Assert.DoesNotContain(owner.Frames, f => Frame.Decode(f).DocumentId == (uint)list.SurfaceId);

            await dialog.ClickAsync("cancel");
            Assert.False(await ClosedAsync(view));
        }
    }

    /// <summary>The images editor of ImageListForm's imageList1 with an SVG added and selected (its tint box is for one), and its surface's height.</summary>
    private async Task<(Dialog Dialog, int SurfaceHeight)> OpenImagesAsync(TestClient client, int documentId)
    {
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "imageList1" }, name = "Images" });
        Dialog dialog = new(this, client, opened.GetProperty("editorDocumentId").GetInt32());
        await dialog.ClickOpeningFileAsync("add", Path.Combine(_sample.Directory, "tint.svg"));  // Add: the Open dialog
        Assert.True(await dialog.ReadAsync(d => Dialog.Named(d, "tint").Enabled));
        return (dialog, opened.GetProperty("size").GetProperty("height").GetInt32());
    }

    private void WriteSvg()
        => File.WriteAllText(Path.Combine(_sample.Directory, "tint.svg"), """<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16"><path d="M2 2 H14 V14 Z" fill="currentColor"/></svg>""");

    /// <summary>Opens the tint box's list by its button and returns it.</summary>
    private static async Task<Popup> DropTintAsync(Dialog dialog)
    {
        Rectangle box = await dialog.BoundsAsync("tint");
        Popup list = Assert.Single(Popups(await dialog.ClickAsync(box.Right - 8, box.Y + (box.Height / 2)), dialog.EditorId)!);
        Assert.True(await dialog.DroppedAsync("tint"));
        return list;
    }

    private static Task<bool> OpenAsync(Dialog dialog) => UiThread.Current.InvokeAsync(() => Application.OpenForms.Cast<Form>().Any(f => f.Modal && !f.IsDisposed && f.Text == "Images Collection Editor"));

    /// <summary>
    ///  winforms-nt's popups are the process's: a list is closed by something that is not an input of its editor
    ///  (another editor's press, code, a timer) while the page still draws it. A press on its place was meant for the
    ///  list: it is not given to the dialog's control under it (the tint list covers OK). Both ways it can happen:
    ///  the press is on its way when the list closes (the look just before the press finds it gone), and the list
    ///  closed before and the page was told, but had not applied that when the pointer was pressed. The page says
    ///  which change of the popups it had applied (<c>popupsVersion</c>): a press made on the older one is
    ///  swallowed however long it took to arrive, and one made on the newer one is a click at once. The release of a
    ///  swallowed press is not given either.
    /// </summary>
    [Fact]
    public async Task APressOnAListThatClosedBehindThePagesBack_IsNotAClickOnWhatItCovered()
    {
        WriteSvg();
        (TestClient client, int documentId, _) = await OpenAsync("ImageListForm");
        await using (client)
        {
            (Dialog dialog, _) = await OpenImagesAsync(client, documentId);
            Rectangle ok = await dialog.BoundsAsync("ok");
            Point onOk = new(ok.X + (ok.Width / 2), ok.Y + (ok.Height / 2));

            // The press arrives while the UI thread is busy, and the list closes before the press has its turn. The
            // page does not say what it had applied: it is taken to show what it was last told.
            Popup list = await DropTintAsync(dialog);
            Assert.True(list.Bounds.Contains(onOk), $"{list} must cover OK at {onOk}");
            Task closing = UiThread.Current.InvokeAsync(() =>
            {
                Thread.Sleep(700);
                ((ComboBox)Dialog.Named(Application.OpenForms.Cast<Form>().Last(f => f.Modal && !f.IsDisposed), "tint")).DroppedDown = false;
            });
            await Task.Delay(100);
            List<JsonElement> pressed = await dialog.PointerAsync("down", onOk.X, onOk.Y);
            await closing;
            Assert.Empty(Popups(pressed, dialog.EditorId)!);
            Assert.Null(Popups(await dialog.PointerAsync("up", onOk.X, onOk.Y), dialog.EditorId));
            Assert.False(await client.SeesNotificationAsync("editor/closed", TimeSpan.FromMilliseconds(300)));
            Assert.True(await OpenAsync(dialog));

            // The list closes by code and the page is told at once. A press made while the page still drew the list
            // says the list's change, and is swallowed, also long after (no allowance of time: the number decides).
            Rectangle tint = await dialog.BoundsAsync("tint");
            List<JsonElement> dropped = await dialog.ClickAsync(tint.Right - 8, tint.Y + (tint.Height / 2));
            list = Assert.Single(Popups(dropped, dialog.EditorId)!);
            int withList = PopupsVersion(dropped);
            client.Notifications.Clear();
            await UiThread.Current.InvokeAsync(() => ((ComboBox)Dialog.Named(Application.OpenForms.Cast<Form>().Last(f => f.Modal && !f.IsDisposed), "tint")).DroppedDown = false);
            JsonElement told = await client.WaitForNotificationAsync("surface/popups");
            Assert.Equal((dialog.EditorId, 0), (Params(told).GetProperty("documentId").GetInt32(), Params(told).GetProperty("popups").GetArrayLength()));
            int withoutList = Params(told).GetProperty("version").GetInt32();
            Assert.True(withoutList > withList, $"{withoutList} must be after {withList}");
            await Task.Delay(400);
            dialog.PopupsVersion = withList;
            await dialog.ClickAsync(onOk.X, onOk.Y);
            Assert.False(await client.SeesNotificationAsync("editor/closed", TimeSpan.FromMilliseconds(300)));
            Assert.True(await OpenAsync(dialog));

            // A press beside the list's place is given whatever the page had applied: only what the press is on counts.
            Rectangle name = await dialog.BoundsAsync("images");
            Assert.False(list.Bounds.Contains(new Point(name.X + 4, name.Y + 4)));
            await dialog.ClickAsync(name.X + 4, name.Y + 4);
            Assert.True(await OpenAsync(dialog));

            // Made on what the page shows now, the click on OK is one (the image added is written), with no wait.
            dialog.PopupsVersion = withoutList;
            await dialog.ClickAsync(onOk.X, onOk.Y);
            Assert.True(await ClosedAsync(client));
        }
    }

    /// <summary>
    ///  The scroll bar of a list is dragged beyond the list's edge: the press is the list's, and the moves and the
    ///  release that follow it stay the list's wherever the pointer is (below the list, beside it, over the dialog),
    ///  so the dialog gets nothing of them and the list stays open. winforms-nt gives up a thumb that is released
    ///  outside its list (the list is where it was); one released inside has scrolled the list.
    /// </summary>
    [Fact]
    public async Task AListsScrollBar_IsDraggedBeyondTheListsEdge()
    {
        WriteSvg();
        (TestClient client, int documentId, _) = await OpenAsync("ImageListForm");
        await using (client)
        {
            (Dialog dialog, _) = await OpenImagesAsync(client, documentId);
            Popup list = await DropTintAsync(dialog);
            int most = await dialog.ReadAsync(d => ((ComboBox)Dialog.Named(d, "tint")).MaxDropDownItems);
            int row = (list.Height - 2) / most;
            DesignDocument editor = _server.Documents.Find(dialog.EditorId)!;
            Task<bool?> HeldByTheListAsync() => UiThread.Current.InvokeAsync(() => editor.PointerWindow is null ? (bool?)null : editor.PointerWindow == editor.Popups.Single().Window);

            // The thumb is in the upper part of the thin bar near the list's right edge: pressed, dragged down past the
            // list's lower edge and on to the dialog's Remove button, and released there.
            int barX = list.X + list.Width - 9, barY = list.Y + 40;
            Rectangle remove = await dialog.BoundsAsync("remove");
            Point away = new(remove.X + (remove.Width / 2), remove.Y + (remove.Height / 2));
            Assert.False(list.Bounds.Contains(away));
            Assert.Null(Popups(await dialog.PointerAsync("down", barX, barY), dialog.EditorId));
            Assert.True(await HeldByTheListAsync());
            foreach (Point at in new[] { new Point(barX, barY + 30), new Point(barX, list.Y + list.Height + 40), new Point(barX - 100, list.Y + list.Height + 40), away })
            {
                Assert.Null(Popups(await dialog.PointerAsync("move", at.X, at.Y), dialog.EditorId));
                Assert.True(await HeldByTheListAsync());
            }

            Assert.Null(Popups(await dialog.PointerAsync("up", away.X, away.Y), dialog.EditorId));
            Assert.Null(await HeldByTheListAsync());
            Assert.True(await dialog.DroppedAsync("tint"));
            Assert.Equal(1, await dialog.ReadAsync(d => ((ListBox)Dialog.Named(d, "images")).Items.Count));

            // Dragged again and released inside the list, at the bar's lower end: the list is at its end.
            Assert.Null(Popups(await dialog.PointerAsync("down", barX, barY), dialog.EditorId));
            for (int step = 1; step <= 6; step++)
            {
                Assert.Null(Popups(await dialog.PointerAsync("move", barX, barY + ((list.Y + list.Height - 6 - barY) * step / 6)), dialog.EditorId));
            }

            Assert.Null(Popups(await dialog.PointerAsync("up", barX, list.Y + list.Height - 6), dialog.EditorId));
            Assert.True(await dialog.DroppedAsync("tint"));
            await SaveScreenshotAsync(dialog.EditorId, "-bar-dragged");
            Point last = new(list.X + 30, list.Y + 1 + (row * (most - 1)) + (row / 2));
            Assert.Empty(Popups(await dialog.ClickAsync(last.X, last.Y), dialog.EditorId)!);
            Assert.Equal(ImageResourceDialog.Tints[^1], await dialog.TextAsync("tint"));

            await CallAsync(client, "document/close", new { documentId = dialog.EditorId });
            Assert.False(await ClosedAsync(client));
        }
    }

    /// <summary>
    ///  The view that shows an editor ends with a list open (the IDE's tool window is closed): nothing of the list is
    ///  streamed or kept for a session that is gone, what the list does afterwards fails nobody, and the session that
    ///  opened the form goes on.
    /// </summary>
    [Fact]
    public async Task AViewThatEndsWithAListOpen_LeavesNothingBehind()
    {
        (TestClient owner, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (owner)
        {
            int editorId;
            TestClient view = await TestClient.ConnectAsync(_server.Port, Token);
            await using (view)
            {
                await view.RequestAsync(TestClient.InitializeJson);
                await CallAsync(view, "document/attach", new { documentId });
                Dialog dialog = await OpenStylesAsync(view, documentId);
                editorId = dialog.EditorId;
                Popup list = await DropShowAsync(dialog);
                await FrameAsync(view, list.SurfaceId);
            }

            // The list closes and opens again by code, with nobody to tell.
            static ComboBox Axis() => (ComboBox)Dialog.Named(Application.OpenForms.Cast<Form>().Last(f => f.Modal && !f.IsDisposed), "axis");
            await Task.Delay(300);
            await UiThread.Current.InvokeAsync(() => Axis().DroppedDown = false);
            await Task.Delay(200);
            await UiThread.Current.InvokeAsync(() => Axis().DroppedDown = true);
            DesignDocument editor = _server.Documents.Find(editorId)!;
            DateTime until = DateTime.UtcNow.AddSeconds(10);
            while (await UiThread.Current.InvokeAsync(() => editor.Popups.Count + editor.PopupsSent.Count) != 0 && DateTime.UtcNow < until)
            {
                await Task.Delay(50);
            }

            Assert.Equal(0, await UiThread.Current.InvokeAsync(() => editor.Popups.Count + editor.PopupsSent.Count));

            // The session that opened the form was told nothing of it, and works: it selects, and closes the form
            // with the dialog that was left open over it.
            Assert.DoesNotContain(owner.Notifications, n => n.GetProperty("method").GetString() == "surface/popups");
            await SelectAsync(owner, documentId, Table);
            await CallAsync(owner, "document/close", new { documentId });
            await UiThread.Current.InvokeAsync(() => { });
            Assert.DoesNotContain(UiThread.Current.Platform.Windows, w => w.Options.Kind == System.Windows.Forms.Platform.PlatformWindowKind.Popup && w.Visible);
        }
    }

    private static IEnumerable<Control> Descendants(Control parent) => parent.Controls.Cast<Control>().SelectMany(c => Descendants(c).Prepend(c));

    private static PropertyGrid Grid(Form dialog) => Descendants(dialog).OfType<PropertyGrid>().First();

    /// <summary>
    ///  The groups editor of ListGroupsForm's produceList (winforms-nt's collection editor) with the list of the first
    ///  group's HeaderAlignment dropped down by F4 in its property grid: the dialog and the list.
    /// </summary>
    private async Task<(Dialog Dialog, Popup List)> DropGridValueAsync(TestClient client, int documentId, double dpr = 1)
    {
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "produceList" }, name = "Groups" });
        Dialog dialog = new(this, client, opened.GetProperty("editorDocumentId").GetInt32());
        await CallAsync(client, "viewport/set", new { documentId = dialog.EditorId, zoom = 1.0, dpr, scrollX = 0, scrollY = 0, width = 700, height = 500 });
        static GridItem? Find(GridItem item, string label) => item.Label == label ? item : item.GridItems.Cast<GridItem>().Select(i => Find(i, label)).FirstOrDefault(i => i is not null);

        // The first group's HeaderAlignment row, with the keyboard in the grid.
        string before = await dialog.ReadAsync(d =>
        {
            PropertyGrid grid = Grid(d);
            GridItem root = grid.SelectedGridItem!;
            while (root.Parent is not null)
            {
                root = root.Parent;
            }

            GridItem row = Find(root, "HeaderAlignment") ?? throw new InvalidOperationException("No HeaderAlignment row.");
            grid.Focus();
            grid.SelectedGridItem = row;
            return Convert.ToString(row.Value)!;
        });
        Assert.Equal("Left", before);
        Popup list = Assert.Single(Popups(await dialog.KeyAsync("F4"), dialog.EditorId)!);
        return (dialog, list);
    }

    private static Task<int> ModalFormsAsync() => UiThread.Current.InvokeAsync(() => Application.OpenForms.Cast<Form>().Count(f => f.Modal && !f.IsDisposed));

    private static Task<int> VisiblePopupWindowsAsync() => UiThread.Current.InvokeAsync(() => UiThread.Current.Platform.Windows.Count(w => w.Options.Kind == System.Windows.Forms.Platform.PlatformWindowKind.Popup && w.Visible));

    /// <summary>
    ///  A popup that takes the keyboard: the property grid of winforms-nt's collection editor (the groups of
    ///  ListGroupsForm's produceList) drops the list of an enumeration's values down with F4, in a loop of its own
    ///  that ends when the list closes: the key that opened it is answered all the same. The list is a popup surface
    ///  of the dialog like a combo box's, sharp from its first frame on a dense screen (a device pixel ratio of 2);
    ///  Escape goes to it and closes it, and the dialog stays open.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ThePropertyGridsDropDown_InACollectionEditor_IsAPopupThatTakesTheKeys(int dpr)
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            (Dialog dialog, Popup list) = await DropGridValueAsync(client, documentId, dpr);
            Assert.InRange(list.Height, 20, 200);

            // One announcement, and its first frame is the whole list at the screen's scale.
            Assert.Single(client.Notifications, n => n.GetProperty("method").GetString() == "surface/popups");
            Frame frame = await FrameAsync(client, list.SurfaceId);
            Assert.True(frame.Flags.HasFlag(FrameFlags.FullFrame));
            Assert.Equal((float)dpr, frame.Scale);
            FrameRect rect = Assert.Single(frame.Rects);
            Assert.Equal((list.Width * dpr, list.Height * dpr), (rect.Width, rect.Height));
            await SaveScreenshotAsync(dialog.EditorId, "-grid");

            // Escape is the list's: it closes, the value is as it was, the dialog is open.
            Assert.Empty(Popups(await dialog.KeyAsync("Escape"), dialog.EditorId)!);
            Assert.False(await client.SeesNotificationAsync("editor/closed", TimeSpan.FromMilliseconds(300)));
            Assert.Equal("Left", await dialog.ReadAsync(d => Convert.ToString(Grid(d).SelectedGridItem!.Value)!));

            await CallAsync(client, "document/close", new { documentId = dialog.EditorId });
            Assert.False(await ClosedAsync(client));
        }
    }

    /// <summary>
    ///  The editor is closed, and the session ends, while the property grid's list is open (the key that opened it
    ///  has not returned on the UI thread: the grid's loop runs inside it): the loop ends, the dialog's ShowDialog
    ///  returns, no popup window and no dialog is left, and the closed editor is told as not committed.
    /// </summary>
    [Fact]
    public async Task ClosingTheEditor_AndEndingTheSession_WhileThePropertyGridsListIsOpen_LeaveNothingBehind()
    {
        async Task GoneAsync()
        {
            DateTime until = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < until && (await ModalFormsAsync() != 0 || await VisiblePopupWindowsAsync() != 0))
            {
                await Task.Delay(50);
            }

            Assert.Equal((0, 0), (await ModalFormsAsync(), await VisiblePopupWindowsAsync()));
        }

        // document/close of the editor with the list open.
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            string original = Text(documentId);
            (Dialog dialog, _) = await DropGridValueAsync(client, documentId);
            Assert.Equal((1, 1), (await ModalFormsAsync(), await VisiblePopupWindowsAsync()));
            await CallAsync(client, "document/close", new { documentId = dialog.EditorId });
            Assert.False(await ClosedAsync(client));
            await GoneAsync();
            Assert.Equal(original, Text(documentId));

            // The session goes on: the editor opens again, and its list too.
            (dialog, _) = await DropGridValueAsync(client, documentId);
            Assert.Equal((1, 1), (await ModalFormsAsync(), await VisiblePopupWindowsAsync()));
        }

        // The session ended with the list open.
        await GoneAsync();
    }
}
