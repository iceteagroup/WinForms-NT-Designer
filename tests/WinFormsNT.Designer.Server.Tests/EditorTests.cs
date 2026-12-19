// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 6.3: a vendor's property editor (a winforms-nt control streamed as a surface of its own, the only kind that
///  takes input) and its designer's adorners (painted into the glyph layer), from samples/ThirdPartyControl.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed partial class EditorTests : FormServerTests
{
    private static readonly object s_noModifiers = new { ctrl = false, shift = false, alt = false, meta = false };

    private protected override SampleProject CreateSample()
        => SampleProject.Copy("ThirdPartyControl", Path.Combine("App", "App.csproj"), typeof(WinFormsNT.Design.ComponentDesigner).Assembly.Location);

    /// <summary>
    ///  The editor catalog's audit: every browsable property of the toolbox's
    ///  built-in types and of what a form is made of besides (the form, a user control, a tab page, a column header,
    ///  the items of the strips, the columns of a grid), the editor its attribute names and the one the catalog resolves, against the checked-in
    ///  snapshot. Its first section is the list of the editors winforms-nt does not have yet: the snapshot changes
    ///  when one arrives, or when a property gains or loses an editor. With UPDATE_GOLDEN=1 it is written, for review.
    /// </summary>
    [Fact]
    public async Task Audit_MatchesSnapshot()
    {
        string actual = await Core.Platform.UiThread.Current.InvokeAsync(() => EditorCatalog.Audit(EditorCatalog.AuditTypes()));
        string path = Path.Combine(SampleProject.RepoRoot, "tests", "WinFormsNT.Designer.Server.Tests", "Golden", "EditorAudit.txt");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            await File.WriteAllTextAsync(path, actual);
        }

        Assert.True(File.Exists(path), $"{path} is missing; run the tests with UPDATE_GOLDEN=1 and review it.");
        Assert.Equal((await File.ReadAllTextAsync(path)).ReplaceLineEndings("\n"), actual);
    }

    /// <summary>
    ///  A vendor's own type editor is the one its property gets, also when its simple name is that of an editor
    ///  winforms-nt has: Dial.Rim names Vendor.Gauges.ColorEditor, and the catalog must not give it winforms-nt's
    ///  ColorEditor because the names match. Dial.Accent, a color without that attribute's type editor, has the
    ///  vendor's PropertyEditor; a plain color of the dial has winforms-nt's.
    /// </summary>
    [Fact]
    public async Task AVendorsTypeEditor_IsNotReplacedByOneOfTheSameSimpleName()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            DesignerFile file = _server.Documents.Find(documentId)!.File!;
            (string Rim, string RimSource, string Accent, string BackColor) = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                object dial = file.Design!.Find("dial1")!;
                System.ComponentModel.PropertyDescriptorCollection properties = System.ComponentModel.TypeDescriptor.GetProperties(dial);
                ResolvedEditor rim = EditorCatalog.Resolve(dial, properties["Rim"]!);
                return (rim.Editor?.GetType().FullName ?? "", rim.Source.ToString(), EditorCatalog.Resolve(dial, properties["Accent"]!).Source.ToString(),
                    EditorCatalog.Resolve(dial, properties["BackColor"]!).Editor?.GetType().FullName ?? "");
            });
            Assert.Equal("Vendor.Gauges.ColorEditor", Rim);
            Assert.Equal("Type", RimSource);
            Assert.Equal("Vendor", Accent);
            Assert.Equal("System.Drawing.Design.ColorEditor", BackColor);
            JsonElement rimItem = (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "dial1" } })).GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Rim");
            Assert.Equal("dropDown", rimItem.GetProperty("editor").GetString());
        }
    }

    /// <summary>
    ///  A Color whose editor is winforms-nt's ColorEditor is marked for the page's own color picker (webEditor
    ///  "color"); a vendor's editor of a color, by its type (Rim) or as a PropertyEditor (Accent), is not.
    /// </summary>
    [Fact]
    public async Task OnlyTheStockColorEditor_IsMarkedForThePagesColorPicker()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            JsonElement[] items = [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "dial1" } })).GetProperty("properties").EnumerateArray()];
            string? WebEditor(string name) => items.Single(p => p.GetProperty("name").GetString() == name).TryGetProperty("webEditor", out JsonElement e) ? e.GetString() : null;
            Assert.Equal("color", WebEditor("BackColor"));
            Assert.Null(WebEditor("Rim"));
            Assert.Null(WebEditor("Accent"));
            Assert.Equal("dock", WebEditor("Dock"));
            Assert.Equal("anchor", WebEditor("Anchor"));
        }
    }

    [Fact]
    public async Task TheEditor_IsASurface_AndAClickCommitsTheValue()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "dial1" }, name = "Accent" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();
            Assert.NotEqual(documentId, editorId);
            Assert.Equal(140, opened.GetProperty("size").GetProperty("width").GetDouble());
            Assert.Equal(38, opened.GetProperty("size").GetProperty("height").GetDouble());

            // Its frames stream like any document's.
            await CallAsync(client, "viewport/set", new { documentId = editorId, zoom = 1, dpr = 1, scrollX = 0, scrollY = 0, width = 140, height = 38 });
            Frame frame = await NextFrameAsync(client, editorId);
            Assert.Equal(FrameFlags.FullFrame, frame.Flags & FrameFlags.FullFrame);

            // The second swatch (Crimson): a click commits it, one transaction, and the editor closes.
            await PointerAsync(client, editorId, "down", 53, 19);
            await PointerAsync(client, editorId, "up", 53, 19);
            JsonElement closed = Params(await client.WaitForNotificationAsync("editor/closed"));
            Assert.Equal(editorId, closed.GetProperty("editorDocumentId").GetInt32());
            Assert.True(closed.GetProperty("committed").GetBoolean());
            Assert.Contains("this.dial1.Accent = System.Drawing.Color.Crimson;", Text(documentId), StringComparison.Ordinal);

            // Undo takes it back.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.undo" });
            Assert.DoesNotContain("this.dial1.Accent", Text(documentId), StringComparison.Ordinal);

            // The closed editor takes no more input.
            JsonElement error = await client.RequestAsync(Request("input/pointer", new { documentId = editorId, kind = "down", position = new { x = 1, y = 1 }, button = "left", modifiers = s_noModifiers }));
            Assert.True(error.TryGetProperty("error", out _));
        }
    }

    [Fact]
    public async Task DesignSurfaces_TakeNoInput()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            JsonElement pointer = await client.RequestAsync(Request("input/pointer", new { documentId, kind = "down", position = new { x = 20, y = 20 }, button = "left", modifiers = s_noModifiers }));
            Assert.Equal(-32602, pointer.GetProperty("error").GetProperty("code").GetInt32());
            JsonElement key = await client.RequestAsync(Request("input/key", new { documentId, kind = "down", key = "a", code = "KeyA", modifiers = s_noModifiers }));
            Assert.Equal(-32602, key.GetProperty("error").GetProperty("code").GetInt32());
        }
    }

    [Fact]
    public async Task APropertyWithoutAnEditor_IsRefused()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            JsonElement response = await client.RequestAsync(Request("property/openEditor", new { documentId, componentIds = new[] { "dial1" }, name = "Value" }));
            Assert.True(response.TryGetProperty("error", out _));
        }
    }

    [Fact]
    public async Task TheSmartTag_OffersTheEditor()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = "dial1" })).GetProperty("items").EnumerateArray()];
            JsonElement accent = items.Single(i => i.TryGetProperty("property", out JsonElement p) && p.ValueKind == JsonValueKind.Object && p.GetProperty("name").GetString() == "Accent");
            Assert.Equal("dropDown", accent.GetProperty("property").GetProperty("editor").GetString());
            JsonElement value = items.Single(i => i.TryGetProperty("property", out JsonElement p) && p.ValueKind == JsonValueKind.Object && p.GetProperty("name").GetString() == "Value");
            Assert.Equal("none", value.GetProperty("property").GetProperty("editor").GetString());
        }
    }

    [Fact]
    public async Task TheDesignersAdorner_IsPaintedInTheGlyphLayer()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            client.Frames.Clear();
            JsonElement[] glyphs = await SelectAsync(client, documentId, "dial1");
            JsonElement badge = Assert.Single(glyphs, g => g.GetProperty("kind").GetString() == "adorner");
            Assert.Equal("dial1", badge.GetProperty("componentId").GetString());

            // The dial is at (12, 12) in the client area, 64 x 64; the badge at its bottom-right corner, 28 x 16.
            (double x, double y, double w, double h) = Rect(badge);
            (double dx, double dy, _, _) = Rect(Assert.Single(glyphs, g => g.GetProperty("kind").GetString() == "selectionBorder" && g.GetProperty("componentId").GetString() == "dial1"));
            Assert.Equal((28, 16), (w, h));
            Assert.True(x > dx && y > dy, $"badge at {x},{y}, dial border at {dx},{dy}");

            // The layer: a frame of the document flagged GlyphLayer, opaque (the badge) where the adorner is, clear elsewhere.
            Frame layer = await NextFrameAsync(client, documentId, FrameFlags.GlyphLayer);
            FrameRect rect = Assert.Single(layer.Rects);
            Assert.Equal(FrameCompression.Lz4, layer.Compression);
            byte[] rgba = Streaming.FrameCompressor.Decompress(rect.Payload.Span, rect.Width * rect.Height * 4);
            Assert.True(Alpha(rgba, rect.Width, (int)x + 4, (int)y + 4) > 0x80);
            Assert.Equal(0, Alpha(rgba, rect.Width, 1, 1));

            // Without the dial, no adorner: an empty layer clears the client's.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.delete" });
            Frame cleared = await NextFrameAsync(client, documentId, FrameFlags.GlyphLayer);
            Assert.Empty(cleared.Rects);
        }
    }

    /// <summary>
    ///  a hidden page gets no glyph layer either. Shown again, it gets the layer of that moment: the adorners
    ///  that came while it was hidden, or the empty layer that clears the ones that went.
    /// </summary>
    [Fact]
    public async Task AHiddenPage_GetsTheGlyphLayerOfTheMomentItIsShownAgain()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            object shown = new { documentId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width = 800, height = 600 };
            object hidden = new { documentId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width = 0, height = 0 };
            async Task NoLayerAsync()
            {
                await client.SeesNotificationAsync("no/such", TimeSpan.FromMilliseconds(600));
                Assert.DoesNotContain(client.Frames, f => Frame.Decode(f).Flags.HasFlag(FrameFlags.GlyphLayer));
                client.Frames.Clear();
            }

            // Shown: the layer comes, with the dial's adorner (the vendor's designer draws it whatever is selected).
            await CallAsync(client, "viewport/set", shown);
            await SelectAsync(client, documentId, root);
            Assert.Single((await NextFrameAsync(client, documentId, FrameFlags.GlyphLayer)).Rects);
            await NoLayerAsync();

            // The dial is selected while the page is hidden: its adorner is not sent, and is there when the page is shown.
            await CallAsync(client, "viewport/set", hidden);
            JsonElement[] glyphs = await SelectAsync(client, documentId, "dial1");
            Assert.Single(glyphs, g => g.GetProperty("kind").GetString() == "adorner");
            await NoLayerAsync();
            await CallAsync(client, "viewport/set", shown);
            Assert.Single((await NextFrameAsync(client, documentId, FrameFlags.GlyphLayer)).Rects);

            // The dial is deleted while the page is hidden: the layer the page still shows is cleared when it is shown.
            await CallAsync(client, "viewport/set", hidden);
            await NoLayerAsync();
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.delete" });
            await NoLayerAsync();
            await CallAsync(client, "viewport/set", shown);
            Assert.Empty((await NextFrameAsync(client, documentId, FrameFlags.GlyphLayer)).Rects);
        }
    }

    /// <summary>The image dialog of the form's BackgroundImage, open: clicks on its controls by name, typing, and what its controls say.</summary>
    private sealed class ImageDialog(EditorTests tests, TestClient client, int editorId, System.Drawing.Point origin)
    {
        public async Task ClickAsync(string name)
        {
            System.Drawing.Point at = await EditorControls.Named(name);
            await PointerAsync(client, editorId, "down", origin.X + at.X, origin.Y + at.Y);
            await PointerAsync(client, editorId, "up", origin.X + at.X, origin.Y + at.Y);
        }

        /// <summary>Import...: its click opens the Open dialog (in a loop of its own), where the file is chosen.</summary>
        public async Task ImportAsync(string path, string button)
        {
            System.Drawing.Point at = await EditorControls.Named(button);
            await PointerAsync(client, editorId, "down", origin.X + at.X, origin.Y + at.Y);
            Task up = PointerAsync(client, editorId, "up", origin.X + at.X, origin.Y + at.Y);
            await EditorControls.ChooseFileAsync(Path.Combine(tests._sample.Directory, path));
            await up;
        }

        public static Task<T> ReadAsync<T>(Func<System.Windows.Forms.Form, T> read)
            => Core.Platform.UiThread.Current.InvokeAsync(() => read(System.Windows.Forms.Application.OpenForms.Cast<System.Windows.Forms.Form>().Last(f => f.Modal && !f.IsDisposed)));

        public async Task<bool> OkAsync()
        {
            await ClickAsync("ok");
            return Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean();
        }
    }

    private async Task<ImageDialog> OpenImageDialogAsync(TestClient client, int documentId, string root)
    {
        JsonElement item = (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { root } })).GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "BackgroundImage");
        Assert.Equal("modal", item.GetProperty("editor").GetString());
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { root }, name = "BackgroundImage" });
        int editorId = opened.GetProperty("editorDocumentId").GetInt32();
        int width = opened.GetProperty("size").GetProperty("width").GetInt32(), height = opened.GetProperty("size").GetProperty("height").GetInt32();
        System.Drawing.Point origin = await EditorControls.ClientOrigin(width, height);
        await CallAsync(client, "viewport/set", new { documentId = editorId, zoom = 1, dpr = 1, scrollX = 0, scrollY = 0, width, height });
        return new ImageDialog(this, client, editorId, origin);
    }

    /// <summary>
    ///  The image dialog in a project without a Properties folder, on a form without a .resx (this sample's
    ///  application is one, as the first project the sweep was run on): it opens (asking for the project of
    ///  Properties/Resources.resx failed on the missing folder, so no image, icon or background image could be
    ///  edited there), and a local image imported creates the form's .resx, with a byte order mark.
    /// </summary>
    [Fact]
    public async Task TheImageDialog_Opens_WithoutAPropertiesFolder_AndALocalImageCreatesTheResx()
    {
        Assert.False(Directory.Exists(Path.Combine(_sample.Directory, "App", "Properties")));
        string resx = Path.Combine(_sample.Directory, "App", "GaugesForm.resx");
        Assert.False(File.Exists(resx));
        ImageTests.WritePng(Path.Combine(_sample.Directory, "App", "photo.png"));
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            ImageDialog dialog = await OpenImageDialogAsync(client, documentId, root);
            await dialog.ImportAsync(Path.Combine("App", "photo.png"), "localImport");
            Assert.True(await dialog.OkAsync());
            Assert.Contains("this.BackgroundImage = ((System.Drawing.Image)(resources.GetObject(\"$this.BackgroundImage\")));", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "document/save", new { documentId });
            byte[] written = File.ReadAllBytes(resx);
            Assert.Equal([0xEF, 0xBB, 0xBF], written[..3]);
            Assert.Contains("<data name=\"$this.BackgroundImage\" type=\"System.Drawing.Bitmap, System.Drawing\"", File.ReadAllText(resx), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  A project without a resource file, as is usual's picker: the list of the project's resource files
    ///  offers Resource1.resx, and the first import creates it in the project's folder, with its class
    ///  (Resource1.Designer.cs: the root namespace, a property for the image); the code names the class's property,
    ///  and the image shows before the project is built with it. The next dialog lists the file and its image.
    /// </summary>
    [Fact]
    public async Task AProjectWithoutAResourceFile_GetsResource1_OnTheFirstImport()
    {
        string folder = Path.Combine(_sample.Directory, "App");
        ImageTests.WritePng(Path.Combine(folder, "banner.png"));
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            ImageDialog dialog = await OpenImageDialogAsync(client, documentId, root);
            (string[] Files, bool Project, bool Import) offered = await ImageDialog.ReadAsync(d => (((System.Windows.Forms.ComboBox)d.Controls["resourceFile"]!).Items.Cast<string>().ToArray(), d.Controls["project"]!.Enabled, d.Controls["projectImport"]!.Enabled));
            Assert.Equal(["Resource1.resx"], offered.Files);
            Assert.Equal((true, true), (offered.Project, offered.Import));

            await dialog.ImportAsync(Path.Combine("App", "banner.png"), "projectImport");
            Assert.True(await dialog.OkAsync());
            Assert.Contains("this.BackgroundImage = global::App.Resource1.banner;", Text(documentId), StringComparison.Ordinal);

            // Read from the new file's text: nothing is built or saved yet.
            DesignerFile file = _server.Documents.Find(documentId)!.File!;
            Assert.False(File.Exists(Path.Combine(folder, "Resource1.resx")));
            Assert.True(await Core.Platform.UiThread.Current.InvokeAsync(() => ((System.Windows.Forms.Form)file.Design!.Root).BackgroundImage is { Width: 20, Height: 12 }));

            await CallAsync(client, "document/save", new { documentId });
            byte[] resx = File.ReadAllBytes(Path.Combine(folder, "Resource1.resx"));
            Assert.Equal([0xEF, 0xBB, 0xBF], resx[..3]);
            Assert.Contains("<data name=\"banner\" type=\"System.Drawing.Bitmap, System.Drawing\"", File.ReadAllText(Path.Combine(folder, "Resource1.resx")), StringComparison.Ordinal);
            string generated = File.ReadAllText(Path.Combine(folder, "Resource1.Designer.cs"));
            Assert.Contains("namespace App", generated, StringComparison.Ordinal);
            Assert.Contains("internal class Resource1", generated, StringComparison.Ordinal);
            Assert.Contains("new global::System.Resources.ResourceManager(\"App.Resource1\", typeof(Resource1).Assembly);", generated, StringComparison.Ordinal);
            Assert.Contains("internal static System.Drawing.Bitmap banner", generated, StringComparison.Ordinal);

            // The file is one of the project's now: listed, its image selected, and OK without a change writes nothing.
            string text = Text(documentId);
            dialog = await OpenImageDialogAsync(client, documentId, root);
            (string[] Files, string? Selected, bool Project) again = await ImageDialog.ReadAsync(d => (((System.Windows.Forms.ComboBox)d.Controls["resourceFile"]!).Items.Cast<string>().ToArray(), ((System.Windows.Forms.ListBox)d.Controls["names"]!).SelectedItem as string, ((System.Windows.Forms.RadioButton)d.Controls["project"]!).Checked));
            Assert.Equal(["Resource1.resx"], again.Files);
            Assert.Equal(("banner", true), (again.Selected, again.Project));
            Assert.False(await dialog.OkAsync());
            Assert.Equal(text, Text(documentId));

            // One undo takes the statement, the file and its class back.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.undo" });
            Assert.DoesNotContain("this.BackgroundImage", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  A statement that reads a resource class no file of this project stands for (another assembly's resources;
    ///  D-392): nothing can be selected for it, and OK without a choice, on either side of the dialog, keeps the
    ///  statement (it was rewritten to a local resource the form's .resx does not have, or removed). The dialog says
    ///  that the resource is kept.
    /// </summary>
    [Fact]
    public async Task AResourceOfAnotherAssembly_IsKept_WhenNothingElseIsChosen()
    {
        string designer = Path.Combine(_sample.Directory, "App", "GaugesForm.Designer.cs");
        string source = File.ReadAllText(designer);
        const string Anchor = "            this.Name = \"GaugesForm\";";
        Assert.Contains(Anchor, source, StringComparison.Ordinal);
        File.WriteAllText(designer, source.Replace(Anchor, "            this.BackgroundImage = global::Shared.Properties.Resources.logo;" + (source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n") + Anchor, StringComparison.Ordinal));
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string text = Text(documentId);
            Assert.Contains("global::Shared.Properties.Resources.logo", text, StringComparison.Ordinal);

            ImageDialog dialog = await OpenImageDialogAsync(client, documentId, root);
            (bool Project, string Error) shown = await ImageDialog.ReadAsync(d => (((System.Windows.Forms.RadioButton)d.Controls["project"]!).Checked, d.Controls["error"]!.Text));
            Assert.True(shown.Project);
            Assert.Contains("\"logo\" is not in a resource file of this project", shown.Error, StringComparison.Ordinal);
            Assert.False(await dialog.OkAsync());
            Assert.Equal(text, Text(documentId));

            // The local side checked, with no local image to take: nothing is chosen either.
            dialog = await OpenImageDialogAsync(client, documentId, root);
            await dialog.ClickAsync("local");
            Assert.False(await dialog.OkAsync());
            Assert.Equal(text, Text(documentId));
        }
    }

    private static int Alpha(byte[] rgba, int width, int x, int y) => rgba[((y * width) + x) * 4 + 3];

    private static async Task<Frame> NextFrameAsync(TestClient client, int documentId, FrameFlags flag = 0)
    {
        while (true)
        {
            Frame frame = Frame.Decode(await client.ReceiveFrameAsync());
            if (frame.DocumentId == (uint)documentId && (flag == 0 || frame.Flags.HasFlag(flag)))
            {
                return frame;
            }
        }
    }

    private static Task PointerAsync(TestClient client, int documentId, string kind, double x, double y)
        => client.RequestAsync(Request("input/pointer", new { documentId, kind, position = new { x, y }, button = "left", modifiers = s_noModifiers, clickCount = 1 }));

    private static int s_id = 1000;

    private static string Request(string method, object parameters)
        => JsonSerializer.Serialize(new { jsonrpc = "2.0", id = Interlocked.Increment(ref s_id), method, @params = parameters });

    /// <summary>
    ///  The document became read-only while a vendor's editor was open (a debug session began): the value it then
    ///  commits is not written, and the editor closes as cancelled.
    /// </summary>
    [Fact]
    public async Task AValueCommitted_AfterTheDocumentBecameReadOnly_IsNotWritten()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string text = Text(documentId);
            int editorId = (await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "dial1" }, name = "Accent" })).GetProperty("editorDocumentId").GetInt32();
            await CallAsync(client, "viewport/set", new { documentId = editorId, zoom = 1, dpr = 1, scrollX = 0, scrollY = 0, width = 140, height = 38 });
            await CallAsync(client, "document/setReadOnly", new { documentId, readOnly = true, reason = "Read-only while debugging" });

            await PointerAsync(client, editorId, "down", 53, 19);
            await PointerAsync(client, editorId, "up", 53, 19);
            JsonElement closed = Params(await client.WaitForNotificationAsync("editor/closed"));
            Assert.Equal(editorId, closed.GetProperty("editorDocumentId").GetInt32());
            Assert.False(closed.GetProperty("committed").GetBoolean());
            Assert.Equal(text, Text(documentId));
        }
    }
}
