// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The designer's editors are drawn in the IDE's light or dark theme (the client's, <c>session/setTheme</c>): a
///  drop-down editor and a dialog editor open in it and follow a change while open. The designed form keeps its own
///  theme (the toolbar's form theme), whatever the IDE's is.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class EditorThemeTests : FormServerTests
{
    private async Task<int> OpenEditorAsync(TestClient client, int documentId, string component, string property)
        => (await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { component }, name = property })).GetProperty("editorDocumentId").GetInt32();

    /// <summary>The theme set on a document's root form (null: it has none of its own and follows the application's).</summary>
    private Task<string?> ThemeOfAsync(int documentId)
        => UiThread.Current.InvokeAsync(() => Application.GetThemeName(_server.Documents.Find(documentId)!.Form));

    private async Task CloseAsync(TestClient client, int editorId)
    {
        await CallAsync(client, "document/close", new { documentId = editorId });
        Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
    }

    [Theory]
    [InlineData("BackColor")] // a drop-down editor
    [InlineData("Font")] // a dialog editor (FontDialog.ShowDialog)
    public async Task AnEditor_IsDrawnInTheIdesTheme_AndFollowsItsChange_WhileTheDesignedFormKeepsItsOwn(string property)
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            await CallAsync(client, "session/setTheme", new { theme = "dark" });
            int editorId = await OpenEditorAsync(client, documentId, "titleLabel", property);
            Assert.Equal("designer-dark", await ThemeOfAsync(editorId));
            Assert.Null(await ThemeOfAsync(documentId));

            // No size grip: a dialog that can be sized is sized by its borders.
            Assert.Equal(SizeGripStyle.Hide, await UiThread.Current.InvokeAsync(() => _server.Documents.Find(editorId)!.Form.SizeGripStyle));

            await CallAsync(client, "session/setTheme", new { theme = "light" });
            Assert.Equal("designer-light", await ThemeOfAsync(editorId));
            Assert.Null(await ThemeOfAsync(documentId));

            await CloseAsync(client, editorId);
        }
    }

    /// <summary>A form theme picked in the toolbar draws the designed form, not the editors: they stay in the IDE's theme.</summary>
    [Fact]
    public async Task TheFormTheme_LeavesTheEditorsInTheIdesTheme()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            try
            {
                await CallAsync(client, "command/invoke", new { documentId, commandId = "view.theme:windows11-dark" });
                int editorId = await OpenEditorAsync(client, documentId, "titleLabel", "BackColor");
                Assert.Equal("designer-light", await ThemeOfAsync(editorId));
                Assert.Equal("windows11-dark", await UiThread.Current.InvokeAsync(() => Application.ThemeName));
                await CloseAsync(client, editorId);
            }
            finally
            {
                // The form theme is the process's: the next tests start from the default.
                await CallAsync(client, "command/invoke", new { documentId, commandId = "view.theme:system" });
            }
        }
    }
}
