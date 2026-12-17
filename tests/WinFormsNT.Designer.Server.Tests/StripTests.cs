// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>What the strips' test classes share: calls with their notifications, the adorners and menus sent.</summary>
public abstract class StripTestBase : FormServerTests
{
    private int _errorId = 9700;

    /// <summary>Calls, and returns the result with the notifications the call sent (all of them arrive before its answer).</summary>
    private protected async Task<(JsonElement Result, List<JsonElement> Notifications)> NotifiedAsync(TestClient client, string method, object parameters)
    {
        client.Notifications.Clear();
        JsonElement result = await CallAsync(client, method, parameters);
        return (result, [.. client.Notifications]);
    }

    private protected async Task<JsonElement> RefusedAsync(TestClient client, string method, object parameters)
    {
        JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++_errorId, method, @params = parameters }));
        Assert.True(response.TryGetProperty("error", out JsonElement error), $"{method} was not refused: {response}");
        return error;
    }

    private protected static bool Has(IEnumerable<JsonElement> notifications, string method) => notifications.Any(n => n.GetProperty("method").GetString() == method);

    private protected static JsonElement Last(IEnumerable<JsonElement> notifications, string method) => Params(notifications.Last(n => n.GetProperty("method").GetString() == method));

    private protected static Dictionary<string, JsonElement> Adorners(IEnumerable<JsonElement> notifications)
        => Last(notifications, "glyphs/update").TryGetProperty("adorners", out JsonElement adorners) ? adorners.EnumerateArray().ToDictionary(a => a.GetProperty("id").GetString()!) : [];

    private protected static string[] Selection(IEnumerable<JsonElement> notifications)
        => [.. Last(notifications, "selection/changed").GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()!)];

    private protected static (double X, double Y, double W, double H) Border(IEnumerable<JsonElement> notifications, string id)
        => Rect(Last(notifications, "glyphs/update").GetProperty("glyphs").EnumerateArray().First(g => g.GetProperty("id").GetString() == id + ":border"));

    private protected static (double X, double Y, double W, double H) Popup(IEnumerable<JsonElement> notifications, int index = 0)
    {
        JsonElement b = Last(notifications, "surface/popups").GetProperty("popups")[index].GetProperty("bounds");
        return (b.GetProperty("x").GetDouble(), b.GetProperty("y").GetDouble(), b.GetProperty("width").GetDouble(), b.GetProperty("height").GetDouble());
    }

    private protected async Task<List<JsonElement>> SelectedAsync(TestClient client, int documentId, params string[] ids)
        => (await NotifiedAsync(client, "selection/set", new { documentId, componentIds = ids })).Notifications;

    private protected Task<(JsonElement Result, List<JsonElement> Notifications)> EnteredAsync(TestClient client, int documentId, string adornerId, string text, string key)
        => NotifiedAsync(client, "adorner/text", new { documentId, adornerId, text, key });

    private protected async Task<bool> CanUndoAsync(TestClient client, int documentId)
        => (await CallAsync(client, "command/status", new { documentId })).GetProperty("states").EnumerateArray().First(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean();

    private protected static string? EditNext(JsonElement result) => result.TryGetProperty("editNext", out JsonElement next) ? next.GetString() : null;

    /// <summary>The labels of an adorner's menu, a sub-menu's in brackets after its own, a separator as "-", a checked item with a mark.</summary>
    private protected static string[] Labels(JsonElement items) => [.. items.EnumerateArray().Select(i => i.GetProperty("separator").GetBoolean() ? "-"
        : (i.GetProperty("checked").GetBoolean() ? "*" : "") + i.GetProperty("label").GetString() + (i.TryGetProperty("items", out JsonElement sub) && sub.ValueKind == JsonValueKind.Array ? "[" + string.Join(",", Labels(sub)) + "]" : ""))];

    private protected async Task<JsonElement> MenuAsync(TestClient client, int documentId, string adornerId)
        => (await CallAsync(client, "adorner/menu", new { documentId, adornerId })).GetProperty("items");

    /// <summary>Runs the item of an adorner's menu with the labels given (the way into a sub-menu).</summary>
    private protected async Task<List<JsonElement>> ChosenAsync(TestClient client, int documentId, string adornerId, params string[] labels)
    {
        JsonElement items = await MenuAsync(client, documentId, adornerId);
        JsonElement item = default;
        foreach (string label in labels)
        {
            item = items.EnumerateArray().First(i => i.GetProperty("label").GetString() == label);
            items = item.TryGetProperty("items", out JsonElement sub) ? sub : default;
        }

        return (await NotifiedAsync(client, "adorner/menuInvoke", new { documentId, adornerId, itemId = item.GetProperty("id").GetString() })).Notifications;
    }

    /// <summary>
    ///  What the drag of one component finds at a point, as the page finds it: the drop target (the smallest
    ///  that holds the point, the last of those of one size), and the first of its slots whose area holds the point.
    /// </summary>
    private protected sealed record Drop(string Session, string? Target, int? Slot, (double X, double Y, double W, double H)? Mark, JsonElement Package);

    private protected static (double X, double Y, double W, double H) Box(JsonElement r)
        => (r.GetProperty("x").GetDouble(), r.GetProperty("y").GetDouble(), r.GetProperty("width").GetDouble(), r.GetProperty("height").GetDouble());

    private static bool Holds((double X, double Y, double W, double H) r, double x, double y) => x >= r.X && x < r.X + r.W && y >= r.Y && y < r.Y + r.H;

    /// <summary>Begins the drag of a component and looks at a point: the session stays open.</summary>
    private protected async Task<Drop> DragOverAsync(TestClient client, int documentId, string item, double x, double y)
    {
        JsonElement package = await CallAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { item }, pointer = new { x, y } });
        JsonElement? target = null;
        double area = double.PositiveInfinity;
        foreach (JsonElement t in package.GetProperty("dropTargets").EnumerateArray())
        {
            var b = Box(t.GetProperty("bounds"));
            if (t.GetProperty("acceptsChildren").GetBoolean() && Holds(b, x, y) && b.W * b.H <= area)
            {
                (target, area) = (t, b.W * b.H);
            }
        }

        JsonElement? slot = target is { } found && found.TryGetProperty("slots", out JsonElement slots) && slots.ValueKind == JsonValueKind.Array
            ? slots.EnumerateArray().Cast<JsonElement?>().FirstOrDefault(sl => Holds(Box(sl!.Value.GetProperty("area")), x, y))
            : null;
        return new Drop(package.GetProperty("sessionId").GetString()!, target?.GetProperty("componentId").GetString(), slot?.GetProperty("index").GetInt32(),
            slot is { } s ? Box(s.GetProperty("mark")) : null, package);
    }

    /// <summary>The parameters of the commit of a drag at a point, as the page sends them: the target under it and the slot, when there are any.</summary>
    private protected static Dictionary<string, object?> Commit(Drop drop, string item, double x, double y)
    {
        Dictionary<string, object?> commit = new()
        {
            ["sessionId"] = drop.Session,
            ["bounds"] = new[] { new { componentId = item, bounds = new { x, y, width = 10, height = 10 } } },
        };
        if (drop.Target is not null)
        {
            commit["targetParentId"] = drop.Target;
        }

        if (drop.Slot is { } index)
        {
            commit["slot"] = new { targetId = drop.Target, index };
        }

        return commit;
    }

    /// <summary>Drags a component to a point and drops it there, as the page does: with the slot under the point, when there is one.</summary>
    private protected async Task<(Drop Drop, List<JsonElement> Notifications)> DroppedAsync(TestClient client, int documentId, string item, double x, double y)
    {
        Drop drop = await DragOverAsync(client, documentId, item, x, y);
        (_, List<JsonElement> notifications) = await NotifiedAsync(client, "drag/commit", Commit(drop, item, x, y));
        return (drop, notifications);
    }

    /// <summary>The slots a drag's package has for a target: each one's area and mark.</summary>
    private protected static ((double X, double Y, double W, double H) Area, (double X, double Y, double W, double H) Mark)[] Slots(JsonElement package, string target)
    {
        JsonElement found = package.GetProperty("dropTargets").EnumerateArray().First(t => t.GetProperty("componentId").GetString() == target);
        return found.TryGetProperty("slots", out JsonElement slots) && slots.ValueKind == JsonValueKind.Array
            ? [.. slots.EnumerateArray().Select(sl => (Box(sl.GetProperty("area")), Box(sl.GetProperty("mark"))))]
            : [];
    }

    /// <summary>The form's .resx as the server has it now.</summary>
    private protected string? Resx(int documentId) => _server.Documents.Find(documentId)!.File!.ResxText;

    /// <summary>The messages of the last <c>diagnostics/update</c> among the notifications (none when there is none).</summary>
    private protected static string[] Messages(IEnumerable<JsonElement> notifications)
        => [.. notifications.Where(n => n.GetProperty("method").GetString() == "diagnostics/update").TakeLast(1).SelectMany(n => Params(n).GetProperty("diagnostics").EnumerateArray()).Select(d => d.GetProperty("message").GetString()!)];

    /// <summary>The document's text with lines added after the lines given (the first of each pair), reloaded as an IDE sends a changed file.</summary>
    private protected async Task ReloadWithAsync(TestClient client, int documentId, string file, params (string After, string Added)[] changes)
    {
        string text = Text(documentId);
        string nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        foreach ((string after, string added) in changes)
        {
            Assert.Contains(after, text, StringComparison.Ordinal);
            text = text.Replace(after, after + nl + added.ReplaceLineEndings(nl), StringComparison.Ordinal);
        }

        await CallAsync(client, "document/reload", new { documentId, path = Path.Combine(_sample.Directory, file), text });
    }
}

/// <summary>
///  Phase 8.4: strips. EditorForm: menuStrip1 (fileMenu with open, save, a separator, exit), toolStrip1 (newButton,
///  boldButton), statusStrip1 (statusLabel), editorTextBox. Menus and strips edited in place:
///  "Type Here", captions, the kind of item, items dragged to another place, an item's menu and the
///  standard items.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class StripTests : StripTestBase
{
    private async Task<(double X, double Y, double W, double H)> BorderAsync(TestClient client, int documentId, string id)
        => Rect(Array.Find(await SelectAsync(client, documentId, id), g => g.GetProperty("kind").GetString() == "selectionBorder"));

    [Fact]
    public async Task AClickOnAStripItem_SelectsTheItem_WithoutHandles()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            (double x, double y, _, _) = await BorderAsync(client, documentId, "toolStrip1");
            Assert.Equal("newButton", await HitAsync(client, documentId, x + 20, y + 12));
            JsonElement[] glyphs = await SelectAsync(client, documentId, "newButton");
            Assert.Contains(glyphs, g => g.GetProperty("kind").GetString() == "selectionBorder" && g.GetProperty("componentId").GetString() == "newButton");
            Assert.DoesNotContain(glyphs, g => g.GetProperty("kind").GetString() == "grabHandle");

            (double mx, double my, _, _) = await BorderAsync(client, documentId, "menuStrip1");
            Assert.Equal("fileMenu", await HitAsync(client, documentId, mx + 15, my + 12));
        }
    }

    /// <summary>The menu strip's smart tag adds a menu item: a component with Name, Size and Text, last in the AddRange (golden file).</summary>
    [Fact]
    public async Task AddMenuItem_WritesTheItem_AndTheStripsAddRange()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = "menuStrip1" })).GetProperty("items").EnumerateArray()];
            Assert.Equal(["Add Menu Item", "Insert Standard Items", "RenderMode", "Dock", "GripStyle", "Edit Items"], items.Select(i => i.GetProperty("displayName").GetString()));
            await CallAsync(client, "action/invoke", new { documentId, componentId = "menuStrip1", actionId = items[0].GetProperty("id").GetString() });
            await AssertGoldenAsync("Strip_AddMenuItem", documentId);
        }
    }

    /// <summary>An item's Text from the grid, and Delete of another item (out of the AddRange, with its field and section) (golden file).</summary>
    [Fact]
    public async Task AnItemIsEditedInTheGrid_AndDeleted()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            await SelectAsync(client, documentId, "boldButton");
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "newButton" }, name = "Text", value = "Create" });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.delete" });
            await AssertGoldenAsync("Strip_EditAndDelete", documentId);
        }
    }

    // In-place editing.

    /// <summary>
    ///  The entries of a strip: "Type Here" after its last item with the drop-down button at its end, offered while
    ///  the strip or one of its items is selected; a selected item's caption over it; under an open menu the menu's
    ///  own entry, and beside a selected item without a menu the entry of the menu it could have.
    /// </summary>
    [Fact]
    public async Task TheEntriesOfAStrip_AreOfferedWithTheSelection()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("EditorForm");
        await using (client)
        {
            Assert.Empty(Adorners(await SelectedAsync(client, documentId, root)));

            // The strip selected: its "Type Here" after File, as high as File, and the button at its end; a character
            // typed starts the entry. The item fileMenu is not selected: it has no caption entry, but the entry of
            // nothing else either (it has a menu, which is not open).
            List<JsonElement> notified = await SelectedAsync(client, documentId, "menuStrip1");
            Dictionary<string, JsonElement> adorners = Adorners(notified);
            Assert.Equal(["menuStrip1:kind", "menuStrip1:new"], adorners.Keys.Order(StringComparer.Ordinal));
            (double sx, double sy, _, _) = Border(notified, "menuStrip1");
            List<JsonElement> fileSelected = await SelectedAsync(client, documentId, "fileMenu");
            (double fx, double fy, double fw, double fh) = Border(fileSelected, "fileMenu");
            JsonElement entry = adorners["menuStrip1:new"];
            Assert.Equal(("menuStrip1", "text", "placeholder", "text"), (entry.GetProperty("componentId").GetString(), entry.GetProperty("kind").GetString(), entry.GetProperty("look").GetString(), entry.GetProperty("cursor").GetString()));
            Assert.Equal((fx + fw + 2, fy, 84, fh), Rect(entry));
            Assert.Equal(("", "Type Here"), (entry.GetProperty("text").GetProperty("value").GetString(), entry.GetProperty("text").GetProperty("placeholder").GetString()));
            Assert.Equal(["click", "typing"], entry.GetProperty("text").GetProperty("activation").EnumerateArray().Select(a => a.GetString()));
            JsonElement kind = adorners["menuStrip1:kind"];
            Assert.Equal(("click", "button", "dropDown", true), (kind.GetProperty("kind").GetString(), kind.GetProperty("look").GetString(), kind.GetProperty("click").GetProperty("icon").GetString(), kind.GetProperty("hasMenu").GetBoolean()));
            Assert.Equal((fx + fw + 2 + 84, fy, 16, fh), Rect(kind));
            Assert.True(sx <= fx && sy <= fy);

            // File selected: its menu is open; its caption lies over it and names the item as its component; the
            // menu's entry lies under the menu, as wide as it, and is opened by a click only.
            notified = fileSelected;
            adorners = Adorners(notified);
            Assert.Equal(["menuStrip1:kind", "menuStrip1:kind:fileMenu", "menuStrip1:new", "menuStrip1:new:fileMenu", "menuStrip1:text:fileMenu"],
                adorners.Keys.Where(k => !k.StartsWith("menuStrip1:move:", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
            JsonElement caption = adorners["menuStrip1:text:fileMenu"];
            Assert.Equal(("fileMenu", "text", "none"), (caption.GetProperty("componentId").GetString(), caption.GetProperty("kind").GetString(), caption.GetProperty("look").GetString()));
            Assert.Equal((fx, fy, fw, fh), Rect(caption));
            Assert.Equal("&File", caption.GetProperty("text").GetProperty("value").GetString());
            Assert.Equal(["clickWhenSelected", "typing"], caption.GetProperty("text").GetProperty("activation").EnumerateArray().Select(a => a.GetString()));
            (double px, double py, double pw, double ph) = Popup(notified);
            JsonElement inMenu = adorners["menuStrip1:new:fileMenu"];
            Assert.Equal("fileMenu", inMenu.GetProperty("componentId").GetString());
            Assert.Equal((px, py + ph, pw - 16, 22), Rect(inMenu));
            Assert.Equal(["click"], inMenu.GetProperty("text").GetProperty("activation").EnumerateArray().Select(a => a.GetString()));
            Assert.Equal((px + pw - 16, py + ph, 16, 22), Rect(adorners["menuStrip1:kind:fileMenu"]));

            // An item of the menu selected: its caption, in the menu; the menu's entry stays; beside the item, the
            // entry of the menu it does not have yet. A separator has no caption to type.
            notified = await SelectedAsync(client, documentId, "saveMenuItem");
            adorners = Adorners(notified);
            (double ix, double iy, double iw, double ih) = Border(notified, "saveMenuItem");
            Assert.Equal((ix, iy, iw, ih), Rect(adorners["menuStrip1:text:saveMenuItem"]));
            Assert.Equal("saveMenuItem", adorners["menuStrip1:text:saveMenuItem"].GetProperty("componentId").GetString());
            Assert.Contains("menuStrip1:new:fileMenu", adorners.Keys);
            Assert.Equal((px + pw, iy, 84, 22), Rect(adorners["menuStrip1:new:saveMenuItem"]));
            Assert.Equal("saveMenuItem", adorners["menuStrip1:new:saveMenuItem"].GetProperty("componentId").GetString());
            Assert.DoesNotContain("menuStrip1:text:openMenuItem", adorners.Keys);
            adorners = Adorners(await SelectedAsync(client, documentId, "separator1"));
            Assert.DoesNotContain("menuStrip1:text:separator1", adorners.Keys);
            Assert.DoesNotContain("menuStrip1:new:separator1", adorners.Keys);

            // A button of the tool strip: its caption, the strip's entry; a button has no menu of its own.
            adorners = Adorners(await SelectedAsync(client, documentId, "boldButton"));
            Assert.Equal(["toolStrip1:kind", "toolStrip1:new", "toolStrip1:text:boldButton"], adorners.Keys.Where(k => !k.StartsWith("toolStrip1:move:", StringComparison.Ordinal)).Order(StringComparer.Ordinal));

            // The kinds each level takes.
            Assert.Equal(["Button", "Label", "SplitButton", "DropDownButton", "Separator", "ComboBox", "TextBox", "ProgressBar"], Labels(await MenuAsync(client, documentId, "toolStrip1:kind")));
            await SelectedAsync(client, documentId, "statusLabel");
            Assert.Equal(["StatusLabel", "ProgressBar", "DropDownButton", "SplitButton"], Labels(await MenuAsync(client, documentId, "statusStrip1:kind")));
            await SelectedAsync(client, documentId, "openMenuItem");
            Assert.Equal(["MenuItem", "ComboBox", "TextBox"], Labels(await MenuAsync(client, documentId, "menuStrip1:kind")));
            Assert.Equal(["MenuItem", "ComboBox", "Separator", "TextBox"], Labels(await MenuAsync(client, documentId, "menuStrip1:kind:fileMenu")));
            Assert.Equal(["MenuItem", "ComboBox", "Separator", "TextBox"], Labels(await MenuAsync(client, documentId, "menuStrip1:kind:openMenuItem")));
        }
    }

    /// <summary>
    ///  A menu typed from nothing: "&amp;Edit" in the strip's entry adds a top-level item named after its text and goes
    ///  on, with Enter, to that item's own menu; "Undo" there is its first item (the menu's AddRange is created), and
    ///  Enter stays in that menu; "-" is a separator. One undo per entry (golden files).
    /// </summary>
    [Fact]
    public async Task TypeHere_AddsATopLevelItem_ItsFirstMenuItem_AndASeparator()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "menuStrip1");

            (JsonElement result, List<JsonElement> notified) = await EnteredAsync(client, documentId, "menuStrip1:new", "&Edit", "enter");
            await AssertGoldenAsync("Strip_TypeHereTopLevel", documentId);
            Assert.Single(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");
            Assert.Equal(["editToolStripMenuItem"], Selection(notified));
            Assert.Equal("menuStrip1:new:editToolStripMenuItem", EditNext(result));

            // The entry of the new item's menu lies under it; the strip's own has moved on to the right.
            Dictionary<string, JsonElement> adorners = Adorners(notified);
            (double x, double y, double w, double h) = Border(notified, "editToolStripMenuItem");
            (_, double stripY, _, double stripH) = Border(await SelectedAsync(client, documentId, "menuStrip1"), "menuStrip1");
            Assert.Equal((x, stripY + stripH, 84, 22), Rect(adorners["menuStrip1:new:editToolStripMenuItem"]));
            Assert.Equal((x + w + 2, y, 84, h), Rect(adorners["menuStrip1:new"]));
            await SelectedAsync(client, documentId, "editToolStripMenuItem");

            (result, notified) = await EnteredAsync(client, documentId, "menuStrip1:new:editToolStripMenuItem", "Undo", "enter");
            await AssertGoldenAsync("Strip_TypeHereSubMenu", documentId);
            Assert.Equal(["undoToolStripMenuItem"], Selection(notified));
            Assert.Equal("menuStrip1:new:editToolStripMenuItem", EditNext(result));

            // The menu is open now, and its entry lies under it.
            (double px, double py, double pw, double ph) = Popup(notified);
            Assert.Equal((px, py + ph, pw - 16, 22), Rect(Adorners(notified)["menuStrip1:new:editToolStripMenuItem"]));

            (result, notified) = await EnteredAsync(client, documentId, "menuStrip1:new:editToolStripMenuItem", "-", "down");
            await AssertGoldenAsync("Strip_TypeHereSeparator", documentId);
            Assert.Equal(["toolStripSeparator1"], Selection(notified));
            Assert.Equal("menuStrip1:new:editToolStripMenuItem", EditNext(result));

            // A text that names an item there is gets the next free name; an entry left empty adds nothing; one that
            // lost the focus adds its item, selects it and opens nothing.
            (result, notified) = await EnteredAsync(client, documentId, "menuStrip1:new:editToolStripMenuItem", "  ", "enter");
            Assert.False(Has(notified, "document/sourceChanged"));
            Assert.Null(EditNext(result));
            (result, notified) = await EnteredAsync(client, documentId, "menuStrip1:new:editToolStripMenuItem", "U&ndo...", "none");
            Assert.Equal(["undoToolStripMenuItem1"], Selection(notified));
            Assert.Null(EditNext(result));
            Assert.Contains("this.undoToolStripMenuItem1.Text = \"U&ndo...\";", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });

            await CallAsync(client, "undo", new { documentId });
            await AssertGoldenAsync("Strip_TypeHereSubMenu", documentId);
            await CallAsync(client, "undo", new { documentId });
            await AssertGoldenAsync("Strip_TypeHereTopLevel", documentId);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>
    ///  The entry under an open menu adds an item of that menu, last; Tab goes on to the new item's own menu. On a tool
    ///  strip a text is a button that shows its text, and Enter stays on the strip; on a status strip a status label
    ///  (golden files).
    /// </summary>
    [Fact]
    public async Task TypeHere_InAnOpenMenu_AndOnAToolStrip_AddsTheKindTheLevelTakes()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "openMenuItem");
            (JsonElement result, List<JsonElement> notified) = await EnteredAsync(client, documentId, "menuStrip1:new:fileMenu", "Save &As...", "tab");
            await AssertGoldenAsync("Strip_TypeHereDropDown", documentId);
            Assert.Equal(["saveAsToolStripMenuItem"], Selection(notified));
            Assert.Equal("menuStrip1:new:saveAsToolStripMenuItem", EditNext(result));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            await SelectedAsync(client, documentId, "toolStrip1");
            (result, notified) = await EnteredAsync(client, documentId, "toolStrip1:new", "Italic", "enter");
            Assert.Equal(["italicToolStripButton"], Selection(notified));
            Assert.Equal("toolStrip1:new", EditNext(result));

            // Its display style is the default one, which shows a text beside an image: nothing is written for it.
            JsonElement style = (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "italicToolStripButton" } })).GetProperty("properties").EnumerateArray()
                .Single(p => p.GetProperty("name").GetString() == "DisplayStyle");
            Assert.Equal(("ImageAndText", true), (style.GetProperty("valueText").GetString(), style.GetProperty("isDefault").GetBoolean()));
            await SelectedAsync(client, documentId, "statusStrip1");
            (result, notified) = await EnteredAsync(client, documentId, "statusStrip1:new", "Line 1", "tab");
            Assert.Equal(["line1ToolStripStatusLabel"], Selection(notified));
            Assert.Equal("statusStrip1:new", EditNext(result));
            await AssertGoldenAsync("Strip_TypeHereToolStrip", documentId);
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>
    ///  A caption typed over its item sets Text (golden file); the key then goes on as in a menu: Enter to the next
    ///  item, whose caption opens (what is typed next goes into it), after the last one to the menu's "Type Here"; the
    ///  up arrow to the item before; from an item of the menu strip, Enter goes into its menu. A caption left as it
    ///  was, emptied, or given "-" writes nothing.
    /// </summary>
    [Fact]
    public async Task ACaptionTypedOnAnItem_SetsItsText_AndTheKeyMovesOn()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "openMenuItem");
            (JsonElement result, List<JsonElement> notified) = await EnteredAsync(client, documentId, "menuStrip1:text:openMenuItem", "&Open File...", "enter");
            await AssertGoldenAsync("Strip_EditCaption", documentId);
            Assert.Single(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");

            // The next item is selected and its caption is the entry to open.
            Assert.Equal(["saveMenuItem"], Selection(notified));
            Assert.Equal("menuStrip1:text:saveMenuItem", EditNext(result));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));

            // Nothing typed: nothing written, the keys still move. The item after Save is a separator: selected, with
            // no caption to open. The up arrow goes back; on the first item it stays.
            await SelectedAsync(client, documentId, "saveMenuItem");
            (result, notified) = await EnteredAsync(client, documentId, "menuStrip1:text:saveMenuItem", "&Save", "tab");
            Assert.False(Has(notified, "document/sourceChanged"));
            Assert.Equal(["separator1"], Selection(notified));
            Assert.Null(EditNext(result));
            await SelectedAsync(client, documentId, "saveMenuItem");
            (result, notified) = await EnteredAsync(client, documentId, "menuStrip1:text:saveMenuItem", "&Save", "up");
            Assert.Equal(["openMenuItem"], Selection(notified));
            Assert.Equal("menuStrip1:text:openMenuItem", EditNext(result));
            (result, notified) = await EnteredAsync(client, documentId, "menuStrip1:text:openMenuItem", "&Open...", "backTab");
            Assert.Equal(["openMenuItem"], Selection(notified));
            Assert.Null(EditNext(result));

            // An emptied caption keeps its text, and "-" does not make a separator of the item: nothing is written.
            foreach (string kept in new[] { "", "  ", "-" })
            {
                (result, notified) = await EnteredAsync(client, documentId, "menuStrip1:text:openMenuItem", kept, "none");
                Assert.False(Has(notified, "document/sourceChanged"));
            }

            // After the last item, the menu's entry is next; the item stays selected.
            await SelectedAsync(client, documentId, "exitMenuItem");
            (result, notified) = await EnteredAsync(client, documentId, "menuStrip1:text:exitMenuItem", "E&xit", "down");
            Assert.Equal("menuStrip1:new:fileMenu", EditNext(result));
            Assert.Equal(["exitMenuItem"], Selection(notified));

            // From the menu strip, Enter goes into the item's menu; Tab to the strip's entry after the last item.
            await SelectedAsync(client, documentId, "fileMenu");
            (result, notified) = await EnteredAsync(client, documentId, "menuStrip1:text:fileMenu", "&File", "enter");
            Assert.Equal(["openMenuItem"], Selection(notified));
            Assert.Equal("menuStrip1:text:openMenuItem", EditNext(result));
            await SelectedAsync(client, documentId, "fileMenu");
            (result, notified) = await EnteredAsync(client, documentId, "menuStrip1:text:fileMenu", "&File", "tab");
            Assert.Equal("menuStrip1:new", EditNext(result));

            // A button of the tool strip: Enter goes on to the next button. Losing the focus moves nothing.
            await SelectedAsync(client, documentId, "newButton");
            (result, notified) = await EnteredAsync(client, documentId, "toolStrip1:text:newButton", "New", "enter");
            Assert.Equal(["boldButton"], Selection(notified));
            Assert.Equal("toolStrip1:text:boldButton", EditNext(result));
            (result, notified) = await EnteredAsync(client, documentId, "toolStrip1:text:boldButton", "Bold", "none");
            Assert.Equal(["boldButton"], Selection(notified));
            Assert.Null(EditNext(result));
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>The drop-down button beside "Type Here" lists the kinds; the one chosen is created last in its level, named as Visual Studio names it, and selected (golden file).</summary>
    [Fact]
    public async Task TheKindMenu_CreatesTheChosenKind()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "openMenuItem");
            List<JsonElement> notified = await ChosenAsync(client, documentId, "menuStrip1:kind:fileMenu", "ComboBox");
            await AssertGoldenAsync("Strip_AddComboBox", documentId);
            Assert.Equal(["toolStripComboBox1"], Selection(notified));

            // A combo box has no caption to type, and no menu of its own to fill.
            Dictionary<string, JsonElement> adorners = Adorners(notified);
            Assert.DoesNotContain("menuStrip1:text:toolStripComboBox1", adorners.Keys);
            Assert.DoesNotContain("menuStrip1:new:toolStripComboBox1", adorners.Keys);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // On the strips: a menu item with its name as its text; a text box; a progress bar on the status strip.
            await SelectedAsync(client, documentId, "menuStrip1");
            Assert.Equal(["toolStripMenuItem1"], Selection(await ChosenAsync(client, documentId, "menuStrip1:kind", "MenuItem")));
            Assert.Contains("this.toolStripMenuItem1.Text = \"toolStripMenuItem1\";", Text(documentId), StringComparison.Ordinal);
            await SelectedAsync(client, documentId, "toolStrip1");
            Assert.Equal(["toolStripTextBox1"], Selection(await ChosenAsync(client, documentId, "toolStrip1:kind", "TextBox")));
            await SelectedAsync(client, documentId, "statusStrip1");
            Assert.Equal(["toolStripProgressBar1"], Selection(await ChosenAsync(client, documentId, "statusStrip1:kind", "ProgressBar")));
            Assert.Contains("                        this.statusLabel,\n                        this.toolStripProgressBar1});", Text(documentId).ReplaceLineEndings("\n"), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>The arrow keys on a selected item go from item to item, into a menu and back; nothing is written.</summary>
    [Fact]
    public async Task TheArrowKeys_OnASelectedItem_GoFromItemToItem()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            string original = Text(documentId);
            async Task<string[]> KeyAsync(string command)
            {
                (_, List<JsonElement> notified) = await NotifiedAsync(client, "command/invoke", new { documentId, commandId = command });
                return Has(notified, "selection/changed") ? Selection(notified) : [];
            }

            await SelectedAsync(client, documentId, "fileMenu");
            Assert.Equal(["openMenuItem"], await KeyAsync("edit.moveDown"));
            Assert.Equal(["saveMenuItem"], await KeyAsync("edit.moveDown"));
            Assert.Equal(["separator1"], await KeyAsync("edit.moveDown"));
            Assert.Equal(["exitMenuItem"], await KeyAsync("edit.moveDown"));
            Assert.Empty(await KeyAsync("edit.moveDown"));
            Assert.Empty(await KeyAsync("edit.moveRight"));
            Assert.Equal(["fileMenu"], await KeyAsync("edit.moveLeft"));
            Assert.Empty(await KeyAsync("edit.moveLeft"));
            Assert.Empty(await KeyAsync("edit.moveUp"));
            await SelectedAsync(client, documentId, "openMenuItem");
            Assert.Equal(["fileMenu"], await KeyAsync("edit.moveUp"));

            await SelectedAsync(client, documentId, "newButton");
            Assert.Equal(["boldButton"], await KeyAsync("edit.moveRight"));
            Assert.Empty(await KeyAsync("edit.moveRight"));
            Assert.Equal(["newButton"], await KeyAsync("edit.moveLeft"));
            Assert.Empty(await KeyAsync("edit.moveDown"));
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>
    ///  An item is dragged along its strip as a component: the strip is the drag's one drop target and offers
    ///  a slot before each other item and after the last, marked by a bar; dropped before another item's middle the
    ///  item goes before it, and the strip's AddRange is written in the new order (golden file); a drop where it is,
    ///  or outside every level, changes nothing. One undo.
    /// </summary>
    [Fact]
    public async Task AnItemDraggedAlongItsStrip_IsWrittenInTheNewOrder()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            string original = Text(documentId);
            var first = Border(await SelectedAsync(client, documentId, "newButton"), "newButton");
            List<JsonElement> selected = await SelectedAsync(client, documentId, "boldButton");
            var second = Border(selected, "boldButton");

            var strip = Border(await SelectedAsync(client, documentId, "toolStrip1"), "toolStrip1");
            selected = await SelectedAsync(client, documentId, "boldButton");

            // No drag adorner: the item is dragged as a component. The strip is the only place it can be dropped on,
            // and offers it two slots: before New (up to New's middle, the bar at New's near edge) and after it (the
            // rest of the strip, the bar at New's far edge). No snap lines, no grid.
            Assert.DoesNotContain(Adorners(selected).Keys, k => k.Contains(":move:", StringComparison.Ordinal));
            Drop over = await DragOverAsync(client, documentId, "boldButton", first.X + 2, first.Y + 5);
            Assert.Equal(["toolStrip1"], over.Package.GetProperty("dropTargets").EnumerateArray().Select(t => t.GetProperty("componentId").GetString()));
            Assert.Equal(strip, Box(over.Package.GetProperty("dropTargets")[0].GetProperty("bounds")));
            Assert.Empty(over.Package.GetProperty("snapLines").EnumerateArray());
            Assert.False(over.Package.GetProperty("grid").GetProperty("snapToGrid").GetBoolean());
            double middle = first.X + Math.Floor(first.W / 2);
            Assert.Equal([
                ((strip.X, strip.Y, middle - strip.X, strip.H), (first.X - 1, first.Y, 2, first.H)),
                ((middle, strip.Y, strip.X + strip.W - middle, strip.H), (first.X + first.W - 1, first.Y, 2, first.H)),
            ], Slots(over.Package, "toolStrip1"));
            Assert.Equal(("toolStrip1", 0), (over.Target, over.Slot!.Value));
            Assert.Equal((first.X - 1, first.Y, 2d, first.H), over.Mark!.Value);
            await CallAsync(client, "drag/cancel", new { sessionId = over.Session });

            // Dropped on its own place, after the first button's middle, or beside the strip: nothing.
            foreach ((double x, double y) in new[] { (second.X + 3, second.Y + 5), (first.X + first.W - 2, first.Y + 5), (second.X, second.Y + 200) })
            {
                (Drop drop, List<JsonElement> none) = await DroppedAsync(client, documentId, "boldButton", x, y);
                Assert.Equal(y > second.Y + 100 ? (int?)null : 1, drop.Slot);
                Assert.False(Has(none, "document/sourceChanged"));
            }

            // A drag does not copy a strip's item: the commit with copy is refused, and the drag stays open.
            over = await DragOverAsync(client, documentId, "boldButton", first.X + 2, first.Y + 5);
            Dictionary<string, object?> copying = Commit(over, "boldButton", first.X + 2, first.Y + 5);
            copying["copy"] = true;
            Assert.Contains("boldButton is moved by a drag, not copied", (await RefusedAsync(client, "drag/commit", copying)).GetProperty("message").GetString(), StringComparison.Ordinal);
            await CallAsync(client, "drag/cancel", new { sessionId = over.Session });

            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));

            // Dropped before the first button's middle: first.
            (_, List<JsonElement> notified) = await DroppedAsync(client, documentId, "boldButton", first.X + 2, first.Y + 5);
            await AssertGoldenAsync("Strip_ReorderTopLevel", documentId);
            Assert.Single(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");
            Assert.Equal(["boldButton"], Selection(await SelectedAsync(client, documentId, "boldButton")));
            Assert.Equal(first.X, Border(await SelectedAsync(client, documentId, "boldButton"), "boldButton").X);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>
    ///  An item is dragged within its menu, and from a menu to the strip it hangs from: both owners' AddRange are
    ///  written (golden files). An item is not dropped into its own menu.
    /// </summary>
    [Fact]
    public async Task AnItemDraggedWithinItsMenu_AndToAnotherLevel_MovesThere()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            string original = Text(documentId);
            var open = Border(await SelectedAsync(client, documentId, "openMenuItem"), "openMenuItem");
            var exit = Border(await SelectedAsync(client, documentId, "exitMenuItem"), "exitMenuItem");

            // Exit dragged: the strip and the open File menu (named by the item that opens it) are the drop targets,
            // each with its slots; in the menu the bar lies across it, at the edge of the item it goes before.
            Drop over = await DragOverAsync(client, documentId, "exitMenuItem", open.X + 20, open.Y + 2);
            Assert.Equal(["menuStrip1", "fileMenu"], over.Package.GetProperty("dropTargets").EnumerateArray().Select(t => t.GetProperty("componentId").GetString()));
            Assert.Equal(2, Slots(over.Package, "menuStrip1").Length);
            Assert.Equal(4, Slots(over.Package, "fileMenu").Length);
            Assert.Equal(("fileMenu", 0), (over.Target, over.Slot!.Value));
            Assert.Equal((open.X, open.Y - 1, open.W, 2d), over.Mark!.Value);
            await CallAsync(client, "drag/cancel", new { sessionId = over.Session });

            // Exit before Open, in the menu.
            await DroppedAsync(client, documentId, "exitMenuItem", open.X + 20, open.Y + 2);
            await AssertGoldenAsync("Strip_ReorderInMenu", documentId);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // Exit onto the menu strip, after File: a top-level item now; the File menu loses it.
            List<JsonElement> selected = await SelectedAsync(client, documentId, "exitMenuItem");
            exit = Border(selected, "exitMenuItem");
            var file = Border(await SelectedAsync(client, documentId, "fileMenu"), "fileMenu");
            await SelectedAsync(client, documentId, "exitMenuItem");
            (_, List<JsonElement> notified) = await DroppedAsync(client, documentId, "exitMenuItem", file.X + file.W + 30, file.Y + 5);
            await AssertGoldenAsync("Strip_MoveBetweenMenus", documentId);
            Assert.Single(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");

            // Where Save is in the File menu, which is open while one of its items is selected.
            var save = Border(await SelectedAsync(client, documentId, "saveMenuItem"), "saveMenuItem");
            var moved = Border(await SelectedAsync(client, documentId, "exitMenuItem"), "exitMenuItem");

            // With Exit selected on the strip the File menu is closed: it is no place to drop on.
            Assert.True(moved.Y < save.Y);
            (Drop closed, notified) = await DroppedAsync(client, documentId, "exitMenuItem", save.X + 10, save.Y + 2);
            Assert.Null(closed.Target);
            Assert.False(Has(notified, "document/sourceChanged"));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // File is not dropped into its own menu: the menu offers it no slot.
            await SelectedAsync(client, documentId, "fileMenu");
            (Drop own, notified) = await DroppedAsync(client, documentId, "fileMenu", save.X + 10, save.Y + 2);
            Assert.Equal("fileMenu", own.Target);
            Assert.Null(own.Slot);
            Assert.Empty(Slots(own.Package, "fileMenu"));
            Assert.False(Has(notified, "document/sourceChanged"));

            // A level takes the kinds it offers: the separator of the File menu is offered no slot on the menu strip
            // (no mark is shown there); dropped there it is not moved, and the reason is told (a problem of the document).
            await SelectedAsync(client, documentId, "separator1");
            (Drop refused, notified) = await DroppedAsync(client, documentId, "separator1", file.X + file.W + 30, file.Y + 5);
            Assert.Equal("menuStrip1", refused.Target);
            Assert.Null(refused.Slot);
            Assert.Empty(Slots(refused.Package, "menuStrip1"));
            Assert.NotEmpty(Slots(refused.Package, "fileMenu"));
            Assert.False(Has(notified, "document/sourceChanged"));
            Assert.Contains(Messages(notified), m => m.Contains("separator1 was not moved: a ToolStripSeparator cannot be put in menuStrip1.", StringComparison.Ordinal));
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>
    ///  A strip that lays items out from both ends: Bold is aligned to the far end (<c>Alignment = Right</c>).
    ///  A dragged item is offered the places of both groups, the space between them shared halfway. Dropped in the far
    ///  group it is aligned as that group is and comes to lie where the bar was: the first of the group in the
    ///  collection is the outermost. Dragged back among the items at the near end, it loses the alignment again.
    /// </summary>
    [Fact]
    public async Task AnItemDroppedAmongItemsAlignedToTheFarEnd_IsAlignedAsTheyAre_AndLiesWhereTheBarWas()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            await ReloadWithAsync(client, documentId, "EditorForm.Designer.cs", ("            this.boldButton.Name = \"boldButton\";", "            this.boldButton.Alignment = System.Windows.Forms.ToolStripItemAlignment.Right;"));
            await SelectedAsync(client, documentId, "toolStrip1");
            await EnteredAsync(client, documentId, "toolStrip1:new", "Third", "none");
            string original = Text(documentId);
            const string Third = "thirdToolStripButton";
            var strip = Border(await SelectedAsync(client, documentId, "toolStrip1"), "toolStrip1");
            var first = Border(await SelectedAsync(client, documentId, "newButton"), "newButton");
            var bold = Border(await SelectedAsync(client, documentId, "boldButton"), "boldButton");
            var third = Border(await SelectedAsync(client, documentId, Third), Third);
            Assert.True(first.X < third.X && third.X + third.W < bold.X, "New and Third lie at the near end, Bold at the far end.");

            // Third dragged: before and after New at the near end, before and after Bold at the far end; the two
            // groups meet halfway between New and Bold.
            double split = Math.Floor((first.X + first.W + bold.X) / 2), newMiddle = first.X + Math.Floor(first.W / 2), boldMiddle = bold.X + Math.Floor(bold.W / 2);
            Drop over = await DragOverAsync(client, documentId, Third, bold.X + bold.W - 3, bold.Y + 5);
            Assert.Equal([
                ((strip.X, strip.Y, newMiddle - strip.X, strip.H), (first.X - 1, first.Y, 2, first.H)),
                ((newMiddle, strip.Y, split - newMiddle, strip.H), (first.X + first.W - 1, first.Y, 2, first.H)),
                ((split, strip.Y, boldMiddle - split, strip.H), (bold.X - 1, bold.Y, 2, bold.H)),
                ((boldMiddle, strip.Y, strip.X + strip.W - boldMiddle, strip.H), (bold.X + bold.W - 1, bold.Y, 2, bold.H)),
            ], Slots(over.Package, "toolStrip1"));
            await CallAsync(client, "drag/cancel", new { sessionId = over.Session });

            // Dropped after Bold's middle: aligned to the far end, and the outermost there (before Bold in the collection).
            (Drop drop, List<JsonElement> notified) = await DroppedAsync(client, documentId, Third, bold.X + bold.W - 3, bold.Y + 5);
            Assert.Single(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");
            string text = Text(documentId).ReplaceLineEndings("\n");
            Assert.Contains("this.thirdToolStripButton.Alignment = System.Windows.Forms.ToolStripItemAlignment.Right;", text, StringComparison.Ordinal);
            Assert.Contains("                        this.newButton,\n                        this.thirdToolStripButton,\n                        this.boldButton});", text, StringComparison.Ordinal);
            var moved = Border(await SelectedAsync(client, documentId, Third), Third);
            var boldNow = Border(await SelectedAsync(client, documentId, "boldButton"), "boldButton");
            Assert.True(moved.X > boldNow.X, "Third lies beyond Bold.");
            Assert.InRange(moved.X + moved.W - (drop.Mark!.Value.X + 1), -2, 2);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // Dropped before Bold's middle, in the far group's half of the space: aligned to the far end, inside of Bold.
            (drop, _) = await DroppedAsync(client, documentId, Third, bold.X + 3, bold.Y + 5);
            text = Text(documentId).ReplaceLineEndings("\n");
            Assert.Contains("this.thirdToolStripButton.Alignment = System.Windows.Forms.ToolStripItemAlignment.Right;", text, StringComparison.Ordinal);
            Assert.Contains("                        this.newButton,\n                        this.boldButton,\n                        this.thirdToolStripButton});", text, StringComparison.Ordinal);
            moved = Border(await SelectedAsync(client, documentId, Third), Third);
            boldNow = Border(await SelectedAsync(client, documentId, "boldButton"), "boldButton");
            Assert.Equal(bold.X, boldNow.X);
            Assert.True(moved.X > split && moved.X + moved.W <= boldNow.X, "Third lies at the far end, inside of Bold.");
            Assert.InRange(moved.X + moved.W - (drop.Mark!.Value.X + 1), -2, 2);

            // Bold dragged before New: it is at the near end again, first, and its Alignment statement is gone.
            (_, notified) = await DroppedAsync(client, documentId, "boldButton", first.X + 2, first.Y + 5);
            text = Text(documentId).ReplaceLineEndings("\n");
            Assert.DoesNotContain("this.boldButton.Alignment", text, StringComparison.Ordinal);
            Assert.Contains("                        this.boldButton,\n                        this.newButton,\n                        this.thirdToolStripButton});", text, StringComparison.Ordinal);
            Assert.Equal(first.X, Border(await SelectedAsync(client, documentId, "boldButton"), "boldButton").X);
            Assert.DoesNotContain(Messages(notified), m => m.Contains("was not moved", StringComparison.Ordinal));

            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A strip that runs from right to left: its first item is at the right. The places are worked out from where
    ///  the items lie, so an item dropped to the right of another comes before it in the collection; with an item
    ///  aligned to the far end, which is the left one there, an item dropped beyond it is aligned as it is.
    /// </summary>
    [Fact]
    public async Task AStripThatRunsFromRightToLeft_PutsADroppedItemWhereTheBarWas()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            await ReloadWithAsync(client, documentId, "EditorForm.Designer.cs", ("            this.toolStrip1.Name = \"toolStrip1\";", "            this.toolStrip1.RightToLeft = System.Windows.Forms.RightToLeft.Yes;"));
            string original = Text(documentId);
            var first = Border(await SelectedAsync(client, documentId, "newButton"), "newButton");
            var second = Border(await SelectedAsync(client, documentId, "boldButton"), "boldButton");
            Assert.True(second.X + second.W <= first.X, "New, the first item, lies at the right; Bold to its left.");

            // Bold dropped to the right of New's middle: the bar is at New's right edge, and Bold is the first item.
            (Drop drop, _) = await DroppedAsync(client, documentId, "boldButton", first.X + first.W - 3, first.Y + 5);
            Assert.Equal((first.X + first.W - 1, first.Y, 2d, first.H), drop.Mark!.Value);
            Assert.Contains("                        this.boldButton,\n                        this.newButton});", Text(documentId).ReplaceLineEndings("\n"), StringComparison.Ordinal);
            var moved = Border(await SelectedAsync(client, documentId, "boldButton"), "boldButton");
            Assert.Equal(first.X + first.W, moved.X + moved.W);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // Bold aligned to the far end lies at the left. New dropped to its left is aligned so too, and outermost.
            await ReloadWithAsync(client, documentId, "EditorForm.Designer.cs", ("            this.boldButton.Name = \"boldButton\";", "            this.boldButton.Alignment = System.Windows.Forms.ToolStripItemAlignment.Right;"));
            original = Text(documentId);
            first = Border(await SelectedAsync(client, documentId, "newButton"), "newButton");
            second = Border(await SelectedAsync(client, documentId, "boldButton"), "boldButton");
            Assert.True(second.X + second.W < first.X - 50, "Bold lies at the left end, New at the right end.");
            var strip = Border(await SelectedAsync(client, documentId, "toolStrip1"), "toolStrip1");
            (drop, _) = await DroppedAsync(client, documentId, "newButton", second.X + 2, second.Y + 5);
            // The bar stays inside the strip: Bold lies at its very edge.
            Assert.Equal((Math.Max(strip.X, second.X - 1), second.Y, 2d, second.H), drop.Mark!.Value);
            Assert.Contains("this.newButton.Alignment = System.Windows.Forms.ToolStripItemAlignment.Right;", Text(documentId), StringComparison.Ordinal);
            moved = Border(await SelectedAsync(client, documentId, "newButton"), "newButton");
            var bold = Border(await SelectedAsync(client, documentId, "boldButton"), "boldButton");
            Assert.Equal(second.X, moved.X);
            Assert.Equal(moved.X + moved.W, bold.X);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A strip down the side of the form: "Type Here" lies under its last item, the up and down arrows go from
    ///  item to item, and an item dragged above another goes before it.
    /// </summary>
    [Fact]
    public async Task AVerticalStrip_HasItsEntryUnderTheLastItem_AndItsItemsAreOrderedDownwards()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            await ReloadWithAsync(client, documentId, "EditorForm.Designer.cs", ("            this.toolStrip1.Name = \"toolStrip1\";", "            this.toolStrip1.Dock = System.Windows.Forms.DockStyle.Left;"));
            string original = Text(documentId);
            var first = Border(await SelectedAsync(client, documentId, "newButton"), "newButton");
            List<JsonElement> selected = await SelectedAsync(client, documentId, "boldButton");
            var second = Border(selected, "boldButton");
            var strip = Border(await SelectedAsync(client, documentId, "toolStrip1"), "toolStrip1");
            Assert.True(second.Y >= first.Y + first.H, "The items of a strip docked to the left lie one under the other.");
            selected = await SelectedAsync(client, documentId, "boldButton");
            (double x, double y, double w, double h) = Rect(Adorners(selected)["toolStrip1:new"]);
            Assert.Equal((strip.X + 2, second.Y + second.H + 2, 22), (x, y, h));
            Assert.Equal(Math.Max(100, strip.W - 4) - 16, w);

            (_, List<JsonElement> notified) = await NotifiedAsync(client, "command/invoke", new { documentId, commandId = "edit.moveUp" });
            Assert.Equal(["newButton"], Selection(notified));
            (_, notified) = await NotifiedAsync(client, "command/invoke", new { documentId, commandId = "edit.moveDown" });
            Assert.Equal(["boldButton"], Selection(notified));
            (_, notified) = await NotifiedAsync(client, "command/invoke", new { documentId, commandId = "edit.moveRight" });
            Assert.False(Has(notified, "selection/changed"));

            // Bold dropped above New's middle: first.
            (Drop down, _) = await DroppedAsync(client, documentId, "boldButton", first.X + 4, first.Y + 2);
            Assert.Equal((first.X, first.Y - 1, first.W, 2d), down.Mark!.Value);
            Assert.Contains("                        this.boldButton,\n                        this.newButton});", Text(documentId).ReplaceLineEndings("\n"), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A designed context menu strip that an item has as its drop-down, still empty: the first item typed for that
    ///  menu is the context menu strip's, written once, as its Items.
    /// </summary>
    [Fact]
    public async Task TheFirstItemOfADesignedContextMenuStripAsDropDown_IsWrittenOnce_AsThatStripsItems()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            await ReloadWithAsync(client, documentId, "EditorForm.Designer.cs",
                ("            this.exitMenuItem = new System.Windows.Forms.ToolStripMenuItem();", "            this.saveMenu = new System.Windows.Forms.ContextMenuStrip();"),
                ("            this.saveMenuItem.Name = \"saveMenuItem\";", "            this.saveMenuItem.DropDown = this.saveMenu;"),
                ("            this.exitMenuItem.Text = \"E&xit\";", "            this.saveMenu.Name = \"saveMenu\";"),
                ("        private System.Windows.Forms.ToolStripMenuItem exitMenuItem;", "        private System.Windows.Forms.ContextMenuStrip saveMenu;"));
            string original = Text(documentId);
            Assert.Contains("menuStrip1:new:saveMenuItem", Adorners(await SelectedAsync(client, documentId, "saveMenuItem")).Keys);
            (JsonElement result, List<JsonElement> notified) = await EnteredAsync(client, documentId, "menuStrip1:new:saveMenuItem", "Draft", "enter");
            Assert.Equal(["draftToolStripMenuItem"], Selection(notified));
            string text = Text(documentId).ReplaceLineEndings("\n");
            Assert.Contains("            this.saveMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {\n                        this.draftToolStripMenuItem});", text, StringComparison.Ordinal);
            Assert.DoesNotContain("saveMenuItem.DropDownItems", text, StringComparison.Ordinal);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, "this\\.draftToolStripMenuItem[,}]"));

            // The menu is open now, with its entry under it; a second item goes the same way.
            Assert.Equal("menuStrip1:new:saveMenuItem", EditNext(result));
            await EnteredAsync(client, documentId, "menuStrip1:new:saveMenuItem", "Final", "none");
            Assert.Contains("                        this.draftToolStripMenuItem,\n                        this.finalToolStripMenuItem});", Text(documentId).ReplaceLineEndings("\n"), StringComparison.Ordinal);
            Assert.DoesNotContain("saveMenuItem.DropDownItems", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A strip with an item the code creates without a field: writing its collection again would lose that item, so
    ///  adding to it and reordering it are refused with the reason, and nothing is written.
    /// </summary>
    [Fact]
    public async Task AStripWithAnItemWithoutAField_IsNotWrittenAgain()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            await ReloadWithAsync(client, documentId, "EditorForm.Designer.cs", ("                        this.boldButton});", "            this.toolStrip1.Items.Add(new System.Windows.Forms.ToolStripLabel(\"Inline\"));"));
            string original = Text(documentId);
            var first = Border(await SelectedAsync(client, documentId, "newButton"), "newButton");
            var second = Border(await SelectedAsync(client, documentId, "boldButton"), "boldButton");

            Drop over = await DragOverAsync(client, documentId, "boldButton", first.X + 2, first.Y + 5);
            JsonElement error = await RefusedAsync(client, "drag/commit", Commit(over, "boldButton", first.X + 2, first.Y + 5));
            Assert.Contains("toolStrip1.Items holds an item the form's code creates without a field", error.GetProperty("message").GetString(), StringComparison.Ordinal);
            error = await RefusedAsync(client, "adorner/text", new { documentId, adornerId = "toolStrip1:new", text = "More", key = "enter" });
            Assert.Contains("Nothing was changed.", error.GetProperty("message").GetString(), StringComparison.Ordinal);
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));

            // The design is as the code has it: the button is where it was, and no item was left behind.
            Assert.Equal(second, Border(await SelectedAsync(client, documentId, "boldButton"), "boldButton"));
            Assert.Null(await Find(_server.Documents.Find(documentId)!.File!, "moreToolStripButton"));
        }
    }

    /// <summary>
    ///  An item's menu: Insert puts an item of the chosen kind before it (golden file), Enabled and Checked are
    ///  toggled with their marks, and Edit DropDownItems asks the host for the items editor.
    /// </summary>
    [Fact]
    public async Task AnItemsMenu_InsertsBeforeIt_TogglesEnabledAndChecked_AndOpensTheItemsEditor()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            string original = Text(documentId);
            List<JsonElement> selected = await SelectedAsync(client, documentId, "saveMenuItem");
            Assert.True(Adorners(selected)["menuStrip1:text:saveMenuItem"].GetProperty("hasMenu").GetBoolean());
            Assert.Equal(["Insert[MenuItem,ComboBox,Separator,TextBox]", "-", "*Enabled", "Checked", "-", "Edit DropDownItems..."], Labels(await MenuAsync(client, documentId, "menuStrip1:text:saveMenuItem")));

            List<JsonElement> notified = await ChosenAsync(client, documentId, "menuStrip1:text:saveMenuItem", "Insert", "Separator");
            await AssertGoldenAsync("Strip_InsertBefore", documentId);
            Assert.Equal(["toolStripSeparator1"], Selection(notified));

            // A separator has a menu too, without a caption: no Checked, no items to edit.
            Assert.Equal(["Insert[MenuItem,ComboBox,Separator,TextBox]", "-", "*Enabled"], Labels(await MenuAsync(client, documentId, "menuStrip1:menu:toolStripSeparator1")));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            await SelectedAsync(client, documentId, "saveMenuItem");
            await ChosenAsync(client, documentId, "menuStrip1:text:saveMenuItem", "Checked");
            await ChosenAsync(client, documentId, "menuStrip1:text:saveMenuItem", "Enabled");
            Assert.Contains("this.saveMenuItem.Checked = true;", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("this.saveMenuItem.CheckState = System.Windows.Forms.CheckState.Checked;", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("this.saveMenuItem.Enabled = false;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(["Insert[MenuItem,ComboBox,Separator,TextBox]", "-", "Enabled", "*Checked", "-", "Edit DropDownItems..."], Labels(await MenuAsync(client, documentId, "menuStrip1:text:saveMenuItem")));
            await ChosenAsync(client, documentId, "menuStrip1:text:saveMenuItem", "Enabled");
            Assert.DoesNotContain("this.saveMenuItem.Enabled", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // On the tool strip the kinds are the tool strip's, and a button is inserted first.
            await SelectedAsync(client, documentId, "newButton");
            notified = await ChosenAsync(client, documentId, "toolStrip1:text:newButton", "Insert", "Label");
            Assert.Equal(["toolStripLabel1"], Selection(notified));
            Assert.Contains("                        this.toolStripLabel1,\n                        this.newButton,", Text(documentId).ReplaceLineEndings("\n"), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });

            // Edit DropDownItems: nothing is written; the host opens the editor of the item's DropDownItems.
            await SelectedAsync(client, documentId, "fileMenu");
            notified = await ChosenAsync(client, documentId, "menuStrip1:text:fileMenu", "Edit DropDownItems...");
            Assert.False(Has(notified, "document/sourceChanged"));
            JsonElement shown = Last(notified, "editor/shown");
            Assert.Equal(("fileMenu", "DropDownItems"), (shown.GetProperty("componentId").GetString(), shown.GetProperty("property").GetString()));
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  Insert Standard Items on a menu strip: File, Edit, Tools and Help with their entries, access keys and shortcut
    ///  keys, after the items there are, named after their texts and unique beside them, in one undo step (golden file).
    /// </summary>
    [Fact]
    public async Task InsertStandardItems_FillsAMenuStrip_InOneStep()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = "menuStrip1" })).GetProperty("items").EnumerateArray()];
            Assert.Equal(["Add Menu Item", "Insert Standard Items", "RenderMode", "Dock", "GripStyle", "Edit Items"], items.Select(i => i.GetProperty("displayName").GetString()));

            await CallAsync(client, "action/invoke", new { documentId, componentId = "menuStrip1", actionId = items[1].GetProperty("id").GetString() });
            await AssertGoldenAsync("Strip_StandardMenu", documentId);
            string text = Text(documentId);
            Assert.Contains("this.fileToolStripMenuItem.Text = \"&File\";", text, StringComparison.Ordinal);
            Assert.Contains("this.newToolStripMenuItem.ShortcutKeys = ((System.Windows.Forms.Keys)((System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.N)));", text, StringComparison.Ordinal);
            // New, Open, Save, Print, Print Preview, Cut, Copy and Paste have their images, in the form's .resx.
            Assert.Contains("this.newToolStripMenuItem.Image = ((System.Drawing.Image)(resources.GetObject(\"newToolStripMenuItem.Image\")));", text, StringComparison.Ordinal);
            Assert.Contains("name=\"newToolStripMenuItem.Image\"", _server.Documents.Find(documentId)!.File!.ResxText, StringComparison.Ordinal);
            Assert.DoesNotContain("exitToolStripMenuItem.Image", text, StringComparison.Ordinal);

            // Once more: every name is taken, so each item gets the next one.
            await CallAsync(client, "action/invoke", new { documentId, componentId = "menuStrip1", actionId = items[1].GetProperty("id").GetString() });
            Assert.Contains("this.fileToolStripMenuItem1.Text = \"&File\";", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("this.toolStripSeparator6 = new System.Windows.Forms.ToolStripSeparator();", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            await AssertGoldenAsync("Strip_StandardMenu", documentId);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>Insert Standard Items on a tool strip: the standard buttons with their images, in one undo step (golden file); not offered on a status strip.</summary>
    [Fact]
    public async Task InsertStandardItems_FillsAToolStrip_InOneStep()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = "toolStrip1" })).GetProperty("items").EnumerateArray()];
            Assert.Equal(["Add Button", "Add Label", "Add Separator", "Insert Standard Items", "RenderMode", "Dock", "GripStyle", "Edit Items"], items.Select(i => i.GetProperty("displayName").GetString()));
            await CallAsync(client, "action/invoke", new { documentId, componentId = "toolStrip1", actionId = items[3].GetProperty("id").GetString() });
            await AssertGoldenAsync("Strip_StandardToolStrip", documentId);
            // Each button shows its image (in the form's .resx), its text being its tooltip, as Visual Studio's.
            Assert.Contains("this.newToolStripButton.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("this.helpToolStripButton.Image = ((System.Drawing.Image)(resources.GetObject(\"helpToolStripButton.Image\")));", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));

            JsonElement status = await CallAsync(client, "action/list", new { documentId, componentId = "statusStrip1" });
            Assert.Equal(["Add Status Label", "RenderMode", "Dock", "GripStyle", "Edit Items"], status.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("displayName").GetString()));
        }
    }

    /// <summary>
    ///  a strip's smart tag also has its RenderMode, Dock and GripStyle (their values offered) and Edit
    ///  Items (the Items editor), as Visual Studio's has them; a value set there is written, and undone in one step.
    /// </summary>
    [Fact]
    public async Task AStripsSmartTag_SetsItsRenderModeDockAndGrip_AndEditsItsItems()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = "toolStrip1" })).GetProperty("items").EnumerateArray()];
            JsonElement Item(string name) => items.Single(i => i.GetProperty("displayName").GetString() == name);
            Assert.Contains("System", Item("RenderMode").GetProperty("property").GetProperty("standardValues").EnumerateArray().Select(v => v.GetString()));
            Assert.Contains("Bottom", Item("Dock").GetProperty("property").GetProperty("standardValues").EnumerateArray().Select(v => v.GetString()));
            Assert.Contains("Hidden", Item("GripStyle").GetProperty("property").GetProperty("standardValues").EnumerateArray().Select(v => v.GetString()));
            Assert.NotEqual("none", Item("Edit Items").GetProperty("property").GetProperty("editor").GetString());

            await CallAsync(client, "action/invoke", new { documentId, componentId = "toolStrip1", actionId = Item("GripStyle").GetProperty("id").GetString(), value = "Hidden" });
            Assert.Contains("this.toolStrip1.GripStyle = System.Windows.Forms.ToolStripGripStyle.Hidden;", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

}

/// <summary>
///  An inherited strip is edited in place where the derived form can write it: "Type Here" and the kinds'
///  buttons add after the base class's items, the form's own items have their captions, menus and drags, and nothing
///  is offered for an item of the base class. Its smart tag adds items after the base's too, and this form's file
///  names those alone. MenuDerivedForm derives from MenuBaseForm, which has a protected menu strip with a
///  protected File menu.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class InheritedStripTests : StripTestBase
{
    private const string Head = """
        namespace Corpus
        {
            partial class NAME
            {
                private System.ComponentModel.IContainer components = null;

                protected override void Dispose(bool disposing)
                {
                    if (disposing && (components != null))
                    {
                        components.Dispose();
                    }
                    base.Dispose(disposing);
                }

                private void InitializeComponent()
                {

        """;

    private const string BaseBody = """
                    this.mainMenu = new System.Windows.Forms.MenuStrip();
                    this.fileItem = new System.Windows.Forms.ToolStripMenuItem();
                    this.exitItem = new System.Windows.Forms.ToolStripMenuItem();
                    this.mainMenu.SuspendLayout();
                    this.SuspendLayout();
                    //
                    // mainMenu
                    //
                    this.mainMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
                                this.fileItem});
                    this.mainMenu.Location = new System.Drawing.Point(0, 0);
                    this.mainMenu.Name = "mainMenu";
                    this.mainMenu.Size = new System.Drawing.Size(360, 24);
                    this.mainMenu.TabIndex = 0;
                    //
                    // fileItem
                    //
                    this.fileItem.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] {
                                this.exitItem});
                    this.fileItem.Name = "fileItem";
                    this.fileItem.Size = new System.Drawing.Size(37, 20);
                    this.fileItem.Text = "&File";
                    //
                    // exitItem
                    //
                    this.exitItem.Name = "exitItem";
                    this.exitItem.Size = new System.Drawing.Size(93, 22);
                    this.exitItem.Text = "E&xit";
                    //
                    // MenuBaseForm
                    //
                    this.ClientSize = new System.Drawing.Size(360, 220);
                    this.Controls.Add(this.mainMenu);
                    this.MainMenuStrip = this.mainMenu;
                    this.Name = "MenuBaseForm";
                    this.Text = "MenuBaseForm";
                    this.mainMenu.ResumeLayout(false);
                    this.mainMenu.PerformLayout();
                    this.ResumeLayout(false);
                    this.PerformLayout();

                }

                protected System.Windows.Forms.MenuStrip mainMenu;
                protected System.Windows.Forms.ToolStripMenuItem fileItem;
                protected System.Windows.Forms.ToolStripMenuItem exitItem;
            }
        }

        """;

    private const string DerivedBody = """
                    this.SuspendLayout();
                    //
                    // MenuDerivedForm
                    //
                    this.ClientSize = new System.Drawing.Size(360, 220);
                    this.Name = "MenuDerivedForm";
                    this.Text = "MenuDerivedForm";
                    this.ResumeLayout(false);
                    this.PerformLayout();

                }
            }
        }

        """;

    private protected override SampleProject CreateSample()
    {
        SampleProject sample = SampleProject.Copy("Corpus");
        void Write(string file, string text) => File.WriteAllText(Path.Combine(sample.Directory, file), text.ReplaceLineEndings("\r\n"));
        string Class(string name, string @base) => $"namespace Corpus\n{{\n    public partial class {name} : {@base}\n    {{\n        public {name}()\n        {{\n            InitializeComponent();\n        }}\n    }}\n}}\n";
        Write("MenuBaseForm.cs", Class("MenuBaseForm", "System.Windows.Forms.Form"));
        Write("MenuBaseForm.Designer.cs", Head.Replace("NAME", "MenuBaseForm", StringComparison.Ordinal) + BaseBody);
        Write("MenuDerivedForm.cs", Class("MenuDerivedForm", "MenuBaseForm"));
        Write("MenuDerivedForm.Designer.cs", Head.Replace("NAME", "MenuDerivedForm", StringComparison.Ordinal) + DerivedBody);
        return sample;
    }

    /// <summary>The names of the items of a live collection of the design, in order.</summary>
    private Task<string[]> ItemsAsync(int documentId, string owner, bool dropDown = false)
        => Core.Platform.UiThread.Current.InvokeAsync(() =>
        {
            object component = _server.Documents.Find(documentId)!.File!.Design!.Find(owner)!;
            System.Windows.Forms.ToolStripItemCollection items = dropDown ? ((System.Windows.Forms.ToolStripDropDownItem)component).DropDownItems : ((System.Windows.Forms.ToolStrip)component).Items;
            return items.Cast<System.Windows.Forms.ToolStripItem>().Select(i => i.Name ?? "").ToArray();
        });

    /// <summary>
    ///  The inherited menu strip offers its "Type Here" and the kinds' button, and the open File menu its own; the base
    ///  class's items offer nothing (no caption, no menu). What is typed goes after the base's items and this form's
    ///  file names it alone, in the strip's AddRange and in the File menu's; the new items are this form's own, with
    ///  their captions. One undo each.
    /// </summary>
    [Fact]
    public async Task AnInheritedStrip_TakesItemsTypedInPlace_AfterTheBasesItems()
    {
        (TestClient client, int documentId, _) = await OpenAsync("MenuDerivedForm");
        await using (client)
        {
            string original = Text(documentId);

            List<JsonElement> notified = await SelectedAsync(client, documentId, "mainMenu");
            Assert.Equal(["mainMenu:kind", "mainMenu:new"], Adorners(notified).Keys.Order(StringComparer.Ordinal));
            notified = await SelectedAsync(client, documentId, "fileItem");
            Assert.Contains(Glyphs(notified.Last(n => n.GetProperty("method").GetString() == "glyphs/update")), g => g.GetProperty("id").GetString() == "fileItem:border");
            Assert.Equal(["mainMenu:kind", "mainMenu:kind:fileItem", "mainMenu:new", "mainMenu:new:fileItem"], Adorners(notified).Keys.Order(StringComparer.Ordinal));
            Assert.DoesNotContain(Adorners(await SelectedAsync(client, documentId, "exitItem")).Keys, k => k.StartsWith("mainMenu:text:", StringComparison.Ordinal) || k.StartsWith("mainMenu:menu:", StringComparison.Ordinal));

            // A top-level item typed on the strip: after File, named alone; its menu's entry opens next.
            await SelectedAsync(client, documentId, "mainMenu");
            (JsonElement result, notified) = await EnteredAsync(client, documentId, "mainMenu:new", "&Edit", "enter");
            Assert.Equal(["editToolStripMenuItem"], Selection(notified));
            Assert.Equal("mainMenu:new:editToolStripMenuItem", EditNext(result));
            string text = Text(documentId).ReplaceLineEndings("\n");
            Assert.Contains("this.mainMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {\n                        this.editToolStripMenuItem});", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.fileItem", text, StringComparison.Ordinal);
            Assert.Equal(["fileItem", "editToolStripMenuItem"], await ItemsAsync(documentId, "mainMenu"));

            // The form's own item has its caption and its menu, with Insert.
            Dictionary<string, JsonElement> own = Adorners(await SelectedAsync(client, documentId, "editToolStripMenuItem"));
            Assert.True(own.ContainsKey("mainMenu:text:editToolStripMenuItem"));
            Assert.Contains(Labels(await MenuAsync(client, documentId, "mainMenu:text:editToolStripMenuItem")), l => l.StartsWith("Insert[", StringComparison.Ordinal));

            // An item typed in the base's File menu: after Exit, in this form's AddRange of the File menu alone.
            await SelectedAsync(client, documentId, "fileItem");
            await EnteredAsync(client, documentId, "mainMenu:new:fileItem", "&Open", "none");
            text = Text(documentId).ReplaceLineEndings("\n");
            Assert.Contains("this.fileItem.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] {\n                        this.openToolStripMenuItem});", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.exitItem", text, StringComparison.Ordinal);
            Assert.Equal(["exitItem", "openToolStripMenuItem"], await ItemsAsync(documentId, "fileItem", dropDown: true));

            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>
    ///  An item of the derived form is dragged on the inherited strip to the places after the base's items only: no
    ///  slot lies before File, a drop there changes nothing, a drop after the other own item is written in this form's
    ///  AddRange alone. An item of the base class is not dragged.
    /// </summary>
    [Fact]
    public async Task AnItemOfTheDerivedForm_IsDraggedOnAnInheritedStrip_AfterTheBasesItemsOnly()
    {
        (TestClient client, int documentId, _) = await OpenAsync("MenuDerivedForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "mainMenu");
            await EnteredAsync(client, documentId, "mainMenu:new", "&Edit", "none");
            await SelectedAsync(client, documentId, "mainMenu");
            await EnteredAsync(client, documentId, "mainMenu:new", "&View", "none");
            string typed = Text(documentId);

            List<JsonElement> notified = await SelectedAsync(client, documentId, "editToolStripMenuItem", "viewToolStripMenuItem", "fileItem");
            var file = Border(notified, "fileItem");
            var view = Border(notified, "viewToolStripMenuItem");
            await SelectedAsync(client, documentId, "editToolStripMenuItem");

            // Two places, before View and after it; none before File.
            Drop over = await DragOverAsync(client, documentId, "editToolStripMenuItem", file.X + 2, file.Y + (file.H / 2));
            Assert.Equal("mainMenu", over.Target);
            Assert.Null(over.Slot);
            Assert.Equal(2, Slots(over.Package, "mainMenu").Length);
            await NotifiedAsync(client, "drag/commit", Commit(over, "editToolStripMenuItem", file.X + 2, file.Y + (file.H / 2)));
            Assert.Equal(typed, Text(documentId));

            (Drop drop, _) = await DroppedAsync(client, documentId, "editToolStripMenuItem", view.X + view.W - 2, view.Y + (view.H / 2));
            Assert.NotNull(drop.Slot);
            Assert.Contains("this.mainMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {\n                        this.viewToolStripMenuItem,\n                        this.editToolStripMenuItem});", Text(documentId).ReplaceLineEndings("\n"), StringComparison.Ordinal);
            Assert.Equal(["fileItem", "viewToolStripMenuItem", "editToolStripMenuItem"], await ItemsAsync(documentId, "mainMenu"));

            // The base's File item is not dragged.
            JsonElement refused = await RefusedAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "fileItem" }, pointer = new { x = file.X + 2, y = file.Y + 2 } });
            Assert.Contains("inherited from the base class", refused.GetProperty("message").GetString(), StringComparison.Ordinal);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(typed, Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>Insert Standard Items on the inherited menu strip: the four menus come after the base's File item, named alone in this form's file. One undo.</summary>
    [Fact]
    public async Task InsertStandardItems_OnAnInheritedStrip_AddsAfterTheBasesItems()
    {
        (TestClient client, int documentId, _) = await OpenAsync("MenuDerivedForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = "mainMenu" })).GetProperty("items").EnumerateArray()];
            JsonElement standard = items.Single(i => i.GetProperty("displayName").GetString() == "Insert Standard Items");
            await CallAsync(client, "action/invoke", new { documentId, componentId = "mainMenu", actionId = standard.GetProperty("id").GetString() });
            string text = Text(documentId).ReplaceLineEndings("\n");
            Assert.Contains("this.mainMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {\n                        this.fileToolStripMenuItem,\n                        this.editToolStripMenuItem,\n"
                + "                        this.toolsToolStripMenuItem,\n                        this.helpToolStripMenuItem});", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.fileItem", text, StringComparison.Ordinal);
            Assert.Equal(["fileItem", "fileToolStripMenuItem", "editToolStripMenuItem", "toolsToolStripMenuItem", "helpToolStripMenuItem"], await ItemsAsync(documentId, "mainMenu"));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.NotNull(await Find(_server.Documents.Find(documentId)!.File!, "fileItem"));
        }
    }
}

/// <summary>
///  A strip of a Localizable form: what is typed in place goes where the property grid's edits go.
///  LocalizedForm, in this class's copy of the sample, gets a menu strip (mainMenu) with a File item (fileItem),
///  both applied from the .resx.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class LocalizedStripTests : StripTestBase
{
    private protected override SampleProject CreateSample()
    {
        SampleProject sample = SampleProject.Copy("Corpus");
        string path = Path.Combine(sample.Directory, "LocalizedForm.Designer.cs");
        string code = File.ReadAllText(path);
        string nl = code.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string With(string source, string after, string added) => source.Contains(after, StringComparison.Ordinal) ? source.Replace(after, after + nl + added.ReplaceLineEndings(nl), StringComparison.Ordinal) : throw new InvalidOperationException(after);
        code = With(code, "            this.helloButton = new System.Windows.Forms.Button();",
            "            this.mainMenu = new System.Windows.Forms.MenuStrip();\n            this.fileItem = new System.Windows.Forms.ToolStripMenuItem();");
        code = With(code, "            this.helloButton.UseVisualStyleBackColor = true;",
            """
                        //
                        // mainMenu
                        //
                        this.mainMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
                                    this.fileItem});
                        resources.ApplyResources(this.mainMenu, "mainMenu");
                        this.mainMenu.Name = "mainMenu";
                        //
                        // fileItem
                        //
                        this.fileItem.Name = "fileItem";
                        resources.ApplyResources(this.fileItem, "fileItem");
            """.TrimEnd());
        code = With(code, "            this.Controls.Add(this.greetingLabel);", "            this.Controls.Add(this.mainMenu);");
        code = With(code, "        private System.Windows.Forms.Button helloButton;",
            "        private System.Windows.Forms.MenuStrip mainMenu;\n        private System.Windows.Forms.ToolStripMenuItem fileItem;");
        File.WriteAllText(path, code);

        string resxPath = Path.Combine(sample.Directory, "LocalizedForm.resx");
        string resx = File.ReadAllText(resxPath);
        string data = """
              <data name="mainMenu.Location" type="System.Drawing.Point, System.Drawing">
                <value>0, 0</value>
              </data>
              <data name="mainMenu.Size" type="System.Drawing.Size, System.Drawing">
                <value>264, 24</value>
              </data>
              <data name="mainMenu.TabIndex" type="System.Int32, mscorlib">
                <value>3</value>
              </data>
              <data name="fileItem.Size" type="System.Drawing.Size, System.Drawing">
                <value>37, 20</value>
              </data>
              <data name="fileItem.Text">
                <value>&amp;File</value>
              </data>
            </root>
            """;
        Assert.Contains("</root>", resx, StringComparison.Ordinal);
        File.WriteAllText(resxPath, resx.Replace("</root>", data.ReplaceLineEndings(resx.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n").TrimEnd(), StringComparison.Ordinal));
        return sample;
    }

    /// <summary>A caption typed on an item of a Localizable form is written to the .resx, not to the code; one undo restores it.</summary>
    [Fact]
    public async Task ACaptionTypedOnALocalizedItem_GoesToTheResx()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            string code = Text(documentId);
            string resx = Resx(documentId)!;
            List<JsonElement> selected = await SelectedAsync(client, documentId, "fileItem");
            Assert.Equal("&File", Adorners(selected)["mainMenu:text:fileItem"].GetProperty("text").GetProperty("value").GetString());

            (_, List<JsonElement> notified) = await EnteredAsync(client, documentId, "mainMenu:text:fileItem", "&Document", "none");
            Assert.Equal(code, Text(documentId));
            Assert.Contains("<data name=\"fileItem.Text\">\n    <value>&amp;Document</value>", Resx(documentId)!.ReplaceLineEndings("\n"), StringComparison.Ordinal);
            Assert.DoesNotContain("fileItem.Text = ", Text(documentId), StringComparison.Ordinal);

            // The design reads it back from the .resx: the entry starts with the new text.
            Assert.Equal("&Document", Adorners(notified)["mainMenu:text:fileItem"].GetProperty("text").GetProperty("value").GetString());

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(resx, Resx(documentId));
            Assert.Equal(code, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>
    ///  An item typed into a strip of a Localizable form is written as Visual Studio writes one there: its code
    ///  applies its resources, and its localizable values (its text, its size) are in the .resx under its name. The
    ///  design loads it from there; one undo takes both away.
    /// </summary>
    [Fact]
    public async Task AnItemTypedOnALocalizableForm_AppliesItsResources_AndItsValuesAreInTheResx()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            string code = Text(documentId);
            string resx = Resx(documentId)!;
            await SelectedAsync(client, documentId, "mainMenu");
            (JsonElement result, List<JsonElement> notified) = await EnteredAsync(client, documentId, "mainMenu:new", "&Edit", "enter");
            Assert.Equal(["editToolStripMenuItem"], Selection(notified));
            Assert.Equal("mainMenu:new:editToolStripMenuItem", EditNext(result));

            string text = Text(documentId).ReplaceLineEndings("\n");
            Assert.Contains("            resources.ApplyResources(this.editToolStripMenuItem, \"editToolStripMenuItem\");", text, StringComparison.Ordinal);
            Assert.Contains("            this.editToolStripMenuItem.Name = \"editToolStripMenuItem\";", text, StringComparison.Ordinal);
            Assert.Contains("                        this.fileItem,\n                        this.editToolStripMenuItem});", text, StringComparison.Ordinal);
            Assert.DoesNotContain("editToolStripMenuItem.Text = ", text, StringComparison.Ordinal);
            Assert.DoesNotContain("editToolStripMenuItem.Size = ", text, StringComparison.Ordinal);
            string after = Resx(documentId)!.ReplaceLineEndings("\n");
            Assert.Contains("<data name=\"editToolStripMenuItem.Text\" xml:space=\"preserve\">\n    <value>&amp;Edit</value>", after, StringComparison.Ordinal);
            Assert.Contains("<data name=\"editToolStripMenuItem.Size\" type=\"System.Drawing.Size, System.Drawing\">", after, StringComparison.Ordinal);

            // Loaded again from the code and the .resx, the item has its text.
            Assert.Equal("&Edit", Adorners(await SelectedAsync(client, documentId, "editToolStripMenuItem"))["mainMenu:text:editToolStripMenuItem"].GetProperty("text").GetProperty("value").GetString());

            // Its first menu item, with a shortcut-free text; then a caption changed in place: all in the .resx.
            await EnteredAsync(client, documentId, "mainMenu:new:editToolStripMenuItem", "Undo", "none");
            Assert.Contains("<data name=\"undoToolStripMenuItem.Text\" xml:space=\"preserve\">\n    <value>Undo</value>", Resx(documentId)!.ReplaceLineEndings("\n"), StringComparison.Ordinal);
            Assert.Contains("resources.ApplyResources(this.undoToolStripMenuItem, \"undoToolStripMenuItem\");", Text(documentId), StringComparison.Ordinal);

            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(resx, Resx(documentId));
            Assert.Equal(code, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    /// <summary>
    ///  While a language other than the default is shown, the strip's structure is the default language's: no
    ///  level offers "Type Here" or the kinds' button, an item's menu has no Insert, and an item is not dragged.
    ///  The captions are still typed in place (they go to the language's file). Back in the default language the
    ///  entries are there again. Nothing is written.
    /// </summary>
    [Fact]
    public async Task InALanguage_NoNewItemEntryIsOffered_AndNoItemIsDragged()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            string code = Text(documentId);
            static bool Adds(string id) => id.StartsWith("mainMenu:new", StringComparison.Ordinal) || id.StartsWith("mainMenu:kind", StringComparison.Ordinal);
            Assert.Contains(Adorners(await SelectedAsync(client, documentId, "mainMenu")).Keys, Adds);

            client.Notifications.RemoveAll(n => n.GetProperty("method").GetString() == "document/languageChanged");
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "LocalizedForm" }, name = "Language", value = "it" });
            await client.WaitForNotificationAsync("document/languageChanged");

            Assert.DoesNotContain(Adorners(await SelectedAsync(client, documentId, "mainMenu")).Keys, Adds);
            Dictionary<string, JsonElement> item = Adorners(await SelectedAsync(client, documentId, "fileItem"));
            Assert.DoesNotContain(item.Keys, Adds);
            Assert.True(item.ContainsKey("mainMenu:text:fileItem"));
            Assert.DoesNotContain(Labels(await MenuAsync(client, documentId, "mainMenu:text:fileItem")), l => l.StartsWith("Insert", StringComparison.Ordinal));

            JsonElement refused = await RefusedAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "fileItem" }, pointer = new { x = 10, y = 10 } });
            Assert.Equal("Switch Language to (Default) to add, delete, rename or re-parent components.", refused.GetProperty("message").GetString());

            client.Notifications.RemoveAll(n => n.GetProperty("method").GetString() == "document/languageChanged");
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "LocalizedForm" }, name = "Language", value = "(Default)" });
            await client.WaitForNotificationAsync("document/languageChanged");
            Assert.Contains(Adorners(await SelectedAsync(client, documentId, "mainMenu")).Keys, Adds);
            Assert.Equal(code, Text(documentId));
        }
    }
}
