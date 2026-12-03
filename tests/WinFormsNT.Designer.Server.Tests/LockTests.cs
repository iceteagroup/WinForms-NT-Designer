// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 7.3b: Lock Controls. Locked is kept in the form's .resx (golden files), as Visual Studio keeps it; a locked
///  control gets no handles, and drags and nudges leave it where it is. LoginForm has no .resx (locking creates one);
///  ResourcesForm has one (locking adds metadata to it).
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class LockTests : FormServerTests
{
    private string? Resx(int documentId) => _server.Documents.Find(documentId)!.File!.ResxText;

    private async Task AssertResxGoldenAsync(string name, int documentId)
    {
        string path = Path.Combine(WinFormsNT.Designer.Tests.Shared.SampleProject.RepoRoot, "tests", "WinFormsNT.Designer.Server.Tests", "Golden", name + ".resx");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            await File.WriteAllTextAsync(path, Resx(documentId));
        }

        Assert.True(File.Exists(path), $"{path} is missing; run the tests with UPDATE_GOLDEN=1 and review it.");
        Assert.Equal(await File.ReadAllTextAsync(path), Resx(documentId));
    }

    private static JsonElement Locked(JsonElement list) => list.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Locked");

    [Fact]
    public async Task LockingAControl_CreatesTheResx_RemovesItsHandles_AndRefusesDrags()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string designer = Text(documentId);
            Assert.Null(Resx(documentId));
            Assert.Equal("False", Locked(await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "okButton" } })).GetProperty("valueText").GetString());

            JsonElement[] glyphs = await SelectAsync(client, documentId, "okButton");
            Assert.Contains(glyphs, g => g.GetProperty("kind").GetString() == "grabHandle");
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Locked", value = true });
            await AssertResxGoldenAsync("Lock_New", documentId);
            Assert.Equal(designer, Text(documentId));
            Assert.Equal("True", Locked(await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "okButton" } })).GetProperty("valueText").GetString());

            // No handles; a drag is refused; a nudge leaves it.
            glyphs = Glyphs(await client.WaitForNotificationAsync("glyphs/update"));
            Assert.DoesNotContain(glyphs, g => g.GetProperty("kind").GetString() == "grabHandle" && g.GetProperty("componentId").GetString() == "okButton");
            JsonElement drag = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 990, method = "drag/begin", @params = new { documentId, kind = "move", componentIds = new[] { "okButton" }, pointer = new { x = 0, y = 0 } } }));
            Assert.Equal(-32602, drag.GetProperty("error").GetProperty("code").GetInt32());
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveRight" });
            Assert.Equal(designer, Text(documentId));

            // Undo unlocks (the .resx goes); saving after locking again writes it.
            await CallAsync(client, "undo", new { documentId });
            Assert.Null(Resx(documentId));
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Locked", value = true });
            await CallAsync(client, "document/save", new { documentId });
            Assert.Contains("okButton.Locked", await File.ReadAllTextAsync(Path.Combine(_sample.Directory, "LoginForm.resx")), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task LockControls_LocksEveryControl_InTheExistingResx_AndUnlocksThemAgain()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ResourcesForm");
        await using (client)
        {
            string resx = Resx(documentId)!;
            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.lockControls" });
            await AssertResxGoldenAsync("Lock_All", documentId);
            JsonElement state = (await CallAsync(client, "command/status", new { documentId })).GetProperty("states").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "format.lockControls");
            Assert.True(state.GetProperty("checked").GetBoolean());

            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.lockControls" });
            Assert.Equal(resx, Resx(documentId));
        }
    }
}
