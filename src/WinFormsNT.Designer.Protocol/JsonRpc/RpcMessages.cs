// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinFormsNT.Designer.Protocol.JsonRpc;

/// <summary>
///  A JSON-RPC 2.0 message as it travels on the wire (text WebSocket messages). One shape covers requests
///  (<c>id</c> and <c>method</c>), notifications (<c>method</c>, no <c>id</c>) and responses (<c>id</c> and
///  <c>result</c> or <c>error</c>). <c>params</c> and <c>result</c> stay raw JSON here and are bound to the typed
///  contracts by method (<see cref="RpcMethods"/>).
/// </summary>
public sealed record RpcMessage
{
    public const string Version = "2.0";

    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; init; } = Version;

    /// <summary>A number or a string; absent for notifications, <c>null</c> in errors about unreadable requests.</summary>
    public JsonElement? Id { get; init; }

    public string? Method { get; init; }

    public JsonElement? Params { get; init; }

    public JsonElement? Result { get; init; }

    public RpcError? Error { get; init; }
}

/// <summary>The <c>error</c> member of a JSON-RPC response.</summary>
public sealed record RpcError(int Code, string Message)
{
    public JsonElement? Data { get; init; }
}

/// <summary>Error codes: the JSON-RPC 2.0 ones and the designer's own (-32000 to -32099, server errors).</summary>
public static class RpcErrorCodes
{
    public const int ParseError = -32700;
    public const int InvalidRequest = -32600;
    public const int MethodNotFound = -32601;
    public const int InvalidParams = -32602;
    public const int InternalError = -32603;

    /// <summary>The client's protocol version differs from the server's (session/initialize).</summary>
    public const int ProtocolVersionMismatch = -32001;

    /// <summary>A request other than session/initialize arrived before the session was initialized.</summary>
    public const int NotInitialized = -32002;

    /// <summary>session/initialize arrived a second time.</summary>
    public const int AlreadyInitialized = -32003;

    /// <summary>The method exists in the protocol but this server does not handle it yet.</summary>
    public const int NotImplemented = -32004;

    /// <summary>The referenced document, component or session does not exist.</summary>
    public const int NotFound = -32005;

    /// <summary>The request was cancelled by the client (<c>request/cancel</c>; protocol version 19).</summary>
    public const int RequestCancelled = -32006;

    /// <summary>The document is read-only (<c>document/setReadOnly</c>; protocol version 19); the message is the reason.</summary>
    public const int DocumentReadOnly = -32007;
}
