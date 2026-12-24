// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The data binding pickers on BindingForm: customerComboBox is bound to
///  customerBindingSource (typeof(Corpus.Customer)), with DisplayMember "Name" and ValueMember "Id".
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class DataBindingTests : FormServerTests
{
    private static readonly object s_modifiers = new { ctrl = false, shift = false, alt = false, meta = false };

    /// <summary>Opens a property's drop-down, presses the keys in it (the tree has the focus) and waits until it closes.</summary>
    private async Task PickAsync(TestClient client, int documentId, string component, string property, params string[] keys)
    {
        // A row of the grid, nested ones too ((DataBindings)'s rows).
        static IEnumerable<JsonElement> Rows(JsonElement list) => list.EnumerateArray().SelectMany(p => p.TryGetProperty("children", out JsonElement c) && c.ValueKind == JsonValueKind.Array ? Rows(c).Prepend(p) : [p]);
        JsonElement item = Rows((await CallAsync(client, "property/list", new { documentId, componentIds = new[] { component } })).GetProperty("properties")).Single(p => p.GetProperty("name").GetString() == property);
        Assert.Equal("dropDown", item.GetProperty("editor").GetString());
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { component }, name = property });
        int editorId = opened.GetProperty("editorDocumentId").GetInt32();
        // The last key (Enter) closes the drop-down on its key-down: its key-up would reach a closed editor (a browser drops it).
        foreach ((string key, int i) in keys.Select((k, i) => (k, i)))
        {
            foreach (string kind in i == keys.Length - 1 ? new[] { "down" } : new[] { "down", "up" })
            {
                await CallAsync(client, "input/key", new { documentId = editorId, kind, key, code = key, modifiers = s_modifiers });
            }
        }

        Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
    }

    /// <summary>
    ///  DataSource: the tree is (none), the form's list instances (customerBindingSource, selected), the project's data
    ///  sources (Corpus, Customer). A project type adds customerBindingSource1 on typeof(Corpus.Customer) (golden file).
    /// </summary>
    [Fact]
    public async Task DataSource_AProjectType_AddsABindingSource()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            await PickAsync(client, documentId, "customerComboBox", "DataSource", "Home", "ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown", "Enter");
            await AssertGoldenAsync("DataSource_ProjectType", documentId);
        }
    }

    /// <summary>On a BindingSource the tree starts on its type, and a project type is set as typeof(T), with no new source.</summary>
    [Fact]
    public async Task DataSource_OfABindingSource_IsTheTypeItself()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            await PickAsync(client, documentId, "customerBindingSource", "DataSource", "Home", "ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown", "Enter");
            string text = Text(documentId);
            Assert.Contains("this.customerBindingSource.DataSource = typeof(Corpus.Customer);", text, StringComparison.Ordinal);
            Assert.DoesNotContain("customerBindingSource1", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task DataSource_None_ResetsTheProperty()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            await PickAsync(client, documentId, "customerComboBox", "DataSource", "Home", "Enter");
            Assert.DoesNotContain("this.customerComboBox.DataSource", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>DisplayMember lists Customer's properties: from "Name", one down is "Balance"; "(none)" removes the member.</summary>
    [Fact]
    public async Task DisplayMember_IsPickedFromTheSourcesProperties()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            await PickAsync(client, documentId, "customerComboBox", "DisplayMember", "Home", "ArrowDown", "ArrowDown", "ArrowDown", "Enter");
            Assert.Contains("this.customerComboBox.DisplayMember = \"Balance\";", Text(documentId), StringComparison.Ordinal);
            await PickAsync(client, documentId, "customerComboBox", "ValueMember", "Home", "Enter");
            Assert.DoesNotContain("this.customerComboBox.ValueMember", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>A grid column's DataPropertyName lists the grid's source's properties.</summary>
    [Fact]
    public async Task DataPropertyName_IsPickedFromTheGridsSource()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            await PickAsync(client, documentId, "nameDataGridViewTextBoxColumn", "DataPropertyName", "End", "Enter");
            Assert.Contains("this.nameDataGridViewTextBoxColumn.DataPropertyName = \"Since\";", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>(DataBindings) lists Tag, Text and the bindable properties of a control, with their bindings.</summary>
    [Fact]
    public async Task DataBindings_ListsTheBindableProperties()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            JsonElement row = (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "nameTextBox" } })).GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "DataBindings");
            Assert.Equal("(DataBindings)", row.GetProperty("displayName").GetString());
            Dictionary<string, string> children = row.GetProperty("children").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("valueText").GetString()!);
            Assert.Equal("customerBindingSource - Name", children["DataBindings.Text"]);
            Assert.Equal("(none)", children["DataBindings.Tag"]);
            // "(Advanced)" first (the dialog), then a drop-down picker per property.
            JsonElement[] rows = [.. row.GetProperty("children").EnumerateArray()];
            Assert.Equal(("DataBindings.(Advanced)", "modal"), (rows[0].GetProperty("name").GetString(), rows[0].GetProperty("editor").GetString()));
            Assert.All(rows[1..], c => Assert.Equal("dropDown", c.GetProperty("editor").GetString()));
        }
    }

    /// <summary>Another member of the same source keeps the binding's formatting (balanceTextBox: "C2").</summary>
    [Fact]
    public async Task ABinding_ChangesItsMember_AndKeepsItsFormat()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            await PickAsync(client, documentId, "balanceTextBox", "DataBindings.Text", "Home", "ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown", "Enter");
            Assert.Contains("this.balanceTextBox.DataBindings.Add(new System.Windows.Forms.Binding(\"Text\", this.customerBindingSource, \"Active\", true, System.Windows.Forms.DataSourceUpdateMode.OnValidation, null, \"C2\"));", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>A project type's member adds a BindingSource on the type and binds to it (golden file); "(none)" unbinds.</summary>
    [Fact]
    public async Task ABinding_ToAProjectTypesMember_AddsABindingSource()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            await PickAsync(client, documentId, "nameTextBox", "DataBindings.Tag", "End", "ArrowRight", "ArrowDown", "Enter");
            await PickAsync(client, documentId, "nameTextBox", "DataBindings.Text", "Home", "Enter");
            await AssertGoldenAsync("Binding_ProjectType", documentId);
        }
    }

    /// <summary>
    ///  (Advanced): the Formatting and Advanced Binding dialog (600 x 380). balanceTextBox's Text is bound with "C2"
    ///  (Currency); Numeric (the format types' second item) keeps the decimal places: "N2".
    /// </summary>
    [Fact]
    public async Task Advanced_ChangesTheFormat()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "balanceTextBox" }, name = "DataBindings.(Advanced)" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();
            int width = opened.GetProperty("size").GetProperty("width").GetInt32(), height = opened.GetProperty("size").GetProperty("height").GetInt32();
            int left = (width - 680) / 2, top = height - 460 - left;
            foreach ((int x, int y) in new[] { (250, 190), (550, 437) })
            {
                foreach (string kind in new[] { "down", "up" })
                {
                    await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = left + x, y = top + y }, button = "left", modifiers = s_modifiers, clickCount = 1 });
                }
            }

            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Contains("this.balanceTextBox.DataBindings.Add(new System.Windows.Forms.Binding(\"Text\", this.customerBindingSource, \"Balance\", true, System.Windows.Forms.DataSourceUpdateMode.OnValidation, null, \"N2\"));", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  A binding whose code has formattingEnabled false keeps it when the dialog changes something else (the update mode);
    ///  a format type needs formatting, so choosing one writes true. A binding with true keeps true.
    /// </summary>
    [Theory]
    [InlineData("false", "updateMode", "false, System.Windows.Forms.DataSourceUpdateMode.OnPropertyChanged, null, \"\"")]
    [InlineData("true", "updateMode", "true, System.Windows.Forms.DataSourceUpdateMode.OnPropertyChanged, null, \"\"")]
    [InlineData("false", "formatType", "true, System.Windows.Forms.DataSourceUpdateMode.OnValidation, null, \"N2\"")]
    [InlineData("false", "nullValue", "true, System.Windows.Forms.DataSourceUpdateMode.OnValidation, \"-\", \"\"")]
    public async Task Advanced_KeepsFormattingEnabled(string before, string change, string expected)
    {
        string path = Path.Combine(_sample.Directory, "BindingForm.Designer.cs");
        string code = await File.ReadAllTextAsync(path);
        const string Name = "\"Text\", this.customerBindingSource, \"Name\", ";
        Assert.Contains(Name + "true)", code, StringComparison.Ordinal);
        await File.WriteAllTextAsync(path, code.Replace(Name + "true)", $"{Name}{before})", StringComparison.Ordinal));

        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                System.Windows.Forms.IBindableComponent box = (System.Windows.Forms.IBindableComponent)_server.Documents.Find(documentId)!.File!.Design!.Find("nameTextBox")!;
                System.ComponentModel.IComponent source = (System.ComponentModel.IComponent)_server.Documents.Find(documentId)!.File!.Design!.Find("customerBindingSource")!;
                using Documents.AdvancedBindingDialog dialog = new(box, ["Text"], [("customerBindingSource", source)]);
                System.Windows.Forms.Control control = dialog.Controls[change]!;
                switch (change)
                {
                    case "updateMode":
                        ((System.Windows.Forms.ComboBox)control).SelectedItem = "OnPropertyChanged";
                        break;
                    case "formatType":
                        ((System.Windows.Forms.ListBox)control).SelectedItem = "Numeric";
                        break;
                    default:
                        control.Text = "-";
                        break;
                }

                Documents.DocumentHost.AdvancedBindingsChange(_server.Documents.Find(documentId)!.File!, "nameTextBox", new Documents.AdvancedBindings(dialog.Changed));
            });
            Assert.Contains($"this.nameTextBox.DataBindings.Add(new System.Windows.Forms.Binding({Name}{expected}));", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  What the dialog has beyond Visual Studio's: the culture, the control update mode and the data source null value
    ///  (of the member's type) are written, read again and kept by the picker of the grid when the member changes.
    /// </summary>
    [Fact]
    public async Task Advanced_EditsTheCulture_TheControlUpdateMode_AndTheDataSourceNullValue()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            const string Expected = "new System.Windows.Forms.Binding(\"Text\", this.customerBindingSource, \"Balance\", true, System.Windows.Forms.DataSourceUpdateMode.OnValidation, null, \"C2\", new System.Globalization.CultureInfo(\"de-DE\")) { ControlUpdateMode = System.Windows.Forms.ControlUpdateMode.Never, DataSourceNullValue = ";
            await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                Documents.DesignerFile file = _server.Documents.Find(documentId)!.File!;
                using (Documents.AdvancedBindingDialog dialog = Dialog(file))
                {
                    ((System.Windows.Forms.ComboBox)dialog.Controls["controlUpdateMode"]!).SelectedItem = "Never";
                    System.Windows.Forms.ComboBox cultures = (System.Windows.Forms.ComboBox)dialog.Controls["culture"]!;
                    cultures.SelectedItem = cultures.Items.Cast<object>().Single(c => c.ToString()!.EndsWith("[de-DE]", StringComparison.Ordinal));
                    Assert.Contains("1.234,57", dialog.Controls["sample"]!.Text, StringComparison.Ordinal);

                    // Text that is no decimal is refused; the next one is good.
                    dialog.Controls["dataSourceNull"]!.Text = "none";
                    Assert.False(dialog.Controls["ok"]!.Enabled);
                    dialog.Controls["dataSourceNull"]!.Text = "0";
                    Assert.True(dialog.Controls["ok"]!.Enabled);
                    Documents.DocumentHost.AdvancedBindingsChange(file, "balanceTextBox", new Documents.AdvancedBindings(dialog.Changed));
                }
            });
            Assert.Contains(Expected, Text(documentId), StringComparison.Ordinal);

            await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                // The designer evaluates the code it wrote.
                Documents.DesignerFile file = _server.Documents.Find(documentId)!.File!;
                file.Load([((Type)((System.Windows.Forms.BindingSource)file.Design!.Find("customerBindingSource")!).DataSource!).Assembly]);
                using Documents.AdvancedBindingDialog again = Dialog(file);
                Assert.Equal(("Never", "0"), (again.Controls["controlUpdateMode"]!.Text, again.Controls["dataSourceNull"]!.Text));
                Assert.EndsWith("[de-DE]", again.Controls["culture"]!.Text, StringComparison.Ordinal);
                Assert.Empty(again.Changed);
            });
        }

        static Documents.AdvancedBindingDialog Dialog(Documents.DesignerFile file)
            => new((System.Windows.Forms.IBindableComponent)file.Design!.Find("balanceTextBox")!, ["Text"], [("customerBindingSource", (System.ComponentModel.IComponent)file.Design!.Find("customerBindingSource")!)]);
    }

    /// <summary>Members of a project type, chosen in the dialog for two properties, share one new BindingSource.</summary>
    [Fact]
    public async Task Advanced_BindsToAProjectType()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                Documents.DesignerFile file = _server.Documents.Find(documentId)!.File!;
                Type customer = (Type)((System.Windows.Forms.BindingSource)file.Design!.Find("customerBindingSource")!).DataSource!;
                using Documents.AdvancedBindingDialog dialog = new((System.Windows.Forms.IBindableComponent)file.Design!.Find("nameTextBox")!, ["Tag", "Text"], [], [customer]);
                foreach ((string property, string member) in new[] { ("Text", "Name"), ("Tag", "Id") })
                {
                    ((System.Windows.Forms.ListBox)dialog.Controls["properties"]!).SelectedItem = property;
                    ((System.Windows.Forms.ComboBox)dialog.Controls["binding"]!).SelectedItem = $"Corpus.Customer (new source) - {member}";
                }

                Documents.DocumentHost.AdvancedBindingsChange(file, "nameTextBox", new Documents.AdvancedBindings(dialog.Changed));
            });
            string text = Text(documentId);
            Assert.Contains("this.customerBindingSource1.DataSource = typeof(Corpus.Customer);", text, StringComparison.Ordinal);
            Assert.Contains("(\"Text\", this.customerBindingSource1, \"Name\"", text, StringComparison.Ordinal);
            Assert.Contains("(\"Tag\", this.customerBindingSource1, \"Id\"", text, StringComparison.Ordinal);
            Assert.DoesNotContain("customerBindingSource2", text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("N2", 1)]
    [InlineData("C0", 2)]
    [InlineData("D", 3)]
    [InlineData("E3", 4)]
    [InlineData("#,##0.00", 5)]
    public void Advanced_KnowsTheFormatType(string format, int type) => Assert.Equal(type, Documents.AdvancedBindingDialog.FormatTypeOf(format));

    [Fact]
    public void Advanced_SamplesTheFormat()
    {
        Assert.Equal((-1234.5678).ToString("N2", System.Globalization.CultureInfo.CurrentCulture), Documents.AdvancedBindingDialog.Sample("N2"));
        Assert.Equal("(not a valid format)", Documents.AdvancedBindingDialog.Sample("{"));
    }

    /// <summary>
    ///  DB.4: a grid with no columns bound to a source gets a column per member (Id, Name, Balance, Since: text boxes;
    ///  Active: a check box), AutoGenerateColumns false (golden file).
    /// </summary>
    [Fact]
    public async Task AGrid_BoundToASource_GetsItsColumns()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.DataGridView", bounds = new { x = 12, y = 260, width = 360, height = 100 } });
            string grid = added.GetProperty("componentId").GetString()!;
            await PickAsync(client, documentId, grid, "DataSource", "Home", "ArrowDown", "ArrowDown", "Enter");
            await AssertGoldenAsync("Grid_GeneratedColumns", documentId);
        }
    }

    /// <summary>
    ///  ListControl.FormatString opens winforms-nt's Format String dialog (420 x 300, a modal editor): Currency (the
    ///  format types' third item) with the default 2 decimal places is "C2".
    /// </summary>
    [Fact]
    public async Task FormatString_IsEditedInTheFormatStringDialog()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            JsonElement item = (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "customerComboBox" } })).GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "FormatString");
            Assert.Equal("modal", item.GetProperty("editor").GetString());
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "customerComboBox" }, name = "FormatString" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();
            int width = opened.GetProperty("size").GetProperty("width").GetInt32(), height = opened.GetProperty("size").GetProperty("height").GetInt32();
            int left = (width - 420) / 2, top = height - 300 - left;
            foreach ((int x, int y) in new[] { (60, 73), (289, 275) })
            {
                foreach (string kind in new[] { "down", "up" })
                {
                    await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = left + x, y = top + y }, button = "left", modifiers = s_modifiers, clickCount = 1 });
                }
            }

            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Contains("this.customerComboBox.FormatString = \"C2\";", Text(documentId), StringComparison.Ordinal);
        }
    }
}
