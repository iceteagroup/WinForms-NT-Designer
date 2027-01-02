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

    private protected async Task<McpClient> ConnectAsync() => await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
    {
        Endpoint = new Uri($"http://127.0.0.1:{_server.Port}{DesignerServer.McpPath}"),
        AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {Token}" },
    }));

    private protected static object Edit(string oldText, string newText) => new { oldText, newText };

    private protected static async Task<JsonElement> WriteAsync(McpClient mcp, object arguments)
    {
        (bool failed, string text) = await CallToolAsync(mcp, "winforms_write_source", arguments);
        Assert.False(failed, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private protected static async Task<string> ErrorAsync(McpClient mcp, object arguments)
    {
        (bool failed, string text) = await CallToolAsync(mcp, "winforms_write_source", arguments);
        Assert.True(failed, text);
        return text;
    }

    private protected static async Task<string> SourceAsync(McpClient mcp) => (await CallToolAsync(mcp, "winforms_get_source", new { })).Text;

    /// <summary>Where get_context, list_documents and open_document say the design is, all the same.</summary>
    private protected async Task<string?> DesignAsync(McpClient mcp, string? xamlPath)
    {
        JsonElement context = JsonDocument.Parse((await CallToolAsync(mcp, "winforms_get_context", new { })).Text).RootElement.GetProperty("document");
        JsonElement listed = JsonDocument.Parse((await CallToolAsync(mcp, "winforms_list_documents", new { })).Text).RootElement.GetProperty("documents")[0];
        (bool failed, string text) = await CallToolAsync(mcp, "winforms_open_document", new { path = context.GetProperty("path").GetString() });
        Assert.False(failed, text);
        string? design = context.GetProperty("design").GetString();
        Assert.Equal(design, listed.GetProperty("design").GetString());
        Assert.Contains($"\"design\":\"{design}\"", text, StringComparison.Ordinal);
        Assert.Equal(xamlPath, context.TryGetProperty("xamlPath", out JsonElement path) ? path.GetString() : null);
        return design;
    }

    private static async Task<(bool Failed, string Text)> CallToolAsync(McpClient mcp, string tool, object arguments)
    {
        CallToolResult result = await mcp.CallToolAsync(tool, JsonSerializer.SerializeToElement(arguments).EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value));
        return (result.IsError ?? false, string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text)));
    }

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
            Assert.NotNull(await Find(file, "userLabel"));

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

    /// <summary>write_source takes edits or the whole text, as one undo step, and the designer file's fields follow the names.</summary>
    [Fact]
    public async Task WriteSource_TakesEditsOrTheWholeText_AndKeepsTheFields()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        await using (McpClient mcp = await ConnectAsync())
        {
            DesignerFile file = File(documentId);

            // A design in code has no XAML.
            string code = file.Text;
            Assert.Equal("code", await DesignAsync(mcp, null));
            string refused = await ErrorAsync(mcp, new { edits = new[] { Edit("a", "b") } });
            Assert.Contains("is in code", refused, StringComparison.Ordinal);
            Assert.Contains("winforms_convert_design", refused, StringComparison.Ordinal);
            Assert.Equal(code, file.Text);

            await ConvertAsync(client, documentId);
            string designer = file.Text, xaml = file.XamlText!;
            Assert.Equal("xaml", await DesignAsync(mcp, file.XamlPath));
            Assert.Contains("winforms_get_source", await ErrorAsync(mcp, new { text = xaml }), StringComparison.Ordinal);

            JsonElement written = await WriteAsync(mcp, new { edits = new[] { Edit("Text=\"User name:\"", "Text=\"Login:\""), Edit("</Form>", "  <CheckBox x:Name=\"stayBox\" Location=\"5, 200\" Text=\"Stay\" />\n</Form>") } });
            Assert.True(written.GetProperty("written").GetBoolean());
            Assert.Equal("xaml", written.GetProperty("at").GetProperty("design").GetString());
            Assert.Equal(["stayBox"], written.GetProperty("fieldsAdded").EnumerateArray().Select(f => f.GetString()));
            Assert.DoesNotContain(written.GetProperty("problems").EnumerateArray(), p => p.GetProperty("severity").GetString() == "error" || p.GetProperty("code").GetString()!.StartsWith("WFD", StringComparison.Ordinal));
            Assert.Equal("Login:", ((System.Windows.Forms.Control)(await Find(file, "userLabel"))!).Text);
            Assert.NotNull(await Find(file, "stayBox"));
            Assert.Contains("private System.Windows.Forms.CheckBox stayBox;", file.Text, StringComparison.Ordinal);

            // One undo step, both files.
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(xaml, file.XamlText);
            Assert.Equal(designer, file.Text);

            Assert.Contains("not in", await ErrorAsync(mcp, new { edits = new[] { Edit("NoSuchText", "x") } }), StringComparison.Ordinal);
            Assert.Contains("Edit 2: oldText is more than once", await ErrorAsync(mcp, new { edits = new[] { Edit("Text=\"User name:\"", "Text=\"x\""), Edit("x:Name", "y") } }), StringComparison.Ordinal);
            Assert.Equal(xaml, file.XamlText);

            // The whole text: a control gone, one of another type.
            string read = await SourceAsync(mcp);
            System.Xml.Linq.XDocument document = System.Xml.Linq.XDocument.Parse(read, System.Xml.Linq.LoadOptions.PreserveWhitespace);
            System.Xml.Linq.XElement Named(string name) => document.Descendants().Single(e => e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == name));
            Named("rememberCheckBox").Remove();
            Named("userLabel").Name = Named("userLabel").Name.Namespace + "LinkLabel";
            Named("okButton").Name = Named("okButton").Name.Namespace + "CheckBox";
            Named("okButton").Attribute("Click")?.Remove();
            written = await WriteAsync(mcp, new { text = document.ToString() });
            Assert.Equal(["rememberCheckBox"], written.GetProperty("fieldsRemoved").EnumerateArray().Select(f => f.GetString()));
            Assert.DoesNotContain("rememberCheckBox", file.Text, StringComparison.Ordinal);
            Assert.Contains("private System.Windows.Forms.CheckBox okButton;", file.Text, StringComparison.Ordinal);
            Assert.Contains("System.Windows.Forms.Label userLabel;", file.Text, StringComparison.Ordinal);

            // A change the agent has not read is not overwritten.
            await SetAsync(client, documentId, "userLabel", "Text", "The user's");
            Assert.Contains("changed since you read it", await ErrorAsync(mcp, new { text = read }), StringComparison.Ordinal);
            Assert.Contains("The user's", file.XamlText, StringComparison.Ordinal);

            // Nor is a read-only form.
            await CallAsync(client, "document/setReadOnly", new { documentId, readOnly = true, reason = "Debugging." });
            Assert.Contains("Debugging.", await ErrorAsync(mcp, new { edits = new[] { Edit("The user's", "x") } }), StringComparison.Ordinal);
        }
    }

    /// <summary>XAML that is not well formed is kept and the form stays as it was until it is fixed; what the designer cannot read is a problem at its line.</summary>
    [Fact]
    public async Task WriteSource_ReportsWhatIsWrongWithTheXaml()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        await using (McpClient mcp = await ConnectAsync())
        {
            DesignerFile file = File(documentId);
            await ConvertAsync(client, documentId);
            string designer = file.Text, xaml = file.XamlText!;

            JsonElement broken = await WriteAsync(mcp, new { edits = new[] { Edit("Text=\"User name:\"", "Text=\"Login:\""), Edit("</Form>", "  <CheckBox x:Name=\"stayBox\"\n</Form>") } });
            JsonElement[] errors = [.. broken.GetProperty("problems").EnumerateArray().Where(p => p.GetProperty("severity").GetString() == "error")];
            Assert.Equal(["WFD4008", "not-loaded"], errors.Select(p => p.GetProperty("code").GetString()));
            Assert.True(errors[0].GetProperty("line").GetInt32() > 1);
            Assert.Contains("<CheckBox x:Name=\"stayBox\"", await SourceAsync(mcp), StringComparison.Ordinal);
            Assert.Equal("User name:", ((System.Windows.Forms.Control)(await Find(file, "userLabel"))!).Text);
            Assert.Equal(designer, file.Text);

            // Nothing else edits the form, and the text stays.
            string text = file.XamlText!;
            await Assert.ThrowsAnyAsync<Exception>(() => SetAsync(client, documentId, "userLabel", "Text", "x"));
            Assert.Equal(text, file.XamlText);

            JsonElement repaired = await WriteAsync(mcp, new { edits = new[] { Edit("\"stayBox\"", "\"stayBox\" Location=\"5, 200\" />") } });
            Assert.Equal(["stayBox"], repaired.GetProperty("fieldsAdded").EnumerateArray().Select(f => f.GetString()));
            Assert.DoesNotContain(repaired.GetProperty("problems").EnumerateArray(), p => p.GetProperty("severity").GetString() == "error");
            Assert.Equal("Login:", ((System.Windows.Forms.Control)(await Find(file, "userLabel"))!).Text);
            Assert.NotNull(await Find(file, "stayBox"));
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal((designer, xaml), (file.Text, file.XamlText));

            string[] wrong =
            [
                "  <Buton x:Name=\"typo\" />",
                "  <Button x:Name=\"badProperty\" Colour=\"Red\" />",
                "  <Button x:Name=\"badValue\" Size=\"wide\" />",
                "  <Button x:Name=\"badValue\" />",
                "  <Button x:Name=\"noHandler\" Click=\"noHandler_Click\" />",
            ];
            JsonElement written = await WriteAsync(mcp, new { edits = new[] { Edit("</Form>", string.Join("\n", wrong) + "\n</Form>") } });
            JsonElement[] problems = [.. written.GetProperty("problems").EnumerateArray()];
            string[] lines = file.XamlText!.Split('\n');
            foreach (string markup in wrong[..4])
            {
                int line = Array.FindIndex(lines, l => l.TrimEnd('\r') == markup) + 1;
                Assert.True(problems.Any(p => p.GetProperty("code").GetString() == "WFD4008" && p.TryGetProperty("line", out JsonElement at) && at.GetInt32() == line), $"No problem for line {line}, {markup}: {written}");
            }

            Assert.Contains(problems, p => p.GetProperty("code").GetString() == "handler-missing" && p.GetProperty("element").GetString() == "noHandler");
            Assert.DoesNotContain(problems, p => p.GetProperty("code").GetString() == "handler-missing" && p.GetProperty("element").GetString() != "noHandler");

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(xaml, file.XamlText);
            Assert.Equal(designer, file.Text);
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
    public async Task WriteSource_KeepsTheFieldsAndTheHandlesClauses()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        await using (McpClient mcp = await ConnectAsync())
        {
            DesignerFile file = File(documentId);
            await ConvertAsync(client, documentId);
            string designer = file.Text, code = file.CodeText!, xaml = file.XamlText!;
            JsonElement written = await WriteAsync(mcp, new { edits = new[] { Edit("</Form>", "  <CheckBox x:Name=\"StayBox\" Location=\"5, 200\" />\n</Form>") } });
            Assert.Contains("WithEvents StayBox As System.Windows.Forms.CheckBox", file.Text, StringComparison.Ordinal);
            Assert.DoesNotContain(written.GetProperty("problems").EnumerateArray(), p => p.GetProperty("severity").GetString() == "error");

            Assert.Contains("Handles OkButton.Click", code, StringComparison.Ordinal);
            System.Xml.Linq.XDocument document = System.Xml.Linq.XDocument.Parse(await SourceAsync(mcp), System.Xml.Linq.LoadOptions.PreserveWhitespace);
            document.Descendants().Single(e => e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == "OkButton")).Remove();
            document.Root!.Attribute("AcceptButton")?.Remove();
            await WriteAsync(mcp, new { text = document.ToString() });
            Assert.DoesNotContain("OkButton As", file.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("OkButton.Click", file.CodeText, StringComparison.Ordinal);

            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal((designer, code, xaml), (file.Text, file.CodeText, file.XamlText));
        }
    }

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
