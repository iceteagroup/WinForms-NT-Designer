// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using System.Windows.Forms.Platform;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Drop-downs open while designing, on the corpus' EditorForm: menuStrip1 with
///  fileMenu (open, save, a separator, exit). While an item of a strip is selected, the drop-downs on the way to it
///  are shown by the strip's designer and streamed as popup surfaces (<c>surface/popups</c>); a press in one finds
///  its items; they close when the selection leaves the strip. Nothing of it is written.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class DropDownTests : FormServerTests
{
    private sealed record Popup(int SurfaceId, double X, double Y, double W, double H);

    private static bool Has(IEnumerable<JsonElement> notifications, string method) => notifications.Any(n => n.GetProperty("method").GetString() == method);

    /// <summary>The popups of the last <c>surface/popups</c> among the notifications.</summary>
    private static Popup[] Popups(IEnumerable<JsonElement> notifications, int documentId)
    {
        JsonElement last = Params(notifications.Last(n => n.GetProperty("method").GetString() == "surface/popups"));
        Assert.Equal(documentId, last.GetProperty("documentId").GetInt32());
        return [.. last.GetProperty("popups").EnumerateArray().Select(p =>
        {
            JsonElement b = p.GetProperty("bounds");
            return new Popup(p.GetProperty("surfaceId").GetInt32(), b.GetProperty("x").GetDouble(), b.GetProperty("y").GetDouble(), b.GetProperty("width").GetDouble(), b.GetProperty("height").GetDouble());
        })];
    }

    /// <summary>Selects, and returns the notifications the selection sent (all of them arrive before its answer).</summary>
    private async Task<List<JsonElement>> SelectedAsync(TestClient client, int documentId, params string[] ids)
    {
        client.Notifications.Clear();
        await CallAsync(client, "selection/set", new { documentId, componentIds = ids });
        return [.. client.Notifications];
    }

    private static (double X, double Y, double W, double H) Border(IEnumerable<JsonElement> notifications, string id)
        => Rect(Params(notifications.Last(n => n.GetProperty("method").GetString() == "glyphs/update")).GetProperty("glyphs").EnumerateArray().First(g => g.GetProperty("id").GetString() == id + ":border"));

    /// <summary>Frames received while another surface's was waited for, by surface.</summary>
    private readonly Dictionary<uint, Queue<Frame>> _passed = [];

    /// <summary>The next frame of a popup surface, acknowledged (frames of other surfaces that come before it are acknowledged and kept for their turn).</summary>
    private async Task<Frame> PopupFrameAsync(TestClient client, int surfaceId)
    {
        if (_passed.TryGetValue((uint)surfaceId, out Queue<Frame>? kept) && kept.TryDequeue(out Frame? earlier))
        {
            return earlier;
        }

        while (true)
        {
            Frame frame = Frame.Decode(await client.ReceiveFrameAsync(TimeSpan.FromSeconds(30)));
            await client.SendAsync($$$"""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":{{{frame.DocumentId}}},"seq":{{{frame.FrameSeq}}}}}""");
            if (frame.DocumentId == (uint)surfaceId)
            {
                return frame;
            }

            if (!_passed.TryGetValue(frame.DocumentId, out Queue<Frame>? queue))
            {
                _passed[frame.DocumentId] = queue = new Queue<Frame>();
            }

            queue.Enqueue(frame);
        }
    }

    /// <summary>The popup windows the design platform has for a document's form, visible ones only.</summary>
    private Task<int> PopupWindowsAsync(int documentId) => UiThread.Current.InvokeAsync(() =>
    {
        DesignDocument document = _server.Documents.Find(documentId)!;
        return DocumentHost.PopupWindows(UiThread.Current.Platform.Windows, document.Window).Count;
    });

    private async Task<bool> CanUndoAsync(TestClient client, int documentId)
        => (await CallAsync(client, "command/status", new { documentId })).GetProperty("states").EnumerateArray().First(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean();

    /// <summary>
    ///  The finding of the step's spike, kept as a test of what the step stands on: winforms-nt shows a designed menu
    ///  item's drop-down in the design platform as a popup window owned by the form's window, renders it, and keeps it
    ///  open with AutoClose off through clicks on the form and other windows coming and going; with AutoClose on a
    ///  click elsewhere closes it; Close closes it either way.
    /// </summary>
    [Fact]
    public async Task ThePlatform_ShowsADropDownAsAPopupWindow_AndKeepsItOpenWithoutAutoClose()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            DesignDocument document = _server.Documents.Find(documentId)!;
            UiThread ui = UiThread.Current;
            await ui.InvokeAsync(() =>
            {
                LoadedDesign design = document.File!.Design!;
                ToolStripMenuItem file = (ToolStripMenuItem)design.Find("fileMenu")!;
                Assert.True(file.Site!.DesignMode);
                List<DesignWindow> created = [];
                void OnCreated(DesignWindow w)
                {
                    if (w.Options.Kind == PlatformWindowKind.Popup)
                    {
                        created.Add(w);
                    }
                }

                ui.Platform.WindowCreated += OnCreated;
                try
                {
                    ToolStripDropDown dropDown = file.DropDown;
                    dropDown.AutoClose = false;
                    file.ShowDropDown();
                    UiThread.DoEvents();

                    // A window of its own: a popup, owned by the form's window, at the drop-down's place under its item, rendered.
                    DesignWindow window = Assert.Single(created);
                    Assert.True(dropDown.Visible);
                    Assert.True(window.Visible);
                    Assert.Equal(PlatformWindowKind.Popup, window.Options.Kind);
                    Assert.Same(document.Window, window.Options.Owner);
                    Assert.Equal(dropDown.Bounds, window.Bounds);
                    Rectangle item = file.Owner!.RectangleToScreen(file.Bounds);
                    Assert.InRange(window.Bounds.X, item.X - 2, item.X + 2);
                    Assert.InRange(window.Bounds.Y, item.Bottom - 4, item.Bottom + 4);
                    Assert.Equal(window.Bounds.Size, window.Inner.Surface!.Size);
                    Assert.Equal([window], DocumentHost.PopupWindows(ui.Platform.Windows, document.Window));

                    // It stays through a click on the form, the form taken to the front, and another window shown and closed.
                    document.Window.Inner.MouseDown(200, 200, MouseButtons.Left, 1);
                    document.Window.Inner.MouseUp(200, 200, MouseButtons.Left);
                    document.Form.Activate();
                    using (Form other = new() { Size = new Size(200, 100) })
                    {
                        other.Show();
                        UiThread.DoEvents();
                        other.Close();
                    }

                    UiThread.DoEvents();
                    Assert.True(dropDown.Visible);
                    Assert.True(window.Visible);

                    // Hiding the item's drop-down is refused while AutoClose is off; Close closes it. Shown again, it is the same window.
                    file.HideDropDown();
                    UiThread.DoEvents();
                    Assert.True(dropDown.Visible);
                    dropDown.Close();
                    UiThread.DoEvents();
                    Assert.False(dropDown.Visible);
                    Assert.False(window.Visible);
                    Assert.Empty(DocumentHost.PopupWindows(ui.Platform.Windows, document.Window));
                    file.ShowDropDown();
                    UiThread.DoEvents();
                    Assert.True(window.Visible);
                    Assert.Single(created);

                    // With AutoClose on (as a drop-down is by default), a click on the form closes it, unless its closing
                    // is cancelled: that is how the strip's designer keeps one open without changing a property of it.
                    dropDown.Close();
                    dropDown.AutoClose = true;
                    file.ShowDropDown();
                    UiThread.DoEvents();
                    Assert.True(dropDown.Visible);
                    bool keep = true;
                    dropDown.Closing += (_, e) => e.Cancel = keep;
                    document.Window.Inner.MouseDown(200, 200, MouseButtons.Left, 1);
                    document.Window.Inner.MouseUp(200, 200, MouseButtons.Left);
                    document.Form.Activate();
                    file.HideDropDown();
                    dropDown.Close();
                    UiThread.DoEvents();
                    Assert.True(dropDown.Visible);
                    Assert.True(window.Visible);
                    keep = false;
                    document.Window.Inner.MouseDown(200, 200, MouseButtons.Left, 1);
                    document.Window.Inner.MouseUp(200, 200, MouseButtons.Left);
                    UiThread.DoEvents();
                    Assert.False(dropDown.Visible);
                }
                finally
                {
                    ui.Platform.WindowCreated -= OnCreated;
                }

                return true;
            });
        }
    }

    [Fact]
    public async Task SelectingAMenuItem_ShowsItsDropDownAsAPopupSurface_AndLeavingTheStripClosesIt()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("EditorForm");
        await using (client)
        {
            string original = Text(documentId);

            // Nothing of the strip is selected: no popup, and the client is told of none.
            List<JsonElement> notified = await SelectedAsync(client, documentId, root);
            Assert.False(Has(notified, "surface/popups"));
            notified = await SelectedAsync(client, documentId, "menuStrip1");
            Assert.False(Has(notified, "surface/popups"));
            Assert.Equal(0, await PopupWindowsAsync(documentId));

            // The File menu selected: its drop-down is open under it, announced before the selection's glyphs.
            notified = await SelectedAsync(client, documentId, "fileMenu");
            Popup popup = Assert.Single(Popups(notified, documentId));
            Assert.True(notified.FindIndex(n => n.GetProperty("method").GetString() == "surface/popups") < notified.FindIndex(n => n.GetProperty("method").GetString() == "glyphs/update"));
            (double x, double y, _, double h) = Border(notified, "fileMenu");
            Assert.InRange(popup.X, x - 2, x + 2);
            Assert.InRange(popup.Y, y + h - 4, y + h + 4);
            Assert.True(popup.W > 100 && popup.H > 60, $"{popup}");
            Assert.NotEqual(documentId, popup.SurfaceId);

            // Its frames carry the surface's id: one full frame of the whole drop-down, with something drawn in it.
            Frame frame = await PopupFrameAsync(client, popup.SurfaceId);
            Assert.True(frame.Flags.HasFlag(FrameFlags.FullFrame));
            Assert.Equal(1f, frame.Scale);
            FrameRect rect = Assert.Single(frame.Rects);
            Assert.Equal((0, 0, (int)popup.W, (int)popup.H), (rect.X, rect.Y, rect.Width, rect.Height));

            // Selecting an item of it keeps it open (the same surface: nothing new is announced) and gives the item a border in it.
            notified = await SelectedAsync(client, documentId, "saveMenuItem");
            Assert.False(Has(notified, "surface/popups"));
            (double sx, double sy, double sw, double sh) = Border(notified, "saveMenuItem");
            Assert.True(sx >= popup.X && sy >= popup.Y && sx + sw <= popup.X + popup.W && sy + sh <= popup.Y + popup.H, $"{(sx, sy, sw, sh)} in {popup}");
            Assert.DoesNotContain(Params(notified.Last(n => n.GetProperty("method").GetString() == "glyphs/update")).GetProperty("glyphs").EnumerateArray(), g => g.GetProperty("kind").GetString() == "grabHandle");
            Assert.Equal(1, await PopupWindowsAsync(documentId));

            // The selection leaves the strip: the drop-down closes, and the client is told of no popups.
            notified = await SelectedAsync(client, documentId, "editorTextBox");
            Assert.Empty(Popups(notified, documentId));
            Assert.Equal(0, await PopupWindowsAsync(documentId));

            // An item of the tool strip opens nothing; a drop-down's item selected from elsewhere (the outline) opens the way to it.
            Assert.False(Has(await SelectedAsync(client, documentId, "newButton"), "surface/popups"));
            notified = await SelectedAsync(client, documentId, "exitMenuItem");
            Popup again = Assert.Single(Popups(notified, documentId));
            Assert.NotEqual(popup.SurfaceId, again.SurfaceId);
            Assert.Equal((popup.X, popup.Y, popup.W, popup.H), (again.X, again.Y, again.W, again.H));
            await PopupFrameAsync(client, again.SurfaceId);

            // Nothing of all this is design: no source change, nothing to undo.
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
            Assert.False(_server.Documents.Find(documentId)!.File!.IsDirty);
        }
    }

    [Fact]
    public async Task APressInAnOpenDropDown_FindsItsItems_AlsoOverTheControlsUnderIt()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("EditorForm");
        await using (client)
        {
            // Where the drop-down will be, the form has its tool strip and its text box.
            Popup popup = Assert.Single(Popups(await SelectedAsync(client, documentId, "fileMenu"), documentId));
            await SelectedAsync(client, documentId, root);
            Assert.Equal("newButton", await HitAsync(client, documentId, popup.X + 20, popup.Y + 8));
            Assert.Equal("editorTextBox", await HitAsync(client, documentId, popup.X + 60, popup.Y + popup.H - 8));

            // Open: its items are found there, by their borders.
            List<JsonElement> notified = await SelectedAsync(client, documentId, "fileMenu");
            popup = Assert.Single(Popups(notified, documentId));
            foreach (string item in new[] { "openMenuItem", "saveMenuItem", "separator1", "exitMenuItem" })
            {
                (double x, double y, double w, double h) = Border(await SelectedAsync(client, documentId, item), item);
                Assert.Equal(item, await HitAsync(client, documentId, x + w / 2, y + h / 2));
                Assert.Equal(item, await HitAsync(client, documentId, x + 1, y + 1));
            }

            // The drop-down's own edge is the item that opens it (a press there does not close it); beside it the form is as before.
            Assert.Equal("fileMenu", await HitAsync(client, documentId, popup.X + popup.W - 0.5, popup.Y + 0.5));
            Assert.Equal("editorTextBox", await HitAsync(client, documentId, popup.X + popup.W + 4, popup.Y + popup.H - 8));

            // A rubber band or a click on the form's item still works: the top-level item under the pointer.
            (double fx, double fy, double fw, double fh) = Border(await SelectedAsync(client, documentId, "fileMenu"), "fileMenu");
            Assert.Equal("fileMenu", await HitAsync(client, documentId, fx + fw / 2, fy + fh / 2));

            // Closed again, the controls under it are found again.
            await SelectedAsync(client, documentId, root);
            Assert.Equal("newButton", await HitAsync(client, documentId, popup.X + 20, popup.Y + 8));
        }
    }

    [Fact]
    public async Task ANestedMenu_OpensBesideItsParent_AndAnEditKeepsTheMenusOpen()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("EditorForm");
        await using (client)
        {
            // The Save item gets a sub-menu with one item (as an IDE sends a changed file).
            string text = Text(documentId);
            string nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            string With(string source, string after, string added) => source.Contains(after, StringComparison.Ordinal) ? source.Replace(after, after + nl + added, StringComparison.Ordinal) : throw new InvalidOperationException(after);
            text = With(text, "            this.exitMenuItem = new System.Windows.Forms.ToolStripMenuItem();", "            this.recentItem = new System.Windows.Forms.ToolStripMenuItem();");
            text = With(text, "            this.saveMenuItem.Name = \"saveMenuItem\";", "            this.saveMenuItem.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] {" + nl + "                        this.recentItem});");
            text = With(text, "            this.exitMenuItem.Text = \"E&xit\";", "            this.recentItem.Name = \"recentItem\";" + nl + "            this.recentItem.Text = \"Recent\";");
            text = With(text, "        private System.Windows.Forms.ToolStripMenuItem exitMenuItem;", "        private System.Windows.Forms.ToolStripMenuItem recentItem;");
            await CallAsync(client, "document/reload", new { documentId, path = Path.Combine(_sample.Directory, "EditorForm.Designer.cs"), text });

            // The nested item selected: both menus on the way to it are open, the parent's first, the child's beside it.
            List<JsonElement> notified = await SelectedAsync(client, documentId, "recentItem");
            Popup[] popups = Popups(notified, documentId);
            Assert.Equal(2, popups.Length);
            (double sx, double sy, _, double sh) = Border(await SelectedAsync(client, documentId, "saveMenuItem"), "saveMenuItem");
            Assert.True(popups[1].X >= popups[0].X + popups[0].W - 8, $"{popups[1]} beside {popups[0]}");
            Assert.InRange(popups[1].Y, sy - 8, sy + sh);
            Assert.True(sx >= popups[0].X);
            await PopupFrameAsync(client, popups[0].SurfaceId);
            await PopupFrameAsync(client, popups[1].SurfaceId);

            // The Save item selected: it has items, so its own menu stays open; the nested item is found in it.
            notified = await SelectedAsync(client, documentId, "recentItem");
            (double rx, double ry, double rw, double rh) = Border(notified, "recentItem");
            Assert.True(rx >= popups[1].X && ry >= popups[1].Y && rx + rw <= popups[1].X + popups[1].W, $"{(rx, ry, rw, rh)} in {popups[1]}");
            Assert.Equal("recentItem", await HitAsync(client, documentId, rx + rw / 2, ry + rh / 2));

            // A sibling without items selected: the sub-menu closes, the parent stays.
            notified = await SelectedAsync(client, documentId, "openMenuItem");
            Popup left = Assert.Single(Popups(notified, documentId));
            Assert.Equal(popups[0].SurfaceId, left.SurfaceId);
            Assert.Equal(1, await PopupWindowsAsync(documentId));

            // An edit reloads the design: the menus on the way to the selection are open again. One that is where it
            // was keeps its surface (the client is told nothing, and gets a full frame of the new window); one whose
            // size changed with the edit is a new surface.
            Popup[] open = Popups(await SelectedAsync(client, documentId, "recentItem"), documentId);
            Assert.Equal(2, open.Length);
            client.Notifications.Clear();
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "recentItem" }, name = "ToolTipText", value = "The files opened last" });
            Assert.False(Has(client.Notifications, "surface/popups"));
            Assert.Equal(2, await PopupWindowsAsync(documentId));
            Frame again = await PopupFrameAsync(client, open[1].SurfaceId);
            while (!again.Flags.HasFlag(FrameFlags.FullFrame))
            {
                again = await PopupFrameAsync(client, open[1].SurfaceId);
            }

            client.Notifications.Clear();
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "recentItem" }, name = "Text", value = "Recent Files, All Of Them" });
            Popup[] reopened = Popups(client.Notifications, documentId);
            Assert.Equal(2, reopened.Length);
            Assert.Equal(open[0].SurfaceId, reopened[0].SurfaceId);
            Assert.NotEqual(open[1].SurfaceId, reopened[1].SurfaceId);
            Assert.True(reopened[1].W > open[1].W);
            Assert.Equal(2, await PopupWindowsAsync(documentId));
            Assert.Contains("this.recentItem.Text = \"Recent Files, All Of Them\";", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("AutoClose", Text(documentId), StringComparison.Ordinal);

            // Undo: again a reload, again the same two menus; then the selection leaves and nothing stays open.
            client.Notifications.Clear();
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(2, Popups(client.Notifications, documentId).Length);
            Assert.Equal(2, await PopupWindowsAsync(documentId));
            Assert.Empty(Popups(await SelectedAsync(client, documentId, root), documentId));
            Assert.Equal(0, await PopupWindowsAsync(documentId));
        }
    }

    /// <summary>
    ///  A drop-down may be a designed component: a context menu strip given to an item as its DropDown. The designer
    ///  opens it like any other and changes no property of it: nothing about it is written with the next edit.
    /// </summary>
    [Fact]
    public async Task ADesignedContextMenuStripAsDropDown_IsOpened_AndNoPropertyOfItIsChangedOrWritten()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("EditorForm");
        await using (client)
        {
            string text = Text(documentId);
            string nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            string With(string source, string after, string added) => source.Contains(after, StringComparison.Ordinal) ? source.Replace(after, after + nl + added, StringComparison.Ordinal) : throw new InvalidOperationException(after);
            text = With(text, "            this.exitMenuItem = new System.Windows.Forms.ToolStripMenuItem();",
                "            this.saveMenu = new System.Windows.Forms.ContextMenuStrip();" + nl + "            this.draftItem = new System.Windows.Forms.ToolStripMenuItem();");
            text = With(text, "            this.saveMenuItem.Name = \"saveMenuItem\";", "            this.saveMenuItem.DropDown = this.saveMenu;");
            text = With(text, "            this.exitMenuItem.Text = \"E&xit\";",
                "            this.saveMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {" + nl + "                        this.draftItem});" + nl + "            this.saveMenu.Name = \"saveMenu\";" + nl
                + "            this.draftItem.Name = \"draftItem\";" + nl + "            this.draftItem.Text = \"Draft\";");
            text = With(text, "        private System.Windows.Forms.ToolStripMenuItem exitMenuItem;",
                "        private System.Windows.Forms.ContextMenuStrip saveMenu;" + nl + "        private System.Windows.Forms.ToolStripMenuItem draftItem;");
            await CallAsync(client, "document/reload", new { documentId, path = Path.Combine(_sample.Directory, "EditorForm.Designer.cs"), text });
            Task<bool> AutoCloseAsync() => UiThread.Current.InvokeAsync(() => ((ToolStripDropDown)_server.Documents.Find(documentId)!.File!.Design!.Find("saveMenu")!).AutoClose);
            Assert.True(await AutoCloseAsync());

            // The context menu strip selected (it is in the tray): it has no place on the form, nothing opens.
            Assert.False(Has(await SelectedAsync(client, documentId, "saveMenu"), "surface/popups"));

            // Its item selected through the menu: File's drop-down and the context menu strip, as Save's, are open.
            List<JsonElement> notified = await SelectedAsync(client, documentId, "draftItem");
            Popup[] popups = Popups(notified, documentId);
            Assert.Equal(2, popups.Length);
            (double x, double y, double w, double h) = Border(notified, "draftItem");
            Assert.True(x >= popups[1].X && y >= popups[1].Y && x + w <= popups[1].X + popups[1].W, $"{(x, y, w, h)} in {popups[1]}");
            Assert.Equal("draftItem", await HitAsync(client, documentId, x + w / 2, y + h / 2));
            Assert.True(await AutoCloseAsync());

            // An edit while it is open: nothing of the drop-down is written.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "draftItem" }, name = "Text", value = "Draft Copy" });
            Assert.Contains("this.draftItem.Text = \"Draft Copy\";", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("AutoClose", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(2, await PopupWindowsAsync(documentId));
            Assert.True(await AutoCloseAsync());

            // The selection leaves: both close, the designed one too.
            Assert.Empty(Popups(await SelectedAsync(client, documentId, root), documentId));
            Assert.Equal(0, await PopupWindowsAsync(documentId));
        }
    }

    /// <summary>What the strip's designer opens for a selection: nothing on a strip that is not shown, in a drop-down as the strip, or for an item that is not shown.</summary>
    [Fact]
    public async Task NothingOpens_ForAStripThatIsNotShown_ADropDownAsTheStrip_OrAnItemThatIsNotShown()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            System.Reflection.MethodInfo openFor = typeof(WinFormsNT.Design.Designers.ToolStripDesigner).GetMethod("OpenFor", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
            await UiThread.Current.InvokeAsync(() =>
            {
                LoadedDesign design = _server.Documents.Find(documentId)!.File!.Design!;
                ToolStrip strip = (ToolStrip)design.Find("menuStrip1")!;
                ToolStripMenuItem file = (ToolStripMenuItem)design.Find("fileMenu")!;
                ToolStripItem open = (ToolStripItem)design.Find("openMenuItem")!;
                string[] For(ToolStrip of, params ToolStripItem[] selected) => [.. ((IReadOnlyList<ToolStripDropDownItem>)openFor.Invoke(null, [of, (IReadOnlyList<ToolStripItem>)selected])!).Select(i => i.Name!)];

                Assert.Equal(["fileMenu"], For(strip, open));
                Assert.Equal(["fileMenu"], For(strip, file, open));
                Assert.Empty(For(strip, (ToolStripItem)design.Find("newButton")!));
                Assert.Empty(For((ToolStrip)design.Find("toolStrip1")!, open));

                // The strip is not shown (as on a tab page that is not the selected one).
                strip.Visible = false;
                Assert.Empty(For(strip, open));
                strip.Visible = true;
                Assert.Equal(["fileMenu"], For(strip, open));

                // An item that is not shown, or below one that is not.
                open.Available = false;
                Assert.Empty(For(strip, open));
                open.Available = true;
                file.Available = false;
                Assert.Empty(For(strip, open));
                Assert.Empty(For(strip, file));
                file.Available = true;

                // A drop-down as the strip (a context menu strip of the tray): it has no place on the form.
                Assert.Empty(For(file.DropDown, open));
                return true;
            });
        }
    }

    [Fact]
    public void APopupsScale_IsTheFormsScale_UnlessItsBitmapWouldBeTooLarge()
    {
        Assert.Equal(1f, DocumentHost.PopupScale(new Size(152, 76), 1f));
        Assert.Equal(16f, DocumentHost.PopupScale(new Size(152, 76), 16f));

        // A long menu at 800% on a screen of two device pixels a pixel: 8 million pixels at most, the same shape.
        Size menu = new(300, 1200);
        float scale = DocumentHost.PopupScale(menu, 16f);
        Assert.True(scale < 16f);
        Assert.InRange((double)menu.Width * scale * menu.Height * scale, DocumentHost.MaxPopupPixels * 0.98, DocumentHost.MaxPopupPixels * 1.001);

        // No side longer than a surface's longest.
        Assert.InRange(DocumentHost.PopupScale(new Size(10, 4000), 8f) * 4000, 0, 16384.5);
        Assert.Equal(2f, DocumentHost.PopupScale(Size.Empty, 2f));
    }

    [Fact]
    public async Task APopupIsRenderedAtTheViewsScale_AndClosingTheDocumentLeavesNoWindow()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        int before = await UiThread.Current.InvokeAsync(() => UiThread.Current.Platform.Windows.Count);
        await using (client)
        {
            Popup popup = Assert.Single(Popups(await SelectedAsync(client, documentId, "fileMenu"), documentId));
            Frame frame = await PopupFrameAsync(client, popup.SurfaceId);
            Assert.Equal(1f, frame.Scale);

            // Zoomed to 200%: the popup's place is in design units and does not change; its pixels are rendered at 2.
            client.Notifications.Clear();
            await CallAsync(client, "viewport/set", new { documentId, zoom = 2, dpr = 1, scrollX = 0, scrollY = 0, width = 800, height = 600 });
            while (frame.Scale != 2f || !frame.Flags.HasFlag(FrameFlags.FullFrame))
            {
                frame = await PopupFrameAsync(client, popup.SurfaceId);
            }

            FrameRect rect = Assert.Single(frame.Rects);
            Assert.Equal(((int)popup.W * 2, (int)popup.H * 2), (rect.Width, rect.Height));
            Assert.False(Has(client.Notifications, "surface/popups"));

            // The window of the form and the drop-down's.
            Assert.Equal(before + 1, await UiThread.Current.InvokeAsync(() => UiThread.Current.Platform.Windows.Count));
            await CallAsync(client, "document/close", new { documentId });
            Assert.Equal(before - 1, await UiThread.Current.InvokeAsync(() => UiThread.Current.Platform.Windows.Count));
        }
    }
}
