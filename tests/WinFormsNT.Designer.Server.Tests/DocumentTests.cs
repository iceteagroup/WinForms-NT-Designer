// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Net;
using System.Text.Json;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Server.Hosting;
using WinFormsNT.Designer.Server.Streaming;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>document/open, viewport/set, frames and frame/ack over a real WebSocket.</summary>
public sealed class DocumentTests : IAsyncLifetime
{
    private const string Token = "doc-test-token-0123456789abcdef0123456789";
    private DesignerServer _server = null!;
    private DesignerServer _noSamples = null!;

    public async Task InitializeAsync()
    {
        SessionToken token = SessionToken.Resolve(HostKind.VSCode, Token, out _)!;
        _server = DesignerServer.Create(new ServerOptions { ClassicCode = true, Samples = true, LogLevel = ServerLogLevel.None }, token);
        _noSamples = DesignerServer.Create(new ServerOptions { ClassicCode = true, LogLevel = ServerLogLevel.None }, token);
        await _server.StartAsync();
        await _noSamples.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        await _noSamples.DisposeAsync();
    }

    private static async Task<TestClient> InitializedClient(DesignerServer server)
    {
        TestClient client = await TestClient.ConnectAsync(server.Port, Token);
        await client.RequestAsync(TestClient.InitializeJson);
        return client;
    }

    private static string Request(int id, string method, string parameters) => $$"""{"jsonrpc":"2.0","id":{{id}},"method":"{{method}}","params":{{parameters}}}""";

    private static int ErrorCode(JsonElement response) => response.GetProperty("error").GetProperty("code").GetInt32();

    /// <summary>Phase 9: at 300% the frame is rendered at zoom * dpr, cropped to the viewport from the scroll offset.</summary>
    [Fact]
    public async Task AZoomedViewport_IsRenderedAtZoomTimesDpr_FromTheScrollOffset()
    {
        await using TestClient client = await InitializedClient(_server);
        int documentId = (await client.RequestAsync(Request(2, "document/open", """{"path":"sample:basic"}"""))).GetProperty("result").GetProperty("documentId").GetInt32();
        JsonElement viewport = await client.RequestAsync(Request(3, "viewport/set", $$"""{"documentId":{{documentId}},"zoom":3,"dpr":1,"scrollX":100,"scrollY":50,"width":400,"height":300}"""));
        Assert.True(viewport.TryGetProperty("result", out _), viewport.GetRawText());

        Frame frame = Frame.Decode(await client.ReceiveFrameAsync());
        Assert.Equal(3f, frame.Scale);
        Assert.Equal((300, 150, 400, 300), (frame.ViewportX, frame.ViewportY, frame.ViewportWidth, frame.ViewportHeight));
        FrameRect rect = Assert.Single(frame.Rects);
        Assert.Equal((300, 150, 400, 300), (rect.X, rect.Y, rect.Width, rect.Height));
    }

    [Fact]
    public async Task OpenSample_ThenViewport_StreamsAFullFrameMatchingTheServerRender()
    {
        await using TestClient client = await InitializedClient(_server);

        JsonElement opened = (await client.RequestAsync(Request(2, "document/open", """{"path":"sample:basic"}"""))).GetProperty("result");
        int documentId = opened.GetProperty("documentId").GetInt32();
        JsonElement root = opened.GetProperty("rootBounds");
        Assert.True(root.GetProperty("width").GetDouble() > 640);
        Assert.Equal(0, opened.GetProperty("diagnostics").GetArrayLength());

        JsonElement viewport = await client.RequestAsync(Request(3, "viewport/set", $$"""{"documentId":{{documentId}},"zoom":1,"dpr":2,"scrollX":0,"scrollY":0,"width":1000,"height":800}"""));
        Assert.True(viewport.TryGetProperty("result", out _), viewport.GetRawText());

        Frame frame = Frame.Decode(await client.ReceiveFrameAsync());
        Assert.Equal((uint)documentId, frame.DocumentId);
        Assert.True(frame.Flags.HasFlag(FrameFlags.FullFrame));
        Assert.Equal(2f, frame.Scale);
        Assert.Equal((2000, 1600), (frame.ViewportWidth, frame.ViewportHeight));
        FrameRect rect = Assert.Single(frame.Rects);
        Assert.Equal((int)Math.Round(root.GetProperty("width").GetDouble() * 2), rect.Width);

        // The server-side render (debug endpoint) is what the frame carries.
        using HttpClient http = new();
        HttpResponseMessage pixels = await http.GetAsync($"http://127.0.0.1:{_server.Port}/debug/pixels?document={documentId}&token={Token}");
        Assert.Equal(HttpStatusCode.OK, pixels.StatusCode);
        byte[] reference = await pixels.Content.ReadAsByteArrayAsync();
        byte[] payload = frame.Compression == FrameCompression.Lz4 ? FrameCompressor.Decompress(rect.Payload.Span, rect.Width * rect.Height * 4) : rect.Payload.ToArray();
        Assert.Equal(reference, payload);

        await client.SendAsync($$$"""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":{{{documentId}}},"seq":{{{frame.FrameSeq}}}}}""");
        JsonElement closed = await client.RequestAsync(Request(4, "document/close", $$"""{"documentId":{{documentId}}}"""));
        Assert.Equal(JsonValueKind.Null, closed.GetProperty("result").ValueKind);
        Assert.Null(_server.Documents.Find(documentId));
    }

    [Fact]
    public async Task ChangingTheTheme_RecompositesTheSurface_OverTheNewBackground()
    {
        await using TestClient client = await InitializedClient(_server);
        int documentId = (await client.RequestAsync(Request(2, "document/open", """{"path":"sample:basic"}"""))).GetProperty("result").GetProperty("documentId").GetInt32();
        await client.RequestAsync(Request(3, "viewport/set", $$"""{"documentId":{{documentId}},"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":1000,"height":800}"""));

        // The window's rounded top-left corner shows the design-area color behind it.
        Assert.Equal([0xF0, 0xF0, 0xF0, 0xFF], await CornerAsync(client, documentId));

        JsonElement result = (await client.RequestAsync(Request(4, "session/setTheme", """{"theme":"dark"}"""))).GetProperty("result");

        Assert.Equal("#252526", result.GetProperty("surfaceBackground").GetString());
        Assert.Equal([0x25, 0x25, 0x26, 0xFF], await CornerAsync(client, documentId));
    }

    /// <summary>The top-left pixel of the next frame that repaints it (frames are acknowledged as they come).</summary>
    private static async Task<byte[]> CornerAsync(TestClient client, int documentId)
    {
        while (true)
        {
            Frame frame = Frame.Decode(await client.ReceiveFrameAsync(TimeSpan.FromSeconds(30)));
            await client.SendAsync($$$"""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":{{{documentId}}},"seq":{{{frame.FrameSeq}}}}}""");
            if (frame.Rects.FirstOrDefault(r => r.X == 0 && r.Y == 0) is { Width: > 0 } rect)
            {
                byte[] payload = frame.Compression == FrameCompression.Lz4 ? FrameCompressor.Decompress(rect.Payload.Span, rect.Width * rect.Height * 4) : rect.Payload.ToArray();
                return payload[..4];
            }
        }
    }

    [Fact]
    public async Task ClosingTheConnection_ClosesItsDocuments()
    {
        int documentId;
        await using (TestClient client = await InitializedClient(_server))
        {
            documentId = (await client.RequestAsync(Request(2, "document/open", """{"path":"sample:basic"}"""))).GetProperty("result").GetProperty("documentId").GetInt32();
            Assert.NotNull(_server.Documents.Find(documentId));
        }

        for (int i = 0; i < 50 && _server.Documents.Find(documentId) is not null; i++)
        {
            await Task.Delay(100);
        }

        Assert.Null(_server.Documents.Find(documentId));
    }

    [Theory]
    [InlineData("sample:nope", RpcErrorCodes.NotFound)]
    // A form's file needs a project (--project); FormDocumentTests opens forms of one.
    [InlineData("/repo/Form1.cs", RpcErrorCodes.InvalidParams)]
    public async Task Open_ReportsUnknownSamplesAndFiles(string path, int code)
    {
        await using TestClient client = await InitializedClient(_server);

        Assert.Equal(code, ErrorCode(await client.RequestAsync(Request(2, "document/open", $$"""{"path":"{{path}}"}"""))));
    }

    [Fact]
    public async Task Samples_NeedTheSamplesSwitch_AndSoDoesTheDebugEndpoint()
    {
        await using TestClient client = await InitializedClient(_noSamples);

        Assert.Equal(RpcErrorCodes.InvalidParams, ErrorCode(await client.RequestAsync(Request(2, "document/open", """{"path":"sample:basic"}"""))));
        using HttpClient http = new();
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"http://127.0.0.1:{_noSamples.Port}/debug/pixels?document=1&token={Token}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync($"http://127.0.0.1:{_server.Port}/debug/pixels?document=1&token=wrong")).StatusCode);
    }

    [Theory]
    [InlineData("""{"documentId":DOC,"zoom":9,"dpr":1,"scrollX":0,"scrollY":0,"width":100,"height":100}""", RpcErrorCodes.InvalidParams)]
    [InlineData("""{"documentId":DOC,"zoom":0.2,"dpr":1,"scrollX":0,"scrollY":0,"width":100,"height":100}""", RpcErrorCodes.InvalidParams)]
    [InlineData("""{"documentId":DOC,"zoom":8,"dpr":4,"scrollX":0,"scrollY":0,"width":100,"height":100}""", RpcErrorCodes.InvalidParams)]
    [InlineData("""{"documentId":DOC,"zoom":1,"dpr":0,"scrollX":0,"scrollY":0,"width":100,"height":100}""", RpcErrorCodes.InvalidParams)]
    [InlineData("""{"documentId":DOC,"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":-1,"height":100}""", RpcErrorCodes.InvalidParams)]
    [InlineData("""{"documentId":DOC,"zoom":1,"dpr":4,"scrollX":0,"scrollY":0,"width":5000,"height":100}""", RpcErrorCodes.InvalidParams)]
    [InlineData("""{"documentId":999999,"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":100,"height":100}""", RpcErrorCodes.NotFound)]
    public async Task Viewport_RejectsInvalidValues(string parameters, int code)
    {
        await using TestClient client = await InitializedClient(_server);
        int documentId = (await client.RequestAsync(Request(2, "document/open", """{"path":"sample:basic"}"""))).GetProperty("result").GetProperty("documentId").GetInt32();

        JsonElement response = await client.RequestAsync(Request(3, "viewport/set", parameters.Replace("DOC", documentId.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)));

        Assert.Equal(code, ErrorCode(response));
    }

    [Fact]
    public async Task ProjectRequests_NeedAProject()
    {
        await using TestClient client = await InitializedClient(_server);

        Assert.Equal(RpcErrorCodes.InvalidParams, ErrorCode(await client.RequestAsync(Request(2, "project/build", "null"))));
        Assert.Equal(RpcErrorCodes.InvalidParams, ErrorCode(await client.RequestAsync(Request(3, "document/open", """{"path":"type:A.B"}"""))));
    }

    [Fact]
    public async Task DocumentsOfAnotherSession_AreNotVisible()
    {
        await using TestClient owner = await InitializedClient(_server);
        await using TestClient other = await InitializedClient(_server);
        int documentId = (await owner.RequestAsync(Request(2, "document/open", """{"path":"sample:basic"}"""))).GetProperty("result").GetProperty("documentId").GetInt32();

        Assert.Equal(RpcErrorCodes.NotFound, ErrorCode(await other.RequestAsync(Request(2, "document/close", $$"""{"documentId":{{documentId}}}"""))));
    }
}
