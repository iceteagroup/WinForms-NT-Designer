// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Server.Mcp;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The Column and Row Styles dialog of a table layout panel: the
///  editor of <c>ColumnStyles</c> and <c>RowStyles</c>, offered by the grid, by the smart tag's Edit Rows and Columns
///  and by a track's menu. The dialog's controls are driven by the pointer and the keys, as a user's page drives them
///  (found by their names, so the tests do not hold the layout). LayoutGridForm: tableLayoutPanel1, columns Absolute
///  90 and Percent 100, rows Absolute 30, Percent 100 and Absolute 35; nameLabel (0, 0), nameTextBox (1, 0),
///  notesLabel (0, 1), notesTextBox (1, 1), saveButton (1, 2).
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class TableStylesDialogTests : FormServerTests
{
    private const string Table = "tableLayoutPanel1";
    private int _errorId = 9700;

    /// <summary>The open dialog: its controls by name, clicked and typed into through the editor surface's input.</summary>
    private sealed class Dialog(TableStylesDialogTests tests, TestClient client, int editorId, int left, int top)
    {
        public int EditorId => editorId;

        /// <summary>Reads the dialog on the UI thread (inside its own loop).</summary>
        public Task<T> ReadAsync<T>(Func<TableStylesDialog, T> read)
            => Core.Platform.UiThread.Current.InvokeAsync(() => read(Application.OpenForms.OfType<TableStylesDialog>().Single()));

        private static Control Named(TableStylesDialog dialog, string name) => dialog.Controls.Find(name, searchAllChildren: true).Single();

        private static Point InDialog(TableStylesDialog dialog, Control control, Point point)
        {
            for (Control? c = control; c is not null && c != dialog; c = c.Parent)
            {
                point.Offset(c.Location);
            }

            return point;
        }

        private Task PointAsync(Point point, bool ctrl, bool shift = false) => SurfacePointAsync(new Point(left + point.X, top + point.Y), ctrl, shift);

        /// <summary>A click at a point of the editor's surface (the dialog's window).</summary>
        private async Task SurfacePointAsync(Point point, bool ctrl = false, bool shift = false)
        {
            object modifiers = new { ctrl, shift, alt = false, meta = false };
            foreach (string kind in new[] { "down", "up" })
            {
                await tests.CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = point.X, y = point.Y }, button = "left", modifiers, clickCount = 1 });
            }
        }

        /// <summary>Clicks the middle of a control (a radio button and a box's text are at its left: <paramref name="x"/>).</summary>
        public async Task ClickAsync(string name, int? x = null)
            => await PointAsync(await ReadAsync(d => InDialog(d, Named(d, name), new Point(x ?? Named(d, name).Width / 2, Named(d, name).Height / 2))), ctrl: false);

        /// <summary>Clicks a track of the list (with Ctrl: adds it to the selection; with Shift: selects up to it).</summary>
        public async Task ClickTrackAsync(int index, bool ctrl = false, bool shift = false)
            => await PointAsync(await ReadAsync(d =>
            {
                ListView list = (ListView)Named(d, "tracks");
                Rectangle item = list.Items[index].Bounds;
                return InDialog(d, list, new Point(item.X + 20, item.Y + item.Height / 2));
            }), ctrl, shift);

        public async Task KeyAsync(string key, bool ctrl = false)
        {
            foreach (string kind in new[] { "down", "up" })
            {
                await tests.CallAsync(client, "input/key", new { documentId = editorId, kind, key, code = key, modifiers = new { ctrl, shift = false, alt = false, meta = false } });
            }
        }

        /// <summary>Replaces the number of a box (pixels, share) by typing, as a user does: select all, type.</summary>
        public async Task TypeNumberAsync(string name, string number)
        {
            await ClickAsync(name, x: 20);
            await KeyAsync("a", ctrl: true);
            foreach (char c in number)
            {
                await KeyAsync(c.ToString());
            }
        }

        /// <summary>The list as it shows: <c>Column1 Absolute 90</c>, <c>Row2 Percent 100.00%</c>, <c>Row3 AutoSize</c>.</summary>
        public Task<string[]> TracksAsync()
            => ReadAsync(d => ((ListView)Named(d, "tracks")).Items.Cast<ListViewItem>().Select(i => string.Join(' ', i.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(s => s.Text)).TrimEnd()).ToArray());

        public Task<int[]> SelectedAsync() => ReadAsync(d => ((ListView)Named(d, "tracks")).SelectedIndices.Cast<int>().Order().ToArray());

        public Task<bool> EnabledAsync(string name) => ReadAsync(d => Named(d, name).Enabled);

        public Task<string> TextAsync(string name) => ReadAsync(d => Named(d, name).Text);

        /// <summary>The radio button checked in the Size Type box, or null.</summary>
        public Task<string?> SizeTypeAsync()
            => ReadAsync(d => new[] { "absolute", "percent", "autoSize" }.FirstOrDefault(n => ((RadioButton)Named(d, n)).Checked));

        /// <summary>
        ///  Shows the rows or the columns as a user does: a click on the Show box drops its list down (a popup surface
        ///  of the dialog), and a click on the entry chooses it. The list has the two entries, Columns first.
        /// </summary>
        public async Task ShowAsync(bool rows)
        {
            if (await TextAsync("axis") != (rows ? "Rows" : "Columns"))
            {
                client.Notifications.Clear();
                await ClickAsync("axis");
                Assert.True(await ReadAsync(d => ((ComboBox)Named(d, "axis")).DroppedDown));
                JsonElement announced = Params(client.Notifications.Last(n => n.GetProperty("method").GetString() == "surface/popups"));
                Assert.Equal(editorId, announced.GetProperty("documentId").GetInt32());
                JsonElement list = Assert.Single(announced.GetProperty("popups").EnumerateArray()).GetProperty("bounds");
                int entry = (list.GetProperty("height").GetInt32() - 2) / 2;
                await SurfacePointAsync(new Point(list.GetProperty("x").GetInt32() + 40, list.GetProperty("y").GetInt32() + 1 + (entry * (rows ? 1 : 0)) + (entry / 2)));
            }

            Assert.Equal(rows ? "Rows" : "Columns", await TextAsync("axis"));
            Assert.False(await ReadAsync(d => ((ComboBox)Named(d, "axis")).DroppedDown));
        }
    }

    private async Task<Dialog> DialogAsync(TestClient client, JsonElement size, int editorId)
    {
        int width = size.GetProperty("width").GetInt32(), height = size.GetProperty("height").GetInt32();
        int left = (width - 612) / 2;
        Dialog dialog = new(this, client, editorId, left, height - 383 - left);
        Assert.Equal("Column and Row Styles", await dialog.ReadAsync(d => d.Text));
        return dialog;
    }

    /// <summary>Opens the dialog as the grid and the smart tag do: the editor of the table's ColumnStyles or RowStyles.</summary>
    private async Task<Dialog> OpenDialogAsync(TestClient client, int documentId, string table, bool rows = false)
    {
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { table }, name = rows ? "RowStyles" : "ColumnStyles" });
        return await DialogAsync(client, opened.GetProperty("size"), opened.GetProperty("editorDocumentId").GetInt32());
    }

    private static async Task<bool> ClosedAsync(TestClient client)
        => Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean();

    private async Task<JsonElement> RefusedAsync(TestClient client, string method, object parameters)
    {
        JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++_errorId, method, @params = parameters }));
        Assert.True(response.TryGetProperty("error", out JsonElement error), $"{method} was not refused: {response}");
        return error;
    }

    /// <summary>The styles of a table's rows or columns as the file has them: <c>Absolute 90</c>, <c>Percent 33.33333</c>, <c>AutoSize</c>.</summary>
    private string[] Styles(int documentId, string table, string member)
        => [.. Text(documentId).Split('\n').Where(l => l.Contains($"this.{table}.{member}.Add(", StringComparison.Ordinal)).Select(l =>
        {
            Match m = Regex.Match(l, @"Style\((?:System\.Windows\.Forms\.SizeType\.(\w+)(?:, ([\d.]+)F)?)?\)");
            return !m.Success ? l.Trim() : !m.Groups[1].Success || m.Groups[1].Value == "AutoSize" ? "AutoSize" : $"{m.Groups[1].Value} {m.Groups[2].Value}";
        })];

    private string[] Cells(int documentId, string table)
        => [.. Text(documentId).Split('\n').Where(l => l.Contains($"this.{table}.Controls.Add(", StringComparison.Ordinal)).Select(l => Regex.Match(l, @"Add\(this\.(.*)\);").Groups[1].Value)];

    private async Task<bool> CanUndoAsync(TestClient client, int documentId)
        => (await CallAsync(client, "command/status", new { documentId })).GetProperty("states").EnumerateArray().First(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean();

    /// <summary>
    ///  The grid offers the dialog for ColumnStyles and RowStyles, and the smart tag as Edit Rows and Columns (the
    ///  editor of ColumnStyles, a dialog). Opened on the rows it lists the rows, the first selected, with its size
    ///  type and size in the box; Cancel writes nothing. With TABLE_STYLES_SCREENSHOT set to a .png path, the dialog's
    ///  picture is saved there, and the picture of a deletion beside it (to look at; no test compares them).
    /// </summary>
    [Fact]
    public async Task TheDialog_IsTheEditorOfTheStyles_AndTheSmartTagOffersIt()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement[] properties = [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { Table } })).GetProperty("properties").EnumerateArray()];
            foreach ((string name, string display) in ((string, string)[])[("ColumnStyles", "Columns"), ("RowStyles", "Rows")])
            {
                JsonElement row = properties.Single(p => p.GetProperty("name").GetString() == name);
                Assert.Equal((display, "Layout", "modal", true),
                    (row.GetProperty("displayName").GetString(), row.GetProperty("category").GetString(), row.GetProperty("editor").GetString(), row.GetProperty("isReadOnly").GetBoolean()));
                // The grid shows the number of styles, not "(Collection)".
                Assert.Matches(@"^\((\d+ Items|1 Item)\)$", row.GetProperty("valueText").GetString());
            }

            JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = Table })).GetProperty("items").EnumerateArray()];
            Assert.Equal(["Add Column", "Add Row", "Edit Rows and Columns", "Undock in Parent Container"], items.Select(i => i.GetProperty("displayName").GetString()));
            JsonElement edit = items[2].GetProperty("property");
            Assert.Equal(("ColumnStyles", "modal", true), (edit.GetProperty("name").GetString(), edit.GetProperty("editor").GetString(), edit.GetProperty("isReadOnly").GetBoolean()));

            Dialog dialog = await OpenDialogAsync(client, documentId, Table, rows: true);
            Assert.Equal("Rows", await dialog.TextAsync("axis"));
            Assert.Equal(["Row1 Absolute 30", "Row2 Percent 100.00%", "Row3 Absolute 35"], await dialog.TracksAsync());
            Assert.Equal(new[] { 0 }, await dialog.SelectedAsync());
            Assert.Equal("absolute", await dialog.SizeTypeAsync());
            Assert.Equal(("30", true, false), (await dialog.TextAsync("pixels"), await dialog.EnabledAsync("pixels"), await dialog.EnabledAsync("share")));
            Assert.Equal((true, true, true), (await dialog.EnabledAsync("add"), await dialog.EnabledAsync("delete"), await dialog.EnabledAsync("insert")));

            await dialog.ClickTrackAsync(1);
            Assert.Equal("percent", await dialog.SizeTypeAsync());
            Assert.Equal(("100.00", false, true), (await dialog.TextAsync("share"), await dialog.EnabledAsync("pixels"), await dialog.EnabledAsync("share")));

            // The Show box: its list chooses the other axis, and the Up and Down keys choose without it.
            await dialog.ShowAsync(rows: false);
            Assert.Equal(["Column1 Absolute 90", "Column2 Percent 100.00%"], await dialog.TracksAsync());
            await dialog.KeyAsync("ArrowDown");
            Assert.Equal(("Rows", 3), (await dialog.TextAsync("axis"), (await dialog.TracksAsync()).Length));
            await dialog.KeyAsync("ArrowUp");
            Assert.Equal(("Columns", 2), (await dialog.TextAsync("axis"), (await dialog.TracksAsync()).Length));
            await SaveScreenshotAsync(dialog.EditorId);

            await dialog.ClickAsync("cancel");
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>The editor surface as a PNG, at the path TABLE_STYLES_SCREENSHOT names (nothing when it is not set).</summary>
    private async Task SaveScreenshotAsync(int editorId, string suffix = "")
    {
        if (Environment.GetEnvironmentVariable("TABLE_STYLES_SCREENSHOT") is not { Length: > 0 } path)
        {
            return;
        }

        // The presents queued by the input before have run when the UI thread has been idle for a moment.
        await Task.Delay(500);
        await Core.Platform.UiThread.Current.InvokeAsync(() => { });
        path = Path.ChangeExtension(path, null) + suffix + Path.GetExtension(path);
        DesignDocument surface = _server.Documents.Find(editorId)!;
        Size size = surface.Pixels.Size;
        byte[] rgba = new byte[size.Width * size.Height * 4];
        surface.Pixels.CopyTo(new Rectangle(Point.Empty, size), rgba);
        await File.WriteAllBytesAsync(path, McpDesigner.Png(rgba, size));
    }

    /// <summary>
    ///  Size types and sizes changed on both axes are written by OK as one transaction (golden file): the first column
    ///  becomes a percent column of 50 beside one of 100, and the two share 100 as the usual dialog leaves them; the
    ///  first row gets 40, typed; the last row sizes to its contents. One undo takes all of it back.
    /// </summary>
    [Fact]
    public async Task SizeTypesAndSizes_AreWrittenByOk_AsOneUndoStep()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            Dialog dialog = await OpenDialogAsync(client, documentId, Table);
            Assert.Equal(["Column1 Absolute 90", "Column2 Percent 100.00%"], await dialog.TracksAsync());

            // Percent for the first column: the share its box shows for a track that had none, 50.
            await dialog.ClickAsync("percent", x: 8);
            Assert.Equal(["Column1 Percent 50.00%", "Column2 Percent 100.00%"], await dialog.TracksAsync());
            Assert.Equal((false, true), (await dialog.EnabledAsync("pixels"), await dialog.EnabledAsync("share")));

            await dialog.ShowAsync(rows: true);
            await dialog.ClickTrackAsync(0);
            await dialog.TypeNumberAsync("pixels", "40");
            await dialog.ClickTrackAsync(2);
            Assert.Equal(["Row1 Absolute 40", "Row2 Percent 100.00%", "Row3 Absolute 35"], await dialog.TracksAsync());
            await dialog.ClickAsync("autoSize", x: 8);
            Assert.Equal(["Row1 Absolute 40", "Row2 Percent 100.00%", "Row3 AutoSize"], await dialog.TracksAsync());
            Assert.Equal((false, false), (await dialog.EnabledAsync("pixels"), await dialog.EnabledAsync("share")));

            // Nothing is written while the dialog is open.
            Assert.Equal(original, Text(documentId));
            client.Notifications.Clear();
            await dialog.ClickAsync("ok");
            Assert.True(await ClosedAsync(client));
            await AssertGoldenAsync("Table_StylesDialog", documentId);
            Assert.Equal(["Percent 33.33333", "Percent 66.66667"], Styles(documentId, Table, "ColumnStyles"));
            Assert.Equal(["Absolute 40", "Percent 100", "AutoSize"], Styles(documentId, Table, "RowStyles"));
            Assert.Single(client.Notifications, n => n.GetProperty("method").GetString() == "document/sourceChanged");

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>
    ///  Add, Insert and Delete (golden file). Add puts an absolute column of 20 after the last, Insert one before the
    ///  selected column; Delete takes the first row, and the dialog says that its two controls go with it. OK
    ///  writes the tracks, their styles, the controls' deletion and the cells of the others as one transaction.
    /// </summary>
    [Fact]
    public async Task AddInsertAndDelete_AreWrittenByOk_WithTheControlsOfADeletedTrack()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            Assert.Equal(["nameLabel, 0, 0", "nameTextBox, 1, 0", "notesLabel, 0, 1", "notesTextBox, 1, 1", "saveButton, 1, 2"], Cells(documentId, Table));
            Dialog dialog = await OpenDialogAsync(client, documentId, Table);

            await dialog.ClickAsync("add");
            Assert.Equal(["Column1 Absolute 90", "Column2 Percent 100.00%", "Column3 Absolute 20"], await dialog.TracksAsync());
            Assert.Equal(new[] { 2 }, await dialog.SelectedAsync());
            await dialog.ClickTrackAsync(1);
            await dialog.ClickAsync("insert");
            Assert.Equal(["Column1 Absolute 90", "Column2 Absolute 20", "Column3 Percent 100.00%", "Column4 Absolute 20"], await dialog.TracksAsync());
            Assert.Equal(new[] { 1 }, await dialog.SelectedAsync());
            await dialog.TypeNumberAsync("pixels", "12");
            Assert.Equal("", await dialog.TextAsync("going"));

            await dialog.ShowAsync(rows: true);
            await dialog.ClickTrackAsync(0);
            await dialog.ClickAsync("delete");
            Assert.Equal(["Row1 Percent 100.00%", "Row2 Absolute 35"], await dialog.TracksAsync());
            Assert.Equal(new[] { 0 }, await dialog.SelectedAsync());
            Assert.Equal("2 controls are in deleted rows or columns: OK deletes them too.", await dialog.TextAsync("going"));
            await SaveScreenshotAsync(dialog.EditorId, "-deleting");

            // The columns are as they were left.
            await dialog.ShowAsync(rows: false);
            Assert.Equal(["Column1 Absolute 90", "Column2 Absolute 12", "Column3 Percent 100.00%", "Column4 Absolute 20"], await dialog.TracksAsync());

            Assert.Equal(original, Text(documentId));
            client.Notifications.Clear();
            await dialog.ClickAsync("ok");
            Assert.True(await ClosedAsync(client));
            await AssertGoldenAsync("Table_StylesDialogTracks", documentId);
            string text = Text(documentId);
            Assert.Contains("this.tableLayoutPanel1.ColumnCount = 4;", text, StringComparison.Ordinal);
            Assert.Contains("this.tableLayoutPanel1.RowCount = 2;", text, StringComparison.Ordinal);
            Assert.Equal(["Absolute 90", "Absolute 12", "Percent 100", "Absolute 20"], Styles(documentId, Table, "ColumnStyles"));
            Assert.Equal(["Percent 100", "Absolute 35"], Styles(documentId, Table, "RowStyles"));
            Assert.Equal(["notesLabel, 0, 0", "notesTextBox, 2, 0", "saveButton, 2, 1"], Cells(documentId, Table));
            Assert.DoesNotContain("nameLabel", text, StringComparison.Ordinal);
            Assert.DoesNotContain("nameTextBox", text, StringComparison.Ordinal);
            Assert.Single(client.Notifications, n => n.GetProperty("method").GetString() == "document/sourceChanged");

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>
    ///  Cancel after changes of every kind (a size type, a new track, a deleted track with controls) changes nothing:
    ///  the source, the table and the undo history are as they were. So does closing the surface (Escape in the page).
    /// </summary>
    [Fact]
    public async Task Cancel_ChangesNothing()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            foreach (bool byButton in (bool[])[true, false])
            {
                Dialog dialog = await OpenDialogAsync(client, documentId, Table);
                await dialog.ClickAsync("autoSize", x: 8);
                await dialog.ClickAsync("add");
                await dialog.ClickTrackAsync(1);
                await dialog.ClickAsync("delete");
                Assert.Equal(["Column1 AutoSize", "Column2 Absolute 20"], await dialog.TracksAsync());
                Assert.Equal("3 controls are in deleted rows or columns: OK deletes them too.", await dialog.TextAsync("going"));

                client.Notifications.Clear();
                if (byButton)
                {
                    await dialog.ClickAsync("cancel");
                }
                else
                {
                    await CallAsync(client, "document/close", new { documentId = dialog.EditorId });
                }

                Assert.False(await ClosedAsync(client));
                Assert.Equal(original, Text(documentId));
                Assert.DoesNotContain(client.Notifications, n => n.GetProperty("method").GetString() == "document/sourceChanged");
                Assert.False(await CanUndoAsync(client, documentId));
                Assert.Equal((2, 3, 5), await Core.Platform.UiThread.Current.InvokeAsync(() =>
                {
                    TableLayoutPanel table = (TableLayoutPanel)_server.Documents.Find(documentId)!.File!.Design!.Find(Table)!;
                    return (table.ColumnCount, table.RowCount, table.Controls.Count);
                }));
            }

            // OK without a change writes nothing either.
            Dialog unchanged = await OpenDialogAsync(client, documentId, Table);
            await unchanged.ClickAsync("ok");
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>
    ///  Several tracks are selected with Ctrl and changed together. The box shows what they share: nothing checked
    ///  when they differ. Delete is off when every track is selected (a table keeps one), and Insert, Delete and the
    ///  box are off without a selection. A track added and deleted again was never there.
    /// </summary>
    [Fact]
    public async Task SeveralTracks_AreChangedTogether()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            Dialog dialog = await OpenDialogAsync(client, documentId, Table, rows: true);
            await dialog.ClickTrackAsync(2, ctrl: true);
            Assert.Equal(new[] { 0, 2 }, await dialog.SelectedAsync());
            Assert.Equal((true, true, true), (await dialog.EnabledAsync("sizeType"), await dialog.EnabledAsync("insert"), await dialog.EnabledAsync("delete")));

            // Both absolute, of 30 and 35: the type is checked and the number is blank until one is typed. A click on
            // the type they have changes nothing.
            Assert.Equal("absolute", await dialog.SizeTypeAsync());
            Assert.Equal(("", true, false), (await dialog.TextAsync("pixels"), await dialog.EnabledAsync("pixels"), await dialog.EnabledAsync("share")));
            await dialog.ClickAsync("absolute", x: 8);
            Assert.Equal(["Row1 Absolute 30", "Row2 Percent 100.00%", "Row3 Absolute 35"], await dialog.TracksAsync());
            Assert.Equal("", await dialog.TextAsync("pixels"));

            // 25, typed: for both.
            await dialog.TypeNumberAsync("pixels", "25");
            await dialog.ClickAsync("showLabel");

            // Every track selected: none can be deleted.
            await dialog.ClickTrackAsync(1, ctrl: true);
            Assert.Equal(["Row1 Absolute 25", "Row2 Percent 100.00%", "Row3 Absolute 25"], await dialog.TracksAsync());
            Assert.Equal(new[] { 0, 1, 2 }, await dialog.SelectedAsync());
            Assert.False(await dialog.EnabledAsync("delete"));
            Assert.Null(await dialog.SizeTypeAsync());
            Assert.Equal((false, false), (await dialog.EnabledAsync("pixels"), await dialog.EnabledAsync("share")));

            // Shift selects from the track that has the keys up to the one clicked; a plain click selects one again,
            // whose number the box shows (it was blank).
            await dialog.ClickTrackAsync(0);
            Assert.Equal(new[] { 0 }, await dialog.SelectedAsync());
            Assert.Equal("25", await dialog.TextAsync("pixels"));
            await dialog.ClickTrackAsync(2, shift: true);
            Assert.Equal(new[] { 0, 1, 2 }, await dialog.SelectedAsync());
            await dialog.ClickTrackAsync(1);
            Assert.Equal(new[] { 1 }, await dialog.SelectedAsync());

            // A track added here and deleted again is forgotten: the columns are unchanged, and are not written.
            await dialog.ShowAsync(rows: false);
            await dialog.ClickAsync("add");
            await dialog.ClickAsync("delete");
            Assert.Equal(["Column1 Absolute 90", "Column2 Percent 100.00%"], await dialog.TracksAsync());
            Assert.Equal("", await dialog.TextAsync("going"));

            await dialog.ClickAsync("ok");
            Assert.True(await ClosedAsync(client));
            Assert.Equal(["Absolute 25", "Percent 100", "Absolute 25"], Styles(documentId, Table, "RowStyles"));
            Assert.Equal(["Absolute 90", "Percent 100"], Styles(documentId, Table, "ColumnStyles"));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>The form's designer file replaced by <paramref name="change"/> of its text (as an IDE sends it, document/reload).</summary>
    private async Task<string> ReloadAsync(TestClient client, int documentId, Func<string, string> change)
    {
        string text = change(Text(documentId));
        await CallAsync(client, "document/reload", new { documentId, path = Path.Combine(_sample.Directory, "LayoutGridForm.Designer.cs"), text });
        Assert.Equal(text, Text(documentId));
        return text;
    }

    private const string TwoColumns =
        "            this.tableLayoutPanel1.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 90F));\n"
        + "            this.tableLayoutPanel1.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));\n";

    /// <summary>LayoutGridForm with three percent columns of <paramref name="share"/> each and a first row of 20.5.</summary>
    private Task<string> ThreeColumnsAsync(TestClient client, int documentId, string share)
        => ReloadAsync(client, documentId, text =>
        {
            Assert.Contains(TwoColumns, text, StringComparison.Ordinal);
            string column = $"            this.tableLayoutPanel1.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, {share}F));\n";
            return text.Replace(TwoColumns, column + column + column, StringComparison.Ordinal)
                .Replace("this.tableLayoutPanel1.ColumnCount = 2;", "this.tableLayoutPanel1.ColumnCount = 3;", StringComparison.Ordinal)
                .Replace("new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 30F)", "new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 20.5F)", StringComparison.Ordinal);
        });

    /// <summary>The last WFD6002 problem (what a designer or the host said about a callback) among the notifications, or null.</summary>
    private static string? Said(TestClient client)
        => client.Notifications.Where(n => n.GetProperty("method").GetString() == "diagnostics/update")
            .SelectMany(n => Params(n).GetProperty("diagnostics").EnumerateArray())
            .LastOrDefault(d => d.GetProperty("code").GetString() == "WFD6002") is { ValueKind: JsonValueKind.Object } said ? said.GetProperty("message").GetString() : null;

    /// <summary>
    ///  OK without a change writes nothing, also when the boxes cannot show the selected track's size exactly: a
    ///  share of 33.33333 is shown as 33.33 and an absolute size of 20.5 as a whole number, and neither is taken back
    ///  from the box (the review of D-311). The file is the same byte for byte and there is no undo step, whatever
    ///  was selected and whichever axis was shown; a size typed for one track leaves the others exactly as they were.
    /// </summary>
    [Fact]
    public async Task OkWithoutAChange_WritesNothing_WhateverTheBoxesCannotShow()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string text = await ThreeColumnsAsync(client, documentId, "33.33333");
            Dialog dialog = await OpenDialogAsync(client, documentId, Table);
            Assert.Equal(["Column1 Percent 33.33%", "Column2 Percent 33.33%", "Column3 Percent 33.33%"], await dialog.TracksAsync());
            Assert.Equal("33.33", await dialog.TextAsync("share"));
            client.Notifications.Clear();
            await dialog.ClickAsync("ok");
            Assert.False(await ClosedAsync(client));
            Assert.Equal(text, Text(documentId));

            // After looking at every track, and with the fractional row selected when OK is pressed.
            dialog = await OpenDialogAsync(client, documentId, Table);
            await dialog.ClickTrackAsync(1);
            await dialog.ClickTrackAsync(2, ctrl: true);
            await dialog.ClickAsync("share", x: 20);
            await dialog.ShowAsync(rows: true);
            Assert.Equal(["Row1 Absolute 20.5", "Row2 Percent 100.00%", "Row3 Absolute 35"], await dialog.TracksAsync());
            Assert.Contains(await dialog.TextAsync("pixels"), (string[])["20", "21"]);
            await dialog.ClickAsync("pixels", x: 20);
            await dialog.KeyAsync("Enter");
            Assert.False(await ClosedAsync(client));
            Assert.Equal(text, Text(documentId));
            Assert.DoesNotContain(client.Notifications, n => n.GetProperty("method").GetString() == "document/sourceChanged");
            Assert.False(await CanUndoAsync(client, documentId));

            // The last row gets 36: the fractional row keeps 20.5, and the columns, not touched, are not written.
            dialog = await OpenDialogAsync(client, documentId, Table, rows: true);
            await dialog.ClickTrackAsync(2);
            await dialog.TypeNumberAsync("pixels", "36");
            await dialog.ClickTrackAsync(0);
            await dialog.ClickAsync("ok");
            Assert.True(await ClosedAsync(client));
            Assert.Equal(["Absolute 20.5", "Percent 100", "Absolute 36"], Styles(documentId, Table, "RowStyles"));
            Assert.Equal(["Percent 33.33333", "Percent 33.33333", "Percent 33.33333"], Styles(documentId, Table, "ColumnStyles"));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(text, Text(documentId));
        }
    }

    /// <summary>
    ///  On OK only the percent tracks of an axis that was changed are made to share 100: columns of 50, 50 and 50
    ///  stay so when only a row was changed, and become 50, 25 and 25 when the first gets 100.
    /// </summary>
    [Fact]
    public async Task TheShares_AreMadeToAddUp_OnlyOnAnAxisThatWasChanged()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            await ThreeColumnsAsync(client, documentId, "50");
            Dialog dialog = await OpenDialogAsync(client, documentId, Table, rows: true);
            await dialog.ClickTrackAsync(2);
            await dialog.ClickAsync("autoSize", x: 8);
            await dialog.ClickAsync("ok");
            Assert.True(await ClosedAsync(client));
            Assert.Equal(["Absolute 20.5", "Percent 100", "AutoSize"], Styles(documentId, Table, "RowStyles"));
            Assert.Equal(["Percent 50", "Percent 50", "Percent 50"], Styles(documentId, Table, "ColumnStyles"));

            dialog = await OpenDialogAsync(client, documentId, Table);
            await dialog.TypeNumberAsync("share", "100");
            await dialog.ClickAsync("ok");
            Assert.True(await ClosedAsync(client));
            Assert.Equal(["Percent 50", "Percent 25", "Percent 25"], Styles(documentId, Table, "ColumnStyles"));
            Assert.Equal(["Absolute 20.5", "Percent 100", "AutoSize"], Styles(documentId, Table, "RowStyles"));
        }
    }

    /// <summary>
    ///  What changed is measured against the table as the dialog opened on it: a track added and deleted again, and
    ///  a size typed and typed back, are no change, and OK writes nothing.
    /// </summary>
    [Fact]
    public async Task AddedThenDeleted_AndChangedBack_IsNoChange()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            Dialog dialog = await OpenDialogAsync(client, documentId, Table);
            await dialog.ClickAsync("add");
            Assert.Equal(3, (await dialog.TracksAsync()).Length);
            await dialog.ClickAsync("delete");
            await dialog.ClickTrackAsync(0);
            await dialog.ClickAsync("insert");
            await dialog.ClickAsync("delete");
            await dialog.ClickTrackAsync(0);
            await dialog.TypeNumberAsync("pixels", "75");
            await dialog.ClickTrackAsync(1);
            Assert.Equal(["Column1 Absolute 75", "Column2 Percent 100.00%"], await dialog.TracksAsync());
            await dialog.ClickTrackAsync(0);
            await dialog.TypeNumberAsync("pixels", "90");
            client.Notifications.Clear();
            await dialog.ClickAsync("ok");
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
            Assert.DoesNotContain(client.Notifications, n => n.GetProperty("method").GetString() == "document/sourceChanged");
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>
    ///  A number typed in a box belongs to the track it was typed for: a click on another track, or on the Show box,
    ///  before the box has given the number up, does not hand it to the track selected next, and the number is kept
    ///  when the other axis is shown.
    /// </summary>
    [Fact]
    public async Task ATypedNumber_GoesToTheTrackItWasTypedFor()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            Dialog dialog = await OpenDialogAsync(client, documentId, Table, rows: true);
            await dialog.TypeNumberAsync("pixels", "44");
            await dialog.ClickTrackAsync(2);
            Assert.Equal(["Row1 Absolute 44", "Row2 Percent 100.00%", "Row3 Absolute 35"], await dialog.TracksAsync());
            Assert.Equal("35", await dialog.TextAsync("pixels"));

            // Typed for the last row, then the Show box: the columns are shown, and the rows have the number.
            await dialog.TypeNumberAsync("pixels", "50");
            await dialog.ShowAsync(rows: false);
            Assert.Equal(["Column1 Absolute 90", "Column2 Percent 100.00%"], await dialog.TracksAsync());
            await dialog.TypeNumberAsync("pixels", "120");
            await dialog.ShowAsync(rows: true);
            Assert.Equal(["Row1 Absolute 44", "Row2 Percent 100.00%", "Row3 Absolute 50"], await dialog.TracksAsync());
            await dialog.ShowAsync(rows: false);
            Assert.Equal(["Column1 Absolute 120", "Column2 Percent 100.00%"], await dialog.TracksAsync());

            // Typed, then OK by the Enter key: the number counts.
            await dialog.ClickTrackAsync(0);
            await dialog.TypeNumberAsync("pixels", "130");
            await dialog.KeyAsync("Enter");
            Assert.True(await ClosedAsync(client));
            Assert.Equal(["Absolute 130", "Percent 100"], Styles(documentId, Table, "ColumnStyles"));
            Assert.Equal(["Absolute 44", "Percent 100", "Absolute 50"], Styles(documentId, Table, "RowStyles"));
        }
    }

    /// <summary>
    ///  The release of the key that ended the dialog (Enter, its OK) is not refused when it comes after the editor is
    ///  gone: the page sends the release of every key it pressed, and whether it is read before the dialog's end was a
    ///  race (lost on a busy CI runner by the two tests above that press Enter). Here it is read after, always.
    /// </summary>
    [Fact]
    public async Task TheReleaseOfTheKeyThatEndedTheDialog_IsNotRefused()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            Dialog dialog = await OpenDialogAsync(client, documentId, Table);
            object modifiers = new { ctrl = false, shift = false, alt = false, meta = false };
            client.Notifications.Clear();
            await CallAsync(client, "input/key", new { documentId = dialog.EditorId, kind = "down", key = "Enter", code = "Enter", modifiers });
            Assert.False(await ClosedAsync(client));
            await CallAsync(client, "input/key", new { documentId = dialog.EditorId, kind = "up", key = "Enter", code = "Enter", modifiers });

            // A press is still refused: the editor is gone.
            await RefusedAsync(client, "input/key", new { documentId = dialog.EditorId, kind = "down", key = "Enter", code = "Enter", modifiers });
        }
    }

    /// <summary>
    ///  A change of the form from the surface while the dialog is open (a track's menu) is refused: the dialog holds the
    ///  form until it closes. The dialog goes on, and the same change is taken once it was cancelled.
    /// </summary>
    [Fact]
    public async Task AChangeFromTheSurface_IsRefused_WhileTheDialogIsOpen()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { Table } });
            Dialog dialog = await OpenDialogAsync(client, documentId, Table, rows: true);
            await dialog.ClickTrackAsync(2);
            await dialog.ClickAsync("delete");

            string adornerId = $"{Table}:column:0";
            JsonElement top = Assert.Single((await CallAsync(client, "adorner/menu", new { documentId, adornerId })).GetProperty("items").EnumerateArray());
            string itemId = top.GetProperty("items").EnumerateArray().First(i => i.GetProperty("label").GetString() == "Insert Column Before").GetProperty("id").GetString()!;
            string original = Text(documentId);
            JsonElement refused = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9001, method = "adorner/menuInvoke", @params = new { documentId, adornerId, itemId } }));
            Assert.Equal(RpcErrorCodes.DocumentReadOnly, refused.GetProperty("error").GetProperty("code").GetInt32());
            Assert.Equal(original, Text(documentId));

            await dialog.ClickAsync("cancel");
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));

            // One undo step then: the menu's. The dialog left none.
            await CallAsync(client, "adorner/menuInvoke", new { documentId, adornerId, itemId });
            Assert.Contains("this.tableLayoutPanel1.ColumnCount = 3;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(3, Styles(documentId, Table, "RowStyles").Length);
            await CallAsync(client, "undo", new { documentId });
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>
    ///  OK is applied only to the table the dialog was opened on: when the table is another by then (here changed in
    ///  place under the open dialog, with the same counts and a style that differs, then with a column more), OK is
    ///  refused before anything is changed, and the reason is a problem of the document.
    /// </summary>
    [Fact]
    public async Task ATableThatIsNotWhatTheDialogOpenedOn_RefusesOk()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            foreach (bool counts in (bool[])[false, true])
            {
                Dialog dialog = await OpenDialogAsync(client, documentId, Table, rows: true);
                await dialog.ClickTrackAsync(2);
                await dialog.ClickAsync("delete");
                await Core.Platform.UiThread.Current.InvokeAsync(() =>
                {
                    TableLayoutPanel table = (TableLayoutPanel)_server.Documents.Find(documentId)!.File!.Design!.Find(Table)!;
                    if (counts)
                    {
                        table.ColumnCount++;
                    }
                    else
                    {
                        table.ColumnStyles[0].Width++;
                    }
                });

                client.Notifications.Clear();
                await dialog.ClickAsync("ok");
                Assert.False(await ClosedAsync(client));
                Assert.Equal(original, Text(documentId));
                Assert.DoesNotContain(client.Notifications, n => n.GetProperty("method").GetString() == "document/sourceChanged");
                Assert.Equal("The rows, columns or cells of tableLayoutPanel1 were changed while the Column and Row Styles dialog was open: what the dialog did was not applied. Open the dialog again.", Said(client));

                // Nothing of the dialog was applied: the last row and its button are there.
                Assert.Equal((3, 5), await Core.Platform.UiThread.Current.InvokeAsync(() =>
                {
                    TableLayoutPanel table = (TableLayoutPanel)_server.Documents.Find(documentId)!.File!.Design!.Find(Table)!;
                    return (table.RowCount, table.Controls.Count);
                }));
                Assert.False(await CanUndoAsync(client, documentId));
            }
        }
    }

    /// <summary>
    ///  The design's IUIService, as a designer's callback finds it: it takes a request for the editor of a designed
    ///  table's styles and of nothing else, gives the dialog font and the highlight color, keeps messages for the
    ///  host to report, and refuses what cannot be done from inside a callback.
    /// </summary>
    [Fact]
    public async Task TheDesignsUiService_AnswersWhatACallbackCanAsk()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                TableLayoutPanel table = (TableLayoutPanel)_server.Documents.Find(documentId)!.File!.Design!.Find(Table)!;
                System.Windows.Forms.Design.IUIService service = Assert.IsAssignableFrom<System.Windows.Forms.Design.IUIService>(table.Site!.GetService(typeof(System.Windows.Forms.Design.IUIService)));
                DesignUi ui = Assert.IsType<DesignUi>(service);
                Assert.IsType<Font>(service.Styles["DialogFont"]);
                Assert.IsType<Color>(service.Styles["HighlightColor"]);

                Assert.True(service.CanShowComponentEditor(table.RowStyles));
                Assert.False(service.CanShowComponentEditor(table));
                Assert.False(service.ShowComponentEditor(new TableLayoutPanel().ColumnStyles, table));
                Assert.Null(ui.TakeRequest());
                Assert.True(service.ShowComponentEditor(table.RowStyles, table));
                Assert.True(service.ShowComponentEditor(table.ColumnStyles, table));
                Assert.Equal((Table, "ColumnStyles"), ui.TakeRequest());
                Assert.Null(ui.TakeRequest());

                service.ShowMessage("One.");
                service.ShowMessage("Two.", "Caption");
                Assert.Equal(DialogResult.OK, service.ShowMessage("Three.", "Caption", MessageBoxButtons.OK));
                service.ShowError("Four.");
                service.ShowError(new InvalidOperationException("Five."));
                service.ShowError(new InvalidOperationException("Six."), "Failed");
                service.ShowMessage("");
                Assert.Equal(["info One.", "info Caption: Two.", "info Caption: Three.", "warning Four.", "warning Five.", "warning Failed (Six.)"],
                    ui.TakeMessages().Select(m => $"{m.Severity.ToString().ToLowerInvariant()} {m.Message}"));
                Assert.Empty(ui.TakeMessages());

                Assert.Throws<NotSupportedException>(() => service.ShowMessage("Sure?", "Caption", MessageBoxButtons.YesNo));
                using Form form = new();
                Assert.Throws<NotSupportedException>(() => service.ShowDialog(form));
                Assert.Throws<NotSupportedException>(() => service.GetDialogOwnerWindow());
                Assert.False(service.ShowToolWindow(Guid.NewGuid()));
                service.SetUIDirty();
            });
        }
    }

    /// <summary>
    ///  A control that covers several columns stays when one of them is deleted (it loses one from its span), and the
    ///  dialog does not count it among the controls that go: saveButton over both columns of the last
    ///  row, the first column deleted with its two labels.
    /// </summary>
    [Fact]
    public async Task AControlThatSpansADeletedColumn_Stays_AndIsNotCounted()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string spanning = Text(documentId)
                .Replace("this.tableLayoutPanel1.Controls.Add(this.saveButton, 1, 2);", "this.tableLayoutPanel1.Controls.Add(this.saveButton, 0, 2);", StringComparison.Ordinal)
                .Replace("this.tableLayoutPanel1.SetColumnSpan(this.saveButton, 1);", "this.tableLayoutPanel1.SetColumnSpan(this.saveButton, 2);", StringComparison.Ordinal);
            await CallAsync(client, "document/reload", new { documentId, path = Path.Combine(_sample.Directory, "LayoutGridForm.Designer.cs"), text = spanning });
            Assert.Contains("SetColumnSpan(this.saveButton, 2);", Text(documentId), StringComparison.Ordinal);

            Dialog dialog = await OpenDialogAsync(client, documentId, Table);
            await dialog.ClickAsync("delete");
            Assert.Equal(["Column1 Percent 100.00%"], await dialog.TracksAsync());
            Assert.False(await dialog.EnabledAsync("delete"));
            Assert.Equal("2 controls are in deleted rows or columns: OK deletes them too.", await dialog.TextAsync("going"));

            // A column put back before the one left does not bring the deleted one back: the labels still go.
            await dialog.ClickAsync("insert");
            Assert.Equal(["Column1 Absolute 20", "Column2 Percent 100.00%"], await dialog.TracksAsync());
            Assert.Equal("2 controls are in deleted rows or columns: OK deletes them too.", await dialog.TextAsync("going"));
            await dialog.ClickAsync("delete");
            Assert.Equal(["Column1 Percent 100.00%"], await dialog.TracksAsync());

            await dialog.ClickAsync("ok");
            Assert.True(await ClosedAsync(client));
            string text = Text(documentId);
            Assert.Equal(["nameTextBox, 0, 0", "notesTextBox, 0, 1", "saveButton, 0, 2"], Cells(documentId, Table));
            Assert.Equal(["Percent 100"], Styles(documentId, Table, "ColumnStyles"));
            Assert.Contains("this.tableLayoutPanel1.ColumnCount = 1;", text, StringComparison.Ordinal);
            Assert.DoesNotContain("SetColumnSpan(this.saveButton", text, StringComparison.Ordinal);
            Assert.DoesNotContain("nameLabel", text, StringComparison.Ordinal);
            Assert.DoesNotContain("notesLabel", text, StringComparison.Ordinal);
            Assert.Contains("this.saveButton.Text = \"Save\";", text, StringComparison.Ordinal);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(spanning, Text(documentId));
        }
    }

    /// <summary>
    ///  A track's menu ends with Edit Rows and Columns...: the item writes nothing, and the dialog opens in the
    ///  designer's page (editor/shown, as a tool window's dialogs do) on the axis of the track. What the dialog
    ///  then does is its own undo step.
    /// </summary>
    [Fact]
    public async Task ATracksMenu_OpensTheDialog_OnItsAxis()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            foreach ((string adornerId, string property, string axis) in ((string, string, string)[])[($"{Table}:row:1", "RowStyles", "Rows"), ($"{Table}:column:0", "ColumnStyles", "Columns")])
            {
                await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { Table } });
                JsonElement top = Assert.Single((await CallAsync(client, "adorner/menu", new { documentId, adornerId })).GetProperty("items").EnumerateArray());
                JsonElement[] items = [.. top.GetProperty("items").EnumerateArray()];
                Assert.Equal("Edit Rows and Columns...", items[^1].GetProperty("label").GetString());
                Assert.True(items[^2].GetProperty("separator").GetBoolean());

                client.Notifications.Clear();
                await CallAsync(client, "adorner/menuInvoke", new { documentId, adornerId, itemId = items[^1].GetProperty("id").GetString() });
                JsonElement shown = Params(await client.WaitForNotificationAsync("editor/shown"));
                Assert.Equal((documentId, Table, property), (shown.GetProperty("documentId").GetInt32(), shown.GetProperty("componentId").GetString(), shown.GetProperty("property").GetString()));
                Assert.DoesNotContain(client.Notifications, n => n.GetProperty("method").GetString() == "document/sourceChanged");
                Assert.Equal(original, Text(documentId));

                Dialog dialog = await DialogAsync(client, shown.GetProperty("size"), shown.GetProperty("editorDocumentId").GetInt32());
                Assert.Equal(axis, await dialog.TextAsync("axis"));
                if (axis == "Rows")
                {
                    await dialog.ClickAsync("cancel");
                    Assert.False(await ClosedAsync(client));
                    Assert.False(await CanUndoAsync(client, documentId));
                    continue;
                }

                await dialog.TypeNumberAsync("pixels", "120");
                await dialog.ClickAsync("ok");
                Assert.True(await ClosedAsync(client));
                Assert.Equal(["Absolute 120", "Percent 100"], Styles(documentId, Table, "ColumnStyles"));
                await CallAsync(client, "undo", new { documentId });
                Assert.Equal(original, Text(documentId));
            }
        }
    }

    /// <summary>
    ///  a Localizable form's table takes its rows, columns and cells from the .resx, where the dialog's
    ///  changes could not be written. The dialog does not open, from the grid or from a track's menu: the request is
    ///  refused with the reason, and nothing changes.
    /// </summary>
    [Fact]
    public async Task ALocalizableFormsTable_HasNoDialog()
    {
        string resx = Path.Combine(_sample.Directory, "LocalizedForm.resx");
        await File.WriteAllTextAsync(resx, (await File.ReadAllTextAsync(resx)).Replace("</root>",
            "  <data name=\"layoutTable.LayoutSettings\" type=\"System.Windows.Forms.TableLayoutSettings, System.Windows.Forms\">\n"
            + "    <value>&lt;?xml version=\"1.0\" encoding=\"utf-16\"?&gt;&lt;TableLayoutSettings&gt;&lt;Controls&gt;&lt;Control Name=\"greetingLabel\" Row=\"0\" RowSpan=\"1\" Column=\"0\" ColumnSpan=\"1\" /&gt;"
            + "&lt;Control Name=\"helloButton\" Row=\"0\" RowSpan=\"1\" Column=\"1\" ColumnSpan=\"1\" /&gt;&lt;/Controls&gt;&lt;Columns Styles=\"AutoSize,0,AutoSize,0\" /&gt;&lt;Rows Styles=\"AutoSize,0\" /&gt;&lt;/TableLayoutSettings&gt;</value>\n"
            + "  </data>\n</root>", StringComparison.Ordinal));
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            string localized = Text(documentId)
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
                    "        private System.Windows.Forms.Button helloButton;\n        private System.Windows.Forms.TableLayoutPanel layoutTable;\n", StringComparison.Ordinal);
            await CallAsync(client, "document/reload", new { documentId, path = Path.Combine(_sample.Directory, "LocalizedForm.Designer.cs"), text = localized });
            Assert.Equal(localized, Text(documentId));
            Assert.Contains("this.layoutTable.Controls.Add(this.helloButton, 1, 0);", localized, StringComparison.Ordinal);

            const string Reason = "layoutTable keeps its rows, columns and cells in the form's .resx (layoutTable.LayoutSettings; the form is Localizable): they cannot be edited here yet.";
            JsonElement error = await RefusedAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "layoutTable" }, name = "ColumnStyles" });
            Assert.Equal((-32602, Reason), (error.GetProperty("code").GetInt32(), error.GetProperty("message").GetString()));

            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "layoutTable" } });
            JsonElement top = Assert.Single((await CallAsync(client, "adorner/menu", new { documentId, adornerId = "layoutTable:column:0" })).GetProperty("items").EnumerateArray());
            string itemId = top.GetProperty("items").EnumerateArray().Last().GetProperty("id").GetString()!;
            error = await RefusedAsync(client, "adorner/menuInvoke", new { documentId, adornerId = "layoutTable:column:0", itemId });
            Assert.Equal(Reason, error.GetProperty("message").GetString());
            Assert.Equal(localized, Text(documentId));
            Assert.Empty(await Core.Platform.UiThread.Current.InvokeAsync(() => Application.OpenForms.OfType<TableStylesDialog>().ToArray()));
        }
    }
}
