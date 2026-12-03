// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Classes the designer opens wherever their design is: a designer part named otherwise than .Designer.cs, a
///  .designer.cs spelled in lower case, a form kept in one file, and classes without InitializeComponent (built by their
///  constructor, or a control drawn by its own code), shown as their constructor builds them and read-only; a form
///  built statement by statement in its constructor is edited in place.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class DesignPartsTests : FormServerTests
{
    private Task<JsonElement> ListAsync(TestClient client, int documentId, string id)
        => CallAsync(client, "property/list", new { documentId, componentIds = new[] { id } });

    private static string Value(JsonElement list, string name)
        => list.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == name).GetProperty("valueText").GetString()!;

    [Fact]
    public async Task APartNamedOtherwise_IsTheDesign_AndTheMainPartItsCode()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("PartsForm");
        await using (client)
        {
            Assert.Equal("PartsForm", root);
            Assert.Equal("OK", Value(await ListAsync(client, documentId, "okButton"), "Text"));
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Text", value = "Done" });
            Assert.Contains("this.okButton.Text = \"Done\";", Text(documentId), StringComparison.Ordinal);

            // The main part is the code: a handler goes there.
            await CallAsync(client, "event/set", new { documentId, componentId = "okButton", eventName = "Click", handler = "okButton_Click" });
            await CallAsync(client, "document/save", new { documentId });
            Assert.Contains("private void okButton_Click(object sender, EventArgs e)", File.ReadAllText(Path.Combine(_sample.Directory, "PartsForm.cs")), StringComparison.Ordinal);
            Assert.Contains("this.okButton.Text = \"Done\";", File.ReadAllText(Path.Combine(_sample.Directory, "PartsForm.Layout.cs")), StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(_sample.Directory, "PartsForm.Designer.cs")));
        }
    }

    [Fact]
    public async Task ThePartNamedOtherwise_OpensTheSameDesign()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("PartsForm.Layout");
        await using (client)
        {
            Assert.Equal("PartsForm", root);
            Assert.Equal("OK", Value(await ListAsync(client, documentId, "okButton"), "Text"));
            Assert.EndsWith("PartsForm.Layout.cs", _server.Documents.Find(documentId)!.File!.DesignerPath, StringComparison.Ordinal);
            Assert.EndsWith("PartsForm.cs", _server.Documents.Find(documentId)!.File!.CodePath, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ALowerCaseDesignerFile_IsFound()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LowerCaseForm");
        await using (client)
        {
            Assert.Equal("LowerCaseForm", root);
            Assert.Equal("Lower case", Value(await ListAsync(client, documentId, root), "Text"));
        }
    }

    [Fact]
    public async Task AFormKeptInOneFile_IsDesigned_ItsHandlersInTheSameFile()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("OneFileForm");
        await using (client)
        {
            Assert.Equal("OneFileForm", root);
            Assert.Equal("One file", Value(await ListAsync(client, documentId, "titleLabel"), "Text"));
            await CallAsync(client, "event/set", new { documentId, componentId = "titleLabel", eventName = "Click", handler = "titleLabel_Click" });
            string text = Text(documentId);
            Assert.Contains("this.titleLabel.Click += new System.EventHandler(this.titleLabel_Click);", text, StringComparison.Ordinal);
            Assert.Contains("private void titleLabel_Click(object sender, EventArgs e)", text, StringComparison.Ordinal);

            await CallAsync(client, "document/save", new { documentId });
            string saved = File.ReadAllText(Path.Combine(_sample.Directory, "OneFileForm.cs"));
            Assert.Contains("private void titleLabel_Click(object sender, EventArgs e)", saved, StringComparison.Ordinal);
            Assert.Contains("public OneFileForm()", saved, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AClassBuiltInALoop_IsShownAsItRuns_ReadOnly()
    {
        TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await client.RequestAsync(TestClient.InitializeJson);
        await using (client)
        {
            JsonElement opened = await CallAsync(client, "document/open", new { path = "LoopForm.cs" });
            int documentId = opened.GetProperty("documentId").GetInt32();
            Assert.Contains("InitializeComponent", opened.GetProperty("readOnlyReason").GetString(), StringComparison.Ordinal);

            // What the constructor set and built: the form's text, and the buttons its loop made (on the surface).
            string root = opened.GetProperty("rootComponentId").GetString()!;
            Assert.Equal("Loop", Value(await ListAsync(client, documentId, root), "Text"));
            Assert.True(await Core.Platform.UiThread.Current.InvokeAsync(() =>
                ((System.Windows.Forms.Form)_server.Documents.Find(documentId)!.File!.Design!.Root).Controls.Cast<System.Windows.Forms.Control>().Count(c => c.Text.StartsWith("Button ", StringComparison.Ordinal)) == 3));

            // Nothing is edited, and nothing is written.
            string code = File.ReadAllText(Path.Combine(_sample.Directory, "LoopForm.cs"));
            JsonElement refused = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 900, method = "property/set", @params = new { documentId, componentIds = new[] { root }, name = "Text", value = "Edited" } }));
            Assert.True(refused.TryGetProperty("error", out _));
            await CallAsync(client, "document/save", new { documentId });
            Assert.Equal(code, File.ReadAllText(Path.Combine(_sample.Directory, "LoopForm.cs")));
            Assert.False(File.Exists(Path.Combine(_sample.Directory, "LoopForm.Designer.cs")));
        }
    }

    /// <summary>
    ///  A form whose constructor builds it statement by statement is edited where its code stands: a value in an
    ///  object initializer changes there, a reset removes its element, a new value is a new element, a new control's
    ///  statements follow its creation, a handler goes in the same file, and a local is a component.
    /// </summary>
    [Fact]
    public async Task AFormBuiltByItsConstructor_IsEditedInPlace()
    {
        TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await client.RequestAsync(TestClient.InitializeJson);
        await using (client)
        {
            JsonElement opened = await CallAsync(client, "document/open", new { path = "CodeFirstForm.cs" });
            int documentId = opened.GetProperty("documentId").GetInt32();
            Assert.False(opened.TryGetProperty("readOnlyReason", out JsonElement reason) && reason.ValueKind == JsonValueKind.String);
            Assert.DoesNotContain(opened.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("code").GetString() == "WFD4006");
            string root = opened.GetProperty("rootComponentId").GetString()!;
            Assert.Equal("CodeFirstForm", root);
            Assert.Equal("Code first", Value(await ListAsync(client, documentId, root), "Text"));
            Assert.Equal("Save", Value(await ListAsync(client, documentId, "saveButton"), "Text"));
            Assert.Equal("Built in the constructor", Value(await ListAsync(client, documentId, "noteLabel"), "Text"));

            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Text", value = "Edited" });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "saveButton" }, name = "Text", value = "Store" });
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "saveButton" }, name = "Size" });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "noteLabel" }, name = "ForeColor", value = "Red" });
            await CallAsync(client, "event/set", new { documentId, componentId = "saveButton", eventName = "Click", handler = "saveButton_Click" });
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.CheckBox", bounds = new { x = 150, y = 100, width = 0, height = 0 }, parentId = root });

            string text = Text(documentId);
            Assert.Contains("            Text = \"Edited\";", text, StringComparison.Ordinal);
            Assert.Contains("saveButton = new Button { Text = \"Store\", Location = new Point(12, 12) };", text, StringComparison.Ordinal);
            Assert.Contains("var noteLabel = new Label { Text = \"Built in the constructor\", Location = new Point(12, 60), AutoSize = true, ForeColor = Color.Red };", text, StringComparison.Ordinal);
            Assert.Contains("this.saveButton.Click += new System.EventHandler(this.saveButton_Click);", text, StringComparison.Ordinal);
            Assert.Contains("private void saveButton_Click(object sender, EventArgs e)", text, StringComparison.Ordinal);
            // The file names its types bare (new Button, new Point): new code does too.
            Assert.Contains("this.checkBox1 = new CheckBox();", text, StringComparison.Ordinal);
            Assert.DoesNotContain("// ", text[text.IndexOf("public CodeFirstForm()", StringComparison.Ordinal)..], StringComparison.Ordinal);

            // The same file, saved; no designer file.
            await CallAsync(client, "document/save", new { documentId });
            Assert.Equal(text.ReplaceLineEndings(), File.ReadAllText(Path.Combine(_sample.Directory, "CodeFirstForm.cs")).ReplaceLineEndings());
            Assert.False(File.Exists(Path.Combine(_sample.Directory, "CodeFirstForm.Designer.cs")));

            // Deleted: its creation with its initializer, its field, its Controls.Add and its handler's hookup.
            await CallAsync(client, "component/delete", new { documentId, componentIds = new[] { "saveButton" } });
            text = Text(documentId);
            Assert.DoesNotContain("saveButton =", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Controls.Add(saveButton)", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Button saveButton;", text, StringComparison.Ordinal);
            Assert.DoesNotContain("saveButton.Click +=", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AControlDrawnByItsCode_IsShownAsItself()
    {
        TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await client.RequestAsync(TestClient.InitializeJson);
        await using (client)
        {
            JsonElement opened = await CallAsync(client, "document/open", new { path = "RatingControl.cs" });
            int documentId = opened.GetProperty("documentId").GetInt32();
            Assert.True(opened.TryGetProperty("readOnlyReason", out _));
            Assert.Equal("Corpus.RatingControl", await Core.Platform.UiThread.Current.InvokeAsync(() => _server.Documents.Find(documentId)!.File!.Design!.Root.GetType().FullName));
            Assert.Equal("3", Value(await ListAsync(client, documentId, opened.GetProperty("rootComponentId").GetString()!), "Value"));
        }
    }

    /// <summary>A class with InitializeComponent whose constructor also creates components: the designer says it shows InitializeComponent's, as Visual Studio does.</summary>
    [Fact]
    public async Task ComponentsTheConstructorAlsoCreates_AreNoted()
    {
        File.WriteAllText(Path.Combine(_sample.Directory, "PartsForm.cs"), File.ReadAllText(Path.Combine(_sample.Directory, "PartsForm.cs"))
            .Replace("InitializeComponent();", "InitializeComponent();\n            Controls.Add(new Label { Text = \"Extra\" });", StringComparison.Ordinal));
        TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await client.RequestAsync(TestClient.InitializeJson);
        await using (client)
        {
            JsonElement opened = await CallAsync(client, "document/open", new { path = "PartsForm.cs" });
            Assert.Contains(opened.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("code").GetString() == "WFD4006");
        }
    }
}
