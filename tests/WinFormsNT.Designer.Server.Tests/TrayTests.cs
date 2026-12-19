// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 8.2: the component tray and extender properties. TimerForm: refreshTimer and toolTip1 in the tray;
///  toolTip1 gives countdownLabel "Time left" and startButton "Start the countdown"; progressBar1 has no tooltip.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class TrayTests : FormServerTests
{
    private static JsonElement Item(JsonElement list, string name)
        => list.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == name);

    [Fact]
    public async Task AnExtenderProperty_IsShownAsToolTipOnToolTip1()
    {
        (TestClient client, int documentId, _) = await OpenAsync("TimerForm");
        await using (client)
        {
            JsonElement tip = Item(await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "startButton" } }), "ToolTip@toolTip1");
            Assert.Equal("ToolTip on toolTip1", tip.GetProperty("displayName").GetString());
            Assert.Equal("toolTip1", tip.GetProperty("providedBy").GetString());
            Assert.Equal("Start the countdown", tip.GetProperty("valueText").GetString());
            Assert.True(Item(await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "progressBar1" } }), "ToolTip@toolTip1").GetProperty("isDefault").GetBoolean());
        }
    }

    /// <summary>An extender property has one row: not also the one the type descriptor adds for the providers in the container.</summary>
    [Fact]
    public async Task AnExtenderProperty_IsListedOnce()
    {
        (TestClient client, int documentId, _) = await OpenAsync("TimerForm");
        await using (client)
        {
            JsonElement list = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "startButton" } });
            Assert.Single(list.GetProperty("properties").EnumerateArray(), p => p.GetProperty("displayName").GetString() == "ToolTip on toolTip1");
        }
    }

    /// <summary>Setting a tooltip writes SetToolTip after the control's properties; changing and clearing edit and remove it (golden file).</summary>
    [Fact]
    public async Task SettingAnExtenderProperty_WritesTheProvidersCall()
    {
        (TestClient client, int documentId, _) = await OpenAsync("TimerForm");
        await using (client)
        {
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "progressBar1" }, name = "ToolTip@toolTip1", value = "Progress" });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "startButton" }, name = "ToolTip@toolTip1", value = "Go" });
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "countdownLabel" }, name = "ToolTip@toolTip1" });
            await AssertGoldenAsync("Tray_ToolTips", documentId);

            // The reload reads them back.
            Assert.Equal("Progress", Item(await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "progressBar1" } }), "ToolTip@toolTip1").GetProperty("valueText").GetString());
        }
    }
    /// <summary>The tray holds what Visual Studio's does: SplitterForm's column headers are items of the list view, not tray components.</summary>
    [Fact]
    public async Task TheTray_LeavesOutTheItemsOfOtherComponents()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            JsonElement tray = (await CallAsync(client, "outline/get", new { documentId })).GetProperty("tray");
            Assert.DoesNotContain(tray.EnumerateArray(), t => t.GetProperty("id").GetString() is "nameColumn" or "sizeColumn");
        }
    }

    /// <summary>
    ///  A ContextMenuStrip is a tray component, as in Visual Studio: ContextMenuForm's contextMenu is in the tray
    ///  (and so in the outline's Components and the tab order's walk), although it is a control.
    /// </summary>
    [Fact]
    public async Task AContextMenuStrip_IsInTheTray()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ContextMenuForm");
        await using (client)
        {
            JsonElement tray = (await CallAsync(client, "outline/get", new { documentId })).GetProperty("tray");
            JsonElement menu = Assert.Single(tray.EnumerateArray(), t => t.GetProperty("id").GetString() == "contextMenu");
            Assert.Equal("System.Windows.Forms.ContextMenuStrip", menu.GetProperty("typeName").GetString());

            // Select All selects it with the other tray components.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.selectAll" });
            JsonElement changed = Params(await client.WaitForNotificationAsync("selection/changed"));
            Assert.Contains("contextMenu", changed.GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()));
        }
    }

    /// <summary>The strips are in the tray too, as in Visual Studio, and stay in the control tree.</summary>
    [Fact]
    public async Task Strips_AreInTheTray()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            JsonElement outline = await CallAsync(client, "outline/get", new { documentId });
            string?[] tray = [.. outline.GetProperty("tray").EnumerateArray().Select(t => t.GetProperty("id").GetString())];
            Assert.Contains("menuStrip1", tray);
            Assert.Contains("toolStrip1", tray);
            Assert.Contains("statusStrip1", tray);
            Assert.Contains(outline.GetProperty("root").GetProperty("children").EnumerateArray(), c => c.GetProperty("id").GetString() == "menuStrip1");
        }
    }

    /// <summary>
    ///  A ContextMenuStrip from the toolbox joins the components container and the tray; it is never added to a
    ///  parent's Controls, which fails at run time ("Top-level control cannot be added to a control").
    /// </summary>
    [Fact]
    public async Task AContextMenuStripFromTheToolbox_GoesToTheTray()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.ContextMenuStrip", bounds = new { x = 40, y = 40, width = 0, height = 0 }, parentId = root });
            string text = Text(documentId);
            Assert.Contains("this.contextMenuStrip1 = new System.Windows.Forms.ContextMenuStrip(this.components);", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Controls.Add(this.contextMenuStrip1)", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.contextMenuStrip1.Location", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.contextMenuStrip1.TabIndex", text, StringComparison.Ordinal);
            JsonElement tray = (await CallAsync(client, "outline/get", new { documentId })).GetProperty("tray");
            Assert.Contains(tray.EnumerateArray(), t => t.GetProperty("id").GetString() == "contextMenuStrip1");
        }
    }
}
