// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  GenerateMember and the components that are locals of InitializeComponent.
///  The corpus's LocalsForm has a label and a tool tip as locals, three fields (two of them used by the code-behind) and
///  a local that is a value (a list item). A local component is selected and edited as any other; GenerateMember turns
///  a local into a field and back, as one undo step; a field the code uses is refused with the lines of its uses.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class LocalComponentTests : FormServerTests
{
    private static JsonElement Property(JsonElement list, string name)
        => list.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == name);

    private static bool Has(JsonElement list, string name)
        => list.GetProperty("properties").EnumerateArray().Any(p => p.GetProperty("name").GetString() == name);

    private Task<JsonElement> ListAsync(TestClient client, int documentId, params string[] ids)
        => CallAsync(client, "property/list", new { documentId, componentIds = ids });

    private Task<JsonElement> SetAsync(TestClient client, int documentId, string name, object value, params string[] ids)
        => CallAsync(client, "property/set", new { documentId, componentIds = ids, name, value });

    private static async Task<string> RefusedAsync(TestClient client, string method, object parameters)
    {
        JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9000 + Random.Shared.Next(1000), method, @params = parameters }));
        Assert.True(response.TryGetProperty("error", out JsonElement error), $"{method} was not refused.");
        Assert.Equal(-32602, error.GetProperty("code").GetInt32());
        return error.GetProperty("message").GetString()!;
    }

    private string? CodeBehind(int documentId) => _server.Documents.Find(documentId)!.File!.CodeText;

    [Fact]
    public async Task ALocalComponent_IsSelectedAndEditedWithoutThis()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LocalsForm");
        await using (client)
        {
            string before = Text(documentId);
            // Selected and hit as any component (before D-181 it was painted, and the form was hit instead).
            JsonElement[] glyphs = await SelectAsync(client, documentId, "captionLabel");
            JsonElement border = glyphs.Single(g => g.GetProperty("kind").GetString() == "selectionBorder");
            Assert.Equal("captionLabel", border.GetProperty("componentId").GetString());
            (double x, double y) = Center(border);
            Assert.Equal("captionLabel", await HitAsync(client, documentId, x, y));

            JsonElement list = await ListAsync(client, documentId, "captionLabel");
            Assert.Equal("captionLabel", Property(list, "Name").GetProperty("valueText").GetString());
            Assert.False(Property(list, "Name").GetProperty("isReadOnly").GetBoolean());
            Assert.Equal("Name:", Property(list, "Text").GetProperty("valueText").GetString());

            // The rows of a local: GenerateMember False (not the default); Modifiers has nothing to set.
            JsonElement generate = Property(list, "GenerateMember");
            Assert.Equal("False", generate.GetProperty("valueText").GetString());
            Assert.Equal("Design", generate.GetProperty("category").GetString());
            Assert.False(generate.GetProperty("isReadOnly").GetBoolean());
            Assert.False(generate.GetProperty("isDefault").GetBoolean());
            Assert.True(Property(list, "Modifiers").GetProperty("isReadOnly").GetBoolean());
            Assert.Contains("local of InitializeComponent", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "captionLabel" }, name = "Modifiers", value = "public" }), StringComparison.Ordinal);

            // A field: True, the default. The root has no row; a local that is a value is no component.
            JsonElement field = Property(await ListAsync(client, documentId, "okButton"), "GenerateMember");
            Assert.Equal("True", field.GetProperty("valueText").GetString());
            Assert.True(field.GetProperty("isDefault").GetBoolean());
            Assert.True(Property(await ListAsync(client, documentId, "okButton", "captionLabel"), "GenerateMember").GetProperty("isMixed").GetBoolean());
            Assert.False(Has(await ListAsync(client, documentId, root), "GenerateMember"));
            Assert.Contains("No component named listViewItem1", await RefusedAsync(client, "property/list", new { documentId, componentIds = new[] { "listViewItem1" } }), StringComparison.Ordinal);

            // A property and an event of the local are written without this.; a value that names it too.
            await SetAsync(client, documentId, "Text", "Caption:", "captionLabel");
            Assert.Equal(before.Replace("captionLabel.Text = \"Name:\";", "captionLabel.Text = \"Caption:\";", StringComparison.Ordinal), Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));

            await SetAsync(client, documentId, "Enabled", false, "captionLabel");
            Assert.Contains("            captionLabel.Enabled = false;\n            captionLabel.Location", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "event/set", new { documentId, componentId = "captionLabel", eventName = "Click", handler = "captionLabel_Click" });
            Assert.Contains("            captionLabel.Click += new System.EventHandler(this.captionLabel_Click);\n", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("this.captionLabel", Text(documentId).Replace("this.captionLabel_Click", "", StringComparison.Ordinal), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task GenerateMember_TurnsALocalIntoAFieldAndBack_AsOneUndoStep()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalsForm");
        await using (client)
        {
            string before = Text(documentId);
            await SetAsync(client, documentId, "GenerateMember", true, "captionLabel", "hintToolTip");
            await AssertGoldenAsync("Property_GenerateMember_On", documentId);
            JsonElement list = await ListAsync(client, documentId, "captionLabel");
            Assert.Equal("True", Property(list, "GenerateMember").GetProperty("valueText").GetString());
            Assert.Equal("private", Property(list, "Modifiers").GetProperty("valueText").GetString());
            Assert.False(Property(list, "Modifiers").GetProperty("isReadOnly").GetBoolean());
            Assert.Equal("Name:", Property(list, "Text").GetProperty("valueText").GetString());

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));

            // A field the code does not use becomes a local; Reset gives the field back (at the end, private).
            await SetAsync(client, documentId, "GenerateMember", "False", "itemsListView");
            await AssertGoldenAsync("Property_GenerateMember_Off", documentId);
            Assert.Equal("False", Property(await ListAsync(client, documentId, "itemsListView"), "GenerateMember").GetProperty("valueText").GetString());

            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "itemsListView" }, name = "GenerateMember" });
            Assert.Contains("            this.itemsListView = new System.Windows.Forms.ListView();\n", Text(documentId), StringComparison.Ordinal);
            Assert.EndsWith("        private System.Windows.Forms.Button okButton;\n        private System.Windows.Forms.ListView itemsListView;\n    }\n}\n", Text(documentId), StringComparison.Ordinal);

            // The other locals of the form: a var one, one with BeginInit and EndInit, one that parents a control.
            await SetAsync(client, documentId, "GenerateMember", true, "icons", "countUpDown", "buttonPanel");
            Assert.Contains("        private System.Windows.Forms.ImageList icons;\n        private System.Windows.Forms.NumericUpDown countUpDown;\n        private System.Windows.Forms.Panel buttonPanel;\n", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("            ((System.ComponentModel.ISupportInitialize)(this.countUpDown)).BeginInit();\n", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("            this.buttonPanel.Controls.Add(this.okButton);\n", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));

            Assert.Contains("GenerateMember is True or False", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "itemsListView" }, name = "GenerateMember", value = "Maybe" }), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AFieldTheCodeUses_StaysAField_AndTheUsesAreNamed()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LocalsForm");
        await using (client)
        {
            string before = Text(documentId);
            string message = await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "GenerateMember", value = false });
            Assert.Equal("okButton is used by the form's code (LocalsForm.cs line 15): it stays a field (GenerateMember True).", message);
            Assert.Contains("LocalsForm.cs line 16", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "nameTextBox" }, name = "GenerateMember", value = false }), StringComparison.Ordinal);

            // One refused: none changes.
            Assert.Contains("okButton is used", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "itemsListView", "okButton" }, name = "GenerateMember", value = false }), StringComparison.Ordinal);
            // Where the row does not apply (the root), the name is a property of the component, which has none.
            Assert.Contains("has no property GenerateMember", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "GenerateMember", value = false }), StringComparison.Ordinal);
            Assert.Contains("has no property GenerateMember", await RefusedAsync(client, "property/reset", new { documentId, componentIds = new[] { root }, name = "GenerateMember" }), StringComparison.Ordinal);
            Assert.Equal(before, Text(documentId));
            Assert.False(_server.Documents.Find(documentId)!.File!.CanUndo);

            // Another file of the class (a partial beside the form's, not open in the designer) that uses the field.
            string folder = Path.GetDirectoryName(_server.Documents.Find(documentId)!.File!.DesignerPath)!;
            await File.WriteAllTextAsync(Path.Combine(folder, "LocalsForm.Extra.cs"), "namespace Corpus\n{\n    partial class LocalsForm\n    {\n        private void Clear()\n        {\n            itemsListView.Items.Clear();\n        }\n    }\n}\n");
            Assert.Equal("itemsListView is used by the form's code (LocalsForm.Extra.cs line 7): it stays a field (GenerateMember True).",
                await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "itemsListView" }, name = "GenerateMember", value = false }));
            File.Delete(Path.Combine(folder, "LocalsForm.Extra.cs"));

            // A field other classes may see is made private first (another class may name it).
            await SetAsync(client, documentId, "Modifiers", "protected", "itemsListView");
            Assert.Equal("The field itemsListView is protected: other classes may use it. Set Modifiers to private first.",
                await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "itemsListView" }, name = "GenerateMember", value = false }));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }

        // A base class's component has a field there: True, read-only, and never a local here.
        (client, documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            string before = Text(documentId);
            JsonElement inherited = Property(await ListAsync(client, documentId, "okButton"), "GenerateMember");
            Assert.Equal("True", inherited.GetProperty("valueText").GetString());
            Assert.True(inherited.GetProperty("isReadOnly").GetBoolean());
            Assert.Contains("inherited from the base class", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "GenerateMember", value = false }), StringComparison.Ordinal);
            Assert.Equal(before, Text(documentId));
        }
    }

    [Fact]
    public async Task ALocal_IsRenamedCopiedPastedAndDeleted()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalsForm");
        await using (client)
        {
            string before = Text(documentId);
            string? code = CodeBehind(documentId);

            // Rename: the declaration, the statements and the section; the code-behind is not searched (it has no such field).
            await SetAsync(client, documentId, "Name", "nameLabel", "captionLabel");
            Assert.Contains("            System.Windows.Forms.Label nameLabel = new System.Windows.Forms.Label();\n", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("            hintToolTip.SetToolTip(nameLabel, \"What to call you\");\n", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("captionLabel", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(code, CodeBehind(documentId));
            Assert.Contains("not a valid, unused name", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Name", value = "listViewItem1" }), StringComparison.Ordinal);

            // A copy of a local is a local, under a free name.
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "nameLabel" } });
            JsonElement pasted = await CallAsync(client, "clipboard/paste", new { documentId });
            Assert.Equal(["label1"], pasted.GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()));
            await AssertGoldenAsync("Paste_Local", documentId);
            JsonElement copy = await ListAsync(client, documentId, "label1");
            Assert.Equal("False", Property(copy, "GenerateMember").GetProperty("valueText").GetString());
            Assert.Equal("Name:", Property(copy, "Text").GetProperty("valueText").GetString());

            // Delete: the declaration, the section and every statement that names it.
            await CallAsync(client, "component/delete", new { documentId, componentIds = new[] { "nameLabel" } });
            Assert.DoesNotContain("nameLabel ", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("nameLabel.", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("nameLabel)", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("nameLabel,", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("label1.Text", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("No component named nameLabel.", await RefusedAsync(client, "property/list", new { documentId, componentIds = new[] { "nameLabel" } }), StringComparison.Ordinal);

            for (int i = 0; i < 3; i++)
            {
                await CallAsync(client, "undo", new { documentId });
            }

            Assert.Equal(before, Text(documentId));
            Assert.Equal(code, CodeBehind(documentId));
        }
    }

    /// <summary>
    ///  B1 of the review: a button copied with the image list it uses (a local, pasted after the button). The pasted
    ///  button names the pasted list, a local, without <c>this.</c>; the copy of a local in a local panel too.
    /// </summary>
    [Fact]
    public async Task APaste_NamesALocalPastedLater()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalsForm");
        await using (client)
        {
            string before = Text(documentId);
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "okButton", "icons" } });
            JsonElement pasted = await CallAsync(client, "clipboard/paste", new { documentId, parentId = "buttonPanel" });
            Assert.Equal(["button1", "imageList1"], pasted.GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()));
            await AssertGoldenAsync("Paste_LocalNamedByAnother", documentId);
            string text = Text(documentId);
            Assert.DoesNotContain("this.icons", text, StringComparison.Ordinal);
            Assert.Contains("            this.button1.ImageList = imageList1;\n", text, StringComparison.Ordinal);
            Assert.Contains("            var icons = new System.Windows.Forms.ImageList(this.components);\n", text, StringComparison.Ordinal);
            Assert.Contains("            System.Windows.Forms.ImageList imageList1 = new System.Windows.Forms.ImageList(this.components);\n", text, StringComparison.Ordinal);
            Assert.Contains("            buttonPanel.Controls.Add(this.button1);\n", text, StringComparison.Ordinal);

            // The design loaded from that text: the pasted button uses the pasted list.
            Assert.Equal("False", Property(await ListAsync(client, documentId, "imageList1"), "GenerateMember").GetProperty("valueText").GetString());
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }
}
