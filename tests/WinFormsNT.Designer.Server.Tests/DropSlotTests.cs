// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Design;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Drop slots and the insertion mark: <c>drag/begin</c> sends the slots each
///  drop target's designer offers the dragged control, and <c>drag/commit</c> with a slot puts the control at the
///  slot's place, also as a copy. FlowForm: flowLayoutPanel1 (docked at the bottom, right to left, padding 6) with
///  firstButton, secondButton, thirdButton. LayoutGridForm: tableLayoutPanel1 fills the form, 2 x 3; nameLabel (0, 0),
///  nameTextBox (1, 0), notesLabel (0, 1), notesTextBox (1, 1), saveButton (1, 2); the cell (0, 2) is free.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class DropSlotTests : FormServerTests
{
    private int _errorId = 9700;

    /// <summary>A slot as it is sent: its index in its target, where the pointer selects it, and its mark (surface, design units).</summary>
    private sealed record Sent(int Index, Rectangle Area, Rectangle Mark);

    private static Rectangle Box(JsonElement rect)
        => new((int)rect.GetProperty("x").GetDouble(), (int)rect.GetProperty("y").GetDouble(), (int)rect.GetProperty("width").GetDouble(), (int)rect.GetProperty("height").GetDouble());

    private static JsonElement Target(JsonElement package, string id)
        => Assert.Single(package.GetProperty("dropTargets").EnumerateArray(), t => t.GetProperty("componentId").GetString() == id);

    /// <summary>The slots of a drop target in a drag package, in the order sent (none: the target has no <c>slots</c>).</summary>
    private static Sent[] Slots(JsonElement package, string target)
        => Target(package, target).TryGetProperty("slots", out JsonElement slots)
            ? [.. slots.EnumerateArray().Select(s => new Sent(s.GetProperty("index").GetInt32(), Box(s.GetProperty("area")), Box(s.GetProperty("mark"))))]
            : [];

    /// <summary>The slot under a point: the first whose area holds it, as the page chooses.</summary>
    private static Sent? Under(Sent[] slots, Point point) => slots.FirstOrDefault(s => s.Area.Contains(point));

    private async Task<(string Session, JsonElement Package)> BeginAsync(TestClient client, int documentId, string kind, string[] ids, string? handle = null)
    {
        JsonElement package = await CallAsync(client, "drag/begin", handle is null
            ? new { documentId, kind, componentIds = ids, pointer = new { x = 0, y = 0 } }
            : new { documentId, kind, componentIds = ids, pointer = new { x = 0, y = 0 }, handle });
        return (package.GetProperty("sessionId").GetString()!, package);
    }

    private Task<JsonElement> BeginCreateAsync(TestClient client, int documentId, string type = "System.Windows.Forms.Button")
        => CallAsync(client, "drag/begin", new { documentId, kind = "create", componentIds = Array.Empty<string>(), pointer = new { x = 0, y = 0 }, toolboxItemId = type });

    private async Task<JsonElement> RefusedAsync(TestClient client, string method, object parameters)
        => (await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = _errorId++, method, @params = parameters }))).GetProperty("error");

    private async Task<Rectangle> BoundsAsync(TestClient client, int documentId, string id)
    {
        (double x, double y, double w, double h) = Rect(Array.Find(await SelectAsync(client, documentId, id), g => g.GetProperty("kind").GetString() == "selectionBorder"));
        return new Rectangle((int)x, (int)y, (int)w, (int)h);
    }

    private static object Bounds(string id, Rectangle r) => new[] { new { componentId = id, bounds = new { x = r.X, y = r.Y, width = r.Width, height = r.Height } } };

    private static Task<T> Ui<T>(Func<T> call) => Core.Platform.UiThread.Current.InvokeAsync(call);

    private static IEnumerable<string?> LastSelection(TestClient client)
        => Params(client.Notifications.Last(n => n.GetProperty("method").GetString() == "selection/changed")).GetProperty("componentIds").EnumerateArray().Select(e => e.GetString());

    /// <summary>
    ///  a drag from the toolbox is sent the new control's size (the outline drawn under the
    ///  pointer) and, for a container without slots, the lines its new control snaps to (the container's controls and
    ///  its padding); a flow, which places by slot, has none.
    /// </summary>
    [Fact]
    public async Task ACreateDrag_IsSentTheItemsSize_AndTheLinesOfAFreeContainer()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("FlowForm");
        await using (client)
        {
            JsonElement package = await BeginCreateAsync(client, documentId);
            JsonElement size = package.GetProperty("itemSize");
            Assert.Equal((75, 23), (size.GetProperty("width").GetInt32(), size.GetProperty("height").GetInt32()));
            JsonElement[] lines = [.. Target(package, root).GetProperty("snapLines").EnumerateArray()];
            Assert.Contains(lines, l => l.GetProperty("componentId").GetString() == "flowLayoutPanel1");
            Assert.All(lines, l => Assert.NotEqual("$new", l.GetProperty("componentId").GetString()));
            JsonElement flow = Target(package, "flowLayoutPanel1");
            Assert.True(!flow.TryGetProperty("snapLines", out JsonElement none) || none.ValueKind == JsonValueKind.Null);
        }
    }

    /// <summary>
    ///  The risk the plan names (the mark is drawn from slots, the place decided by the host): for every flow
    ///  direction, in one line and wrapped into several with controls of different sizes, the slot under each point of
    ///  a grid over the panel names the index <c>FlowIndexAt</c> gives that point; for a control of the flow (counted
    ///  without it) and for a new one from the toolbox. What is sent is the designer's slot at the panel's corner.
    /// </summary>
    [Theory]
    [InlineData(FlowDirection.LeftToRight, false)]
    [InlineData(FlowDirection.RightToLeft, false)]
    [InlineData(FlowDirection.TopDown, false)]
    [InlineData(FlowDirection.BottomUp, false)]
    [InlineData(FlowDirection.LeftToRight, true)]
    [InlineData(FlowDirection.RightToLeft, true)]
    [InlineData(FlowDirection.TopDown, true)]
    [InlineData(FlowDirection.BottomUp, true)]
    // A flow whose RightToLeft is Yes is laid out mirrored when it is horizontal: it reads the other way.
    [InlineData(FlowDirection.LeftToRight, false, true)]
    [InlineData(FlowDirection.RightToLeft, false, true)]
    [InlineData(FlowDirection.LeftToRight, true, true)]
    [InlineData(FlowDirection.TopDown, false, true)]
    public async Task AFlowsSlotUnderAPoint_NamesTheIndexADropThereGets(FlowDirection direction, bool wrapped, bool rightToLeft = false)
    {
        (TestClient client, int documentId, _) = await OpenAsync("FlowForm");
        await using (client)
        {
            DesignDocument document = _server.Documents.Find(documentId)!;
            LoadedDesign design = document.File!.Design!;
            FlowLayoutPanel flow = (FlowLayoutPanel)(await Find(document.File!, "flowLayoutPanel1"))!;
            Control third = (Control)(await Find(document.File!, "thirdButton"))!;

            // The live panel only: nothing is committed, the slots are read from the design as it is laid out.
            await Ui(() =>
            {
                flow.Dock = DockStyle.None;
                flow.AutoSize = false;
                flow.FlowDirection = direction;
                flow.RightToLeft = rightToLeft ? RightToLeft.Yes : RightToLeft.No;
                flow.WrapContents = wrapped;
                flow.Controls[1].Size = new Size(60, 40);
                bool horizontal = direction is FlowDirection.LeftToRight or FlowDirection.RightToLeft;
                flow.Bounds = wrapped ? (horizontal ? new Rectangle(10, 10, 180, 150) : new Rectangle(10, 10, 250, 90)) : new Rectangle(10, 10, 280, 170);
                flow.PerformLayout();
                return true;
            });

            foreach (bool create in new[] { false, true })
            {
                JsonElement package = create ? await BeginCreateAsync(client, documentId) : (await BeginAsync(client, documentId, "move", ["thirdButton"])).Package;
                Sent[] sent = Slots(package, "flowLayoutPanel1");
                Rectangle area = Box(Target(package, "flowLayoutPanel1").GetProperty("bounds"));
                Control? moving = create ? null : third;

                (DropSlot[] offered, Point corner, int count) = await Ui(() =>
                {
                    using Button sample = new();
                    DropSlot[] slots = [.. ComponentDesigners.OfControl(design, flow).GetDropSlots(moving ?? sample)];
                    return (slots, DesignGeometry.Bounds(flow, document.Form).Location, flow.Controls.Cast<Control>().Count(c => c != moving));
                });

                // Sent as offered: the index is the place in the designer's list, the rectangles are on the surface.
                Assert.Equal(offered.Length, sent.Length);
                Assert.All(sent, s =>
                {
                    DropSlot slot = offered[s.Index];
                    Assert.Equal(new Rectangle(corner.X + slot.Area.X, corner.Y + slot.Area.Y, slot.Area.Width, slot.Area.Height), s.Area);
                    Assert.Equal(new Rectangle(corner.X + slot.Mark.X, corner.Y + slot.Mark.Y, slot.Mark.Width, slot.Mark.Height), s.Mark);
                });

                // Every position is offered, and every mark is a bar inside the panel.
                Assert.Equal(Enumerable.Range(0, count + 1), offered.Select(s => (int)s.Tag!).Distinct().Order());
                Assert.All(sent, s => Assert.True(Math.Min(s.Mark.Width, s.Mark.Height) == 2 && Math.Max(s.Mark.Width, s.Mark.Height) > 2 && area.IntersectsWith(s.Mark), $"{s.Mark} in {area}"));

                List<Point> points = [];
                for (int y = area.Top; y < area.Bottom; y += 3)
                {
                    for (int x = area.Left; x < area.Right; x += 3)
                    {
                        points.Add(new Point(x, y));
                    }
                }

                int[] expected = await Ui(() => points.Select(p => DocumentHost.FlowIndexAt(design, flow, document.Form, p, moving)).ToArray());
                HashSet<int> seen = [];
                for (int i = 0; i < points.Count; i++)
                {
                    Sent? under = Under(sent, points[i]);
                    Assert.True(under is not null && (int)offered[under.Index].Tag! == expected[i], $"{direction}, wrapped {wrapped}, create {create}: at {points[i]} the slot names {(under is null ? "nothing" : offered[under.Index].Tag)}, a drop there gets {expected[i]}.");
                    seen.Add(expected[i]);
                }

                // The grid met every position (the sample is not all one answer).
                Assert.Equal(count + 1, seen.Count);

                // Against the layout itself, not only the host's rule: in one line, the half of each control that is
                // nearer to the control before it (as the panel laid them out, whatever its direction and
                // RightToLeft say) is the place before that control, the other half the place after it.
                if (!wrapped)
                {
                    Rectangle[] laid = await Ui(() => flow.Controls.Cast<Control>().Where(c => c != moving).Select(c => DesignGeometry.Bounds(c, document.Form)).ToArray());
                    Assert.True(laid.Length >= 2);
                    Point Middle(Rectangle r) => new(r.X + (r.Width / 2), r.Y + (r.Height / 2));
                    bool along = direction is FlowDirection.LeftToRight or FlowDirection.RightToLeft;
                    Point step = along ? new(Math.Sign(Middle(laid[1]).X - Middle(laid[0]).X), 0) : new(0, Math.Sign(Middle(laid[1]).Y - Middle(laid[0]).Y));
                    Assert.True(Math.Abs(step.X) + Math.Abs(step.Y) == 1, $"{direction}: the controls are laid out along the flow's axis.");
                    for (int i = 0; i < laid.Length; i++)
                    {
                        Point middle = Middle(laid[i]);
                        Point before = new(middle.X - (step.X * 8), middle.Y - (step.Y * 8)), after = new(middle.X + (step.X * 8), middle.Y + (step.Y * 8));
                        Assert.Equal(i, (int)offered[Assert.IsType<Sent>(Under(sent, before)).Index].Tag!);
                        Assert.Equal(i + 1, (int)offered[Assert.IsType<Sent>(Under(sent, after)).Index].Tag!);
                    }
                }
            }
        }
    }

    /// <summary>
    ///  The same for a table: the slot under a point is the cell <c>CellAt</c> gives it, also in a table with padding.
    ///  A control of the table is offered every cell (a taken one swaps); a new control only the free one.
    /// </summary>
    [Fact]
    public async Task ATablesSlotUnderAPoint_IsTheCellADropThereGets()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            DesignDocument document = _server.Documents.Find(documentId)!;
            LoadedDesign design = document.File!.Design!;
            TableLayoutPanel table = (TableLayoutPanel)(await Find(document.File!, "tableLayoutPanel1"))!;
            Control notes = (Control)(await Find(document.File!, "notesLabel"))!;

            foreach (int padding in new[] { 0, 9 })
            {
                await Ui(() =>
                {
                    table.Padding = new Padding(padding);
                    table.PerformLayout();
                    return true;
                });

                foreach (bool create in new[] { false, true })
                {
                    JsonElement package = create ? await BeginCreateAsync(client, documentId) : (await BeginAsync(client, documentId, "move", ["notesLabel"])).Package;
                    Sent[] sent = Slots(package, "tableLayoutPanel1");
                    Rectangle area = Box(Target(package, "tableLayoutPanel1").GetProperty("bounds"));
                    DropSlot[] offered = await Ui(() =>
                    {
                        using Button sample = new();
                        return ComponentDesigners.OfControl(design, table).GetDropSlots(create ? sample : notes).ToArray();
                    });

                    TableLayoutPanelCellPosition[] cells = [.. offered.Select(s => (TableLayoutPanelCellPosition)s.Tag!)];
                    Assert.Equal(create ? [new TableLayoutPanelCellPosition(0, 2)] : [.. from row in Enumerable.Range(0, 3) from column in Enumerable.Range(0, 2) select new TableLayoutPanelCellPosition(column, row)], cells);
                    // A cell's mark is its box: the area itself.
                    Assert.All(sent, s => Assert.Equal(s.Area, s.Mark));

                    List<Point> points = [];
                    for (int y = area.Top + padding; y < area.Bottom - padding; y += 5)
                    {
                        for (int x = area.Left + padding; x < area.Right - padding; x += 5)
                        {
                            points.Add(new Point(x, y));
                        }
                    }

                    (int Column, int Row)[] expected = await Ui(() => points.Select(p => DocumentHost.CellAt(table, document.Form, p)).ToArray());
                    int met = 0;
                    for (int i = 0; i < points.Count; i++)
                    {
                        Sent? under = Under(sent, points[i]);
                        if (under is null)
                        {
                            // No slot: the cell there is taken, and the control comes from outside.
                            Assert.True(create && expected[i] != (0, 2), $"No slot at {points[i]} (cell {expected[i]}), padding {padding}.");
                            continue;
                        }

                        met++;
                        Assert.Equal(expected[i], (cells[under.Index].Column, cells[under.Index].Row));
                    }

                    Assert.True(met > 0);
                }
            }
        }
    }

    /// <summary>
    ///  thirdButton dropped in the slot before firstButton of the right-to-left flow becomes the first (golden file),
    ///  wherever its bounds are: the slot says where, not the center of the bounds. One undo step.
    /// </summary>
    [Fact]
    public async Task ADrop_InAFlowsSlot_InsertsAtTheSlotsIndex()
    {
        (TestClient client, int documentId, _) = await OpenAsync("FlowForm");
        await using (client)
        {
            string before = Text(documentId);
            Rectangle first = await BoundsAsync(client, documentId, "firstButton");
            Rectangle third = await BoundsAsync(client, documentId, "thirdButton");
            (string session, JsonElement package) = await BeginAsync(client, documentId, "move", ["thirdButton"]);
            Sent[] slots = Slots(package, "flowLayoutPanel1");

            // The pointer right of the first button's middle (the flow begins at the right): the bar is at its right.
            Sent slot = Assert.IsType<Sent>(Under(slots, new Point(first.Right - 10, first.Y + 10)));
            Assert.Equal(new Rectangle(first.Right + 2, first.Y, 2, first.Height), slot.Mark);
            // Only the root and the flow are targets, and only the flow offers slots.
            Assert.Empty(Slots(package, "FlowForm"));

            // The bounds stay where the control was (their center says "last"); the slot says "first".
            await CallAsync(client, "drag/commit", new { sessionId = session, targetParentId = "flowLayoutPanel1", bounds = Bounds("thirdButton", third), slot = new { targetId = "flowLayoutPanel1", index = slot.Index } });
            await AssertGoldenAsync("Slot_FlowInsert", documentId);
            Assert.Contains("            this.flowLayoutPanel1.Controls.Add(this.thirdButton);\n            this.flowLayoutPanel1.Controls.Add(this.firstButton);\n            this.flowLayoutPanel1.Controls.Add(this.secondButton);\n", Text(documentId).ReplaceLineEndings("\n"), StringComparison.Ordinal);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));

            // The middle and the end, without a target parent: the slot names the target.
            foreach ((Point at, string order) in new[]
            {
                (new Point(first.Left + 10, first.Y + 10), "first,third,second"),
                (new Point(third.Left + 10, first.Y + 10), "first,second,third"),
            })
            {
                (session, package) = await BeginAsync(client, documentId, "move", ["thirdButton"]);
                slot = Assert.IsType<Sent>(Under(Slots(package, "flowLayoutPanel1"), at));
                await CallAsync(client, "drag/commit", new { sessionId = session, bounds = Bounds("thirdButton", third), slot = new { targetId = "flowLayoutPanel1", index = slot.Index } });
                string text = Text(documentId).ReplaceLineEndings("\n");
                Assert.Contains(string.Concat(order.Split(',').Select(n => $"            this.flowLayoutPanel1.Controls.Add(this.{n}Button);\n")), text, StringComparison.Ordinal);
                if (text != before.ReplaceLineEndings("\n"))
                {
                    await CallAsync(client, "undo", new { documentId });
                }

                Assert.Equal(before, Text(documentId));
            }
        }
    }

    /// <summary>
    ///  Ctrl-drag into a slot (D-271 with D-330): the copy takes the slot's place and the original stays (golden file).
    ///  The slots count the flow without the dragged control, so a slot after the original is one further for the
    ///  copy. One undo step each.
    /// </summary>
    [Fact]
    public async Task ACopy_DroppedInAFlowsSlot_TakesTheSlotsPlace_AndTheOriginalStays()
    {
        (TestClient client, int documentId, _) = await OpenAsync("FlowForm");
        await using (client)
        {
            string before = Text(documentId);
            Rectangle first = await BoundsAsync(client, documentId, "firstButton");
            Rectangle second = await BoundsAsync(client, documentId, "secondButton");
            Rectangle third = await BoundsAsync(client, documentId, "thirdButton");

            // Between the first and the second button: the copy of the third goes there.
            (string session, JsonElement package) = await BeginAsync(client, documentId, "move", ["thirdButton"]);
            Sent slot = Assert.IsType<Sent>(Under(Slots(package, "flowLayoutPanel1"), new Point(first.Left + 10, first.Y + 10)));
            Assert.Equal(new Rectangle(second.Right + 2, second.Y, 2, second.Height), slot.Mark);
            await CallAsync(client, "drag/commit", new { sessionId = session, copy = true, targetParentId = "flowLayoutPanel1", bounds = Bounds("thirdButton", third), slot = new { targetId = "flowLayoutPanel1", index = slot.Index } });
            await AssertGoldenAsync("Slot_FlowCopy", documentId);
            Assert.Equal(["button1"], LastSelection(client));
            string text = Text(documentId).ReplaceLineEndings("\n");
            Assert.Contains(string.Concat(new[] { "firstButton", "button1", "secondButton", "thirdButton" }.Select(n => $"            this.flowLayoutPanel1.Controls.Add(this.{n});\n")), text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.button1.Location", text, StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));

            // The copy of the first button dropped in the last slot comes after the third; in the first slot (the
            // one before the second button, the first without the dragged one) it comes after its original.
            foreach ((Point at, string[] order) in new[]
            {
                (new Point(third.Left - 20, first.Y + 10), new[] { "firstButton", "secondButton", "thirdButton", "button1" }),
                (new Point(second.Right - 10, first.Y + 10), ["firstButton", "button1", "secondButton", "thirdButton"]),
            })
            {
                (session, package) = await BeginAsync(client, documentId, "move", ["firstButton"]);
                slot = Assert.IsType<Sent>(Under(Slots(package, "flowLayoutPanel1"), at));
                await CallAsync(client, "drag/commit", new { sessionId = session, copy = true, bounds = Bounds("firstButton", first), slot = new { targetId = "flowLayoutPanel1", index = slot.Index } });
                Assert.Contains(string.Concat(order.Select(n => $"            this.flowLayoutPanel1.Controls.Add(this.{n});\n")), Text(documentId).ReplaceLineEndings("\n"), StringComparison.Ordinal);
                await CallAsync(client, "undo", new { documentId });
                Assert.Equal(before, Text(documentId));
            }
        }
    }

    /// <summary>
    ///  A table's cells as slots: saveButton dropped in the free cell's slot takes it (golden file); notesLabel dropped
    ///  in nameLabel's slot swaps with it (the golden file of the swap by bounds); a copy takes the slot's free cell,
    ///  and a taken one's slot gives it the first free cell (a copy never swaps). One undo step each.
    /// </summary>
    [Fact]
    public async Task ADrop_InATablesSlot_TakesTheCell_SwapsOrCopies()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string before = Text(documentId);
            Rectangle save = await BoundsAsync(client, documentId, "saveButton");
            Rectangle name = await BoundsAsync(client, documentId, "nameLabel");
            Rectangle notes = await BoundsAsync(client, documentId, "notesLabel");
            Rectangle table = await BoundsAsync(client, documentId, "tableLayoutPanel1");
            Point free = new(table.X + 30, table.Bottom - 20);

            (string session, JsonElement package) = await BeginAsync(client, documentId, "move", ["saveButton"]);
            Sent slot = Assert.IsType<Sent>(Under(Slots(package, "tableLayoutPanel1"), free));
            Assert.Equal(new Rectangle(table.X, table.Bottom - 35, 90, 35), slot.Mark);
            await CallAsync(client, "drag/commit", new { sessionId = session, targetParentId = "tableLayoutPanel1", bounds = Bounds("saveButton", save), slot = new { targetId = "tableLayoutPanel1", index = slot.Index } });
            await AssertGoldenAsync("Slot_TableCell", documentId);
            Assert.Contains("this.tableLayoutPanel1.Controls.Add(this.saveButton, 0, 2);", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));

            // A swap: the taken cell is a slot for a control of the table.
            (session, package) = await BeginAsync(client, documentId, "move", ["notesLabel"]);
            slot = Assert.IsType<Sent>(Under(Slots(package, "tableLayoutPanel1"), new Point(name.X + 2, name.Y + 2)));
            await CallAsync(client, "drag/commit", new { sessionId = session, targetParentId = "tableLayoutPanel1", bounds = Bounds("notesLabel", notes), slot = new { targetId = "tableLayoutPanel1", index = slot.Index } });
            await AssertGoldenAsync("Table_Swap", documentId);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));

            // A copy into the free cell's slot, then (the cell now taken) into a taken cell's slot: nothing is free,
            // so the table places that copy itself and no control leaves its cell.
            (session, package) = await BeginAsync(client, documentId, "move", ["saveButton"]);
            slot = Assert.IsType<Sent>(Under(Slots(package, "tableLayoutPanel1"), free));
            await CallAsync(client, "drag/commit", new { sessionId = session, copy = true, bounds = Bounds("saveButton", save), slot = new { targetId = "tableLayoutPanel1", index = slot.Index } });
            string copied = Text(documentId);
            Assert.Contains("this.tableLayoutPanel1.Controls.Add(this.button1, 0, 2);", copied, StringComparison.Ordinal);
            Assert.Contains("this.tableLayoutPanel1.Controls.Add(this.saveButton, 1, 2);", copied, StringComparison.Ordinal);
            Assert.DoesNotContain("this.button1.Location", copied, StringComparison.Ordinal);

            (session, package) = await BeginAsync(client, documentId, "move", ["saveButton"]);
            slot = Assert.IsType<Sent>(Under(Slots(package, "tableLayoutPanel1"), new Point(name.X + 2, name.Y + 2)));
            await CallAsync(client, "drag/commit", new { sessionId = session, copy = true, bounds = Bounds("saveButton", save), slot = new { targetId = "tableLayoutPanel1", index = slot.Index } });
            string again = Text(documentId);
            Assert.Contains("this.tableLayoutPanel1.Controls.Add(this.nameLabel, 0, 0);", again, StringComparison.Ordinal);
            Assert.Contains("this.tableLayoutPanel1.Controls.Add(this.button2);", again, StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(copied, Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>
    ///  A toolbox item dragged over the surface (<c>drag/begin</c> with <c>create</c>): the targets and their slots,
    ///  no session. The item added at a point of a slot's area lands at the slot's place, as the mark said.
    /// </summary>
    [Fact]
    public async Task AToolboxDrag_GetsTheTargetsAndSlots_AndNoSession()
    {
        (TestClient client, int documentId, _) = await OpenAsync("FlowForm");
        await using (client)
        {
            string before = Text(documentId);
            Rectangle first = await BoundsAsync(client, documentId, "firstButton");
            Rectangle second = await BoundsAsync(client, documentId, "secondButton");
            JsonElement package = await BeginCreateAsync(client, documentId);
            Assert.Equal(string.Empty, package.GetProperty("sessionId").GetString());
            Assert.Empty(package.GetProperty("snapLines").EnumerateArray());
            Assert.Equal(["FlowForm", "flowLayoutPanel1"], package.GetProperty("dropTargets").EnumerateArray().Select(t => t.GetProperty("componentId").GetString()));

            // Between the first and the second button (right to left): the bar is in the gap between them.
            Point at = new(first.Left + 10, first.Y + 10);
            Sent slot = Assert.IsType<Sent>(Under(Slots(package, "flowLayoutPanel1"), at));
            Assert.Equal(new Rectangle(second.Right + 2, second.Y, 2, second.Height), slot.Mark);
            Assert.Equal(before, Text(documentId));

            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Button", bounds = new { x = at.X, y = at.Y, width = 0, height = 0 }, parentId = "flowLayoutPanel1" });
            Assert.Contains(string.Concat(new[] { "firstButton", "button1", "secondButton", "thirdButton" }.Select(n => $"            this.flowLayoutPanel1.Controls.Add(this.{n});\n")), Text(documentId).ReplaceLineEndings("\n"), StringComparison.Ordinal);

            // There is nothing to commit, and an item that is not in the toolbox is not found; a component that is
            // not a control has no place on the surface: no targets.
            Assert.Equal(RpcErrorCodes.NotFound, (await RefusedAsync(client, "drag/commit", new { sessionId = string.Empty, bounds = Array.Empty<object>() })).GetProperty("code").GetInt32());
            Assert.Equal(RpcErrorCodes.NotFound, (await RefusedAsync(client, "drag/begin", new { documentId, kind = "create", componentIds = Array.Empty<string>(), pointer = new { x = 0, y = 0 }, toolboxItemId = "System.Windows.Forms.NoSuchControl" })).GetProperty("code").GetInt32());
            Assert.Equal(RpcErrorCodes.NotFound, (await RefusedAsync(client, "drag/begin", new { documentId, kind = "create", componentIds = Array.Empty<string>(), pointer = new { x = 0, y = 0 } })).GetProperty("code").GetInt32());
            Assert.Empty((await BeginCreateAsync(client, documentId, "System.Windows.Forms.Timer")).GetProperty("dropTargets").EnumerateArray());
        }
    }

    /// <summary>
    ///  What a commit with a slot refuses, each time leaving the file as it was and the drag open: a resize, a slot of
    ///  a target that offered none, an index the target does not have, a slot of another target than the drop's.
    ///  Several controls dragged together are offered no slots (only one dragged alone gets a place). A design
    ///  loaded again since the drag began makes its slots stale: the drop is placed by its bounds instead. A drag left
    ///  open ends with its document.
    /// </summary>
    [Fact]
    public async Task ACommitWithASlot_IsRefused_WhenTheDragHasNoSuchSlot()
    {
        (TestClient client, int documentId, _) = await OpenAsync("FlowForm");
        await using (client)
        {
            string before = Text(documentId);
            Rectangle third = await BoundsAsync(client, documentId, "thirdButton");
            object bounds = Bounds("thirdButton", third);

            async Task RefusedWithAsync(string session, object slot, string? target, string message)
            {
                JsonElement error = await RefusedAsync(client, "drag/commit", target is null ? new { sessionId = session, bounds, slot } : new { sessionId = session, bounds, slot, targetParentId = target });
                Assert.Equal(RpcErrorCodes.InvalidParams, error.GetProperty("code").GetInt32());
                Assert.Contains(message, error.GetProperty("message").GetString(), StringComparison.Ordinal);
                Assert.Equal(before, Text(documentId));
            }

            (string session, JsonElement package) = await BeginAsync(client, documentId, "move", ["thirdButton"]);
            int count = Slots(package, "flowLayoutPanel1").Length;
            Assert.Equal(5, count); // two areas before each of the two other buttons, and the panel itself: the end
            await RefusedWithAsync(session, new { targetId = "FlowForm", index = 0 }, null, "FlowForm offered this drag no slot 0");
            await RefusedWithAsync(session, new { targetId = "firstButton", index = 0 }, null, "firstButton offered this drag no slot 0");
            await RefusedWithAsync(session, new { targetId = "flowLayoutPanel1", index = count }, null, $"no slot {count}");
            await RefusedWithAsync(session, new { targetId = "flowLayoutPanel1", index = -1 }, null, "no slot -1");
            await RefusedWithAsync(session, new { targetId = "flowLayoutPanel1", index = 0 }, "FlowForm", "the drop's target is FlowForm");

            // The drag survived the refusals: a slot it has commits (the last one: the place the control has already).
            await CallAsync(client, "drag/commit", new { sessionId = session, bounds, slot = new { targetId = "flowLayoutPanel1", index = count - 1 } });
            Assert.Equal(before, Text(documentId));

            // A resize has no slots; the refusal keeps it open, and it commits without one.
            (session, package) = await BeginAsync(client, documentId, "resize", ["thirdButton"], "e");
            Assert.Empty(package.GetProperty("dropTargets").EnumerateArray());
            await RefusedWithAsync(session, new { targetId = "flowLayoutPanel1", index = 0 }, null, "Only one component moved alone");
            await CallAsync(client, "drag/commit", new { sessionId = session, bounds });

            // Two controls dragged together: no slots are sent, and naming one is refused.
            (session, package) = await BeginAsync(client, documentId, "move", ["thirdButton", "secondButton"]);
            Assert.All(package.GetProperty("dropTargets").EnumerateArray(), t => Assert.False(t.TryGetProperty("slots", out _)));
            await RefusedWithAsync(session, new { targetId = "flowLayoutPanel1", index = 0 }, null, "offered this drag no slot");
            await CallAsync(client, "drag/cancel", new { sessionId = session });

            // The design is loaded again while a drag is open (a change from elsewhere): its slots are stale. The drop
            // is not lost: it is placed by its bounds, as a commit without a slot is. The slot says "last" (where the
            // control is), the bounds are over the right half of the first button: it becomes the first.
            Rectangle first = await BoundsAsync(client, documentId, "firstButton");
            (session, package) = await BeginAsync(client, documentId, "move", ["thirdButton"]);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "firstButton" }, name = "Text", value = "One" });
            string changed = Text(documentId);
            await CallAsync(client, "drag/commit", new { sessionId = session, bounds = Bounds("thirdButton", new Rectangle(first.Right - 40, first.Y, 75, 23)), slot = new { targetId = "flowLayoutPanel1", index = count - 1 } });
            Assert.NotEqual(changed, Text(documentId));
            Assert.Contains(string.Concat(new[] { "third", "first", "second" }.Select(n => $"            this.flowLayoutPanel1.Controls.Add(this.{n}Button);\n")), Text(documentId).ReplaceLineEndings("\n"), StringComparison.Ordinal);
            Assert.Equal(RpcErrorCodes.NotFound, (await RefusedAsync(client, "drag/commit", new { sessionId = session, bounds })).GetProperty("code").GetInt32());

            // A drag left open ends with its document: after the close there is no such session.
            (session, _) = await BeginAsync(client, documentId, "move", ["thirdButton"]);
            await CallAsync(client, "document/close", new { documentId });
            JsonElement gone = await RefusedAsync(client, "drag/commit", new { sessionId = session, bounds });
            Assert.Equal(RpcErrorCodes.NotFound, gone.GetProperty("code").GetInt32());
            Assert.Contains("No drag session", gone.GetProperty("message").GetString(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  What the host reads from a slot's tag: an index, a table's cell, or nothing (the slot only drew a
    ///  mark, and the drop is placed by its bounds).
    /// </summary>
    [Fact]
    public void ASlotsTag_NamesAnIndexOrACell_OrNothing()
    {
        Rectangle r = new(0, 0, 10, 10);
        Assert.Equal(new DocumentHost.SlotPlace(3, null), DocumentHost.SlotPlace.Of(new DropSlot(r, r, 3)));
        Assert.Equal(new DocumentHost.SlotPlace(0, null), DocumentHost.SlotPlace.Of(new DropSlot(r, r, -4)));
        Assert.Equal(new DocumentHost.SlotPlace(null, (1, 2)), DocumentHost.SlotPlace.Of(new DropSlot(r, r, new TableLayoutPanelCellPosition(1, 2))));
        Assert.Null(DocumentHost.SlotPlace.Of(new DropSlot(r, r)));
        Assert.Null(DocumentHost.SlotPlace.Of(new DropSlot(r, r, "between")));
    }

    /// <summary>
    ///  A hidden control of a flow has no place on the surface: it counts for the index (it is in the code's order)
    ///  and gives no area, so no point is "before" it; the slots and the host's rule agree on that.
    /// </summary>
    [Fact]
    public async Task AHiddenControlOfAFlow_CountsForTheIndex_AndIsNotAPlace()
    {
        (TestClient client, int documentId, _) = await OpenAsync("FlowForm");
        await using (client)
        {
            DesignDocument document = _server.Documents.Find(documentId)!;
            LoadedDesign design = document.File!.Design!;
            FlowLayoutPanel flow = (FlowLayoutPanel)(await Find(document.File!, "flowLayoutPanel1"))!;
            await Ui(() =>
            {
                flow.Controls[1].Visible = false;
                flow.PerformLayout();
                return true;
            });

            JsonElement package = await BeginCreateAsync(client, documentId);
            Sent[] sent = Slots(package, "flowLayoutPanel1");
            Rectangle area = Box(Target(package, "flowLayoutPanel1").GetProperty("bounds"));
            DropSlot[] offered = await Ui(() =>
            {
                using Button sample = new();
                return ComponentDesigners.OfControl(design, flow).GetDropSlots(sample).ToArray();
            });

            // Before the first, before the third, and the end (after all three): never before the hidden second.
            Assert.Equal([0, 2, 3], offered.Select(s => (int)s.Tag!).Distinct().Order());
            List<Point> points = [];
            for (int y = area.Top; y < area.Bottom; y += 3)
            {
                for (int x = area.Left; x < area.Right; x += 3)
                {
                    points.Add(new Point(x, y));
                }
            }

            int[] expected = await Ui(() => points.Select(p => DocumentHost.FlowIndexAt(design, flow, document.Form, p, null)).ToArray());
            Assert.DoesNotContain(1, expected);
            Assert.All(points.Zip(expected), pair => Assert.Equal(pair.Second, (int)offered[Assert.IsType<Sent>(Under(sent, pair.First)).Index].Tag!));

            // The end's bar is beside the last control that is shown.
            Rectangle third = await Ui(() => DesignGeometry.Bounds(flow.Controls[2], document.Form));
            Sent end = sent[^1];
            Assert.Equal(3, (int)offered[end.Index].Tag!);
            Assert.Equal(new Rectangle(third.Left - 4, third.Y, 2, third.Height), end.Mark);
        }
    }

    /// <summary>
    ///  The order of the drop targets is part of the contract: a target comes after the ones it is on top of.
    ///  A parent comes before what is inside it (a table that fills its form is as large as the form's client area
    ///  and is listed after it), and siblings come back to front: of two panels of the same size on each other, the
    ///  one in front is the last, which is the one a click there selects.
    /// </summary>
    [Fact]
    public async Task TheDropTargets_AreListedSoThatTheOneOnTopComesLast()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            JsonElement package = (await BeginAsync(client, documentId, "move", ["saveButton"])).Package;
            Assert.Equal(["LayoutGridForm", "tableLayoutPanel1"], package.GetProperty("dropTargets").EnumerateArray().Select(t => t.GetProperty("componentId").GetString()));
            Assert.Equal(Box(Target(package, "LayoutGridForm").GetProperty("bounds")), Box(Target(package, "tableLayoutPanel1").GetProperty("bounds")));
        }

        (client, documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            // Two panels of the same bounds on the form, the second over the first, and a third inside the second.
            Rectangle ok = await BoundsAsync(client, documentId, "okButton");
            Rectangle form = Box(Target((await BeginAsync(client, documentId, "move", ["okButton"])).Package, "LoginForm").GetProperty("bounds"));
            var bounds = new { x = form.X + 4, y = form.Y + 4, width = 120, height = 60 };
            // The second beside the first until both are there: a panel put over controls takes them in.
            foreach (int step in new[] { 0, 8 })
            {
                await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Panel", bounds = new { x = bounds.x + step, y = bounds.y + step, bounds.width, bounds.height }, parentId = "LoginForm" });
            }

            DesignDocument document = _server.Documents.Find(documentId)!;
            string[] frontToBack = await Ui(() =>
            {
                LoadedDesign design = document.File!.Design!;
                Control root = (Control)design.Root;
                return root.Controls.Cast<Control>().Select(c => DesignGeometry.Name(design, c)).OfType<string>().Where(n => n is "panel1" or "panel2").ToArray();
            });
            string onTop = frontToBack[0], below = frontToBack[1];
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Panel", bounds = new { x = bounds.x + 10, y = bounds.y + 10, width = 40, height = 30 }, parentId = onTop });

            // The add steps a new control off a sibling's corner: the live panels are put exactly on each other.
            Rectangle stacked = await Ui(() =>
            {
                LoadedDesign design = document.File!.Design!;
                Control top = (Control)design.Find(onTop)!, under = (Control)design.Find(below)!;
                under.Bounds = top.Bounds;
                return DesignGeometry.Bounds(top, document.Form);
            });

            JsonElement package = (await BeginAsync(client, documentId, "move", ["okButton"])).Package;
            string?[] targets = [.. package.GetProperty("dropTargets").EnumerateArray().Select(t => t.GetProperty("componentId").GetString())];
            Assert.Equal("LoginForm", targets[0]);
            Assert.Equal(Box(Target(package, onTop).GetProperty("bounds")), Box(Target(package, below).GetProperty("bounds")));
            Assert.True(Array.IndexOf(targets, below) < Array.IndexOf(targets, onTop), string.Join(", ", targets));
            Assert.True(Array.IndexOf(targets, onTop) < Array.IndexOf(targets, "panel3"), string.Join(", ", targets));

            // The page's rule on this list (the smallest target under the point, the last of equals) names the panel
            // a click there selects: the mark, the drop and a toolbox item's add agree.
            string? Chosen(Point p)
            {
                string? found = null;
                int size = int.MaxValue;
                foreach (JsonElement t in package.GetProperty("dropTargets").EnumerateArray())
                {
                    Rectangle b = Box(t.GetProperty("bounds"));
                    if (b.Contains(p) && b.Width * b.Height <= size)
                    {
                        size = b.Width * b.Height;
                        found = t.GetProperty("componentId").GetString();
                    }
                }

                return found;
            }

            Point free = new(stacked.X + 90, stacked.Y + 50);
            Assert.Equal(onTop, Chosen(free));
            Assert.Equal(onTop, await HitAsync(client, documentId, free.X, free.Y));
            Rectangle inner = await Ui(() => DesignGeometry.Bounds((Control)document.File!.Design!.Find("panel3")!, document.Form));
            Assert.Equal("panel3", Chosen(new Point(inner.X + 5, inner.Y + 5)));
            Assert.Equal("LoginForm", Chosen(new Point(ok.X + 2, ok.Y + 2)));

            // The same list for a toolbox item.
            Assert.Equal(targets, (await BeginCreateAsync(client, documentId)).GetProperty("dropTargets").EnumerateArray().Select(t => t.GetProperty("componentId").GetString()));
        }
    }

    /// <summary>
    ///  <c>CellAt</c> and the slots against the table's own layout, not against each other: the middle of every
    ///  control is in the cell the layout gave that control, in a table with padding, with cell borders, and scrolled.
    /// </summary>
    [Theory]
    [InlineData("plain")]
    [InlineData("padding")]
    [InlineData("borders")]
    [InlineData("scrolled")]
    public async Task ATablesCells_AreWhereItsLayoutPutThem(string variant)
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            DesignDocument document = _server.Documents.Find(documentId)!;
            LoadedDesign design = document.File!.Design!;
            TableLayoutPanel table = (TableLayoutPanel)(await Find(document.File!, "tableLayoutPanel1"))!;
            Control notes = (Control)(await Find(document.File!, "notesLabel"))!;
            await Ui(() =>
            {
                switch (variant)
                {
                    case "padding":
                        table.Padding = new Padding(9);
                        break;
                    case "borders":
                        table.CellBorderStyle = TableLayoutPanelCellBorderStyle.Single;
                        break;
                    case "scrolled":
                        // Tracks larger than the panel, and the panel scrolled into them.
                        table.Dock = DockStyle.None;
                        table.Bounds = new Rectangle(0, 0, 260, 160);
                        table.ColumnStyles[1] = new ColumnStyle(SizeType.Absolute, 300);
                        table.RowStyles[1] = new RowStyle(SizeType.Absolute, 200);
                        table.AutoScroll = true;
                        table.PerformLayout();
                        table.AutoScrollPosition = new Point(20, 10);
                        break;
                }

                table.PerformLayout();
                return true;
            });

            JsonElement package = (await BeginAsync(client, documentId, "move", ["notesLabel"])).Package;
            Sent[] sent = Slots(package, "tableLayoutPanel1");
            Rectangle area = Box(Target(package, "tableLayoutPanel1").GetProperty("bounds"));
            (DropSlot[] offered, (string Name, Point Middle, (int, int) Laid, (int, int) At)[] controls, Point scroll) = await Ui(() =>
            {
                DropSlot[] slots = [.. ComponentDesigners.OfControl(design, table).GetDropSlots(notes)];
                return (slots, table.Controls.Cast<Control>().Select(c =>
                {
                    Rectangle b = DesignGeometry.Bounds(c, document.Form);
                    Point middle = new(b.X + (b.Width / 2), b.Y + (b.Height / 2));
                    TableLayoutPanelCellPosition laid = table.GetPositionFromControl(c);
                    return (c.Name, middle, (laid.Column, laid.Row), DocumentHost.CellAt(table, document.Form, middle));
                }).ToArray(), table.DisplayRectangle.Location);
            });

            if (variant == "scrolled")
            {
                Assert.True(scroll.X < 0 && scroll.Y < 0, $"The table is scrolled: {scroll}.");
            }

            int checkedSlots = 0;
            Assert.Equal(5, controls.Length);
            foreach ((string name, Point middle, (int, int) laid, (int, int) at) in controls)
            {
                Assert.True(laid == at, $"{variant}: {name} is laid out in {laid}, CellAt says {at} for its middle {middle}.");
                if (area.Contains(middle))
                {
                    TableLayoutPanelCellPosition cell = (TableLayoutPanelCellPosition)offered[Assert.IsType<Sent>(Under(sent, middle)).Index].Tag!;
                    Assert.Equal(laid, (cell.Column, cell.Row));
                    checkedSlots++;
                }
            }

            Assert.True(checkedSlots >= 2, $"{variant}: only {checkedSlots} controls are in view.");
        }
    }
}
