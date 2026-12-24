// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The smart tags of the common controls: the items each one offers, and what invoking
///  them writes, each one undo step. An item named like a property with an editor (Items, Image, Images) offers it.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class CommonSmartTagTests : FormServerTests
{
    private async Task<JsonElement[]> ItemsAsync(TestClient client, int documentId, string id)
        => [.. (await CallAsync(client, "action/list", new { documentId, componentId = id })).GetProperty("items").EnumerateArray()];

    private static string[] Names(JsonElement[] items) => [.. items.Select(i => i.GetProperty("displayName").GetString()!)];

    private static string Id(JsonElement[] items, string displayName) => items.Single(i => i.GetProperty("displayName").GetString() == displayName).GetProperty("id").GetString()!;

    private static JsonElement Property(JsonElement[] items, string displayName) => items.Single(i => i.GetProperty("displayName").GetString() == displayName).GetProperty("property");

    /// <summary>Invokes an item (a value for a property item), checks the source has <paramref name="expected"/>, then undoes it.</summary>
    private async Task InvokeAndUndoAsync(TestClient client, int documentId, string id, string actionId, object? value, string expected)
    {
        string before = Text(documentId);
        await CallAsync(client, "action/invoke", value is null ? new { documentId, componentId = id, actionId } : (object)new { documentId, componentId = id, actionId, value });
        Assert.Contains(expected, Text(documentId), StringComparison.Ordinal);
        await CallAsync(client, "undo", new { documentId });
        Assert.Equal(before, Text(documentId));
    }

    [Fact]
    public async Task ListBox_AndCheckedListBox_EditItemsAndMembers()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListsForm");
        await using (client)
        {
            foreach (string list in new[] { "fruitList", "toppingsList" })
            {
                // A checked list box is not bound: it hides DataSource, DisplayMember and ValueMember, and so does its
                // smart tag.
                JsonElement[] items = await ItemsAsync(client, documentId, list);
                Assert.Equal(list == "fruitList" ? ["Edit Items", "Data", "Data source", "Display member", "Value member"] : ["Edit Items"], Names(items));
                JsonElement grid = (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { list } })).GetProperty("properties").EnumerateArray()
                    .Single(p => p.GetProperty("name").GetString() == "Items");
                Assert.Equal(list == "fruitList", (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { list } })).GetProperty("properties").EnumerateArray()
                    .Any(p => p.GetProperty("name").GetString() == "DisplayMember"));

                // Edit Items stands for the Items property: the grid's text (its number of items, not a type name) and its
                // editor, of the same kind.
                JsonElement edit = Property(items, "Edit Items");
                Assert.True(edit.GetProperty("isReadOnly").GetBoolean());
                Assert.Matches(@"^\((\d+ Items|1 Item)\)$", edit.GetProperty("valueText").GetString());
                Assert.Equal(grid.GetProperty("valueText").GetString(), edit.GetProperty("valueText").GetString());
                Assert.NotEqual("none", edit.GetProperty("editor").GetString());
                Assert.Equal(grid.GetProperty("editor").GetString(), edit.GetProperty("editor").GetString());
            }

            JsonElement[] fruit = await ItemsAsync(client, documentId, "fruitList");
            await InvokeAndUndoAsync(client, documentId, "fruitList", Id(fruit, "Display member"), "Name", "this.fruitList.DisplayMember = \"Name\";");
        }
    }

    [Fact]
    public async Task ComboBox_SetsItsStyle()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            JsonElement[] items = await ItemsAsync(client, documentId, "customerComboBox");
            Assert.Equal(["Edit Items", "Drop-down style", "Data", "Data source", "Display member", "Value member"], Names(items));
            await InvokeAndUndoAsync(client, documentId, "customerComboBox", Id(items, "Drop-down style"), "DropDownList",
                "this.customerComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;");
        }
    }

    [Fact]
    public async Task PictureBox_ImageSizeModeAndDock()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ImageForm");
        await using (client)
        {
            JsonElement[] items = await ItemsAsync(client, documentId, "pictureBox1");
            Assert.Equal(["Choose Image", "Size mode", "Dock in Parent Container"], Names(items));
            // The image is chosen in its dialog (the grid's editor, a dialog there too); no text names one, so the item
            // takes none.
            JsonElement image = Property(items, "Choose Image");
            Assert.True(image.GetProperty("isReadOnly").GetBoolean());
            JsonElement gridImage = (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "pictureBox1" } })).GetProperty("properties").EnumerateArray()
                .Single(p => p.GetProperty("name").GetString() == "Image");
            Assert.NotEqual("none", image.GetProperty("editor").GetString());
            Assert.Equal(gridImage.GetProperty("editor").GetString(), image.GetProperty("editor").GetString());
            string refused = (await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9901, method = "action/invoke", @params = new { documentId, componentId = "pictureBox1", actionId = Id(items, "Choose Image"), value = "(none)" } })))
                .GetProperty("error").GetProperty("message").GetString()!;
            Assert.Contains("changed in its editor", refused, StringComparison.Ordinal);
            await InvokeAndUndoAsync(client, documentId, "pictureBox1", Id(items, "Size mode"), "StretchImage",
                "this.pictureBox1.SizeMode = System.Windows.Forms.PictureBoxSizeMode.StretchImage;");

            // Dock in Parent Container, then the item turns into Undock, which removes the statement.
            string before = Text(documentId);
            await CallAsync(client, "action/invoke", new { documentId, componentId = "pictureBox1", actionId = Id(items, "Dock in Parent Container") });
            Assert.Contains("this.pictureBox1.Dock = System.Windows.Forms.DockStyle.Fill;", Text(documentId), StringComparison.Ordinal);
            JsonElement[] docked = await ItemsAsync(client, documentId, "pictureBox1");
            Assert.Contains("Undock in Parent Container", Names(docked));
            await CallAsync(client, "action/invoke", new { documentId, componentId = "pictureBox1", actionId = Id(docked, "Undock in Parent Container") });
            Assert.DoesNotContain("this.pictureBox1.Dock", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    [Fact]
    public async Task FlowLayoutPanel_DirectionAndWrap()
    {
        (TestClient client, int documentId, _) = await OpenAsync("FlowForm");
        await using (client)
        {
            JsonElement[] items = await ItemsAsync(client, documentId, "flowLayoutPanel1");
            Assert.Equal(["Flow direction", "Wrap contents", "Dock in Parent Container"], Names(items));
            await InvokeAndUndoAsync(client, documentId, "flowLayoutPanel1", Id(items, "Flow direction"), "TopDown",
                "this.flowLayoutPanel1.FlowDirection = System.Windows.Forms.FlowDirection.TopDown;");
        }
    }

    [Fact]
    public async Task MaskedTextBox_SetsItsMask()
    {
        (TestClient client, int documentId, _) = await OpenAsync("DataEntryForm");
        await using (client)
        {
            JsonElement[] items = await ItemsAsync(client, documentId, "phoneMaskedTextBox");
            Assert.Equal(["Set Mask"], Names(items));
            await InvokeAndUndoAsync(client, documentId, "phoneMaskedTextBox", Id(items, "Set Mask"), "00000-9999", "this.phoneMaskedTextBox.Mask = \"00000-9999\";");
        }
    }

    [Fact]
    public async Task ImageList_SizeDepthAndImages()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ImageListForm");
        await using (client)
        {
            JsonElement[] items = await ItemsAsync(client, documentId, "imageList1");
            Assert.Equal(["Image size", "Image bit depth", "Choose Images"], Names(items));
            await InvokeAndUndoAsync(client, documentId, "imageList1", Id(items, "Image size"), "32, 32", "this.imageList1.ImageSize = new System.Drawing.Size(32, 32);");
        }
    }

    /// <summary>a list view's image lists are chosen in its smart tag, by name, and cleared with "(none)".</summary>
    [Fact]
    public async Task ListView_ImageLists_AreChosenByName()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ImageListForm");
        await using (client)
        {
            JsonElement[] items = await ItemsAsync(client, documentId, "listView1");
            JsonElement small = Property(items, "Small Image List");
            Assert.Equal("imageList1", small.GetProperty("valueText").GetString());
            Assert.Equal(["(none)", "imageList1"], small.GetProperty("standardValues").EnumerateArray().Select(v => v.GetString()).Order(StringComparer.Ordinal));
            string before = Text(documentId);
            await CallAsync(client, "action/invoke", new { documentId, componentId = "listView1", actionId = Id(items, "Small Image List"), value = "(none)" });
            Assert.DoesNotContain("this.listView1.SmallImageList", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("this.listView1.LargeImageList = this.imageList1;", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "action/invoke", new { documentId, componentId = "listView1", actionId = Id(items, "Small Image List"), value = "imageList1" });
            Assert.Contains("this.listView1.SmallImageList = this.imageList1;", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    [Fact]
    public async Task Containers_DockInParent_NotTheRoot()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GroupsForm");
        await using (client)
        {
            foreach (string container in new[] { "optionsGroup", "previewPanel" })
            {
                // One item, after the container's Dock: Dock in Parent Container when it does not fill its parent, else Undock
                // (and a group box's Text, which winforms-nt marks with [DesignerActionList] after 1.0.0-preview.22).
                string before = Text(documentId);
                bool filled = before.Contains($"this.{container}.Dock = System.Windows.Forms.DockStyle.Fill;", StringComparison.Ordinal);
                JsonElement[] items = await ItemsAsync(client, documentId, container);
                string item = filled ? "Undock in Parent Container" : "Dock in Parent Container";
                Assert.Equal([item], Names(items).Where(n => n != "Text"));
                await CallAsync(client, "action/invoke", new { documentId, componentId = container, actionId = Id(items, item) });
                Assert.Equal(!filled, Text(documentId).Contains($"this.{container}.Dock = System.Windows.Forms.DockStyle.Fill;", StringComparison.Ordinal));
                await CallAsync(client, "undo", new { documentId });
                Assert.Equal(before, Text(documentId));
            }

            Assert.Empty(await ItemsAsync(client, documentId, root));
        }
    }

    private static void AssertDockLast(JsonElement[] items)
        => Assert.Matches("^(Dock|Undock) in Parent Container$", items[^1].GetProperty("displayName").GetString());

    /// <summary>a list view's items, columns and groups (their editors), its view, and Dock in Parent Container.</summary>
    [Fact]
    public async Task ListView_ItemsColumnsAndView()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            JsonElement[] items = await ItemsAsync(client, documentId, "fileList");
            Assert.Equal(["Edit Items", "Edit Columns", "Edit Groups", "View", "Small Image List", "Large Image List"], Names(items).Take(6));
            // the image lists, a choice of the form's image lists as the grid offers it ("(none)" here).
            foreach (string list in (string[])["Small Image List", "Large Image List"])
            {
                JsonElement property = Property(items, list);
                Assert.False(property.GetProperty("isReadOnly").GetBoolean());
                Assert.Equal("(none)", property.GetProperty("valueText").GetString());
                Assert.Contains("(none)", property.GetProperty("standardValues").EnumerateArray().Select(v => v.GetString()));
            }

            AssertDockLast(items);
            Assert.NotEqual("none", Property(items, "Edit Items").GetProperty("editor").GetString());
            Assert.NotEqual("none", Property(items, "Edit Columns").GetProperty("editor").GetString());
            Assert.Equal("modal", Property(items, "Edit Groups").GetProperty("editor").GetString());
            Assert.Matches(@"^\((\d+ Items|1 Item)\)$", Property(items, "Edit Groups").GetProperty("valueText").GetString());
            string view = Property(items, "View").GetProperty("valueText").GetString() == "Tile" ? "List" : "Tile";
            await InvokeAndUndoAsync(client, documentId, "fileList", Id(items, "View"), view, $"this.fileList.View = System.Windows.Forms.View.{view};");
        }
    }

    /// <summary>a tree view's nodes (their editor), and Dock in Parent Container.</summary>
    [Fact]
    public async Task TreeView_EditNodes()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            JsonElement[] items = await ItemsAsync(client, documentId, "folderTree");
            Assert.Equal("Edit Nodes", Names(items)[0]);
            AssertDockLast(items);
            Assert.NotEqual("none", Property(items, "Edit Nodes").GetProperty("editor").GetString());
        }
    }

    /// <summary>a grid's data source (its picker), its columns (their editor) and what its user may do; Enable editing is ReadOnly's opposite.</summary>
    [Fact]
    public async Task DataGridView_ColumnsAndPermissions()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            JsonElement[] items = await ItemsAsync(client, documentId, "customersGrid");
            Assert.Equal(["Choose Data Source", "Edit Columns", "Add Column", "Enable adding", "Enable editing", "Enable deleting", "Enable column reordering"], Names(items).Take(7));
            AssertDockLast(items);
            Assert.NotEqual("none", Property(items, "Edit Columns").GetProperty("editor").GetString());
            await InvokeAndUndoAsync(client, documentId, "customersGrid", Id(items, "Enable editing"), false, "this.customersGrid.ReadOnly = true;");
            await InvokeAndUndoAsync(client, documentId, "customersGrid", Id(items, "Enable adding"), false, "this.customersGrid.AllowUserToAddRows = false;");
            // Add Column adds a text box column, named and titled Column1 as Visual Studio names it.
            await InvokeAndUndoAsync(client, documentId, "customersGrid", Id(items, "Add Column"), null, "this.Column1.HeaderText = \"Column1\";");
        }
    }

    /// <summary>
    ///  the smart tags of a combo box (a list control) and of a grid show Data Source with the picker's "…":
    ///  the item stands for the DataSource property (the grid's text for it, its editor, of the same kind) and takes
    ///  no text. The "…" opens the property's editor, so choosing writes what the grid's picker writes: the same
    ///  keys in the picker opened for the item and in the one opened from the grid leave the same source.
    /// </summary>
    [Theory]
    [InlineData("customerComboBox", "Data source")]
    [InlineData("customersGrid", "Choose Data Source")]
    public async Task DataSource_IsPickedFromTheSmartTag_AsFromTheGrid(string component, string displayName)
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement[] items = await ItemsAsync(client, documentId, component);
            JsonElement item = Property(items, displayName);
            JsonElement grid = (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { component } })).GetProperty("properties").EnumerateArray()
                .Single(p => p.GetProperty("name").GetString() == "DataSource");
            Assert.Equal("DataSource", item.GetProperty("name").GetString());
            Assert.True(item.GetProperty("isReadOnly").GetBoolean());
            Assert.Equal("dropDown", item.GetProperty("editor").GetString());
            Assert.Equal(grid.GetProperty("editor").GetString(), item.GetProperty("editor").GetString());
            Assert.StartsWith("customerBindingSource ", item.GetProperty("valueText").GetString(), StringComparison.Ordinal);
            Assert.Equal(grid.GetProperty("valueText").GetString(), item.GetProperty("valueText").GetString());
            string refused = (await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9902, method = "action/invoke", @params = new { documentId, componentId = component, actionId = Id(items, displayName), value = "(none)" } })))
                .GetProperty("error").GetProperty("message").GetString()!;
            Assert.Contains("changed in its editor", refused, StringComparison.Ordinal);

            // The picker's tree: (none), the form's list instances (customerBindingSource), the project's data sources
            // (Corpus, Customer). A project type adds a BindingSource on it and binds the control to it.
            string[] keys = ["Home", "ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown", "Enter"];
            await PickAsync(client, documentId, component, item.GetProperty("name").GetString()!, keys);
            string fromSmartTag = Text(documentId);
            Assert.Contains($"this.{component}.DataSource = this.customerBindingSource1;", fromSmartTag, StringComparison.Ordinal);
            Assert.Contains("this.customerBindingSource1.DataSource = typeof(Corpus.Customer);", fromSmartTag, StringComparison.Ordinal);
            Assert.StartsWith("customerBindingSource1 ", Property(await ItemsAsync(client, documentId, component), displayName).GetProperty("valueText").GetString(), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            await PickAsync(client, documentId, component, grid.GetProperty("name").GetString()!, keys);
            Assert.Equal(fromSmartTag, Text(documentId));
            await CallAsync(client, "undo", new { documentId });

            // "(none)" takes the data source away.
            await PickAsync(client, documentId, component, "DataSource", "Home", "Enter");
            Assert.DoesNotContain($"this.{component}.DataSource", Text(documentId), StringComparison.Ordinal);
            Assert.Equal("", Property(await ItemsAsync(client, documentId, component), displayName).GetProperty("valueText").GetString());
        }
    }

    /// <summary>Opens a property's drop-down as the "…" of a smart tag item or of the grid does, presses the keys in it and waits until it has committed.</summary>
    private async Task PickAsync(TestClient client, int documentId, string component, string property, params string[] keys)
    {
        object modifiers = new { ctrl = false, shift = false, alt = false, meta = false };
        int editorId = (await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { component }, name = property })).GetProperty("editorDocumentId").GetInt32();
        // The last key (Enter) closes the drop-down on its key-down: its key-up would reach a closed editor.
        for (int i = 0; i < keys.Length; i++)
        {
            foreach (string kind in i == keys.Length - 1 ? new[] { "down" } : new[] { "down", "up" })
            {
                await CallAsync(client, "input/key", new { documentId = editorId, kind, key = keys[i], code = keys[i], modifiers });
            }
        }

        Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
    }

    /// <summary>
    ///  Remove Last Column is offered when the table has several columns and the last holds no control; removing it
    ///  drops its style and gives the percent styles left an equal share, in one undo step.
    /// </summary>
    [Fact]
    public async Task TableLayoutPanel_RemoveLastColumn()
    {
        (TestClient client, int documentId, _) = await OpenAsync("DialogButtonsForm");
        await using (client)
        {
            const string Two = "            this.buttonsTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));\n"
                + "            this.buttonsTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));\n";
            string Third(string share) => $"            this.buttonsTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, {share}));\n";
            Assert.DoesNotContain("Remove Last Column", Names(await ItemsAsync(client, documentId, "buttonsTable")));

            // Three columns, the buttons in the first two: the last can go.
            string three = Text(documentId).Replace(Two, Third("33.33333F") + Third("33.33333F") + Third("33.33333F"), StringComparison.Ordinal)
                .Replace("this.buttonsTable.ColumnCount = 2;", "this.buttonsTable.ColumnCount = 3;", StringComparison.Ordinal);
            await CallAsync(client, "document/reload", new { documentId, path = Path.Combine(_sample.Directory, "DialogButtonsForm.Designer.cs"), text = three });
            JsonElement[] items = await ItemsAsync(client, documentId, "buttonsTable");
            Assert.Contains("Remove Last Column", Names(items));
            Assert.DoesNotContain("Remove Last Row", Names(items));

            await CallAsync(client, "action/invoke", new { documentId, componentId = "buttonsTable", actionId = Id(items, "Remove Last Column") });
            string removed = Text(documentId);
            Assert.Contains("this.buttonsTable.ColumnCount = 2;", removed, StringComparison.Ordinal);
            Assert.Contains(Two, removed, StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(three, Text(documentId));
        }
    }
}
