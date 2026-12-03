// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 8.1: drops into layout panels. LayoutGridForm: tableLayoutPanel1 at (0, 0), 400 x 250, columns 90 and
///  the rest, rows 30, the rest and 35; nameLabel (0, 0), nameTextBox (1, 0), notesLabel (0, 1), notesTextBox (1, 1),
///  saveButton (1, 2). FlowForm: flowLayoutPanel1, right to left: firstButton, secondButton, thirdButton.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class LayoutPanelTests : FormServerTests
{
    private async Task<(double X, double Y, double W, double H)> BoundsAsync(TestClient client, int documentId, string id)
        => Rect(Array.Find(await SelectAsync(client, documentId, id), g => g.GetProperty("kind").GetString() == "selectionBorder"));

    /// <summary>A button from the toolbox dropped on the empty cell (0, 2) is added in that cell (golden file).</summary>
    [Fact]
    public async Task AToolboxDrop_OnATableCell_WritesTheCell()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            (double x, double y, _, double h) = await BoundsAsync(client, documentId, "tableLayoutPanel1");
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Button", bounds = new { x = x + 30, y = y + h - 20, width = 0, height = 0 }, parentId = "tableLayoutPanel1" });
            Assert.Equal("button1", added.GetProperty("componentId").GetString());
            await AssertGoldenAsync("Table_Drop", documentId);
        }
    }

    /// <summary>notesLabel dragged onto nameLabel's cell: the two swap cells (golden file), one undo step.</summary>
    [Fact]
    public async Task ADrag_OnATakenCellOfTheSameTable_SwapsTheCells()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string before = Text(documentId);
            (double x, double y, double w, double h) = await BoundsAsync(client, documentId, "nameLabel");
            (_, _, double nw, double nh) = await BoundsAsync(client, documentId, "notesLabel");
            JsonElement package = await CallAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "notesLabel" }, pointer = new { x = 0, y = 0 } });
            string session = package.GetProperty("sessionId").GetString()!;
            await CallAsync(client, "drag/commit", new { sessionId = session, targetParentId = "tableLayoutPanel1", bounds = new[] { new { componentId = "notesLabel", bounds = new { x, y, width = nw, height = nh } } } });
            await AssertGoldenAsync("Table_Swap", documentId);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>A button dropped between the first and the second button of a right-to-left flow goes between them (golden file).</summary>
    [Fact]
    public async Task AToolboxDrop_InAFlow_GoesWhereItIsDropped()
    {
        (TestClient client, int documentId, _) = await OpenAsync("FlowForm");
        await using (client)
        {
            (double fx, double fy, _, _) = await BoundsAsync(client, documentId, "firstButton");
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Button", bounds = new { x = fx - 3, y = fy + 10, width = 0, height = 0 }, parentId = "flowLayoutPanel1" });
            await AssertGoldenAsync("Flow_Drop", documentId);
        }
    }
    private async Task<(string AddColumn, string AddRow)> TableActionsAsync(TestClient client, int documentId, string table)
    {
        JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = table })).GetProperty("items").EnumerateArray()];
        // Then Remove Last Column and Row when the last ones are empty, Edit Rows and Columns (the dialog of
        // step 11), and the shared Dock in Parent Container (or Undock) item last.
        Assert.Equal(["Add Column", "Add Row"], items.Take(2).Select(i => i.GetProperty("displayName").GetString()));
        Assert.All(items.Skip(2).SkipLast(2), i => Assert.StartsWith("Remove Last ", i.GetProperty("displayName").GetString(), StringComparison.Ordinal));
        Assert.Equal("Edit Rows and Columns", items[^2].GetProperty("displayName").GetString());
        Assert.Matches("^(Dock|Undock) in Parent Container$", items[^1].GetProperty("displayName").GetString());
        return (items[0].GetProperty("id").GetString()!, items[1].GetProperty("id").GetString()!);
    }

    /// <summary>
    ///  in a table whose styles are mixed (rows 30, 100 % and 35), Add Row and Add Column raise the count and add a
    ///  percent style with the existing percent share (100), the absolute styles kept (golden files); one undo step each.
    /// </summary>
    [Fact]
    public async Task AddRowAndAddColumn_AddAPercentStyle_InAMixedTable()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string before = Text(documentId);
            (string addColumn, string addRow) = await TableActionsAsync(client, documentId, "tableLayoutPanel1");
            await CallAsync(client, "action/invoke", new { documentId, componentId = "tableLayoutPanel1", actionId = addRow });
            await AssertGoldenAsync("Table_AddRow", documentId);
            string afterRow = Text(documentId);
            await CallAsync(client, "action/invoke", new { documentId, componentId = "tableLayoutPanel1", actionId = addColumn });
            await AssertGoldenAsync("Table_AddRowAndColumn", documentId);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(afterRow, Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>The form's designer file replaced by <paramref name="change"/> of its text (as an IDE sends it, document/reload).</summary>
    private async Task<string> ReloadAsync(TestClient client, int documentId, string form, Func<string, string> change)
    {
        string text = change(Text(documentId));
        await CallAsync(client, "document/reload", new { documentId, path = Path.Combine(_sample.Directory, form + ".Designer.cs"), text });
        Assert.Equal(text, Text(documentId));
        return text;
    }

    private async Task<string[]> TableItemsAsync(TestClient client, int documentId, string table)
        => [.. (await CallAsync(client, "action/list", new { documentId, componentId = table })).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("displayName").GetString()!)];

    /// <summary>
    ///  Remove Last Row is offered when the last row holds no control (saveButton is in row 2: not offered); with
    ///  an empty fourth row it removes that row and its style, one undo step.
    /// </summary>
    [Fact]
    public async Task RemoveLastRow_RemovesAnEmptyLastRow()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            const string LastStyle = "            this.tableLayoutPanel1.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 35F));\n";
            const string Fourth = "            this.tableLayoutPanel1.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 20F));\n";
            string original = Text(documentId);
            Assert.DoesNotContain("Remove Last Row", await TableItemsAsync(client, documentId, "tableLayoutPanel1"));

            string four = await ReloadAsync(client, documentId, "LayoutGridForm", t => t.Replace(LastStyle, LastStyle + Fourth, StringComparison.Ordinal)
                .Replace("this.tableLayoutPanel1.RowCount = 3;", "this.tableLayoutPanel1.RowCount = 4;", StringComparison.Ordinal));
            Assert.NotEqual(original, four);
            JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = "tableLayoutPanel1" })).GetProperty("items").EnumerateArray()];
            string remove = items.Single(i => i.GetProperty("displayName").GetString() == "Remove Last Row").GetProperty("id").GetString()!;
            // The last column holds controls (nameTextBox, notesTextBox, saveButton).
            Assert.DoesNotContain(items, i => i.GetProperty("displayName").GetString() == "Remove Last Column");

            await CallAsync(client, "action/invoke", new { documentId, componentId = "tableLayoutPanel1", actionId = remove });
            string removed = Text(documentId);
            Assert.Contains("this.tableLayoutPanel1.RowCount = 3;", removed, StringComparison.Ordinal);
            Assert.DoesNotContain(Fourth, removed, StringComparison.Ordinal);
            Assert.Equal(3, StyleLines(removed, "tableLayoutPanel1", "RowStyles").Length);
            Assert.DoesNotContain("Remove Last Row", await TableItemsAsync(client, documentId, "tableLayoutPanel1"));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(four, Text(documentId));
        }
    }

    /// <summary>
    ///  a control that spans into the last column holds it. With a third column, Remove Last Column is offered
    ///  while saveButton (column 1) spans one column, and not when it spans two; nor when a control's cell is the last
    ///  column by its code alone.
    /// </summary>
    [Fact]
    public async Task RemoveLastColumn_IsNotOffered_WhenAControlSpansIntoIt()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            const string LastStyle = "            this.tableLayoutPanel1.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));\n";
            const string Third = "            this.tableLayoutPanel1.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 40F));\n";
            const string Span = "this.tableLayoutPanel1.SetColumnSpan(this.saveButton, 1);";
            string Three(string t) => t.Replace(LastStyle, LastStyle + Third, StringComparison.Ordinal)
                .Replace("this.tableLayoutPanel1.ColumnCount = 2;", "this.tableLayoutPanel1.ColumnCount = 3;", StringComparison.Ordinal);
            Assert.Contains(Span, Text(documentId), StringComparison.Ordinal);
            string original = Text(documentId);

            await ReloadAsync(client, documentId, "LayoutGridForm", Three);
            Assert.Contains("Remove Last Column", await TableItemsAsync(client, documentId, "tableLayoutPanel1"));

            string spanning = await ReloadAsync(client, documentId, "LayoutGridForm", t => t.Replace(Span, "this.tableLayoutPanel1.SetColumnSpan(this.saveButton, 2);", StringComparison.Ordinal));
            Assert.DoesNotContain("Remove Last Column", await TableItemsAsync(client, documentId, "tableLayoutPanel1"));
            Assert.Equal(spanning, Text(documentId));

            // A control placed in the third column by its code.
            await ReloadAsync(client, documentId, "LayoutGridForm", _ => Three(original).Replace("this.tableLayoutPanel1.Controls.Add(this.nameTextBox, 1, 0);", "this.tableLayoutPanel1.Controls.Add(this.nameTextBox, 2, 0);", StringComparison.Ordinal));
            Assert.DoesNotContain("Remove Last Column", await TableItemsAsync(client, documentId, "tableLayoutPanel1"));
        }
    }

    /// <summary>buttonsTable's column or row styles as the file has them: <c>Percent 50F</c>, <c>Absolute 40F</c>, an empty text for an auto-size one.</summary>
    private static string[] Tracks(string text, string member)
        => [.. StyleLines(text, "buttonsTable", member).Select(l => l[(l.IndexOf("Style(", StringComparison.Ordinal) + 6)..^3]
            .Replace("System.Windows.Forms.SizeType.", "", StringComparison.Ordinal).Replace(",", "", StringComparison.Ordinal))];

    /// <summary>
    ///  Remove Last Column and Row leave the percent styles adding up to 100 also
    ///  when absolute or auto-size styles remain: each keeps its part of their sum, to seven digits. A percent style
    ///  removed from percent styles only leaves an equal share; one percent style left takes 100; with none
    ///  left, or when they add up to 100 already (within 0.005), the styles left are not touched, and neither are
    ///  styles beyond the count, nor any style when the last track has none. DialogButtonsForm's table (its buttons
    ///  in the first two columns of its one row) rewritten through document/reload; one undo step each; a golden
    ///  file for the first case.
    /// </summary>
    [Fact]
    public async Task RemoveLast_LeavesThePercentStylesAddingUpTo100()
    {
        (TestClient client, int documentId, _) = await OpenAsync("DialogButtonsForm");
        await using (client)
        {
            string original = Text(documentId);
            static string Style(string track, string arguments) => $"            this.buttonsTable.{track}Styles.Add(new System.Windows.Forms.{track}Style({arguments}));\n";
            static string Arguments(string track) => track.Length == 0 ? "" : "System.Windows.Forms.SizeType." + track.Replace(" ", ", ", StringComparison.Ordinal);

            Task<string[]> RemoveAsync(bool rows, params string[] tracks) => RemoveOfAsync(rows, tracks.Length, tracks);

            // <count> tracks with the styles given (there may be more or fewer styles than tracks).
            async Task<string[]> RemoveOfAsync(bool rows, int count, params string[] tracks)
            {
                string member = rows ? "RowStyles" : "ColumnStyles", item = rows ? "Remove Last Row" : "Remove Last Column";
                string before = await ReloadAsync(client, documentId, "DialogButtonsForm", _ => rows
                    ? original.Replace(ButtonsRow, string.Concat(tracks.Select(t => Style("Row", Arguments(t)))), StringComparison.Ordinal)
                        .Replace("this.buttonsTable.RowCount = 1;", $"this.buttonsTable.RowCount = {count};", StringComparison.Ordinal)
                    : original.Replace(ButtonsColumns, string.Concat(tracks.Select(t => Style("Column", Arguments(t)))), StringComparison.Ordinal)
                        .Replace("this.buttonsTable.ColumnCount = 2;", $"this.buttonsTable.ColumnCount = {count};", StringComparison.Ordinal));
                Assert.Equal(tracks, Tracks(before, member));
                string[] other = Tracks(before, rows ? "ColumnStyles" : "RowStyles");
                JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = "buttonsTable" })).GetProperty("items").EnumerateArray()];
                string remove = items.Single(i => i.GetProperty("displayName").GetString() == item).GetProperty("id").GetString()!;
                await CallAsync(client, "action/invoke", new { documentId, componentId = "buttonsTable", actionId = remove });
                string after = Text(documentId);
                Assert.Contains($"this.buttonsTable.{(rows ? "RowCount" : "ColumnCount")} = {count - 1};", after, StringComparison.Ordinal);
                Assert.Equal(other, Tracks(after, rows ? "ColumnStyles" : "RowStyles"));
                if (count == 4 && tracks.SequenceEqual(["Percent 30F", "Absolute 40F", "Percent 30F", "Percent 40F"]))
                {
                    await AssertGoldenAsync("Table_RemoveLastColumnMixed", documentId);
                }

                await CallAsync(client, "undo", new { documentId });
                Assert.Equal(before, Text(documentId));
                await CallAsync(client, "redo", new { documentId });
                Assert.Equal(after, Text(documentId));
                return Tracks(after, member);
            }

            // Percent and absolute: the two percent styles left (30 and 30 of 100) share 100; the absolute one keeps its size.
            Assert.Equal(["Percent 50F", "Absolute 40F", "Percent 50F"], await RemoveAsync(rows: false, "Percent 30F", "Absolute 40F", "Percent 30F", "Percent 40F"));

            // Percent and auto-size, unequal shares: 20 and 40 keep their proportion (a third and two thirds, seven digits).
            Assert.Equal(["Percent 33.33333F", "", "Percent 66.66667F"], await RemoveAsync(rows: false, "Percent 20F", "", "Percent 40F", "Percent 40F"));

            // The last one is not a percent style, and the percent styles do not add up to 100 (as Add Column leaves them).
            Assert.Equal(["Percent 25F", "Absolute 40F", "Percent 75F"], await RemoveAsync(rows: false, "Percent 100F", "Absolute 40F", "Percent 300F", "Absolute 20F"));

            // Nothing to do: they add up to 100 already.
            Assert.Equal(["Percent 25F", "Absolute 40F", "Percent 75F"], await RemoveAsync(rows: false, "Percent 25F", "Absolute 40F", "Percent 75F", ""));

            // A percent style removed from percent styles only: an equal share again, whatever they had.
            Assert.Equal(["Percent 50F", "Percent 50F"], await RemoveAsync(rows: false, "Percent 20F", "Percent 40F", "Percent 40F"));

            // An absolute last one removed from beside percent styles only: they keep their proportion (and are not
            // touched when they add up to 100).
            Assert.Equal(["Percent 16.66667F", "Percent 33.33333F", "Percent 50F"], await RemoveAsync(rows: false, "Percent 10F", "Percent 20F", "Percent 30F", "Absolute 40F"));
            Assert.Equal(["Percent 10F", "Percent 20F", "Percent 70F"], await RemoveAsync(rows: false, "Percent 10F", "Percent 20F", "Percent 70F", "Absolute 40F"));

            // Within 0.005 of 100 (99.996): left alone.
            Assert.Equal(["Percent 33.332F", "Absolute 40F", "Percent 66.664F"], await RemoveAsync(rows: false, "Percent 33.332F", "Absolute 40F", "Percent 66.664F", "Percent 10F"));

            // A style beyond the count (three columns, four styles): the third style goes, the two tracks left share
            // 100, and the style that waited is not touched (it waits for a third column again).
            Assert.Equal(["Percent 100F", "Absolute 40F", "Percent 40F"], await RemoveOfAsync(rows: false, 3, "Percent 30F", "Absolute 40F", "Percent 30F", "Percent 40F"));

            // Fewer styles than tracks (four columns, three styles): the last track has no style, so no style changes.
            Assert.Equal(["Percent 30F", "Absolute 40F", "Percent 30F"], await RemoveOfAsync(rows: false, 4, "Percent 30F", "Absolute 40F", "Percent 30F"));

            // One percent style left: it takes 100.
            Assert.Equal(["Absolute 40F", "Percent 100F"], await RemoveAsync(rows: false, "Absolute 40F", "Percent 50F", "Percent 50F"));
            Assert.Equal(["Percent 100F", "Absolute 20F"], await RemoveAsync(rows: true, "Percent 60F", "Absolute 20F", "Percent 40F"));

            // No percent style left, or percent styles of 0: the styles left are as they were.
            Assert.Equal(["Absolute 40F", ""], await RemoveAsync(rows: false, "Absolute 40F", "", "Percent 100F"));
            Assert.Equal(["Percent 0F", "Absolute 40F"], await RemoveAsync(rows: false, "Percent 0F", "Absolute 40F", "Percent 100F"));

            // The rows, mixed.
            Assert.Equal(["Percent 25F", "Percent 75F", ""], await RemoveAsync(rows: true, "Percent 20F", "Percent 60F", "", "Percent 20F"));
        }
    }

    private static string[] StyleLines(string text, string table, string member)
        => [.. text.Split('\n').Where(l => l.Contains($"this.{table}.{member}.Add(", StringComparison.Ordinal)).Select(l => l.Trim())];

    private const string ButtonsColumns =
        "            this.buttonsTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));\n"
        + "            this.buttonsTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));\n";

    private const string ButtonsRow = "            this.buttonsTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 50F));\n";

    private static string ColumnStyle(string sizeType, string value) => $"            this.buttonsTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.{sizeType}, {value}));\n";

    /// <summary>
    ///  D-136's rule at its edges, on DialogButtonsForm's table rewritten through document/reload: tracks without a style
    ///  get an auto-size one first; a table with no track gets a 100 % style; a style waiting for the new track (more
    ///  styles than tracks) is used, none added; unequal percent styles all get an equal share; shares are written to seven
    ///  significant digits (100 / 11 = 9.090909F).
    /// </summary>
    [Fact]
    public async Task AddRowAndAddColumn_AtTheEdgesOfTheRule()
    {
        (TestClient client, int documentId, _) = await OpenAsync("DialogButtonsForm");
        await using (client)
        {
            string original = Text(documentId);
            Assert.Contains(ButtonsColumns, original, StringComparison.Ordinal);
            Assert.Contains(ButtonsRow, original, StringComparison.Ordinal);

            // No styles at all: the two columns get auto-size styles, the new one 100 %.
            await ReloadAsync(client, documentId, "DialogButtonsForm", t => t.Replace(ButtonsColumns, "", StringComparison.Ordinal));
            (string addColumn, string addRow) = await TableActionsAsync(client, documentId, "buttonsTable");
            await CallAsync(client, "action/invoke", new { documentId, componentId = "buttonsTable", actionId = addColumn });
            string[] columns = StyleLines(Text(documentId), "buttonsTable", "ColumnStyles");
            Assert.Equal(3, columns.Length);
            Assert.All(columns.Take(2), c => Assert.DoesNotContain("Percent", c, StringComparison.Ordinal));
            Assert.Contains("SizeType.Percent, 100F", columns[2], StringComparison.Ordinal);
            Assert.Contains("this.buttonsTable.ColumnCount = 3;", Text(documentId), StringComparison.Ordinal);

            // No row (RowCount 0, the default) and no row style: the first row gets 100 %.
            await ReloadAsync(client, documentId, "DialogButtonsForm", _ => original.Replace(ButtonsRow, "", StringComparison.Ordinal).Replace("            this.buttonsTable.RowCount = 1;\n", "", StringComparison.Ordinal));
            (addColumn, addRow) = await TableActionsAsync(client, documentId, "buttonsTable");
            await CallAsync(client, "action/invoke", new { documentId, componentId = "buttonsTable", actionId = addRow });
            Assert.Equal(["this.buttonsTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));"], StyleLines(Text(documentId), "buttonsTable", "RowStyles"));
            Assert.Contains("this.buttonsTable.RowCount = 1;", Text(documentId), StringComparison.Ordinal);

            // A style waits for the new row (RowCount 0, one style): it is used, the styles stay as they are.
            await ReloadAsync(client, documentId, "DialogButtonsForm", _ => original.Replace("            this.buttonsTable.RowCount = 1;\n", "", StringComparison.Ordinal));
            (addColumn, addRow) = await TableActionsAsync(client, documentId, "buttonsTable");
            await CallAsync(client, "action/invoke", new { documentId, componentId = "buttonsTable", actionId = addRow });
            Assert.Equal([ButtonsRow.Trim()], StyleLines(Text(documentId), "buttonsTable", "RowStyles"));
            Assert.Contains("this.buttonsTable.RowCount = 1;", Text(documentId), StringComparison.Ordinal);

            // Unequal percent styles (30 / 70) all get an equal share.
            await ReloadAsync(client, documentId, "DialogButtonsForm", _ => original.Replace(ButtonsColumns, ColumnStyle("Percent", "30F") + ColumnStyle("Percent", "70F"), StringComparison.Ordinal));
            (addColumn, addRow) = await TableActionsAsync(client, documentId, "buttonsTable");
            await CallAsync(client, "action/invoke", new { documentId, componentId = "buttonsTable", actionId = addColumn });
            Assert.Equal(Enumerable.Repeat(ColumnStyle("Percent", "33.33333F").Trim(), 3), StyleLines(Text(documentId), "buttonsTable", "ColumnStyles"));

            // Ten 10 % columns and one more: eleven shares of 9.090909F (seven significant digits).
            await ReloadAsync(client, documentId, "DialogButtonsForm", _ => original
                .Replace(ButtonsColumns, string.Concat(Enumerable.Repeat(ColumnStyle("Percent", "10F"), 10)), StringComparison.Ordinal)
                .Replace("this.buttonsTable.ColumnCount = 2;", "this.buttonsTable.ColumnCount = 10;", StringComparison.Ordinal));
            (addColumn, addRow) = await TableActionsAsync(client, documentId, "buttonsTable");
            await CallAsync(client, "action/invoke", new { documentId, componentId = "buttonsTable", actionId = addColumn });
            Assert.Equal(Enumerable.Repeat(ColumnStyle("Percent", "9.090909F").Trim(), 11), StyleLines(Text(documentId), "buttonsTable", "ColumnStyles"));
        }
    }

    /// <summary>
    ///  a Localizable form's table keeps its styles in the .resx (resources.ApplyResources, no Add statements): Add
    ///  Row raises the count and writes no style statement into the code.
    /// </summary>
    [Fact]
    public async Task AddRow_InALocalizableFormsTable_WritesNoStyleStatements()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            await ReloadAsync(client, documentId, "LocalizedForm", t => t
                .Replace("            this.helloButton = new System.Windows.Forms.Button();\n",
                    "            this.helloButton = new System.Windows.Forms.Button();\n            this.layoutTable = new System.Windows.Forms.TableLayoutPanel();\n", StringComparison.Ordinal)
                .Replace("            // \n            // LocalizedForm\n",
                    "            // \n            // layoutTable\n            // \n            resources.ApplyResources(this.layoutTable, \"layoutTable\");\n"
                    + "            this.layoutTable.ColumnCount = 1;\n            this.layoutTable.Name = \"layoutTable\";\n            this.layoutTable.RowCount = 1;\n"
                    + "            // \n            // LocalizedForm\n", StringComparison.Ordinal)
                .Replace("            this.Controls.Add(this.greetingLabel);\n",
                    "            this.Controls.Add(this.greetingLabel);\n            this.Controls.Add(this.layoutTable);\n", StringComparison.Ordinal)
                .Replace("        private System.Windows.Forms.Button helloButton;\n",
                    "        private System.Windows.Forms.Button helloButton;\n        private System.Windows.Forms.TableLayoutPanel layoutTable;\n", StringComparison.Ordinal));
            Assert.Contains("resources.ApplyResources(this.layoutTable, \"layoutTable\");", Text(documentId), StringComparison.Ordinal);

            (_, string addRow) = await TableActionsAsync(client, documentId, "layoutTable");
            await CallAsync(client, "action/invoke", new { documentId, componentId = "layoutTable", actionId = addRow });

            Assert.Contains("this.layoutTable.RowCount = 2;", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("layoutTable.RowStyles", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  a Localizable form's table keeps its styles in the .resx: Remove Last Row lowers the count and
    ///  writes no style statement into the code; one undo.
    /// </summary>
    [Fact]
    public async Task RemoveLastRow_InALocalizableFormsTable_WritesNoStyleStatements()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            string two = await ReloadAsync(client, documentId, "LocalizedForm", t => t
                .Replace("            this.helloButton = new System.Windows.Forms.Button();\n",
                    "            this.helloButton = new System.Windows.Forms.Button();\n            this.layoutTable = new System.Windows.Forms.TableLayoutPanel();\n", StringComparison.Ordinal)
                .Replace("            // \n            // LocalizedForm\n",
                    "            // \n            // layoutTable\n            // \n            resources.ApplyResources(this.layoutTable, \"layoutTable\");\n"
                    + "            this.layoutTable.ColumnCount = 1;\n            this.layoutTable.Name = \"layoutTable\";\n            this.layoutTable.RowCount = 2;\n"
                    + "            // \n            // LocalizedForm\n", StringComparison.Ordinal)
                .Replace("            this.Controls.Add(this.greetingLabel);\n",
                    "            this.Controls.Add(this.greetingLabel);\n            this.Controls.Add(this.layoutTable);\n", StringComparison.Ordinal)
                .Replace("        private System.Windows.Forms.Button helloButton;\n",
                    "        private System.Windows.Forms.Button helloButton;\n        private System.Windows.Forms.TableLayoutPanel layoutTable;\n", StringComparison.Ordinal));
            Assert.Contains("this.layoutTable.RowCount = 2;", two, StringComparison.Ordinal);

            JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = "layoutTable" })).GetProperty("items").EnumerateArray()];
            Assert.DoesNotContain(items, i => i.GetProperty("displayName").GetString() == "Remove Last Column");
            string remove = items.Single(i => i.GetProperty("displayName").GetString() == "Remove Last Row").GetProperty("id").GetString()!;
            await CallAsync(client, "action/invoke", new { documentId, componentId = "layoutTable", actionId = remove });

            Assert.Contains("this.layoutTable.RowCount = 1;", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("layoutTable.RowStyles", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("layoutTable.ColumnStyles", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(two, Text(documentId));
        }
    }

    /// <summary>
    ///  in a table of percent styles only (two 50 % columns), Add Column gives the three columns an equal share,
    ///  written as Visual Studio writes it (33.33333F) (golden file); Add Row on its single 50 % row keeps 50 for both.
    /// </summary>
    [Fact]
    public async Task AddColumn_InAPercentTable_SharesEqually()
    {
        (TestClient client, int documentId, _) = await OpenAsync("DialogButtonsForm");
        await using (client)
        {
            string before = Text(documentId);
            (string addColumn, string addRow) = await TableActionsAsync(client, documentId, "buttonsTable");
            await CallAsync(client, "action/invoke", new { documentId, componentId = "buttonsTable", actionId = addColumn });
            await CallAsync(client, "action/invoke", new { documentId, componentId = "buttonsTable", actionId = addRow });
            await AssertGoldenAsync("Table_AddColumnShared", documentId);

            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }
}
