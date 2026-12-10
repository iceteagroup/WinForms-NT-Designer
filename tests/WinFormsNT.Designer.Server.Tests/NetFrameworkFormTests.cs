// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  A form of a .NET Framework 4.8 project (samples/NetFrameworkControls) in the designer, which runs on .NET 10: the
///  project's custom control loads on the server's winforms-nt, and edits are written back to the file.
/// </summary>
public sealed class NetFrameworkFormTests : FormServerTests
{
    private protected override SampleProject CreateSample() => SampleProject.Copy("NetFrameworkControls");

    [Fact]
    public async Task ANetFrameworkForm_Opens_WithItsCustomControl()
    {
        Assert.True(_server.Project!.Current!.Outputs.IsNetFramework);
        (TestClient client, int documentId, _) = await OpenAsync("DialForm");
        await using (client)
        {
            Assert.DoesNotContain(_server.Documents.Find(documentId)!.LoadDiagnostics, d => d.Severity == Protocol.Messages.DiagnosticSeverity.Error);
            object? dial = await Find(_server.Documents.Find(documentId)!.File!, "dial");
            Control control = Assert.IsAssignableFrom<Control>(dial);
            Assert.Equal("NetFrameworkControls.Dial", control.GetType().FullName);
            Assert.Equal(70, control.GetType().GetProperty("Value")!.GetValue(control));
        }
    }

    [Fact]
    public async Task AnEdit_IsWrittenToTheNetFrameworkForm()
    {
        (TestClient client, int documentId, _) = await OpenAsync("DialForm");
        await using (client)
        {
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "dial" }, name = "Value", value = "85" });

            Assert.Contains("this.dial.Value = 85;", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ControlsAddedFromTheToolbox_AreSaved_AndTheNetFrameworkProjectStillBuilds()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("DialForm");
        await using (client)
        {
            JsonElement toolbox = await CallAsync(client, "toolbox/list", new { documentId });
            Assert.Contains("NetFrameworkControls.Dial", toolbox.GetRawText(), StringComparison.Ordinal);

            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Button", bounds = new { x = 140, y = 100, width = 0, height = 0 }, parentId = root });
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "NetFrameworkControls.Dial", bounds = new { x = 220, y = 10, width = 0, height = 0 }, parentId = root });
            await CallAsync(client, "document/save", new { documentId });

            // System.Drawing.Point does not compile on .NET Framework with WinForms-NT: new code names it bare.
            string text = await File.ReadAllTextAsync(Path.Combine(_sample.Directory, "DialForm.Designer.cs"));
            Assert.DoesNotContain("System.Drawing.Point", text, StringComparison.Ordinal);
            Assert.DoesNotContain("System.Drawing.Size(", text, StringComparison.Ordinal);
            JsonElement build = await CallAsync(client, "project/build", new { });
            Assert.True(build.GetProperty("succeeded").GetBoolean(), build.GetRawText());
        }
    }
}
