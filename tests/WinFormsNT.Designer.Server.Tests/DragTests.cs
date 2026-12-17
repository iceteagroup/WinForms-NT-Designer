// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 5.2 on the server: drag packages (snaplines, drop targets, constraints), commits as one transaction (move,
///  resize, reparent, the root's size), the rubber band and the nudge commands. The snapline tests use the corpus's
///  layout, which follows Visual Studio's spacing, so each rule must put a line exactly on an existing edge.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class DragTests : FormServerTests
{
    private sealed record Line(string ComponentId, string Orientation, double Offset, string Type, string? Filter, string? Priority = null);

    private async Task<(string SessionId, Line[] Lines, JsonElement Package)> BeginAsync(TestClient client, int documentId, string kind, string[] ids, string? handle = null)
    {
        JsonElement package = await CallAsync(client, "drag/begin", handle is null
            ? new { documentId, kind, componentIds = ids, pointer = new { x = 0, y = 0 } }
            : new { documentId, kind, componentIds = ids, pointer = new { x = 0, y = 0 }, handle });
        Line[] lines = [.. package.GetProperty("snapLines").EnumerateArray().Select(l => new Line(
            l.GetProperty("componentId").GetString()!,
            l.GetProperty("orientation").GetString()!,
            l.GetProperty("offset").GetDouble(),
            l.GetProperty("type").GetString()!,
            l.TryGetProperty("filter", out JsonElement f) ? f.GetString() : null,
            l.TryGetProperty("priority", out JsonElement p) ? p.GetString() : null))];
        return (package.GetProperty("sessionId").GetString()!, lines, package);
    }

    private static double Own(Line[] lines, string id, string type) => Assert.Single(lines, l => l.ComponentId == id && l.Type == type && l.Filter is null).Offset;

    [Fact]
    public async Task SnapLines_Edges_AlignTheSameEdgeOfASibling()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            // rememberCheckBox and userTextBox both start at x = 100.
            (_, Line[] lines, _) = await BeginAsync(client, documentId, "move", ["rememberCheckBox"]);
            Assert.Equal(Own(lines, "rememberCheckBox", "left"), Own(lines, "userTextBox", "left"));
        }
    }

    [Fact]
    public async Task SnapLines_Margins_SpaceSiblingsByTheSumOfTheirMargins()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            // Cancel sits 6 pixels (3 + 3) right of OK: the line beside OK for a dragged left edge is Cancel's left.
            (_, Line[] lines, _) = await BeginAsync(client, documentId, "move", ["cancelButton"]);
            Line margin = Assert.Single(lines, l => l.ComponentId == "okButton" && l.Filter == "margin.left");
            Assert.Equal(Own(lines, "cancelButton", "left"), margin.Offset);
            Assert.Equal(Own(lines, "okButton", "right") + 6, margin.Offset);
        }
    }

    [Fact]
    public async Task SnapLines_Padding_KeepsVisualStudiosDistanceFromTheFormsEdge()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            // userLabel is at x = 12 in the form's client area: 9 (form) + 3 (its margin).
            (_, Line[] lines, _) = await BeginAsync(client, documentId, "move", ["userLabel"]);
            Assert.Equal(Own(lines, "userLabel", "left"), Assert.Single(lines, l => l.Filter == "padding.left").Offset);
        }
    }

    [Fact]
    public async Task SnapLines_Baselines_AlignALabelWithItsTextBox()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            // The label at y = 15 and the text box at y = 12 show their text on the same line.
            (_, Line[] lines, _) = await BeginAsync(client, documentId, "move", ["userLabel"]);
            double label = Assert.Single(lines, l => l.ComponentId == "userLabel" && l.Type == "baseline").Offset;
            double box = Assert.Single(lines, l => l.ComponentId == "userTextBox" && l.Type == "baseline").Offset;
            Assert.Equal(label, box);
            Assert.True(label > Own(lines, "userLabel", "top") && label < Own(lines, "userLabel", "bottom"));
        }
    }

    /// <summary>
    ///  Margin, padding and baseline lines are sent as high, edges without a priority (medium): among the lines within
    ///  reach the client takes the highest priority, then the nearest.
    /// </summary>
    [Fact]
    public async Task SnapLines_Priorities_MarginsPaddingAndBaselinesAreHigh_EdgesMedium()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            (_, Line[] lines, _) = await BeginAsync(client, documentId, "move", ["userLabel"]);
            Assert.NotEmpty(lines);
            Assert.All(lines, l => Assert.Equal(l.Filter is not null || l.Type == "baseline" ? "high" : null, l.Priority));
            Assert.Contains(lines, l => l.Filter?.StartsWith("margin.", StringComparison.Ordinal) == true);
            Assert.Equal(4, lines.Count(l => l.Filter?.StartsWith("padding.", StringComparison.Ordinal) == true));
            Assert.Contains(lines, l => l.Type == "baseline" && l.ComponentId == "userTextBox");
            Assert.Contains(lines, l => l.Filter is null && l.Type == "left" && l.ComponentId == "userTextBox");
        }
    }

    /// <summary>A control placed by a flow or table layout panel gets its own lines only: nothing to snap to (step 10).</summary>
    [Theory]
    [InlineData("FlowForm", "secondButton")]
    [InlineData("LayoutGridForm", "saveButton")]
    public async Task SnapLines_InALayoutPanel_AreTheControlsOwnOnly(string form, string control)
    {
        (TestClient client, int documentId, _) = await OpenAsync(form);
        await using (client)
        {
            (string session, Line[] lines, _) = await BeginAsync(client, documentId, "resize", [control], "e");
            Assert.All(lines, l => Assert.Equal(control, l.ComponentId));
            Assert.All(lines, l => Assert.Null(l.Filter));
            Assert.Equal(["bottom", "left", "right", "top"], lines.Where(l => l.Type != "baseline").Select(l => l.Type).Order(StringComparer.Ordinal));
            await CallAsync(client, "drag/cancel", new { sessionId = session });
        }
    }

    [Fact]
    public async Task Move_WritesTheNewLocation_AsOneUndoStep()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string original = File(documentId);
            (string session, Line[] lines, _) = await BeginAsync(client, documentId, "move", ["okButton"]);
            double left = Own(lines, "okButton", "left"), top = Own(lines, "okButton", "top");

            await CallAsync(client, "drag/commit", new { sessionId = session, bounds = new[] { new { componentId = "okButton", bounds = new { x = left + 20, y = top + 10, width = 75, height = 23 } } } });

            Assert.Equal(original.Replace("this.okButton.Location = new System.Drawing.Point(164, 104);", "this.okButton.Location = new System.Drawing.Point(184, 114);", StringComparison.Ordinal), File(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, File(documentId));
        }
    }

    [Fact]
    public async Task Resize_WritesTheNewSize()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string original = File(documentId);
            (string session, Line[] lines, JsonElement package) = await BeginAsync(client, documentId, "resize", ["okButton"], "se");
            Assert.Equal(8, package.GetProperty("constraints").GetProperty("resizeHandles").GetArrayLength());
            double left = Own(lines, "okButton", "left"), top = Own(lines, "okButton", "top");

            await CallAsync(client, "drag/commit", new { sessionId = session, bounds = new[] { new { componentId = "okButton", bounds = new { x = left, y = top, width = 90, height = 30 } } } });

            Assert.Equal(original.Replace("this.okButton.Size = new System.Drawing.Size(75, 23);", "this.okButton.Size = new System.Drawing.Size(90, 30);", StringComparison.Ordinal), File(documentId));
        }
    }

    [Fact]
    public async Task ResizingTheRoot_WritesItsClientSize()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement border = Assert.Single(await SelectAsync(client, documentId, root), g => g.GetProperty("kind").GetString() == "selectionBorder");
            (double x, double y, double w, double h) = Rect(border);
            (string session, _, _) = await BeginAsync(client, documentId, "resize", [root], "se");

            await CallAsync(client, "drag/commit", new { sessionId = session, bounds = new[] { new { componentId = root, bounds = new { x, y, width = w + 18, height = h + 11 } } } });

            Assert.Contains("this.ClientSize = new System.Drawing.Size(350, 150);", File(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task DroppingIntoAContainer_Reparents_AndPlacesInItsClientArea()
    {
        (TestClient client, int documentId, _) = await OpenAsync("NestedContainersForm");
        await using (client)
        {
            (string session, _, JsonElement package) = await BeginAsync(client, documentId, "move", ["deepButton"]);
            JsonElement group = package.GetProperty("dropTargets").EnumerateArray().Single(t => t.GetProperty("componentId").GetString() == "innerGroup");
            Assert.DoesNotContain(package.GetProperty("dropTargets").EnumerateArray(), t => t.GetProperty("componentId").GetString() == "deepButton");
            double gx = group.GetProperty("bounds").GetProperty("x").GetDouble(), gy = group.GetProperty("bounds").GetProperty("y").GetDouble();

            await CallAsync(client, "drag/commit", new { sessionId = session, targetParentId = "innerGroup", bounds = new[] { new { componentId = "deepButton", bounds = new { x = gx + 200, y = gy + 4, width = 100, height = 23 } } } });

            string text = File(documentId);
            Assert.Contains("this.innerGroup.Controls.Add(this.deepButton);", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.innerPanel.Controls.Add(this.deepButton);", text, StringComparison.Ordinal);
            Assert.Contains("this.deepButton.Location = new System.Drawing.Point(200, 4);", text, StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  Protocol 19's contracts whose behavior came with a later step were refused, never ignored. A commit
    ///  that names a slot is handled (<c>DropSlotTests</c>): one whose target offered no
    ///  slot is refused and leaves the drag open.
    /// </summary>
    [Fact]
    public async Task ContractsOfProtocol19_WithoutTheirStep_AreNotImplemented()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string before = File(documentId);
            (string session, _, JsonElement package) = await BeginAsync(client, documentId, "move", ["okButton"]);
            Assert.All(package.GetProperty("dropTargets").EnumerateArray(), t => Assert.False(t.TryGetProperty("slots", out _)));
            var bounds = new[] { new { componentId = "okButton", bounds = new { x = 40, y = 80, width = 75, height = 23 } } };

            async Task<int> CodeAsync(string method, object parameters)
                => (await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 99, method, @params = parameters }))).GetProperty("error").GetProperty("code").GetInt32();

            Assert.Equal(RpcErrorCodes.InvalidParams, await CodeAsync("drag/commit", new { sessionId = session, bounds, slot = new { targetId = "okButton", index = 0 } }));
            Assert.Equal(before, File(documentId));

            // The session survived the refusals: an explicit move (copy false) commits as before.
            await CallAsync(client, "drag/commit", new { sessionId = session, bounds, copy = false });
            Assert.NotEqual(before, File(documentId));
        }
    }

    [Fact]
    public async Task AControlCannotBeDroppedIntoItself()
    {
        (TestClient client, int documentId, _) = await OpenAsync("NestedContainersForm");
        await using (client)
        {
            (string session, _, _) = await BeginAsync(client, documentId, "move", ["innerGroup"]);
            JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 99, method = "drag/commit", @params = new { sessionId = session, targetParentId = "innerPanel", bounds = new[] { new { componentId = "innerGroup", bounds = new { x = 40, y = 80, width = 336, height = 196 } } } } }));
            Assert.Equal(RpcErrorCodes.InvalidParams, response.GetProperty("error").GetProperty("code").GetInt32());
        }
    }

    [Fact]
    public async Task TheRubberBand_SelectsTheControlsItTouches()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            (_, Line[] lines, _) = await BeginAsync(client, documentId, "move", ["okButton"]);
            double left = Own(lines, "okButton", "left") - 2, top = Own(lines, "okButton", "top") - 2;

            // From left of OK to the middle of Cancel: both buttons, nothing else.
            await CallAsync(client, "selection/selectRect", new { documentId, rect = new { x = left, y = top, width = 120, height = 10 } });
            JsonElement changed = Params(await client.WaitForNotificationAsync("selection/changed"));
            Assert.Equal(["cancelButton", "okButton"], changed.GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()!).Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task NudgeCommands_MoveAndResizeByAPixel()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await SelectAsync(client, documentId, "okButton");
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveDown" });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.sizeWider" });

            string text = File(documentId);
            Assert.Contains("this.okButton.Location = new System.Drawing.Point(164, 105);", text, StringComparison.Ordinal);
            Assert.Contains("this.okButton.Size = new System.Drawing.Size(76, 23);", text, StringComparison.Ordinal);
        }
    }

    /// <summary>Ctrl+arrows move to the next snap line ahead; Ctrl+Shift+arrows move the far edge to it.</summary>
    [Theory]
    [InlineData("edit.nudgeLeft", "this.okButton.Location = new System.Drawing.Point(128, 104);")]
    // Its bottom is on the form's padding line already: the next line down is the margin below Cancel (its top there).
    [InlineData("edit.nudgeDown", "this.okButton.Location = new System.Drawing.Point(164, 133);")]
    [InlineData("edit.nudgeWider", "this.okButton.Size = new System.Drawing.Size(156, 23);")]
    public async Task SnapLineNudges_MoveToTheNextSnapLine(string commandId, string expected)
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await SelectAsync(client, documentId, "okButton");
            await CallAsync(client, "command/invoke", new { documentId, commandId });
            string property = expected.Contains(".Size", StringComparison.Ordinal) ? "okButton.Size" : "okButton.Location";
            Assert.Equal(expected, File(documentId).Split('\n').Select(l => l.Trim()).Single(l => l.StartsWith("this." + property, StringComparison.Ordinal)));
        }
    }

    /// <summary>The lines of the <c>snapLines/flash</c> notifications received so far, one array per notification.</summary>
    private static JsonElement[][] Flashes(TestClient client, int documentId)
        => [.. client.Notifications
            .Where(n => n.GetProperty("method").GetString() == "snapLines/flash")
            .Select(n =>
            {
                Assert.Equal(documentId, Params(n).GetProperty("documentId").GetInt32());
                return Params(n).GetProperty("lines").EnumerateArray().ToArray();
            })];

    /// <summary>
    ///  A keyboard move or resize that ends on lines flashes them: the notification is
    ///  sent before the command is answered, with the lines of the moved orientation that the control is on now.
    /// </summary>
    [Fact]
    public async Task AKeyboardMoveThatEndsOnLines_FlashesThem()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await SelectAsync(client, documentId, "okButton");

            // Ctrl+Left: to the next line on the left (x = 129). The lines met are vertical, and the button is on them.
            client.Notifications.Clear();
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.nudgeLeft" });
            JsonElement[] lines = Assert.Single(Flashes(client, documentId));
            Assert.NotEmpty(lines);
            Assert.All(lines, l => Assert.Equal("vertical", l.GetProperty("orientation").GetString()));
            (_, Line[] now, _) = await BeginAsync(client, documentId, "move", ["okButton"]);
            double left = Own(now, "okButton", "left"), right = Own(now, "okButton", "right");
            Assert.All(lines, l => Assert.Contains(l.GetProperty("offset").GetDouble(), new[] { left, right }));
            // They are lines of the drag package (other controls' or the form's), never the button's own.
            Assert.All(lines, l => Assert.Contains(now, n => n.ComponentId == l.GetProperty("componentId").GetString() && n.Offset == l.GetProperty("offset").GetDouble() && n.Orientation == "vertical"
                && (n.ComponentId != "okButton" || n.Filter is not null)));

            // Ctrl+Shift+Right: the right edge goes to the next line; only what that edge meets is flashed.
            client.Notifications.Clear();
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.nudgeWider" });
            lines = Assert.Single(Flashes(client, documentId));
            (_, now, _) = await BeginAsync(client, documentId, "move", ["okButton"]);
            right = Own(now, "okButton", "right");
            Assert.NotEmpty(lines);
            Assert.All(lines, l => Assert.Equal(right, l.GetProperty("offset").GetDouble()));
        }
    }

    /// <summary>An arrow nudge flashes too when it ends on a line; a move that meets none sends nothing (step 12).</summary>
    [Fact]
    public async Task AnArrowNudge_FlashesTheLinesItEndsOn_AndNothingOtherwise()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await SelectAsync(client, documentId, "okButton");

            // A pixel down: off every line (the button was beside Cancel and on the form's padding line).
            client.Notifications.Clear();
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveDown" });
            Assert.Contains("this.okButton.Location = new System.Drawing.Point(164, 105);", File(documentId), StringComparison.Ordinal);
            Assert.Empty(Flashes(client, documentId));

            // A pixel up again: its bottom is back on the form's padding line, its top and baseline beside Cancel's.
            client.Notifications.Clear();
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveUp" });
            JsonElement[] lines = Assert.Single(Flashes(client, documentId));
            Assert.All(lines, l => Assert.Equal("horizontal", l.GetProperty("orientation").GetString()));
            JsonElement padding = Assert.Single(lines, l => l.TryGetProperty("filter", out JsonElement f) && f.GetString() == "padding.bottom");
            Assert.Equal("high", padding.GetProperty("priority").GetString());
            Assert.Contains(lines, l => l.GetProperty("componentId").GetString() == "cancelButton" && l.GetProperty("type").GetString() == "top");
            Assert.Contains(lines, l => l.GetProperty("componentId").GetString() == "cancelButton" && l.GetProperty("type").GetString() == "baseline");

            // A move sideways along that row says nothing of the horizontal lines it was on all along: a pixel left
            // and back again, the button is beside Cancel once more (its margin line) and only vertical lines are sent.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveLeft" });
            client.Notifications.Clear();
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveRight" });
            Assert.Contains("this.okButton.Location = new System.Drawing.Point(164, 104);", File(documentId), StringComparison.Ordinal);
            lines = Assert.Single(Flashes(client, documentId));
            Assert.NotEmpty(lines);
            Assert.All(lines, l => Assert.Equal("vertical", l.GetProperty("orientation").GetString()));
            Assert.Contains(lines, l => l.GetProperty("componentId").GetString() == "cancelButton" && l.GetProperty("filter").GetString() == "margin.right");

            // A resize nudge (Shift+arrows) flashes only what the right or the bottom edge meets: a pixel wider and
            // back, the right edge is beside Cancel again; the left edge, on other controls' lines, is not said.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.sizeWider" });
            client.Notifications.Clear();
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.sizeNarrower" });
            lines = Assert.Single(Flashes(client, documentId));
            Assert.NotEmpty(lines);
            Assert.All(lines, l => Assert.Equal(164 + 75, l.GetProperty("offset").GetDouble() - Origin(documentId).X));
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.sizeTaller" });
            client.Notifications.Clear();
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.sizeShorter" });
            lines = Assert.Single(Flashes(client, documentId));
            Assert.All(lines, l => Assert.Equal("horizontal", l.GetProperty("orientation").GetString()));
            Assert.All(lines, l => Assert.Equal(104 + 23, l.GetProperty("offset").GetDouble() - Origin(documentId).Y));
            Assert.Contains(lines, l => l.TryGetProperty("filter", out JsonElement f) && f.GetString() == "padding.bottom");

            // With Snap to Grid only the form's snap lines count, as in a drag: this form has none.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveDown" });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.snapToGrid" });
            client.Notifications.Clear();
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.nudgeUp" });
            Assert.Contains("this.okButton.Location = new System.Drawing.Point(164, 104);", File(documentId), StringComparison.Ordinal);
            Assert.Empty(Flashes(client, documentId));

            // A locked control does not move: nothing is flashed.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.snapToGrid" });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Locked", value = true });
            client.Notifications.Clear();
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.nudgeLeft" });
            Assert.Empty(Flashes(client, documentId));
        }
    }

    /// <summary>Where the form's client area is on the surface (guide/list).</summary>
    private (double X, double Y) Origin(int documentId)
    {
        DesignDocument document = _server.Documents.Find(documentId)!;
        System.Drawing.Point origin = Core.Platform.UiThread.Current.InvokeAsync(() => DesignSnapLines.ClientBounds(document.Form, document.Form).Location).GetAwaiter().GetResult();
        return (origin.X, origin.Y);
    }

    /// <summary>What a resize moves is its right or its bottom edge: lines the other edges are on are not met by it.</summary>
    [Fact]
    public void LinesMet_AreOfTheMovedOrientation_AndOfTheMovedEdgeForAResize()
    {
        static Protocol.Messages.SnapLine V(string id, double offset, Protocol.Messages.SnapLineType type) => new(id, Protocol.Messages.SnapLineOrientation.Vertical, offset, type);
        static Protocol.Messages.SnapLine H(string id, double offset, Protocol.Messages.SnapLineType type) => new(id, Protocol.Messages.SnapLineOrientation.Horizontal, offset, type);
        Protocol.Messages.SnapLine[] own = [V("me", 10, Protocol.Messages.SnapLineType.Left), V("me", 50, Protocol.Messages.SnapLineType.Right), H("me", 20, Protocol.Messages.SnapLineType.Top), H("me", 40, Protocol.Messages.SnapLineType.Bottom)];
        Protocol.Messages.SnapLine left = V("a", 10, Protocol.Messages.SnapLineType.Left), right = V("b", 50, Protocol.Messages.SnapLineType.Right), top = H("c", 20, Protocol.Messages.SnapLineType.Top), bottom = H("d", 40, Protocol.Messages.SnapLineType.Bottom);
        Protocol.Messages.SnapLine[] targets = [left, right, top, bottom, V("e", 51, Protocol.Messages.SnapLineType.Right), V("f", 50, Protocol.Messages.SnapLineType.Left)];

        Assert.Equal([left, right], DocumentHost.LinesMet(own, targets, vertical: true, resize: false));
        Assert.Equal([top, bottom], DocumentHost.LinesMet(own, targets, vertical: false, resize: false));
        Assert.Equal([right], DocumentHost.LinesMet(own, targets, vertical: true, resize: true));
        Assert.Equal([bottom], DocumentHost.LinesMet(own, targets, vertical: false, resize: true));
    }

    /// <summary>
    ///  Ctrl+arrows on a control placed by a flow or table layout panel (review of D-230): no line is searched, the
    ///  move is one pixel and the panel decides: the control stays where the panel puts it, nothing is written and no
    ///  undo step is left. Ctrl+Shift+arrows size it by a pixel (it has nothing to snap to).
    /// </summary>
    [Theory]
    [InlineData("FlowForm", "secondButton")]
    [InlineData("LayoutGridForm", "saveButton")]
    public async Task SnapLineNudges_InALayoutPanel_MoveByAPixel_AndThePanelDecides(string form, string control)
    {
        (TestClient client, int documentId, _) = await OpenAsync(form);
        await using (client)
        {
            string original = File(documentId);
            await SelectAsync(client, documentId, control);
            async Task<bool> CanUndoAsync() => (await CallAsync(client, "command/status", new { documentId })).GetProperty("states").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean();

            foreach (string commandId in new[] { "edit.nudgeLeft", "edit.nudgeRight", "edit.nudgeUp", "edit.nudgeDown" })
            {
                client.Notifications.Clear();
                await CallAsync(client, "command/invoke", new { documentId, commandId });
                Assert.Equal(original, File(documentId));
                Assert.False(await CanUndoAsync(), commandId);
                Assert.Empty(Flashes(client, documentId));
            }

            // A resize has no line to go to either: one pixel, one undo step.
            string size = original.Split('\n').Select(l => l.Trim()).Single(l => l.StartsWith($"this.{control}.Size", StringComparison.Ordinal));
            int width = int.Parse(size[(size.IndexOf('(') + 1)..size.IndexOf(',')], System.Globalization.CultureInfo.InvariantCulture);
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.nudgeWider" });
            Assert.Contains($"this.{control}.Size = new System.Drawing.Size({width + 1},", File(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, File(documentId));
        }
    }

    /// <summary>With Snap to Grid the arrows step by the grid and Ctrl+arrows by a pixel, as in Visual Studio.</summary>
    [Fact]
    public async Task WithSnapToGrid_ArrowsStepByTheGrid_AndCtrlArrowsByAPixel()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await SelectAsync(client, documentId, "okButton");
            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.snapToGrid" });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveDown" });
            Assert.Contains("this.okButton.Location = new System.Drawing.Point(164, 112);", File(documentId), StringComparison.Ordinal);
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.nudgeRight" });
            Assert.Contains("this.okButton.Location = new System.Drawing.Point(165, 112);", File(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>Tab and Shift+Tab walk the controls (wrapping around), Escape selects the parent.</summary>
    [Fact]
    public async Task TabShiftTabAndEscape_MoveTheSelection()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            async Task<string> Run(string commandId)
            {
                await CallAsync(client, "command/invoke", new { documentId, commandId });
                return _server.Documents.Find(documentId)!.PrimarySelection!;
            }

            Assert.Equal("cancelButton", await Run("edit.selectNext"));
            Assert.Equal("okButton", await Run("edit.selectNext"));
            Assert.Equal("cancelButton", await Run("edit.selectPrevious"));
            Assert.Equal(root, await Run("edit.selectParent"));
            Assert.Equal("userLabel", await Run("edit.selectPrevious"));
        }
    }

    private string File(int documentId) => _server.Documents.Find(documentId)!.File!.Editor.Text;

    /// <summary>Snap to Grid (Phase 7.3): a document's option, a checked command, sent to the client in the drag package.</summary>
    [Fact]
    public async Task SnapToGrid_IsACheckedCommand_SentWithTheDrag()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement off = await CallAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "okButton" }, pointer = new { x = 0, y = 0 } });
            Assert.False(off.GetProperty("grid").GetProperty("snapToGrid").GetBoolean());
            Assert.Equal(8, off.GetProperty("grid").GetProperty("size").GetDouble());
            await CallAsync(client, "drag/cancel", new { sessionId = off.GetProperty("sessionId").GetString() });

            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.snapToGrid" });
            JsonElement state = (await CallAsync(client, "command/status", new { documentId })).GetProperty("states").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "view.snapToGrid");
            Assert.True(state.GetProperty("checked").GetBoolean());
            JsonElement on = await CallAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "okButton" }, pointer = new { x = 0, y = 0 } });
            Assert.True(on.GetProperty("grid").GetProperty("snapToGrid").GetBoolean());
            await CallAsync(client, "drag/cancel", new { sessionId = on.GetProperty("sessionId").GetString() });
        }
    }

    /// <summary>
    ///  A move hides the moved controls in their places while it lasts (an empty region: the client draws their
    ///  pictures where they go), so they are not seen twice; a cancel and a commit show them again. A resize hides nothing.
    /// </summary>
    [Fact]
    public async Task AMove_HidesTheMovedControlsInTheirPlaces_UntilItEnds()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            Control ok = (Control)_server.Documents.Find(documentId)!.File!.Design!.Find("okButton")!;
            Task<bool> HiddenAsync() => Core.Platform.UiThread.Current.InvokeAsync(() => ok.Region is not null);

            string session = (await CallAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "okButton" }, pointer = new { x = 0, y = 0 } })).GetProperty("sessionId").GetString()!;
            Assert.True(await HiddenAsync());
            await CallAsync(client, "drag/cancel", new { sessionId = session });
            await Core.Platform.UiThread.Current.InvokeAsync(() => 0);
            Assert.False(await HiddenAsync());

            session = (await CallAsync(client, "drag/begin", new { documentId, kind = "resize", componentIds = new[] { "okButton" }, pointer = new { x = 0, y = 0 }, handle = "e" })).GetProperty("sessionId").GetString()!;
            Assert.False(await HiddenAsync());
            await CallAsync(client, "drag/cancel", new { sessionId = session });

            Rectangle bounds = await Core.Platform.UiThread.Current.InvokeAsync(() => ok.Bounds);
            session = (await CallAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "okButton" }, pointer = new { x = 0, y = 0 } })).GetProperty("sessionId").GetString()!;
            Assert.True(await HiddenAsync());
            await CallAsync(client, "drag/commit", new { sessionId = session, bounds = new[] { new { componentId = "okButton", bounds = new { x = bounds.X + 8, y = bounds.Y, width = bounds.Width, height = bounds.Height } } } });
            Assert.False(await HiddenAsync());
            Assert.DoesNotContain("Region", File(documentId), StringComparison.Ordinal);
        }
    }

    private static IEnumerable<string?> LastSelection(TestClient client)
        => Params(client.Notifications.Last(n => n.GetProperty("method").GetString() == "selection/changed")).GetProperty("componentIds").EnumerateArray().Select(e => e.GetString());

    private async Task<int> RefusedAsync(TestClient client, string method, object parameters)
        => (await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 98, method, @params = parameters }))).GetProperty("error").GetProperty("code").GetInt32();

    /// <summary>
    ///  Ctrl-drag copy: the dragged control stays, a copy is added at the drop with
    ///  the tab index after the parent's highest, and it becomes the selection; one undo removes it. The clipboard is
    ///  not touched.
    /// </summary>
    [Fact]
    public async Task ACopyingDrag_LeavesTheOriginal_AddsACopyAtTheDrop_AndKeepsTheClipboard()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string original = File(documentId);
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "cancelButton" } });
            (string session, Line[] lines, _) = await BeginAsync(client, documentId, "move", ["okButton"]);
            double left = Own(lines, "okButton", "left"), top = Own(lines, "okButton", "top");

            await CallAsync(client, "drag/commit", new { sessionId = session, copy = true, bounds = new[] { new { componentId = "okButton", bounds = new { x = left - 60, y = top - 30, width = 75, height = 23 } } } });

            string text = File(documentId);
            Assert.Contains("this.okButton.Location = new System.Drawing.Point(164, 104);", text, StringComparison.Ordinal);
            Assert.Contains("this.button1.Location = new System.Drawing.Point(104, 74);", text, StringComparison.Ordinal);
            Assert.Contains("this.button1.TabIndex = 7;", text, StringComparison.Ordinal);
            Assert.Equal(["button1"], LastSelection(client));
            await AssertGoldenAsync("DragCopy", documentId);

            // The design loaded from that text has both; the session is gone.
            Assert.NotNull(await Find(_server.Documents.Find(documentId)!.File!, "button1"));
            Assert.Equal(RpcErrorCodes.NotFound, await RefusedAsync(client, "drag/commit", new { sessionId = session, bounds = Array.Empty<object>() }));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, File(documentId));

            // The clipboard still holds what was copied before the drag.
            JsonElement pasted = await CallAsync(client, "clipboard/paste", new { documentId });
            Assert.Equal(["button1"], pasted.GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()));
        }
    }

    /// <summary>Several controls dropped into another container: the copies go there, the originals stay in theirs.</summary>
    [Fact]
    public async Task ACopyingDrag_IntoAContainer_AddsTheCopiesThere()
    {
        (TestClient client, int documentId, _) = await OpenAsync("NestedContainersForm");
        await using (client)
        {
            string original = File(documentId);
            (string session, _, JsonElement package) = await BeginAsync(client, documentId, "move", ["deepButton", "deepCheckBox"]);
            JsonElement group = package.GetProperty("dropTargets").EnumerateArray().Single(t => t.GetProperty("componentId").GetString() == "innerGroup");
            double gx = group.GetProperty("bounds").GetProperty("x").GetDouble(), gy = group.GetProperty("bounds").GetProperty("y").GetDouble();

            await CallAsync(client, "drag/commit", new
            {
                sessionId = session,
                targetParentId = "innerGroup",
                copy = true,
                bounds = new[]
                {
                    new { componentId = "deepButton", bounds = new { x = gx + 200, y = gy + 4, width = 100, height = 23 } },
                    new { componentId = "deepCheckBox", bounds = new { x = gx + 200, y = gy + 36, width = 110, height = 19 } },
                },
            });

            string text = File(documentId);
            Assert.Contains("this.innerGroup.Controls.Add(this.button1);", text, StringComparison.Ordinal);
            Assert.Contains("this.innerGroup.Controls.Add(this.checkBox1);", text, StringComparison.Ordinal);
            Assert.Contains("this.innerPanel.Controls.Add(this.deepButton);", text, StringComparison.Ordinal);
            Assert.Contains("this.deepButton.Location = new System.Drawing.Point(12, 12);", text, StringComparison.Ordinal);
            Assert.Contains("this.button1.Location = new System.Drawing.Point(200, 4);", text, StringComparison.Ordinal);
            Assert.Contains("this.checkBox1.Location = new System.Drawing.Point(200, 36);", text, StringComparison.Ordinal);
            // After the group's highest (the panel's 0), in the copied order.
            Assert.Contains("this.button1.TabIndex = 1;", text, StringComparison.Ordinal);
            Assert.Contains("this.checkBox1.TabIndex = 2;", text, StringComparison.Ordinal);
            Assert.Equal(["button1", "checkBox1"], LastSelection(client).Order());

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, File(documentId));
        }
    }

    /// <summary>
    ///  A copying drag of a list view with groups: the copy has groups of its own, the locals declared again
    ///  under new names and named by the copy's statements; the original keeps its own. One undo.
    /// </summary>
    [Fact]
    public async Task ACopyingDrag_OfAListView_CopiesItsGroupsLocals()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            string original = File(documentId);
            (string session, Line[] lines, _) = await BeginAsync(client, documentId, "move", ["produceList"]);
            double left = Own(lines, "produceList", "left"), top = Own(lines, "produceList", "top");
            await CallAsync(client, "drag/commit", new { sessionId = session, copy = true, bounds = new[] { new { componentId = "produceList", bounds = new { x = left + 40, y = top + 40, width = 200, height = 160 } } } });

            string text = File(documentId);
            Assert.Contains("System.Windows.Forms.ListViewGroup listViewGroup3 = new System.Windows.Forms.ListViewGroup(\"Fruit\", System.Windows.Forms.HorizontalAlignment.Left);", text, StringComparison.Ordinal);
            Assert.Contains("new System.Windows.Forms.ListViewItem(\"Carrot\", listViewGroup4),", text, StringComparison.Ordinal);
            Assert.Contains("new System.Windows.Forms.ListViewItem(\"Apple\", listViewGroup1),", text, StringComparison.Ordinal);
            Assert.Contains("this.listView1.Groups.AddRange(", text, StringComparison.Ordinal);
            Assert.Equal(["listView1"], LastSelection(client));
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.undo" });
            Assert.Equal(original, File(documentId));
        }
    }

    /// <summary>A container is copied with what it contains; a control dragged with its container is copied once, inside it.</summary>
    [Fact]
    public async Task ACopyingDrag_OfAContainer_CopiesItsChildren()
    {
        (TestClient client, int documentId, _) = await OpenAsync("NestedContainersForm");
        await using (client)
        {
            string original = File(documentId);
            (string session, Line[] lines, _) = await BeginAsync(client, documentId, "move", ["innerPanel", "deepButton"]);
            double left = Own(lines, "innerPanel", "left"), top = Own(lines, "innerPanel", "top");

            await CallAsync(client, "drag/commit", new
            {
                sessionId = session,
                copy = true,
                bounds = new[]
                {
                    new { componentId = "innerPanel", bounds = new { x = left + 8, y = top + 16, width = 312, height = 160 } },
                    new { componentId = "deepButton", bounds = new { x = left + 20, y = top + 28, width = 100, height = 23 } },
                },
            });

            string text = File(documentId);
            Assert.Contains("this.innerGroup.Controls.Add(this.panel1);", text, StringComparison.Ordinal);
            Assert.Contains("this.panel1.Location = new System.Drawing.Point(20, 40);", text, StringComparison.Ordinal);
            Assert.Contains("this.panel1.TabIndex = 1;", text, StringComparison.Ordinal);
            Assert.Contains("this.panel1.Controls.Add(this.button1);", text, StringComparison.Ordinal);
            Assert.Contains("this.panel1.Controls.Add(this.checkBox1);", text, StringComparison.Ordinal);
            // The children keep their places and tab indexes; the button was not copied a second time.
            Assert.Contains("this.button1.Location = new System.Drawing.Point(12, 12);", text, StringComparison.Ordinal);
            Assert.Contains("this.checkBox1.TabIndex = 1;", text, StringComparison.Ordinal);
            Assert.DoesNotContain("button2", text, StringComparison.Ordinal);
            Assert.Equal(["panel1"], LastSelection(client));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, File(documentId));
        }
    }

    /// <summary>A copy of an inherited control is the form's own: a field and a creation in the derived file.</summary>
    [Fact]
    public async Task ACopyingDrag_OfAnInheritedControl_IsTheFormsOwn()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            string original = File(documentId);
            (string session, Line[] lines, _) = await BeginAsync(client, documentId, "move", ["okButton"]);
            double left = Own(lines, "okButton", "left"), top = Own(lines, "okButton", "top");

            await CallAsync(client, "drag/commit", new { sessionId = session, copy = true, bounds = new[] { new { componentId = "okButton", bounds = new { x = left - 100, y = top, width = 75, height = 23 } } } });

            string text = File(documentId);
            Assert.Contains("this.button1 = new System.Windows.Forms.Button();", text, StringComparison.Ordinal);
            Assert.Contains("private System.Windows.Forms.Button button1;", text, StringComparison.Ordinal);
            Assert.Contains("this.button1.Location = new System.Drawing.Point(173, 185);", text, StringComparison.Ordinal);
            Assert.Contains("this.Controls.Add(this.button1);", text, StringComparison.Ordinal);
            // The inherited one is not moved: no statement of the derived file places it.
            Assert.DoesNotContain("this.okButton.Location", text, StringComparison.Ordinal);
            Assert.Equal(["button1"], LastSelection(client));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, File(documentId));
        }
    }

    /// <summary>Only a move can copy: a resize with <c>copy</c> is refused, nothing is written, and the drag stays open.</summary>
    [Fact]
    public async Task AResize_CannotCopy()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string original = File(documentId);
            (string session, Line[] lines, _) = await BeginAsync(client, documentId, "resize", ["okButton"], "se");
            double left = Own(lines, "okButton", "left"), top = Own(lines, "okButton", "top");
            var bounds = new[] { new { componentId = "okButton", bounds = new { x = left, y = top, width = 90, height = 30 } } };

            Assert.Equal(RpcErrorCodes.InvalidParams, await RefusedAsync(client, "drag/commit", new { sessionId = session, bounds, copy = true }));
            Assert.Equal(original, File(documentId));

            await CallAsync(client, "drag/commit", new { sessionId = session, bounds });
            Assert.Contains("this.okButton.Size = new System.Drawing.Size(90, 30);", File(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("okButton1", File(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>One copy dropped on a layout panel goes where it is dropped: a table's free cell, a flow's position.</summary>
    [Fact]
    public async Task ACopyingDrag_IntoLayoutPanels_TakesTheCellOrThePositionOfTheDrop()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            // The save button is in the last row's second cell; its copy is dropped on the free first cell of that row.
            JsonElement table = Assert.Single(await SelectAsync(client, documentId, "tableLayoutPanel1"), g => g.GetProperty("kind").GetString() == "selectionBorder");
            (double tx, double ty, _, double th) = Rect(table);
            string before = File(documentId);
            (string session, _, _) = await BeginAsync(client, documentId, "move", ["saveButton"]);
            await CallAsync(client, "drag/commit", new { sessionId = session, copy = true, bounds = new[] { new { componentId = "saveButton", bounds = new { x = tx + 4, y = ty + th - 30, width = 75, height = 23 } } } });

            string text = File(documentId);
            Assert.Contains("this.tableLayoutPanel1.Controls.Add(this.button1, 0, 2);", text, StringComparison.Ordinal);
            Assert.Contains("this.tableLayoutPanel1.Controls.Add(this.saveButton, 1, 2);", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.button1.Location", text, StringComparison.Ordinal);
            Assert.Contains("this.button1.TabIndex = 5;", text, StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, File(documentId));
        }

        (client, documentId, _) = await OpenAsync("FlowForm");
        await using (client)
        {
            // The flow runs right to left: a copy of the third button dropped at the panel's right end comes first.
            JsonElement first = Assert.Single(await SelectAsync(client, documentId, "firstButton"), g => g.GetProperty("kind").GetString() == "selectionBorder");
            (double fx, double fy, _, _) = Rect(first);
            string before = File(documentId);
            (string session, _, _) = await BeginAsync(client, documentId, "move", ["thirdButton"]);
            await CallAsync(client, "drag/commit", new { sessionId = session, copy = true, bounds = new[] { new { componentId = "thirdButton", bounds = new { x = fx + 60, y = fy, width = 75, height = 23 } } } });

            string text = File(documentId);
            Assert.Contains("            this.flowLayoutPanel1.Controls.Add(this.button1);\n            this.flowLayoutPanel1.Controls.Add(this.firstButton);\n", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.button1.Location", text, StringComparison.Ordinal);
            Assert.Contains("this.button1.TabIndex = 3;", text, StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, File(documentId));
        }
    }

    /// <summary>A copy of a component that is a local of InitializeComponent (GenerateMember False) is a local too.</summary>
    [Fact]
    public async Task ACopyingDrag_OfALocal_IsALocal()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalsForm");
        await using (client)
        {
            string original = File(documentId);
            (string session, Line[] lines, _) = await BeginAsync(client, documentId, "move", ["captionLabel"]);
            double left = Own(lines, "captionLabel", "left"), top = Own(lines, "captionLabel", "top");

            await CallAsync(client, "drag/commit", new { sessionId = session, copy = true, bounds = new[] { new { componentId = "captionLabel", bounds = new { x = left + 10, y = top + 60, width = 42, height = 15 } } } });

            string text = File(documentId);
            Assert.Contains("            System.Windows.Forms.Label label1 = new System.Windows.Forms.Label();\n", text, StringComparison.Ordinal);
            Assert.Contains("            label1.Location = new System.Drawing.Point(22, 75);\n", text, StringComparison.Ordinal);
            Assert.Contains("            captionLabel.Location = new System.Drawing.Point(12, 15);\n", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.label1", text, StringComparison.Ordinal);
            Assert.Equal(["label1"], LastSelection(client));
            Assert.NotNull(await Find(_server.Documents.Find(documentId)!.File!, "label1"));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, File(documentId));
        }
    }

    /// <summary>Without a target each copy goes beside its original: controls of two parents, one transaction, one undo.</summary>
    [Fact]
    public async Task ACopyingDrag_OfControlsOfSeveralParents_CopiesEachIntoItsOwn()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GroupsForm");
        await using (client)
        {
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.RadioButton", bounds = new { x = 200, y = 120, width = 0, height = 0 }, parentId = "previewPanel" });
            string before = File(documentId);
            // Where the added radio button is: its own lines of a drag that is cancelled.
            (string probe, Line[] probed, _) = await BeginAsync(client, documentId, "move", ["radioButton1"]);
            (double X, double Y, double W, double H) other = (Own(probed, "radioButton1", "left"), Own(probed, "radioButton1", "top"), 104.0, 19.0);
            await CallAsync(client, "drag/cancel", new { sessionId = probe });
            (string session, Line[] lines, _) = await BeginAsync(client, documentId, "move", ["smallRadio", "radioButton1"]);
            double left = Own(lines, "smallRadio", "left"), top = Own(lines, "smallRadio", "top");

            await CallAsync(client, "drag/commit", new
            {
                sessionId = session,
                copy = true,
                bounds = new[]
                {
                    new { componentId = "smallRadio", bounds = new { x = left + 40, y = top + 100, width = 54.0, height = 19.0 } },
                    new { componentId = "radioButton1", bounds = new { x = other.X + 40, y = other.Y + 100, width = other.W, height = other.H } },
                },
            });

            string text = File(documentId);
            Assert.Contains("this.optionsGroup.Controls.Add(this.radioButton2);", text, StringComparison.Ordinal);
            Assert.Contains("this.radioButton2.Location = new System.Drawing.Point(52, 124);", text, StringComparison.Ordinal);
            Assert.Contains("this.radioButton2.TabIndex = 3;", text, StringComparison.Ordinal);
            // The second copy takes the next free name after the first plan's, in its own parent.
            Assert.Contains("this.previewPanel.Controls.Add(this.radioButton3);", text, StringComparison.Ordinal);
            Assert.Contains("this.radioButton3.TabIndex = 2;", text, StringComparison.Ordinal);
            Assert.Equal(["radioButton2", "radioButton3"], LastSelection(client).Order());

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, File(documentId));
        }
    }

    /// <summary>A copy dropped on a taken cell does not swap: it takes the table's first free cell, or none when all are taken.</summary>
    [Fact]
    public async Task ACopyingDrag_OntoATakenCell_TakesAFreeOne()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            (double x, double y, _, _) = Rect(Assert.Single(await SelectAsync(client, documentId, "nameTextBox"), g => g.GetProperty("kind").GetString() == "selectionBorder"));
            for (int i = 1; i <= 2; i++)
            {
                (string session, _, _) = await BeginAsync(client, documentId, "move", ["saveButton"]);
                await CallAsync(client, "drag/commit", new { sessionId = session, copy = true, bounds = new[] { new { componentId = "saveButton", bounds = new { x = x + 10, y, width = 75, height = 23 } } } });
            }

            string text = File(documentId);
            Assert.Contains("this.tableLayoutPanel1.Controls.Add(this.nameTextBox, 1, 0);", text, StringComparison.Ordinal);
            Assert.Contains("this.tableLayoutPanel1.Controls.Add(this.button1, 0, 2);", text, StringComparison.Ordinal);
            Assert.Contains("this.tableLayoutPanel1.Controls.Add(this.button2);", text, StringComparison.Ordinal);
        }
    }
}
