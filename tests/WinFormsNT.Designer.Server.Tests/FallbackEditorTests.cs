// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Server.Mcp;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The fallback editors, on samples/CustomControls' SamplerForm:
///  sampler1 has Markers (a list of plain objects that cannot be replaced, one marker written as a local), Ticks (an
///  array of numbers), Payload (an object without a converter) and Highlight (a nullable color).
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class FallbackEditorTests : FormServerTests
{
    private const string Sampler = "sampler1";

    private protected override SampleProject CreateSample() => SampleProject.CopyCustomControls();

    /// <summary>An open editor surface: its controls by name, clicked and typed into through the surface's input.</summary>
    private sealed class Surface(FallbackEditorTests tests, TestClient client, int editorId, int left, int top)
    {
        public int EditorId => editorId;

        public Task<T> ReadAsync<T>(Func<T> read) => Core.Platform.UiThread.Current.InvokeAsync(read);

        public static Control Named(string name) => Application.OpenForms.Cast<Form>().SelectMany(f => f.Controls.Find(name, searchAllChildren: true)).Last();

        private static Point InForm(Control control, Point point)
        {
            for (Control? c = control; c is not null and not Form; c = c.Parent)
            {
                point.Offset(c.Location);
            }

            return point;
        }

        /// <summary>Clicks the button with this text (a dialog's Add, Remove, OK, Cancel).</summary>
        public async Task ButtonAsync(string text)
        {
            Point point = await EditorControls.Button(text);
            await ClickAtAsync(point.X, point.Y);
        }

        /// <summary>Clicks an item of the dialog's list (a collection editor's members).</summary>
        public async Task ItemAsync(int index)
        {
            Point point = await EditorControls.ListItem(index);
            await ClickAtAsync(point.X, point.Y);
        }

        public async Task ClickAtAsync(int x, int y)
        {
            foreach (string kind in new[] { "down", "up" })
            {
                await tests.CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = left + x, y = top + y }, button = "left", modifiers = new { ctrl = false, shift = false, alt = false, meta = false }, clickCount = 1 });
            }
        }

        /// <summary>Clicks the middle of a control (or <paramref name="at"/>, a point in it).</summary>
        public async Task ClickAsync(string name, Point? at = null)
        {
            Point point = await ReadAsync(() => InForm(Named(name), at ?? new Point(Named(name).Width / 2, Named(name).Height / 2)));
            await ClickAtAsync(point.X, point.Y);
        }

        /// <summary>Presses a key; <paramref name="closes"/> for the key that ends the editor (no surface is left to take its release).</summary>
        public async Task KeyAsync(string key, bool ctrl = false, bool closes = false)
        {
            foreach (string kind in closes ? ["down"] : new[] { "down", "up" })
            {
                await tests.CallAsync(client, "input/key", new { documentId = editorId, kind, key, code = key, modifiers = new { ctrl, shift = false, alt = false, meta = false } });
            }
        }

        public async Task TypeAsync(string text)
        {
            foreach (char c in text)
            {
                await KeyAsync(c == '\n' ? "Enter" : c.ToString());
            }
        }
    }

    private async Task<Surface> OpenEditorAsync(TestClient client, int documentId, string property, string kind, bool dialog = false, string component = Sampler)
    {
        JsonElement item = (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { component } })).GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == property);
        Assert.Equal(kind, item.GetProperty("editor").GetString());
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { component }, name = property });
        int width = opened.GetProperty("size").GetProperty("width").GetInt32(), height = opened.GetProperty("size").GetProperty("height").GetInt32();

        // A dialog's client area is inside its frame, under the caption; a drop-down is the whole surface.
        Point origin = dialog ? await EditorControls.ClientOrigin(width, height) : Point.Empty;
        return new Surface(this, client, opened.GetProperty("editorDocumentId").GetInt32(), origin.X, origin.Y);
    }

    private static async Task<bool> ClosedAsync(TestClient client)
        => Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean();

    private async Task UndoRestoresAsync(TestClient client, int documentId, string original)
    {
        await CallAsync(client, "undo", new { documentId });
        Assert.Equal(original, Text(documentId));
    }

    /// <summary>The editor surface as a PNG in the folder EDITOR_SCREENSHOTS names (nothing when it is not set).</summary>
    private async Task SaveScreenshotAsync(int editorId, string name)
    {
        if (Environment.GetEnvironmentVariable("EDITOR_SCREENSHOTS") is not { Length: > 0 } folder)
        {
            return;
        }

        // The presents queued by the input before have run when the UI thread has been idle for a moment.
        await Task.Delay(500);
        await Core.Platform.UiThread.Current.InvokeAsync(() => { });
        DesignDocument surface = _server.Documents.Find(editorId)!;
        Size size = surface.Pixels.Size;
        byte[] rgba = new byte[size.Width * size.Height * 4];
        surface.Pixels.CopyTo(new Rectangle(Point.Empty, size), rgba);
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, name + ".png"), McpDesigner.Png(rgba, size));
    }

    /// <summary>
    ///  A list of plain objects that cannot be replaced opens the collection editor; Add and OK write the new item as
    ///  a local of InitializeComponent, beside the one the file has, and one Add each (golden file); one undo.
    /// </summary>
    [Fact]
    public async Task APlainList_IsEditedInTheCollectionEditor_AndWrittenAsLocals()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SamplerForm");
        await using (client)
        {
            string original = Text(documentId);
            DesignerFile file = _server.Documents.Find(documentId)!.File!;
            Surface dialog = await OpenEditorAsync(client, documentId, "Markers", "modal", dialog: true);
            await SaveScreenshotAsync(dialog.EditorId, "fallback-plain-list");

            // The first marker's position is changed as the dialog's grid changes it: on the object itself.
            await dialog.ReadAsync(() =>
            {
                object sampler = file.Design!.Find(Sampler)!;
                object marker = ((System.Collections.IList)sampler.GetType().GetProperty("Markers")!.GetValue(sampler)!)[0]!;
                marker.GetType().GetProperty("Position")!.SetValue(marker, 30);
                return true;
            });
            await dialog.ButtonAsync("Add");
            await dialog.ButtonAsync("OK");
            Assert.True(await ClosedAsync(client));
            await AssertGoldenAsync("Fallback_PlainList", documentId);
            string text = Text(documentId);
            Assert.Contains("CustomControls.Marker marker2 = new CustomControls.Marker();", text, StringComparison.Ordinal);
            Assert.Contains("marker1.Position = 30;", text, StringComparison.Ordinal);
            Assert.Contains("this.sampler1.Markers.AddRange(new CustomControls.Marker[] {", text, StringComparison.Ordinal);

            // The design loaded from what was written has both markers.
            Assert.Equal(2, await MarkersAsync(documentId));
            await UndoRestoresAsync(client, documentId, original);
            Assert.Equal(1, await MarkersAsync(documentId));
        }
    }

    /// <summary>Removing an item removes its local and what was set on it; OK without a change, and Cancel, write nothing.</summary>
    [Fact]
    public async Task APlainList_RemovedItemsLoseTheirLocals_AndNoChangeWritesNothing()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SamplerForm");
        await using (client)
        {
            string original = Text(documentId);
            Surface dialog = await OpenEditorAsync(client, documentId, "Markers", "modal", dialog: true);
            await dialog.ButtonAsync("OK");
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));

            // Cancel after the grid changed a marker and one was added: nothing is written, and the list is as it was.
            DesignerFile file = _server.Documents.Find(documentId)!.File!;
            dialog = await OpenEditorAsync(client, documentId, "Markers", "modal", dialog: true);
            await dialog.ReadAsync(() =>
            {
                object sampler = file.Design!.Find(Sampler)!;
                object marker = ((System.Collections.IList)sampler.GetType().GetProperty("Markers")!.GetValue(sampler)!)[0]!;
                marker.GetType().GetProperty("Position")!.SetValue(marker, 30);
                return true;
            });
            await dialog.ButtonAsync("Add");
            await dialog.ButtonAsync("Cancel");
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
            Assert.Equal((1, 10), await dialog.ReadAsync(() =>
            {
                object sampler = file.Design!.Find(Sampler)!;
                System.Collections.IList markers = (System.Collections.IList)sampler.GetType().GetProperty("Markers")!.GetValue(sampler)!;
                return (markers.Count, (int)markers[0]!.GetType().GetProperty("Position")!.GetValue(markers[0])!);
            }));

            dialog = await OpenEditorAsync(client, documentId, "Markers", "modal", dialog: true);
            await dialog.ItemAsync(0);
            await dialog.ButtonAsync("Remove");
            await dialog.ButtonAsync("OK");
            Assert.True(await ClosedAsync(client));
            Assert.DoesNotContain("marker1", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("Markers", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(0, await MarkersAsync(documentId));
            await UndoRestoresAsync(client, documentId, original);
        }
    }

    private async Task<int> MarkersAsync(int documentId)
    {
        DesignerFile file = _server.Documents.Find(documentId)!.File!;
        return await Core.Platform.UiThread.Current.InvokeAsync(() =>
        {
            object sampler = file.Design!.Find(Sampler)!;
            return ((System.Collections.ICollection)sampler.GetType().GetProperty("Markers")!.GetValue(sampler)!).Count;
        });
    }

    /// <summary>
    ///  An array of numbers has winforms-nt's own array editor (its design assembly: an editor winforms-nt has wins
    ///  over the designer's fallback, which edited it as lines of text): a dialog that lists the values, each edited
    ///  as Value in its grid. Add and OK write the new array; one undo. Cancel writes nothing.
    /// </summary>
    [Fact]
    public async Task AnArrayOfNumbers_IsEditedInWinFormsNTsArrayEditor()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SamplerForm");
        await using (client)
        {
            string original = Text(documentId);
            Surface dialog = await OpenEditorAsync(client, documentId, "Ticks", "modal", dialog: true);
            Assert.Equal(2, await EditorControls.ListCount());
            await dialog.ButtonAsync("Add");
            Assert.Equal(3, await EditorControls.ListCount());
            await dialog.ButtonAsync("OK");
            Assert.True(await ClosedAsync(client));
            Assert.Contains("this.sampler1.Ticks = new int[] {10, 20, 0};", Text(documentId), StringComparison.Ordinal);
            await UndoRestoresAsync(client, documentId, original);

            dialog = await OpenEditorAsync(client, documentId, "Ticks", "modal", dialog: true);
            await dialog.ButtonAsync("Add");
            await dialog.ButtonAsync("Cancel");
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A built-in control's array of simple values: a month calendar's bolded dates, in winforms-nt's array editor (as
    ///  above). A date added and OK write the array as constructor calls; one undo.
    /// </summary>
    [Fact]
    public async Task AMonthCalendarsDates_AreEditedInWinFormsNTsArrayEditor()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("SamplerForm");
        await using (client)
        {
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.MonthCalendar", bounds = new { x = 12, y = 70, width = 0, height = 0 }, parentId = root });
            string added = Text(documentId);
            Assert.Contains("this.monthCalendar1 = new System.Windows.Forms.MonthCalendar();", added, StringComparison.Ordinal);
            Surface dialog = await OpenEditorAsync(client, documentId, "BoldedDates", "modal", dialog: true, component: "monthCalendar1");
            Assert.Equal(0, await EditorControls.ListCount());
            await dialog.ButtonAsync("Add");
            await dialog.ButtonAsync("OK");
            Assert.True(await ClosedAsync(client));
            string text = Text(documentId);
            // The date added is DateTime's default (its MinValue), written by its ticks as Visual Studio writes it.
            Assert.Contains("this.monthCalendar1.BoldedDates = new System.DateTime[] {new System.DateTime(((long)(0)))};", text, StringComparison.Ordinal);
            DesignerFile file = _server.Documents.Find(documentId)!.File!;
            Assert.Equal(1, await Core.Platform.UiThread.Current.InvokeAsync(() => ((MonthCalendar)file.Design!.Find("monthCalendar1")!).BoldedDates.Length));
            await UndoRestoresAsync(client, documentId, added);
        }
    }

    /// <summary>
    ///  Deleting a control takes the locals of its plain items with it: their declarations and what was set on them
    ///  (golden file). One undo.
    /// </summary>
    [Fact]
    public async Task ADeletedControl_TakesTheLocalsOfItsPlainItems()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SamplerForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectAsync(client, documentId, Sampler);
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.delete" });
            await AssertGoldenAsync("Delete_PlainListLocals", documentId);
            Assert.DoesNotContain("marker1", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("sampler1", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.undo" });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A copy of a control has plain items of its own: pasted into the same form, the item's local is declared again
    ///  under a new name with what was set on it, and the copy's statement names that one (golden file).
    /// </summary>
    [Fact]
    public async Task ACopiedControl_HasItsOwnPlainItems()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("SamplerForm");
        await using (client)
        {
            string original = Text(documentId);
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { Sampler } });
            await CallAsync(client, "clipboard/paste", new { documentId, parentId = root });
            await AssertGoldenAsync("Paste_PlainListLocals", documentId);
            string text = Text(documentId);
            Assert.Contains("CustomControls.Marker marker2 = new CustomControls.Marker();", text, StringComparison.Ordinal);
            Assert.Contains("marker2.Position = 10;", text, StringComparison.Ordinal);
            Assert.Contains("this.sampler2.Markers.Add(marker2);", text, StringComparison.Ordinal);
            Assert.Contains("this.sampler1.Markers.Add(marker1);", text, StringComparison.Ordinal);
            Assert.Equal(1, await MarkersAsync(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  On an inherited control a list of plain objects has no editor, whether it can be replaced or not: its items
    ///  are locals of the form that fills it, so the base's would be written again here, and D-343's way of writing
    ///  only what a form adds has no code to know the base's items by. A value that is not a list is edited there as
    ///  anywhere, against the base's value: the base sets a highlight, so "(none)" is written as null here,
    ///  and choosing nothing else leaves no statement.
    /// </summary>
    [Fact]
    public async Task OnAnInheritedControl_ListsAreRefused_AndNoneIsWrittenAgainstTheBase()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedSamplerForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement[] properties = [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { Sampler } })).GetProperty("properties").EnumerateArray()];
            foreach (string list in new[] { "Markers", "Extras" })
            {
                Assert.Equal("none", properties.Single(p => p.GetProperty("name").GetString() == list).GetProperty("editor").GetString());
                JsonElement refused = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9950, method = "property/openEditor", @params = new { documentId, componentIds = new[] { Sampler }, name = list } }));
                Assert.Contains("its items are plain objects", refused.GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
            }

            Surface dropDown = await OpenEditorAsync(client, documentId, "Highlight", "dropDown");
            await dropDown.ClickAsync("none");
            Assert.True(await ClosedAsync(client));
            Assert.Contains("this.sampler1.Highlight = null;", Text(documentId), StringComparison.Ordinal);
            await UndoRestoresAsync(client, documentId, original);
        }
    }

    /// <summary>A list the control leaves null cannot be edited: the editor is refused with the reason, and nothing is written.</summary>
    [Fact]
    public async Task AListThatIsNull_IsRefused()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SamplerForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement refused = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9951, method = "property/openEditor", @params = new { documentId, componentIds = new[] { Sampler }, name = "Spare" } }));
            Assert.Contains("is null", refused.GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
            Assert.Equal(original, Text(documentId));

            // A list that can be replaced and has a value is edited in place, as one that cannot.
            Surface dialog = await OpenEditorAsync(client, documentId, "Extras", "modal", dialog: true);
            await dialog.ButtonAsync("Add");
            await dialog.ButtonAsync("OK");
            Assert.True(await ClosedAsync(client));
            Assert.Contains("this.sampler1.Extras.AddRange(new CustomControls.Marker[] {", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("CustomControls.Marker marker2 = new CustomControls.Marker();", Text(documentId), StringComparison.Ordinal);
            await UndoRestoresAsync(client, documentId, original);
        }
    }

    /// <summary>
    ///  An item's creation written by hand stays: the marker created with an initializer keeps it when another is
    ///  added, and only what the editor changed is written after it.
    /// </summary>
    [Fact]
    public async Task AnItemsHandWrittenCreation_IsKept()
    {
        string path = Path.Combine(_sample.Directory, "SamplerForm.Designer.cs");
        string source = File.ReadAllText(path);
        const string Plain = "CustomControls.Marker marker1 = new CustomControls.Marker();";
        const string ByHand = "CustomControls.Marker marker1 = new CustomControls.Marker { Label = \"Start\" };";
        Assert.Contains(Plain, source, StringComparison.Ordinal);
        File.WriteAllText(path, source.Replace(Plain, ByHand, StringComparison.Ordinal));

        (TestClient client, int documentId, _) = await OpenAsync("SamplerForm");
        await using (client)
        {
            Surface dialog = await OpenEditorAsync(client, documentId, "Markers", "modal", dialog: true);
            await dialog.ButtonAsync("Add");
            await dialog.ButtonAsync("OK");
            Assert.True(await ClosedAsync(client));
            Assert.Contains(ByHand, Text(documentId), StringComparison.Ordinal);
            Assert.Contains("CustomControls.Marker marker2 = new CustomControls.Marker();", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(2, await MarkersAsync(documentId));
        }
    }

    /// <summary>
    ///  Editors three built-in properties get from the catalog, each opened and used once. A list control's
    ///  FormatString has winforms-nt's format dialog (found by the name its attribute gives); a domain up-down's Items
    ///  the string collection editor; a rich text box's ToolbarButtons, a list of plain objects that had no editor,
    ///  the collection editor, its items written as locals.
    /// </summary>
    [Fact]
    public async Task BuiltInProperties_OpenTheirCatalogEditors()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("SamplerForm");
        await using (client)
        {
            foreach (string type in new[] { "ListBox", "DomainUpDown", "RichTextBox" })
            {
                await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms." + type, bounds = new { x = 12, y = 70, width = 0, height = 0 }, parentId = root });
            }

            // FormatString: the dialog opens, and Cancel writes nothing.
            string added = Text(documentId);
            Surface format = await OpenEditorAsync(client, documentId, "FormatString", "modal", dialog: true, component: "listBox1");
            await SaveScreenshotAsync(format.EditorId, "builtin-format-string");
            await format.ButtonAsync("Cancel");
            Assert.False(await ClosedAsync(client));
            Assert.Equal(added, Text(documentId));

            // Items of a domain up-down: lines of text; a line typed and OK write the items.
            Surface items = await OpenEditorAsync(client, documentId, "Items", "modal", dialog: true, component: "domainUpDown1");
            await SaveScreenshotAsync(items.EditorId, "builtin-domain-items");
            await items.TypeAsync("Small");
            await items.ButtonAsync("OK");
            Assert.True(await ClosedAsync(client));
            Assert.Contains("this.domainUpDown1.Items.Add", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("\"Small\"", Text(documentId), StringComparison.Ordinal);
            DesignerFile file = _server.Documents.Find(documentId)!.File!;
            Assert.Equal(1, await Core.Platform.UiThread.Current.InvokeAsync(() => ((DomainUpDown)file.Design!.Find("domainUpDown1")!).Items.Count));

            // ToolbarButtons: Add and OK write a local and the collection's statement; the form loads with the button.
            int before = await Core.Platform.UiThread.Current.InvokeAsync(() => ((RichTextBox)file.Design!.Find("richTextBox1")!).ToolbarButtons.Count);
            Surface buttons = await OpenEditorAsync(client, documentId, "ToolbarButtons", "modal", dialog: true, component: "richTextBox1");
            await SaveScreenshotAsync(buttons.EditorId, "builtin-toolbar-buttons");
            await buttons.ButtonAsync("Add");
            await buttons.ButtonAsync("OK");
            Assert.True(await ClosedAsync(client));
            Assert.Matches(@"System\.Windows\.Forms\.RichTextBoxToolbarButton richTextBoxToolbarButton1 = new System\.Windows\.Forms\.RichTextBoxToolbarButton\(\);", Text(documentId));
            Assert.Matches(@"this\.richTextBox1\.ToolbarButtons\.Add(Range)?\(", Text(documentId));
            Assert.Equal(before + 1, await Core.Platform.UiThread.Current.InvokeAsync(() => ((RichTextBox)file.Design!.Find("richTextBox1")!).ToolbarButtons.Count));
        }
    }

    /// <summary>
    ///  An object without a converter takes text in a drop-down: Ctrl+Enter writes the string (golden file), one undo;
    ///  emptied, the property goes back to its default (no statement).
    /// </summary>
    [Fact]
    public async Task AnObject_TakesText()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SamplerForm");
        await using (client)
        {
            string original = Text(documentId);
            Surface dropDown = await OpenEditorAsync(client, documentId, "Payload", "dropDown");
            await dropDown.ClickAsync("text");
            await dropDown.TypeAsync("first");
            await dropDown.KeyAsync("Enter", ctrl: true, closes: true);
            Assert.True(await ClosedAsync(client));
            await AssertGoldenAsync("Fallback_ObjectText", documentId);
            Assert.Contains("this.sampler1.Payload = \"first\";", Text(documentId), StringComparison.Ordinal);

            dropDown = await OpenEditorAsync(client, documentId, "Payload", "dropDown");
            Assert.Equal("first", await dropDown.ReadAsync(() => Surface.Named("text").Text));
            await dropDown.ClickAsync("text");
            await dropDown.KeyAsync("a", ctrl: true);
            await dropDown.KeyAsync("Delete");
            await dropDown.KeyAsync("Enter", ctrl: true, closes: true);
            Assert.True(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            await UndoRestoresAsync(client, documentId, original);
        }
    }

    /// <summary>
    ///  A nullable color has the color editor under a "(none)" row: a color of its list is written (golden file), one
    ///  undo; "(none)" takes the value away.
    /// </summary>
    [Fact]
    public async Task ANullableColor_HasTheColorEditor_WithNone()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SamplerForm");
        await using (client)
        {
            string original = Text(documentId);
            Surface dropDown = await OpenEditorAsync(client, documentId, "Highlight", "dropDown");
            await SaveScreenshotAsync(dropDown.EditorId, "fallback-nullable");
            Assert.Equal(0, await dropDown.ReadAsync(() => ((ListBox)Surface.Named("none")).SelectedIndex));  // no value now: the row is the selected one
            Point point = await dropDown.ReadAsync(() =>
            {
                ListBox list = Descendants(Surface.Named("nullable")).OfType<ListBox>().First(l => l.Visible && l.Items.Count > 1);
                Rectangle row = list.GetItemRectangle(1);
                Point at = new(row.X + row.Width / 2, row.Y + row.Height / 2);
                for (Control? c = list; c is not null and not Form; c = c.Parent)
                {
                    at.Offset(c.Location);
                }

                return at;
            });
            await dropDown.ClickAtAsync(point.X, point.Y);
            Assert.True(await ClosedAsync(client));
            await AssertGoldenAsync("Fallback_Nullable", documentId);
            Assert.Contains("this.sampler1.Highlight = System.Drawing.SystemColors.ActiveCaption;", Text(documentId), StringComparison.Ordinal);

            dropDown = await OpenEditorAsync(client, documentId, "Highlight", "dropDown");
            await dropDown.ClickAsync("none");
            Assert.True(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            await UndoRestoresAsync(client, documentId, original);
        }
    }

    private static IEnumerable<Control> Descendants(Control control)
        => control.Controls.Cast<Control>().SelectMany(c => Descendants(c).Prepend(c));
}
