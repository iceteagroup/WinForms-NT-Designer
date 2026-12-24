// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  <c>[DesignerActionList]</c> on a property adds it to the smart tag, without a designer class: samples/CustomControls'
///  Sampler (Markers, Highlight, and Hidden, which is not browsable) and Gauge (Value).
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class MarkedPropertiesTests : FormServerTests
{
    private protected override SampleProject CreateSample() => SampleProject.CopyCustomControls();

    private async Task<JsonElement[]> ItemsAsync(TestClient client, int documentId, string id)
        => [.. (await CallAsync(client, "action/list", new { documentId, componentId = id })).GetProperty("items").EnumerateArray()];

    [Fact]
    public async Task MarkedProperties_AreInTheSmartTag_AsTheGridShowsThem()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SamplerForm");
        await using (client)
        {
            Assert.Contains(await SelectAsync(client, documentId, "sampler1"), g => g.GetProperty("kind").GetString() == "smartTag");
            JsonElement[] items = await ItemsAsync(client, documentId, "sampler1");
            Assert.Equal(["Highlight", "Markers"], items.Select(i => i.GetProperty("displayName").GetString()!).Order());
            Assert.Equal(["Appearance", "Data"], items.Select(i => i.GetProperty("category").GetString()!).Order());

            JsonElement[] grid = [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "sampler1" } })).GetProperty("properties").EnumerateArray()];
            foreach (JsonElement item in items)
            {
                JsonElement property = item.GetProperty("property");
                JsonElement row = grid.Single(p => p.GetProperty("name").GetString() == property.GetProperty("name").GetString());
                Assert.Equal(row.GetProperty("valueText").GetString(), property.GetProperty("valueText").GetString());
                Assert.Equal(row.GetProperty("editor").GetString(), property.GetProperty("editor").GetString());
                Assert.Equal(row.GetProperty("isReadOnly").GetBoolean(), property.GetProperty("isReadOnly").GetBoolean());
            }

            // A value is written as one undo step.
            string before = Text(documentId);
            string highlight = items.Single(i => i.GetProperty("displayName").GetString() == "Highlight").GetProperty("id").GetString()!;
            await CallAsync(client, "action/invoke", new { documentId, componentId = "sampler1", actionId = highlight, value = "Red" });
            Assert.Contains("this.sampler1.Highlight = System.Drawing.Color.Red;", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));

            // A list that cannot be replaced is changed in its editor.
            string markers = items.Single(i => i.GetProperty("displayName").GetString() == "Markers").GetProperty("id").GetString()!;
            await Assert.ThrowsAnyAsync<Exception>(() => CallAsync(client, "action/invoke", new { documentId, componentId = "sampler1", actionId = markers, value = "x" }));
            Assert.Equal(before, Text(documentId));
        }
    }

    [Fact]
    public async Task AControlAddedFromTheToolbox_ShowsItsMarkedProperties()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("SamplerForm");
        await using (client)
        {
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "CustomControls.Gauge", bounds = new { x = 40, y = 60, width = 0, height = 0 }, parentId = root });
            Assert.True(added.GetProperty("showActions").GetBoolean());

            JsonElement value = Assert.Single(await ItemsAsync(client, documentId, "gauge1"));
            await CallAsync(client, "action/invoke", new { documentId, componentId = "gauge1", actionId = value.GetProperty("id").GetString(), value = "40" });
            Assert.Contains("this.gauge1.Value = 40;", Text(documentId), StringComparison.Ordinal);
        }
    }
}
