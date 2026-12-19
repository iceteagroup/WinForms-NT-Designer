// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Server.Hosting;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>A server on a user-style copy of samples/Corpus, and helpers to drive one of its forms over the protocol.</summary>
public abstract class FormServerTests : IAsyncLifetime
{
    private protected const string Token = "form-server-token-0123456789abcdef0123456";
    private protected SampleProject _sample = null!;
    private protected DesignerServer _server = null!;
    private int _requestId = 10;

    /// <summary>
    ///  The project the server opens: a copy of samples/Corpus with the output of its one build (the server loads that
    ///  output without building), unless a test class needs another.
    /// </summary>
    private protected virtual SampleProject CreateSample() => SampleProject.CopyBuilt("Corpus");

    /// <summary>The extension of the forms' files the tests open (.cs; a VB sample's are .vb).</summary>
    private protected virtual string Extension => ".cs";

    /// <summary>The host the server runs for (standalone unless a test class needs an IDE host's behavior).</summary>
    private protected virtual HostKind Host => HostKind.Standalone;

    /// <summary>Whether the project's first build is expected to succeed (a test class may break it on purpose).</summary>
    private protected virtual bool ExpectsBuild => true;

    /// <summary>Whether the server serves the MCP endpoint (<c>--mcp</c>).</summary>
    private protected virtual bool Mcp => false;

    private protected virtual string? McpDiscoveryRoot => null;

    /// <summary>Changes to the web server's limits (none unless a test class needs a stricter server).</summary>
    private protected virtual Action<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>? Kestrel => null;

    public async Task InitializeAsync()
    {
        _sample = CreateSample();
        _server = DesignerServer.Create(new ServerOptions { ClassicCode = true, ProjectPath = _sample.ProjectPath, LogLevel = ServerLogLevel.None, Host = Host, Mcp = Mcp, McpDiscoveryRoot = McpDiscoveryRoot, Kestrel = Kestrel }, SessionToken.Resolve(HostKind.VSCode, Token, out _)!);
        await _server.StartAsync();
        await _server.Project!.Initialized;
        Assert.Equal(ExpectsBuild, _server.Project.Current is not null);
    }

    public virtual async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _sample.Dispose();
    }

    private protected async Task<JsonElement> CallAsync(TestClient client, string method, object parameters)
    {
        JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++_requestId, method, @params = parameters }));
        Assert.False(response.TryGetProperty("error", out JsonElement error), $"{method}: {error}");
        return response.GetProperty("result");
    }

    private protected async Task<(TestClient Client, int DocumentId, string Root)> OpenAsync(string form)
    {
        TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await client.RequestAsync(TestClient.InitializeJson);
        JsonElement opened = await CallAsync(client, "document/open", new { path = form + Extension });
        return (client, opened.GetProperty("documentId").GetInt32(), opened.GetProperty("rootComponentId").GetString()!);
    }

    private protected static JsonElement Params(JsonElement notification) => notification.GetProperty("params");

    private protected static JsonElement[] Glyphs(JsonElement update) => [.. Params(update).GetProperty("glyphs").EnumerateArray()];

    private protected static (double X, double Y, double W, double H) Rect(JsonElement glyph)
    {
        JsonElement r = glyph.GetProperty("rect");
        return (r.GetProperty("x").GetDouble(), r.GetProperty("y").GetDouble(), r.GetProperty("width").GetDouble(), r.GetProperty("height").GetDouble());
    }

    private protected async Task<JsonElement[]> SelectAsync(TestClient client, int documentId, params string[] ids)
    {
        await CallAsync(client, "selection/set", new { documentId, componentIds = ids });
        JsonElement changed = await client.WaitForNotificationAsync("selection/changed");
        Assert.Equal(ids, Params(changed).GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()!));
        return Glyphs(await client.WaitForNotificationAsync("glyphs/update"));
    }

    private protected async Task<string?> HitAsync(TestClient client, int documentId, double x, double y)
    {
        JsonElement result = await CallAsync(client, "selection/hitTest", new { documentId, position = new { x, y } });
        return result.TryGetProperty("componentId", out JsonElement id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;
    }

    private protected static (double X, double Y) Center(JsonElement border)
    {
        (double x, double y, double w, double h) = Rect(border);
        return (x + w / 2, y + h / 2);
    }

    /// <summary>The component of the reloaded design, or null.</summary>
    private protected static Task<object?> Find(DesignerFile file, string name)
        => Core.Platform.UiThread.Current.InvokeAsync<object?>(() => file.Design!.Find(name));

    private protected static string ApplyEdits(string text, JsonElement edits)
    {
        foreach (JsonElement edit in edits.EnumerateArray())
        {
            int start = edit.GetProperty("start").GetInt32();
            int end = edit.GetProperty("end").GetInt32();
            text = string.Concat(text.AsSpan(0, start), edit.GetProperty("newText").GetString(), text.AsSpan(end));
        }

        return text;
    }

    /// <summary>The designer file's text as the server has it now.</summary>
    private protected string Text(int documentId) => _server.Documents.Find(documentId)!.File!.Editor.Text;

    /// <summary>
    ///  Compares a document's text with Golden/<paramref name="name"/>.Designer.cs (the whole expected file). With
    ///  UPDATE_GOLDEN=1 the file is written instead, for review.
    /// </summary>
    private protected async Task AssertGoldenAsync(string name, int documentId)
    {
        string path = Path.Combine(SampleProject.RepoRoot, "tests", "WinFormsNT.Designer.Server.Tests", "Golden", name + ".Designer.cs");
        string actual = Text(documentId);
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, actual);
        }

        Assert.True(File.Exists(path), $"{path} is missing; run the tests with UPDATE_GOLDEN=1 and review it.");
        Assert.Equal(await File.ReadAllTextAsync(path), actual);
    }
}
