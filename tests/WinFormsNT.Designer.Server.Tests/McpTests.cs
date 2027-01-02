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
        "winforms_get_source", "winforms_list_toolbox", "winforms_add_component", "winforms_set_properties", "winforms_resize",
        "winforms_move", "winforms_delete", "winforms_set_event", "winforms_invoke_command", "winforms_save",
        "winforms_get_context", "winforms_set_selection", "winforms_list_commands", "winforms_apply", "winforms_check",
        "winforms_open_document", "winforms_set_preview", "winforms_convert_design", "winforms_write_source",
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
            JsonElement document = Assert.Single(documents.GetProperty("documents").EnumerateArray());
            Assert.Equal(documentId, document.GetProperty("document").GetInt32());
            Assert.Equal(root, document.GetProperty("root").GetString());

            // The outline: names, types, bounds in the parent.
            JsonElement outline = await CallJsonAsync(client, "winforms_get_outline", new() { ["document"] = documentId });
            JsonElement ok = outline.GetProperty("root").GetProperty("children").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "okButton");
            Assert.Equal("System.Windows.Forms.Button", ok.GetProperty("type").GetString());
            Assert.True(ok.GetProperty("bounds").GetProperty("width").GetInt32() > 0);

            // Add a button, name it and give it a text: the designer writes the code (golden).
            JsonElement added = await CallJsonAsync(client, "winforms_add_component", new() { ["document"] = documentId, ["type"] = "Button", ["x"] = 12, ["y"] = 100, ["width"] = 90, ["height"] = 26 });
            string name = added.GetProperty("element").GetString()!;
            JsonElement set = await CallJsonAsync(client, "winforms_set_properties", new()
            {
                ["document"] = documentId,
                ["element"] = name,
                ["values"] = new Dictionary<string, string?> { ["Name"] = "helpButton", ["Text"] = "Help", ["BackColor"] = "Red" },
            });
            Assert.Equal("helpButton", set.GetProperty("element").GetString());
            Assert.Equal("Help", set.GetProperty("values").GetProperty("Text").GetString());
            JsonElement properties = await CallJsonAsync(client, "winforms_get_properties", new() { ["document"] = documentId, ["element"] = "helpButton", ["filter"] = "Location" });
            Assert.Equal("12, 100", properties.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Location").GetProperty("value").GetString());

            CallToolResult source = await client.CallToolAsync("winforms_get_source", new Dictionary<string, object?> { ["document"] = documentId });
            Assert.Equal(Text(documentId), Assert.IsType<TextContentBlock>(Assert.Single(source.Content)).Text);
            await AssertGoldenAsync("Mcp_AddAndSet", documentId);

            // The picture of the form.
            CallToolResult render = await client.CallToolAsync("winforms_render", new Dictionary<string, object?> { ["document"] = documentId });
            ImageContentBlock image = Assert.IsType<ImageContentBlock>(Assert.Single(render.Content));
            Assert.Equal("image/png", image.MimeType);
            Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], image.DecodedData.ToArray()[..4]);

            // Mistakes come back as errors the model can read; a batch with a refused value changes nothing.
            string before = Text(documentId);
            Assert.Contains("NoSuchProperty", await CallErrorAsync(client, "winforms_set_properties", new()
            {
                ["document"] = documentId,
                ["element"] = "helpButton",
                ["values"] = new Dictionary<string, string?> { ["Text"] = "Changed", ["NoSuchProperty"] = "1" },
            }));
            Assert.Equal(before, Text(documentId));
            Assert.Contains("winforms_list_toolbox", await CallErrorAsync(client, "winforms_add_component", new() { ["document"] = documentId, ["type"] = "NoSuchControl" }));
            Assert.Contains("not open", await CallErrorAsync(client, "winforms_get_outline", new() { ["document"] = 9999 }));

            // A call is one step of the designer's undo history: the owner's Undo takes back the name, text and color
            // together, then the tool's undo takes back the button. (A color, not a font: the default font's name differs
            // by platform, and the golden file must not.)
            await CallAsync(owner, "undo", new { documentId });
            Assert.DoesNotContain("helpButton", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("\"Help\"", Text(documentId), StringComparison.Ordinal);
            Assert.Contains($"this.{name} = new System.Windows.Forms.Button();", Text(documentId), StringComparison.Ordinal);
            await CallJsonAsync(client, "winforms_invoke_command", new() { ["document"] = documentId, ["command"] = "undo" });
            Assert.DoesNotContain($"this.{name} =", Text(documentId), StringComparison.Ordinal);
            await CallJsonAsync(client, "winforms_invoke_command", new() { ["document"] = documentId, ["command"] = "redo" });
            await CallJsonAsync(client, "winforms_invoke_command", new() { ["document"] = documentId, ["command"] = "redo" });
            Assert.Contains("this.helpButton.BackColor", Text(documentId), StringComparison.Ordinal);

            // null resets a property; resize keeps the side not given.
            JsonElement reset = await CallJsonAsync(client, "winforms_set_properties", new() { ["document"] = documentId, ["element"] = "helpButton", ["values"] = new Dictionary<string, string?> { ["BackColor"] = null } });
            Assert.DoesNotContain("this.helpButton.BackColor", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(documentId, reset.GetProperty("at").GetProperty("document").GetInt32());
            JsonElement resized = await CallJsonAsync(client, "winforms_resize", new() { ["document"] = documentId, ["element"] = "helpButton", ["width"] = 120 });
            Assert.Equal("120, 26", resized.GetProperty("values").GetProperty("Size").GetString());

            // Delete, and an event handler with its stub.
            await CallJsonAsync(client, "winforms_delete", new() { ["document"] = documentId, ["elements"] = new[] { "helpButton" } });
            Assert.DoesNotContain("helpButton", Text(documentId), StringComparison.Ordinal);
            JsonElement handler = await CallJsonAsync(client, "winforms_set_event", new() { ["document"] = documentId, ["element"] = "cancelButton", ["event"] = "Click" });
            Assert.Equal("cancelButton_Click", handler.GetProperty("handler").GetString());
            Assert.Contains("this.cancelButton.Click += new System.EventHandler(this.cancelButton_Click);", Text(documentId), StringComparison.Ordinal);

            // Saved only when asked.
            string designerPath = Path.Combine(_sample.Directory, "LoginForm.Designer.cs");
            Assert.DoesNotContain("cancelButton_Click", File.ReadAllText(designerPath), StringComparison.Ordinal);
            await CallJsonAsync(client, "winforms_save", new() { ["document"] = documentId });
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
                JsonElement active = Assert.Single(documents.GetProperty("documents").EnumerateArray(), d => d.TryGetProperty("active", out JsonElement a) && a.GetBoolean());
                return active.GetProperty("document").GetInt32();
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
            string added = (await CallJsonAsync(client, "winforms_add_component", new() { ["type"] = "Label", ["x"] = 10, ["y"] = 10 })).GetProperty("element").GetString()!;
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
            Assert.Equal("LoginForm", (await CallJsonAsync(client, "winforms_get_outline", new() { ["document"] = loginId })).GetProperty("root").GetProperty("name").GetString());
        }
    }

    [Fact]
    public async Task AControl_IsAddedToAContainer_AndAligned()
    {
        (TestClient owner, int documentId, _) = await OpenAsync("LoginForm");
        await using (owner)
        await using (McpClient client = await ConnectAsync())
        {
            JsonElement toolbox = await CallJsonAsync(client, "winforms_list_toolbox", new() { ["document"] = documentId, ["filter"] = "GroupBox" });
            Assert.Contains(toolbox.GetProperty("items").EnumerateArray(), i => i.GetProperty("type").GetString() == "System.Windows.Forms.GroupBox");

            string group = (await CallJsonAsync(client, "winforms_add_component", new() { ["document"] = documentId, ["type"] = "System.Windows.Forms.GroupBox", ["x"] = 200, ["y"] = 10, ["width"] = 120, ["height"] = 80 })).GetProperty("element").GetString()!;
            string check = (await CallJsonAsync(client, "winforms_add_component", new() { ["document"] = documentId, ["type"] = "CheckBox", ["parent"] = group, ["x"] = 8, ["y"] = 20 })).GetProperty("element").GetString()!;
            JsonElement outline = await CallJsonAsync(client, "winforms_get_outline", new() { ["document"] = documentId });
            JsonElement groupNode = outline.GetProperty("root").GetProperty("children").EnumerateArray().Single(c => c.GetProperty("name").GetString() == group);
            JsonElement checkNode = Assert.Single(groupNode.GetProperty("children").EnumerateArray());
            Assert.Equal(check, checkNode.GetProperty("name").GetString());
            Assert.Equal(8, checkNode.GetProperty("bounds").GetProperty("x").GetInt32());
            Assert.Equal(20, checkNode.GetProperty("bounds").GetProperty("y").GetInt32());

            // Out of the group again, then aligned with okButton's left edge (okButton first: the reference).
            await CallJsonAsync(client, "winforms_move", new() { ["document"] = documentId, ["elements"] = new[] { check }, ["parent"] = "LoginForm" });
            await CallJsonAsync(client, "winforms_invoke_command", new() { ["document"] = documentId, ["command"] = "Align Lefts", ["elements"] = new[] { "okButton", check } });
            outline = await CallJsonAsync(client, "winforms_get_outline", new() { ["document"] = documentId });
            JsonElement[] children = [.. outline.GetProperty("root").GetProperty("children").EnumerateArray()];
            Assert.Equal(
                children.Single(c => c.GetProperty("name").GetString() == "okButton").GetProperty("bounds").GetProperty("x").GetInt32(),
                children.Single(c => c.GetProperty("name").GetString() == check).GetProperty("bounds").GetProperty("x").GetInt32());
            Assert.Contains("No command", await CallErrorAsync(client, "winforms_invoke_command", new() { ["document"] = documentId, ["command"] = "Explode" }));
        }
    }

    /// <summary>
    ///  A width or a height given alone is kept, the other dimension is the control's default: an agent sizes a
    ///  TextBox by its width only (its height follows the font).
    /// </summary>
    [Fact]
    public async Task AddComponent_KeepsAWidthOrAHeightGivenAlone()
    {
        (TestClient owner, int documentId, _) = await OpenAsync("LoginForm");
        await using (owner)
        await using (McpClient client = await ConnectAsync())
        {
            string plain = (await CallJsonAsync(client, "winforms_add_component", new() { ["document"] = documentId, ["type"] = "TextBox", ["x"] = 200, ["y"] = 10 })).GetProperty("element").GetString()!;
            string wide = (await CallJsonAsync(client, "winforms_add_component", new() { ["document"] = documentId, ["type"] = "TextBox", ["x"] = 200, ["y"] = 40, ["width"] = 260 })).GetProperty("element").GetString()!;
            string tall = (await CallJsonAsync(client, "winforms_add_component", new() { ["document"] = documentId, ["type"] = "Button", ["x"] = 200, ["y"] = 70, ["height"] = 40 })).GetProperty("element").GetString()!;
            string button = (await CallJsonAsync(client, "winforms_add_component", new() { ["document"] = documentId, ["type"] = "Button", ["x"] = 200, ["y"] = 120 })).GetProperty("element").GetString()!;
            JsonElement[] children = [.. (await CallJsonAsync(client, "winforms_get_outline", new() { ["document"] = documentId })).GetProperty("root").GetProperty("children").EnumerateArray()];
            JsonElement Bounds(string name) => children.Single(c => c.GetProperty("name").GetString() == name).GetProperty("bounds");

            Assert.Equal(260, Bounds(wide).GetProperty("width").GetInt32());
            Assert.Equal(Bounds(plain).GetProperty("height").GetInt32(), Bounds(wide).GetProperty("height").GetInt32());
            Assert.Equal(40, Bounds(tall).GetProperty("height").GetInt32());
            Assert.Equal(Bounds(button).GetProperty("width").GetInt32(), Bounds(tall).GetProperty("width").GetInt32());
        }
    }

    /// <summary>
    ///  What the user means by "this": the context names the active form and its selection, set_selection shows the
    ///  user a control, and smart-tag actions are listed and run like the designer's commands.
    /// </summary>
    [Fact]
    public async Task TheContext_GivesTheActiveFormAndItsSelection_AndSmartTagsRun()
    {
        (TestClient owner, int documentId, _) = await OpenAsync("LoginForm");
        await using (owner)
        await using (McpClient client = await ConnectAsync())
        {
            await CallJsonAsync(client, "winforms_set_selection", new() { ["elements"] = new[] { "okButton", "cancelButton" } });
            JsonElement context = await CallJsonAsync(client, "winforms_get_context", []);
            Assert.Equal("winforms", context.GetProperty("designer").GetString());
            Assert.Equal(documentId, context.GetProperty("document").GetProperty("document").GetInt32());
            Assert.Equal("LoginForm", context.GetProperty("document").GetProperty("root").GetString());
            Assert.True(context.GetProperty("document").TryGetProperty("activeAt", out _));
            JsonElement[] selection = [.. context.GetProperty("selection").EnumerateArray()];
            Assert.Equal(["okButton", "cancelButton"], selection.Select(e => e.GetProperty("element").GetString()));
            Assert.True(selection[0].GetProperty("primary").GetBoolean());
            Assert.Equal("System.Windows.Forms.Button", selection[0].GetProperty("type").GetString());
            Assert.True(selection[0].GetProperty("bounds").GetProperty("width").GetInt32() > 0);

            // The commands, and the smart-tag actions of a panel: Dock in Parent Container, as one undo step.
            string panel = (await CallJsonAsync(client, "winforms_add_component", new() { ["type"] = "Panel", ["x"] = 200, ["y"] = 120, ["width"] = 60, ["height"] = 40 })).GetProperty("element").GetString()!;
            JsonElement commands = await CallJsonAsync(client, "winforms_list_commands", new() { ["element"] = panel });
            Assert.Contains(commands.GetProperty("commands").EnumerateArray(), c => c.GetProperty("label").GetString() == "Align Lefts");
            Assert.Contains(commands.GetProperty("actions").GetProperty("items").EnumerateArray(), a => a.GetProperty("name").GetString() == "Dock in Parent Container");
            await CallJsonAsync(client, "winforms_invoke_command", new() { ["command"] = "Dock in Parent Container", ["elements"] = new[] { panel } });
            Assert.Contains($"this.{panel}.Dock = System.Windows.Forms.DockStyle.Fill;", Text(documentId), StringComparison.Ordinal);
            await CallJsonAsync(client, "winforms_invoke_command", new() { ["command"] = "undo" });
            Assert.DoesNotContain($"this.{panel}.Dock", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  A value the grid does not list (a form's ClientSize) is returned as written; a resize a control does not take
    ///  (AutoSize) says so.
    /// </summary>
    [Fact]
    public async Task SetAndResize_SayWhatTheControlHas()
    {
        (TestClient owner, int documentId, string root) = await OpenAsync("LoginForm");
        await using (owner)
        await using (McpClient client = await ConnectAsync())
        {
            JsonElement set = await CallJsonAsync(client, "winforms_set_properties", new() { ["document"] = documentId, ["element"] = root, ["values"] = new Dictionary<string, string?> { ["ClientSize"] = "500, 400" } });
            Assert.Equal("500, 400", set.GetProperty("values").GetProperty("ClientSize").GetString());

            JsonElement resized = await CallJsonAsync(client, "winforms_resize", new() { ["document"] = documentId, ["element"] = "userLabel", ["width"] = 300, ["height"] = 40 });
            Assert.Contains("AutoSize", resized.GetProperty("note").GetString(), StringComparison.Ordinal);
        }
    }

    /// <summary>apply builds a layout in one call and one undo step, with $refs; one refused operation changes nothing; check reports the lint.</summary>
    [Fact]
    public async Task Apply_BuildsALayoutAsOneStep_AndCheckFindsTheProblems()
    {
        (TestClient owner, int documentId, _) = await OpenAsync("LoginForm");
        await using (owner)
        await using (McpClient client = await ConnectAsync())
        {
            string before = Text(documentId);
            JsonElement applied = await CallJsonAsync(client, "winforms_apply", new()
            {
                ["operations"] = new object[]
                {
                    new { op = "add", type = "Panel", @ref = "bar", values = new Dictionary<string, string?> { ["Name"] = "buttonBar", ["Dock"] = "Bottom", ["Height"] = "40" } },
                    new { op = "add", type = "Button", parent = "$bar", x = 8, y = 8, @ref = "help", values = new Dictionary<string, string?> { ["Name"] = "helpButton", ["Text"] = "Help" } },
                    new { op = "set", element = "$help", values = new Dictionary<string, string?> { ["Width"] = "90" } },
                    new { op = "set_event", element = "$help", @event = "Click" },
                },
            });
            JsonElement[] results = [.. applied.GetProperty("results").EnumerateArray()];
            Assert.Equal(["add", "add", "set", "set_event"], results.Select(r => r.GetProperty("op").GetString()));
            Assert.Equal("helpButton", results[1].GetProperty("element").GetString());
            Assert.Equal("buttonBar", applied.GetProperty("refs").GetProperty("bar").GetString());
            Assert.Equal("helpButton_Click", results[3].GetProperty("handler").GetString());
            string text = Text(documentId);
            Assert.Contains("this.buttonBar.Controls.Add(this.helpButton);", text, StringComparison.Ordinal);
            Assert.Contains("this.helpButton.Click += new System.EventHandler(this.helpButton_Click);", text, StringComparison.Ordinal);

            // One undo step takes all of it back.
            await CallJsonAsync(client, "winforms_invoke_command", new() { ["command"] = "undo" });
            Assert.Equal(before, Text(documentId));

            // A refused operation (the third) changes nothing, and the error names it.
            string error = await CallErrorAsync(client, "winforms_apply", new()
            {
                ["operations"] = new object[]
                {
                    new { op = "add", type = "Button", @ref = "a" },
                    new { op = "set", element = "$a", values = new Dictionary<string, string?> { ["Text"] = "A" } },
                    new { op = "set", element = "$a", values = new Dictionary<string, string?> { ["NoSuchProperty"] = "1" } },
                },
            });
            Assert.Contains("Operation 3 (set)", error, StringComparison.Ordinal);
            Assert.Contains("Nothing was changed.", error, StringComparison.Ordinal);
            Assert.Equal(before, Text(documentId));
            Assert.Contains("No earlier add has ref", await CallErrorAsync(client, "winforms_apply", new() { ["operations"] = new object[] { new { op = "set", element = "$x", values = new Dictionary<string, string?> { ["Text"] = "A" } } } }), StringComparison.Ordinal);
            Assert.Contains("cannot be part of an apply", await CallErrorAsync(client, "winforms_apply", new() { ["operations"] = new object[] { new { op = "command", command = "undo" } } }), StringComparison.Ordinal);
            Assert.Equal(before, Text(documentId));

            // The lint: a control on top of another, one outside the form, text that does not fit.
            JsonElement checkedOut = await CallJsonAsync(client, "winforms_apply", new()
            {
                ["operations"] = new object[]
                {
                    new { op = "add", type = "Button", x = 5000, y = 10, values = new Dictionary<string, string?> { ["Name"] = "lost" } },
                    new { op = "add", type = "Label", x = 0, y = 0, width = 20, height = 10, values = new Dictionary<string, string?> { ["Name"] = "tiny", ["AutoSize"] = "False", ["Text"] = "A long caption that cannot fit" } },
                    new { op = "add", type = "Button", x = 5, y = 2, values = new Dictionary<string, string?> { ["Name"] = "onTop" } },
                },
            });
            JsonElement[] problems = [.. checkedOut.GetProperty("problems").EnumerateArray()];
            Assert.Contains(problems, p => p.GetProperty("code").GetString() == "outside-parent" && p.GetProperty("element").GetString() == "lost");
            Assert.Contains(problems, p => p.GetProperty("code").GetString() == "text-clipped" && p.GetProperty("element").GetString() == "tiny");
            Assert.Contains(problems, p => p.GetProperty("code").GetString() == "overlap");
            JsonElement check = await CallJsonAsync(client, "winforms_check", []);
            Assert.Equal(problems.Length, check.GetProperty("problems").GetArrayLength());
        }
    }

    /// <summary>A property that names another component: by its name or an earlier add's $ref; a name that is not one is refused, never taken as none.</summary>
    [Fact]
    public async Task Apply_AReference_TakesANameOrARef_AndRefusesAnUnknownName()
    {
        (TestClient owner, int documentId, _) = await OpenAsync("LoginForm");
        await using (owner)
        await using (McpClient client = await ConnectAsync())
        {
            static Dictionary<string, object?> Set(string element, string property, string value)
                => new() { ["operations"] = new object[] { new { op = "set", element, values = new Dictionary<string, string?> { [property] = value } } } };

            // $refs in values: an interface's property (AcceptButton) and a component's (ContextMenuStrip), in a set and in an add.
            await CallJsonAsync(client, "winforms_apply", new()
            {
                ["operations"] = new object[]
                {
                    new { op = "add", type = "ContextMenuStrip", @ref = "menu", values = new Dictionary<string, string?> { ["Name"] = "helpMenu" } },
                    new { op = "add", type = "Button", @ref = "help", values = new Dictionary<string, string?> { ["Name"] = "helpButton", ["Text"] = "$menu", ["ContextMenuStrip"] = "$menu" } },
                    new { op = "set", element = "LoginForm", values = new Dictionary<string, string?> { ["AcceptButton"] = "$help" } },
                },
            });
            string text = Text(documentId);
            Assert.Contains("this.AcceptButton = this.helpButton;", text, StringComparison.Ordinal);
            Assert.Contains("this.helpButton.ContextMenuStrip = this.helpMenu;", text, StringComparison.Ordinal);
            Assert.Contains("this.helpButton.Text = \"$menu\";", text, StringComparison.Ordinal);

            // An unknown name, a component of another type, an unknown $ref: refused, the statements stay.
            Assert.Contains("noSuch is not a component", await CallErrorAsync(client, "winforms_apply", Set("LoginForm", "AcceptButton", "noSuch")), StringComparison.Ordinal);
            Assert.Contains("userLabel is not a component", await CallErrorAsync(client, "winforms_apply", Set("LoginForm", "AcceptButton", "userLabel")), StringComparison.Ordinal);
            Assert.Contains("noSuch is not a component", await CallErrorAsync(client, "winforms_apply", Set("helpButton", "ContextMenuStrip", "noSuch")), StringComparison.Ordinal);
            Assert.Contains("No earlier add has ref", await CallErrorAsync(client, "winforms_apply", Set("LoginForm", "AcceptButton", "$noSuch")), StringComparison.Ordinal);
            Assert.Contains("noSuch is not a component", await CallErrorAsync(client, "winforms_set_properties", new() { ["element"] = "LoginForm", ["values"] = new Dictionary<string, string?> { ["AcceptButton"] = "noSuch" } }), StringComparison.Ordinal);
            Assert.Equal(text, Text(documentId));

            // "(none)" still clears it.
            await CallJsonAsync(client, "winforms_apply", Set("LoginForm", "AcceptButton", "(none)"));
            Assert.DoesNotContain("this.AcceptButton", Text(documentId), StringComparison.Ordinal);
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
                ["document"] = documentId,
                ["element"] = "okButton",
                ["values"] = new Dictionary<string, string?> { ["Text"] = "Go" },
            }), StringComparison.Ordinal);
            Assert.Contains("Read-only while debugging", await CallErrorAsync(client, "winforms_add_component", new() { ["document"] = documentId, ["type"] = "Button", ["x"] = 12, ["y"] = 100 }), StringComparison.Ordinal);
            Assert.Contains("Read-only while debugging", await CallErrorAsync(client, "winforms_invoke_command", new() { ["document"] = documentId, ["command"] = "Delete", ["elements"] = new[] { "okButton" } }), StringComparison.Ordinal);
            Assert.Equal(text, Text(documentId));
            Assert.NotEmpty((await CallJsonAsync(client, "winforms_get_properties", new() { ["document"] = documentId, ["element"] = "okButton", ["filter"] = "Text" })).GetProperty("properties").EnumerateArray());

            await CallAsync(owner, "document/setReadOnly", new { documentId, readOnly = false });
            await CallJsonAsync(client, "winforms_set_properties", new()
            {
                ["document"] = documentId,
                ["element"] = "okButton",
                ["values"] = new Dictionary<string, string?> { ["Text"] = "Go" },
            });
            Assert.Contains("this.okButton.Text = " + '"' + "Go" + '"' + ";", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task OpenDocument_OpensAFormHeadlessInAStandaloneServer_AndTheToolsActOnIt()
    {
        await using McpClient client = await ConnectAsync();
        Assert.Contains("does not exist", await CallErrorAsync(client, "winforms_open_document", new() { ["path"] = "NoSuchForm.cs" }));
        Assert.Contains("not a form's code file", await CallErrorAsync(client, "winforms_open_document", new() { ["path"] = "Corpus.csproj" }));

        JsonElement opened = await CallJsonAsync(client, "winforms_open_document", new() { ["path"] = "LoginForm.cs" });
        Assert.Equal("headless", opened.GetProperty("shownIn").GetString());
        int documentId = opened.GetProperty("document").GetInt32();
        Assert.Equal(documentId, (await CallJsonAsync(client, "winforms_get_context", [])).GetProperty("document").GetProperty("document").GetInt32());

        // The tools act on it without a document; set_tab_order numbers the listed controls of each parent from 0.
        JsonElement applied = await CallJsonAsync(client, "winforms_apply", new()
        {
            ["operations"] = new object[] { new { op = "set_tab_order", elements = new[] { "okButton", "cancelButton", "userTextBox", "passwordTextBox" } } },
        });
        Assert.Equal(4, applied.GetProperty("results")[0].GetProperty("order").GetArrayLength());
        string text = Text(documentId);
        Assert.Contains("this.okButton.TabIndex = 0;", text, StringComparison.Ordinal);
        Assert.Contains("this.passwordTextBox.TabIndex = 3;", text, StringComparison.Ordinal);
        Assert.Contains("listed twice", await CallErrorAsync(client, "winforms_apply", new() { ["operations"] = new object[] { new { op = "set_tab_order", elements = new[] { "okButton", "okButton" } } } }));

        // Opened again: made active, not opened twice.
        JsonElement again = await CallJsonAsync(client, "winforms_open_document", new() { ["path"] = Path.Combine(_sample.Directory, "LoginForm.Designer.cs") });
        Assert.Equal(documentId, again.GetProperty("document").GetInt32());
        Assert.True(again.GetProperty("alreadyOpen").GetBoolean());
    }

    [Fact]
    public async Task OpenDocument_AsksTheIdesPage_WhenADesignerIsOpenInAnIde()
    {
        TestClient page = await TestClient.ConnectAsync(_server.Port, Token);
        await page.RequestAsync(TestClient.InitializeJson.Replace("\"standalone\"", "\"vscode\"", StringComparison.Ordinal));
        await CallAsync(page, "document/open", new { path = "LoginForm.cs" });
        await using (page)
        await using (McpClient client = await ConnectAsync())
        {
            // The page passes it to its IDE, whose designer opens the form (here: the page itself).
            Task<string> call = Task.Run(async () =>
            {
                CallToolResult result = await client.CallToolAsync("winforms_open_document", new Dictionary<string, object?> { ["path"] = "AboutForm.cs" });
                return string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text));
            });
            JsonElement asked = await page.WaitForNotificationAsync("designer/openDocument", TimeSpan.FromSeconds(30));
            Assert.Equal(Path.Combine(_sample.Directory, "AboutForm.cs"), Params(asked).GetProperty("path").GetString());
            await CallAsync(page, "document/open", new { path = Params(asked).GetProperty("path").GetString() });
            JsonElement opened = JsonDocument.Parse(await call).RootElement;
            Assert.Equal("ide", opened.GetProperty("shownIn").GetString());
        }
    }

    [Fact]
    public async Task SetPreview_DrawsTheFormsWithATheme_AndShowsOrHidesHiddenControls()
    {
        (TestClient owner, int documentId, _) = await OpenAsync("LoginForm");
        await using (owner)
        await using (McpClient client = await ConnectAsync())
        {
            JsonElement read = await CallJsonAsync(client, "winforms_set_preview", []);
            Assert.Equal("system", read.GetProperty("theme").GetString());
            Assert.True(read.GetProperty("showHidden").GetBoolean());
            string[] themes = [.. read.GetProperty("themes").EnumerateArray().Select(t => t.GetString()!)];
            string other = themes.First(t => t != "system");
            JsonElement set = await CallJsonAsync(client, "winforms_set_preview", new() { ["theme"] = other, ["showHidden"] = false });
            Assert.Equal(other, set.GetProperty("theme").GetString());
            Assert.False(set.GetProperty("showHidden").GetBoolean());
            Assert.Contains("is not a theme", await CallErrorAsync(client, "winforms_set_preview", new() { ["theme"] = "neon" }));
            await CallJsonAsync(client, "winforms_set_preview", new() { ["theme"] = "system", ["showHidden"] = true });
            Assert.Equal(documentId, set.GetProperty("at").GetProperty("document").GetInt32());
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

            await Call("winforms_add_component", new() { ["document"] = documentId, ["type"] = "Button", ["x"] = 12, ["y"] = 100 });
            await Call("winforms_set_properties", new() { ["document"] = documentId, ["element"] = "button1", ["values"] = new Dictionary<string, string?> { ["Name"] = "helpButton", ["Text"] = "Help", ["Size"] = "90, 26" } });
            await Call("winforms_add_component", new() { ["document"] = documentId, ["type"] = "Label", ["x"] = 120, ["y"] = 104 });
            await Call("winforms_set_event", new() { ["document"] = documentId, ["element"] = "helpButton", ["event"] = "Click" });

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

    /// <summary>
    ///  winforms_save in an IDE: the IDE's view of the form is asked to save (the server writes nothing itself), and
    ///  the form counts as unsaved until its files on disk have the designer's text.
    /// </summary>
    [Fact]
    public async Task Save_AsksTheIdesViewToSave_AndUnsavedFollowsTheDisk()
    {
        (TestClient owner, int documentId, _) = await OpenAsync("LoginForm");
        await using (owner)
        {
            string path = _server.Documents.Find(documentId)!.File!.DesignerPath;
            string disk = File.ReadAllText(path);
            HttpClientTransport transport = new(new HttpClientTransportOptions
            {
                Endpoint = new Uri($"http://127.0.0.1:{_server.Port}{DesignerServer.McpPath}"),
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {Token}" },
            });
            await using McpClient client = await McpClient.CreateAsync(transport);
            async Task<JsonElement> Call(string tool, Dictionary<string, object?> arguments)
            {
                CallToolResult result = await client.CallToolAsync(tool, arguments);
                string text = string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text));
                Assert.False(result.IsError ?? false, $"{tool}: {text}");
                return JsonDocument.Parse(text).RootElement.Clone();
            }

            bool Unsaved(JsonElement list) => list.GetProperty("documents").EnumerateArray().Single(d => d.GetProperty("document").GetInt32() == documentId).GetProperty("unsaved").GetBoolean();

            await Call("winforms_set_properties", new() { ["document"] = documentId, ["element"] = "userLabel", ["values"] = new Dictionary<string, string?> { ["Text"] = "Login:" } });
            Assert.True(Unsaved(await Call("winforms_list_documents", new())));

            // The IDE's page hears the request; here it saves as VS Code would: the file, then document/save.
            owner.Notifications.Clear();
            Task<JsonElement> saving = Call("winforms_save", new() { ["document"] = documentId });
            JsonElement requested = await owner.WaitForNotificationAsync("document/saveRequested");
            Assert.Equal(documentId, Params(requested).GetProperty("documentId").GetInt32());
            Assert.Equal(disk, File.ReadAllText(path));
            Assert.True(Unsaved(await Call("winforms_list_documents", new())));
            await File.WriteAllTextAsync(path, Text(documentId));
            await CallAsync(owner, "document/save", new { documentId });

            Assert.Equal(path, (await saving).GetProperty("saved").GetString());
            Assert.False(Unsaved(await Call("winforms_list_documents", new())));
        }
    }
}
