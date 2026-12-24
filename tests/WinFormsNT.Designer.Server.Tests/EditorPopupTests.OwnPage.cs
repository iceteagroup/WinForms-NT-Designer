// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  A dialog shown by a page of its own (VS Code's modal editor), and its document while it is open: edits from
///  elsewhere are refused, and what the host sends is held until the dialog has ended.
/// </summary>
public sealed partial class EditorPopupTests
{
    private async Task<JsonElement> RefusedAsync(TestClient client, string method, object parameters)
    {
        JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9001, method, @params = parameters }));
        Assert.True(response.TryGetProperty("error", out JsonElement error), $"{method} was not refused.");
        return error;
    }

    /// <summary>
    ///  <c>document/attach</c> of the editor's surface moves the dialog to the session that asks: it is told the client
    ///  area, gets the frames and the input, and is told the end; the first session can take the dialog back.
    /// </summary>
    [Fact]
    public async Task ADialog_MovesToThePageThatAttachesIt_AndBack()
    {
        (TestClient owner, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (owner)
        {
            await using TestClient page = await TestClient.ConnectAsync(_server.Port, Token);
            await page.RequestAsync(TestClient.InitializeJson);
            Dialog atOwner = await OpenStylesAsync(owner, documentId);
            int editorId = atOwner.EditorId;

            JsonElement editor = (await CallAsync(page, "document/attach", new { documentId = editorId })).GetProperty("editor");
            Assert.Equal(editorId, editor.GetProperty("editorDocumentId").GetInt32());
            JsonElement content = editor.GetProperty("content");
            (int Width, int Height, int Top) client = await atOwner.ReadAsync(d => (d.ClientSize.Width, d.ClientSize.Height, d.PointToScreen(System.Drawing.Point.Empty).Y - d.Top));
            Assert.Equal(client, (content.GetProperty("width").GetInt32(), content.GetProperty("height").GetInt32(), content.GetProperty("y").GetInt32()));

            Dialog atPage = new(this, page, editorId);
            Popup list = await DropShowAsync(atPage);
            await FrameAsync(page, list.SurfaceId);
            await atPage.KeyAsync("Escape");

            await CallAsync(owner, "document/attach", new { documentId = editorId });
            list = await DropShowAsync(atOwner);
            await FrameAsync(owner, list.SurfaceId);
            await atOwner.KeyAsync("Escape");
            await atOwner.ClickAsync("cancel");
            Assert.False(await ClosedAsync(owner));
        }
    }

    /// <summary>While the dialog is open its document refuses edits; it takes them again when the dialog has ended.</summary>
    [Fact]
    public async Task WhileADialogIsOpen_ItsDocumentRefusesEdits()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            Dialog dialog = await OpenStylesAsync(client, documentId);
            object edit = new { documentId, componentIds = new[] { "saveButton" }, name = "Text", value = "Go" };
            JsonElement error = await RefusedAsync(client, "property/set", edit);
            Assert.Equal(RpcErrorCodes.DocumentReadOnly, error.GetProperty("code").GetInt32());
            Assert.Equal(DocumentHost.DialogOpenReason, error.GetProperty("message").GetString());
            Assert.Equal(original, Text(documentId));

            await dialog.ClickAsync("cancel");
            Assert.False(await ClosedAsync(client));
            await CallAsync(client, "property/set", edit);
            Assert.Contains("\"Go\"", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  The host's new text of the form comes while the dialog is open: held, then applied before the dialog's value
    ///  is written, so both are in the file.
    /// </summary>
    [Fact]
    public async Task TheHostsTextUnderADialog_IsAppliedBeforeItsValue()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            string original = Text(documentId);
            string path = Path.Combine(_sample.Directory, "ListGroupsForm.Designer.cs");
            string changed = original.Replace("Groups of a list", "Changed outside", StringComparison.Ordinal);
            Assert.NotEqual(original, changed);

            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "plainList" }, name = "Items" });
            Dialog dialog = new(this, client, opened.GetProperty("editorDocumentId").GetInt32());
            await CallAsync(client, "document/reload", new { documentId, path, text = changed });
            Assert.Equal(original, Text(documentId));

            async Task PressAsync(string text)
            {
                System.Drawing.Rectangle at = await dialog.BoundsAsync(d => Descendants(d).OfType<Button>().First(b => b.Visible && b.Text.Replace("&", string.Empty, StringComparison.Ordinal) == text));
                await dialog.ClickAsync(at.X + (at.Width / 2), at.Y + (at.Height / 2));
            }

            await PressAsync("Remove");
            await PressAsync("OK");
            Assert.True(await ClosedAsync(client));
            string both = Text(documentId);
            Assert.Contains("Changed outside", both, StringComparison.Ordinal);
            Assert.DoesNotContain("\"One\"", both, StringComparison.Ordinal);
            Assert.Contains("\"Two\"", both, StringComparison.Ordinal);
        }
    }

    /// <summary>The component of the dialog is gone from the host's text: the dialog's value is dropped, not written.</summary>
    [Fact]
    public async Task ADialogWhoseComponentWasRemovedOutside_WritesNothing()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListGroupsForm");
        await using (client)
        {
            string path = Path.Combine(_sample.Directory, "ListGroupsForm.Designer.cs");
            string without = string.Join('\n', Text(documentId).Split('\n').Where(l => !l.Contains("plainList", StringComparison.Ordinal)));
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "plainList" }, name = "Items" });
            Dialog dialog = new(this, client, opened.GetProperty("editorDocumentId").GetInt32());
            await CallAsync(client, "document/reload", new { documentId, path, text = without });

            foreach (string text in new[] { "Remove", "OK" })
            {
                System.Drawing.Rectangle at = await dialog.BoundsAsync(d => Descendants(d).OfType<Button>().First(b => b.Visible && b.Text.Replace("&", string.Empty, StringComparison.Ordinal) == text));
                await dialog.ClickAsync(at.X + (at.Width / 2), at.Y + (at.Height / 2));
            }

            Assert.False(await ClosedAsync(client));
            Assert.Equal(without, Text(documentId));
        }
    }

    /// <summary><c>viewport/set</c> with <c>fill</c>: a resizable dialog gets the page's size; one that is not keeps its own.</summary>
    [Theory]
    [InlineData("ListGroupsForm", "plainList", "Items", true)]
    [InlineData("LayoutGridForm", Table, "ColumnStyles", false)]
    public async Task ADialogThatFillsItsPage_IsResizedWhenItMayBe(string form, string component, string property, bool resizable)
    {
        (TestClient client, int documentId, _) = await OpenAsync(form);
        await using (client)
        {
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { component }, name = property });
            Dialog dialog = new(this, client, opened.GetProperty("editorDocumentId").GetInt32());
            Assert.Equal(resizable, opened.GetProperty("resizable").GetBoolean());
            System.Drawing.Size before = await dialog.ReadAsync(d => d.ClientSize);
            System.Drawing.Size page = new(before.Width + 120, before.Height + 90);
            await CallAsync(client, "viewport/set", new { documentId = dialog.EditorId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width = page.Width, height = page.Height, visibleArea = new { x = 0, y = 0, width = page.Width, height = page.Height }, fill = true });
            Assert.Equal(resizable ? page : before, await dialog.ReadAsync(d => d.ClientSize));
            await CallAsync(client, "document/close", new { documentId = dialog.EditorId });
            Assert.False(await ClosedAsync(client));
        }
    }
}
