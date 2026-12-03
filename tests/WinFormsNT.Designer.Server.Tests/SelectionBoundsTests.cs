// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  <c>selection/changed</c> carries the primary selection's Location in its
///  parent and its Size, for a host's status bar, and is sent again when a move or a resize changes them.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class SelectionBoundsTests : FormServerTests
{
    private static (double X, double Y, double Width, double Height)? Bounds(JsonElement changed)
        => Params(changed).TryGetProperty("primaryBounds", out JsonElement b) && b.ValueKind == JsonValueKind.Object
            ? (b.GetProperty("x").GetDouble(), b.GetProperty("y").GetDouble(), b.GetProperty("width").GetDouble(), b.GetProperty("height").GetDouble())
            : null;

    private async Task<JsonElement> SelectedAsync(TestClient client, int documentId, string[] ids, string? primaryId = null)
    {
        client.Notifications.Clear();
        await CallAsync(client, "selection/set", new { documentId, componentIds = ids, primaryId });
        return await client.WaitForNotificationAsync("selection/changed");
    }

    [Fact]
    public async Task ANestedControlsBounds_AreItsLocationInItsParent_AndFollowAMoveAndAResize()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("NestedContainersForm");
        await using (client)
        {
            // Four containers deep: the Location is the one in its panel, not the place on the form.
            JsonElement changed = await SelectedAsync(client, documentId, ["deepButton"]);
            Assert.Equal("deepButton", Params(changed).GetProperty("primaryId").GetString());
            Assert.Equal((12, 12, 100, 23), Bounds(changed));

            // A move (the grid's Location) sends the selection again, with the new bounds; so does a resize.
            client.Notifications.Clear();
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "deepButton" }, name = "Location", value = "40, 20" });
            Assert.Equal((40, 20, 100, 23), Bounds(await client.WaitForNotificationAsync("selection/changed")));
            client.Notifications.Clear();
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "deepButton" }, name = "Size", value = "120, 30" });
            Assert.Equal((40, 20, 120, 30), Bounds(await client.WaitForNotificationAsync("selection/changed")));

            // Undo too.
            client.Notifications.Clear();
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal((40, 20, 100, 23), Bounds(await client.WaitForNotificationAsync("selection/changed")));

            // Several selected: the primary's (the check box sizes itself: its Location is what is compared).
            changed = await SelectedAsync(client, documentId, ["deepButton", "deepCheckBox"], "deepCheckBox");
            Assert.Equal("deepCheckBox", Params(changed).GetProperty("primaryId").GetString());
            Assert.Equal((12, 44), (Bounds(changed)!.Value.X, Bounds(changed)!.Value.Y));

            // The root: the surface's origin and the form's size.
            changed = await SelectedAsync(client, documentId, [root]);
            (double x, double y, double width, double height) = Bounds(changed)!.Value;
            Assert.Equal((0, 0), (x, y));
            Assert.True(width >= 360 && height >= 240, $"{width} x {height}");
        }
    }

    /// <summary>An item of a strip has its bounds in the strip.</summary>
    [Fact]
    public async Task AStripsItem_HasItsBoundsInTheStrip()
    {
        (TestClient client, int documentId, _) = await OpenAsync("StatusForm");
        await using (client)
        {
            JsonElement changed = await SelectedAsync(client, documentId, ["messageStatus"]);
            (double x, double y, double width, double height) = Bounds(changed)!.Value;
            System.Drawing.Rectangle expected = await Core.Platform.UiThread.Current.InvokeAsync(()
                => ((System.Windows.Forms.ToolStripItem)_server.Documents.Find(documentId)!.File!.Design!.Find("messageStatus")!).Bounds);
            Assert.Equal((expected.X, expected.Y, expected.Width, expected.Height), (x, y, width, height));
            Assert.True(width > 0 && height > 0);
        }
    }

    /// <summary>
    ///  A child of a scrolled container has the Location the property grid shows (both read the same property), also
    ///  after the form is scrolled.
    /// </summary>
    [Fact]
    public async Task AChildOfAScrolledContainer_HasTheLocationTheGridShows()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ScrollingForm");
        await using (client)
        {
            await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                System.Windows.Forms.ScrollableControl root = (System.Windows.Forms.ScrollableControl)_server.Documents.Find(documentId)!.File!.Design!.Root;
                root.AutoScrollPosition = new System.Drawing.Point(40, 30);
                return true;
            });
            JsonElement changed = await SelectedAsync(client, documentId, ["volumeTrackBar"]);
            JsonElement list = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "volumeTrackBar" } });
            string grid = list.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Location").GetProperty("valueText").GetString()!;
            (double x, double y, _, _) = Bounds(changed)!.Value;
            Assert.Equal(grid, $"{x}, {y}");
        }
    }

    [Fact]
    public async Task AComponentOfTheTray_HasNoBounds()
    {
        (TestClient client, int documentId, _) = await OpenAsync("TimerForm");
        await using (client)
        {
            JsonElement changed = await SelectedAsync(client, documentId, ["refreshTimer"]);
            Assert.Equal("refreshTimer", Params(changed).GetProperty("primaryId").GetString());
            Assert.Null(Bounds(changed));
        }
    }
}
