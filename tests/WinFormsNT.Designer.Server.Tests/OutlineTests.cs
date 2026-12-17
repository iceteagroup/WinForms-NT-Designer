// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 7.2: the document outline. <c>outline/get</c> gives the control tree and the tray; the outline commands and
///  <c>component/move</c> reorder and reparent controls (golden files), each undone in one step. GroupsForm: the root has
///  previewPanel (with previewLabel) and optionsGroup (largeRadio, mediumRadio, smallRadio), front first.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class OutlineTests : FormServerTests
{
    private static string[] Children(JsonElement node) => [.. node.GetProperty("children").EnumerateArray().Select(c => c.GetProperty("id").GetString()!)];

    private static JsonElement Child(JsonElement node, string id) => node.GetProperty("children").EnumerateArray().Single(c => c.GetProperty("id").GetString() == id);

    [Fact]
    public async Task TheOutline_IsTheControlTree_FrontFirst_WithTheTray()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GroupsForm");
        await using (client)
        {
            JsonElement outline = await CallAsync(client, "outline/get", new { documentId });
            JsonElement tree = outline.GetProperty("root");
            Assert.Equal(root, tree.GetProperty("id").GetString());
            Assert.True(tree.GetProperty("acceptsChildren").GetBoolean());
            Assert.Equal(["previewPanel", "optionsGroup"], Children(tree));
            Assert.Equal(["largeRadio", "mediumRadio", "smallRadio"], Children(Child(tree, "optionsGroup")));
            Assert.True(Child(tree, "optionsGroup").GetProperty("acceptsChildren").GetBoolean());
            Assert.False(Child(Child(tree, "previewPanel"), "previewLabel").GetProperty("acceptsChildren").GetBoolean());
            Assert.Empty(outline.GetProperty("tray").EnumerateArray());
        }

        (client, documentId, _) = await OpenAsync("TimerForm");
        await using (client)
        {
            JsonElement tray = (await CallAsync(client, "outline/get", new { documentId })).GetProperty("tray");
            Assert.Contains(tray.EnumerateArray(), n => n.GetProperty("typeName").GetString() == "System.Windows.Forms.Timer");
        }
    }

    /// <summary>a strip's items are listed under it, each once: the control a ToolStripProgressBar hosts is not listed as well.</summary>
    [Fact]
    public async Task AStripsItems_AreListedOnce()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("StatusForm");
        await using (client)
        {
            JsonElement tree = (await CallAsync(client, "outline/get", new { documentId })).GetProperty("root");
            Assert.Equal(["messageStatus", "progressStatus"], Children(Child(tree, "statusStrip1")).Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    ///  The named components neither in the tree nor in the tray (a list view's column headers) come apart, for the
    ///  property grid's list of components: they are named and changed there, as in Visual Studio.
    /// </summary>
    [Fact]
    public async Task ColumnHeaders_AreListedApart()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            JsonElement outline = await CallAsync(client, "outline/get", new { documentId });
            Assert.Contains(outline.GetProperty("others").EnumerateArray(), n => n.GetProperty("id").GetString() == "nameColumn" && n.GetProperty("typeName").GetString() == "System.Windows.Forms.ColumnHeader");
        }
    }

    [Theory]
    [InlineData("smallRadio", "outline.moveUp", "Outline_MoveUp")]
    [InlineData("largeRadio", "outline.moveDown", "Outline_MoveDown")]
    [InlineData("previewLabel", "outline.promote", "Outline_Promote")]
    [InlineData("optionsGroup", "outline.demote", "Outline_Demote")]
    public async Task AnOutlineCommand_ChangesTheSource_AndUndoesInOneStep(string id, string command, string golden)
    {
        (TestClient client, int documentId, _) = await OpenAsync("GroupsForm");
        await using (client)
        {
            string before = Text(documentId);
            await SelectAsync(client, documentId, id);
            await CallAsync(client, "command/invoke", new { documentId, commandId = command });
            await AssertGoldenAsync(golden, documentId);
            await client.WaitForNotificationAsync("outline/changed");

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    [Fact]
    public async Task ADrop_ReparentsAtTheIndex_KeepingThePlaceOnScreen()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GroupsForm");
        await using (client)
        {
            string before = Text(documentId);
            await CallAsync(client, "component/move", new { documentId, componentIds = new[] { "mediumRadio" }, parentId = "previewPanel", index = 1 });
            await AssertGoldenAsync("Outline_DragInto", documentId);
            JsonElement tree = (await CallAsync(client, "outline/get", new { documentId })).GetProperty("root");
            Assert.Equal(["previewLabel", "mediumRadio"], Children(Child(tree, "previewPanel")));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    [Fact]
    public async Task InvalidDrops_AreRefused_AndNothingChanges()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GroupsForm");
        await using (client)
        {
            string text = Text(documentId);
            foreach ((string[] ids, string parent) in new[] { (new[] { "smallRadio" }, "previewLabel"), (new[] { "optionsGroup" }, "optionsGroup"), (new[] { "GroupsForm" }, "previewPanel") })
            {
                JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 970, method = "component/move", @params = new { documentId, componentIds = ids, parentId = parent, index = 0 } }));
                Assert.Equal(-32602, response.GetProperty("error").GetProperty("code").GetInt32());
            }

            Assert.Equal(text, Text(documentId));
        }
    }
}
