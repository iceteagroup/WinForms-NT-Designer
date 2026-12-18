// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  VB forms in the server: a copy of samples/VbForms (a .vbproj) built and opened as an IDE opens it, from the
///  .vb or the .Designer.vb file. Edits, events (Handles), renames, undo and save write VB, and the project builds
///  again after them.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class VisualBasicTests : FormServerTests
{
    private protected override WinFormsNT.Designer.Tests.Shared.SampleProject CreateSample() => WinFormsNT.Designer.Tests.Shared.SampleProject.Copy("VbForms");

    private protected override string Extension => ".vb";

    private DesignerFile File(int documentId) => _server.Documents.Find(documentId)!.File!;

    private static JsonElement Event(JsonElement list, string name) => list.GetProperty("events").EnumerateArray().Single(e => e.GetProperty("name").GetString() == name);

    private string Disk(string name) => System.IO.File.ReadAllText(Path.Combine(_sample.Directory, name));

    [Fact]
    public async Task AVbForm_Opens_FromEitherFile()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            Assert.Equal("LoginForm", root);
            DesignerFile file = File(documentId);
            Assert.True(file.IsVisualBasic);
            Assert.EndsWith("LoginForm.Designer.vb", file.DesignerPath, StringComparison.Ordinal);
            Assert.EndsWith("LoginForm.vb", file.CodePath, StringComparison.Ordinal);
            Assert.Equal(Disk("LoginForm.Designer.vb"), file.Text);
            Assert.False(file.IsDirty);

            // The host is sent the VB text.
            JsonElement source = await CallAsync(client, "document/source", new { documentId });
            Assert.Equal(Disk("LoginForm.Designer.vb"), source.GetProperty("text").GetString());

            JsonElement opened = await CallAsync(client, "document/open", new { path = "ListsForm.Designer.vb" });
            Assert.Equal("ListsForm", opened.GetProperty("rootComponentId").GetString());
        }
    }

    [Fact]
    public async Task SettingAProperty_WritesVb_UndoesAndSaves()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string before = File(documentId).Text;
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "UserLabel" }, name = "Text", value = "Login:" });
            Assert.Contains("        Me.UserLabel.Text = \"Login:\"\n", File(documentId).Text, StringComparison.Ordinal);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "OkButton" }, name = "BackColor", value = "255, 192, 128" });
            Assert.Contains("Me.OkButton.BackColor = System.Drawing.Color.FromArgb(CType(CType(255, Byte), Integer), CType(CType(192, Byte), Integer), CType(CType(128, Byte), Integer))", File(documentId).Text, StringComparison.Ordinal);

            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, File(documentId).Text);
            await CallAsync(client, "redo", new { documentId });

            await CallAsync(client, "document/save", new { documentId });
            Assert.Equal(File(documentId).Text, Disk("LoginForm.Designer.vb"));
            Assert.False(File(documentId).IsDirty);
        }
    }

    [Fact]
    public async Task Events_AreTheHandlesClauses()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement textChanged = Event(await CallAsync(client, "event/list", new { documentId, componentId = "PasswordTextBox" }), "TextChanged");
            Assert.Equal("Credentials_TextChanged", textChanged.GetProperty("handler").GetString());
            Assert.Contains("OkButton_Click", textChanged.GetProperty("compatible").EnumerateArray().Select(e => e.GetString()));
            Assert.Equal("LoginForm_FormClosing", Event(await CallAsync(client, "event/list", new { documentId, componentId = "LoginForm" }), "FormClosing").GetProperty("handler").GetString());
        }
    }

    /// <summary>A new handler: a VB stub in the code file, wired by its Handles clause; the designer file does not change.</summary>
    [Fact]
    public async Task ANewHandler_IsAStubWithHandles()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string designer = File(documentId).Text;
            string code = File(documentId).CodeText!;
            JsonElement result = await CallAsync(client, "event/set", new { documentId, componentId = "CancelButton_", eventName = "Click", handler = "" });
            Assert.Equal("CancelButton__Click", result.GetProperty("handler").GetString());
            Assert.EndsWith("LoginForm.vb", result.GetProperty("path").GetString(), StringComparison.Ordinal);
            Assert.Contains("    Private Sub CancelButton__Click(sender As Object, e As EventArgs) Handles CancelButton_.Click\n\n    End Sub\n", File(documentId).CodeText, StringComparison.Ordinal);
            Assert.Equal(designer, File(documentId).Text);
            int line = result.GetProperty("line").GetInt32();
            Assert.Equal("", File(documentId).CodeText!.Split('\n')[line - 1].Trim());

            // A key event's stub has its arguments' type, short (System.Windows.Forms is imported by the project).
            await CallAsync(client, "event/set", new { documentId, componentId = "UserTextBox", eventName = "KeyDown", handler = "" });
            Assert.Contains("Private Sub UserTextBox_KeyDown(sender As Object, e As KeyEventArgs) Handles UserTextBox.KeyDown", File(documentId).CodeText, StringComparison.Ordinal);

            // An existing handler for another event: one more Handles item.
            await CallAsync(client, "event/set", new { documentId, componentId = "RememberCheckBox", eventName = "CheckedChanged", handler = "credentials_textchanged" });
            Assert.Contains("Handles UserTextBox.TextChanged, PasswordTextBox.TextChanged, RememberCheckBox.CheckedChanged", File(documentId).CodeText, StringComparison.Ordinal);

            // Removing a handler takes its Handles item away; the method stays.
            await CallAsync(client, "event/set", new { documentId, componentId = "IdleTimer", eventName = "Tick", handler = (string?)null });
            Assert.Contains("    Private Sub IdleTimer_Tick(sender As Object, e As EventArgs)\n", File(documentId).CodeText, StringComparison.Ordinal);

            foreach (int _ in Enumerable.Range(0, 4))
            {
                await CallAsync(client, "undo", new { documentId });
            }

            Assert.Equal(code, File(documentId).CodeText);
            Assert.Equal(designer, File(documentId).Text);
        }
    }

    [Fact]
    public async Task ARename_RenamesTheDesignerFile_TheCode_AndTheHandles()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "OkButton" }, name = "Name", value = "SignInButton" });
            DesignerFile file = File(documentId);
            Assert.Contains("Me.SignInButton = New System.Windows.Forms.Button()", file.Text, StringComparison.Ordinal);
            Assert.Contains("Me.AcceptButton = Me.SignInButton", file.Text, StringComparison.Ordinal);
            Assert.Contains("Friend WithEvents SignInButton As System.Windows.Forms.Button", file.Text, StringComparison.Ordinal);
            Assert.Contains("Private Sub OkButton_Click(sender As Object, e As EventArgs) Handles SignInButton.Click", file.CodeText, StringComparison.Ordinal);
            Assert.Contains("        SignInButton.Enabled = UserTextBox.Text.Length > 0", file.CodeText, StringComparison.Ordinal);
            Assert.DoesNotContain("OkButton.", file.CodeText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AddingAndDeletingComponents_WritesVb_AndTheProjectBuilds()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("ContactForm");
        await using (client)
        {
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.CheckBox", bounds = new { x = 20, y = 110, width = 0, height = 0 }, parentId = root });
            string name = added.GetProperty("componentId").GetString()!;
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Timer", bounds = new { x = 0, y = 0, width = 0, height = 0 }, parentId = root });
            DesignerFile file = File(documentId);
            Assert.Contains($"    Friend WithEvents {name} As System.Windows.Forms.CheckBox\n", file.Text, StringComparison.Ordinal);
            Assert.Contains($"        Me.{name} = New System.Windows.Forms.CheckBox()\n", file.Text, StringComparison.Ordinal);
            Assert.Contains("New System.Windows.Forms.Timer(Me.components)", file.Text, StringComparison.Ordinal);
            Assert.Contains("Me.components = New System.ComponentModel.Container()", file.Text, StringComparison.Ordinal);

            await CallAsync(client, "event/set", new { documentId, componentId = name, eventName = "", handler = "" });
            await CallAsync(client, "component/delete", new { documentId, componentIds = new[] { "SaveButton" } });
            Assert.DoesNotContain("SaveButton", file.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("Handles SaveButton", file.CodeText, StringComparison.Ordinal);

            // Saved, the project builds with the designer's VB.
            await CallAsync(client, "document/save", new { documentId });
            JsonElement build = await CallAsync(client, "project/build", new { });
            Assert.True(build.GetProperty("succeeded").GetBoolean(), build.ToString());
        }
    }

    [Fact]
    public async Task AReplacedCodeFile_ChangesTheEvents()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListsForm");
        await using (client)
        {
            DesignerFile file = File(documentId);
            string code = file.CodeText!.Replace("Handles FruitList.SelectedIndexChanged", "Handles FruitList.SelectedIndexChanged, SizeCombo.SelectedIndexChanged", StringComparison.Ordinal);
            await CallAsync(client, "document/reload", new { documentId, path = file.CodePath, text = code });
            JsonElement changed = Event(await CallAsync(client, "event/list", new { documentId, componentId = "SizeCombo" }), "SelectedIndexChanged");
            Assert.Equal("FruitList_SelectedIndexChanged", changed.GetProperty("handler").GetString());
        }
    }

    [Fact]
    public async Task InheritedForm_ShowsTheVbBaseFormsComponents()
    {
        (TestClient client, int documentId, _) = await OpenAsync("DerivedForm");
        await using (client)
        {
            JsonElement list = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "OkButton" } });
            Assert.Contains(list.GetProperty("properties").EnumerateArray(), p => p.GetProperty("name").GetString() == "Text");
            Assert.Equal("OkButton_Click", Event(await CallAsync(client, "event/list", new { documentId, componentId = "OkButton" }), "Click").GetProperty("handler").GetString());
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "OkButton" }, name = "Text", value = "Done" });
            Assert.Contains("        Me.OkButton.Text = \"Done\"\n", File(documentId).Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AStatementKeptAsWritten_RefusesAChangeOfIt()
    {
        (TestClient client, int documentId, _) = await OpenAsync("HandEditedForm");
        await using (client)
        {
            DesignerFile file = File(documentId);
            Assert.Contains(file.Design!.Diagnostics, d => d.Code == "WFD4002" && d.Line == 39);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "TitleLabel" }, name = "Text", value = "Things" });
            Assert.Contains("Me.TitleLabel.Text = \"Things\"", file.Text, StringComparison.Ordinal);
            Assert.Contains("        With Me.ItemsList\n", file.Text, StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  A VB form kept in one file is designed as a C# one is: the file is the design and the code, a new handler is a
    ///  stub with Handles in the same file, a rename reaches the user's code and the Handles clauses, and it builds.
    /// </summary>
    [Fact]
    public async Task AVbFormKeptInOneFile_IsDesigned_ItsHandlersInTheSameFile()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("OneFileForm");
        await using (client)
        {
            Assert.Equal("OneFileForm", root);
            DesignerFile file = File(documentId);
            Assert.True(file.IsVisualBasic);
            Assert.True(file.OneFile);
            Assert.EndsWith("OneFileForm.vb", file.DesignerPath, StringComparison.Ordinal);
            Assert.Null(file.CodePath);
            Assert.Equal(Disk("OneFileForm.vb"), file.Text);
            Assert.Equal("GreetButton_Click", Event(await CallAsync(client, "event/list", new { documentId, componentId = "GreetButton" }), "Click").GetProperty("handler").GetString());

            string before = file.Text;
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "TitleLabel" }, name = "Text", value = "Edited" });
            Assert.Contains("        Me.TitleLabel.Text = \"Edited\"\n", file.Text, StringComparison.Ordinal);
            Assert.Contains("    Public Sub New()\n        InitializeComponent()\n    End Sub\n", file.Text, StringComparison.Ordinal);

            // A new handler: its stub, with its Handles item, in the same file; the existing handler stays one.
            JsonElement result = await CallAsync(client, "event/set", new { documentId, componentId = "TitleLabel", eventName = "Click", handler = "" });
            Assert.Equal("TitleLabel_Click", result.GetProperty("handler").GetString());
            Assert.Contains("    Private Sub TitleLabel_Click(sender As Object, e As EventArgs) Handles TitleLabel.Click\n\n    End Sub\n", file.Text, StringComparison.Ordinal);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(file.Text, "Handles GreetButton.Click"));
            Assert.DoesNotContain("AddHandler", file.Text, StringComparison.Ordinal);

            // An existing handler for another event: one more Handles item.
            await CallAsync(client, "event/set", new { documentId, componentId = "GreetButton", eventName = "DoubleClick", handler = "GreetButton_Click" });
            Assert.Contains("Handles GreetButton.Click, GreetButton.DoubleClick", file.Text, StringComparison.Ordinal);

            // A rename: the design, the user's code and the Handles clauses.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "TitleLabel" }, name = "Name", value = "HeadingLabel" });
            Assert.Contains("Friend WithEvents HeadingLabel As System.Windows.Forms.Label", file.Text, StringComparison.Ordinal);
            Assert.Contains("Me.HeadingLabel.Text = \"Edited\"", file.Text, StringComparison.Ordinal);
            Assert.Contains("        HeadingLabel.Text = \"Hello\"\n", file.Text, StringComparison.Ordinal);
            Assert.Contains("Handles HeadingLabel.Click", file.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("TitleLabel.", file.Text, StringComparison.Ordinal);

            // Removing a handler takes its Handles item away; the method stays.
            await CallAsync(client, "event/set", new { documentId, componentId = "GreetButton", eventName = "DoubleClick", handler = (string?)null });
            Assert.Contains("    Private Sub GreetButton_Click(sender As Object, e As EventArgs) Handles GreetButton.Click\n", file.Text, StringComparison.Ordinal);

            foreach (int _ in Enumerable.Range(0, 5))
            {
                await CallAsync(client, "undo", new { documentId });
            }

            Assert.Equal(before, file.Text);
            foreach (int _ in Enumerable.Range(0, 5))
            {
                await CallAsync(client, "redo", new { documentId });
            }

            // Saved, the one file is written (no .Designer.vb), and the project builds with it.
            await CallAsync(client, "document/save", new { documentId });
            Assert.Equal(file.Text, Disk("OneFileForm.vb"));
            Assert.False(System.IO.File.Exists(Path.Combine(_sample.Directory, "OneFileForm.Designer.vb")));
            JsonElement build = await CallAsync(client, "project/build", new { });
            Assert.True(build.GetProperty("succeeded").GetBoolean(), build.ToString());
        }
    }

    /// <summary>A VB project's own resources and settings are not written yet (TODO(phase-vb)): the change is refused, nothing changes.</summary>
    [Fact]
    public async Task AChangeOfTheProjectsResources_IsRefused()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            DesignerFile file = File(documentId);
            string before = file.Text;
            string resources = Path.Combine(_sample.Directory, "My Project", "Resources.resx");
            RpcException refused = Assert.Throws<RpcException>(() => file.Apply("Import", e => e.SetProperty("OkButton", "Text", "\"x\""), projectChanges: [(resources, text => text + " ")]));
            Assert.Equal(DesignerFile.VisualBasicProjectFilesRefusal, refused.Message);
            Assert.Equal(before, file.Text);
            Assert.False(file.IsDirty);
        }
    }
}
