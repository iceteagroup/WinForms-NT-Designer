// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Protocol.JsonRpc;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  a document the host holds read-only (<c>document/setReadOnly</c>) refuses every
///  edit with <c>DocumentReadOnly</c> and the reason, still takes the host's text, tells its owner and its attached
///  views, and edits again once it is released.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class ReadOnlyTests : FormServerTests
{
    private const string Reason = "Read-only while debugging";

    private protected override HostKind Host => HostKind.VSCode;

    private int _id = 500;

    /// <summary>The error of a request that must be refused.</summary>
    private async Task<JsonElement> ErrorAsync(TestClient client, string method, object parameters)
    {
        JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++_id, method, @params = parameters }));
        Assert.True(response.TryGetProperty("error", out JsonElement error), $"{method} was not refused.");
        return error;
    }

    private async Task AssertReadOnlyAsync(TestClient client, string method, object parameters, string reason = Reason)
    {
        JsonElement error = await ErrorAsync(client, method, parameters);
        Assert.True(RpcErrorCodes.DocumentReadOnly == error.GetProperty("code").GetInt32(), $"{method}: {error}");
        Assert.Equal(reason, error.GetProperty("message").GetString());
    }

    private static bool Enabled(JsonElement states, string id)
        => states.EnumerateArray().Single(s => s.GetProperty("id").GetString() == id).GetProperty("enabled").GetBoolean();

    private static bool Has(JsonElement[] glyphs, string kind) => glyphs.Any(g => g.GetProperty("kind").GetString() == kind);

    [Fact]
    public async Task AReadOnlyDocument_RefusesEveryEdit_WithItsReason()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            // An edit first, so there is something to undo, and a drag begun while the document could be edited.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "cancelButton" }, name = "Text", value = "Quit" });
            client.Notifications.Clear();
            JsonElement[] glyphs = await SelectAsync(client, documentId, "userTextBox");
            Assert.True(Has(glyphs, "grabHandle"));
            Assert.True(Has(glyphs, "smartTag"));
            string session = (await CallAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "okButton" }, pointer = new { x = 0, y = 0 } })).GetProperty("sessionId").GetString()!;
            client.Notifications.Clear();

            await CallAsync(client, "document/setReadOnly", new { documentId, readOnly = true, reason = Reason });
            JsonElement changed = Params(await client.WaitForNotificationAsync("document/readOnlyChanged"));
            Assert.Equal(documentId, changed.GetProperty("documentId").GetInt32());
            Assert.True(changed.GetProperty("readOnly").GetBoolean());
            Assert.Equal(Reason, changed.GetProperty("reason").GetString());

            // Nothing that edits is shown: no handles, no smart tag; the border stays. The editing commands are disabled.
            glyphs = Glyphs(await client.WaitForNotificationAsync("glyphs/update"));
            Assert.True(Has(glyphs, "selectionBorder"));
            Assert.False(Has(glyphs, "grabHandle"));
            Assert.False(Has(glyphs, "smartTag"));
            JsonElement states = Params(await client.WaitForNotificationAsync("commands/changed")).GetProperty("states");
            Assert.All(new[] { "edit.undo", "edit.delete", "edit.cut", "edit.paste", "edit.moveLeft", "edit.nudgeLeft", "format.lockControls" }, id => Assert.False(Enabled(states, id), id));
            Assert.All(new[] { "edit.copy", "edit.selectAll", "edit.selectNext", "view.snapToGrid", "view.tabOrder", "view.showHidden" }, id => Assert.True(Enabled(states, id), id));

            string text = Text(documentId);
            var ids = new[] { "okButton" };
            var bounds = new[] { new { componentId = "okButton", bounds = new { x = 40, y = 80, width = 75, height = 23 } } };
            (string Method, object Parameters)[] edits =
            [
                ("property/set", new { documentId, componentIds = ids, name = "Text", value = "Go" }),
                ("property/set", new { documentId, componentIds = ids, name = "Name", value = "goButton" }),
                ("property/set", new { documentId, componentIds = ids, name = "Locked", value = true }),
                ("property/reset", new { documentId, componentIds = ids, name = "Text" }),
                ("property/openEditor", new { documentId, componentIds = ids, name = "Anchor" }),
                ("component/delete", new { documentId, componentIds = ids }),
                ("component/add", new { documentId, toolboxItemId = "System.Windows.Forms.CheckBox", bounds = new { x = 30, y = 60, width = 0, height = 0 }, parentId = root }),
                ("component/move", new { documentId, componentIds = ids, parentId = root, index = 0 }),
                ("clipboard/cut", new { documentId, componentIds = ids }),
                ("clipboard/paste", new { documentId }),
                ("undo", new { documentId }),
                ("redo", new { documentId }),
                ("drag/begin", new { documentId, kind = "move", componentIds = ids, pointer = new { x = 0, y = 0 } }),
                ("drag/commit", new { sessionId = session, bounds }),
                ("action/invoke", new { documentId, componentId = "userTextBox", actionId = "x" }),
                ("adorner/click", new { documentId, adornerId = "okButton:x" }),
                ("adorner/drag", new { documentId, adornerId = "okButton:x", delta = new { x = 1, y = 0 } }),
                ("tabOrder/set", new { documentId, componentId = "okButton" }),
                ("guide/set", new { documentId, guides = Array.Empty<object>() }),
                ("guide/move", new { documentId, from = new { orientation = "vertical", position = 10 }, to = new { orientation = "vertical", position = 20 } }),
                ("event/set", new { documentId, componentId = "cancelButton", eventName = "Click", handler = "" }),
                ("event/set", new { documentId, componentId = "okButton", eventName = "Click", handler = (string?)null }),
                ("command/invoke", new { documentId, commandId = "edit.undo" }),
                ("command/invoke", new { documentId, commandId = "format.lockControls" }),
            ];
            foreach ((string method, object parameters) in edits)
            {
                await AssertReadOnlyAsync(client, method, parameters);
                Assert.Equal(text, Text(documentId));
            }

            // The selection moves to okButton for the commands that act on it.
            client.Notifications.Clear();
            await SelectAsync(client, documentId, "okButton");
            foreach (string commandId in new[] { "edit.delete", "edit.cut", "edit.moveRight", "edit.nudgeLeft", "format.bringToFront" })
            {
                await AssertReadOnlyAsync(client, "command/invoke", new { documentId, commandId });
                Assert.Equal(text, Text(documentId));
            }

            // What only looks is answered: the lists, copy, a view command, and the handler an event has.
            Assert.NotEmpty((await CallAsync(client, "property/list", new { documentId, componentIds = ids })).GetProperty("properties").EnumerateArray());
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = ids });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.snapToGrid" });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.selectAll" });
            JsonElement shown = await CallAsync(client, "event/set", new { documentId, componentId = "okButton", eventName = "", handler = "" });
            Assert.Equal("okButton_Click", shown.GetProperty("handler").GetString());
            Assert.True(shown.GetProperty("line").GetInt32() > 0);
            Assert.Equal(text, Text(documentId));

            // The host's own text is still taken (the roll-back of a refused edit, a change in the IDE's editor).
            string fromHost = text.Replace("this.okButton.Text = \"Sign in\";", "this.okButton.Text = \"Enter\";", StringComparison.Ordinal);
            Assert.NotEqual(text, fromHost);
            await CallAsync(client, "document/reload", new { documentId, path = Path.Combine(_sample.Directory, "LoginForm.Designer.cs"), text = fromHost });
            Assert.Equal(fromHost, Text(documentId));

            // The glyphs sent after that reload are a read-only document's still.
            client.Notifications.Clear();
            glyphs = await SelectAsync(client, documentId, "userTextBox");
            Assert.False(Has(glyphs, "grabHandle"));
            Assert.False(Has(glyphs, "smartTag"));

            // Released: the page is told, the handles are back, and edits work.
            client.Notifications.Clear();
            await CallAsync(client, "document/setReadOnly", new { documentId, readOnly = false });
            changed = Params(await client.WaitForNotificationAsync("document/readOnlyChanged"));
            Assert.False(changed.GetProperty("readOnly").GetBoolean());
            Assert.False(changed.TryGetProperty("reason", out JsonElement none) && none.ValueKind != JsonValueKind.Null);
            glyphs = Glyphs(await client.WaitForNotificationAsync("glyphs/update"));
            Assert.True(Has(glyphs, "grabHandle"));
            Assert.True(Has(glyphs, "smartTag"));
            Assert.True(Enabled(Params(await client.WaitForNotificationAsync("commands/changed")).GetProperty("states"), "edit.delete"));
            await CallAsync(client, "property/set", new { documentId, componentIds = ids, name = "Text", value = "Go" });
            Assert.Contains("this.okButton.Text = \"Go\";", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AnAttachedView_IsTold_AndItsEditsAreRefused()
    {
        (TestClient owner, int documentId, _) = await OpenAsync("LoginForm");
        await using (owner)
        {
            await using TestClient view = await TestClient.ConnectAsync(_server.Port, Token);
            await view.RequestAsync(TestClient.InitializeJson);
            JsonElement attached = await CallAsync(view, "document/attach", new { documentId });
            Assert.False(attached.TryGetProperty("readOnlyReason", out JsonElement editable) && editable.ValueKind != JsonValueKind.Null);

            await CallAsync(owner, "document/setReadOnly", new { documentId, readOnly = true, reason = Reason });
            JsonElement told = Params(await view.WaitForNotificationAsync("document/readOnlyChanged"));
            Assert.True(told.GetProperty("readOnly").GetBoolean());
            Assert.Equal(Reason, told.GetProperty("reason").GetString());

            // The view's requests act on the owner's document: refused the same.
            string text = Text(documentId);
            await AssertReadOnlyAsync(view, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Text", value = "Go" });
            await AssertReadOnlyAsync(view, "property/openEditor", new { documentId, componentIds = new[] { "okButton" }, name = "Anchor" });
            Assert.Equal(text, Text(documentId));

            // A view that attaches now learns it from the answer.
            await using TestClient late = await TestClient.ConnectAsync(_server.Port, Token);
            await late.RequestAsync(TestClient.InitializeJson);
            Assert.Equal(Reason, (await CallAsync(late, "document/attach", new { documentId })).GetProperty("readOnlyReason").GetString());

            // A view may release it too (the host's message reaches whichever page it has): both are told.
            Assert.True(Params(await owner.WaitForNotificationAsync("document/readOnlyChanged")).GetProperty("readOnly").GetBoolean());
            await CallAsync(view, "document/setReadOnly", new { documentId, readOnly = false });
            Assert.False(Params(await owner.WaitForNotificationAsync("document/readOnlyChanged")).GetProperty("readOnly").GetBoolean());
            Assert.False(Params(await view.WaitForNotificationAsync("document/readOnlyChanged")).GetProperty("readOnly").GetBoolean());
            await CallAsync(view, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Text", value = "Go" });
            Assert.Contains("this.okButton.Text = \"Go\";", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task WithoutAReason_TheDefaultOneIsGiven_AndAnUnknownDocumentIsNotFound()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "document/setReadOnly", new { documentId, readOnly = true });
            Assert.Equal(Documents.DocumentHost.DefaultReadOnlyReason, Params(await client.WaitForNotificationAsync("document/readOnlyChanged")).GetProperty("reason").GetString());
            await AssertReadOnlyAsync(client, "undo", new { documentId }, Documents.DocumentHost.DefaultReadOnlyReason);

            // Said again with a reason: the reason is the new one.
            await CallAsync(client, "document/setReadOnly", new { documentId, readOnly = true, reason = "  " + Reason + " " });
            Assert.Equal(Reason, Params(await client.WaitForNotificationAsync("document/readOnlyChanged")).GetProperty("reason").GetString());
            await AssertReadOnlyAsync(client, "undo", new { documentId });

            Assert.Equal(RpcErrorCodes.NotFound, (await ErrorAsync(client, "document/setReadOnly", new { documentId = documentId + 1000, readOnly = true })).GetProperty("code").GetInt32());
        }
    }

    /// <summary>Cut is refused before it copies: the clipboard keeps what it had (the command and the request).</summary>
    [Fact]
    public async Task ARefusedCut_LeavesTheClipboard()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "cancelButton" } });
            Assert.Equal(["cancelButton"], _server.Documents.Clipboard.Items.Select(i => i.Name));
            client.Notifications.Clear();
            await SelectAsync(client, documentId, "okButton");
            await CallAsync(client, "document/setReadOnly", new { documentId, readOnly = true, reason = Reason });

            string text = Text(documentId);
            await AssertReadOnlyAsync(client, "command/invoke", new { documentId, commandId = "edit.cut" });
            await AssertReadOnlyAsync(client, "clipboard/cut", new { documentId, componentIds = new[] { "okButton" } });
            Assert.Equal(["cancelButton"], _server.Documents.Clipboard.Items.Select(i => i.Name));
            Assert.Equal(text, Text(documentId));

            // Copy is no edit: it still replaces the clipboard.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.copy" });
            Assert.Equal(["okButton"], _server.Documents.Clipboard.Items.Select(i => i.Name));
        }
    }

    /// <summary>An editor open when the document becomes read-only is closed without a value.</summary>
    [Fact]
    public async Task AnOpenTypeEditor_IsCancelled_WhenTheDocumentBecomesReadOnly()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string text = Text(documentId);
            int editorId = (await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "okButton" }, name = "Anchor" })).GetProperty("editorDocumentId").GetInt32();
            await CallAsync(client, "document/setReadOnly", new { documentId, readOnly = true, reason = Reason });
            JsonElement closed = Params(await client.WaitForNotificationAsync("editor/closed"));
            Assert.Equal(editorId, closed.GetProperty("editorDocumentId").GetInt32());
            Assert.False(closed.GetProperty("committed").GetBoolean());
            Assert.Equal(text, Text(documentId));
        }
    }

    /// <summary>event/set goes to the handler the event has, by name too; another method, though it exists, is an edit.</summary>
    [Fact]
    public async Task EventSet_GoesToTheEventsOwnHandlerOnly()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "document/setReadOnly", new { documentId, readOnly = true, reason = Reason });
            string text = Text(documentId);
            JsonElement shown = await CallAsync(client, "event/set", new { documentId, componentId = "okButton", eventName = "Click", handler = "okButton_Click" });
            Assert.Equal("okButton_Click", shown.GetProperty("handler").GetString());

            // okButton_Click exists and fits, but it is not cancelButton's handler: wiring it is an edit.
            await AssertReadOnlyAsync(client, "event/set", new { documentId, componentId = "cancelButton", eventName = "Click", handler = "okButton_Click" });
            await AssertReadOnlyAsync(client, "event/set", new { documentId, componentId = "okButton", eventName = "Click", handler = "anotherHandler" });
            Assert.Equal(text, Text(documentId));
        }
    }

    /// <summary>A reason longer than the server keeps is cut.</summary>
    [Fact]
    public async Task ALongReason_IsCut()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string reason = new('r', Documents.DocumentHost.MaxReadOnlyReasonLength + 100);
            await CallAsync(client, "document/setReadOnly", new { documentId, readOnly = true, reason });
            string kept = Params(await client.WaitForNotificationAsync("document/readOnlyChanged")).GetProperty("reason").GetString()!;
            Assert.Equal(reason[..Documents.DocumentHost.MaxReadOnlyReasonLength], kept);
            await AssertReadOnlyAsync(client, "undo", new { documentId }, kept);
        }
    }
}
