// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  the designer options an IDE keeps (<c>settings/changed</c>: the grid's size,
///  Snap to Grid) are applied at once to the open documents and to the ones opened later, and each page is told
///  (<c>commands/changed</c>) so its Snap to Grid toggle follows.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class SettingsTests : FormServerTests
{
    private protected override HostKind Host => HostKind.VSCode;

    private static Task SettingsAsync(TestClient client, object settings)
        => client.SendAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", method = "settings/changed", @params = settings }));

    /// <summary>The grid a drag of the document gets (the drag is cancelled).</summary>
    private async Task<(double Size, bool Snap)> GridAsync(TestClient client, int documentId)
    {
        JsonElement package = await CallAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "okButton" }, pointer = new { x = 0, y = 0 } });
        await CallAsync(client, "drag/cancel", new { sessionId = package.GetProperty("sessionId").GetString() });
        JsonElement grid = package.GetProperty("grid");
        return (grid.GetProperty("size").GetDouble(), grid.GetProperty("snapToGrid").GetBoolean());
    }

    /// <summary>Waits for a commands/changed of the document that says Snap to Grid is checked, or is not (a timeout fails the test).</summary>
    private static async Task SnapIsAsync(TestClient client, int documentId, bool expected)
    {
        while (true)
        {
            JsonElement changed = Params(await client.WaitForNotificationAsync("commands/changed", TimeSpan.FromSeconds(20)));
            if (changed.GetProperty("documentId").GetInt32() == documentId
                && changed.GetProperty("states").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "view.snapToGrid").GetProperty("checked").GetBoolean() == expected)
            {
                return;
            }
        }
    }

    [Fact]
    public async Task Settings_ApplyToOpenDocuments_OfEverySession_AndToNewOnes()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        (TestClient other, int otherId, _) = await OpenAsync("LoginForm");
        await using (client)
        await using (other)
        {
            Assert.Equal((8, false), await GridAsync(client, documentId));
            client.Notifications.Clear();
            other.Notifications.Clear();

            await SettingsAsync(client, new { gridSize = 16, snapToGrid = true });
            await SnapIsAsync(client, documentId, true);
            await SnapIsAsync(other, otherId, true);
            Assert.Equal((16, true), await GridAsync(client, documentId));
            Assert.Equal((16, true), await GridAsync(other, otherId));

            // An arrow key moves by the new grid.
            await SelectAsync(client, documentId, "okButton");
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveRight" });
            Assert.Contains("this.okButton.Location = new System.Drawing.Point(180, 104);", Text(documentId), StringComparison.Ordinal);

            // A document opened later starts with them.
            JsonElement opened = await CallAsync(client, "document/open", new { path = "LoginForm.cs" });
            Assert.Equal((16, true), await GridAsync(client, opened.GetProperty("documentId").GetInt32()));
        }
    }

    /// <summary>
    ///  "Write modern C#" (on unless the IDE turns it off; these tests' server starts with it off, --classic-code): a
    ///  document opened after it changed writes target-typed new().
    /// </summary>
    [Fact]
    public async Task ModernCode_IsTheStyleOfTheCodeWritten()
    {
        (TestClient client, _, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            await SettingsAsync(client, new { modernCode = true });
            int documentId = (await CallAsync(client, "document/open", new { path = "LoginForm.cs" })).GetProperty("documentId").GetInt32();
            await SelectAsync(client, documentId, "okButton");
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveRight" });
            Assert.Contains("this.okButton.Location = new(", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AMemberLeftOut_IsUnchanged_AndAGridSizeOutOfRange_IsIgnored()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            client.Notifications.Clear();
            await SettingsAsync(client, new { snapToGrid = true });
            await SnapIsAsync(client, documentId, true);
            Assert.Equal((8, true), await GridAsync(client, documentId));

            // A size outside 2 to 200 (the IDEs' range) is not taken; the member beside it is.
            await SettingsAsync(client, new { gridSize = 0, snapToGrid = false });
            await SnapIsAsync(client, documentId, false);
            await SettingsAsync(client, new { gridSize = -4 });
            await SettingsAsync(client, new { gridSize = 1 });
            await SettingsAsync(client, new { gridSize = 201 });
            await SettingsAsync(client, new { gridSize = 1e9 });
            await SettingsAsync(client, new { snapToGrid = true });
            await SnapIsAsync(client, documentId, true);
            Assert.Equal((8, true), await GridAsync(client, documentId));

            // A size is a whole number of design units: a keyboard move and a drag then snap alike.
            await SettingsAsync(client, new { gridSize = 12.5, snapToGrid = false });
            await SnapIsAsync(client, documentId, false);
            Assert.Equal((13, false), await GridAsync(client, documentId));
            await SettingsAsync(client, new { gridSize = 200.4, snapToGrid = true });
            await SnapIsAsync(client, documentId, true);
            Assert.Equal((200, true), await GridAsync(client, documentId));
        }
    }

    /// <summary>
    ///  The page's own toggle changes its document only; the host saying its options again (it does on every ready)
    ///  gives them to the page that asked again, and leaves the other pages' toggles.
    /// </summary>
    [Fact]
    public async Task SaidAgain_TheOptionsAreAppliedToTheSendersDocuments()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        (TestClient other, int otherId, _) = await OpenAsync("LoginForm");
        await using (client)
        await using (other)
        {
            client.Notifications.Clear();
            await SettingsAsync(client, new { gridSize = 8, snapToGrid = true });
            await SnapIsAsync(client, documentId, true);

            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.snapToGrid" });
            await CallAsync(other, "command/invoke", new { documentId = otherId, commandId = "view.snapToGrid" });
            Assert.Equal((8, false), await GridAsync(client, documentId));
            Assert.Equal((8, false), await GridAsync(other, otherId));

            client.Notifications.Clear();
            await SettingsAsync(client, new { gridSize = 8, snapToGrid = true });
            await SnapIsAsync(client, documentId, true);
            Assert.Equal((8, true), await GridAsync(client, documentId));
            Assert.Equal((8, false), await GridAsync(other, otherId));
        }
    }
}
