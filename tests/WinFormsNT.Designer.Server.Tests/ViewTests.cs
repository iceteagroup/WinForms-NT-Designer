// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>The toolbar's view options: Visibility and the form theme. Neither changes the source.</summary>
[Collection(nameof(ProjectTests))]
public sealed class ViewTests : FormServerTests
{
    /// <summary>
    ///  A control whose Visible is false in the source is drawn (and hit) by default; Visibility hides it, and shows it
    ///  again. A reload keeps the choice.
    /// </summary>
    [Fact]
    public async Task Visibility_HidesAndShowsTheControlsThatAreNotVisible()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            (double x, double y) = Center(Array.Find(await SelectAsync(client, documentId, "okButton"), g => g.GetProperty("kind").GetString() == "selectionBorder"));
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Visible", value = false });
            Assert.Contains("this.okButton.Visible = false;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal("okButton", await HitAsync(client, documentId, x, y));

            string text = Text(documentId);
            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.showHidden" });
            Assert.Equal(root, await HitAsync(client, documentId, x, y));
            Assert.Equal(text, Text(documentId));

            // An edit reloads the design: the control stays hidden.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "cancelButton" }, name = "Text", value = "Quit" });
            Assert.Equal(root, await HitAsync(client, documentId, x, y));

            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.showHidden" });
            Assert.Equal("okButton", await HitAsync(client, documentId, x, y));
        }
    }

    /// <summary>The form theme lists winforms-nt's themes; choosing one checks it, and Default goes back.</summary>
    [Fact]
    public async Task TheFormTheme_IsOneOfWinFormsNTsThemes()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string[] themes = [.. (await CallAsync(client, "command/list", new { documentId })).GetProperty("commands").EnumerateArray()
                .Where(c => c.GetProperty("group").GetString() == "theme").Select(c => c.GetProperty("id").GetString()!)];
            Assert.Equal("view.theme:system", themes[0]);
            Assert.Contains("view.theme:windows11-dark", themes);

            string text = Text(documentId);
            try
            {
                await CallAsync(client, "command/invoke", new { documentId, commandId = "view.theme:windows11-dark" });
                JsonElement states = await CheckedAsync(client, "view.theme:windows11-dark");
                Assert.False(states.EnumerateArray().Single(s => s.GetProperty("id").GetString() == "view.theme:system").GetProperty("checked").GetBoolean());
                Assert.Equal(text, Text(documentId));
            }
            finally
            {
                await CallAsync(client, "command/invoke", new { documentId, commandId = "view.theme:system" });
            }

            await CheckedAsync(client, "view.theme:system");
        }
    }

    /// <summary>The command states of the first <c>commands/changed</c> in which <paramref name="commandId"/> is checked.</summary>
    private static async Task<JsonElement> CheckedAsync(TestClient client, string commandId)
    {
        while (true)
        {
            JsonElement states = Params(await client.WaitForNotificationAsync("commands/changed")).GetProperty("states");
            if (states.EnumerateArray().Any(s => s.GetProperty("id").GetString() == commandId && s.GetProperty("checked").GetBoolean()))
            {
                return states;
            }
        }
    }
}
