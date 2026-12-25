// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The sub-properties of a property, as a property grid edits them: each has the editor of its type, a part's
///  (a split container's Panel1) is the part's own property, and a value changed in place (a button's FlatAppearance)
///  gets its own statement.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class SubPropertyTests : FormServerTests
{
    private static readonly object s_noModifiers = new { ctrl = false, shift = false, alt = false, meta = false };

    /// <summary>A row of the grid by its path (Font.Bold is a child of Font).</summary>
    private static JsonElement Row(JsonElement list, string path)
    {
        static IEnumerable<JsonElement> All(JsonElement items)
            => items.EnumerateArray().SelectMany(i => (i.TryGetProperty("children", out JsonElement c) && c.ValueKind == JsonValueKind.Array ? All(c) : []).Prepend(i));
        return All(list.GetProperty("properties")).Single(i => i.GetProperty("name").GetString() == path);
    }

    private Task<JsonElement> ListAsync(TestClient client, int documentId, string id)
        => CallAsync(client, "property/list", new { documentId, componentIds = new[] { id } });

    private async Task<string> AddAsync(TestClient client, int documentId, string root, string type)
        => (await CallAsync(client, "component/add", new { documentId, toolboxItemId = type, bounds = new { x = 300, y = 10, width = 0, height = 0 }, parentId = root })).GetProperty("componentId").GetString()!;

    /// <summary>A click in the color editor's System list two rows under the current color (Control): ControlDark.</summary>
    private async Task ChooseControlDarkAsync(TestClient client, int documentId, string id, string path)
    {
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { id }, name = path });
        int editorId = opened.GetProperty("editorDocumentId").GetInt32();
        // ControlDark in the System list: found in the editor, not by place (the list's rows differ between versions of winforms-nt).
        System.Drawing.Point at = await EditorControls.ColorItem("ControlDark");
        foreach (string kind in new[] { "down", "up" })
        {
            await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = at.X, y = at.Y }, button = "left", modifiers = s_noModifiers, clickCount = 1 });
        }

        Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
    }

    [Fact]
    public async Task SubProperties_HaveTheEditorsOfTheirTypes_AsInAPropertyGrid()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            // A value changed in place: its colors have the color editor and their swatch.
            JsonElement button = await ListAsync(client, documentId, "okButton");
            foreach (string color in new[] { "FlatAppearance.BorderColor", "FlatAppearance.MouseDownBackColor", "FlatAppearance.MouseOverBackColor" })
            {
                Assert.Equal("dropDown", Row(button, color).GetProperty("editor").GetString());
            }

            // A value its converter creates: the date picker for the range's ends.
            string calendar = await AddAsync(client, documentId, root, "System.Windows.Forms.MonthCalendar");
            JsonElement range = await ListAsync(client, documentId, calendar);
            Assert.Equal("dropDown", Row(range, "SelectionRange.Start").GetProperty("editor").GetString());
            Assert.Equal("dropDown", Row(range, "SelectionRange.End").GetProperty("editor").GetString());

            // None where a property grid has none: an image's Tag.
            string picture = await AddAsync(client, documentId, root, "System.Windows.Forms.PictureBox");
            Assert.Equal("none", Row(await ListAsync(client, documentId, picture), "ErrorImage.Tag").GetProperty("editor").GetString());
        }
    }

    [Fact]
    public async Task APartsRows_HaveThePartsEditors_AndItsFontsParts()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            JsonElement split = await ListAsync(client, documentId, "splitContainer1");
            JsonElement back = Row(split, "Panel1.BackColor");
            Assert.Equal("dropDown", back.GetProperty("editor").GetString());
            Assert.StartsWith("data:image/png;base64,", back.GetProperty("paintValue").GetString(), StringComparison.Ordinal);
            Assert.Equal("modal", Row(split, "Panel1.Font").GetProperty("editor").GetString());
            Assert.Equal("modal", Row(split, "Panel2.BackgroundImage").GetProperty("editor").GetString());
            Assert.Equal("dropDown", Row(split, "Panel2.Cursor").GetProperty("editor").GetString());
            Assert.NotEmpty(Row(split, "Panel1.Font.Bold").GetProperty("standardValues").EnumerateArray());
        }
    }

    [Fact]
    public async Task AValueChangedInPlace_GetsItsOwnStatement_KeptByTheNextLoad_AndReset()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "FlatAppearance.BorderColor", value = "Red" });
            Assert.Contains("this.okButton.FlatAppearance.BorderColor = System.Drawing.Color.Red;", Text(documentId), StringComparison.Ordinal);

            // The design is loaded from the code: the row shows the value.
            JsonElement row = Row(await ListAsync(client, documentId, "okButton"), "FlatAppearance.BorderColor");
            Assert.Equal("Red", row.GetProperty("valueText").GetString());
            Assert.False(row.GetProperty("isDefault").GetBoolean());

            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "okButton" }, name = "FlatAppearance.BorderColor" });
            Assert.DoesNotContain("FlatAppearance", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task APartsProperty_IsThePartsOwn()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "splitContainer1" }, name = "Panel1.BackColor", value = "Red" });
            Assert.Contains("this.splitContainer1.Panel1.BackColor = System.Drawing.Color.Red;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal("Red", Row(await ListAsync(client, documentId, "splitContainer1"), "Panel1.BackColor").GetProperty("valueText").GetString());

            // A part's font: its Bold as a font's (the font is rebuilt and assigned to the part).
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "splitContainer1" }, name = "Panel1.Font.Bold", value = true });
            Assert.Matches(@"this\.splitContainer1\.Panel1\.Font = new System\.Drawing\.Font\(.*System\.Drawing\.FontStyle\.Bold", Text(documentId));

            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "splitContainer1" }, name = "Panel1.BackColor" });
            Assert.DoesNotContain("Panel1.BackColor", Text(documentId), StringComparison.Ordinal);

            // The part selected itself: its property written too (it has no site to report the change).
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "splitContainer1.Panel2" }, name = "ForeColor", value = "Blue" });
            Assert.Contains("this.splitContainer1.Panel2.ForeColor = System.Drawing.Color.Blue;", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "splitContainer1.Panel2" }, name = "ForeColor" });
            Assert.DoesNotContain("Panel2.ForeColor", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>A row under a reference to another component (a context menu): that component's own property, written as its own.</summary>
    [Fact]
    public async Task ARowUnderAReferencedComponent_IsThatComponentsOwn()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ContextMenuForm");
        await using (client)
        {
            Assert.Equal("dropDown", Row(await ListAsync(client, documentId, "notesBox"), "ContextMenuStrip.BackColor").GetProperty("editor").GetString());

            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "notesBox" }, name = "ContextMenuStrip.BackColor", value = "Red" });
            Assert.Contains("this.contextMenu.BackColor = System.Drawing.Color.Red;", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("this.notesBox.ContextMenuStrip.BackColor", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>A reference chosen in its row's list (the grid offers the design's components by name) is written as one.</summary>
    [Fact]
    public async Task AReferenceChosenInItsList_IsWritten()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ContextMenuForm");
        await using (client)
        {
            JsonElement row = Row(await ListAsync(client, documentId, "notesBox"), "ContextMenuStrip");
            Assert.Equal(["(none)", "contextMenu"], row.GetProperty("standardValues").EnumerateArray().Select(v => v.GetString()));

            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "notesBox" }, name = "ContextMenuStrip", value = "(none)" });
            Assert.DoesNotContain("this.notesBox.ContextMenuStrip", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "notesBox" }, name = "ContextMenuStrip", value = "contextMenu" });
            Assert.Contains("this.notesBox.ContextMenuStrip = this.contextMenu;", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>The cell style dialog: its copy of the style changed, then OK (its parts are found by name).</summary>
    private async Task EditCellStyleAsync(TestClient client, int documentId, string id, string path, System.Drawing.Color back)
    {
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { id }, name = path });
        int editorId = opened.GetProperty("editorDocumentId").GetInt32();
        System.Drawing.Point origin = await EditorControls.ClientOrigin(opened.GetProperty("size").GetProperty("width").GetInt32(), opened.GetProperty("size").GetProperty("height").GetInt32());
        await EditorControls.InEditorAsync(form => ((System.Windows.Forms.DataGridViewCellStyle)form.GetType().GetProperty("Style")!.GetValue(form)!).BackColor = back);
        System.Drawing.Point ok = await EditorControls.Part("ok");
        foreach (string kind in new[] { "down", "up" })
        {
            await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = origin.X + ok.X, y = origin.Y + ok.Y }, button = "left", modifiers = s_noModifiers, clickCount = 1 });
        }

        Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
    }

    /// <summary>
    ///  A cell style is written as Visual Studio writes it, a local with its properties: before, its code was
    ///  <c>new DataGridViewCellStyle()</c> and what the dialog set was lost. The next edit keeps the local; a reset
    ///  removes it with the assignment. RowTemplate's style too.
    /// </summary>
    [Fact]
    public async Task ACellStyle_IsWrittenAsALocalWithItsProperties()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            string grid = await AddAsync(client, documentId, root, "System.Windows.Forms.DataGridView");
            Assert.Equal("modal", Row(await ListAsync(client, documentId, grid), "DefaultCellStyle").GetProperty("editor").GetString());
            await EditCellStyleAsync(client, documentId, grid, "DefaultCellStyle", System.Drawing.Color.Red);
            string text = Text(documentId);
            Assert.Contains("System.Windows.Forms.DataGridViewCellStyle dataGridViewCellStyle1 = new System.Windows.Forms.DataGridViewCellStyle();", text, StringComparison.Ordinal);
            Assert.Contains("dataGridViewCellStyle1.BackColor = System.Drawing.Color.Red;", text, StringComparison.Ordinal);
            Assert.Contains($"this.{grid}.DefaultCellStyle = dataGridViewCellStyle1;", text, StringComparison.Ordinal);
            Assert.True(text.IndexOf("dataGridViewCellStyle1.BackColor", StringComparison.Ordinal) < text.IndexOf($"this.{grid}.DefaultCellStyle", StringComparison.Ordinal));
            // Declared first in InitializeComponent, as Visual Studio declares it.
            Assert.Matches(@"InitializeComponent\(\)\s*\{\s*System\.Windows\.Forms\.DataGridViewCellStyle dataGridViewCellStyle1 = ", text);

            // Loaded from that code: the grid's style is red; the next edit keeps the local.
            Assert.Contains("Red", Row(await ListAsync(client, documentId, grid), "DefaultCellStyle").GetProperty("valueText").GetString(), StringComparison.Ordinal);
            await EditCellStyleAsync(client, documentId, grid, "DefaultCellStyle", System.Drawing.Color.Blue);
            text = Text(documentId);
            Assert.Contains("dataGridViewCellStyle1.BackColor = System.Drawing.Color.Blue;", text, StringComparison.Ordinal);
            Assert.DoesNotContain("dataGridViewCellStyle2", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Color.Red", text, StringComparison.Ordinal);

            // RowTemplate's style, under its row: the editor of its type, its own local.
            Assert.Equal("modal", Row(await ListAsync(client, documentId, grid), "RowTemplate.DefaultCellStyle").GetProperty("editor").GetString());
            await EditCellStyleAsync(client, documentId, grid, "RowTemplate.DefaultCellStyle", System.Drawing.Color.Green);
            text = Text(documentId);
            Assert.Contains("dataGridViewCellStyle2.BackColor = System.Drawing.Color.Green;", text, StringComparison.Ordinal);
            Assert.Contains($"this.{grid}.RowTemplate.DefaultCellStyle = dataGridViewCellStyle2;", text, StringComparison.Ordinal);
            Assert.Matches(@"InitializeComponent\(\)\s*\{\s*System\.Windows\.Forms\.DataGridViewCellStyle dataGridViewCellStyle1 = [^;]+;\s*System\.Windows\.Forms\.DataGridViewCellStyle dataGridViewCellStyle2 = ", text);

            // A reset takes the local away with the assignment.
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { grid }, name = "DefaultCellStyle" });
            Assert.DoesNotContain("dataGridViewCellStyle1", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  Extender rows have their type's values and editor, as in a property grid: a tool tip's multi-line text, an error
    ///  icon's alignment, ShowHelp's True and False. A part's row shows the part's own.
    /// </summary>
    [Fact]
    public async Task ExtenderRows_HaveTheirTypesValuesAndEditors()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            string tip = await AddAsync(client, documentId, root, "System.Windows.Forms.ToolTip");
            string errors = await AddAsync(client, documentId, root, "System.Windows.Forms.ErrorProvider");
            string help = await AddAsync(client, documentId, root, "System.Windows.Forms.HelpProvider");
            JsonElement button = await ListAsync(client, documentId, "okButton");
            Assert.Equal("dropDown", Row(button, $"ToolTip@{tip}").GetProperty("editor").GetString());
            Assert.Contains("MiddleRight", Row(button, $"IconAlignment@{errors}").GetProperty("standardValues").EnumerateArray().Select(v => v.GetString()));
            Assert.Equal(["True", "False"], Row(button, $"ShowHelp@{help}").GetProperty("standardValues").EnumerateArray().Select(v => v.GetString()));

            // The tool tip's text drop-down: two lines, kept when the drop-down is left.
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "okButton" }, name = $"ToolTip@{tip}" });
            await EditorControls.InEditorAsync(form => form.Controls.Find("text", searchAllChildren: true)[0].Text = "Line one\r\nLine two");
            await CallAsync(client, "editor/closeDropDown", new { documentId = opened.GetProperty("editorDocumentId").GetInt32() });
            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Contains($"this.{tip}.SetToolTip(this.okButton, \"Line one\\r\\nLine two\");", Text(documentId), StringComparison.Ordinal);

            // An error provider takes the form from the designer host, as Visual Studio writes it.
            Assert.Contains($"this.{errors}.ContainerControl = this;", Text(documentId), StringComparison.Ordinal);
        }

        (client, documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            string tip = await AddAsync(client, documentId, "SplitterForm", "System.Windows.Forms.ToolTip");
            Assert.Equal("dropDown", Row(await ListAsync(client, documentId, "splitContainer1"), $"Panel1.ToolTip@{tip}").GetProperty("editor").GetString());
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "splitContainer1" }, name = $"Panel1.ToolTip@{tip}", value = "Folders" });
            Assert.Contains($"this.{tip}.SetToolTip(this.splitContainer1.Panel1, \"Folders\");", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ASubPropertysEditor_WritesItAsTheGridSetsIt()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            // The color editor opens on the current color, Control, in its System list.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "FlatAppearance.BorderColor", value = "Control" });
            await ChooseControlDarkAsync(client, documentId, "okButton", "FlatAppearance.BorderColor");
            Assert.Contains("this.okButton.FlatAppearance.BorderColor = System.Drawing.SystemColors.ControlDark;", Text(documentId), StringComparison.Ordinal);
        }

        (client, documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            await ChooseControlDarkAsync(client, documentId, "splitContainer1", "Panel2.BackColor");
            Assert.Contains("this.splitContainer1.Panel2.BackColor = System.Drawing.SystemColors.ControlDark;", Text(documentId), StringComparison.Ordinal);
        }
    }
}
