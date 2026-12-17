// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 7.2: events. <c>event/list</c> gives the handler wired to each event; <c>event/set</c> creates a stub in the
///  code-behind and wires it in the designer file, one transaction over both (golden files), undone in one step and
///  saved together. LoginForm: okButton.Click is wired to okButton_Click.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class EventTests : FormServerTests
{
    private string Code(int documentId) => _server.Documents.Find(documentId)!.File!.CodeText!;

    /// <summary>Compares the code-behind with Golden/<paramref name="name"/>.cs (UPDATE_GOLDEN=1 writes it).</summary>
    private async Task AssertCodeGoldenAsync(string name, int documentId)
    {
        string path = Path.Combine(WinFormsNT.Designer.Tests.Shared.SampleProject.RepoRoot, "tests", "WinFormsNT.Designer.Server.Tests", "Golden", name + ".cs");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            await File.WriteAllTextAsync(path, Code(documentId));
        }

        Assert.True(File.Exists(path), $"{path} is missing; run the tests with UPDATE_GOLDEN=1 and review it.");
        Assert.Equal(await File.ReadAllTextAsync(path), Code(documentId));
    }

    private static JsonElement Event(JsonElement list, string name) => list.GetProperty("events").EnumerateArray().Single(e => e.GetProperty("name").GetString() == name);

    [Fact]
    public async Task TheList_GivesTheWiredHandler_AndTheCompatibleMethods()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement click = Event(await CallAsync(client, "event/list", new { documentId, componentId = "okButton" }), "Click");
            Assert.Equal("okButton_Click", click.GetProperty("handler").GetString());
            Assert.Equal("System.EventHandler", click.GetProperty("delegateTypeName").GetString());
            Assert.Equal(["okButton_Click"], click.GetProperty("compatible").EnumerateArray().Select(e => e.GetString()));

            JsonElement keyDown = Event(await CallAsync(client, "event/list", new { documentId, componentId = "userTextBox" }), "KeyDown");
            Assert.False(keyDown.TryGetProperty("handler", out JsonElement h) && h.ValueKind == JsonValueKind.String);
            Assert.Empty(keyDown.GetProperty("compatible").EnumerateArray());
        }
    }

    [Fact]
    public async Task CreatingAHandler_AddsAStub_AndWiresIt_InOneStep()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string designer = Text(documentId);
            string code = Code(documentId);
            JsonElement result = await CallAsync(client, "event/set", new { documentId, componentId = "cancelButton", eventName = "Click", handler = "" });
            Assert.Equal("cancelButton_Click", result.GetProperty("handler").GetString());
            Assert.EndsWith("LoginForm.cs", result.GetProperty("path").GetString(), StringComparison.Ordinal);
            // The caret goes inside the new body: the empty line after the brace.
            Assert.Equal(19, result.GetProperty("line").GetInt32());
            await AssertGoldenAsync("Event_Stub", documentId);
            await AssertCodeGoldenAsync("Event_Stub", documentId);

            // Both files are reported; the outline and the event list follow.
            JsonElement[] changed = [.. client.Notifications.Where(n => n.GetProperty("method").GetString() == "document/sourceChanged")];
            Assert.Contains(changed, n => Params(n).GetProperty("path").GetString()!.EndsWith("LoginForm.cs", StringComparison.Ordinal));
            Assert.Equal("cancelButton_Click", Event(await CallAsync(client, "event/list", new { documentId, componentId = "cancelButton" }), "Click").GetProperty("handler").GetString());

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(designer, Text(documentId));
            Assert.Equal(code, Code(documentId));
        }
    }

    [Fact]
    public async Task TheDefaultEvent_IsCreatedForADoubleClick()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement result = await CallAsync(client, "event/set", new { documentId, componentId = "userTextBox", eventName = "", handler = "" });
            Assert.Equal("userTextBox_TextChanged", result.GetProperty("handler").GetString());
            Assert.Contains("this.userTextBox.TextChanged += new System.EventHandler(this.userTextBox_TextChanged);", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("private void userTextBox_TextChanged(object sender, EventArgs e)", Code(documentId), StringComparison.Ordinal);

            // The root's: Form1_Load.
            result = await CallAsync(client, "event/set", new { documentId, componentId = root, eventName = "", handler = "" });
            Assert.Equal("LoginForm_Load", result.GetProperty("handler").GetString());
            Assert.Contains("this.Load += new System.EventHandler(this.LoginForm_Load);", Text(documentId), StringComparison.Ordinal);

            // A second double click goes to the handler already there: nothing changes.
            string text = Text(documentId);
            result = await CallAsync(client, "event/set", new { documentId, componentId = "userTextBox", eventName = "", handler = "" });
            Assert.Equal("userTextBox_TextChanged", result.GetProperty("handler").GetString());
            Assert.Equal(text, Text(documentId));
        }
    }

    /// <summary>A handler written with <c>object? sender</c> (nullable on) is the event's handler: a double click goes to it.</summary>
    [Fact]
    public async Task AHandlerWithANullableSender_Matches()
    {
        string path = Path.Combine(_sample.Directory, "LoginForm.cs");
        File.WriteAllText(path, File.ReadAllText(path).Replace("okButton_Click(object sender, EventArgs e)", "okButton_Click(object? sender, EventArgs? e)", StringComparison.Ordinal));
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            Assert.Contains("okButton_Click(object? sender", Code(documentId), StringComparison.Ordinal);
            JsonElement click = Event(await CallAsync(client, "event/list", new { documentId, componentId = "okButton" }), "Click");
            Assert.Equal(["okButton_Click"], click.GetProperty("compatible").EnumerateArray().Select(e => e.GetString()));

            string text = Text(documentId);
            JsonElement result = await CallAsync(client, "event/set", new { documentId, componentId = "okButton", eventName = "", handler = "" });
            Assert.Equal("okButton_Click", result.GetProperty("handler").GetString());
            Assert.True(result.GetProperty("line").GetInt32() > 0);
            Assert.Equal(text, Text(documentId));

            // Another event of the same delegate can be wired to it too.
            await CallAsync(client, "event/set", new { documentId, componentId = "cancelButton", eventName = "Click", handler = "okButton_Click" });
            Assert.Contains("this.cancelButton.Click += new System.EventHandler(this.okButton_Click);", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task WiringAnExistingMethod_ChangesOnlyTheDesignerFile_AndUnwiringKeepsTheMethod()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string code = Code(documentId);
            await CallAsync(client, "event/set", new { documentId, componentId = "cancelButton", eventName = "Click", handler = "okButton_Click" });
            Assert.Contains("this.cancelButton.Click += new System.EventHandler(this.okButton_Click);", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(code, Code(documentId));

            await CallAsync(client, "event/set", new { documentId, componentId = "okButton", eventName = "Click", handler = (string?)null });
            Assert.DoesNotContain("this.okButton.Click +=", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(code, Code(documentId));
        }
    }

    [Fact]
    public async Task BadHandlers_AreRefused_AndNothingChanges()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string designer = Text(documentId);
            string code = Code(documentId);
            foreach ((string component, string evt, string handler) in new[] { ("okButton", "Click", "1bad"), ("okButton", "Click", "class"), ("userTextBox", "KeyDown", "okButton_Click"), ("okButton", "NoSuchEvent", "x") })
            {
                JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 980, method = "event/set", @params = new { documentId, componentId = component, eventName = evt, handler } }));
                Assert.Equal(-32602, response.GetProperty("error").GetProperty("code").GetInt32());
            }

            Assert.Equal(designer, Text(documentId));
            Assert.Equal(code, Code(documentId));
        }
    }

    [Fact]
    public async Task Saving_WritesBothFiles()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "event/set", new { documentId, componentId = "cancelButton", eventName = "Click", handler = "" });
            await CallAsync(client, "document/save", new { documentId });
            Assert.Contains("cancelButton_Click", await File.ReadAllTextAsync(Path.Combine(_sample.Directory, "LoginForm.cs")), StringComparison.Ordinal);
            Assert.Contains("this.cancelButton.Click +=", await File.ReadAllTextAsync(Path.Combine(_sample.Directory, "LoginForm.Designer.cs")), StringComparison.Ordinal);
        }
    }
}
