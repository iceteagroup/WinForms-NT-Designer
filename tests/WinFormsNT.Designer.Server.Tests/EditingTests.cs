// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 5.1 on the server: selection, hit-testing and glyphs; Delete, Select All, Undo and Redo through the command
///  protocol, each a transaction over the designer file's text. The project is a user-style copy of
///  samples/Corpus.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class EditingTests : FormServerTests
{
    [Fact]
    public async Task Selecting_SendsABorderAndEightHandles_AndHitTestingFindsTheControl()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            Assert.Equal("LoginForm", root);
            JsonElement[] glyphs = await SelectAsync(client, documentId, "okButton");

            JsonElement border = Assert.Single(glyphs, g => g.GetProperty("kind").GetString() == "selectionBorder");
            Assert.Equal((75.0, 23.0), (Rect(border).W, Rect(border).H));
            Assert.Equal("move", border.GetProperty("cursor").GetString());
            Assert.Equal(8, glyphs.Count(g => g.GetProperty("kind").GetString() == "grabHandle"));
            (double cx, double cy) = Center(border);
            Assert.Equal("okButton", await HitAsync(client, documentId, cx, cy));

            JsonElement commands = await client.WaitForNotificationAsync("commands/changed");
            Assert.Contains(Params(commands).GetProperty("states").EnumerateArray(), s => s.GetProperty("id").GetString() == "edit.delete" && s.GetProperty("enabled").GetBoolean());
        }
    }

    [Fact]
    public async Task HitTesting_ReturnsTheRootOverItsEmptyArea_AndNothingOutside()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement rootBorder = Assert.Single(await SelectAsync(client, documentId, root), g => g.GetProperty("kind").GetString() == "selectionBorder");
            (double x, double y, double w, double h) = Rect(rootBorder);

            Assert.Equal(root, await HitAsync(client, documentId, x + 30, y + h - 12));
            Assert.Null(await HitAsync(client, documentId, x + w + 5, y + 5));
        }
    }

    [Fact]
    public async Task HitTesting_FindsNestedControls_ThroughUndesignedPanels()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            // folderTree sits in the split container's Panel1, which is part of the SplitContainer, not designed itself.
            (double x, double y) = Center(Assert.Single(await SelectAsync(client, documentId, "folderTree"), g => g.GetProperty("kind").GetString() == "selectionBorder"));
            Assert.Equal("folderTree", await HitAsync(client, documentId, x, y));
        }
    }

    [Theory]
    [InlineData("LoginForm", "userLabel", 0)] // AutoSize label: sizes itself
    [InlineData("LayoutGridForm", "tableLayoutPanel1", 0)] // Dock = Fill
    [InlineData("EditorForm", "menuStrip1", 0)] // strips size themselves (AutoSize)
    [InlineData("GroupsForm", "previewLabel", 1)] // Dock = Top: the bottom edge
    [InlineData("GroupsForm", "optionsGroup", 1)] // Dock = Left: the right edge
    [InlineData("LoginForm", "LoginForm", 3)] // the root: right, bottom and the corner
    [InlineData("LoginForm", "userTextBox", 2)] // single-line text box: its height follows the font
    [InlineData("DataEntryForm", "commentTextBox", 8)] // multiline text box: AutoSize does not apply
    [InlineData("SettingsForm", "themeComboBox", 2)] // combo box: sideways only
    public async Task Handles_FollowWhatTheControlCanBeResizedBy(string form, string component, int handles)
    {
        (TestClient client, int documentId, _) = await OpenAsync(form);
        await using (client)
        {
            JsonElement[] glyphs = await SelectAsync(client, documentId, component);
            Assert.Equal(handles, glyphs.Count(g => g.GetProperty("kind").GetString() == "grabHandle"));
        }
    }

    [Fact]
    public async Task Delete_ChangesTheSource_ThenUndoAndRedoRestoreItExactly()
    {
        string path = Path.Combine(_sample.Directory, "LoginForm.Designer.cs");
        string original = await File.ReadAllTextAsync(path);
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            DesignerFile file = _server.Documents.Find(documentId)!.File!;
            await SelectAsync(client, documentId, "cancelButton");

            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.delete" });

            JsonElement source = Params(await client.WaitForNotificationAsync("document/sourceChanged"));
            Assert.Equal(path, source.GetProperty("path").GetString());
            Assert.Equal(file.Editor.Text, ApplyEdits(original, source.GetProperty("edits")));
            Assert.DoesNotContain("cancelButton", file.Editor.Text, StringComparison.Ordinal);
            Assert.True(Params(await client.WaitForNotificationAsync("document/dirtyChanged")).GetProperty("isDirty").GetBoolean());
            Assert.Equal([root], Params(await client.WaitForNotificationAsync("selection/changed")).GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()));
            Assert.Null(await Find(file, "cancelButton"));
            string deleted = file.Editor.Text;

            await CallAsync(client, "undo", new { documentId });
            JsonElement undone = Params(await client.WaitForNotificationAsync("document/sourceChanged"));
            Assert.Equal(original, file.Editor.Text);
            Assert.Equal(original, ApplyEdits(deleted, undone.GetProperty("edits")));
            Assert.False(Params(await client.WaitForNotificationAsync("document/dirtyChanged")).GetProperty("isDirty").GetBoolean());

            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.redo" });
            Assert.Equal(deleted, file.Editor.Text);
        }
    }

    [Fact]
    public async Task DeletingAContainer_DeletesWhatItContains()
    {
        (TestClient client, int documentId, _) = await OpenAsync("NestedContainersForm");
        await using (client)
        {
            await SelectAsync(client, documentId, "innerGroup");
            await CallAsync(client, "component/delete", new { documentId, componentIds = new[] { "innerGroup" } });
            await client.WaitForNotificationAsync("document/sourceChanged");

            string text = _server.Documents.Find(documentId)!.File!.Editor.Text;
            foreach (string name in new[] { "innerGroup", "innerPanel", "deepButton", "deepCheckBox" })
            {
                Assert.DoesNotContain("this." + name, text, StringComparison.Ordinal);
            }

            JsonElement diagnostics = Params(await client.WaitForNotificationAsync("diagnostics/update"));
            Assert.Empty(diagnostics.GetProperty("diagnostics").EnumerateArray());
        }
    }

    [Fact]
    public async Task SelectAll_SelectsWhatSitsOnTheRoot()
    {
        (TestClient client, int documentId, _) = await OpenAsync("TimerForm");
        await using (client)
        {
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.selectAll" });
            JsonElement changed = Params(await client.WaitForNotificationAsync("selection/changed"));
            string[] ids = [.. changed.GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()!).Order(StringComparer.Ordinal)];
            Assert.Equal(["countdownLabel", "progressBar1", "refreshTimer", "startButton", "toolTip1"], ids);
        }
    }

    /// <summary>Select All takes nested controls too, as Visual Studio does.</summary>
    [Fact]
    public async Task SelectAll_TakesNestedControls()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GroupsForm");
        await using (client)
        {
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.selectAll" });
            JsonElement changed = Params(await client.WaitForNotificationAsync("selection/changed"));
            string[] ids = [.. changed.GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()!).Order(StringComparer.Ordinal)];
            Assert.Equal(["largeRadio", "mediumRadio", "optionsGroup", "previewLabel", "previewPanel", "smallRadio"], ids);
        }
    }

    [Fact]
    public async Task TheRootCannotBeDeleted_AndUnknownComponentsAreRefused()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            string before = _server.Documents.Find(documentId)!.File!.Editor.Text;
            await CallAsync(client, "component/delete", new { documentId, componentIds = new[] { root } });
            Assert.Equal(before, _server.Documents.Find(documentId)!.File!.Editor.Text);

            JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 99, method = "selection/set", @params = new { documentId, componentIds = new[] { "nope" } } }));
            Assert.Equal(RpcErrorCodes.InvalidParams, response.GetProperty("error").GetProperty("code").GetInt32());
        }
    }

    [Fact]
    public async Task Commands_AreListed_WithTheirStates()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement list = await CallAsync(client, "command/list", new { documentId });
            Assert.Equal(
                ["edit.undo", "edit.redo", "edit.delete", "edit.selectAll", "edit.cut", "edit.copy", "edit.paste", "edit.moveLeft", "edit.moveRight", "edit.moveUp", "edit.moveDown", "edit.sizeNarrower", "edit.sizeWider", "edit.sizeShorter", "edit.sizeTaller",
                    "edit.nudgeLeft", "edit.nudgeRight", "edit.nudgeUp", "edit.nudgeDown", "edit.nudgeNarrower", "edit.nudgeWider", "edit.nudgeShorter", "edit.nudgeTaller",
                    "edit.selectNext", "edit.selectPrevious", "edit.selectParent", "edit.selectChild"],
                list.GetProperty("commands").EnumerateArray().Select(c => c.GetProperty("id").GetString()).Where(id => id!.StartsWith("edit.", StringComparison.Ordinal)));
            Assert.Contains(list.GetProperty("commands").EnumerateArray(), c => c.GetProperty("id").GetString() == "format.alignLefts");
            Assert.Equal("Shift+Escape", list.GetProperty("commands").EnumerateArray().Single(c => c.GetProperty("id").GetString() == "edit.selectChild").GetProperty("shortcut").GetString());
            Assert.Equal("Size to Grid", list.GetProperty("commands").EnumerateArray().Single(c => c.GetProperty("id").GetString() == "format.sizeToGrid").GetProperty("label").GetString());
            JsonElement status = await CallAsync(client, "command/status", new { documentId });
            Dictionary<string, bool> enabled = status.GetProperty("states").EnumerateArray().ToDictionary(s => s.GetProperty("id").GetString()!, s => s.GetProperty("enabled").GetBoolean());

            // Nothing to undo yet, and the root (selected at open) cannot be deleted.
            Assert.False(enabled["edit.undo"]);
            Assert.False(enabled["edit.delete"]);
            Assert.True(enabled["edit.selectAll"]);
            Assert.True(enabled["edit.selectChild"]);
            Assert.False(enabled["format.sizeToGrid"]);
        }
    }

    private static string Line(string text, string start) => text.Split('\n').Select(l => l.Trim()).Single(l => l.StartsWith(start, StringComparison.Ordinal));

    /// <summary>
    ///  Format > Size to Grid: each selected control's width and height become the nearest
    ///  multiple of the grid (8), the locations stay; one undo step. (The whole file is the golden file
    ///  Layout_sizeToGrid of ToolboxTests.)
    /// </summary>
    [Fact]
    public async Task SizeToGrid_RoundsTheSelectionsSizes_InOneUndoStep()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectAsync(client, documentId, "firstButton", "secondButton", "thirdButton");
            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.sizeToGrid" });

            // 75 x 23, 90 x 30 and 60 x 25: 60 is halfway and goes up.
            string text = Text(documentId);
            Assert.Equal("this.firstButton.Size = new System.Drawing.Size(72, 24);", Line(text, "this.firstButton.Size"));
            Assert.Equal("this.secondButton.Size = new System.Drawing.Size(88, 32);", Line(text, "this.secondButton.Size"));
            Assert.Equal("this.thirdButton.Size = new System.Drawing.Size(64, 24);", Line(text, "this.thirdButton.Size"));
            Assert.Equal(Line(original, "this.secondButton.Location"), Line(text, "this.secondButton.Location"));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // Sizes already on the grid: nothing is written, nothing to undo.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.sizeToGrid" });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.sizeToGrid" });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>Size to Grid never goes below one cell, skips locked controls, and keeps a side the control cannot be resized along.</summary>
    [Fact]
    public async Task SizeToGrid_KeepsOneCell_SkipsLockedControls_AndFixedSides()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutForm");
        await using (client)
        {
            // A button of 3 x 2 becomes one cell, not nothing.
            JsonElement border = Assert.Single(await SelectAsync(client, documentId, "firstButton"), g => g.GetProperty("kind").GetString() == "selectionBorder");
            (double x, double y, _, _) = Rect(border);
            JsonElement package = await CallAsync(client, "drag/begin", new { documentId, kind = "resize", componentIds = new[] { "firstButton" }, pointer = new { x = 0, y = 0 }, handle = "se" });
            await CallAsync(client, "drag/commit", new { sessionId = package.GetProperty("sessionId").GetString(), bounds = new[] { new { componentId = "firstButton", bounds = new { x, y, width = 3, height = 2 } } } });
            Assert.Equal("this.firstButton.Size = new System.Drawing.Size(3, 2);", Line(Text(documentId), "this.firstButton.Size"));
            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.sizeToGrid" });
            Assert.Equal("this.firstButton.Size = new System.Drawing.Size(8, 8);", Line(Text(documentId), "this.firstButton.Size"));

            // A locked control keeps its size; the other one of the selection is sized.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "thirdButton" }, name = "Locked", value = true });
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "secondButton", "thirdButton" } });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.sizeToGrid" });
            Assert.Equal("this.secondButton.Size = new System.Drawing.Size(88, 32);", Line(Text(documentId), "this.secondButton.Size"));
            Assert.Equal("this.thirdButton.Size = new System.Drawing.Size(60, 25);", Line(Text(documentId), "this.thirdButton.Size"));
        }

        // A date picker is resized sideways only: its height of 23 stays, and its width of 100 becomes 104.
        (client, documentId, _) = await OpenAsync("DataEntryForm");
        await using (client)
        {
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "birthPicker" }, name = "Size", value = "100, 23" });
            Assert.Equal("this.birthPicker.Size = new System.Drawing.Size(100, 23);", Line(Text(documentId), "this.birthPicker.Size"));
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "birthPicker" } });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.sizeToGrid" });
            Assert.Equal("this.birthPicker.Size = new System.Drawing.Size(104, 23);", Line(Text(documentId), "this.birthPicker.Size"));

            // A label that sizes itself has no side to resize: nothing is written.
            string before = Text(documentId);
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "phoneLabel" } });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.sizeToGrid" });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>
    ///  Size to Grid stays within MinimumSize and MaximumSize (review of D-231): the control would not take another
    ///  size, so a size it already has at its limit is not written again (no empty undo step).
    /// </summary>
    [Fact]
    public async Task SizeToGrid_StaysWithinMinimumAndMaximumSize()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutForm");
        await using (client)
        {
            // 75 x 23 would become 72 x 24: the minimum keeps the width, the height goes to the grid.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "firstButton" }, name = "MinimumSize", value = "75, 0" });
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "firstButton" } });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.sizeToGrid" });
            Assert.Equal("this.firstButton.Size = new System.Drawing.Size(75, 24);", Line(Text(documentId), "this.firstButton.Size"));

            // At its limits on both sides: nothing to write.
            string before = Text(documentId);
            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.sizeToGrid" });
            Assert.Equal(before, Text(documentId));

            // 60 x 25 would become 64 x 24: the maximum keeps the width at 60.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "thirdButton" }, name = "MaximumSize", value = "60, 100" });
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "thirdButton" } });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.sizeToGrid" });
            Assert.Equal("this.thirdButton.Size = new System.Drawing.Size(60, 24);", Line(Text(documentId), "this.thirdButton.Size"));
        }
    }

    /// <summary>Size to Grid on a docked control (the side its dock leaves free) and on a control a flow layout panel places.</summary>
    [Fact]
    public async Task SizeToGrid_SizesADockedControlAlongItsFreeSide_AndAControlInALayoutPanel()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutForm");
        await using (client)
        {
            // Docked to the top, the button is as wide as the form (300); its height of 23 becomes 24.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "firstButton" }, name = "Dock", value = "Top" });
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "firstButton" } });
            string location = Line(Text(documentId), "this.firstButton.Location");
            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.sizeToGrid" });
            Assert.EndsWith(", 24);", Line(Text(documentId), "this.firstButton.Size"), StringComparison.Ordinal);
            Assert.Equal(location, Line(Text(documentId), "this.firstButton.Location"));
            System.Windows.Forms.Control docked = (System.Windows.Forms.Control)(await Find(_server.Documents.Find(documentId)!.File!, "firstButton"))!;
            Assert.Equal(24, await Core.Platform.UiThread.Current.InvokeAsync(() => docked.Height));
        }

        // In a flow layout panel: 75 x 23 becomes 72 x 24; the panel still places it (no Location is written).
        (client, documentId, _) = await OpenAsync("FlowForm");
        await using (client)
        {
            string location = Line(Text(documentId), "this.secondButton.Location");
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "secondButton" } });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.sizeToGrid" });
            Assert.Equal("this.secondButton.Size = new System.Drawing.Size(72, 24);", Line(Text(documentId), "this.secondButton.Size"));
            Assert.Equal(location, Line(Text(documentId), "this.secondButton.Location"));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal("this.secondButton.Size = new System.Drawing.Size(75, 23);", Line(Text(documentId), "this.secondButton.Size"));
        }
    }

    /// <summary>Align to Grid and Size to Grid read the same grid, a real number that is not truncated (review of D-231).</summary>
    [Fact]
    public void TheGridOfAlignAndSizeToGrid_IsARealNumber()
    {
        Assert.Equal(72, Documents.DocumentHost.ToGrid(75, 8));
        Assert.Equal(8, Documents.DocumentHost.ToGrid(2, 8));
        // A grid of 2.5: 75 is on it, 76 goes to 75 and 79 to 80; one cell is 2.5, a size of 3 pixels at least.
        Assert.Equal(75, Documents.DocumentHost.ToGrid(75, 2.5));
        Assert.Equal(75, Documents.DocumentHost.ToGrid(76, 2.5));
        Assert.Equal(80, Documents.DocumentHost.ToGrid(79, 2.5));
        Assert.Equal(3, Documents.DocumentHost.ToGrid(1, 2.5));
        Assert.Equal(10, Documents.DocumentHost.Snap(9, 2.5));
        Assert.Equal(13, Documents.DocumentHost.Snap(12, 2.5));
        Assert.Equal(16, Documents.DocumentHost.Snap(12, 8));
        // No grid: left as it is.
        Assert.Equal(7, Documents.DocumentHost.ToGrid(7, 0));
        Assert.Equal(7, Documents.DocumentHost.Snap(7, 0));
    }

    private static string[] Ids(JsonElement pasted) => [.. pasted.GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()!)];

    /// <summary>
    ///  Paste placement, rule 1: into the parent the copies came from they keep their
    ///  locations, and the group steps by the grid while a top-left corner is a sibling's; the tab indexes follow the
    ///  parent's highest, in the copied order.
    /// </summary>
    [Fact]
    public async Task Paste_IntoTheSameParent_StepsTheGroupByTheGrid()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            string before = Text(documentId);
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "cancelButton", "okButton" } });
            Assert.Equal(["button1", "button2"], Ids(await CallAsync(client, "clipboard/paste", new { documentId, parentId = root })));
            string text = Text(documentId);
            Assert.Contains("this.button1.Location = new System.Drawing.Point(172, 112);", text, StringComparison.Ordinal);
            Assert.Contains("this.button2.Location = new System.Drawing.Point(253, 112);", text, StringComparison.Ordinal);
            Assert.Contains("this.button1.TabIndex = 7;", text, StringComparison.Ordinal);
            Assert.Contains("this.button2.TabIndex = 8;", text, StringComparison.Ordinal);

            // Again: the first copies are siblings now, so the group steps twice.
            await CallAsync(client, "clipboard/paste", new { documentId, parentId = root });
            text = Text(documentId);
            Assert.Contains("this.button3.Location = new System.Drawing.Point(180, 120);", text, StringComparison.Ordinal);
            Assert.Contains("this.button4.Location = new System.Drawing.Point(261, 120);", text, StringComparison.Ordinal);
            Assert.Contains("this.button3.TabIndex = 9;", text, StringComparison.Ordinal);

            // One undo per paste.
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>
    ///  Rule 2: into another container the group's box is centered in its display rectangle, the copies keeping their
    ///  places in the group; with Snap to Grid the box is on the grid.
    /// </summary>
    [Fact]
    public async Task Paste_IntoAnotherContainer_CentersTheGroup()
    {
        (TestClient client, int documentId, _) = await OpenAsync("NestedContainersForm");
        await using (client)
        {
            string before = Text(documentId);
            (Rectangle display, Rectangle button, Rectangle check) = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                Serialization.LoadedDesign design = _server.Documents.Find(documentId)!.File!.Design!;
                return (((Control)design.Find("innerGroup")!).DisplayRectangle, ((Control)design.Find("deepButton")!).Bounds, ((Control)design.Find("deepCheckBox")!).Bounds);
            });
            Rectangle box = Rectangle.Union(button, check);
            Point origin = new(display.X + ((display.Width - box.Width) / 2), display.Y + ((display.Height - box.Height) / 2));

            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "deepButton", "deepCheckBox" } });
            Assert.Equal(["button1", "checkBox1"], Ids(await CallAsync(client, "clipboard/paste", new { documentId, parentId = "innerGroup" })));
            string text = Text(documentId);
            Assert.Contains($"this.button1.Location = new System.Drawing.Point({origin.X}, {origin.Y});", text, StringComparison.Ordinal);
            Assert.Contains($"this.checkBox1.Location = new System.Drawing.Point({origin.X}, {origin.Y + check.Y - button.Y});", text, StringComparison.Ordinal);
            Assert.Contains("this.innerGroup.Controls.Add(this.button1);", text, StringComparison.Ordinal);
            // After the group's highest (the panel's 0), in the copied order.
            Assert.Contains("this.button1.TabIndex = 1;", text, StringComparison.Ordinal);
            Assert.Contains("this.checkBox1.TabIndex = 2;", text, StringComparison.Ordinal);
            await AssertGoldenAsync("Paste_Centered", documentId);

            // The design loaded from that text has them there.
            Assert.Equal(origin, ((Control)(await Find(_server.Documents.Find(documentId)!.File!, "button1"))!).Location);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));

            // With Snap to Grid: on the grid.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.snapToGrid" });
            await CallAsync(client, "clipboard/paste", new { documentId, parentId = "innerGroup" });
            Point snapped = new((int)Math.Round(origin.X / 8.0, MidpointRounding.AwayFromZero) * 8, (int)Math.Round(origin.Y / 8.0, MidpointRounding.AwayFromZero) * 8);
            Assert.NotEqual(origin, snapped);
            Assert.Contains($"this.button1.Location = new System.Drawing.Point({snapped.X}, {snapped.Y});", Text(documentId), StringComparison.Ordinal);
            Assert.Contains($"this.checkBox1.Location = new System.Drawing.Point({snapped.X}, {snapped.Y + check.Y - button.Y});", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>Rule 2 across forms: the clipboard is the server's, and another form is another parent.</summary>
    [Fact]
    public async Task Paste_IntoAnotherForm_CentersTheGroup()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "okButton", "cancelButton" } });
            int otherId = (await CallAsync(client, "document/open", new { path = "LayoutForm.cs" })).GetProperty("documentId").GetInt32();
            string before = Text(otherId);
            await CallAsync(client, "clipboard/paste", new { documentId = otherId });

            // The two buttons are 156 by 23 together; the form's client area is 300 by 130.
            string text = Text(otherId);
            Assert.Contains("this.okButton.Location = new System.Drawing.Point(72, 53);", text, StringComparison.Ordinal);
            Assert.Contains("this.cancelButton.Location = new System.Drawing.Point(153, 53);", text, StringComparison.Ordinal);
            Assert.Contains("this.okButton.TabIndex = 3;", text, StringComparison.Ordinal);
            Assert.Contains("this.cancelButton.TabIndex = 4;", text, StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId = otherId });
            Assert.Equal(before, Text(otherId));
        }
    }

    /// <summary>
    ///  A group larger than the target starts at the display rectangle's origin; the controls inside a pasted container
    ///  keep their tab indexes, the container gets the one after the target's highest.
    /// </summary>
    [Fact]
    public async Task Paste_OfAGroupLargerThanTheTarget_StartsAtItsOrigin_AndChildrenKeepTheirTabIndexes()
    {
        (TestClient client, int documentId, _) = await OpenAsync("NestedContainersForm");
        await using (client)
        {
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "innerGroup" } });
            Assert.Equal(["groupBox1"], Ids(await CallAsync(client, "clipboard/paste", new { documentId, parentId = "innerPanel" })));
            string text = Text(documentId);
            Assert.Contains("this.groupBox1.Location = new System.Drawing.Point(0, 0);", text, StringComparison.Ordinal);
            Assert.Contains("this.groupBox1.TabIndex = 2;", text, StringComparison.Ordinal);
            Assert.Contains("this.panel1.TabIndex = 0;", text, StringComparison.Ordinal);
            Assert.Contains("this.panel1.Location = new System.Drawing.Point(12, 24);", text, StringComparison.Ordinal);
            Assert.Contains("this.button1.TabIndex = 0;", text, StringComparison.Ordinal);
            Assert.Contains("this.checkBox1.TabIndex = 1;", text, StringComparison.Ordinal);
        }
    }

    /// <summary>Rule 4: a flow panel appends the copies, in their order, without a Location.</summary>
    [Fact]
    public async Task Paste_IntoAFlowPanel_Appends()
    {
        (TestClient client, int documentId, _) = await OpenAsync("FlowForm");
        await using (client)
        {
            string before = Text(documentId);
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "secondButton", "firstButton" } });
            await CallAsync(client, "clipboard/paste", new { documentId, parentId = "flowLayoutPanel1" });
            string text = Text(documentId);
            Assert.Contains(
                "            this.flowLayoutPanel1.Controls.Add(this.thirdButton);\n            this.flowLayoutPanel1.Controls.Add(this.button2);\n            this.flowLayoutPanel1.Controls.Add(this.button1);\n",
                text,
                StringComparison.Ordinal);
            Assert.DoesNotContain("this.button2.Location", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.button1.Location", text, StringComparison.Ordinal);
            Assert.Contains("this.button2.TabIndex = 3;", text, StringComparison.Ordinal);
            Assert.Contains("this.button1.TabIndex = 4;", text, StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>Rule 4: a table gives the copies its first free cells in reading order; with none left it places them itself.</summary>
    [Fact]
    public async Task Paste_IntoATable_TakesTheFirstFreeCells()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string before = Text(documentId);
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "nameLabel", "notesLabel" } });
            await CallAsync(client, "clipboard/paste", new { documentId, parentId = "tableLayoutPanel1" });

            // The only free cell is the first of the last row: the first copy takes it, the second has no cell.
            string text = Text(documentId);
            Assert.Contains("this.tableLayoutPanel1.Controls.Add(this.label2, 0, 2);", text, StringComparison.Ordinal);
            Assert.Contains("this.tableLayoutPanel1.Controls.Add(this.label1);", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.label2.Location", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.label1.Location", text, StringComparison.Ordinal);
            Assert.Contains("this.label2.TabIndex = 5;", text, StringComparison.Ordinal);
            Assert.Contains("this.label1.TabIndex = 6;", text, StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    private string? Resx(int documentId) => _server.Documents.Find(documentId)!.File!.ResxText;

    /// <summary>
    ///  B1 of the review: a split container is copied with what its panels contain, as children of the copy's panels;
    ///  the original keeps its children (its panels' <c>Controls.Add</c> statements are not copied as they are).
    /// </summary>
    [Fact]
    public async Task Paste_OfASplitContainer_CopiesWhatItsPanelsContain()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("SplitterForm");
        await using (client)
        {
            string before = Text(documentId);
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "splitContainer1" } });
            Assert.Equal(["splitContainer2"], Ids(await CallAsync(client, "clipboard/paste", new { documentId, parentId = root })));
            string text = Text(documentId);
            Assert.Contains("this.splitContainer1.Panel1.Controls.Add(this.folderTree);", text, StringComparison.Ordinal);
            Assert.Contains("this.splitContainer1.Panel2.Controls.Add(this.fileList);", text, StringComparison.Ordinal);
            Assert.Contains("this.splitContainer2.Panel1.Controls.Add(this.treeView1);", text, StringComparison.Ordinal);
            Assert.Contains("this.splitContainer2.Panel2.Controls.Add(this.listView1);", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.splitContainer2.Panel1.Controls.Add(this.folderTree);", text, StringComparison.Ordinal);
            await AssertGoldenAsync("Paste_SplitContainer", documentId);

            // The design loaded from that text: each tree in its own split container.
            (string? original, string? copy) = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                Serialization.LoadedDesign design = _server.Documents.Find(documentId)!.File!.Design!;
                return (((Control)design.Find("folderTree")!).Parent?.Parent?.Site?.Name, ((Control)design.Find("treeView1")!).Parent?.Parent?.Site?.Name);
            });
            Assert.Equal(("splitContainer1", "splitContainer2"), (original, copy));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>
    ///  B2 of the review: a component of a Localizable form has its values in the .resx; its copy is written from the
    ///  live values, in the same form and in another, and does not share the original's keys.
    /// </summary>
    [Fact]
    public async Task Paste_OfALocalizedControl_WritesItsValues()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            string? resx = Resx(documentId);
            (string text, Point location) = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                Control button = (Control)_server.Documents.Find(documentId)!.File!.Design!.Find("helloButton")!;
                return (button.Text, button.Location);
            });
            Assert.NotEqual("", text);
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "helloButton" } });

            // In the same form: beside the original, with its text; no ApplyResources of a key the .resx does not have.
            Assert.Equal(["button1"], Ids(await CallAsync(client, "clipboard/paste", new { documentId, parentId = root })));
            string same = Text(documentId);
            Assert.Contains($"this.button1.Text = \"{text}\";", same, StringComparison.Ordinal);
            Assert.Contains($"this.button1.Location = new System.Drawing.Point({location.X + 8}, {location.Y + 8});", same, StringComparison.Ordinal);
            Assert.DoesNotContain("\"button1\")", same, StringComparison.Ordinal);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(same, @"ApplyResources\(this\.(helloButton|button1), "));
            Assert.Equal(resx, Resx(documentId));
            Assert.Equal(text, ((Control)(await Find(_server.Documents.Find(documentId)!.File!, "button1"))!).Text);

            // In another form: the same values, centered there.
            int otherId = (await CallAsync(client, "document/open", new { path = "LayoutForm.cs" })).GetProperty("documentId").GetInt32();
            await CallAsync(client, "clipboard/paste", new { documentId = otherId });
            string other = Text(otherId);
            Assert.Contains($"this.helloButton.Text = \"{text}\";", other, StringComparison.Ordinal);
            Assert.Contains("this.helloButton.Location = new System.Drawing.Point(", other, StringComparison.Ordinal);
            Assert.DoesNotContain("ApplyResources", other, StringComparison.Ordinal);
            Assert.DoesNotContain("resources", other, StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  B2: an image read from the form's .resx is copied under the copy's own key, in the same form and into a form
    ///  that had neither a .resx nor a resource manager; one undo takes the code and the .resx back.
    /// </summary>
    [Fact]
    public async Task Paste_OfAControlWithAnImageOfTheResx_CopiesTheImageUnderItsOwnKey()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("ImageForm");
        await using (client)
        {
            string before = Text(documentId);
            string? resx = Resx(documentId);
            byte[] image = Serialization.ResxData.GetBytes(resx, "pictureBox1.Image")!;
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "pictureBox1" } });
            Assert.Equal(["pictureBox2"], Ids(await CallAsync(client, "clipboard/paste", new { documentId, parentId = root })));
            Assert.Contains("this.pictureBox2.Image = ((System.Drawing.Image)(resources.GetObject(\"pictureBox2.Image\")));", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("this.pictureBox1.Image = ((System.Drawing.Image)(resources.GetObject(\"pictureBox1.Image\")));", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(image, Serialization.ResxData.GetBytes(Resx(documentId), "pictureBox2.Image"));
            Assert.Equal(image, Serialization.ResxData.GetBytes(Resx(documentId), "pictureBox1.Image"));
            Assert.NotNull(((PictureBox)(await Find(_server.Documents.Find(documentId)!.File!, "pictureBox2"))!).Image);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
            Assert.Equal(resx, Resx(documentId));

            // A form without a .resx: it gets one with the image, and declares its resource manager.
            int otherId = (await CallAsync(client, "document/open", new { path = "LayoutForm.cs" })).GetProperty("documentId").GetInt32();
            string otherBefore = Text(otherId);
            Assert.Null(Resx(otherId));
            await CallAsync(client, "clipboard/paste", new { documentId = otherId });
            string other = Text(otherId);
            Assert.Contains("System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(LayoutForm));", other, StringComparison.Ordinal);
            Assert.Contains("this.pictureBox1.Image = ((System.Drawing.Image)(resources.GetObject(\"pictureBox1.Image\")));", other, StringComparison.Ordinal);
            Assert.Equal(image, Serialization.ResxData.GetBytes(Resx(otherId), "pictureBox1.Image"));
            Assert.NotNull(((PictureBox)(await Find(_server.Documents.Find(otherId)!.File!, "pictureBox1"))!).Image);
            await CallAsync(client, "undo", new { documentId = otherId });
            Assert.Equal(otherBefore, Text(otherId));
            Assert.Null(Resx(otherId));
        }
    }

    /// <summary>
    ///  R7 of the review: in another form a pasted control cannot name what was not copied with it. The property that
    ///  names the source form's image list is left out; copied together, it stays and follows the copy's name.
    /// </summary>
    [Fact]
    public async Task Paste_IntoAnotherForm_LeavesOutWhatNamesComponentsNotCopied()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalsForm");
        await using (client)
        {
            Assert.Contains("this.okButton.ImageList = icons;", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "okButton" } });
            int otherId = (await CallAsync(client, "document/open", new { path = "LayoutForm.cs" })).GetProperty("documentId").GetInt32();
            await CallAsync(client, "clipboard/paste", new { documentId = otherId });
            Assert.Contains("this.okButton = new System.Windows.Forms.Button();", Text(otherId), StringComparison.Ordinal);
            Assert.DoesNotContain("icons", Text(otherId), StringComparison.Ordinal);
            Assert.NotNull(await Find(_server.Documents.Find(otherId)!.File!, "okButton"));
            await CallAsync(client, "undo", new { documentId = otherId });

            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "okButton", "icons" } });
            await CallAsync(client, "clipboard/paste", new { documentId = otherId });
            Assert.Contains("this.okButton.ImageList = icons;", Text(otherId), StringComparison.Ordinal);
            Assert.Contains("System.Windows.Forms.ImageList icons = new System.Windows.Forms.ImageList(this.components);", Text(otherId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  Copies from two parents pasted into one of them are another parent's for the paste: the group is centered,
    ///  each keeping its place in it. A docked copy has no place: it keeps the Location it was written with.
    /// </summary>
    [Fact]
    public async Task Paste_OfCopiesFromSeveralParents_CentersThem_AndADockedCopyIsNotPlaced()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GroupsForm");
        await using (client)
        {
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Button", bounds = new { x = 200, y = 120, width = 0, height = 0 }, parentId = "previewPanel" });
            (Rectangle radio, Rectangle button, Rectangle display) = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                Serialization.LoadedDesign design = _server.Documents.Find(documentId)!.File!.Design!;
                return (((Control)design.Find("smallRadio")!).Bounds, ((Control)design.Find("button1")!).Bounds, ((Control)design.Find("optionsGroup")!).DisplayRectangle);
            });
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "smallRadio", "button1" } });
            await CallAsync(client, "clipboard/paste", new { documentId, parentId = "optionsGroup" });

            Rectangle box = Rectangle.Union(radio, button);
            Point origin = new(box.Width > display.Width ? display.X : display.X + ((display.Width - box.Width) / 2), box.Height > display.Height ? display.Y : display.Y + ((display.Height - box.Height) / 2));
            Point radioAt = new(origin.X + radio.X - box.X, origin.Y + radio.Y - box.Y), buttonAt = new(origin.X + button.X - box.X, origin.Y + button.Y - box.Y);
            string text = Text(documentId);
            Assert.Contains($"this.radioButton1.Location = new System.Drawing.Point({radioAt.X}, {radioAt.Y});", text, StringComparison.Ordinal);
            Assert.Contains($"this.button2.Location = new System.Drawing.Point({buttonAt.X}, {buttonAt.Y});", text, StringComparison.Ordinal);
            Assert.Contains("this.optionsGroup.Controls.Add(this.button2);", text, StringComparison.Ordinal);

            // The label docked to the panel's top: its copy stays docked, with the Location the source wrote.
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "previewLabel" } });
            await CallAsync(client, "clipboard/paste", new { documentId, parentId = "optionsGroup" });
            text = Text(documentId);
            Assert.Contains("this.label1.Dock = System.Windows.Forms.DockStyle.Top;", text, StringComparison.Ordinal);
            Assert.Contains("this.label1.Location = new System.Drawing.Point(8, 6);", text, StringComparison.Ordinal);
            Assert.Contains("this.optionsGroup.Controls.Add(this.label1);", text, StringComparison.Ordinal);
        }
    }

    /// <summary>A table with no free cell places the copies itself: they are added without a cell.</summary>
    [Fact]
    public async Task Paste_IntoATableWithoutAFreeCell_AddsWithoutACell()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "saveButton" } });
            await CallAsync(client, "clipboard/paste", new { documentId, parentId = "tableLayoutPanel1" });
            Assert.Contains("this.tableLayoutPanel1.Controls.Add(this.button1, 0, 2);", Text(documentId), StringComparison.Ordinal);

            string full = Text(documentId);
            await CallAsync(client, "clipboard/paste", new { documentId, parentId = "tableLayoutPanel1" });
            Assert.Contains("this.tableLayoutPanel1.Controls.Add(this.button2);", Text(documentId), StringComparison.Ordinal);
            Assert.NotNull(await Find(_server.Documents.Find(documentId)!.File!, "button2"));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(full, Text(documentId));
        }
    }
}
