// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Server.Hosting;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>The server in process, reached over real sockets.</summary>
public sealed class DesignerServerTests : IAsyncLifetime
{
    private const string Token = "test-token-0123456789abcdef0123456789";
    private readonly string _clientRoot = Directory.CreateTempSubdirectory("designer-client-").FullName;
    private readonly string _logPath = Path.Combine(Path.GetTempPath(), $"designer-{Guid.NewGuid():N}.log");
    private DesignerServer _server = null!;

    public async Task InitializeAsync()
    {
        File.WriteAllText(Path.Combine(_clientRoot, "index.html"), "<!doctype html><title>test client</title>");
        SessionToken token = SessionToken.Resolve(HostKind.VSCode, Token, out _)!;
        _server = DesignerServer.Create(new ServerOptions { ClassicCode = true, ClientRoot = _clientRoot, LogPath = _logPath, LogLevel = ServerLogLevel.Trace }, token);
        await _server.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        Directory.Delete(_clientRoot, recursive: true);
        File.Delete(_logPath);
    }

    private HttpClient Http() => new() { BaseAddress = new Uri($"http://127.0.0.1:{_server.Port}/") };

    [Fact]
    public async Task ServesTheWebClient_WithSecurityHeaders()
    {
        using HttpClient http = Http();

        HttpResponseMessage response = await http.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("test client", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains("default-src 'self'", response.Content.Headers.Concat(response.Headers).Single(h => h.Key == "Content-Security-Policy").Value.Single(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("evil.example")]
    [InlineData("127.0.0.1:1")]
    public async Task ForeignHostHeaders_AreRefused(string host)
    {
        using HttpClient http = Http();
        using HttpRequestMessage request = new(HttpMethod.Get, "/");
        request.Headers.Host = host;

        HttpResponseMessage response = await http.SendAsync(request);

        Assert.Equal(HttpStatusCode.MisdirectedRequest, response.StatusCode);
    }

    [Fact]
    public async Task LocalhostHostHeader_IsAccepted()
    {
        using HttpClient http = Http();
        using HttpRequestMessage request = new(HttpMethod.Get, "/");
        request.Headers.Host = $"localhost:{_server.Port}";

        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task ListensOnLoopbackOnly()
    {
        string[] addresses = [.. _server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses];

        Assert.Equal([$"http://127.0.0.1:{_server.Port}"], addresses);

        // Where the machine has another IPv4 address, the port is closed on it.
        IPAddress? external = (await Dns.GetHostAddressesAsync(Dns.GetHostName()))
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        if (external is not null)
        {
            using TcpClient tcp = new();
            await Assert.ThrowsAnyAsync<SocketException>(() => tcp.ConnectAsync(external, _server.Port));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token-0123456789abcdef0123456789")]
    public async Task WebSocket_WithoutTheToken_IsRefused(string? token)
    {
        WebSocketException error = await Assert.ThrowsAsync<WebSocketException>(() => TestClient.ConnectAsync(_server.Port, token));

        Assert.Contains("401", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PlainHttp_ToTheWebSocketPath_IsABadRequest()
    {
        using HttpClient http = Http();

        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/ws?token=" + Token)).StatusCode);
    }

    [Fact]
    public async Task WebSocket_InitializesAndShutsDown()
    {
        await using TestClient client = await TestClient.ConnectAsync(_server.Port, Token);

        JsonElement initialized = await client.RequestAsync(TestClient.InitializeJson);
        JsonElement shutdown = await client.RequestAsync("""{"jsonrpc":"2.0","id":2,"method":"session/shutdown"}""");

        Assert.Equal(Protocol.ProtocolInfo.Version, initialized.GetProperty("result").GetProperty("protocolVersion").GetInt32());
        Assert.Equal(JsonValueKind.Null, shutdown.GetProperty("result").ValueKind);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, await client.WaitForCloseAsync());
    }

    [Fact]
    public async Task WebSocket_ReportsErrorsAndKeepsTheConnection()
    {
        await using TestClient client = await TestClient.ConnectAsync(_server.Port, Token);

        JsonElement parseError = await client.RequestAsync("{oops");
        JsonElement initialized = await client.RequestAsync(TestClient.InitializeJson);

        Assert.Equal(RpcErrorCodes.ParseError, parseError.GetProperty("error").GetProperty("code").GetInt32());
        Assert.True(initialized.TryGetProperty("result", out _));
    }

    [Fact]
    public async Task BinaryMessagesFromTheClient_CloseTheConnection()
    {
        await using TestClient client = await TestClient.ConnectAsync(_server.Port, Token);

        await client.Socket.SendAsync(new byte[] { 1, 2, 3 }, WebSocketMessageType.Binary, true, CancellationToken.None);

        Assert.Equal(WebSocketCloseStatus.InvalidMessageType, await client.WaitForCloseAsync());
    }

    [Fact]
    public async Task ConnectionsAreIndependentSessions()
    {
        await using TestClient a = await TestClient.ConnectAsync(_server.Port, Token);
        await using TestClient b = await TestClient.ConnectAsync(_server.Port, Token);

        string idA = (await a.RequestAsync(TestClient.InitializeJson)).GetProperty("result").GetProperty("sessionId").GetString()!;
        JsonElement bBeforeInit = await b.RequestAsync("""{"jsonrpc":"2.0","id":5,"method":"undo","params":{"documentId":1}}""");
        string idB = (await b.RequestAsync(TestClient.InitializeJson)).GetProperty("result").GetProperty("sessionId").GetString()!;

        Assert.Equal(RpcErrorCodes.NotInitialized, bBeforeInit.GetProperty("error").GetProperty("code").GetInt32());
        Assert.NotEqual(idA, idB);
    }

    [Fact]
    public async Task TheTokenNeverReachesTheLog_EvenAtTrace()
    {
        await using (TestClient client = await TestClient.ConnectAsync(_server.Port, Token))
        {
            await client.RequestAsync(TestClient.InitializeJson);
        }

        await Assert.ThrowsAsync<WebSocketException>(() => TestClient.ConnectAsync(_server.Port, Token + "-wrong"));
        using (HttpClient http = Http())
        {
            await http.GetAsync("/index.html?token=" + Token);
        }

        string log = await ReadSharedAsync(_logPath);
        Assert.Contains("initialized", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dispose_ClosesTheLogFile()
    {
        string path = Path.Combine(Path.GetTempPath(), $"designer-{Guid.NewGuid():N}.log");
        DesignerServer server = DesignerServer.Create(new ServerOptions { ClassicCode = true, LogPath = path, ClientRoot = _clientRoot }, SessionToken.Generate());
        await server.StartAsync();

        await server.DisposeAsync();

        // Opening without sharing fails on every OS while another handle is open.
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }

        File.Delete(path);
    }

    [Fact]
    public async Task MissingWebClient_ExplainsHowToBuildIt()
    {
        string empty = Directory.CreateTempSubdirectory("designer-empty-").FullName;
        try
        {
            await using DesignerServer server = DesignerServer.Create(new ServerOptions { ClassicCode = true, ClientRoot = empty, LogLevel = ServerLogLevel.None }, SessionToken.Generate());
            await server.StartAsync();
            using HttpClient http = new() { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}/") };

            HttpResponseMessage response = await http.GetAsync("/");

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Contains("npm run build", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }

    private static async Task<string> ReadSharedAsync(string path)
    {
        await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(stream);
        return await reader.ReadToEndAsync();
    }
}
