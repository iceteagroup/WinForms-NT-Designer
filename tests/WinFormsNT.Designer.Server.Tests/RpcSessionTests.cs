// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using WinFormsNT.Designer.Protocol;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Tests;

public partial class RpcSessionTests
{
    private static readonly string Initialize = $$$"""{"jsonrpc":"2.0","id":1,"method":"session/initialize","params":{"protocolVersion":{{{ProtocolInfo.Version}}},"dpr":1.5,"theme":"dark","host":"standalone"}}""";

    private static RpcSession NewSession() => new(NullLogger.Instance);

    private static async Task<JsonElement> Send(RpcSession session, string json)
    {
        string? response = await session.HandleAsync(json, CancellationToken.None);
        Assert.NotNull(response);
        return JsonDocument.Parse(response).RootElement;
    }

    private static void AssertError(JsonElement response, int code, string? idJson = null)
    {
        Assert.Equal("2.0", response.GetProperty("jsonrpc").GetString());
        Assert.Equal(code, response.GetProperty("error").GetProperty("code").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(response.GetProperty("error").GetProperty("message").GetString()));
        if (idJson is not null)
        {
            Assert.Equal(idJson, response.GetProperty("id").GetRawText());
        }
    }

    [Fact]
    public async Task Initialize_ReturnsTheServerIdentity()
    {
        RpcSession session = NewSession();

        JsonElement response = await Send(session, Initialize);

        JsonElement result = response.GetProperty("result");
        Assert.Equal("1", response.GetProperty("id").GetRawText());
        Assert.Equal(ProtocolInfo.Version, result.GetProperty("protocolVersion").GetInt32());
        Assert.Equal(RpcSession.ServerVersion, result.GetProperty("serverVersion").GetString());
        Assert.Equal(session.SessionId, result.GetProperty("sessionId").GetString());
        Assert.True(session.IsInitialized);
        Assert.Equal(1.5, session.Client!.Dpr);
    }

    [Fact]
    public async Task VersionMismatch_IsAHardErrorWithBothVersions()
    {
        RpcSession session = NewSession();

        JsonElement response = await Send(session, Initialize.Replace($"\"protocolVersion\":{ProtocolInfo.Version}", "\"protocolVersion\":99", StringComparison.Ordinal));

        AssertError(response, RpcErrorCodes.ProtocolVersionMismatch, "1");
        string message = response.GetProperty("error").GetProperty("message").GetString()!;
        Assert.Contains("99", message, StringComparison.Ordinal);
        Assert.Contains($"version {ProtocolInfo.Version}", message, StringComparison.Ordinal);
        Assert.False(session.IsInitialized);
    }

    [Fact]
    public async Task SecondInitialize_IsRefused()
    {
        RpcSession session = NewSession();
        await Send(session, Initialize);

        AssertError(await Send(session, Initialize.Replace("\"id\":1", "\"id\":2", StringComparison.Ordinal)), RpcErrorCodes.AlreadyInitialized, "2");
    }

    [Fact]
    public async Task RequestsBeforeInitialize_AreRefused()
    {
        AssertError(await Send(NewSession(), """{"jsonrpc":"2.0","id":"a","method":"undo","params":{"documentId":1}}"""), RpcErrorCodes.NotInitialized, "\"a\"");
    }

    [Fact]
    public async Task ProtocolMethodsWithoutAHandler_AreNotImplemented()
    {
        RpcSession session = NewSession();
        await Send(session, Initialize);

        AssertError(await Send(session, """{"jsonrpc":"2.0","id":2,"method":"document/open","params":{"path":"/x.cs"}}"""), RpcErrorCodes.NotImplemented, "2");
    }

    [Theory]
    [InlineData("no/such")]
    [InlineData("glyphs/update")]
    [InlineData("frame/ack")]
    public async Task UnknownMethodsAndWrongDirections_AreNotFound(string method)
    {
        RpcSession session = NewSession();
        await Send(session, Initialize);

        AssertError(await Send(session, $$$"""{"jsonrpc":"2.0","id":3,"method":"{{{method}}}","params":{}}"""), RpcErrorCodes.MethodNotFound, "3");
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"session/initialize"}""", "missing params")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"session/initialize","params":{"protocolVersion":1}}""", "missing members")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"session/initialize","params":{"protocolVersion":1,"dpr":1,"theme":"neon","host":"standalone"}}""", "bad enum")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"session/initialize","params":[1]}""", "array params")]
    public async Task InvalidParams_AreReported(string json, string reason)
    {
        RpcSession session = NewSession();

        AssertError(await Send(session, json), RpcErrorCodes.InvalidParams, "1");
        Assert.False(session.IsInitialized, reason);
    }

    [Fact]
    public async Task MethodsWithoutParams_RejectParams()
    {
        RpcSession session = NewSession();
        await Send(session, Initialize);

        AssertError(await Send(session, """{"jsonrpc":"2.0","id":2,"method":"session/shutdown","params":{"x":1}}"""), RpcErrorCodes.InvalidParams, "2");
        Assert.False(session.ShutdownRequested);
    }

    [Theory]
    [InlineData("{not json", RpcErrorCodes.ParseError)]
    [InlineData("""[{"jsonrpc":"2.0","id":1,"method":"undo"}]""", RpcErrorCodes.InvalidRequest)]
    [InlineData("42", RpcErrorCodes.InvalidRequest)]
    [InlineData("""{"jsonrpc":"2.0","id":{},"method":"undo"}""", RpcErrorCodes.InvalidRequest)]
    [InlineData("""{"jsonrpc":"2.0","id":null,"method":"undo"}""", RpcErrorCodes.InvalidRequest)]
    public async Task UnreadableRequests_AnswerWithANullId(string json, int code)
    {
        AssertError(await Send(NewSession(), json), code, "null");
    }

    [Theory]
    [InlineData("""{"jsonrpc":"1.0","id":5,"method":"undo"}""")]
    [InlineData("""{"id":5,"method":"undo"}""")]
    [InlineData("""{"jsonrpc":"2.0","id":5,"method":7}""")]
    public async Task InvalidEnvelopes_KeepTheirId(string json)
    {
        AssertError(await Send(NewSession(), json), RpcErrorCodes.InvalidRequest, "5");
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":1,"seq":2}}""")]
    [InlineData("""{"jsonrpc":"2.0","method":"no/such"}""")]
    [InlineData("""{"jsonrpc":"2.0","id":9,"result":null}""")]
    public async Task NotificationsAndResponses_GetNoAnswer(string json)
    {
        Assert.Null(await NewSession().HandleAsync(json, CancellationToken.None));
    }

    [Fact]
    public async Task Shutdown_ReturnsNullAndMarksTheSession()
    {
        RpcSession session = NewSession();
        await Send(session, Initialize);

        JsonElement response = await Send(session, """{"jsonrpc":"2.0","id":2,"method":"session/shutdown"}""");

        Assert.Equal(JsonValueKind.Null, response.GetProperty("result").ValueKind);
        Assert.True(session.ShutdownRequested);
    }

    [Fact]
    public async Task HandlerFailures_AreInternalErrors_WithoutDetails()
    {
        RpcSession session = NewSession();
        await Send(session, Initialize);
        session.Handle<object, object>(RpcMethods.Undo, (_, _) => throw new InvalidOperationException("secret path /home/x"));

        JsonElement response = await Send(session, """{"jsonrpc":"2.0","id":2,"method":"undo","params":{"documentId":1}}""");

        AssertError(response, RpcErrorCodes.InternalError, "2");
        Assert.DoesNotContain("secret", response.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Initialize_ReturnsTheSurfaceBackgroundOfTheTheme()
    {
        JsonElement result = (await Send(NewSession(), Initialize)).GetProperty("result");

        Assert.Equal("#252526", result.GetProperty("surfaceBackground").GetString());
    }

    [Fact]
    public async Task Notifications_ReachTheirHandler_OnlyAfterInitialize_WithValidParams()
    {
        RpcSession session = NewSession();
        List<uint> acks = [];
        session.OnNotification<WinFormsNT.Designer.Protocol.Messages.FrameAckParams>(RpcMethods.FrameAck, p => acks.Add(p!.Seq));
        const string ack = """{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":1,"seq":5}}""";

        await session.HandleAsync(ack, CancellationToken.None);
        await Send(session, Initialize);
        await session.HandleAsync(ack, CancellationToken.None);
        await session.HandleAsync("""{"jsonrpc":"2.0","method":"frame/ack","params":{"seq":"x"}}""", CancellationToken.None);
        await session.HandleAsync("""{"jsonrpc":"2.0","method":"frame/ack"}""", CancellationToken.None);

        Assert.Equal([5u], acks);
    }

    [Fact]
    public void Close_DisposesOwnedResources_NewestFirst()
    {
        RpcSession session = NewSession();
        List<int> disposed = [];
        session.OwnResource(new Disposer(() => disposed.Add(1)));
        session.OwnResource(new Disposer(() => disposed.Add(2)));

        session.Close();
        session.Close();

        Assert.Equal([2, 1], disposed);
    }

    private sealed class Disposer(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    [Fact]
    public void Handle_RejectsNonProtocolMethods()
    {
        Assert.Throws<ArgumentException>(() => NewSession().Handle<object, object>("no/such", (_, _) => default));
        Assert.Throws<ArgumentException>(() => NewSession().Handle<object, object>(RpcMethods.GlyphsUpdate, (_, _) => default));
        Assert.Throws<ArgumentException>(() => NewSession().OnNotification<object>(RpcMethods.Undo, _ => { }));
    }
}
