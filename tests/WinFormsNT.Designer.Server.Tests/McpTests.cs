// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Net;
using System.Text;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using WinFormsNT.Designer.Server.Hosting;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The MCP endpoint, driven by the SDK's client as Copilot drives it: the tools see the forms
///  open in a designer and change them with the designer's own edits (one undo step each, in the owner's history).
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class McpTests : FormServerTests
{
    private static readonly string[] s_tools =
    [
        "winforms_list_documents", "winforms_get_outline", "winforms_get_properties", "winforms_list_events", "winforms_render",
        "winforms_get_source", "winforms_list_toolbox", "winforms_add_component", "winforms_set_properties", "winforms_reset_property",
        "winforms_move", "winforms_delete", "winforms_set_event", "winforms_invoke_command", "winforms_save",
    ];

    private protected override bool Mcp => true;

    private async Task<McpClient> ConnectAsync(string token = Token)
    {
        HttpClientTransport transport = new(new HttpClientTransportOptions
        {
            Endpoint = new Uri($"http://127.0.0.1:{_server.Port}{DesignerServer.McpPath}"),
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" },
        });
        return await McpClient.CreateAsync(transport);
    }

    private static async Task<JsonElement> CallJsonAsync(McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        CallToolResult result = await client.CallToolAsync(tool, arguments);
        string text = string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text));
        Assert.False(result.IsError ?? false, $"{tool}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<string> CallErrorAsync(McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        CallToolResult result = await client.CallToolAsync(tool, arguments);
        Assert.True(result.IsError ?? false, $"{tool} did not fail.");
        return string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text));
    }

    [Fact]
    public async Task TheEndpoint_RefusesAMissingOrWrongToken()
    {
        using HttpClient http = new();
        foreach (string? header in new[] { null, "Bearer wrong-token", Token })
        {
            using HttpRequestMessage request = new(HttpMethod.Post, $"http://127.0.0.1:{_server.Port}{DesignerServer.McpPath}")
            {
                Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json"),
            };
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.Accept.ParseAdd("text/event-stream");
            if (header is not null)
            {
                request.Headers.TryAddWithoutValidation("Authorization", header);
            }

            using HttpResponseMessage response = await http.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        await using McpClient client = await ConnectAsync();
        IList<McpClientTool> tools = await client.ListToolsAsync();
        Assert.Equal(s_tools.Order(), tools.Select(t => t.Name).Order());
    }

    [Fact]
    public async Task TheTools_SeeAnOpenForm_AndEditItAsTheDesignerDoes()
    {
        (TestClient owner, int documentId, string root) = await OpenAsync("LoginForm");
        await using (owner)
        await using (McpClient client = await ConnectAsync())
        {
            JsonElement documents = await CallJsonAsync(client, "winforms_list_documents", []);
            JsonElement document = Assert.Single(documents.EnumerateArray());
            Assert.Equal(documentId, document.GetProperty("documentId").GetInt32());
            Assert.Equal(root, document.GetProperty("root").GetString());

            // The outline: names, types, bounds in the parent.
            JsonElement outline = await CallJsonAsync(client, "winforms_get_outline", new() { ["documentId"] = documentId });
            JsonElement ok = outline.GetProperty("root").GetProperty("children").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "okButton");
            Assert.Equal("System.Windows.Forms.Button", ok.GetProperty("type").GetString());
            Assert.True(ok.GetProperty("bounds").GetProperty("width").GetInt32() > 0);

            // Add a button, name it and give it a text: the designer writes the code (golden).
            JsonElement added = await CallJsonAsync(client, "winforms_add_component", new() { ["documentId"] = documentId, ["type"] = "Button", ["x"] = 12, ["y"] = 100, ["width"] = 90, ["height"] = 26 });
            string name = added.GetProperty("added").GetString()!;
            JsonElement set = await CallJsonAsync(client, "winforms_set_properties", new()
            {
                ["documentId"] = documentId,
                ["componentId"] = name,
                ["properties"] = new Dictionary<string, string> { ["Name"] = "helpButton", ["Text"] = "Help", ["BackColor"] = "Red" },
            });
            Assert.Equal("helpButton", set.GetProperty("component").GetString());
            Assert.Equal("Help", set.GetProperty("values").GetProperty("Text").GetString());
            JsonElement properties = await CallJsonAsync(client, "winforms_get_properties", new() { ["documentId"] = documentId, ["componentId"] = "helpButton", ["filter"] = "Location" });
            Assert.Equal("12, 100", properties.EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Location").GetProperty("value").GetString());

            CallToolResult source = await client.CallToolAsync("winforms_get_source", new Dictionary<string, object?> { ["documentId"] = documentId });
            Assert.Equal(Text(documentId), Assert.IsType<TextContentBlock>(Assert.Single(source.Content)).Text);
            await AssertGoldenAsync("Mcp_AddAndSet", documentId);

            // The picture of the form.
            CallToolResult render = await client.CallToolAsync("winforms_render", new Dictionary<string, object?> { ["documentId"] = documentId });
            ImageContentBlock image = Assert.IsType<ImageContentBlock>(Assert.Single(render.Content));
            Assert.Equal("image/png", image.MimeType);
            Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], image.DecodedData.ToArray()[..4]);

            // Mistakes come back as errors the model can read.
            Assert.Contains("NoSuchProperty", await CallErrorAsync(client, "winforms_set_properties", new()
            {
                ["documentId"] = documentId,
                ["componentId"] = "helpButton",
                ["properties"] = new Dictionary<string, string> { ["NoSuchProperty"] = "1" },
            }));
            Assert.Contains("winforms_list_toolbox", await CallErrorAsync(client, "winforms_add_component", new() { ["documentId"] = documentId, ["type"] = "NoSuchControl" }));
            Assert.Contains("not open", await CallErrorAsync(client, "winforms_get_outline", new() { ["documentId"] = 9999 }));

            // Each edit is a step of the designer's undo history: the owner's Undo takes back the color, then the text.
            // (A color, not a font: the default font's name differs by platform, and the golden file must not.)
            await CallAsync(owner, "undo", new { documentId });
            Assert.DoesNotContain("this.helpButton.BackColor", Text(documentId), StringComparison.Ordinal);
            await CallJsonAsync(client, "winforms_invoke_command", new() { ["documentId"] = documentId, ["command"] = "Undo" });
            Assert.DoesNotContain("\"Help\"", Text(documentId), StringComparison.Ordinal);

            // Delete, and an event handler with its stub.
            await CallJsonAsync(client, "winforms_delete", new() { ["documentId"] = documentId, ["componentIds"] = new[] { "helpButton" } });
            Assert.DoesNotContain("helpButton", Text(documentId), StringComparison.Ordinal);
            JsonElement handler = await CallJsonAsync(client, "winforms_set_event", new() { ["documentId"] = documentId, ["componentId"] = "cancelButton", ["eventName"] = "Click" });
            Assert.Equal("cancelButton_Click", handler.GetProperty("handler").GetString());
            Assert.Contains("this.cancelButton.Click += new System.EventHandler(this.cancelButton_Click);", Text(documentId), StringComparison.Ordinal);

            // Saved only when asked.
            string designerPath = Path.Combine(_sample.Directory, "LoginForm.Designer.cs");
            Assert.DoesNotContain("cancelButton_Click", File.ReadAllText(designerPath), StringComparison.Ordinal);
            await CallJsonAsync(client, "winforms_save", new() { ["documentId"] = documentId });
            Assert.Contains("cancelButton_Click", File.ReadAllText(designerPath), StringComparison.Ordinal);
            Assert.Contains("private void cancelButton_Click(object sender, EventArgs e)", File.ReadAllText(Path.Combine(_sample.Directory, "LoginForm.cs")), StringComparison.Ordinal);
        }
    }

    /// <summary>with several designers open, the tools act on the one the user works in when they name none.</summary>
    [Fact]
    public async Task WithoutADocumentId_TheToolsActOnTheActiveDesigner()
    {
        (TestClient login, int loginId, _) = await OpenAsync("LoginForm");
        (TestClient about, int aboutId, _) = await OpenAsync("AboutForm");
        await using (login)
        await using (about)
        await using (McpClient client = await ConnectAsync())
        {
            // The instructions tell the model to use the tools, not to edit the designer file.
            Assert.Contains(".Designer.cs", client.ServerInstructions, StringComparison.Ordinal);

            async Task<int> Active()
            {
                JsonElement documents = await CallJsonAsync(client, "winforms_list_documents", []);
                JsonElement active = Assert.Single(documents.EnumerateArray(), d => d.TryGetProperty("active", out JsonElement a) && a.GetBoolean());
                return active.GetProperty("documentId").GetInt32();
            }

            async Task<string> RootOfTheActive() => (await CallJsonAsync(client, "winforms_get_outline", [])).GetProperty("root").GetProperty("name").GetString()!;

            // The form opened last is active.
            Assert.Equal(aboutId, await Active());
            Assert.Equal("AboutForm", await RootOfTheActive());

            // The user clicks in the login form's designer.
            await login.SendAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", method = "document/activate", @params = new { documentId = loginId } }));
            for (DateTime end = DateTime.UtcNow.AddSeconds(10); await Active() != loginId && DateTime.UtcNow < end;)
            {
                await Task.Delay(50);
            }

            Assert.Equal(loginId, await Active());
            Assert.Equal("LoginForm", await RootOfTheActive());
            string added = (await CallJsonAsync(client, "winforms_add_component", new() { ["type"] = "Label", ["x"] = 10, ["y"] = 10 })).GetProperty("added").GetString()!;
            Assert.Contains($"this.{added} = new System.Windows.Forms.Label();", Text(loginId), StringComparison.Ordinal);
            Assert.DoesNotContain($"this.{added} =", Text(aboutId), StringComparison.Ordinal);

            // Only the view that opened a document makes it active.
            await about.SendAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", method = "document/activate", @params = new { documentId = loginId } }));
            await about.SendAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", method = "document/activate", @params = new { documentId = aboutId } }));
            for (DateTime end = DateTime.UtcNow.AddSeconds(10); await Active() != aboutId && DateTime.UtcNow < end;)
            {
                await Task.Delay(50);
            }

            Assert.Equal(aboutId, await Active());

            // A document named still wins.
            Assert.Equal("LoginForm", (await CallJsonAsync(client, "winforms_get_outline", new() { ["documentId"] = loginId })).GetProperty("root").GetProperty("name").GetString());
        }
    }

    [Fact]
    public async Task AControl_IsAddedToAContainer_AndAligned()
    {
        (TestClient owner, int documentId, _) = await OpenAsync("LoginForm");
        await using (owner)
        await using (McpClient client = await ConnectAsync())
        {
            JsonElement toolbox = await CallJsonAsync(client, "winforms_list_toolbox", new() { ["documentId"] = documentId, ["filter"] = "GroupBox" });
            Assert.Contains(toolbox.EnumerateArray(), i => i.GetProperty("type").GetString() == "System.Windows.Forms.GroupBox");

            string group = (await CallJsonAsync(client, "winforms_add_component", new() { ["documentId"] = documentId, ["type"] = "System.Windows.Forms.GroupBox", ["x"] = 200, ["y"] = 10, ["width"] = 120, ["height"] = 80 })).GetProperty("added").GetString()!;
            string check = (await CallJsonAsync(client, "winforms_add_component", new() { ["documentId"] = documentId, ["type"] = "CheckBox", ["parentId"] = group, ["x"] = 8, ["y"] = 20 })).GetProperty("added").GetString()!;
            JsonElement outline = await CallJsonAsync(client, "winforms_get_outline", new() { ["documentId"] = documentId });
            JsonElement groupNode = outline.GetProperty("root").GetProperty("children").EnumerateArray().Single(c => c.GetProperty("name").GetString() == group);
            JsonElement checkNode = Assert.Single(groupNode.GetProperty("children").EnumerateArray());
            Assert.Equal(check, checkNode.GetProperty("name").GetString());
            Assert.Equal(8, checkNode.GetProperty("bounds").GetProperty("x").GetInt32());
            Assert.Equal(20, checkNode.GetProperty("bounds").GetProperty("y").GetInt32());

            // Out of the group again, then aligned with okButton's left edge (okButton first: the reference).
            await CallJsonAsync(client, "winforms_move", new() { ["documentId"] = documentId, ["componentIds"] = new[] { check }, ["parentId"] = "LoginForm" });
            await CallJsonAsync(client, "winforms_invoke_command", new() { ["documentId"] = documentId, ["command"] = "Align Lefts", ["componentIds"] = new[] { "okButton", check } });
            outline = await CallJsonAsync(client, "winforms_get_outline", new() { ["documentId"] = documentId });
            JsonElement[] children = [.. outline.GetProperty("root").GetProperty("children").EnumerateArray()];
            Assert.Equal(
                children.Single(c => c.GetProperty("name").GetString() == "okButton").GetProperty("bounds").GetProperty("x").GetInt32(),
                children.Single(c => c.GetProperty("name").GetString() == check).GetProperty("bounds").GetProperty("x").GetInt32());
            Assert.Contains("No command", await CallErrorAsync(client, "winforms_invoke_command", new() { ["documentId"] = documentId, ["command"] = "Explode" }));
        }
    }

    /// <summary>A tool that edits a document its host holds read-only fails with the reason; the tools that read still answer.</summary>
    [Fact]
    public async Task ATool_ThatEditsAReadOnlyDocument_FailsWithTheReason()
    {
        (TestClient owner, int documentId, _) = await OpenAsync("LoginForm");
        await using (owner)
        await using (McpClient client = await ConnectAsync())
        {
            await CallAsync(owner, "document/setReadOnly", new { documentId, readOnly = true, reason = "Read-only while debugging" });
            string text = Text(documentId);
            Assert.Contains("Read-only while debugging", await CallErrorAsync(client, "winforms_set_properties", new()
            {
                ["documentId"] = documentId,
                ["componentId"] = "okButton",
                ["properties"] = new Dictionary<string, string> { ["Text"] = "Go" },
            }), StringComparison.Ordinal);
            Assert.Contains("Read-only while debugging", await CallErrorAsync(client, "winforms_add_component", new() { ["documentId"] = documentId, ["type"] = "Button", ["x"] = 12, ["y"] = 100 }), StringComparison.Ordinal);
            Assert.Contains("Read-only while debugging", await CallErrorAsync(client, "winforms_invoke_command", new() { ["documentId"] = documentId, ["command"] = "Delete", ["componentIds"] = new[] { "okButton" } }), StringComparison.Ordinal);
            Assert.Equal(text, Text(documentId));
            Assert.NotEmpty((await CallJsonAsync(client, "winforms_get_properties", new() { ["documentId"] = documentId, ["componentId"] = "okButton", ["filter"] = "Text" })).EnumerateArray());

            await CallAsync(owner, "document/setReadOnly", new { documentId, readOnly = false });
            await CallJsonAsync(client, "winforms_set_properties", new()
            {
                ["documentId"] = documentId,
                ["componentId"] = "okButton",
                ["properties"] = new Dictionary<string, string> { ["Text"] = "Go" },
            });
            Assert.Contains("this.okButton.Text = " + '"' + "Go" + '"' + ";", Text(documentId), StringComparison.Ordinal);
        }
    }
}

/// <summary>Without <c>--mcp</c> there is no endpoint.</summary>
[Collection(nameof(ProjectTests))]
public sealed class McpOffTests : FormServerTests
{
    [Fact]
    public async Task WithoutTheSwitch_ThereIsNoEndpoint()
    {
        using HttpClient http = new();
        using HttpRequestMessage request = new(HttpMethod.Post, $"http://127.0.0.1:{_server.Port}{DesignerServer.McpPath}")
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {Token}");
        using HttpResponseMessage response = await http.SendAsync(request);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.Accepted, response.StatusCode);
    }
}

/// <summary>
///  In an IDE the host owns the text: the server sends each edit as offsets, and the host applies them. The
///  edits an MCP tool makes must turn the host's text into the server's, as the surface's do.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class McpHostedTests : FormServerTests
{
    private protected override bool Mcp => true;

    private protected override HostKind Host => HostKind.VSCode;

    [Fact]
    public async Task TheEditsSentToTheHost_TurnItsTextIntoTheDesignersText()
    {
        (TestClient owner, int documentId, _) = await OpenAsync("LoginForm");
        await using (owner)
        {
            string path = _server.Documents.Find(documentId)!.File!.DesignerPath;
            string host = File.ReadAllText(path);
            HttpClientTransport transport = new(new HttpClientTransportOptions
            {
                Endpoint = new Uri($"http://127.0.0.1:{_server.Port}{DesignerServer.McpPath}"),
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {Token}" },
            });
            await using McpClient client = await McpClient.CreateAsync(transport);
            async Task Call(string tool, Dictionary<string, object?> arguments)
            {
                CallToolResult result = await client.CallToolAsync(tool, arguments);
                Assert.False(result.IsError ?? false, $"{tool}: {string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text))}");
            }

            await Call("winforms_add_component", new() { ["documentId"] = documentId, ["type"] = "Button", ["x"] = 12, ["y"] = 100 });
            await Call("winforms_set_properties", new() { ["documentId"] = documentId, ["componentId"] = "button1", ["properties"] = new Dictionary<string, string> { ["Name"] = "helpButton", ["Text"] = "Help", ["Size"] = "90, 26" } });
            await Call("winforms_add_component", new() { ["documentId"] = documentId, ["type"] = "Label", ["x"] = 120, ["y"] = 104 });
            await Call("winforms_set_event", new() { ["documentId"] = documentId, ["componentId"] = "helpButton", ["eventName"] = "Click" });

            // The owner (the IDE's page) gets the notifications: drained with a request, then applied in order.
            await CallAsync(owner, "document/source", new { documentId });
            foreach (JsonElement change in owner.Notifications.Where(n => n.GetProperty("method").GetString() == "document/sourceChanged"))
            {
                JsonElement p = change.GetProperty("params");
                if (p.GetProperty("path").GetString() == path)
                {
                    host = ApplyEdits(host, p.GetProperty("edits"));
                }
            }

            Assert.Equal(Text(documentId), host);
        }
    }
}
