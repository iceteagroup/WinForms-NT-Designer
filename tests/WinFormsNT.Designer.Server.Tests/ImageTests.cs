// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  the image properties' resource chooser. ImageForm: pictureBox1 has a local image (ImageForm.resx), logoButton
///  the project's "logo" (Properties/Resources.resx), plainButton none.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class ImageTests : FormServerTests
{
    private static readonly object s_modifiers = new { ctrl = false, shift = false, alt = false, meta = false };

    /// <summary>The dialog of the property's editor: clicks and typing at points of its 520 x 392 client area.</summary>
    private sealed class Dialog(ImageTests tests, TestClient client, int editorId, int left, int top)
    {
        public async Task ClickAsync(int x, int y)
        {
            foreach (string kind in new[] { "down", "up" })
            {
                await tests.CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = left + x, y = top + y }, button = "left", modifiers = s_modifiers, clickCount = 1 });
            }
        }

        public async Task KeyAsync(string key)
        {
            foreach (string kind in new[] { "down", "up" })
            {
                await tests.CallAsync(client, "input/key", new { documentId = editorId, kind, key, code = key, modifiers = s_modifiers });
            }
        }

        /// <summary>A click whose button opens the Open dialog (in a loop of its own): the file is chosen there.</summary>
        public async Task ClickOpeningFileAsync(int x, int y, string path)
        {
            await tests.CallAsync(client, "input/pointer", new { documentId = editorId, kind = "down", position = new { x = left + x, y = top + y }, button = "left", modifiers = new { ctrl = false, shift = false, alt = false, meta = false }, clickCount = 1 });
            Task up = tests.CallAsync(client, "input/pointer", new { documentId = editorId, kind = "up", position = new { x = left + x, y = top + y }, button = "left", modifiers = new { ctrl = false, shift = false, alt = false, meta = false }, clickCount = 1 });
            await EditorControls.ChooseFileAsync(path);
            await up;
        }

        public async Task TypeAsync(string text)
        {
            foreach (char c in text)
            {
                string code = c == '.' ? "Period" : char.IsDigit(c) ? $"Digit{c}" : $"Key{char.ToUpperInvariant(c)}";
                foreach (string kind in new[] { "down", "up" })
                {
                    await tests.CallAsync(client, "input/key", new { documentId = editorId, kind, key = c.ToString(), code, modifiers = s_modifiers });
                }
            }
        }
    }

    private async Task<Dialog> OpenEditorAsync(TestClient client, int documentId, string component)
    {
        Assert.Equal("modal", (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { component } })).GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Image").GetProperty("editor").GetString());
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { component }, name = "Image" });
        int width = opened.GetProperty("size").GetProperty("width").GetInt32(), height = opened.GetProperty("size").GetProperty("height").GetInt32();
        int left = (width - 520) / 2;
        return new Dialog(this, client, opened.GetProperty("editorDocumentId").GetInt32(), left, height - 392 - left);
    }

    private static async Task CommittedAsync(TestClient client)
        => Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());

    /// <summary>A project image chosen by name in the list: global::Corpus.Properties.Resources.logo (golden file).</summary>
    [Fact]
    public async Task AProjectImage_IsChosenByName()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ImageForm");
        await using (client)
        {
            Dialog dialog = await OpenEditorAsync(client, documentId, "plainButton");
            await dialog.ClickAsync(80, 136);   // "logo", the list's first image
            await dialog.ClickAsync(389, 369);  // OK
            await CommittedAsync(client);
            await AssertGoldenAsync("Image_ProjectByName", documentId);
        }
    }

    /// <summary>Clear removes a local image: the assignment and the .resx element.</summary>
    [Fact]
    public async Task Clear_RemovesALocalImage_FromTheCodeAndTheResx()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ImageForm");
        await using (client)
        {
            Dialog dialog = await OpenEditorAsync(client, documentId, "pictureBox1");
            await dialog.ClickAsync(158, 49);   // Clear
            await dialog.ClickAsync(389, 369);  // OK
            await CommittedAsync(client);
            Assert.DoesNotContain("pictureBox1.Image", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "document/save", new { documentId });
            Assert.DoesNotContain("pictureBox1.Image", File.ReadAllText(Path.Combine(_sample.Directory, "ImageForm.resx")), StringComparison.Ordinal);
        }
    }

    /// <summary>A file imported as a local resource: resources.GetObject in code, the image in the form's .resx (golden file).</summary>
    [Fact]
    public async Task AnImportedLocalImage_GoesToTheFormsResx()
    {
        WritePng(Path.Combine(_sample.Directory, "photo.png"));
        (TestClient client, int documentId, _) = await OpenAsync("ImageForm");
        await using (client)
        {
            Dialog dialog = await OpenEditorAsync(client, documentId, "plainButton");
            await dialog.ClickOpeningFileAsync(72, 49, Path.Combine(_sample.Directory, "photo.png"));  // Import (local): the Open dialog
            await dialog.ClickAsync(389, 369);  // OK
            await CommittedAsync(client);
            await AssertGoldenAsync("Image_LocalImport", documentId);
            await CallAsync(client, "document/save", new { documentId });
            Assert.Contains("<data name=\"plainButton.Image\" type=\"System.Drawing.Bitmap, System.Drawing\" mimetype=\"application/x-microsoft.net.object.bytearray.base64\">", File.ReadAllText(Path.Combine(_sample.Directory, "ImageForm.resx")), StringComparison.Ordinal);
        }
    }

    /// <summary>A file imported into the project's resources: the .resx and its class get it, and the code names it.</summary>
    [Fact]
    public async Task AnImportedProjectImage_GoesToTheProjectsResources_AndItsClass()
    {
        WritePng(Path.Combine(_sample.Directory, "banner.png"));
        (TestClient client, int documentId, _) = await OpenAsync("ImageForm");
        await using (client)
        {
            Dialog dialog = await OpenEditorAsync(client, documentId, "plainButton");
            await dialog.ClickOpeningFileAsync(72, 299, Path.Combine(_sample.Directory, "banner.png"));  // Import (project): the Open dialog
            await dialog.ClickAsync(389, 369);  // OK
            await CommittedAsync(client);
            Assert.Contains("this.plainButton.Image = global::Corpus.Properties.Resources.banner;", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "document/save", new { documentId });
            Assert.Contains("<data name=\"banner\" type=\"System.Drawing.Bitmap, System.Drawing\"", File.ReadAllText(Path.Combine(_sample.Directory, "Properties", "Resources.resx")), StringComparison.Ordinal);
            string generated = File.ReadAllText(Path.Combine(_sample.Directory, "Properties", "Resources.Designer.cs"));
            Assert.Contains("internal static System.Drawing.Bitmap banner", generated, StringComparison.Ordinal);
            Assert.Contains("ResourceManager.GetObject(\"banner\", resourceCulture);", generated, StringComparison.Ordinal);

            // The project still builds with the new property (the generated class is valid C#).
            JsonElement built = await CallAsync(client, "project/build", new { });
            Assert.True(built.GetProperty("succeeded").GetBoolean(), built.GetRawText());
        }
    }

    private const string Svg = """<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16"><path d="M2 2 H14 V14 Z" fill="currentColor"/></svg>""";

    /// <summary>
    ///  An SVG imported as a local resource, tinted Black (the tint list's first color): the .resx keeps the SVG's bytes
    ///  with the tint instruction System.Drawing.Managed writes, and the image loads back as a tinted SvgImage.
    /// </summary>
    [Fact]
    public async Task AnImportedSvg_IsKeptAsSvg_WithItsTint()
    {
        File.WriteAllText(Path.Combine(_sample.Directory, "icon.svg"), Svg);
        (TestClient client, int documentId, _) = await OpenAsync("ImageForm");
        await using (client)
        {
            Dialog dialog = await OpenEditorAsync(client, documentId, "plainButton");
            await dialog.ClickOpeningFileAsync(72, 49, Path.Combine(_sample.Directory, "icon.svg"));  // Import (local): the Open dialog
            await dialog.ClickAsync(380, 331);  // the tint box
            await dialog.KeyAsync("ArrowDown"); // (none) -> Black
            await dialog.ClickAsync(389, 369);  // OK
            await CommittedAsync(client);
            Assert.Contains("this.plainButton.Image = ((System.Drawing.Image)(resources.GetObject(\"plainButton.Image\")));", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "document/save", new { documentId });
            string resx = File.ReadAllText(Path.Combine(_sample.Directory, "ImageForm.resx"));
            string base64 = System.Text.RegularExpressions.Regex.Match(resx, "<data name=\"plainButton.Image\"[^>]*>\\s*<value>([^<]*)</value>").Groups[1].Value;
            string svg = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(string.Concat(base64.Where(c => !char.IsWhiteSpace(c)))));
            Assert.StartsWith("<svg", svg, StringComparison.Ordinal);
            Assert.EndsWith("<?sdm-tint #FF000000?>", svg.TrimEnd(), StringComparison.Ordinal);
        }
    }

    /// <summary>An SVG imported into the project's resources: its class property is an Image (an SvgImage is no Bitmap), and the project builds.</summary>
    [Fact]
    public async Task AnImportedProjectSvg_IsAnImageProperty()
    {
        File.WriteAllText(Path.Combine(_sample.Directory, "vector.svg"), Svg);
        (TestClient client, int documentId, _) = await OpenAsync("ImageForm");
        await using (client)
        {
            Dialog dialog = await OpenEditorAsync(client, documentId, "plainButton");
            await dialog.ClickOpeningFileAsync(72, 299, Path.Combine(_sample.Directory, "vector.svg"));  // Import (project): the Open dialog
            await dialog.ClickAsync(389, 369);  // OK
            await CommittedAsync(client);
            await CallAsync(client, "document/save", new { documentId });
            Assert.Contains("internal static System.Drawing.Image vector", File.ReadAllText(Path.Combine(_sample.Directory, "Properties", "Resources.Designer.cs")), StringComparison.Ordinal);
            JsonElement built = await CallAsync(client, "project/build", new { });
            Assert.True(built.GetProperty("succeeded").GetBoolean(), built.GetRawText());
        }
    }

    /// <summary>
    ///  an ImageList's images. An SVG added in the Images Collection Editor (560 x 380) is one Images.Add
    ///  statement with its bytes in the form's .resx (created: ImageListForm has none), and the list has it after the load.
    /// </summary>
    [Fact]
    public async Task AnImageList_KeepsAnSvg_AsAnImagesAdd()
    {
        File.WriteAllText(Path.Combine(_sample.Directory, "save.svg"), Svg);
        (TestClient client, int documentId, _) = await OpenAsync("ImageListForm");
        await using (client)
        {
            Assert.Equal("modal", (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "imageList1" } })).GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Images").GetProperty("editor").GetString());
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "imageList1" }, name = "Images" });
            int width = opened.GetProperty("size").GetProperty("width").GetInt32(), height = opened.GetProperty("size").GetProperty("height").GetInt32();
            int left = (width - 560) / 2;
            Dialog dialog = new(this, client, opened.GetProperty("editorDocumentId").GetInt32(), left, height - 380 - left);
            await dialog.ClickOpeningFileAsync(47, 301, Path.Combine(_sample.Directory, "save.svg"));  // Add: the Open dialog
            await dialog.ClickAsync(429, 359);  // OK
            await CommittedAsync(client);
            string text = Text(documentId);
            Assert.Contains("this.imageList1.Images.Add(\"save.svg\", ((System.Drawing.Image)(resources.GetObject(\"imageList1.Images0\"))));", text, StringComparison.Ordinal);
            Assert.Contains("System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(ImageListForm));", text, StringComparison.Ordinal);
            Assert.Equal(1, await Core.Platform.UiThread.Current.InvokeAsync(() => ((System.Windows.Forms.ImageList)_server.Documents.Find(documentId)!.File!.Design!.Find("imageList1")!).Images.Count));
            await CallAsync(client, "document/save", new { documentId });
            Assert.Contains("<data name=\"imageList1.Images0\" type=\"System.Drawing.Bitmap, System.Drawing\"", File.ReadAllText(Path.Combine(_sample.Directory, "ImageListForm.resx")), StringComparison.Ordinal);
        }
    }

    /// <summary>The open image picker: a drop-down, a list box named "images" and, without images, a hint under it.</summary>
    private sealed class Picker(ImageTests tests, TestClient client, int editorId)
    {
        public int EditorId => editorId;

        /// <summary>The rows as the list shows them, and the one selected (the current value).</summary>
        public Task<(string[] Rows, int Selected)> RowsAsync()
            => Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                System.Windows.Forms.ListBox list = List();
                return (list.Items.Cast<ImageIndexEditor.Entry>().Select(e => e.Text).ToArray(), list.SelectedIndex);
            });

        /// <summary>The hint under the list, or null when it has none.</summary>
        public Task<string?> HintAsync()
            => Core.Platform.UiThread.Current.InvokeAsync(() => List().Parent!.Controls.Find("hint", searchAllChildren: false).FirstOrDefault()?.Text);

        private static System.Windows.Forms.ListBox List()
            => System.Windows.Forms.Application.OpenForms.Cast<System.Windows.Forms.Form>().SelectMany(f => f.Controls.Find("images", searchAllChildren: true)).OfType<System.Windows.Forms.ListBox>().Last();

        /// <summary>Clicks a row of the list, where the list says it is.</summary>
        public async Task ClickRowAsync(int row)
        {
            System.Drawing.Point at = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                System.Windows.Forms.ListBox list = List();
                System.Drawing.Rectangle item = list.GetItemRectangle(row);
                return new System.Drawing.Point(list.Left + item.X + (item.Width / 2), list.Top + item.Y + (item.Height / 2));
            });
            foreach (string kind in new[] { "down", "up" })
            {
                await tests.CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = at.X, y = at.Y }, button = "left", modifiers = s_modifiers, clickCount = 1 });
            }
        }

        public Task EscapeAsync()
            => tests.CallAsync(client, "input/key", new { documentId = editorId, kind = "down", key = "Escape", code = "Escape", modifiers = s_modifiers });

        /// <summary>The surface's pixel at a point (its three color channels), once what the input before queued is painted.</summary>
        public async Task<byte[]> PixelAsync(int x, int y)
        {
            await Task.Delay(300);
            await Core.Platform.UiThread.Current.InvokeAsync(() => { });
            byte[] rgba = new byte[4];
            tests._server.Documents.Find(editorId)!.Pixels.CopyTo(new System.Drawing.Rectangle(x, y, 1, 1), rgba);
            return rgba[..3];
        }

        /// <summary>The surface as a PNG in the folder EDITOR_SCREENSHOTS names (nothing when it is not set).</summary>
        public async Task ScreenshotAsync(string name)
        {
            if (Environment.GetEnvironmentVariable("EDITOR_SCREENSHOTS") is not { Length: > 0 } folder)
            {
                return;
            }

            await Task.Delay(500);
            await Core.Platform.UiThread.Current.InvokeAsync(() => { });
            DesignDocument surface = tests._server.Documents.Find(editorId)!;
            System.Drawing.Size size = surface.Pixels.Size;
            byte[] rgba = new byte[size.Width * size.Height * 4];
            surface.Pixels.CopyTo(new System.Drawing.Rectangle(System.Drawing.Point.Empty, size), rgba);
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(Path.Combine(folder, name + ".png"), WinFormsNT.Designer.Server.Mcp.McpDesigner.Png(rgba, size));
        }
    }

    private async Task<JsonElement> PropertyAsync(TestClient client, int documentId, string component, string name)
        => (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { component } })).GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == name);

    private async Task<Picker> OpenPickerAsync(TestClient client, int documentId, string component, string property)
    {
        Assert.Equal("dropDown", (await PropertyAsync(client, documentId, component, property)).GetProperty("editor").GetString());
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { component }, name = property });
        return new Picker(this, client, opened.GetProperty("editorDocumentId").GetInt32());
    }

    /// <summary>
    ///  ImageIndexForm: imageList1 has "red.png" and "blue.png"; saveButton has the list and no image. Its ImageIndex
    ///  opens a list of the images by index, each with its picture, then "(none)"; a click on the second writes the
    ///  index (golden file), the grid then paints that image as the value, and one undo takes it back.
    /// </summary>
    [Fact]
    public async Task ImageIndex_ListsTheRelatedImages_AndAClickWritesTheIndex()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ImageIndexForm");
        await using (client)
        {
            string original = Text(documentId);
            Assert.False((await PropertyAsync(client, documentId, "saveButton", "ImageIndex")).TryGetProperty("paintValue", out JsonElement unset) && unset.ValueKind == JsonValueKind.String && unset.GetString()!.Length > 400);
            Picker picker = await OpenPickerAsync(client, documentId, "saveButton", "ImageIndex");
            (string[] rows, int selected) = await picker.RowsAsync();
            Assert.Equal(["0", "1", "(none)"], rows);
            Assert.Equal(2, selected);
            Assert.Null(await picker.HintAsync());

            // The drop-down's frame: the first row shows the red image in its box, the second the blue one.
            byte[] first = await picker.PixelAsync(12, 10), second = await picker.PixelAsync(12, 30);
            Assert.True(first.Max() - first.Min() > 100, string.Join(',', first));
            Assert.True(second.Max() - second.Min() > 100, string.Join(',', second));
            Assert.NotEqual(first, second);
            await picker.ScreenshotAsync("image-index");

            await picker.ClickRowAsync(1);
            await CommittedAsync(client);
            await AssertGoldenAsync("ImageIndex_Set", documentId);
            Assert.Contains("this.saveButton.ImageIndex = 1;", Text(documentId), StringComparison.Ordinal);
            Assert.StartsWith("data:image/png;base64,", (await PropertyAsync(client, documentId, "saveButton", "ImageIndex")).GetProperty("paintValue").GetString(), StringComparison.Ordinal);

            // "(none)" takes the statement away again; each choice is one undo step.
            picker = await OpenPickerAsync(client, documentId, "saveButton", "ImageIndex");
            Assert.Equal(1, (await picker.RowsAsync()).Selected);
            await picker.ClickRowAsync(2);
            await CommittedAsync(client);
            Assert.Equal(original, Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Contains("this.saveButton.ImageIndex = 1;", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  The list is sized as the usual drop-down of a value, by D-432's rule for every drop-down of the grid (D-451's
    ///  own width member was superseded by it): under a value column wider than the rows need, the list is as wide as
    ///  the column; a narrower column, or none (a smart tag), leaves it as wide as its rows need, 160 to 320.
    /// </summary>
    [Theory]
    [InlineData(null, 160)]
    [InlineData(90, 160)]
    [InlineData(188, 188)]
    [InlineData(412, 412)]
    public async Task ImagePicker_IsAsWideAsTheValueColumn(int? dropDownWidth, int expected)
    {
        (TestClient client, int documentId, _) = await OpenAsync("ImageIndexForm");
        await using (client)
        {
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "saveButton" }, name = "ImageIndex", dropDownWidth });
            Picker picker = new(this, client, opened.GetProperty("editorDocumentId").GetInt32());
            Assert.Equal(["0", "1", "(none)"], (await picker.RowsAsync()).Rows);

            // Three short rows (the box, "(none)", the margins) need less than the narrowest of these columns.
            Assert.Equal(expected, opened.GetProperty("size").GetProperty("width").GetInt32());
            Assert.Equal(60, opened.GetProperty("size").GetProperty("height").GetInt32());
            await picker.ScreenshotAsync($"image-index-width-{expected}");
            await picker.EscapeAsync();
        }
    }

    /// <summary>
    ///  openButton names its image by key. ImageKey opens "(none)" and the keys, the current one selected; another key
    ///  is written (golden file). Choosing an index instead removes the key's statement: an image is named one way.
    /// </summary>
    [Fact]
    public async Task ImageKey_ListsTheKeys_AndAnIndexChosenRemovesTheKey()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ImageIndexForm");
        await using (client)
        {
            string original = Text(documentId);
            Picker picker = await OpenPickerAsync(client, documentId, "openButton", "ImageKey");
            (string[] rows, int selected) = await picker.RowsAsync();
            Assert.Equal(["(none)", "red.png", "blue.png"], rows);
            Assert.Equal(1, selected);
            await picker.ScreenshotAsync("image-key");
            await picker.ClickRowAsync(2);
            await CommittedAsync(client);
            await AssertGoldenAsync("ImageKey_Set", documentId);
            Assert.Contains("this.openButton.ImageKey = \"blue.png\";", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // The row of the current value closes the list and writes nothing.
            picker = await OpenPickerAsync(client, documentId, "openButton", "ImageKey");
            await picker.ClickRowAsync(1);
            Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Equal(original, Text(documentId));

            picker = await OpenPickerAsync(client, documentId, "openButton", "ImageIndex");
            await picker.ClickRowAsync(1);
            await CommittedAsync(client);
            Assert.Contains("this.openButton.ImageIndex = 1;", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("openButton.ImageKey", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  Where the image list comes from: a tab page's images are its tab control's; a tree view always names an
    ///  image, so its list has no "(none)"; a label without an image list gets "(none)" alone and a hint, and
    ///  Escape closes the list with nothing written.
    /// </summary>
    [Fact]
    public async Task ImageIndex_FindsTheRelatedList_OrSaysThereIsNone()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ImageIndexForm");
        await using (client)
        {
            string original = Text(documentId);
            Picker picker = await OpenPickerAsync(client, documentId, "tabPage1", "ImageIndex");
            Assert.Equal(["0", "1", "(none)"], (await picker.RowsAsync()).Rows);
            await picker.ClickRowAsync(0);
            await CommittedAsync(client);
            Assert.Contains("this.tabPage1.ImageIndex = 0;", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });

            picker = await OpenPickerAsync(client, documentId, "tabPage1", "ImageKey");
            Assert.Equal(["(none)", "red.png", "blue.png"], (await picker.RowsAsync()).Rows);
            await picker.EscapeAsync();
            Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());

            picker = await OpenPickerAsync(client, documentId, "treeView1", "SelectedImageIndex");
            (string[] rows, int selected) = await picker.RowsAsync();
            Assert.Equal(["0", "1"], rows);
            Assert.Equal(0, selected);
            await picker.ClickRowAsync(1);
            await CommittedAsync(client);
            Assert.Contains("this.treeView1.SelectedImageIndex = 1;", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });

            picker = await OpenPickerAsync(client, documentId, "plainLabel", "ImageIndex");
            (rows, selected) = await picker.RowsAsync();
            Assert.Equal(["(none)"], rows);
            Assert.Equal(0, selected);
            Assert.Equal("Set the ImageList property to choose from its images.", await picker.HintAsync());
            await picker.ScreenshotAsync("image-index-no-list");
            await picker.EscapeAsync();
            Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A list longer than its ten rows scrolls, and only the left button on a row chooses: a right click on a row
    ///  and a click on the scroll bar leave the list open. The keys move the selection and Enter chooses it.
    /// </summary>
    [Fact]
    public async Task ImagePicker_TakesOnlyALeftClickOnARow_AndEnter()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ImageIndexForm");
        await using (client)
        {
            // Twelve more images, on the live list (the picker shows the list as the design has it).
            DesignerFile file = _server.Documents.Find(documentId)!.File!;
            await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                System.Windows.Forms.ImageList images = (System.Windows.Forms.ImageList)file.Design!.Find("imageList1")!;
                for (int i = 0; i < 12; i++)
                {
                    images.Images.Add(new System.Drawing.Bitmap(16, 16));
                }

                return images.Images.Count;
            });

            string original = Text(documentId);
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "saveButton" }, name = "ImageIndex" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();
            int width = opened.GetProperty("size").GetProperty("width").GetInt32();
            Assert.Equal(200, opened.GetProperty("size").GetProperty("height").GetInt32());
            Picker picker = new(this, client, editorId);
            (string[] rows, int selected) = await picker.RowsAsync();
            Assert.Equal(15, rows.Length);
            Assert.Equal(14, selected);
            await picker.ScreenshotAsync("image-index-many");

            // Not a choice: the right button on a row, the left button on the scroll bar.
            foreach (string kind in new[] { "down", "up" })
            {
                await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = 60, y = 30 }, button = "right", modifiers = s_modifiers, clickCount = 1 });
            }

            foreach (string kind in new[] { "down", "up" })
            {
                await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = width - 6, y = 100 }, button = "left", modifiers = s_modifiers, clickCount = 1 });
            }

            Assert.Equal(15, (await picker.RowsAsync()).Rows.Length);
            Assert.Equal(original, Text(documentId));

            // The keys: up from "(none)" to the last image, Enter chooses it.
            await CallAsync(client, "input/key", new { documentId = editorId, kind = "down", key = "ArrowUp", code = "ArrowUp", modifiers = s_modifiers });
            await CallAsync(client, "input/key", new { documentId = editorId, kind = "up", key = "ArrowUp", code = "ArrowUp", modifiers = s_modifiers });
            await CallAsync(client, "input/key", new { documentId = editorId, kind = "down", key = "Enter", code = "Enter", modifiers = s_modifiers });
            await CommittedAsync(client);
            Assert.Contains("this.saveButton.ImageIndex = 13;", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  The picker's choice is a value set as the grid sets one: in a Localizable form (the button's values are in the
    ///  form's .resx) the index goes to the .resx, not to a statement, and "(none)" takes it out again.
    /// </summary>
    [Fact]
    public async Task ImageIndex_OfALocalizedControl_GoesToTheResx()
    {
        string path = Path.Combine(_sample.Directory, "ImageIndexForm.Designer.cs");
        string source = File.ReadAllText(path).ReplaceLineEndings("\n");
        const string First = "            this.saveButton.ImageAlign = ";
        Assert.Contains(First, source, StringComparison.Ordinal);
        File.WriteAllText(path, source.Replace(First, "            resources.ApplyResources(this.saveButton, \"saveButton\");\n" + First, StringComparison.Ordinal));

        (TestClient client, int documentId, _) = await OpenAsync("ImageIndexForm");
        await using (client)
        {
            Picker picker = await OpenPickerAsync(client, documentId, "saveButton", "ImageIndex");
            await picker.ClickRowAsync(1);
            await CommittedAsync(client);
            Assert.DoesNotContain("saveButton.ImageIndex", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "document/save", new { documentId });
            string resx = File.ReadAllText(Path.Combine(_sample.Directory, "ImageIndexForm.resx"));
            Assert.Matches("<data name=\"saveButton.ImageIndex\"[^>]*>\\s*<value>1</value>", resx);
            DesignerFile file = _server.Documents.Find(documentId)!.File!;
            Assert.Equal(1, await Core.Platform.UiThread.Current.InvokeAsync(() => ((System.Windows.Forms.Button)file.Design!.Find("saveButton")!).ImageIndex));

            picker = await OpenPickerAsync(client, documentId, "saveButton", "ImageIndex");
            await picker.ClickRowAsync(2);
            await CommittedAsync(client);
            await CallAsync(client, "document/save", new { documentId });
            Assert.DoesNotContain("saveButton.ImageIndex", File.ReadAllText(Path.Combine(_sample.Directory, "ImageIndexForm.resx")), StringComparison.Ordinal);
            Assert.DoesNotContain("saveButton.ImageIndex", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  an image chosen while a language is shown is that language's. It goes to the culture's file (created
    ///  when missing), not to the neutral .resx; the statement that reads it is the same for every language. Clear
    ///  removes the language's own image; a language that only shows the default language's cannot clear it.
    /// </summary>
    [Fact]
    public async Task AnImageChosenInALanguage_GoesToThatLanguagesFile()
    {
        WritePng(Path.Combine(_sample.Directory, "photo.png"));
        File.Delete(Path.Combine(_sample.Directory, "LocalizedForm.it.resx"));
        (TestClient client, int documentId, string root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = _server.Documents.Find(documentId)!.File!;
            string designer = Text(documentId);
            string neutral = file.ResxText!;
            const string Element = "<data name=\"helloButton.Image\" type=\"System.Drawing.Bitmap, System.Drawing\" mimetype=\"application/x-microsoft.net.object.bytearray.base64\">";
            const string Statement = "this.helloButton.Image = ((System.Drawing.Image)(resources.GetObject(\"helloButton.Image\")));";
            Task LanguageAsync(string language) => CallAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Language", value = language });
            Task<object?> ImageAsync() => Core.Platform.UiThread.Current.InvokeAsync<object?>(() => System.ComponentModel.TypeDescriptor.GetProperties(file.Design!.Find("helloButton")!)["Image"]!.GetValue(file.Design!.Find("helloButton")));
            async Task ImportAsync()
            {
                Dialog dialog = await OpenEditorAsync(client, documentId, "helloButton");
                await dialog.ClickOpeningFileAsync(72, 49, Path.Combine(_sample.Directory, "photo.png"));  // Import (local): the Open dialog
                await dialog.ClickAsync(389, 369);  // OK
            }

            async Task<bool> ClearAsync()
            {
                client.Notifications.RemoveAll(n => n.GetProperty("method").GetString() == "editor/closed");
                Dialog dialog = await OpenEditorAsync(client, documentId, "helloButton");
                await dialog.ClickAsync(158, 49);   // Clear
                await dialog.ClickAsync(389, 369);  // OK
                return Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean();
            }

            // In Italian: the Italian file is created with the image; the neutral file has none.
            await LanguageAsync("it");
            await ImportAsync();
            await CommittedAsync(client);
            Assert.Contains(Statement, Text(documentId), StringComparison.Ordinal);
            Assert.Equal(neutral, file.ResxText);
            Assert.Contains(Element, file.CultureText("it")!, StringComparison.Ordinal);
            Assert.Equal(["helloButton.Image"], Serialization.ResxData.Names(file.CultureText("it")));
            Assert.NotNull(await ImageAsync());

            // The default language shows none; Italian again shows it.
            await LanguageAsync("(Default)");
            Assert.Null(await ImageAsync());
            await LanguageAsync("it");
            Assert.NotNull(await ImageAsync());

            // One undo step for the statement and the file; redo makes both again; a save writes the Italian file.
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(designer, Text(documentId));
            Assert.Null(file.CultureText("it"));
            await CallAsync(client, "redo", new { documentId });
            Assert.Contains(Element, file.CultureText("it")!, StringComparison.Ordinal);
            await CallAsync(client, "document/save", new { documentId });
            Assert.Contains(Element, File.ReadAllText(Path.Combine(_sample.Directory, "LocalizedForm.it.resx")), StringComparison.Ordinal);
            Assert.DoesNotContain("helloButton.Image", File.ReadAllText(Path.Combine(_sample.Directory, "LocalizedForm.resx")), StringComparison.Ordinal);

            // Clear in Italian: its image goes, and the statement with it, since no file has an image left to read.
            Assert.True(await ClearAsync());
            Assert.Empty(Serialization.ResxData.Names(file.CultureText("it")));
            Assert.DoesNotContain("helloButton.Image", Text(documentId), StringComparison.Ordinal);

            // An image of the default language is shown by Italian too; the same image chosen in Italian is no
            // difference and has no element there; Italian cannot clear what the default language gives.
            await LanguageAsync("(Default)");
            await ImportAsync();
            await CommittedAsync(client);
            Assert.Contains(Element, file.ResxText!, StringComparison.Ordinal);
            await LanguageAsync("it");
            Assert.NotNull(await ImageAsync());
            string withImage = Text(documentId);
            string italian = file.CultureText("it")!;
            await ImportAsync();
            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Equal(italian, file.CultureText("it"));
            Assert.False(await ClearAsync());
            Assert.Equal(withImage, Text(documentId));
            Assert.Contains(Element, file.ResxText!, StringComparison.Ordinal);
            Assert.NotNull(await ImageAsync());
            Assert.Contains(_server.Documents.Find(documentId)!.DesignerFaults, d => d.Message == "it shows the default language's Image: switch Language to (Default) to remove it.");
        }
    }

    /// <summary>A 20 x 12 orange PNG, written byte by byte (signature, IHDR, IDAT, IEND).</summary>
    internal static void WritePng(string path)
    {
        const int width = 20, height = 12;
        byte[] raw = new byte[height * (1 + (width * 3))];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int at = (y * (1 + (width * 3))) + 1 + (x * 3);
                (raw[at], raw[at + 1], raw[at + 2]) = (255, 165, 0);
            }
        }

        using MemoryStream compressed = new();
        using (System.IO.Compression.ZLibStream z = new(compressed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(raw);
        }

        using MemoryStream png = new();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] data)
        {
            byte[] length = BitConverter.GetBytes(data.Length);
            Array.Reverse(length);
            byte[] typed = [.. System.Text.Encoding.ASCII.GetBytes(type), .. data];
            byte[] crc = BitConverter.GetBytes(Crc32(typed));
            Array.Reverse(crc);
            png.Write(length);
            png.Write(typed);
            png.Write(crc);
        }

        Chunk("IHDR", [0, 0, 0, width, 0, 0, 0, height, 8, 2, 0, 0, 0]);
        Chunk("IDAT", compressed.ToArray());
        Chunk("IEND", []);
        File.WriteAllBytes(path, png.ToArray());
    }

    /// <summary>The PNG chunks' CRC-32 (ISO 3309).</summary>
    private static uint Crc32(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
            }
        }

        return ~crc;
    }
}
