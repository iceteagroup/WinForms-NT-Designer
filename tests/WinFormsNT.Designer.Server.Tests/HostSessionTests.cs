// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>Phase 10: a server for an IDE host (VS Code) leaves the text to the host.</summary>
[Collection(nameof(ProjectTests))]
public sealed class HostSessionTests : FormServerTests
{
    private protected override HostKind Host => HostKind.VSCode;

    /// <summary>A designer edit is sent as document/sourceChanged; save writes nothing (the host saves) and the document is clean.</summary>
    [Fact]
    public async Task Save_WritesNothing_TheHostSaves()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string path = Path.Combine(_sample.Directory, "LoginForm.Designer.cs");
            string onDisk = File.ReadAllText(path);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Text", value = "Go" });
            JsonElement changed = Params(await client.WaitForNotificationAsync("document/sourceChanged"));
            Assert.Equal(path, changed.GetProperty("path").GetString());
            Assert.Contains("Go", changed.GetProperty("edits")[0].GetProperty("newText").GetString(), StringComparison.Ordinal);

            await CallAsync(client, "document/save", new { documentId });
            Assert.Equal(onDisk, File.ReadAllText(path));
            Assert.False(_server.Documents.Find(documentId)!.File!.IsDirty);
        }
    }

    /// <summary>document/reload takes the host's text: the design follows it, and the designer's undo history ends there.</summary>
    [Fact]
    public async Task Reload_TakesTheHostsText_AndEndsTheUndoHistory()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Text", value = "Go" });
            string text = Text(documentId).Replace("this.okButton.Text = \"Go\";", "this.okButton.Text = \"Proceed\";", StringComparison.Ordinal);
            await CallAsync(client, "document/reload", new { documentId, path = Path.Combine(_sample.Directory, "LoginForm.Designer.cs"), text });

            Assert.Equal(text, Text(documentId));
            JsonElement list = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "okButton" } });
            Assert.Equal("Proceed", list.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Text").GetProperty("valueText").GetString());
            JsonElement states = await CallAsync(client, "command/status", new { documentId });
            Assert.False(states.GetProperty("states").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean());
        }
    }
}
