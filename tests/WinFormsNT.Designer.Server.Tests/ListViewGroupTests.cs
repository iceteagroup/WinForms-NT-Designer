// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Server.Mcp;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  A list view's groups on the corpus' ListGroupsForm: produceList has the
///  groups listViewGroup1 ("Fruit") and listViewGroup2 ("Vegetables"), locals of InitializeComponent, and the items
///  Apple (in the first group), Carrot (in the second) and Salt (in none); plainList has two items and no groups.
///  The editors are winforms-nt's collection editor; its buttons are found by their text and its members by their
///  place in the list (<see cref="EditorControls"/>).
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class ListViewGroupTests : FormServerTests
{
    private const string List = "produceList";
    private const string Original = "listViewGroup1:Fruit,listViewGroup2:Vegetables";
    private static readonly object s_modifiers = new { ctrl = false, shift = false, alt = false, meta = false };

    private sealed class Dialog(ListViewGroupTests tests, TestClient client, int editorId, Point origin)
    {
        public int EditorId => editorId;

        private async Task ClickAsync(Point point)
        {
            foreach (string kind in new[] { "down", "up" })
            {
                await tests.CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = origin.X + point.X, y = origin.Y + point.Y }, button = "left", modifiers = s_modifiers, clickCount = 1 });
            }
        }

        public async Task ItemAsync(int index) => await ClickAsync(await EditorControls.ListItem(index));

        public async Task AddAsync() => await ClickAsync(await EditorControls.Button("Add"));

        public async Task RemoveAsync() => await ClickAsync(await EditorControls.Button("Remove"));

        public async Task OkAsync() => await ClickAsync(await EditorControls.Button("OK"));

        public async Task CancelAsync() => await ClickAsync(await EditorControls.Button("Cancel"));
    }

    private async Task<Dialog> OpenEditorAsync(TestClient client, int documentId, string component, string property)
    {
        JsonElement item = (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { component } })).GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == property);
        Assert.Equal("modal", item.GetProperty("editor").GetString());
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { component }, name = property });
        Point origin = await EditorControls.ClientOrigin(opened.GetProperty("size").GetProperty("width").GetInt32(), opened.GetProperty("size").GetProperty("height").GetInt32());
        return new Dialog(this, client, opened.GetProperty("editorDocumentId").GetInt32(), origin);
    }

    private static async Task<bool> ClosedAsync(TestClient client)
        => Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean();

    /// <summary>
    ///  The list as the design has it now: its groups (name and header), each item with its group's place (-1 for
    ///  none), and what the load reported.
    /// </summary>
    private async Task<(string Groups, string Items, int Problems)> ListAsync(int documentId, string component = List)
    {
        DesignerFile file = _server.Documents.Find(documentId)!.File!;
        return await Core.Platform.UiThread.Current.InvokeAsync(() =>
        {
            ListView list = (ListView)file.Design!.Find(component)!;
            return (
                string.Join(",", list.Groups.Cast<ListViewGroup>().Select(g => $"{g.Name}:{g.Header}")),
                string.Join(",", list.Items.Cast<ListViewItem>().Select(i => $"{i.Text}:{(i.Group is null ? -1 : list.Groups.IndexOf(i.Group))}")),
                file.Design!.Diagnostics.Count(d => d.Severity != DiagnosticSeverity.Info));
        });
    }

    /// <summary>Changes the live list on the UI thread, as the dialog's own grid changes the objects it shows.</summary>
    private Task<bool> ChangeAsync(int documentId, Action<ListView> change)
    {
        DesignerFile file = _server.Documents.Find(documentId)!.File!;
        return Core.Platform.UiThread.Current.InvokeAsync(() =>
        {
            change((ListView)file.Design!.Find(List)!);
            return true;
        });
    }

    /// <summary>The editor surface as a PNG in the folder EDITOR_SCREENSHOTS names (nothing when it is not set).</summary>
    private async Task SaveScreenshotAsync(int editorId, string name)
    {
        if (Environment.GetEnvironmentVariable("EDITOR_SCREENSHOTS") is not { Length: > 0 } folder)
        {
            return;
        }

        await Task.Delay(500);
        await Core.Platform.UiThread.Current.InvokeAsync(() => { });
        DesignDocument surface = _server.Documents.Find(editorId)!;
        Size size = surface.Pixels.Size;
        byte[] rgba = new byte[size.Width * size.Height * 4];
        surface.Pixels.CopyTo(new Rectangle(Point.Empty, size), rgba);
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, name + ".png"), McpDesigner.Png(rgba, size));
    }

    /// <summary>
    ///  Groups opens the collection editor; Add and OK write the new group as a local, named as is usual names it, and
    ///  one AddRange of the three locals (golden file). The items' statement is not touched, and the form loaded from
    ///  what was written has the items in their groups. One undo.
    /// </summary>
    [Fact]
    public async Task TheGroupsEditor_AddsAGroup_AsALocal()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            string original = Text(documentId);
            Assert.Equal((Original, "Apple:0,Carrot:1,Salt:-1", 0), await ListAsync(documentId));
            Dialog dialog = await OpenEditorAsync(client, documentId, List, "Groups");
            await dialog.AddAsync();
            await SaveScreenshotAsync(dialog.EditorId, "list-view-groups");
            await dialog.OkAsync();
            Assert.True(await ClosedAsync(client));
            await AssertGoldenAsync("ListViewGroups_Set", documentId);
            string text = Text(documentId);
            Assert.Contains("System.Windows.Forms.ListViewGroup listViewGroup3 = new System.Windows.Forms.ListViewGroup(\"ListViewGroup\", System.Windows.Forms.HorizontalAlignment.Left);", text, StringComparison.Ordinal);
            Assert.Contains("listViewGroup3.Name = \"listViewGroup3\";", text, StringComparison.Ordinal);
            Assert.Contains("new System.Windows.Forms.ListViewItem(\"Apple\", listViewGroup1),", text, StringComparison.Ordinal);
            Assert.Equal((Original + ",listViewGroup3:ListViewGroup", "Apple:0,Carrot:1,Salt:-1", 0), await ListAsync(documentId));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A header changed in the dialog's grid (the group itself is changed) is written by OK: the local keeps its
    ///  name and its creation gets the new header; nothing else moves. Cancel after such a change writes nothing and
    ///  puts the header back.
    /// </summary>
    [Fact]
    public async Task AHeaderChangedInTheGrid_IsWrittenByOk_AndPutBackByCancel()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            string original = Text(documentId);
            Dialog dialog = await OpenEditorAsync(client, documentId, List, "Groups");
            await ChangeAsync(documentId, list => list.Groups[0].Header = "Fruits");
            await dialog.CancelAsync();
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
            Assert.Equal(Original, (await ListAsync(documentId)).Groups);

            dialog = await OpenEditorAsync(client, documentId, List, "Groups");
            await ChangeAsync(documentId, list => list.Groups[0].Header = "Fruits");
            await dialog.OkAsync();
            Assert.True(await ClosedAsync(client));
            Assert.Equal(original.Replace("new System.Windows.Forms.ListViewGroup(\"Fruit\",", "new System.Windows.Forms.ListViewGroup(\"Fruits\",", StringComparison.Ordinal), Text(documentId));
            Assert.Equal(("listViewGroup1:Fruits,listViewGroup2:Vegetables", "Apple:0,Carrot:1,Salt:-1", 0), await ListAsync(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  Items of a list view whose items are in groups: Add and OK write the items again, each item of a group with
    ///  the group's local as its last argument (golden file), so the groups are kept. One undo.
    /// </summary>
    [Fact]
    public async Task TheItemsEditor_KeepsTheItemsGroups()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            string original = Text(documentId);
            Dialog dialog = await OpenEditorAsync(client, documentId, List, "Items");
            await dialog.AddAsync();
            await dialog.OkAsync();
            Assert.True(await ClosedAsync(client));
            await AssertGoldenAsync("ListViewGroups_ItemsKeepGroup", documentId);
            (string groups, string items, int problems) = await ListAsync(documentId);
            Assert.Equal(Original, groups);
            Assert.StartsWith("Apple:0,Carrot:1,Salt:-1,", items, StringComparison.Ordinal);
            Assert.Equal(0, problems);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // OK without a change writes nothing.
            dialog = await OpenEditorAsync(client, documentId, List, "Items");
            await dialog.OkAsync();
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  Groups written in place (as the designer wrote them before, and as a hand may) have no local an item could
    ///  name. When the items' editor leaves an item in such a group, the groups get locals with the same change, and
    ///  the item names its group's (golden file).
    /// </summary>
    [Fact]
    public async Task GroupsWrittenInPlace_GetLocals_WhenAnItemIsPutInOne()
    {
        string path = Path.Combine(_sample.Directory, "ListGroupsForm.Designer.cs");
        string source = File.ReadAllText(path).ReplaceLineEndings("\n");
        string[] gone =
        [
            "            System.Windows.Forms.ListViewGroup listViewGroup1 = new System.Windows.Forms.ListViewGroup(\"Fruit\", System.Windows.Forms.HorizontalAlignment.Left);\n",
            "            System.Windows.Forms.ListViewGroup listViewGroup2 = new System.Windows.Forms.ListViewGroup(\"Vegetables\", System.Windows.Forms.HorizontalAlignment.Left);\n",
            "            listViewGroup1.Name = \"listViewGroup1\";\n",
            "            listViewGroup2.Name = \"listViewGroup2\";\n",
        ];
        foreach (string line in gone)
        {
            Assert.Contains(line, source, StringComparison.Ordinal);
            source = source.Replace(line, "", StringComparison.Ordinal);
        }

        source = source
            .Replace("                        listViewGroup1,\n", "                        new System.Windows.Forms.ListViewGroup(\"Fruit\", System.Windows.Forms.HorizontalAlignment.Left),\n", StringComparison.Ordinal)
            .Replace("                        listViewGroup2});\n", "                        new System.Windows.Forms.ListViewGroup(\"Vegetables\", System.Windows.Forms.HorizontalAlignment.Left)});\n", StringComparison.Ordinal)
            .Replace(", listViewGroup1)", ")", StringComparison.Ordinal).Replace(", listViewGroup2)", ")", StringComparison.Ordinal);
        Assert.DoesNotContain("listViewGroup", source, StringComparison.Ordinal);
        File.WriteAllText(path, source);

        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            string original = Text(documentId);
            Assert.Equal((":Fruit,:Vegetables", "Apple:-1,Carrot:-1,Salt:-1", 0), await ListAsync(documentId));
            Dialog dialog = await OpenEditorAsync(client, documentId, List, "Items");
            await ChangeAsync(documentId, list => list.Items[1].Group = list.Groups[1]);
            await dialog.OkAsync();
            Assert.True(await ClosedAsync(client));
            await AssertGoldenAsync("ListViewGroups_InPlaceToLocals", documentId);
            string text = Text(documentId);
            Assert.Contains("new System.Windows.Forms.ListViewItem(\"Carrot\", listViewGroup2),", text, StringComparison.Ordinal);
            Assert.Equal((":Fruit,:Vegetables", "Apple:-1,Carrot:1,Salt:-1", 0), await ListAsync(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A group removed in the editor: its local goes, with what was set on it; the items that were in it are written
    ///  without a group, the others keep theirs; the form loads from what was written. A group added with the same
    ///  change takes the name that became free. One undo.
    /// </summary>
    [Fact]
    public async Task ARemovedGroup_LeavesItsItemsWithoutAGroup()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            string original = Text(documentId);
            Dialog dialog = await OpenEditorAsync(client, documentId, List, "Groups");
            await dialog.ItemAsync(0);
            await dialog.RemoveAsync();
            await dialog.OkAsync();
            Assert.True(await ClosedAsync(client));
            string text = Text(documentId);
            Assert.DoesNotContain("listViewGroup1", text, StringComparison.Ordinal);
            Assert.Contains("new System.Windows.Forms.ListViewItem(\"Apple\"),", text, StringComparison.Ordinal);
            Assert.Contains("new System.Windows.Forms.ListViewItem(\"Carrot\", listViewGroup2),", text, StringComparison.Ordinal);
            Assert.Equal(("listViewGroup2:Vegetables", "Apple:-1,Carrot:0,Salt:-1", 0), await ListAsync(documentId));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            dialog = await OpenEditorAsync(client, documentId, List, "Groups");
            await dialog.ItemAsync(0);
            await dialog.RemoveAsync();
            await dialog.AddAsync();
            await dialog.OkAsync();
            Assert.True(await ClosedAsync(client));
            text = Text(documentId);
            Assert.Contains("System.Windows.Forms.ListViewGroup listViewGroup1 = new System.Windows.Forms.ListViewGroup(\"ListViewGroup\", System.Windows.Forms.HorizontalAlignment.Left);", text, StringComparison.Ordinal);
            Assert.DoesNotContain("listViewGroup3", text, StringComparison.Ordinal);
            Assert.Contains("new System.Windows.Forms.ListViewItem(\"Apple\"),", text, StringComparison.Ordinal);
            Assert.Equal(("listViewGroup2:Vegetables,listViewGroup1:ListViewGroup", "Apple:-1,Carrot:0,Salt:-1", 0), await ListAsync(documentId));
        }
    }

    /// <summary>Cancel after a group was removed writes nothing, and the list is as it was: its groups, and its items in them.</summary>
    [Fact]
    public async Task Cancel_LeavesTheGroupsAndTheirItems()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            string original = Text(documentId);
            Dialog dialog = await OpenEditorAsync(client, documentId, List, "Groups");
            await dialog.ItemAsync(0);
            await dialog.RemoveAsync();
            await dialog.AddAsync();
            await dialog.CancelAsync();
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
            Assert.Equal((Original, "Apple:0,Carrot:1,Salt:-1", 0), await ListAsync(documentId));
        }
    }

    /// <summary>A list view without groups: its items are written as before (no group, no local), and it gets no Groups statement.</summary>
    [Fact]
    public async Task AListViewWithoutGroups_IsWrittenAsBefore()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            Dialog dialog = await OpenEditorAsync(client, documentId, "plainList", "Items");
            await dialog.AddAsync();
            await dialog.OkAsync();
            Assert.True(await ClosedAsync(client));
            string text = Text(documentId);
            Assert.DoesNotContain("plainList.Groups", text, StringComparison.Ordinal);
            Assert.Equal(3, (await ListAsync(documentId, "plainList")).Items.Split(',').Length);
            Assert.Contains("new System.Windows.Forms.ListViewItem(\"Apple\", listViewGroup1),", text, StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  Deleting a list view takes its groups with it: the locals, what was set on them, and the column it owns
    ///  (golden file); nothing of it is left to fail the load. One undo.
    /// </summary>
    [Fact]
    public async Task ADeletedListView_TakesItsGroupsLocals()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectAsync(client, documentId, List);
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.delete" });
            await AssertGoldenAsync("Delete_ListViewGroups", documentId);
            string text = Text(documentId);
            Assert.DoesNotContain("listViewGroup", text, StringComparison.Ordinal);
            Assert.DoesNotContain("produceList", text, StringComparison.Ordinal);
            Assert.Equal(0, (await ListAsync(documentId, "plainList")).Problems);
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.undo" });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A copy of a list view has groups of its own: pasted into the same form, the groups' locals are declared again
    ///  under new names and the copy's statements name those (golden file); the original keeps its groups and items.
    ///  Pasted into another form, the locals come with it under their own names. Both forms load.
    /// </summary>
    [Fact]
    public async Task ACopiedListView_HasItsOwnGroups()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectAsync(client, documentId, List);
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.copy" });
            await CallAsync(client, "clipboard/paste", new { documentId, parentId = root });
            await AssertGoldenAsync("Paste_ListViewGroups", documentId);
            string text = Text(documentId);
            Assert.Contains("System.Windows.Forms.ListViewGroup listViewGroup3 = new System.Windows.Forms.ListViewGroup(\"Fruit\", System.Windows.Forms.HorizontalAlignment.Left);", text, StringComparison.Ordinal);
            Assert.Contains("new System.Windows.Forms.ListViewItem(\"Apple\", listViewGroup3),", text, StringComparison.Ordinal);
            Assert.Equal((Original, "Apple:0,Carrot:1,Salt:-1", 0), await ListAsync(documentId));
            (string groups, string items, _) = await ListAsync(documentId, "listView1");
            Assert.Equal(Original, groups);
            Assert.Equal("Apple:0,Carrot:1,Salt:-1", items);
            DesignerFile file = _server.Documents.Find(documentId)!.File!;
            Assert.True(await Core.Platform.UiThread.Current.InvokeAsync(() => !ReferenceEquals(((ListView)file.Design!.Find(List)!).Groups[0], ((ListView)file.Design!.Find("listView1")!).Groups[0])));
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.undo" });
            Assert.Equal(original, Text(documentId));

            // Another form: the same clipboard, the locals under the names they had (the form has none of them).
            JsonElement other = await CallAsync(client, "document/open", new { path = "LoginForm.cs" });
            int otherId = other.GetProperty("documentId").GetInt32();
            await CallAsync(client, "clipboard/paste", new { documentId = otherId, parentId = other.GetProperty("rootComponentId").GetString() });
            string pasted = Text(otherId);
            Assert.Contains("System.Windows.Forms.ListViewGroup listViewGroup1 = new System.Windows.Forms.ListViewGroup(\"Fruit\", System.Windows.Forms.HorizontalAlignment.Left);", pasted, StringComparison.Ordinal);
            Assert.Contains("listViewGroup2.Name = \"listViewGroup2\";", pasted, StringComparison.Ordinal);
            Assert.Contains("new System.Windows.Forms.ListViewItem(\"Carrot\", listViewGroup2),", pasted, StringComparison.Ordinal);
            Assert.Equal((Original, "Apple:0,Carrot:1,Salt:-1", 0), await ListAsync(otherId));
        }
    }
}
