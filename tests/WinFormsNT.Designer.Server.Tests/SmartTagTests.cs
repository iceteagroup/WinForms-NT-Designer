// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 6.2: smart tags. The built-in text box's (a property) and split container's (a method) action lists, described
///  as data and run as one undoable change of the source (golden files).
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class SmartTagTests : FormServerTests
{
    [Fact]
    public async Task ASmartTag_IsShownOnlyForComponentsWithActions()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            Assert.Contains(await SelectAsync(client, documentId, "userTextBox"), g => g.GetProperty("kind").GetString() == "smartTag");
            // A property grid has no actions: no designer's, and no property marked with [DesignerActionList].
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.PropertyGrid", bounds = new { x = 40, y = 40, width = 0, height = 0 }, parentId = root });
            JsonElement[] glyphs = Glyphs(client.Notifications.Last(n => n.GetProperty("method").GetString() == "glyphs/update"));
            Assert.Contains(glyphs, g => g.GetProperty("id").GetString() == "propertyGrid1:border");
            Assert.DoesNotContain(glyphs, g => g.GetProperty("kind").GetString() == "smartTag");
        }
    }

    [Fact]
    public async Task APropertyItem_IsDescribed_AndSettingItChangesTheSource()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement item = Assert.Single((await CallAsync(client, "action/list", new { documentId, componentId = "userTextBox" })).GetProperty("items").EnumerateArray(), i => i.GetProperty("displayName").GetString() == "MultiLine");
            Assert.Equal("property", item.GetProperty("kind").GetString());
            JsonElement property = item.GetProperty("property");
            Assert.Equal("False", property.GetProperty("valueText").GetString());
            Assert.False(property.GetProperty("value").GetBoolean());
            Assert.Equal(["False", "True"], property.GetProperty("standardValues").EnumerateArray().Select(v => v.GetString()).Order());

            await CallAsync(client, "action/invoke", new { documentId, componentId = "userTextBox", actionId = item.GetProperty("id").GetString(), value = true });
            await AssertGoldenAsync("SmartTag_Multiline", documentId);

            // Back to the default: the statement goes, the file is as it was.
            await CallAsync(client, "action/invoke", new { documentId, componentId = "userTextBox", actionId = item.GetProperty("id").GetString(), value = false });
            Assert.Equal(original, Text(documentId));
        }
    }

    [Fact]
    public async Task AMethodItem_RunsAsOneUndoableChange()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            string original = Text(documentId);
            // The orientation item, then the shared Dock in Parent Container (or Undock) item.
            JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = "splitContainer1" })).GetProperty("items").EnumerateArray()];
            Assert.Equal(2, items.Length);
            Assert.Matches("^(Dock|Undock) in Parent Container$", items[1].GetProperty("displayName").GetString());
            JsonElement item = items[0];
            Assert.Equal(("method", "Horizontal splitter orientation"), (item.GetProperty("kind").GetString(), item.GetProperty("displayName").GetString()));

            await CallAsync(client, "action/invoke", new { documentId, componentId = "splitContainer1", actionId = item.GetProperty("id").GetString() });
            await AssertGoldenAsync("SmartTag_SplitterOrientation", documentId);

            // The item now offers the way back; one undo restores the file.
            JsonElement after = (await CallAsync(client, "action/list", new { documentId, componentId = "splitContainer1" })).GetProperty("items").EnumerateArray().First();
            Assert.Equal("Vertical splitter orientation", after.GetProperty("displayName").GetString());
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }
}
