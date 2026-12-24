// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Server.Hosting;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Forms whose design is in Form1.Designer.xaml: converted there and back, edited, undone, saved and reloaded in the
///  server as a form in code is.
/// </summary>
public abstract class XamlFormTests : FormServerTests
{
    private readonly Func<string, bool> _hasLoader = DocumentHost.HasLoader;

    private protected override bool Mcp => true;

    private protected DesignerFile File(int documentId) => _server.Documents.Find(documentId)!.File!;

    private protected string OnDisk(string name) => Path.Combine(_sample.Directory, name);

    private protected Task ConvertAsync(TestClient client, int documentId, bool toXaml = true)
    {
        // The winforms-nt release the samples reference may be one without XamlLoader.
        DocumentHost.HasLoader = _ => true;
        return CallAsync(client, "command/invoke", new { documentId, commandId = toXaml ? "code.convertToXaml" : "code.convertToCode" });
    }

    private protected Task SetAsync(TestClient client, int documentId, string id, string name, string value)
        => CallAsync(client, "property/set", new { documentId, componentIds = new[] { id }, name, value });

    public override async Task DisposeAsync()
    {
        DocumentHost.HasLoader = _hasLoader;
        await base.DisposeAsync();
    }
}

[Collection(nameof(ProjectTests))]
public sealed class XamlTests : XamlFormTests
{
    [Fact]
    public async Task Convert_WritesTheXaml_UndoesAndSaves_AndGoesBackToCode()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            DesignerFile file = File(documentId);
            string code = file.Text;
            await ConvertAsync(client, documentId);
            Assert.True(file.IsXaml);
            Assert.Contains("components = System.Windows.Forms.XamlLoader.Load(this, typeof(LoginForm));", file.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.okButton.Location", file.Text, StringComparison.Ordinal);
            Assert.Contains("<Button x:Name=\"okButton\"", file.XamlText, StringComparison.Ordinal);
            Assert.False(System.IO.File.Exists(file.XamlPath));

            // The host is sent the XAML, and the form's code file.
            JsonElement source = await CallAsync(client, "document/source", new { documentId });
            Assert.EndsWith("LoginForm.Designer.xaml", source.GetProperty("path").GetString(), StringComparison.Ordinal);
            Assert.Equal(file.XamlText, source.GetProperty("text").GetString());
            Assert.EndsWith("LoginForm.cs", source.GetProperty("codePath").GetString(), StringComparison.Ordinal);

            await CallAsync(client, "undo", new { documentId });
            Assert.False(file.IsXaml);
            Assert.Equal(code, file.Text);
            await CallAsync(client, "redo", new { documentId });
            Assert.True(file.IsXaml);

            await CallAsync(client, "document/save", new { documentId });
            Assert.Equal(file.XamlText, await System.IO.File.ReadAllTextAsync(file.XamlPath));
            Assert.Equal(file.Text, await System.IO.File.ReadAllTextAsync(file.DesignerPath));

            await ConvertAsync(client, documentId, toXaml: false);
            Assert.False(file.IsXaml);
            Assert.Contains("this.okButton.Location = new System.Drawing.Point(", file.Text, StringComparison.Ordinal);
            await CallAsync(client, "document/save", new { documentId });
            Assert.False(System.IO.File.Exists(file.XamlPath));
        }
    }

    [Fact]
    public async Task Edits_ChangeTheXamlAlone()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            DesignerFile file = File(documentId);
            await ConvertAsync(client, documentId);
            string designer = file.Text, xaml = file.XamlText!;

            await SetAsync(client, documentId, "userLabel", "Text", "Login & more:");
            Assert.Equal(xaml.Replace("Text=\"User name:\"", "Text=\"Login &amp; more:\"", StringComparison.Ordinal), file.XamlText);
            await SetAsync(client, documentId, "userLabel", "Name", "loginLabel");
            Assert.Contains("x:Name=\"loginLabel\"", file.XamlText, StringComparison.Ordinal);

            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Timer", bounds = new { x = 0, y = 0, width = 0, height = 0 } });
            Assert.Contains("<Timer x:Name=\"timer1\"", file.XamlText, StringComparison.Ordinal);
            await CallAsync(client, "component/delete", new { documentId, componentIds = new[] { "rememberCheckBox" } });
            Assert.DoesNotContain("rememberCheckBox", file.XamlText, StringComparison.Ordinal);
            Assert.DoesNotContain("rememberCheckBox", file.Text, StringComparison.Ordinal);

            for (int i = 0; i < 4; i++)
            {
                await CallAsync(client, "undo", new { documentId });
            }

            Assert.Equal(xaml, file.XamlText);
            Assert.Equal(designer, file.Text);
        }
    }

    [Fact]
    public async Task ANewHandler_IsAnAttributeAndAStub()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            DesignerFile file = File(documentId);
            await ConvertAsync(client, documentId);
            await CallAsync(client, "event/set", new { documentId, componentId = "userTextBox", eventName = "TextChanged", handler = "" });
            Assert.Contains("TextChanged=\"userTextBox_TextChanged\"", file.XamlText, StringComparison.Ordinal);
            Assert.Contains("void userTextBox_TextChanged(object sender, EventArgs e)", file.CodeText, StringComparison.Ordinal);
        }
    }

    /// <summary>What is typed in the XAML in the host reloads the design; XAML that does not parse is an error at its line, and edits wait.</summary>
    [Fact]
    public async Task TheHostsXaml_ReloadsTheDesign()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            DesignerFile file = File(documentId);
            await ConvertAsync(client, documentId);
            string xaml = file.XamlText!;
            await CallAsync(client, "document/reload", new { documentId, path = file.XamlPath, text = xaml.Replace("Text=\"User name:\"", "Text=\"Typed\"", StringComparison.Ordinal) });
            Assert.Equal("Typed", ((System.Windows.Forms.Control)(await Find(file, "userLabel"))!).Text);

            await CallAsync(client, "document/reload", new { documentId, path = file.XamlPath, text = xaml.Replace("</Form>", "", StringComparison.Ordinal) });
            Assert.Contains(file.Design!.Diagnostics, d => d.Code == "WFD4008" && d.Path == file.XamlPath && d.Line > 0);

            await CallAsync(client, "document/reload", new { documentId, path = file.XamlPath, text = xaml });
            Assert.DoesNotContain(file.Design!.Diagnostics, d => d.Code == "WFD4008");
        }
    }

    [Fact]
    public async Task AnInheritedForm_KeepsTheBasesValuesOut()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            DesignerFile file = File(documentId);
            await ConvertAsync(client, documentId);
            Assert.Contains("Text=\"Save\"", file.XamlText, StringComparison.Ordinal);
            Assert.DoesNotContain("titleLabel", file.XamlText, StringComparison.Ordinal);
            await SetAsync(client, documentId, "okButton", "Text", "OK");
            Assert.DoesNotContain("Text=\"Save\"", file.XamlText, StringComparison.Ordinal);
            await SetAsync(client, documentId, "okButton", "Text", "Go");
            Assert.Contains("Text=\"Go\"", file.XamlText, StringComparison.Ordinal);
        }
    }

    /// <summary>A form that inherits from one in XAML shows the base's controls.</summary>
    [Fact]
    public async Task ABaseFormInXaml_IsShownInTheDerivedForm()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedBaseForm");
        await using (client)
        {
            await ConvertAsync(client, documentId);
            await CallAsync(client, "document/save", new { documentId });
            JsonElement opened = await CallAsync(client, "document/open", new { path = "InheritedForm.cs" });
            DesignerFile file = File(opened.GetProperty("documentId").GetInt32());
            Assert.Equal("Save", ((System.Windows.Forms.Control)(await Find(file, "okButton"))!).Text);
        }
    }

    /// <summary>A project whose winforms-nt has no XamlLoader is not converted: its forms would show nothing.</summary>
    [Fact]
    public void AWinFormsNTWithoutTheLoader_IsTold()
    {
        Assert.False(DocumentHost.HasXamlLoader(typeof(XamlTests).Assembly.Location));
        Assert.True(DocumentHost.HasXamlLoader(OnDisk("Missing.dll")));
    }

    [Fact]
    public async Task TheMcpTool_Converts_AndSaysWhatStaysCode()
    {
        (TestClient client, int documentId, _) = await OpenAsync("HandEditedForm");
        await using (client)
        {
            DocumentHost.HasLoader = _ => true;
            await using McpClient mcp = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri($"http://127.0.0.1:{_server.Port}{DesignerServer.McpPath}"),
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {Token}" },
            }));
            JsonElement result = await ToolAsync(mcp, "xaml");
            Assert.True(result.GetProperty("converted").GetBoolean());
            Assert.EndsWith("HandEditedForm.Designer.xaml", result.GetProperty("path").GetString(), StringComparison.Ordinal);
            Assert.All(result.GetProperty("codeLeft").EnumerateArray(), l => Assert.NotEqual("", l.GetProperty("reason").GetString()));
            Assert.NotEmpty(result.GetProperty("codeLeft").EnumerateArray());

            Assert.False((await ToolAsync(mcp, "xaml")).GetProperty("converted").GetBoolean());
            Assert.True((await ToolAsync(mcp, "code")).GetProperty("converted").GetBoolean());
            Assert.False(File(documentId).IsXaml);
        }
    }

    private static async Task<JsonElement> ToolAsync(McpClient mcp, string to)
    {
        CallToolResult result = await mcp.CallToolAsync("winforms_convert_design", new Dictionary<string, object?> { ["to"] = to });
        string text = string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text));
        Assert.False(result.IsError ?? false, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }
}

/// <summary>VB forms in XAML: InitializeComponent loads it, the events stay the code's Handles clauses.</summary>
[Collection(nameof(ProjectTests))]
public sealed class XamlVisualBasicTests : XamlFormTests
{
    private protected override SampleProject CreateSample() => SampleProject.Copy("VbForms");

    private protected override string Extension => ".vb";

    [Fact]
    public async Task AVbForm_Converts_Edits_AndGoesBack()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            DesignerFile file = File(documentId);
            string designer = file.Text, code = file.CodeText!;
            await ConvertAsync(client, documentId);
            Assert.True(file.IsXaml);
            Assert.Contains("System.Windows.Forms.XamlLoader.Load(Me, GetType(LoginForm))", file.Text, StringComparison.Ordinal);
            Assert.Contains("x:Name=\"UserLabel\"", file.XamlText, StringComparison.Ordinal);
            Assert.Equal(code, file.CodeText);

            string loads = file.Text;
            await SetAsync(client, documentId, "UserLabel", "Text", "Login:");
            Assert.Contains("Text=\"Login:\"", file.XamlText, StringComparison.Ordinal);
            Assert.Equal(loads, file.Text);

            await CallAsync(client, "event/set", new { documentId, componentId = "UserTextBox", eventName = "KeyDown", handler = "" });
            Assert.Contains("Handles UserTextBox.KeyDown", file.CodeText, StringComparison.Ordinal);
            Assert.DoesNotContain("KeyDown", file.XamlText, StringComparison.Ordinal);

            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            await ConvertAsync(client, documentId, toXaml: false);
            Assert.False(file.IsXaml);
            Assert.Contains("Me.UserLabel.Text = \"", file.Text, StringComparison.Ordinal);

            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(designer, file.Text);
        }
    }
}
