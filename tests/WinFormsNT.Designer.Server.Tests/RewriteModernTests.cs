// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Rewrite in Modern C#: the form's InitializeComponent rewritten in place, checked by loading it, one undo step.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class RewriteModernTests : FormServerTests
{
    [Fact]
    public async Task Rewrite_WritesModernCSharp_AsOneUndoStep()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string before = Text(documentId);
            JsonElement commands = await CallAsync(client, "command/list", new { documentId });
            Assert.Contains(commands.GetProperty("commands").EnumerateArray(), c => c.GetProperty("id").GetString() == "code.rewriteModern");

            await CallAsync(client, "command/invoke", new { documentId, commandId = "code.rewriteModern" });
            string text = Text(documentId);
            Assert.Contains("this.okButton = new();", text, StringComparison.Ordinal);
            Assert.Contains("this.okButton.Location = new(", text, StringComparison.Ordinal);
            Assert.DoesNotContain("new System.EventHandler", text, StringComparison.Ordinal);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    [Fact]
    public async Task RewriteShort_DropsThis_AndKeepsNamespacesTheFileDoesNotImport()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "command/invoke", new { documentId, commandId = "code.rewriteModernShort" });
            string text = Text(documentId);
            Assert.Contains("okButton = new();", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.okButton", text, StringComparison.Ordinal);
            // The corpus has no implicit usings, and LoginForm.Designer.cs no using: the names stay whole.
            Assert.Contains("private System.Windows.Forms.Button okButton;", text, StringComparison.Ordinal);
            Assert.Contains("System.Windows.Forms.AnchorStyles.Bottom", text, StringComparison.Ordinal);

            // Run again, nothing changes.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "code.rewriteModernShort" });
            Assert.Equal(text, Text(documentId));
        }
    }
}
