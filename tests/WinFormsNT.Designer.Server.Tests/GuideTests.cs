// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>custom snap lines, kept in the .resx; a moved line moves (or resizes) the controls on it.</summary>
[Collection(nameof(ProjectTests))]
public sealed class GuideTests : FormServerTests
{
    private async Task<(int X, int Y, int Width, int Height)> BoundsAsync(TestClient client, int documentId, string id)
    {
        JsonElement list = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { id } });
        string Value(string name) => list.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == name).GetProperty("valueText").GetString()!;
        int[] location = [.. Value("Location").Split(',').Select(v => int.Parse(v.Trim()))];
        int[] size = [.. Value("Size").Split(',').Select(v => int.Parse(v.Trim()))];
        return (location[0], location[1], size[0], size[1]);
    }

    [Fact]
    public async Task SnapLines_AreKeptInTheResx_AndAMovedLineMovesOrResizesTheControlsOnIt()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            (int x, int y, int width, int height) = await BoundsAsync(client, documentId, "okButton");
            JsonElement listed = await CallAsync(client, "guide/list", new { documentId });
            Assert.Empty(listed.GetProperty("guides").EnumerateArray());

            // Two lines on okButton's left and right edges (the form's client coordinates: its Location's parent is the form).
            await CallAsync(client, "guide/set", new { documentId, guides = new[] { new { orientation = "vertical", position = (double)x }, new { orientation = "vertical", position = (double)(x + width) } } });
            listed = await CallAsync(client, "guide/list", new { documentId });
            Assert.Equal([x, x + width], listed.GetProperty("guides").EnumerateArray().Select(g => (int)g.GetProperty("position").GetDouble()));
            // In the form's .resx (a new one: the form had none), as design-time metadata.
            Assert.Contains($"<metadata name=\"$this.SnapLines\"", ResxOf(documentId), StringComparison.Ordinal);
            Assert.Contains($"<value>V{x};V{x + width}</value>", ResxOf(documentId), StringComparison.Ordinal);

            // The right line moves 20 to the right: okButton's left edge is on the other line, so it is resized.
            await CallAsync(client, "guide/move", new { documentId, from = new { orientation = "vertical", position = (double)(x + width) }, to = (double)(x + width + 20) });
            Assert.Equal((x, y, width + 20, height), await BoundsAsync(client, documentId, "okButton"));

            // With only one line on it, the button moves with the line.
            await CallAsync(client, "guide/set", new { documentId, guides = new[] { new { orientation = "vertical", position = (double)x } } });
            await CallAsync(client, "guide/move", new { documentId, from = new { orientation = "vertical", position = (double)x }, to = (double)(x - 10) });
            Assert.Equal((x - 10, y, width + 20, height), await BoundsAsync(client, documentId, "okButton"));

            // One undo step: the line and the button go back.
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal((x, y, width + 20, height), await BoundsAsync(client, documentId, "okButton"));
            Assert.Equal([x], (await CallAsync(client, "guide/list", new { documentId })).GetProperty("guides").EnumerateArray().Select(g => (int)g.GetProperty("position").GetDouble()));
        }
    }

    /// <summary>A container and a control in it with their left edges on the line: the container takes the control along.</summary>
    [Fact]
    public async Task AMovedLine_MovesAControlInsideAControlOnIt_Once()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GroupsForm");
        await using (client)
        {
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "optionsGroup" }, name = "Dock", value = "None" });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "smallRadio" }, name = "Location", value = "0, 24" });
            int x = (await BoundsAsync(client, documentId, "optionsGroup")).X;
            await CallAsync(client, "guide/set", new { documentId, guides = new[] { new { orientation = "vertical", position = (double)x } } });
            await CallAsync(client, "guide/move", new { documentId, from = new { orientation = "vertical", position = (double)x }, to = (double)(x + 30) });
            Assert.Equal(x + 30, (await BoundsAsync(client, documentId, "optionsGroup")).X);
            Assert.Equal(0, (await BoundsAsync(client, documentId, "smallRadio")).X);
        }
    }

    /// <summary>A control in a flow panel is placed by the panel: a moved line writes no Location for it.</summary>
    [Fact]
    public async Task AMovedLine_LeavesAControlOfAFlowPanel()
    {
        (TestClient client, int documentId, _) = await OpenAsync("FlowForm");
        await using (client)
        {
            int x = (await BoundsAsync(client, documentId, "firstButton")).X;
            string? before = _server.Documents.Find(documentId)?.File?.Text;
            Assert.NotNull(before);
            await CallAsync(client, "guide/set", new { documentId, guides = new[] { new { orientation = "vertical", position = (double)x } } });
            await CallAsync(client, "guide/move", new { documentId, from = new { orientation = "vertical", position = (double)x }, to = (double)(x - 10) });
            Assert.Contains($"<value>V{x - 10}</value>", ResxOf(documentId), StringComparison.Ordinal);
            Assert.Equal(before, _server.Documents.Find(documentId)?.File?.Text);
        }
    }

    /// <summary>
    ///  The form's snap lines are of high priority on the server too: Ctrl+Left goes to one, and the flash names
    ///  it as the client would build it (<c>$guide</c>, the filter <c>guide</c>, <c>high</c>), on the surface.
    /// </summary>
    [Fact]
    public async Task AKeyboardMoveToAFormsSnapLine_FlashesIt_AsAHighLine()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            (int x, int y, _, _) = await BoundsAsync(client, documentId, "okButton");
            double origin = (await CallAsync(client, "guide/list", new { documentId })).GetProperty("clientOrigin").GetProperty("x").GetDouble();
            await CallAsync(client, "guide/set", new { documentId, guides = new[] { new { orientation = "vertical", position = (double)(x - 3) } } });
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "okButton" } });

            client.Notifications.Clear();
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.nudgeLeft" });
            Assert.Equal((x - 3, y), ((await BoundsAsync(client, documentId, "okButton")).X, (await BoundsAsync(client, documentId, "okButton")).Y));
            JsonElement flash = Assert.Single(client.Notifications, n => n.GetProperty("method").GetString() == "snapLines/flash");
            JsonElement line = Assert.Single(flash.GetProperty("params").GetProperty("lines").EnumerateArray(), l => l.GetProperty("componentId").GetString() == "$guide");
            Assert.Equal("guide", line.GetProperty("filter").GetString());
            Assert.Equal("high", line.GetProperty("priority").GetString());
            Assert.Equal("vertical", line.GetProperty("orientation").GetString());
            Assert.Equal(origin + x - 3, line.GetProperty("offset").GetDouble());

            // With Snap to Grid the form's lines are the only ones that count: back a pixel, then on it again.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.snapToGrid" });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.nudgeRight" });
            client.Notifications.Clear();
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.nudgeLeft" });
            flash = Assert.Single(client.Notifications, n => n.GetProperty("method").GetString() == "snapLines/flash");
            Assert.Equal("$guide", Assert.Single(flash.GetProperty("params").GetProperty("lines").EnumerateArray()).GetProperty("componentId").GetString());
        }
    }

    private string? ResxOf(int documentId) => _server.Documents.Find(documentId)?.File?.ResxText;
}
