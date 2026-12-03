// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  A table layout panel's rows and columns changed on the surface (steps 7 and 8,
///  D-221), with the built-in designer's input adorners. LayoutGridForm: tableLayoutPanel1 fills the form (400 x 250),
///  columns 90 and the rest (100 %), rows 30, the rest (100 %) and 35; nameLabel (0, 0), nameTextBox (1, 0),
///  notesLabel (0, 1), notesTextBox (1, 1), saveButton (1, 2). DialogButtonsForm: buttonsTable (162 x 29), two 50 %
///  columns, one row; okButton (0, 0), cancelButton (1, 0).
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class TableTrackTests : FormServerTests
{
    private int _errorId = 9500;

    /// <summary>Calls, and returns the notifications the call sent (all of them arrive before its answer).</summary>
    private async Task<List<JsonElement>> NotifiedAsync(TestClient client, string method, object parameters)
    {
        client.Notifications.Clear();
        await CallAsync(client, method, parameters);
        return [.. client.Notifications];
    }

    private async Task<(JsonElement Error, List<JsonElement> Notifications)> RefusedAsync(TestClient client, string method, object parameters)
    {
        client.Notifications.Clear();
        JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++_errorId, method, @params = parameters }));
        Assert.True(response.TryGetProperty("error", out JsonElement error), $"{method} was not refused: {response}");
        return (error, [.. client.Notifications]);
    }

    private static JsonElement Last(IEnumerable<JsonElement> notifications, string method) => Params(notifications.Last(n => n.GetProperty("method").GetString() == method));

    /// <summary>The adorners of the last <c>glyphs/update</c> among the notifications, by id (the member is absent when there are none).</summary>
    private static Dictionary<string, JsonElement> Adorners(IEnumerable<JsonElement> notifications)
        => Last(notifications, "glyphs/update").TryGetProperty("adorners", out JsonElement adorners) ? adorners.EnumerateArray().ToDictionary(a => a.GetProperty("id").GetString()!) : [];

    private Task<List<JsonElement>> SelectedAsync(TestClient client, int documentId, params string[] ids) => NotifiedAsync(client, "selection/set", new { documentId, componentIds = ids });

    private static (double X, double Y, double W, double H) Border(IEnumerable<JsonElement> notifications, string id)
        => Rect(Last(notifications, "glyphs/update").GetProperty("glyphs").EnumerateArray().First(g => g.GetProperty("id").GetString() == id + ":border"));

    private static (string Axis, double Min, double Max) Drag(JsonElement adorner)
        => (adorner.GetProperty("drag").GetProperty("axis").GetString()!, adorner.GetProperty("drag").GetProperty("min").GetDouble(), adorner.GetProperty("drag").GetProperty("max").GetDouble());

    /// <summary>The form's designer file replaced by <paramref name="change"/> of its text (as an IDE sends it, document/reload).</summary>
    private async Task<string> ReloadAsync(TestClient client, int documentId, string form, Func<string, string> change)
    {
        string text = change(Text(documentId));
        await CallAsync(client, "document/reload", new { documentId, path = Path.Combine(_sample.Directory, form + ".Designer.cs"), text });
        Assert.Equal(text, Text(documentId));
        return text;
    }

    /// <summary>The styles of a table's rows or columns as the file has them: <c>Absolute 90</c>, <c>Percent 33.33333</c>, <c>AutoSize</c>.</summary>
    private string[] Styles(int documentId, string table, string member)
        => [.. Text(documentId).Split('\n').Where(l => l.Contains($"this.{table}.{member}.Add(", StringComparison.Ordinal)).Select(l =>
        {
            Match m = Regex.Match(l, @"Style\((?:System\.Windows\.Forms\.SizeType\.(\w+)(?:, ([\d.]+)F)?)?\)");
            return !m.Success ? l.Trim() : !m.Groups[1].Success || m.Groups[1].Value == "AutoSize" ? "AutoSize" : $"{m.Groups[1].Value} {m.Groups[2].Value}";
        })];

    private const string GridRows = "this.tableLayoutPanel1.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));";

    private const string ButtonsColumns =
        "            this.buttonsTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));\n"
        + "            this.buttonsTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));\n";

    private static string ColumnStyle(string arguments) => $"            this.buttonsTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle({arguments}));\n";

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    ///  The lines between a table's tracks are drag adorners, offered while the table or a control in it is selected:
    ///  where the tracks meet, along their axis, limited so both neighbours keep 8.
    /// </summary>
    [Fact]
    public async Task TheGridLines_AreOffered_WhileTheTableOrAChildIsSelected()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            Assert.DoesNotContain(Adorners(await SelectedAsync(client, documentId, root)).Keys, k => k.Contains("-line:", StringComparison.Ordinal));
            (double x, double y, _, _) = Border(await SelectedAsync(client, documentId, "tableLayoutPanel1"), "tableLayoutPanel1");

            foreach (string selected in (string[])["tableLayoutPanel1", "notesTextBox"])
            {
                Dictionary<string, JsonElement> adorners = Adorners(await SelectedAsync(client, documentId, selected));
                Assert.Equal(["tableLayoutPanel1:column-line:0", "tableLayoutPanel1:row-line:0", "tableLayoutPanel1:row-line:1"],
                    adorners.Keys.Where(k => k.Contains("-line:", StringComparison.Ordinal)).Order(StringComparer.Ordinal));

                JsonElement column = adorners["tableLayoutPanel1:column-line:0"];
                Assert.Equal(("tableLayoutPanel1", "drag", "line", "sizeHorizontal"),
                    (column.GetProperty("componentId").GetString(), column.GetProperty("kind").GetString(), column.GetProperty("look").GetString(), column.GetProperty("cursor").GetString()));
                Assert.Equal((x + 90, y, 1, 250), Rect(column));
                Assert.Equal(("horizontal", -82, 302), Drag(column));
                Assert.Equal("Drag to resize the columns", column.GetProperty("toolTip").GetString());

                JsonElement row = adorners["tableLayoutPanel1:row-line:0"];
                Assert.Equal("sizeVertical", row.GetProperty("cursor").GetString());
                Assert.Equal((x, y + 30, 400, 1), Rect(row));
                Assert.Equal(("vertical", -22, 177), Drag(row));
                Assert.Equal((x, y + 215, 400, 1), Rect(adorners["tableLayoutPanel1:row-line:1"]));
                Assert.Equal(("vertical", -177, 27), Drag(adorners["tableLayoutPanel1:row-line:1"]));
            }
        }
    }

    /// <summary>
    ///  An absolute column beside a percent one: only the absolute one changes (90 to 120), and the percent one takes
    ///  what is left (golden file, with the layout the change causes); one undo. A drop beyond the limit stops there.
    /// </summary>
    [Fact]
    public async Task ALineBetweenAnAbsoluteAndAPercentTrack_ChangesTheAbsoluteOne()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            List<JsonElement> selected = await SelectedAsync(client, documentId, "tableLayoutPanel1");
            (double x, double y, _, _) = Border(selected, "tableLayoutPanel1");

            List<JsonElement> notified = await NotifiedAsync(client, "adorner/drag", new { documentId, adornerId = "tableLayoutPanel1:column-line:0", delta = new { x = 30, y = 0 } });
            await AssertGoldenAsync("Table_ResizeMixed", documentId);
            Assert.Equal(["Absolute 120", "Percent 100"], Styles(documentId, "tableLayoutPanel1", "ColumnStyles"));
            Assert.Single(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");

            // The adorners are sent again: the line is where it was dropped.
            Assert.Equal((x + 120, y, 1, 250), Rect(Adorners(notified)["tableLayoutPanel1:column-line:0"]));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // The percent row above the absolute last row: the last row changes (35 to 55), the line going up.
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            notified = await NotifiedAsync(client, "adorner/drag", new { documentId, adornerId = "tableLayoutPanel1:row-line:1", delta = new { x = 0, y = -20 } });
            Assert.Equal(["Absolute 30", "Percent 100", "Absolute 55"], Styles(documentId, "tableLayoutPanel1", "RowStyles"));
            Assert.Equal((x, y + 195, 400, 1), Rect(Adorners(notified)["tableLayoutPanel1:row-line:1"]));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // Beyond the limit (302: the second column keeps 8).
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            await CallAsync(client, "adorner/drag", new { documentId, adornerId = "tableLayoutPanel1:column-line:0", delta = new { x = 1000, y = 0 } });
            Assert.Equal(["Absolute 392", "Percent 100"], Styles(documentId, "tableLayoutPanel1", "ColumnStyles"));
        }
    }

    /// <summary>Two absolute rows (30 and 185): one grows and the other shrinks by the distance dragged (golden file); one undo.</summary>
    [Fact]
    public async Task ALineBetweenTwoAbsoluteTracks_MovesTheSizeFromOneToTheOther()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string absolute = await ReloadAsync(client, documentId, "LayoutGridForm", t => t.Replace(GridRows, GridRows.Replace("Percent, 100F", "Absolute, 185F", StringComparison.Ordinal), StringComparison.Ordinal));
            Assert.Equal(["Absolute 30", "Absolute 185", "Absolute 35"], Styles(documentId, "tableLayoutPanel1", "RowStyles"));

            await SelectedAsync(client, documentId, "notesLabel");
            await CallAsync(client, "adorner/drag", new { documentId, adornerId = "tableLayoutPanel1:row-line:0", delta = new { x = 0, y = 20 } });
            await AssertGoldenAsync("Table_ResizeAbsolute", documentId);
            Assert.Equal(["Absolute 50", "Absolute 165", "Absolute 35"], Styles(documentId, "tableLayoutPanel1", "RowStyles"));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(absolute, Text(documentId));
        }
    }

    /// <summary>
    ///  Two percent columns (50 and 50 of 162): they split their combined share by their new sizes (54 and 108: a third
    ///  and two thirds, written to seven digits), and the sum of the shares stays (golden file); one undo.
    /// </summary>
    [Fact]
    public async Task ALineBetweenTwoPercentTracks_SplitsTheirShare()
    {
        (TestClient client, int documentId, _) = await OpenAsync("DialogButtonsForm");
        await using (client)
        {
            string original = Text(documentId);
            Dictionary<string, JsonElement> adorners = Adorners(await SelectedAsync(client, documentId, "okButton"));
            Assert.Equal(("horizontal", -73, 73), Drag(adorners["buttonsTable:column-line:0"]));

            // One row: no line between rows.
            Assert.DoesNotContain(adorners.Keys, k => k.Contains("row-line", StringComparison.Ordinal));

            await CallAsync(client, "adorner/drag", new { documentId, adornerId = "buttonsTable:column-line:0", delta = new { x = -27, y = 0 } });
            await AssertGoldenAsync("Table_ResizePercent", documentId);
            string[] shares = Styles(documentId, "buttonsTable", "ColumnStyles");
            Assert.Equal(["Percent 33.33333", "Percent 66.66667"], shares);
            Assert.Equal(100F, shares.Sum(s => float.Parse(s.Split(' ')[1], CultureInfo.InvariantCulture)), 4);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // Unequal shares beside a third column that keeps its own: the 20 and 40 of (20, 40, 40) are split again.
            await ReloadAsync(client, documentId, "DialogButtonsForm", t => t
                .Replace(ButtonsColumns, ColumnStyle("System.Windows.Forms.SizeType.Percent, 20F") + ColumnStyle("System.Windows.Forms.SizeType.Percent, 40F") + ColumnStyle("System.Windows.Forms.SizeType.Percent, 40F"), StringComparison.Ordinal)
                .Replace("this.buttonsTable.ColumnCount = 2;", "this.buttonsTable.ColumnCount = 3;", StringComparison.Ordinal));
            (_, double min, double max) = Drag(Adorners(await SelectedAsync(client, documentId, "buttonsTable"))["buttonsTable:column-line:0"]);
            double first = 8 - min, second = max + 8;
            await CallAsync(client, "adorner/drag", new { documentId, adornerId = "buttonsTable:column-line:0", delta = new { x = 10, y = 0 } });
            shares = Styles(documentId, "buttonsTable", "ColumnStyles");
            Assert.Equal("Percent 40", shares[2]);
            float[] split = [.. shares.Take(2).Select(s => float.Parse(s.Split(' ')[1], CultureInfo.InvariantCulture))];
            Assert.Equal(60F, split.Sum(), 4);
            Assert.Equal(60 * (first + 10) / (first + second), split[0], 3);
        }
    }

    /// <summary>
    ///  Auto-size tracks: a dragged one becomes absolute at its new size, whatever its neighbour is (an absolute
    ///  neighbour takes its new size too, a percent one keeps its share). Tracks without a style get an auto-size one
    ///  first. The line is where it was dropped each time.
    /// </summary>
    [Fact]
    public async Task ADraggedAutoSizeTrack_BecomesAbsolute()
    {
        (TestClient client, int documentId, _) = await OpenAsync("DialogButtonsForm");
        await using (client)
        {
            string original = Text(documentId);

            // Drags the line; it must be where it was dropped afterwards. Returns the two tracks' sizes before.
            async Task<(double First, double Second)> DragAsync(string columns, int delta)
            {
                await ReloadAsync(client, documentId, "DialogButtonsForm", _ => original.Replace(ButtonsColumns, columns, StringComparison.Ordinal));
                JsonElement line = Adorners(await SelectedAsync(client, documentId, "buttonsTable"))["buttonsTable:column-line:0"];
                (_, double min, double max) = Drag(line);
                List<JsonElement> notified = await NotifiedAsync(client, "adorner/drag", new { documentId, adornerId = "buttonsTable:column-line:0", delta = new { x = delta, y = 0 } });
                Assert.Equal(Rect(line).X + delta, Rect(Adorners(notified)["buttonsTable:column-line:0"]).X);
                return (8 - min, max + 8);
            }

            // No styles at all: both tracks size to their contents; both become absolute where the line was dropped.
            (double first, double second) = await DragAsync("", 10);
            Assert.Equal([$"Absolute {Number(first + 10)}", $"Absolute {Number(second - 10)}"], Styles(documentId, "buttonsTable", "ColumnStyles"));
            await CallAsync(client, "undo", new { documentId });
            Assert.Empty(Styles(documentId, "buttonsTable", "ColumnStyles"));

            // Auto-size beside percent: the auto-size one becomes absolute, the percent one keeps its share.
            (first, _) = await DragAsync(ColumnStyle("") + ColumnStyle("System.Windows.Forms.SizeType.Percent, 100F"), -10);
            Assert.Equal([$"Absolute {Number(first - 10)}", "Percent 100"], Styles(documentId, "buttonsTable", "ColumnStyles"));

            // Auto-size before absolute: both take their new sizes (the auto-size one would not let the line move).
            (first, second) = await DragAsync(ColumnStyle("") + ColumnStyle("System.Windows.Forms.SizeType.Absolute, 81F"), 10);
            Assert.Equal([$"Absolute {Number(first + 10)}", $"Absolute {Number(second - 10)}"], Styles(documentId, "buttonsTable", "ColumnStyles"));

            // Absolute before auto-size: the same.
            (first, second) = await DragAsync(ColumnStyle("System.Windows.Forms.SizeType.Absolute, 81F") + ColumnStyle(""), -10);
            Assert.Equal([$"Absolute {Number(first - 10)}", $"Absolute {Number(second + 10)}"], Styles(documentId, "buttonsTable", "ColumnStyles"));
        }
    }

    /// <summary>
    ///  a Localizable form's table keeps its styles in the .resx (resources.ApplyResources, no Add
    ///  statements). Dragging a line there is refused with a message, nothing is written, and the design is as it was.
    /// </summary>
    [Fact]
    public async Task ALineDrag_InALocalizableFormsTable_IsRefused()
    {
        // The table's settings are in the form's .resx, as Visual Studio keeps them for a Localizable form.
        string resx = Path.Combine(_sample.Directory, "LocalizedForm.resx");
        await File.WriteAllTextAsync(resx, (await File.ReadAllTextAsync(resx)).Replace("</root>",
            "  <data name=\"layoutTable.LayoutSettings\" type=\"System.Windows.Forms.TableLayoutSettings, System.Windows.Forms\">\n"
            + "    <value>&lt;?xml version=\"1.0\" encoding=\"utf-16\"?&gt;&lt;TableLayoutSettings&gt;&lt;Controls&gt;&lt;Control Name=\"greetingLabel\" Row=\"0\" RowSpan=\"1\" Column=\"0\" ColumnSpan=\"1\" /&gt;"
            + "&lt;Control Name=\"helloButton\" Row=\"0\" RowSpan=\"1\" Column=\"1\" ColumnSpan=\"1\" /&gt;&lt;/Controls&gt;&lt;Columns Styles=\"AutoSize,0,AutoSize,0\" /&gt;&lt;Rows Styles=\"AutoSize,0\" /&gt;&lt;/TableLayoutSettings&gt;</value>\n"
            + "  </data>\n</root>", StringComparison.Ordinal));
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            string localized = await ReloadAsync(client, documentId, "LocalizedForm", t => t
                .Replace("            this.helloButton = new System.Windows.Forms.Button();\n",
                    "            this.helloButton = new System.Windows.Forms.Button();\n            this.layoutTable = new System.Windows.Forms.TableLayoutPanel();\n", StringComparison.Ordinal)
                .Replace("            // \n            // LocalizedForm\n",
                    "            // \n            // layoutTable\n            // \n            resources.ApplyResources(this.layoutTable, \"layoutTable\");\n"
                    + "            this.layoutTable.ColumnCount = 2;\n            this.layoutTable.Controls.Add(this.greetingLabel, 0, 0);\n            this.layoutTable.Controls.Add(this.helloButton, 1, 0);\n"
                    + "            this.layoutTable.Name = \"layoutTable\";\n            this.layoutTable.RowCount = 1;\n"
                    + "            // \n            // LocalizedForm\n", StringComparison.Ordinal)
                .Replace("            this.Controls.Add(this.greetingLabel);\n", "            this.Controls.Add(this.layoutTable);\n", StringComparison.Ordinal)
                .Replace("            this.Controls.Add(this.helloButton);\n", "", StringComparison.Ordinal)
                .Replace("        private System.Windows.Forms.Button helloButton;\n",
                    "        private System.Windows.Forms.Button helloButton;\n        private System.Windows.Forms.TableLayoutPanel layoutTable;\n", StringComparison.Ordinal));
            Assert.Contains("this.layoutTable.Controls.Add(this.helloButton, 1, 0);", localized, StringComparison.Ordinal);
            Assert.DoesNotContain("this.Controls.Add(this.helloButton);", localized, StringComparison.Ordinal);
            Assert.Contains("this.Controls.Add(this.layoutTable);", localized, StringComparison.Ordinal);

            JsonElement line = Adorners(await SelectedAsync(client, documentId, "layoutTable"))["layoutTable:column-line:0"];
            (_, double min, _) = Drag(line);
            Assert.True(min <= -4, $"The first column is too narrow to drag: {line}");

            (JsonElement error, List<JsonElement> notified) = await RefusedAsync(client, "adorner/drag", new { documentId, adornerId = "layoutTable:column-line:0", delta = new { x = -4, y = 0 } });
            Assert.Equal(-32602, error.GetProperty("code").GetInt32());
            Assert.Equal("layoutTable keeps its rows, columns and cells in the form's .resx (layoutTable.LayoutSettings; the form is Localizable): they cannot be changed on the design surface yet. Nothing was changed.",
                error.GetProperty("message").GetString());
            Assert.Equal(localized, Text(documentId));
            Assert.DoesNotContain(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");

            // The live design was loaded again from the unchanged source: the line is where it was, and nothing can be undone.
            Assert.Equal(Rect(line), Rect(Adorners(await SelectedAsync(client, documentId, "layoutTable"))["layoutTable:column-line:0"]));
            JsonElement states = await CallAsync(client, "command/status", new { documentId });
            Assert.False(states.GetProperty("states").EnumerateArray().First(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean());

            // The menu's items change the styles too: refused the same way.
            foreach (string item in (string[])["Insert Column Before", "Delete Column", "Absolute"])
            {
                JsonElement top = Assert.Single((await CallAsync(client, "adorner/menu", new { documentId, adornerId = "layoutTable:column:0" })).GetProperty("items").EnumerateArray());
                string itemId = top.GetProperty("items").EnumerateArray().First(i => i.GetProperty("label").GetString()!.StartsWith(item, StringComparison.Ordinal)).GetProperty("id").GetString()!;
                (error, _) = await RefusedAsync(client, "adorner/menuInvoke", new { documentId, adornerId = "layoutTable:column:0", itemId });
                Assert.Contains(".resx", error.GetProperty("message").GetString(), StringComparison.Ordinal);
                Assert.Equal(localized, Text(documentId));
                await SelectedAsync(client, documentId, "layoutTable");
            }
        }
    }

    /// <summary>The items of a track's menu (the sub-menu of the zone's one item, named after the track), without the separator.</summary>
    private async Task<(string Name, JsonElement[] Items)> TrackMenuAsync(TestClient client, int documentId, string adornerId)
    {
        JsonElement top = Assert.Single((await CallAsync(client, "adorner/menu", new { documentId, adornerId })).GetProperty("items").EnumerateArray());
        return (top.GetProperty("label").GetString()!, [.. top.GetProperty("items").EnumerateArray().Where(i => !i.GetProperty("separator").GetBoolean())]);
    }

    /// <summary>Runs the item of a track's menu whose text starts with <paramref name="label"/>; returns the notifications.</summary>
    private async Task<List<JsonElement>> InvokeAsync(TestClient client, int documentId, string adornerId, string label)
    {
        (_, JsonElement[] items) = await TrackMenuAsync(client, documentId, adornerId);
        string itemId = items.Single(i => i.GetProperty("label").GetString()!.StartsWith(label, StringComparison.Ordinal)).GetProperty("id").GetString()!;
        return await NotifiedAsync(client, "adorner/menuInvoke", new { documentId, adornerId, itemId });
    }

    private string[] Cells(int documentId, string table)
        => [.. Text(documentId).Split('\n').Where(l => l.Contains($"this.{table}.Controls.Add(", StringComparison.Ordinal)).Select(l => Regex.Match(l, @"Add\(this\.(.*)\);").Groups[1].Value)];

    /// <summary>
    ///  A zone per column along the table's top edge and per row along its left edge, offered with the lines: a click
    ///  adorner with the track's menu: insert before and after, delete (saying how many controls go), the size type,
    ///  and the dialog of the rows and columns (step 11; TableStylesDialogTests).
    /// </summary>
    [Fact]
    public async Task TheTrackZones_AreOffered_WithTheirMenu()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            List<JsonElement> notified = await SelectedAsync(client, documentId, "tableLayoutPanel1");
            (double x, double y, _, _) = Border(notified, "tableLayoutPanel1");
            Dictionary<string, JsonElement> adorners = Adorners(notified);
            Assert.Equal(["tableLayoutPanel1:column:0", "tableLayoutPanel1:column:1", "tableLayoutPanel1:row:0", "tableLayoutPanel1:row:1", "tableLayoutPanel1:row:2"],
                adorners.Keys.Where(k => !k.Contains("-line:", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
            JsonElement column = adorners["tableLayoutPanel1:column:1"];
            Assert.Equal(("tableLayoutPanel1", "click", "box", "pointer", true),
                (column.GetProperty("componentId").GetString(), column.GetProperty("kind").GetString(), column.GetProperty("look").GetString(), column.GetProperty("cursor").GetString(), column.GetProperty("hasMenu").GetBoolean()));
            Assert.Equal((x + 90, y, 310, 3), Rect(column));
            Assert.Equal((x, y, 90, 3), Rect(adorners["tableLayoutPanel1:column:0"]));
            // The corner is the first column's: the first row's zone begins under it.
            Assert.Equal((x, y + 3, 3, 27), Rect(adorners["tableLayoutPanel1:row:0"]));
            Assert.Equal((x, y + 30, 3, 185), Rect(adorners["tableLayoutPanel1:row:1"]));
            Assert.Equal((x, y + 215, 3, 35), Rect(adorners["tableLayoutPanel1:row:2"]));

            // The second column holds three controls and is a percent column.
            (string name, JsonElement[] items) = await TrackMenuAsync(client, documentId, "tableLayoutPanel1:column:1");
            Assert.Equal("Column 2", name);
            Assert.Equal(["Insert Column Before", "Insert Column After", "Delete Column and 3 Controls", "Absolute", "Percent", "AutoSize", "Edit Rows and Columns..."], items.Select(i => i.GetProperty("label").GetString()));
            Assert.Equal([false, false, false, false, true, false, false], items.Select(i => i.GetProperty("checked").GetBoolean()));
            Assert.All(items, i => Assert.True(i.GetProperty("enabled").GetBoolean()));

            // The last row holds one control and is absolute.
            (name, items) = await TrackMenuAsync(client, documentId, "tableLayoutPanel1:row:2");
            Assert.Equal("Row 3", name);
            Assert.Equal(["Insert Row Before", "Insert Row After", "Delete Row and 1 Control", "Absolute", "Percent", "AutoSize", "Edit Rows and Columns..."], items.Select(i => i.GetProperty("label").GetString()));
            Assert.True(items[3].GetProperty("checked").GetBoolean());

            // A click on a zone selects the table and writes nothing.
            string before = Text(documentId);
            await SelectedAsync(client, documentId, "saveButton");
            notified = await NotifiedAsync(client, "adorner/click", new { documentId, adornerId = "tableLayoutPanel1:row:1" });
            Assert.Equal(["tableLayoutPanel1"], Last(notified, "selection/changed").GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()));
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>
    ///  Insert Column Before the second column (golden file): the count goes to three, the new column gets a percent
    ///  style by D-136 (the percent styles' average, 100) at its place, and the controls of the second column move to
    ///  the third. One undo. Insert Column After the last adds one at the end and moves nothing.
    /// </summary>
    [Fact]
    public async Task InsertColumn_MovesTheControlsAfterIt()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            List<JsonElement> notified = await InvokeAsync(client, documentId, "tableLayoutPanel1:column:1", "Insert Column Before");
            await AssertGoldenAsync("Table_InsertColumn", documentId);
            Assert.Single(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");
            Assert.Contains("this.tableLayoutPanel1.ColumnCount = 3;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(["Absolute 90", "Percent 100", "Percent 100"], Styles(documentId, "tableLayoutPanel1", "ColumnStyles"));
            Assert.Equal(["nameLabel, 0, 0", "nameTextBox, 2, 0", "notesLabel, 0, 1", "notesTextBox, 2, 1", "saveButton, 2, 2"], Cells(documentId, "tableLayoutPanel1"));
            Assert.Contains("tableLayoutPanel1:column:2", Adorners(notified).Keys);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            await InvokeAsync(client, documentId, "tableLayoutPanel1:column:1", "Insert Column After");
            Assert.Contains("this.tableLayoutPanel1.ColumnCount = 3;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(["nameLabel, 0, 0", "nameTextBox, 1, 0", "notesLabel, 0, 1", "notesTextBox, 1, 1", "saveButton, 1, 2"], Cells(documentId, "tableLayoutPanel1"));

            // Before the first: every control moves, and the absolute style is the second one now.
            await InvokeAsync(client, documentId, "tableLayoutPanel1:column:0", "Insert Column Before");
            Assert.Equal(["Percent 100", "Absolute 90", "Percent 100", "Percent 100"], Styles(documentId, "tableLayoutPanel1", "ColumnStyles"));
            Assert.Equal(["nameLabel, 1, 0", "nameTextBox, 2, 0", "notesLabel, 1, 1", "notesTextBox, 2, 1", "saveButton, 2, 2"], Cells(documentId, "tableLayoutPanel1"));
        }
    }

    /// <summary>
    ///  Insert Row Before the first row (golden file): every control moves down one row, the new row's style comes
    ///  first. Insert Row After the middle row moves only the last row's control. One undo each.
    /// </summary>
    [Fact]
    public async Task InsertRow_MovesTheControlsAfterIt()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "nameLabel");
            await InvokeAsync(client, documentId, "tableLayoutPanel1:row:0", "Insert Row Before");
            await AssertGoldenAsync("Table_InsertRow", documentId);
            Assert.Contains("this.tableLayoutPanel1.RowCount = 4;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(["Percent 100", "Absolute 30", "Percent 100", "Absolute 35"], Styles(documentId, "tableLayoutPanel1", "RowStyles"));
            Assert.Equal(["nameLabel, 0, 1", "nameTextBox, 1, 1", "notesLabel, 0, 2", "notesTextBox, 1, 2", "saveButton, 1, 3"], Cells(documentId, "tableLayoutPanel1"));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            await InvokeAsync(client, documentId, "tableLayoutPanel1:row:1", "Insert Row After");
            Assert.Equal(["Absolute 30", "Percent 100", "Percent 100", "Absolute 35"], Styles(documentId, "tableLayoutPanel1", "RowStyles"));
            Assert.Equal(["nameLabel, 0, 0", "nameTextBox, 1, 0", "notesLabel, 0, 1", "notesTextBox, 1, 1", "saveButton, 1, 3"], Cells(documentId, "tableLayoutPanel1"));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  Delete Column on the first column deletes the two labels in it with the column and its style, and the
    ///  controls of the second column move to the first (golden file); the one undo brings all of it back.
    /// </summary>
    [Fact]
    public async Task DeleteColumn_DeletesItsControls_InOneUndoStep()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            (_, JsonElement[] items) = await TrackMenuAsync(client, documentId, "tableLayoutPanel1:column:0");
            Assert.Equal("Delete Column and 2 Controls", items[2].GetProperty("label").GetString());

            List<JsonElement> notified = await InvokeAsync(client, documentId, "tableLayoutPanel1:column:0", "Delete Column");
            await AssertGoldenAsync("Table_DeleteColumnWithControls", documentId);
            string deleted = Text(documentId);
            Assert.Single(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");
            Assert.DoesNotContain("nameLabel", deleted, StringComparison.Ordinal);
            Assert.DoesNotContain("notesLabel", deleted, StringComparison.Ordinal);
            Assert.Contains("this.tableLayoutPanel1.ColumnCount = 1;", deleted, StringComparison.Ordinal);
            Assert.Equal(["Percent 100"], Styles(documentId, "tableLayoutPanel1", "ColumnStyles"));
            Assert.Equal(["nameTextBox, 0, 0", "notesTextBox, 0, 1", "saveButton, 0, 2"], Cells(documentId, "tableLayoutPanel1"));

            // The last column is not deleted.
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            (_, items) = await TrackMenuAsync(client, documentId, "tableLayoutPanel1:column:0");
            Assert.False(items[2].GetProperty("enabled").GetBoolean());

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            JsonElement states = await CallAsync(client, "command/status", new { documentId });
            Assert.False(states.GetProperty("states").EnumerateArray().First(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean());

            // An empty row: nothing goes with it, and the rows after it move up.
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            await InvokeAsync(client, documentId, "tableLayoutPanel1:row:1", "Insert Row After");
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            (_, items) = await TrackMenuAsync(client, documentId, "tableLayoutPanel1:row:2");
            Assert.Equal("Delete Row", items[2].GetProperty("label").GetString());
            await InvokeAsync(client, documentId, "tableLayoutPanel1:row:2", "Delete Row");
            Assert.Contains("this.tableLayoutPanel1.RowCount = 3;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(["Absolute 30", "Percent 100", "Absolute 35"], Styles(documentId, "tableLayoutPanel1", "RowStyles"));
            Assert.Equal(["nameLabel, 0, 0", "nameTextBox, 1, 0", "notesLabel, 0, 1", "notesTextBox, 1, 1", "saveButton, 1, 2"], Cells(documentId, "tableLayoutPanel1"));
        }
    }

    /// <summary>
    ///  A control that spans: saveButton at (0, 2) across both columns. Deleting the second column takes one from its
    ///  span (it stays, and is not counted among the controls that go); inserting a column inside its span adds one.
    /// </summary>
    [Fact]
    public async Task ASpanningControl_KeepsItsPlace_AndItsSpanFollows()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string spanning = await ReloadAsync(client, documentId, "LayoutGridForm", t => t
                .Replace("this.tableLayoutPanel1.Controls.Add(this.saveButton, 1, 2);", "this.tableLayoutPanel1.Controls.Add(this.saveButton, 0, 2);", StringComparison.Ordinal)
                .Replace("this.tableLayoutPanel1.SetColumnSpan(this.saveButton, 1);", "this.tableLayoutPanel1.SetColumnSpan(this.saveButton, 2);", StringComparison.Ordinal));

            // The line between the columns is offered beside the first two rows only, not over the button.
            List<JsonElement> selected = await SelectedAsync(client, documentId, "tableLayoutPanel1");
            (double x, double y, _, _) = Border(selected, "tableLayoutPanel1");
            Assert.Equal((x + 90, y, 1, 215), Rect(Adorners(selected)["tableLayoutPanel1:column-line:0"]));
            (_, JsonElement[] items) = await TrackMenuAsync(client, documentId, "tableLayoutPanel1:column:1");
            Assert.Equal("Delete Column and 2 Controls", items[2].GetProperty("label").GetString());
            await InvokeAsync(client, documentId, "tableLayoutPanel1:column:1", "Delete Column");
            string deleted = Text(documentId);
            Assert.Equal(["nameLabel, 0, 0", "notesLabel, 0, 1", "saveButton, 0, 2"], Cells(documentId, "tableLayoutPanel1"));
            Assert.DoesNotContain("SetColumnSpan", deleted, StringComparison.Ordinal);
            Assert.Contains("this.saveButton.Text = \"Save\";", deleted, StringComparison.Ordinal);
            Assert.DoesNotContain("nameTextBox", deleted, StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(spanning, Text(documentId));

            // Deleting the column the span begins in: the button stays in the first column, with a span of one.
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            await InvokeAsync(client, documentId, "tableLayoutPanel1:column:0", "Delete Column");
            Assert.Equal(["nameTextBox, 0, 0", "notesTextBox, 0, 1", "saveButton, 0, 2"], Cells(documentId, "tableLayoutPanel1"));
            Assert.DoesNotContain("SetColumnSpan", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(spanning, Text(documentId));

            // A column inserted inside the span: the button spans three.
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            await InvokeAsync(client, documentId, "tableLayoutPanel1:column:1", "Insert Column Before");
            Assert.Contains("this.tableLayoutPanel1.SetColumnSpan(this.saveButton, 3);", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(["nameLabel, 0, 0", "nameTextBox, 2, 0", "notesLabel, 0, 1", "notesTextBox, 2, 1", "saveButton, 0, 2"], Cells(documentId, "tableLayoutPanel1"));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(spanning, Text(documentId));
        }
    }

    /// <summary>
    ///  Percent shares: in a table of percent columns only, an inserted column gives all an equal share and a
    ///  deleted one too (D-144's rule), whatever the place.
    /// </summary>
    [Fact]
    public async Task InsertAndDelete_InAPercentTable_ShareEqually()
    {
        (TestClient client, int documentId, _) = await OpenAsync("DialogButtonsForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "buttonsTable");
            await InvokeAsync(client, documentId, "buttonsTable:column:1", "Insert Column Before");
            Assert.Equal(["Percent 33.33333", "Percent 33.33333", "Percent 33.33333"], Styles(documentId, "buttonsTable", "ColumnStyles"));
            Assert.Equal(["okButton, 0, 0", "cancelButton, 2, 0"], Cells(documentId, "buttonsTable"));

            await SelectedAsync(client, documentId, "buttonsTable");
            (_, JsonElement[] items) = await TrackMenuAsync(client, documentId, "buttonsTable:column:1");
            Assert.Equal("Delete Column", items[2].GetProperty("label").GetString());
            await InvokeAsync(client, documentId, "buttonsTable:column:1", "Delete Column");
            Assert.Equal(["Percent 50", "Percent 50"], Styles(documentId, "buttonsTable", "ColumnStyles"));
            Assert.Equal(["okButton, 0, 0", "cancelButton, 1, 0"], Cells(documentId, "buttonsTable"));
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  Delete follows the rule of Remove Last (<c>TableTracks.ShareAfterRemoval</c>). A column deleted from a
    ///  table that keeps an absolute column beside its percent ones leaves those sharing 100 in proportion (20 and 40
    ///  of 60: a third and two thirds); so does the absolute column itself deleted from between percent ones that do
    ///  not add up to 100 (those that do are not touched). Styles beyond the count are left alone, and tracks
    ///  without a style get an auto-size one first. One undo and redo each.
    /// </summary>
    [Fact]
    public async Task Delete_InAMixedTable_LeavesThePercentStylesAddingUpTo100()
    {
        (TestClient client, int documentId, _) = await OpenAsync("DialogButtonsForm");
        await using (client)
        {
            string original = Text(documentId);

            // <count> columns with the styles given ("Percent 20", "Absolute 30"); the column at <index> is deleted.
            async Task<string[]> DeleteAsync(int count, int index, params string[] styles)
            {
                string before = await ReloadAsync(client, documentId, "DialogButtonsForm", _ => original
                    .Replace(ButtonsColumns, string.Concat(styles.Select(s => ColumnStyle("System.Windows.Forms.SizeType." + s.Replace(" ", ", ", StringComparison.Ordinal) + "F"))), StringComparison.Ordinal)
                    .Replace("this.buttonsTable.ColumnCount = 2;", $"this.buttonsTable.ColumnCount = {count};", StringComparison.Ordinal));
                Assert.Equal(styles, Styles(documentId, "buttonsTable", "ColumnStyles"));
                await SelectedAsync(client, documentId, "buttonsTable");
                await InvokeAsync(client, documentId, $"buttonsTable:column:{index}", "Delete Column");
                string after = Text(documentId);
                Assert.Contains($"this.buttonsTable.ColumnCount = {count - 1};", after, StringComparison.Ordinal);
                await CallAsync(client, "undo", new { documentId });
                Assert.Equal(before, Text(documentId));
                await CallAsync(client, "redo", new { documentId });
                Assert.Equal(after, Text(documentId));
                return Styles(documentId, "buttonsTable", "ColumnStyles");
            }

            // A percent column, an absolute one staying.
            Assert.Equal(["Percent 33.33333", "Percent 66.66667", "Absolute 30"], await DeleteAsync(4, 2, "Percent 20", "Percent 40", "Percent 40", "Absolute 30"));

            // The absolute column itself, the percent ones left alone adding up to 150 (as Add Column leaves them,
            // D-136), and adding up to 100.
            Assert.Equal(["Percent 33.33333", "Percent 33.33333", "Percent 33.33333"], await DeleteAsync(4, 2, "Percent 50", "Percent 50", "Absolute 40", "Percent 50"));
            Assert.Equal(["Percent 10", "Percent 20", "Percent 70"], await DeleteAsync(4, 3, "Percent 10", "Percent 20", "Percent 70", "Absolute 30"));

            // A style beyond the count (three columns, four styles) is not touched.
            Assert.Equal(["Percent 100", "Absolute 30", "Percent 40"], await DeleteAsync(3, 1, "Percent 20", "Percent 40", "Absolute 30", "Percent 40"));

            // Fewer styles than tracks (four columns, three styles): the fourth gets its auto-size style.
            Assert.Equal(["Percent 100", "Absolute 30", "AutoSize"], await DeleteAsync(4, 2, "Percent 20", "Absolute 30", "Percent 40"));
        }
    }

    /// <summary>D-385, the rows: of (20 %, 60 %, 35) the first row deleted leaves (100 %, 35); one undo and redo.</summary>
    [Fact]
    public async Task DeleteRow_InAMixedTable_LeavesThePercentStylesAddingUpTo100()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string mixed = await ReloadAsync(client, documentId, "LayoutGridForm", t => t
                .Replace("RowStyle(System.Windows.Forms.SizeType.Absolute, 30F)", "RowStyle(System.Windows.Forms.SizeType.Percent, 20F)", StringComparison.Ordinal)
                .Replace(GridRows, GridRows.Replace("Percent, 100F", "Percent, 60F", StringComparison.Ordinal), StringComparison.Ordinal));
            Assert.Equal(["Percent 20", "Percent 60", "Absolute 35"], Styles(documentId, "tableLayoutPanel1", "RowStyles"));
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            await InvokeAsync(client, documentId, "tableLayoutPanel1:row:0", "Delete Row");
            string after = Text(documentId);
            Assert.Equal(["Percent 100", "Absolute 35"], Styles(documentId, "tableLayoutPanel1", "RowStyles"));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(mixed, Text(documentId));
            await CallAsync(client, "redo", new { documentId });
            Assert.Equal(after, Text(documentId));
        }
    }

    /// <summary>
    ///  The size type items: absolute keeps the size the track has (310), percent among other percent tracks the share
    ///  that size is worth, auto-size has no size; the type a track has already writes nothing.
    /// </summary>
    [Fact]
    public async Task TheSizeTypeItems_ChangeTheStyle_KeepingTheSize()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            List<JsonElement> notified = await InvokeAsync(client, documentId, "tableLayoutPanel1:column:1", "Percent");
            Assert.DoesNotContain(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");
            Assert.Equal(original, Text(documentId));

            await InvokeAsync(client, documentId, "tableLayoutPanel1:column:1", "Absolute");
            Assert.Equal(["Absolute 90", "Absolute 310"], Styles(documentId, "tableLayoutPanel1", "ColumnStyles"));
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            (_, JsonElement[] items) = await TrackMenuAsync(client, documentId, "tableLayoutPanel1:column:1");
            Assert.Equal([true, false, false], items.Skip(3).Take(3).Select(i => i.GetProperty("checked").GetBoolean()));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // The only percent column: 100. Then the first column beside it: 90 of 310 design units at 100 %.
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            await InvokeAsync(client, documentId, "tableLayoutPanel1:column:0", "Percent");
            Assert.Equal(["Percent 29.03226", "Percent 100"], Styles(documentId, "tableLayoutPanel1", "ColumnStyles"));
            await CallAsync(client, "undo", new { documentId });

            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            await InvokeAsync(client, documentId, "tableLayoutPanel1:row:2", "AutoSize");
            Assert.Equal(["Absolute 30", "Percent 100", "AutoSize"], Styles(documentId, "tableLayoutPanel1", "RowStyles"));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    private const string GridColumns = "this.tableLayoutPanel1.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));";

    /// <summary>LayoutGridForm with a statement added among the table's properties.</summary>
    private Task<string> WithTablePropertyAsync(TestClient client, int documentId, string statement)
        => ReloadAsync(client, documentId, "LayoutGridForm", t => t.Replace("            this.tableLayoutPanel1.ColumnCount = 2;\n", $"            {statement}\n            this.tableLayoutPanel1.ColumnCount = 2;\n", StringComparison.Ordinal));

    /// <summary>
    ///  a percent track beside the dragged absolute one, with another percent track elsewhere (50 %,
    ///  60, 50 %): the absolute one takes its new size and the percent one the share that gives it its new size, so
    ///  the line is where it was dropped; the other percent track keeps its share.
    /// </summary>
    [Fact]
    public async Task APercentTrackBesideADraggedAbsoluteOne_IsRescaled_SoTheLineLands()
    {
        (TestClient client, int documentId, _) = await OpenAsync("DialogButtonsForm");
        await using (client)
        {
            await ReloadAsync(client, documentId, "DialogButtonsForm", t => t
                .Replace(ButtonsColumns, ColumnStyle("System.Windows.Forms.SizeType.Percent, 50F") + ColumnStyle("System.Windows.Forms.SizeType.Absolute, 60F") + ColumnStyle("System.Windows.Forms.SizeType.Percent, 50F"), StringComparison.Ordinal)
                .Replace("this.buttonsTable.ColumnCount = 2;", "this.buttonsTable.ColumnCount = 3;", StringComparison.Ordinal));
            Dictionary<string, JsonElement> before = Adorners(await SelectedAsync(client, documentId, "buttonsTable"));
            (double x, _, _, _) = Rect(before["buttonsTable:column-line:0"]);
            (double x2, _, _, _) = Rect(before["buttonsTable:column-line:1"]);

            List<JsonElement> notified = await NotifiedAsync(client, "adorner/drag", new { documentId, adornerId = "buttonsTable:column-line:0", delta = new { x = 10, y = 0 } });
            string[] styles = Styles(documentId, "buttonsTable", "ColumnStyles");
            Assert.Equal(("Absolute 50", "Percent 50"), (styles[1], styles[2]));
            Assert.StartsWith("Percent ", styles[0], StringComparison.Ordinal);
            Assert.NotEqual("Percent 50", styles[0]);

            // Both lines are where they were: the first moved by the distance, the second did not move.
            Dictionary<string, JsonElement> after = Adorners(notified);
            Assert.Equal(x + 10, Rect(after["buttonsTable:column-line:0"]).X, 1.0);
            Assert.Equal(x2, Rect(after["buttonsTable:column-line:1"]).X, 1.0);
        }
    }

    /// <summary>
    ///  the tracks' sizes count the cell border before each (CellBorderStyle), a style's size does not:
    ///  the line is where the border begins (91), and the dragged absolute column gets its size without the border.
    ///  A right-to-left table offers its rows only.
    /// </summary>
    [Fact]
    public async Task CellBordersAreCounted_AndARightToLeftTableOffersItsRowsOnly()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            await WithTablePropertyAsync(client, documentId, "this.tableLayoutPanel1.CellBorderStyle = System.Windows.Forms.TableLayoutPanelCellBorderStyle.Single;");
            List<JsonElement> notified = await SelectedAsync(client, documentId, "tableLayoutPanel1");
            (double x, double y, _, _) = Border(notified, "tableLayoutPanel1");
            Assert.Equal(x + 91, Rect(Adorners(notified)["tableLayoutPanel1:column-line:0"]).X);
            notified = await NotifiedAsync(client, "adorner/drag", new { documentId, adornerId = "tableLayoutPanel1:column-line:0", delta = new { x = 30, y = 0 } });
            Assert.Equal(["Absolute 120", "Percent 100"], Styles(documentId, "tableLayoutPanel1", "ColumnStyles"));
            Assert.Equal(x + 121, Rect(Adorners(notified)["tableLayoutPanel1:column-line:0"]).X);

            await ReloadAsync(client, documentId, "LayoutGridForm", _ => original);
            await WithTablePropertyAsync(client, documentId, "this.tableLayoutPanel1.RightToLeft = System.Windows.Forms.RightToLeft.Yes;");
            string[] ids = [.. Adorners(await SelectedAsync(client, documentId, "tableLayoutPanel1")).Keys.Order(StringComparer.Ordinal)];
            Assert.Equal(["tableLayoutPanel1:row-line:0", "tableLayoutPanel1:row-line:1", "tableLayoutPanel1:row:0", "tableLayoutPanel1:row:1", "tableLayoutPanel1:row:2"], ids);
        }
    }

    /// <summary>
    ///  nothing is offered outside the table's client area. With columns of 90 and 500 in a
    ///  table of 400, every line and zone lies inside the table, and the second column's zone ends at its edge.
    /// </summary>
    [Fact]
    public async Task LinesAndZones_AreCutAtTheClientArea_OfAnOverflowingTable()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            await ReloadAsync(client, documentId, "LayoutGridForm", t => t.Replace(GridColumns, GridColumns.Replace("Percent, 100F", "Absolute, 500F", StringComparison.Ordinal), StringComparison.Ordinal));
            List<JsonElement> notified = await SelectedAsync(client, documentId, "tableLayoutPanel1");
            (double x, double y, double w, double h) = Border(notified, "tableLayoutPanel1");
            Dictionary<string, JsonElement> adorners = Adorners(notified);
            Assert.NotEmpty(adorners);
            Assert.All(adorners.Values, a =>
            {
                (double ax, double ay, double aw, double ah) = Rect(a);
                Assert.True(ax >= x && ay >= y && ax + aw <= x + w && ay + ah <= y + h, $"Outside the table: {a}");
                Assert.True(aw > 0 && ah > 0, $"Empty: {a}");
            });
            Assert.Equal((x + 90, y, 310, 3), Rect(adorners["tableLayoutPanel1:column:1"]));
            Assert.Equal((x, y + 30, 400, 1), Rect(adorners["tableLayoutPanel1:row-line:0"]));
        }
    }

    private const string OwnedFields = "            this.toolStrip1 = new System.Windows.Forms.ToolStrip();\n            this.toolButton = new System.Windows.Forms.ToolStripButton();\n"
        + "            this.splitContainer1 = new System.Windows.Forms.SplitContainer();\n            this.innerButton = new System.Windows.Forms.Button();\n";

    private const string OwnedSections = "            // \n            // toolStrip1\n            // \n"
        + "            this.toolStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {\n                        this.toolButton});\n"
        + "            this.toolStrip1.Name = \"toolStrip1\";\n            this.toolStrip1.TabIndex = 5;\n"
        + "            // \n            // toolButton\n            // \n            this.toolButton.Name = \"toolButton\";\n            this.toolButton.Text = \"Tool\";\n"
        + "            // \n            // splitContainer1\n            // \n            this.splitContainer1.Panel1.Controls.Add(this.innerButton);\n"
        + "            this.splitContainer1.Name = \"splitContainer1\";\n            this.splitContainer1.Size = new System.Drawing.Size(80, 30);\n            this.splitContainer1.TabIndex = 6;\n"
        + "            // \n            // innerButton\n            // \n            this.innerButton.Name = \"innerButton\";\n            this.innerButton.Size = new System.Drawing.Size(30, 20);\n"
        + "            this.innerButton.TabIndex = 0;\n            this.innerButton.Text = \"In\";\n";

    private const string OwnedDeclarations = "        private System.Windows.Forms.ToolStrip toolStrip1;\n        private System.Windows.Forms.ToolStripButton toolButton;\n"
        + "        private System.Windows.Forms.SplitContainer splitContainer1;\n        private System.Windows.Forms.Button innerButton;\n";

    /// <summary>
    ///  what goes with a deleted track's controls is what the Delete command deletes with them: a tool
    ///  strip's items and the controls inside a split container's panels. A fourth row holds a tool strip with a button
    ///  and a split container with a button in its first panel, both in the first column; deleting that column leaves
    ///  nothing of them (golden file), and one undo brings all of it back.
    /// </summary>
    [Fact]
    public async Task DeleteColumn_DeletesWhatItsControlsOwn()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string owned = await ReloadAsync(client, documentId, "LayoutGridForm", t => t
                .Replace("            this.saveButton = new System.Windows.Forms.Button();\n", "            this.saveButton = new System.Windows.Forms.Button();\n" + OwnedFields, StringComparison.Ordinal)
                .Replace("            this.tableLayoutPanel1.Controls.Add(this.saveButton, 1, 2);\n",
                    "            this.tableLayoutPanel1.Controls.Add(this.saveButton, 1, 2);\n            this.tableLayoutPanel1.Controls.Add(this.splitContainer1, 0, 2);\n"
                    + "            this.tableLayoutPanel1.Controls.Add(this.toolStrip1, 0, 3);\n", StringComparison.Ordinal)
                .Replace("this.tableLayoutPanel1.RowCount = 3;", "this.tableLayoutPanel1.RowCount = 4;", StringComparison.Ordinal)
                .Replace("            // \n            // LayoutGridForm\n", OwnedSections + "            // \n            // LayoutGridForm\n", StringComparison.Ordinal)
                .Replace("        private System.Windows.Forms.Button saveButton;\n", "        private System.Windows.Forms.Button saveButton;\n" + OwnedDeclarations, StringComparison.Ordinal));
            DesignerFile file = _server.Documents.Find(documentId)!.File!;
            Assert.All((string[])["toolStrip1", "toolButton", "splitContainer1", "innerButton"], n => Assert.NotNull(file.Design!.Find(n)));

            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            (_, JsonElement[] items) = await TrackMenuAsync(client, documentId, "tableLayoutPanel1:column:0");
            Assert.Equal("Delete Column and 4 Controls", items[2].GetProperty("label").GetString());
            await InvokeAsync(client, documentId, "tableLayoutPanel1:column:0", "Delete Column");
            await AssertGoldenAsync("Table_DeleteColumnWithOwned", documentId);
            string deleted = Text(documentId);
            Assert.All((string[])["toolStrip1", "toolButton", "splitContainer1", "innerButton", "nameLabel", "notesLabel"], n => Assert.DoesNotContain(n, deleted, StringComparison.Ordinal));
            Assert.Equal(["nameTextBox, 0, 0", "notesTextBox, 0, 1", "saveButton, 0, 2"], Cells(documentId, "tableLayoutPanel1"));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(owned, Text(documentId));
        }
    }

    /// <summary>
    ///  A row deleted with its control while another control spans into it: notesLabel spans the second and third
    ///  rows; deleting the third row deletes saveButton and takes one from the label's span. The selected control may
    ///  be one that goes: the selection is then no longer it.
    /// </summary>
    [Fact]
    public async Task DeleteRow_WithARowSpan_AndTheSelectedControl()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string spanning = await ReloadAsync(client, documentId, "LayoutGridForm", t => t.Replace("            this.notesLabel.Text = \"Notes:\";\n",
                "            this.notesLabel.Text = \"Notes:\";\n            this.tableLayoutPanel1.SetRowSpan(this.notesLabel, 2);\n", StringComparison.Ordinal));
            await SelectedAsync(client, documentId, "saveButton");
            (_, JsonElement[] items) = await TrackMenuAsync(client, documentId, "tableLayoutPanel1:row:2");
            Assert.Equal("Delete Row and 1 Control", items[2].GetProperty("label").GetString());

            List<JsonElement> notified = await InvokeAsync(client, documentId, "tableLayoutPanel1:row:2", "Delete Row");
            string deleted = Text(documentId);
            Assert.DoesNotContain("saveButton", deleted, StringComparison.Ordinal);
            Assert.DoesNotContain("SetRowSpan", deleted, StringComparison.Ordinal);
            Assert.Contains("this.tableLayoutPanel1.RowCount = 2;", deleted, StringComparison.Ordinal);
            Assert.Equal(["Absolute 30", "Percent 100"], Styles(documentId, "tableLayoutPanel1", "RowStyles"));
            Assert.Equal(["nameLabel, 0, 0", "nameTextBox, 1, 0", "notesLabel, 0, 1", "notesTextBox, 1, 1"], Cells(documentId, "tableLayoutPanel1"));
            Assert.DoesNotContain("saveButton", Last(notified, "selection/changed").GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(spanning, Text(documentId));
        }
    }

    /// <summary>
    ///  A table that does not grow (GrowStyle FixedSize) takes an inserted row all the same. A control the layout
    ///  placed (its code names no cell) is pinned to the cell it has, then moved with the others. A style that waits
    ///  for a track (more styles than tracks) is used by a track added at the end, and stays behind the others when
    ///  one is inserted or deleted before it.
    /// </summary>
    [Fact]
    public async Task Insert_WithAFixedGrowStyle_AFlowPlacedControl_AndAWaitingStyle()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            await WithTablePropertyAsync(client, documentId, "this.tableLayoutPanel1.GrowStyle = System.Windows.Forms.TableLayoutPanelGrowStyle.FixedSize;");
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            await InvokeAsync(client, documentId, "tableLayoutPanel1:row:0", "Insert Row Before");
            Assert.Contains("this.tableLayoutPanel1.RowCount = 4;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(["nameLabel, 0, 1", "nameTextBox, 1, 1", "notesLabel, 0, 2", "notesTextBox, 1, 2", "saveButton, 1, 3"], Cells(documentId, "tableLayoutPanel1"));

            // saveButton without a cell: the layout puts it in the first free one, (0, 2).
            await ReloadAsync(client, documentId, "LayoutGridForm", _ => original.Replace("this.tableLayoutPanel1.Controls.Add(this.saveButton, 1, 2);", "this.tableLayoutPanel1.Controls.Add(this.saveButton);", StringComparison.Ordinal));
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            (_, JsonElement[] items) = await TrackMenuAsync(client, documentId, "tableLayoutPanel1:column:0");
            Assert.Equal("Delete Column and 3 Controls", items[2].GetProperty("label").GetString());
            await InvokeAsync(client, documentId, "tableLayoutPanel1:column:1", "Insert Column After");
            Assert.Equal(["nameLabel, 0, 0", "nameTextBox, 1, 0", "notesLabel, 0, 1", "notesTextBox, 1, 1", "saveButton, 0, 2"], Cells(documentId, "tableLayoutPanel1"));
            await InvokeAsync(client, documentId, "tableLayoutPanel1:column:0", "Insert Column Before");
            Assert.Equal(["nameLabel, 1, 0", "nameTextBox, 2, 0", "notesLabel, 1, 1", "notesTextBox, 2, 1", "saveButton, 1, 2"], Cells(documentId, "tableLayoutPanel1"));

            // A fourth row style waits (three rows).
            const string LastStyle = "            this.tableLayoutPanel1.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 35F));\n";
            await ReloadAsync(client, documentId, "LayoutGridForm", _ => original.Replace(LastStyle, LastStyle + LastStyle.Replace("35F", "20F", StringComparison.Ordinal), StringComparison.Ordinal));
            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            await InvokeAsync(client, documentId, "tableLayoutPanel1:row:2", "Insert Row After");
            Assert.Contains("this.tableLayoutPanel1.RowCount = 4;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(["Absolute 30", "Percent 100", "Absolute 35", "Absolute 20"], Styles(documentId, "tableLayoutPanel1", "RowStyles"));
            await CallAsync(client, "undo", new { documentId });

            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            await InvokeAsync(client, documentId, "tableLayoutPanel1:row:1", "Insert Row Before");
            Assert.Equal(["Absolute 30", "Percent 100", "Percent 100", "Absolute 35", "Absolute 20"], Styles(documentId, "tableLayoutPanel1", "RowStyles"));
            await CallAsync(client, "undo", new { documentId });

            await SelectedAsync(client, documentId, "tableLayoutPanel1");
            await InvokeAsync(client, documentId, "tableLayoutPanel1:row:0", "Delete Row");
            Assert.Contains("this.tableLayoutPanel1.RowCount = 2;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(["Percent 100", "Absolute 35", "Absolute 20"], Styles(documentId, "tableLayoutPanel1", "RowStyles"));
        }
    }

    /// <summary>
    ///  in a table of percent columns only (20, 30, 50), deleting the middle one gives half of its share
    ///  to each neighbour (35, 65); deleting the first of those gives the one left an equal share (100).
    /// </summary>
    [Fact]
    public async Task DeleteInTheMiddle_OfAPercentTable_GivesItsShareToItsNeighbours()
    {
        (TestClient client, int documentId, _) = await OpenAsync("DialogButtonsForm");
        await using (client)
        {
            await ReloadAsync(client, documentId, "DialogButtonsForm", t => t
                .Replace(ButtonsColumns, ColumnStyle("System.Windows.Forms.SizeType.Percent, 20F") + ColumnStyle("System.Windows.Forms.SizeType.Percent, 30F") + ColumnStyle("System.Windows.Forms.SizeType.Percent, 50F"), StringComparison.Ordinal)
                .Replace("this.buttonsTable.Controls.Add(this.cancelButton, 1, 0);", "this.buttonsTable.Controls.Add(this.cancelButton, 2, 0);", StringComparison.Ordinal)
                .Replace("this.buttonsTable.ColumnCount = 2;", "this.buttonsTable.ColumnCount = 3;", StringComparison.Ordinal));
            await SelectedAsync(client, documentId, "buttonsTable");
            await InvokeAsync(client, documentId, "buttonsTable:column:1", "Delete Column");
            Assert.Equal(["Percent 35", "Percent 65"], Styles(documentId, "buttonsTable", "ColumnStyles"));
            Assert.Equal(["okButton, 0, 0", "cancelButton, 1, 0"], Cells(documentId, "buttonsTable"));

            await SelectedAsync(client, documentId, "buttonsTable");
            await InvokeAsync(client, documentId, "buttonsTable:column:0", "Delete Column");
            Assert.Equal(["Percent 100"], Styles(documentId, "buttonsTable", "ColumnStyles"));
        }
    }
}
