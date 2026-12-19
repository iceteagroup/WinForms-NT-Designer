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

    /// <summary>
    ///  The eye and the padlock (component/setDesignFlags): a row says whether its control is hidden on the surface and
    ///  whether it is locked, as the .resx keeps them; the root has neither. Hiding leaves the code alone (Visible is
    ///  not written), takes the control and its children off the surface, and undoes in one step.
    /// </summary>
    [Fact]
    public async Task TheEyeAndPadlock_HideOnTheSurfaceAndLock_InTheResx()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GroupsForm");
        await using (client)
        {
            string before = Text(documentId);
            (double x, double y) = Center((await SelectAsync(client, documentId, "previewPanel")).Single(g => g.GetProperty("id").GetString() == "previewPanel:border"));
            Assert.Equal("previewPanel", await HitAsync(client, documentId, x, y));
            JsonElement tree = (await CallAsync(client, "outline/get", new { documentId })).GetProperty("root");
            Assert.False(tree.TryGetProperty("isHidden", out _));
            Assert.False(tree.TryGetProperty("isLocked", out _));
            Assert.False(Child(tree, "previewPanel").GetProperty("isHidden").GetBoolean());
            Assert.False(Child(tree, "previewPanel").GetProperty("isLocked").GetBoolean());

            await CallAsync(client, "component/setDesignFlags", new { documentId, componentIds = new[] { "previewPanel" }, isHidden = true });
            await CallAsync(client, "component/setDesignFlags", new { documentId, componentIds = new[] { "largeRadio" }, isLocked = true });
            Assert.Equal(before, Text(documentId));
            tree = (await CallAsync(client, "outline/get", new { documentId })).GetProperty("root");
            Assert.True(Child(tree, "previewPanel").GetProperty("isHidden").GetBoolean());
            Assert.False(Child(Child(tree, "previewPanel"), "previewLabel").GetProperty("isHidden").GetBoolean());
            Assert.True(Child(Child(tree, "optionsGroup"), "largeRadio").GetProperty("isLocked").GetBoolean());
            Assert.False(Child(Child(tree, "optionsGroup"), "mediumRadio").GetProperty("isLocked").GetBoolean());

            // Off the surface: the panel is not hit (the form is), and the property grid still says Visible is True.
            Assert.Equal(root, await HitAsync(client, documentId, x, y));
            JsonElement visible = (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "previewPanel" } }))
                .GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Visible");
            Assert.Equal("True", visible.GetProperty("valueText").GetString());

            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            tree = (await CallAsync(client, "outline/get", new { documentId })).GetProperty("root");
            Assert.False(Child(tree, "previewPanel").GetProperty("isHidden").GetBoolean());
            Assert.False(Child(Child(tree, "optionsGroup"), "largeRadio").GetProperty("isLocked").GetBoolean());

            // The root is neither hidden nor locked here.
            JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 971, method = "component/setDesignFlags", @params = new { documentId, componentIds = new[] { root }, isHidden = true } }));
            Assert.Equal(-32602, response.GetProperty("error").GetProperty("code").GetInt32());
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
