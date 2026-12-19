// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 8.1: per-control designers of containers. SettingsForm: tabControl1 (generalPage, advancedPage) at (12, 12).
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class ContainerDesignerTests : FormServerTests
{
    [Fact]
    public async Task AClickOnATabsHeader_ShowsItsPage_AndTheSourceKeepsItsSelectedIndex()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SettingsForm");
        await using (client)
        {
            string text = Text(documentId);
            (double x, double y, double w, double h) = Rect(Array.Find(await SelectAsync(client, documentId, "tabControl1"), g => g.GetProperty("kind").GetString() == "selectionBorder"));

            // The page's body shows the first page.
            Assert.Equal("generalPage", await HitAsync(client, documentId, x + w / 2, y + h / 2));

            // A click on the second tab's header (the header row at the top; the first tab is narrower than 85 pixels).
            await HitAsync(client, documentId, x + 95, y + 10);
            Assert.Equal("advancedPage", await HitAsync(client, documentId, x + w / 2, y + h / 2));
            Assert.Equal(text, Text(documentId));

            // And back.
            await HitAsync(client, documentId, x + 20, y + 10);
            Assert.Equal("generalPage", await HitAsync(client, documentId, x + w / 2, y + h / 2));
        }
    }

    /// <summary>
    ///  A scrolling form (ScrollingForm: AutoScroll, AutoScrollMinSize 400 x 300 in a 250 x 150 client area) scrolls
    ///  while designing: a click on its scroll bars' arrows and tracks goes to the form; the source does not change.
    /// </summary>
    [Fact]
    public async Task AClickOnAScrollingContainersScrollBars_ScrollsIt()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("ScrollingForm");
        await using (client)
        {
            string text = Text(documentId);
            Documents.DesignDocument document = _server.Documents.Find(documentId)!;
            System.Windows.Forms.Form form = (System.Windows.Forms.Form)document.File!.Design!.Root;
            System.Drawing.Rectangle area = await Core.Platform.UiThread.Current.InvokeAsync(() => Documents.DesignSnapLines.ClientBounds(form, document.Form));
            Assert.Equal(System.Drawing.Point.Empty, await Core.Platform.UiThread.Current.InvokeAsync(() => form.AutoScrollPosition));

            // The vertical bar's lower end (its down arrow), right of the client area: the form scrolls down.
            Assert.Equal(root, await HitAsync(client, documentId, area.Right + 8, area.Bottom - 8));
            System.Drawing.Point scrolled = await Core.Platform.UiThread.Current.InvokeAsync(() => form.AutoScrollPosition);
            Assert.True(scrolled.Y < 0, $"The form did not scroll: {scrolled}.");

            // The horizontal bar's track, below the client area, right of its thumb: a page to the right.
            await HitAsync(client, documentId, area.Right - 40, area.Bottom + 8);
            Assert.True((await Core.Platform.UiThread.Current.InvokeAsync(() => form.AutoScrollPosition)).X < 0);

            // A click in the client area still selects as before (the trackbar where the scrolled form shows it); the
            // scroll position is not part of the design.
            System.Drawing.Rectangle bar = await Core.Platform.UiThread.Current.InvokeAsync(() => form.Controls["volumeTrackBar"]!.Bounds);
            Assert.Equal("volumeTrackBar", await HitAsync(client, documentId, area.X + bar.Right - 5, area.Y + bar.Top + bar.Height / 2));
            Assert.Equal(text, Text(documentId));
        }
    }

    /// <summary>The tab order: badges with each control's index; three clicks number three controls (golden file).</summary>
    [Fact]
    public async Task TheTabOrder_IsSetByClicking_OneStepPerClick()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string before = Text(documentId);
            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.tabOrder" });
            JsonElement[] badges = Glyphs(await client.WaitForNotificationAsync("glyphs/update"));
            Assert.All(badges, b => Assert.Equal("tabOrder", b.GetProperty("kind").GetString()));
            Assert.Equal("5", Array.Find(badges, b => b.GetProperty("componentId").GetString() == "okButton").GetProperty("label").GetString());

            foreach (string id in new[] { "okButton", "cancelButton", "userTextBox" })
            {
                await CallAsync(client, "tabOrder/set", new { documentId, componentId = id });
            }

            await AssertGoldenAsync("TabOrder_ThreeClicks", documentId);

            // Each click is its own undo step.
            await CallAsync(client, "undo", new { documentId });
            Assert.Contains("this.userTextBox.TabIndex = 1;", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));

            // Hiding the tab order ends it: clicks are refused, the selection's glyphs are back.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.tabOrder" });
            JsonElement refused = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 995, method = "tabOrder/set", @params = new { documentId, componentId = "okButton" } }));
            Assert.Equal(-32602, refused.GetProperty("error").GetProperty("code").GetInt32());
        }
    }
    /// <summary>
    ///  A nested control's badge is the path of tab indexes through its containers (gap 13).
    ///  NestedContainersForm: outerTabs > pageOne > innerGroup > innerPanel >
    ///  deepButton (0) and deepCheckBox (1), every container at index 0.
    /// </summary>
    [Fact]
    public async Task TheTabOrder_OfANestedControl_IsThePathThroughItsContainers()
    {
        (TestClient client, int documentId, _) = await OpenAsync("NestedContainersForm");
        await using (client)
        {
            async Task<Dictionary<string, string>> LabelsAsync(bool invoke)
            {
                if (invoke)
                {
                    await CallAsync(client, "command/invoke", new { documentId, commandId = "view.tabOrder" });
                }

                JsonElement[] badges = Glyphs(await client.WaitForNotificationAsync("glyphs/update"));
                Assert.All(badges, b => Assert.Equal("tabOrder", b.GetProperty("kind").GetString()));
                return badges.ToDictionary(b => b.GetProperty("componentId").GetString()!, b => b.GetProperty("label").GetString()!);
            }

            Dictionary<string, string> labels = await LabelsAsync(invoke: true);
            Assert.Equal("0", labels["outerTabs"]);
            Assert.Equal("0.0", labels["pageOne"]);
            Assert.Equal("0.0.0", labels["innerGroup"]);
            Assert.Equal("0.0.0.0", labels["innerPanel"]);
            Assert.Equal("0.0.0.0.0", labels["deepButton"]);
            Assert.Equal("0.0.0.0.1", labels["deepCheckBox"]);

            // A click numbers the control within its own container: the check box becomes its panel's first, and the
            // path before it stays.
            await CallAsync(client, "tabOrder/set", new { documentId, componentId = "deepCheckBox" });
            Assert.Contains("this.deepCheckBox.TabIndex = 0;", Text(documentId), StringComparison.Ordinal);
            await client.WaitForNotificationAsync("selection/changed");
            labels = await LabelsAsync(invoke: false);
            Assert.Equal("0.0.0.0.0", labels["deepCheckBox"]);

            // A container's own index is in the path of everything inside it.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.tabOrder" });
            await client.WaitForNotificationAsync("glyphs/update");
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "innerPanel" }, name = "TabIndex", value = 1 });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "deepButton" }, name = "TabIndex", value = 2 });
            client.Notifications.Clear();
            labels = await LabelsAsync(invoke: true);
            Assert.Equal("0.0.0.1", labels["innerPanel"]);
            Assert.Equal("0.0.0.1.2", labels["deepButton"]);
        }
    }

    /// <summary>
    ///  Shift+Escape (edit.selectChild) goes back down the way Escape came up; without a
    ///  trail it selects the first designed child. Any other change of the selection clears the trail.
    /// </summary>
    [Fact]
    public async Task ShiftEscape_ReturnsToWhatEscapeLeft_OrSelectsTheFirstChild()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("NestedContainersForm");
        await using (client)
        {
            DesignDocument document = _server.Documents.Find(documentId)!;
            async Task<string> Run(string commandId)
            {
                await CallAsync(client, "command/invoke", new { documentId, commandId });
                return string.Join(",", document.Selection) + "|" + document.PrimarySelection;
            }

            // Up twice from the button, then down twice: the button again, not the panel's first child (the check box).
            await SelectAsync(client, documentId, "deepButton");
            Assert.Equal("innerPanel|innerPanel", await Run("edit.selectParent"));
            Assert.Equal("innerGroup|innerGroup", await Run("edit.selectParent"));
            Assert.Equal("innerPanel|innerPanel", await Run("edit.selectChild"));
            Assert.Equal("deepButton|deepButton", await Run("edit.selectChild"));

            // The selection is told to the client each time.
            client.Notifications.Clear();
            Assert.Equal("innerPanel|innerPanel", await Run("edit.selectParent"));
            Assert.Equal(["innerPanel"], Params(await client.WaitForNotificationAsync("selection/changed")).GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()!));
            Assert.Equal("deepButton|deepButton", await Run("edit.selectChild"));
            JsonElement told = Params(await client.WaitForNotificationAsync("selection/changed"));
            Assert.Equal(["deepButton"], told.GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()!));
            Assert.Equal("deepButton", told.GetProperty("primaryId").GetString());

            // The trail is used up: a button has no child, the selection stays.
            Assert.Equal("deepButton|deepButton", await Run("edit.selectChild"));

            // A selection of several comes back whole, with its primary.
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "deepCheckBox", "deepButton" }, primaryId = "deepButton" });
            Assert.Equal("innerPanel|innerPanel", await Run("edit.selectParent"));
            client.Notifications.Clear();
            Assert.Equal("deepCheckBox,deepButton|deepButton", await Run("edit.selectChild"));
            told = Params(await client.WaitForNotificationAsync("selection/changed"));
            Assert.Equal(["deepCheckBox", "deepButton"], told.GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()!));
            Assert.Equal("deepButton", told.GetProperty("primaryId").GetString());

            // Another selection change clears the trail: Shift+Escape then selects the first child.
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "deepButton" } });
            Assert.Equal("innerPanel|innerPanel", await Run("edit.selectParent"));
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "innerGroup" } });
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "innerPanel" } });
            Assert.Equal("deepCheckBox|deepCheckBox", await Run("edit.selectChild"));

            // No trail: down from the root, one container at a time (the tab control, its page in view, the group).
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { root } });
            Assert.Equal("outerTabs|outerTabs", await Run("edit.selectChild"));
            Assert.Equal("pageOne|pageOne", await Run("edit.selectChild"));
            Assert.Equal("innerGroup|innerGroup", await Run("edit.selectChild"));

            // An edit that keeps the selection keeps the trail (a nudge between Escape and Shift+Escape)...
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "deepButton" } });
            Assert.Equal("innerPanel|innerPanel", await Run("edit.selectParent"));
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveRight" });
            Assert.Equal("deepButton|deepButton", await Run("edit.selectChild"));

            // ...and a trail whose control is gone is forgotten: the first child that is left.
            Assert.Equal("innerPanel|innerPanel", await Run("edit.selectParent"));
            await CallAsync(client, "component/delete", new { documentId, componentIds = new[] { "deepButton" } });
            Assert.Equal("deepCheckBox|deepCheckBox", await Run("edit.selectChild"));
        }
    }

    /// <summary>The tab control's smart tag adds a page after the others (golden file), one undo step.</summary>
    [Fact]
    public async Task AddTab_AddsAPageAfterTheOthers()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SettingsForm");
        await using (client)
        {
            string before = Text(documentId);
            JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = "tabControl1" })).GetProperty("items").EnumerateArray()];
            // Then the shared Dock in Parent Container (or Undock) item.
            Assert.Equal(["Add Tab", "Remove Tab"], items.Take(2).Select(i => i.GetProperty("displayName").GetString()));
            Assert.Matches("^(Dock|Undock) in Parent Container$", Assert.Single(items.Skip(2)).GetProperty("displayName").GetString());
            await CallAsync(client, "action/invoke", new { documentId, componentId = "tabControl1", actionId = items[0].GetProperty("id").GetString() });
            await AssertGoldenAsync("SmartTag_AddTab", documentId);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>Remove Tab removes the page shown, with its controls (golden file).</summary>
    [Fact]
    public async Task RemoveTab_RemovesThePageShownWithItsControls()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SettingsForm");
        await using (client)
        {
            (double x, double y, _, _) = Rect(Array.Find(await SelectAsync(client, documentId, "tabControl1"), g => g.GetProperty("kind").GetString() == "selectionBorder"));

            // The second page is shown (a click on its header), then removed.
            await HitAsync(client, documentId, x + 95, y + 10);
            JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = "tabControl1" })).GetProperty("items").EnumerateArray()];
            await CallAsync(client, "action/invoke", new { documentId, componentId = "tabControl1", actionId = items[1].GetProperty("id").GetString() });
            await AssertGoldenAsync("SmartTag_RemoveTab", documentId);
        }
    }
    /// <summary>
    ///  A split container's panels are its parts: outline nodes that take children, ids such as
    ///  <c>splitContainer1.Panel1</c>, drop targets. SplitterForm: folderTree fills Panel1, fileList fills Panel2.
    /// </summary>
    [Fact]
    public async Task TheSplitContainersPanels_AreOutlineNodes_AndTheSplitContainerTakesNoChildren()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            JsonElement split = (await CallAsync(client, "outline/get", new { documentId })).GetProperty("root").GetProperty("children")[0];
            Assert.Equal("splitContainer1", split.GetProperty("id").GetString());
            Assert.False(split.GetProperty("acceptsChildren").GetBoolean());
            JsonElement[] panels = [.. split.GetProperty("children").EnumerateArray()];
            Assert.Equal(["splitContainer1.Panel1", "splitContainer1.Panel2"], panels.Select(p => p.GetProperty("id").GetString()));
            Assert.All(panels, p => Assert.True(p.GetProperty("acceptsChildren").GetBoolean()));
            Assert.Equal("folderTree", panels[0].GetProperty("children")[0].GetProperty("id").GetString());

            // A part keeps its name and is not deleted (its children are).
            JsonElement[] properties = [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "splitContainer1.Panel1" } })).GetProperty("properties").EnumerateArray()];
            Assert.True(Array.Find(properties, p => p.GetProperty("displayName").GetString() == "(Name)").GetProperty("isReadOnly").GetBoolean());
        }
    }

    /// <summary>A control moved from Panel1 to Panel2 (golden file): its Controls.Add goes to Panel2's.</summary>
    [Fact]
    public async Task AControl_MovesFromOnePanelToTheOther()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            await CallAsync(client, "component/move", new { documentId, componentIds = new[] { "folderTree" }, parentId = "splitContainer1.Panel2", index = 1 });
            await AssertGoldenAsync("SplitPanels_Move", documentId);
        }
    }

    /// <summary>A button dropped from the toolbox on Panel2's list goes into Panel2 (golden file).</summary>
    [Fact]
    public async Task AToolboxDrop_InAPanel_GoesIntoThePanel()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Button", bounds = new { x = 300, y = 100, width = 0, height = 0 }, parentId = "fileList" });
            Assert.Equal("button1", added.GetProperty("componentId").GetString());
            await AssertGoldenAsync("SplitPanels_Drop", documentId);
        }
    }

    /// <summary>
    ///  The container move glyph, as Visual Studio's: a split container placed on the form has it (its panels are
    ///  containers), its panels do not (the split container places them), and each borderless panel has a design
    ///  border. A tab control has it, its pages do not; a docked container does not (it is not moved).
    /// </summary>
    [Fact]
    public async Task TheMoveGlyph_IsTheSplitContainers_NotItsPanels_AndItsPanelsHaveDesignBorders()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Label", bounds = new { x = 10, y = 200, width = 0, height = 0 }, parentId = root });
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.SplitContainer", bounds = new { x = 10, y = 230, width = 0, height = 0 }, parentId = root });
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.TabControl", bounds = new { x = 200, y = 230, width = 0, height = 0 }, parentId = root });
            static bool Has(JsonElement[] glyphs, string kind, string id) => glyphs.Any(g => g.GetProperty("kind").GetString() == kind && g.GetProperty("componentId").GetString() == id);

            // What the adds notified is not this test's.
            client.Notifications.Clear();
            JsonElement[] glyphs = await SelectAsync(client, documentId, "splitContainer1");
            Assert.True(Has(glyphs, "containerMove", "splitContainer1"));
            Assert.True(Has(glyphs, "designBorder", "splitContainer1.Panel1"));
            Assert.True(Has(glyphs, "designBorder", "splitContainer1.Panel2"));

            glyphs = await SelectAsync(client, documentId, "splitContainer1.Panel2");
            Assert.DoesNotContain(glyphs, g => g.GetProperty("kind").GetString() == "containerMove");

            glyphs = await SelectAsync(client, documentId, "tabControl1");
            Assert.True(Has(glyphs, "containerMove", "tabControl1"));
            glyphs = await SelectAsync(client, documentId, "tabPage1");
            Assert.DoesNotContain(glyphs, g => g.GetProperty("kind").GetString() == "containerMove");
        }

        (client, documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            // Docked: not moved, so no move glyph.
            Assert.DoesNotContain(await SelectAsync(client, documentId, "splitContainer1"), g => g.GetProperty("kind").GetString() == "containerMove");
        }
    }

    /// <summary>
    ///  The modern controls that draw nothing of their extent while empty get a design border until they have items
    ///  (or a data source); a filled one, and one that always shows its extent, get none.
    /// </summary>
    [Fact]
    public async Task EmptyModernControls_HaveADesignBorder_UntilTheyHaveItems()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Sparkline", bounds = new { x = 10, y = 200, width = 0, height = 0 }, parentId = root });
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Stepper", bounds = new { x = 10, y = 260, width = 0, height = 0 }, parentId = root });
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.ChipLabel", bounds = new { x = 300, y = 200, width = 0, height = 0 }, parentId = root });
            client.Notifications.Clear();
            JsonElement[] glyphs = await SelectAsync(client, documentId, root);
            string[] outlined = [.. glyphs.Where(g => g.GetProperty("kind").GetString() == "designBorder").Select(g => g.GetProperty("componentId").GetString()!)];
            Assert.Contains("sparkline1", outlined);
            Assert.Contains("stepper1", outlined);
            Assert.DoesNotContain("chipLabel1", outlined);
        }

        await Core.Platform.UiThread.Current.InvokeAsync(() =>
        {
            using System.Windows.Forms.Sparkline sparkline = new();
            using System.Windows.Forms.ChipGroup chips = new();
            Assert.True(DesignGeometry.IsEmptyModern(sparkline));
            Assert.True(DesignGeometry.IsEmptyModern(chips));
            sparkline.Values = [1, 2, 3];
            chips.Items.Add(new System.Windows.Forms.Segment());
            Assert.False(DesignGeometry.IsEmptyModern(sparkline));
            Assert.False(DesignGeometry.IsEmptyModern(chips));
            return 0;
        });
    }
}
