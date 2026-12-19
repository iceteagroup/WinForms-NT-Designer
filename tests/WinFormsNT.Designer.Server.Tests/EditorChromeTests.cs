// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Text.Json;
using System.Windows.Forms;
using System.Windows.Forms.Design;
using System.Windows.Forms.Platform;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  An editor's own frame: the page draws none around a streamed editor, so a dialog editor is moved by the
///  caption its form draws and closed by that caption's own button. The server tells whoever shows the editor which
///  parts of its surface move it (drag adorners of the editor, <c>glyphs/update</c> with the editor's id) when the
///  viewport is set; a dialog's pixels keep the transparency of its corners; a drop-down editor has no caption and
///  nothing is told for it.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class EditorChromeTests : FormServerTests
{
    private sealed record Region(string Id, string Kind, string? Axis, string Look, bool HasMenu, Rectangle Bounds);

    /// <summary>The adorners of the <c>glyphs/update</c> notifications that name <paramref name="editorId"/>, or null when none was sent.</summary>
    private static Region[]? Regions(IEnumerable<JsonElement> notifications, int editorId)
    {
        JsonElement[] sent = [.. notifications.Where(n => n.GetProperty("method").GetString() == "glyphs/update" && Params(n).GetProperty("documentId").GetInt32() == editorId)];
        if (sent.Length == 0)
        {
            return null;
        }

        JsonElement last = Params(sent[^1]);
        Assert.Equal(0, last.GetProperty("glyphs").GetArrayLength());
        return [.. last.GetProperty("adorners").EnumerateArray().Select(a =>
        {
            JsonElement r = a.GetProperty("rect");
            return new Region(
                a.GetProperty("id").GetString()!,
                a.GetProperty("kind").GetString()!,
                a.TryGetProperty("drag", out JsonElement drag) ? drag.GetProperty("axis").GetString() : null,
                a.GetProperty("look").GetString()!,
                a.GetProperty("hasMenu").GetBoolean(),
                new Rectangle(r.GetProperty("x").GetInt32(), r.GetProperty("y").GetInt32(), r.GetProperty("width").GetInt32(), r.GetProperty("height").GetInt32()));
        })];
    }

    private async Task<(int EditorId, Size Size, Region[]? Regions)> OpenAsync(TestClient client, int documentId, string component, string property, double dpr = 1)
    {
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { component }, name = property });
        int editorId = opened.GetProperty("editorDocumentId").GetInt32();
        Size size = new(opened.GetProperty("size").GetProperty("width").GetInt32(), opened.GetProperty("size").GetProperty("height").GetInt32());
        client.Notifications.Clear();

        // As the page does once it shows the editor: the caption is told before this is answered.
        await CallAsync(client, "viewport/set", new { documentId = editorId, zoom = 1.0, dpr, scrollX = 0, scrollY = 0, width = size.Width, height = size.Height });
        return (editorId, size, Regions(client.Notifications, editorId));
    }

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

    private async Task ClickAsync(TestClient client, int editorId, int x, int y)
    {
        foreach (string kind in new[] { "down", "up" })
        {
            await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x, y }, button = "left", modifiers = new { ctrl = false, shift = false, alt = false, meta = false }, clickCount = 1 });
        }
    }

    /// <summary>
    ///  The Font dialog: its caption is told as drag adorners that move freely and draw nothing, a band at the top of
    ///  the surface that is the caption winforms-nt answers for, and that leaves the caption's own close button out;
    ///  a click on that button cancels the editor as the client's close does, and nothing is written.
    /// </summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public async Task ADialogEditor_TellsItsCaptionAsDragAdorners_AndItsOwnCloseButtonCancelsIt(double dpr)
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            string text = Text(documentId);

            // The regions are of the surface in design units: the same at any pixel ratio.
            (int editorId, Size size, Region[]? told) = await OpenAsync(client, documentId, "titleLabel", "Font", dpr);
            Region[] regions = Assert.IsType<Region[]>(told);
            Assert.NotEmpty(regions);
            Assert.All(regions, r => Assert.Equal(("drag", "both", "none", false), (r.Kind, r.Axis, r.Look, r.HasMenu)));
            Assert.Equal([.. Enumerable.Range(0, regions.Length).Select(i => $"{DocumentHost.CaptionAdornerId}:{i}")], regions.Select(r => r.Id));

            // A band at the top, most of the dialog's width, no higher than a caption.
            Rectangle band = regions.Select(r => r.Bounds).Aggregate(Rectangle.Union);
            Assert.InRange(band.Top, 0, 12);
            Assert.InRange(band.Height, 16, 48);
            Assert.InRange(band.Width, size.Width / 2, size.Width);
            Assert.True(new Rectangle(Point.Empty, size).Contains(band));

            await AssertExactlyTheCaptionAsync(editorId, size, regions);

            // The dialog's own close button, its only one, is between the caption and the frame's right edge (the
            // frame is as far from the right edge as the caption is from the left, in any theme): not a part that
            // moves the dialog, and a click on it closes the dialog without a value.
            Point close = new((band.Right + size.Width - band.Left) / 2, band.Top + (band.Height / 2));
            Assert.DoesNotContain(regions, r => r.Bounds.Contains(close));
            Assert.True(close.X >= band.Right, $"The close button at {close} is not right of the caption {band}.");
            client.Notifications.Clear();
            await ClickAsync(client, editorId, close.X, close.Y);
            JsonElement closed = Params(await client.WaitForNotificationAsync("editor/closed"));
            Assert.Equal((editorId, false), (closed.GetProperty("editorDocumentId").GetInt32(), closed.GetProperty("committed").GetBoolean()));
            Assert.Equal(text, Text(documentId));
            Assert.Null(_server.Documents.Find(editorId));
        }
    }

    /// <summary>
    ///  A dialog's frames keep the transparency of its own border's corners (the page shows what is behind them),
    ///  also at a device pixel ratio of 2; inside the dialog every pixel is opaque.
    /// </summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public async Task ADialogEditorsFrame_IsTransparentOutsideItsOwnBorder(double dpr)
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            (int editorId, Size size, _) = await OpenAsync(client, documentId, "titleLabel", "Font", dpr);
            Frame frame;
            do
            {
                frame = await FrameAsync(client, editorId);
            }
            while ((frame.Flags & FrameFlags.FullFrame) == 0 || frame.ViewportWidth != (int)Math.Ceiling(size.Width * dpr));

            byte[] rgba = Pixels(frame);
            byte Alpha(int x, int y) => rgba[(((y * frame.ViewportWidth) + x) * 4) + 3];

            // Where winforms-nt says a corner is not the window's (a theme with a margin around a rounded frame), it
            // is transparent; a theme whose frame fills the window (the classic one) paints its corners.
            foreach (Point corner in new[] { Point.Empty, new Point(size.Width - 1, 0), new Point(0, size.Height - 1), new Point(size.Width - 1, size.Height - 1) })
            {
                if (await UiThread.Current.InvokeAsync(() => _server.Documents.Find(editorId)!.Window.HitTest(corner)) == PlatformHitTest.Transparent)
                {
                    Assert.Equal(0, Alpha(corner.X == 0 ? 0 : frame.ViewportWidth - 1, corner.Y == 0 ? 0 : frame.ViewportHeight - 1));
                }
            }

            Assert.Equal(255, Alpha(frame.ViewportWidth / 2, frame.ViewportHeight / 2));
            Assert.Equal(255, Alpha(frame.ViewportWidth / 2, (int)(20 * dpr)));
            await CallAsync(client, "document/close", new { documentId = editorId });
            Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
        }
    }

    /// <summary>A drop-down editor (a color's) has no caption: nothing that moves it is told, and its frames are opaque.</summary>
    [Fact]
    public async Task ADropDownEditor_HasNoCaption_AndItsFrameIsOpaque()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            (int editorId, Size size, Region[]? told) = await OpenAsync(client, documentId, "titleLabel", "BackColor");
            Assert.Null(told);
            Frame frame;
            do
            {
                frame = await FrameAsync(client, editorId);
            }
            while ((frame.Flags & FrameFlags.FullFrame) == 0);

            byte[] rgba = Pixels(frame);
            Assert.Equal(size.Width * size.Height * 4, rgba.Length);
            for (int i = 3; i < rgba.Length; i += 4)
            {
                Assert.Equal(255, rgba[i]);
            }

            await CallAsync(client, "document/close", new { documentId = editorId });
            Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
        }
    }

    /// <summary>The regions are exactly what winforms-nt answers as the caption: every point of a region, and no point around one.</summary>
    private async Task AssertExactlyTheCaptionAsync(int editorId, Size size, Region[] regions)
    {
        int bottom = regions.Max(r => r.Bounds.Bottom);
        (int inside, int outside) = await UiThread.Current.InvokeAsync(() =>
        {
            DesignWindow window = _server.Documents.Find(editorId)!.Window;
            int wrongIn = 0, wrongOut = 0;
            for (int y = 0; y < Math.Min(size.Height, bottom + 8); y++)
            {
                for (int x = 0; x < size.Width; x++)
                {
                    bool caption = window.HitTest(new Point(x, y)) == PlatformHitTest.Caption;
                    bool told = regions.Any(r => r.Bounds.Contains(x, y));
                    wrongIn += told && !caption ? 1 : 0;
                    wrongOut += caption && !told ? 1 : 0;
                }
            }

            return (wrongIn, wrongOut);
        });
        Assert.Equal((0, 0), (inside, outside));
    }

    /// <summary>The first point of the window's top that winforms-nt answers with <paramref name="part"/>, a little inside it.</summary>
    private Task<Point> PartAsync(int editorId, PlatformHitTest part) => UiThread.Current.InvokeAsync(() =>
    {
        DesignWindow window = _server.Documents.Find(editorId)!.Window;
        for (int y = 0; y < 60; y++)
        {
            for (int x = 0; x < window.Bounds.Width; x++)
            {
                if (window.HitTest(new Point(x, y)) == part)
                {
                    return new Point(x + 5, y + 5);
                }
            }
        }

        throw new InvalidOperationException($"The window has no {part}.");
    });

    private static (int Id, Size Size)? SizeChanged(IEnumerable<JsonElement> notifications)
        => notifications.Where(n => n.GetProperty("method").GetString() == "surface/sizeChanged").Select(n => Params(n))
            .Select(p => ((int, Size)?)(p.GetProperty("documentId").GetInt32(), new Size(p.GetProperty("width").GetInt32(), p.GetProperty("height").GetInt32()))).LastOrDefault();

    /// <summary>
    ///  A sizable dialog with an icon and a maximize button (as the usual collection editor; winforms-nt's own editor
    ///  dialogs have neither since its design assembly, so a test editor shows one): the caption is told around the
    ///  icon and left of the buttons. Its own maximize button works: the dialog fills the design
    ///  area of the page that shows the document, whoever shows it is told the new size and then the caption again,
    ///  and frames of that size follow; the same button restores it to the size and the caption it had.
    /// </summary>
    [Fact]
    public async Task ASizableDialog_MaximizedByItsOwnButton_FillsTheDesignArea_AndItsCaptionIsToldAgain()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            await WithPaddingEditorAsync<SizableDialogEditor>(documentId, () => MaximizeAndRestoreAsync(client, documentId));
        }
    }

    private async Task MaximizeAndRestoreAsync(TestClient client, int documentId)
    {
        {
            string text = Text(documentId);

            // The page's design area: 900 by 600 CSS pixels (a fraction of a pixel is not the dialog's).
            await CallAsync(client, "viewport/set", new { documentId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width = 900.5, height = 600 });
            (int editorId, Size size, Region[]? told) = await OpenAsync(client, documentId, "titleLabel", "Padding");
            Region[] regions = Assert.IsType<Region[]>(told);
            await AssertExactlyTheCaptionAsync(editorId, size, regions);

            // The icon is not the caption: on the caption's middle row there is a part left of it and one right of it.
            Rectangle band = regions.Select(r => r.Bounds).Aggregate(Rectangle.Union);
            int middle = band.Top + (band.Height / 2);
            Rectangle[] onMiddle = [.. regions.Select(r => r.Bounds).Where(r => r.Top <= middle && r.Bottom > middle).OrderBy(r => r.Left)];
            Assert.Equal(2, onMiddle.Length);
            Assert.InRange(onMiddle[1].Left - onMiddle[0].Right, 8, 40);

            // Maximize: the size first, then the caption of the larger window.
            Point maximize = await PartAsync(editorId, PlatformHitTest.MaximizeButton);
            Assert.DoesNotContain(regions, r => r.Bounds.Contains(maximize));
            client.Notifications.Clear();
            await ClickAsync(client, editorId, maximize.X, maximize.Y);
            List<JsonElement> sent = [.. client.Notifications];
            Size filled = new(900, 600);
            Assert.Equal((editorId, filled), SizeChanged(sent));
            Assert.True(sent.FindLastIndex(n => n.GetProperty("method").GetString() == "surface/sizeChanged") < sent.FindLastIndex(n => n.GetProperty("method").GetString() == "glyphs/update"));
            Region[] wide = Assert.IsType<Region[]>(Regions(sent, editorId));
            await AssertExactlyTheCaptionAsync(editorId, filled, wide);
            Assert.True(wide.Max(r => r.Bounds.Right) > size.Width);
            Assert.Equal((FormWindowState.Maximized, filled), await UiThread.Current.InvokeAsync(() => (_server.Documents.Find(editorId)!.Form.WindowState, _server.Documents.Find(editorId)!.Form.Size)));

            // As the page does on a new size: the viewport, and a whole frame of that size comes.
            await CallAsync(client, "viewport/set", new { documentId = editorId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width = filled.Width, height = filled.Height });
            Frame frame;
            do
            {
                frame = await FrameAsync(client, editorId);
            }
            while ((frame.Flags & FrameFlags.FullFrame) == 0 || frame.ViewportWidth != filled.Width || frame.ViewportHeight != filled.Height);

            // An input that changes neither the size nor the state tells nothing again.
            client.Notifications.Clear();
            await ClickAsync(client, editorId, filled.Width / 2, filled.Height / 2);
            Assert.Null(Regions(client.Notifications, editorId));
            Assert.Null(SizeChanged(client.Notifications));

            // The same button restores: the size and the caption it had.
            Point restore = await PartAsync(editorId, PlatformHitTest.MaximizeButton);
            client.Notifications.Clear();
            await ClickAsync(client, editorId, restore.X, restore.Y);
            Assert.Equal((editorId, size), SizeChanged(client.Notifications));
            Assert.Equal(regions.Select(r => r.Bounds), Assert.IsType<Region[]>(Regions(client.Notifications, editorId)).Select(r => r.Bounds));
            Assert.Equal((FormWindowState.Normal, size), await UiThread.Current.InvokeAsync(() => (_server.Documents.Find(editorId)!.Form.WindowState, _server.Documents.Find(editorId)!.Form.Size)));

            await CallAsync(client, "document/close", new { documentId = editorId });
            Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Equal(text, Text(documentId));
        }
    }

    /// <summary>A modal editor with a sizable dialog that has an icon and a maximize button, of a collection editor's size.</summary>
    private sealed class SizableDialogEditor : UITypeEditor
    {
        public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;

        public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
        {
            IWindowsFormsEditorService service = (IWindowsFormsEditorService)provider.GetService(typeof(IWindowsFormsEditorService))!;
            using Form form = new()
            {
                Text = "Padding Editor",
                FormBorderStyle = FormBorderStyle.Sizable,
                MinimizeBox = false,
                MaximizeBox = true,
                ShowIcon = true,
                ClientSize = new Size(491, 334),
                StartPosition = FormStartPosition.Manual,
            };
            form.MinimumSize = form.Size;
            form.Controls.Add(new Button { Name = "ok", Text = "OK", DialogResult = DialogResult.OK, Bounds = new Rectangle(323, 299, 75, 23), Anchor = AnchorStyles.Right | AnchorStyles.Bottom });
            return service.ShowDialog(form) == DialogResult.OK ? new Padding(5) : value;
        }
    }

    /// <summary>A drop-down style editor that shows a dialog all the same: a fixed dialog with a caption and an OK button.</summary>
    private sealed class DialogFromADropDownEditor : UITypeEditor
    {
        public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.DropDown;

        public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
        {
            IWindowsFormsEditorService service = (IWindowsFormsEditorService)provider.GetService(typeof(IWindowsFormsEditorService))!;
            using Form form = new() { Text = "Spacing", FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ClientSize = new Size(240, 120), StartPosition = FormStartPosition.Manual };
            Button ok = new() { Name = "ok", Text = "OK", DialogResult = DialogResult.OK, Bounds = new Rectangle(150, 80, 75, 25) };
            form.Controls.Add(ok);
            return service.ShowDialog(form) == DialogResult.OK ? new Padding(7) : value;
        }
    }

    /// <summary>A modal editor whose form has no border and no caption: a label, an OK button, bare surface around them.</summary>
    private sealed class BorderlessModalEditor : UITypeEditor
    {
        public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;

        public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
        {
            IWindowsFormsEditorService service = (IWindowsFormsEditorService)provider.GetService(typeof(IWindowsFormsEditorService))!;
            using Form form = new() { FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(200, 100), StartPosition = FormStartPosition.Manual };
            form.Controls.Add(new Label { Name = "note", Text = "Spacing", Bounds = new Rectangle(10, 10, 100, 20) });
            form.Controls.Add(new Button { Name = "ok", Text = "OK", DialogResult = DialogResult.OK, Bounds = new Rectangle(110, 60, 80, 30) });
            return service.ShowDialog(form) == DialogResult.OK ? new Padding(9) : value;
        }
    }

    /// <summary>
    ///  Gives one property of one component an editor: a provider of that instance alone, so nothing of it is seen
    ///  by the other tests of the process (the audit and the sweep list every type's editors).
    /// </summary>
    private sealed class EditorOfOneProperty(TypeDescriptionProvider parent, string property, Type editor) : TypeDescriptionProvider(parent)
    {
        public override ICustomTypeDescriptor GetTypeDescriptor(Type objectType, object? instance)
            => new Descriptor(base.GetTypeDescriptor(objectType, instance)!, property, editor);

        private sealed class Descriptor(ICustomTypeDescriptor parent, string property, Type editor) : CustomTypeDescriptor(parent)
        {
            public override PropertyDescriptorCollection GetProperties() => With(base.GetProperties());

            public override PropertyDescriptorCollection GetProperties(Attribute[]? attributes) => With(base.GetProperties(attributes));

            private PropertyDescriptorCollection With(PropertyDescriptorCollection properties)
                => new([.. properties.Cast<PropertyDescriptor>().Select(p => p.Name == property
                    ? TypeDescriptor.CreateProperty(p.ComponentType, p, new EditorAttribute(editor, typeof(UITypeEditor)))
                    : p)]);
        }
    }

    /// <summary>For the time of <paramref name="test"/>, the Padding of the design's titleLabel is edited with <typeparamref name="T"/>.</summary>
    private async Task WithPaddingEditorAsync<T>(int documentId, Func<Task> test)
        where T : UITypeEditor
    {
        (object label, TypeDescriptionProvider provider) = await UiThread.Current.InvokeAsync(() =>
        {
            object component = _server.Documents.Find(documentId)!.File!.Design!.Find("titleLabel")!;
            EditorOfOneProperty added = new(TypeDescriptor.GetProvider(component), "Padding", typeof(T));
            TypeDescriptor.AddProvider(added, component);
            return (component, (TypeDescriptionProvider)added);
        });
        try
        {
            await test();
        }
        finally
        {
            await UiThread.Current.InvokeAsync(() => TypeDescriptor.RemoveProvider(provider, label));
        }
    }

    /// <summary>A control of the open dialog on the editor's surface (the dialog's window).</summary>
    private static Task<Rectangle> ControlAsync(string name) => UiThread.Current.InvokeAsync(() =>
    {
        Form dialog = Application.OpenForms.Cast<Form>().Last(f => f.Modal && !f.IsDisposed);
        Control control = dialog.Controls.Find(name, searchAllChildren: true).Single();
        Point corner = control.PointToScreen(Point.Empty);
        return new Rectangle(corner.X - dialog.Location.X, corner.Y - dialog.Location.Y, control.Width, control.Height);
    });

    private static Point Middle(Rectangle r) => new(r.X + (r.Width / 2), r.Y + (r.Height / 2));

    /// <summary>
    ///  The shape is the server's word, not the editor's style: an editor that says DropDown and shows a
    ///  dialog is told as a dialog, with its caption, and its frames keep their transparency; its OK commits.
    /// </summary>
    [Fact]
    public async Task ADropDownStyleEditorThatShowsADialog_IsToldAsADialog_WithItsCaption()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            await WithPaddingEditorAsync<DialogFromADropDownEditor>(documentId, async () =>
            {
                JsonElement properties = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "titleLabel" } });
                Assert.Equal("dropDown", properties.GetProperty("properties").EnumerateArray().Single(i => i.GetProperty("name").GetString() == "Padding").GetProperty("editor").GetString());
                (int editorId, Size size, Region[]? told) = await OpenAsync(client, documentId, "titleLabel", "Padding");
                Region[] regions = Assert.IsType<Region[]>(told);
                Assert.NotEmpty(regions);
                await AssertExactlyTheCaptionAsync(editorId, size, regions);
                Assert.True(await UiThread.Current.InvokeAsync(() => _server.Documents.Find(editorId)!.IsDialog));

                Point ok = Middle(await ControlAsync("ok"));
                Assert.DoesNotContain(regions, r => r.Bounds.Contains(ok));
                await ClickAsync(client, editorId, ok.X, ok.Y);
                Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
                Assert.Contains("this.titleLabel.Padding = new System.Windows.Forms.Padding(7);", Text(documentId), StringComparison.Ordinal);
            });
        }
    }

    /// <summary>
    ///  A modal editor whose form has no caption is still a dialog, and still moved: what moves it is its bare
    ///  surface, everything its controls do not cover, and nothing else; its own button closes it.
    /// </summary>
    [Fact]
    public async Task AModalEditorWithABorderlessForm_IsMovedByItsBareSurface_AndClosedByItsOwnButton()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            await WithPaddingEditorAsync<BorderlessModalEditor>(documentId, async () =>
            {
                JsonElement properties = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "titleLabel" } });
                Assert.Equal("modal", properties.GetProperty("properties").EnumerateArray().Single(i => i.GetProperty("name").GetString() == "Padding").GetProperty("editor").GetString());
                (int editorId, Size size, Region[]? told) = await OpenAsync(client, documentId, "titleLabel", "Padding");
                Assert.Equal(new Size(200, 100), size);
                Region[] regions = Assert.IsType<Region[]>(told);
                Assert.All(regions, r => Assert.Equal(("drag", "both", "none"), (r.Kind, r.Axis, r.Look)));
                Rectangle note = await ControlAsync("note"), ok = await ControlAsync("ok");
                Assert.Equal((new Rectangle(10, 10, 100, 20), new Rectangle(110, 60, 80, 30)), (note, ok));

                // Every point of the window is a control's or moves the dialog, never both.
                for (int y = 0; y < size.Height; y++)
                {
                    for (int x = 0; x < size.Width; x++)
                    {
                        Assert.Equal(!note.Contains(x, y) && !ok.Contains(x, y), regions.Count(r => r.Bounds.Contains(x, y)) == 1);
                        Assert.InRange(regions.Count(r => r.Bounds.Contains(x, y)), 0, 1);
                    }
                }

                await ClickAsync(client, editorId, Middle(ok).X, Middle(ok).Y);
                Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
                Assert.Contains("this.titleLabel.Padding = new System.Windows.Forms.Padding(9);", Text(documentId), StringComparison.Ordinal);
            });
        }
    }

    /// <summary>The pixels of a full frame (RGBA, straight alpha), its rectangles put together.</summary>
    private static byte[] Pixels(Frame frame)
    {
        byte[] rgba = new byte[frame.ViewportWidth * frame.ViewportHeight * 4];
        foreach (FrameRect rect in frame.Rects)
        {
            byte[] pixels = frame.Compression == FrameCompression.Lz4 ? Streaming.FrameCompressor.Decompress(rect.Payload.Span, rect.Width * rect.Height * 4) : rect.Payload.ToArray();
            for (int y = 0; y < rect.Height; y++)
            {
                Buffer.BlockCopy(pixels, y * rect.Width * 4, rgba, ((((rect.Y - frame.ViewportY) + y) * frame.ViewportWidth) + rect.X - frame.ViewportX) * 4, rect.Width * 4);
            }
        }

        return rgba;
    }

    /// <summary>A button's TextAlign and ImageAlign (ContentAlignmentEditor) are marked for the page's alignment drop-down.</summary>
    [Fact]
    public async Task TheStockContentAlignmentEditor_IsMarkedForThePagesDropDown()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement[] items = [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "okButton" } })).GetProperty("properties").EnumerateArray()];
            string? WebEditor(string name) => items.Single(p => p.GetProperty("name").GetString() == name).TryGetProperty("webEditor", out JsonElement e) ? e.GetString() : null;
            Assert.Equal("alignment", WebEditor("TextAlign"));
            Assert.Equal("alignment", WebEditor("ImageAlign"));
            Assert.Equal("anchor", WebEditor("Anchor"));
            Assert.Equal("dock", WebEditor("Dock"));
        }
    }

    /// <summary>Margin and Padding have no editor of their own: the page's drop-down of their four sides.</summary>
    [Fact]
    public async Task PaddingProperties_AreMarkedForThePagesDropDown()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement[] items = [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "okButton" } })).GetProperty("properties").EnumerateArray()];
            JsonElement Item(string name) => items.Single(p => p.GetProperty("name").GetString() == name);
            Assert.Equal("padding", Item("Margin").GetProperty("webEditor").GetString());
            Assert.Equal("padding", Item("Padding").GetProperty("webEditor").GetString());
            Assert.Equal("none", Item("Margin").GetProperty("editor").GetString());
            Assert.False(Item("Text").TryGetProperty("webEditor", out _));
        }
    }
}
