// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  A drop-down editor closes as a property grid closes it: when the user turns to something else (a
///  press outside it, another window; <c>editor/closeDropDown</c>) the editor keeps what was set in it, and an editor
///  that takes a value by a click alone keeps the value it had; Escape (<c>document/close</c>) cancels.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class DropDownCloseTests : FormServerTests
{
    private static readonly object s_none = new { ctrl = false, shift = false, alt = false, meta = false };

    private async Task<int> OpenAnchorAsync(TestClient client, int documentId)
    {
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "bodyLabel" }, name = "Anchor" });
        int editorId = opened.GetProperty("editorDocumentId").GetInt32();
        JsonElement size = opened.GetProperty("size");
        await CallAsync(client, "viewport/set", new { documentId = editorId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width = size.GetProperty("width").GetInt32(), height = size.GetProperty("height").GetInt32() });
        return editorId;
    }

    /// <summary>The anchor picker's focus starts on the top bar: Right goes to the right bar, Space turns it on.</summary>
    private async Task AnchorRightAsync(TestClient client, int editorId)
    {
        foreach ((string key, string code) in new[] { ("ArrowRight", "ArrowRight"), (" ", "Space") })
        {
            foreach (string kind in new[] { "down", "up" })
            {
                await CallAsync(client, "input/key", new { documentId = editorId, kind, key, code, modifiers = s_none });
            }
        }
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
        Documents.DesignDocument surface = _server.Documents.Find(editorId)!;
        System.Drawing.Size size = surface.Pixels.Size;
        byte[] rgba = new byte[size.Width * size.Height * 4];
        surface.Pixels.CopyTo(new System.Drawing.Rectangle(System.Drawing.Point.Empty, size), rgba);
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, name + ".png"), WinFormsNT.Designer.Server.Mcp.McpDesigner.Png(rgba, size));
    }

    [Fact]
    public async Task TheAnchorDropDown_ClosedByAPressOutside_KeepsTheAnchorsSet()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            string original = Text(documentId);
            int editorId = await OpenAnchorAsync(client, documentId);
            await SaveScreenshotAsync(editorId, "anchor-drop-down");
            await AnchorRightAsync(client, editorId);
            await SaveScreenshotAsync(editorId, "anchor-drop-down-right");

            client.Notifications.Clear();
            await CallAsync(client, "editor/closeDropDown", new { documentId = editorId });
            JsonElement closed = Params(await client.WaitForNotificationAsync("editor/closed"));
            Assert.True(closed.GetProperty("committed").GetBoolean());
            string text = Text(documentId);
            Assert.Matches(@"this\.bodyLabel\.Anchor = \(\(System\.Windows\.Forms\.AnchorStyles\)\(\(\(System\.Windows\.Forms\.AnchorStyles\.Top \| System\.Windows\.Forms\.AnchorStyles\.Left\)\s*\| System\.Windows\.Forms\.AnchorStyles\.Right\)\)\);", text);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    [Fact]
    public async Task TheAnchorDropDown_ClosedByEscape_WritesNothing()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            string original = Text(documentId);
            int editorId = await OpenAnchorAsync(client, documentId);
            await AnchorRightAsync(client, editorId);

            client.Notifications.Clear();
            await CallAsync(client, "document/close", new { documentId = editorId });
            Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>A one-click editor (Dock) closed by a press outside without a pick keeps the value it had: nothing is written.</summary>
    [Fact]
    public async Task TheDockDropDown_ClosedByAPressOutsideWithoutAPick_WritesNothing()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "bodyLabel" }, name = "Dock" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();

            client.Notifications.Clear();
            await CallAsync(client, "editor/closeDropDown", new { documentId = editorId });
            Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A drop-down is made as wide as the grid's value column when that is wider, as a property grid makes it;
    ///  a narrower column leaves the editor's own width.
    /// </summary>
    [Fact]
    public async Task ADropDown_IsAsWideAsTheValueColumn_WhenThatIsWider()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            JsonElement wide = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "bodyLabel" }, name = "Anchor", dropDownWidth = 220 });
            Assert.Equal(220, wide.GetProperty("size").GetProperty("width").GetInt32());
            int editorId = wide.GetProperty("editorDocumentId").GetInt32();
            JsonElement size = wide.GetProperty("size");
            await CallAsync(client, "viewport/set", new { documentId = editorId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width = size.GetProperty("width").GetInt32(), height = size.GetProperty("height").GetInt32() });
            await SaveScreenshotAsync(editorId, "anchor-drop-down-wide");
            client.Notifications.Clear();
            await CallAsync(client, "document/close", new { documentId = editorId });
            await client.WaitForNotificationAsync("editor/closed");

            JsonElement narrow = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "bodyLabel" }, name = "Anchor", dropDownWidth = 40 });
            Assert.True(narrow.GetProperty("size").GetProperty("width").GetInt32() > 40);
            client.Notifications.Clear();
            await CallAsync(client, "document/close", new { documentId = narrow.GetProperty("editorDocumentId").GetInt32() });
            await client.WaitForNotificationAsync("editor/closed");
        }
    }

    /// <summary>
    ///  A multiple selection: the anchor editor edits both labels, as a property grid does, and the anchors are
    ///  written to each in one undo step. An image property is edited one component at a time (no editor listed).
    /// </summary>
    [Fact]
    public async Task TheAnchorEditor_OfTwoLabels_WritesBoth()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement list = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "titleLabel", "bodyLabel" } });
            JsonElement[] items = [.. list.GetProperty("properties").EnumerateArray()];
            Assert.Equal("dropDown", items.Single(i => i.GetProperty("name").GetString() == "Anchor").GetProperty("editor").GetString());
            Assert.Equal("none", items.Single(i => i.GetProperty("name").GetString() == "Image").GetProperty("editor").GetString());

            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "titleLabel", "bodyLabel" }, name = "Anchor" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();
            JsonElement size = opened.GetProperty("size");
            await CallAsync(client, "viewport/set", new { documentId = editorId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width = size.GetProperty("width").GetInt32(), height = size.GetProperty("height").GetInt32() });
            await AnchorRightAsync(client, editorId);
            client.Notifications.Clear();
            await CallAsync(client, "editor/closeDropDown", new { documentId = editorId });
            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            string text = Text(documentId);
            Assert.Matches(@"this\.titleLabel\.Anchor = .*AnchorStyles\.Right", text);
            Assert.Matches(@"this\.bodyLabel\.Anchor = .*AnchorStyles\.Right", text);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }
}
