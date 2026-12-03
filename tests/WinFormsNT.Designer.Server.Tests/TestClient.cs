// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>A minimal protocol client over a real WebSocket.</summary>
internal sealed class TestClient(ClientWebSocket socket) : IAsyncDisposable
{
    public static readonly string InitializeJson = $$$"""{"jsonrpc":"2.0","id":1,"method":"session/initialize","params":{"protocolVersion":{{{Protocol.ProtocolInfo.Version}}},"dpr":1,"theme":"light","host":"standalone"}}""";

    public ClientWebSocket Socket => socket;

    public static async Task<TestClient> ConnectAsync(int port, string? token)
    {
        ClientWebSocket socket = new();
        string query = token is null ? "" : "?token=" + Uri.EscapeDataString(token);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws{query}"), timeout.Token);
        return new TestClient(socket);
    }

    /// <summary>Binary messages (frames) received while waiting for text.</summary>
    public Queue<byte[]> Frames { get; } = new();

    /// <summary>Sends a request and returns its response; notifications and frames that arrive first are queued.</summary>
    public async Task<JsonElement> RequestAsync(string json)
    {
        await SendAsync(json);
        int? id = RequestId(json);
        while (true)
        {
            JsonElement message = JsonDocument.Parse(await ReceiveTextAsync()).RootElement;
            if (!message.TryGetProperty("id", out JsonElement got) && message.TryGetProperty("method", out _))
            {
                Notifications.Add(message);
                if (id is not null)
                {
                    continue;
                }
            }

            if (id is null || got.ValueKind != JsonValueKind.Number || got.GetInt32() == id)
            {
                return message;
            }

            // The response of another request still pending (a concurrent method's may come at any time).
            _responses[got.GetInt32()] = message;
        }
    }

    /// <summary>Responses that arrived while another message was waited for, by request id.</summary>
    private readonly Dictionary<int, JsonElement> _responses = [];

    /// <summary>Whether the response of the request <paramref name="id"/> has been received already.</summary>
    public bool HasResponse(int id) => _responses.ContainsKey(id);

    /// <summary>The response of a request sent with <see cref="SendAsync"/>; notifications and frames that arrive first are queued.</summary>
    public async Task<JsonElement> WaitForResponseAsync(int id, TimeSpan? timeout = null)
    {
        DateTime deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(60));
        while (true)
        {
            if (_responses.Remove(id, out JsonElement known))
            {
                return known;
            }

            TimeSpan left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                throw new TimeoutException($"No response to request {id}.");
            }

            (WebSocketMessageType type, byte[] data) = await ReceiveAsync(left);
            if (type == WebSocketMessageType.Binary)
            {
                Frames.Enqueue(data);
            }
            else
            {
                Keep(JsonDocument.Parse(data).RootElement.Clone());
            }
        }
    }

    /// <summary>Files a text message that nobody waits for right now: a notification, or a numbered response.</summary>
    private void Keep(JsonElement message)
    {
        if (message.TryGetProperty("method", out _))
        {
            Notifications.Add(message);
        }
        else if (message.TryGetProperty("id", out JsonElement id) && id.ValueKind == JsonValueKind.Number)
        {
            _responses[id.GetInt32()] = message;
        }
    }

    /// <summary>Server notifications received so far (oldest first).</summary>
    public List<JsonElement> Notifications { get; } = [];

    /// <summary>The first notification of <paramref name="method"/> not taken yet; frames that arrive meanwhile are queued.</summary>
    public async Task<JsonElement> WaitForNotificationAsync(string method, TimeSpan? timeout = null)
    {
        DateTime deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(60));
        while (true)
        {
            int index = Notifications.FindIndex(n => n.GetProperty("method").GetString() == method);
            if (index >= 0)
            {
                JsonElement found = Notifications[index];
                Notifications.RemoveAt(index);
                return found;
            }

            TimeSpan left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                throw new TimeoutException($"No {method} notification.");
            }

            (WebSocketMessageType type, byte[] data) = await ReceiveAsync(left);
            if (type == WebSocketMessageType.Binary)
            {
                Frames.Enqueue(data);
            }
            else
            {
                Keep(JsonDocument.Parse(data).RootElement.Clone());
            }
        }
    }

    /// <summary>The numeric id of a request, or null (notifications, and malformed JSON sent on purpose).</summary>
    private static int? RequestId(string json)
    {
        try
        {
            return JsonDocument.Parse(json).RootElement.TryGetProperty("id", out JsonElement i) && i.ValueKind == JsonValueKind.Number ? i.GetInt32() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public Task SendAsync(string json) => socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);

    /// <summary>The next text message; binary messages before it go to <see cref="Frames"/>.</summary>
    public async Task<string> ReceiveTextAsync()
    {
        while (true)
        {
            (WebSocketMessageType type, byte[] data) = await ReceiveAsync();
            if (type == WebSocketMessageType.Text)
            {
                return Encoding.UTF8.GetString(data);
            }

            Frames.Enqueue(data);
        }
    }

    /// <summary>The next frame (queued or received); notifications before it are kept in <see cref="Notifications"/>.</summary>
    public async Task<byte[]> ReceiveFrameAsync(TimeSpan? timeout = null)
    {
        if (Frames.TryDequeue(out byte[]? queued))
        {
            return queued;
        }

        while (true)
        {
            (WebSocketMessageType type, byte[] data) = await ReceiveAsync(timeout);
            if (type == WebSocketMessageType.Binary)
            {
                return data;
            }

            Keep(JsonDocument.Parse(data).RootElement.Clone());
        }
    }

    /// <summary>A receive begun by <see cref="SeesNotificationAsync"/> that nothing has ended yet: the next message.</summary>
    private Task<(WebSocketMessageType Type, byte[] Data)>? _pending;

    /// <summary>
    ///  Whether a notification of <paramref name="method"/> arrives within <paramref name="duration"/> (it is left in
    ///  <see cref="Notifications"/>). The connection is read meanwhile and stays usable when nothing arrives: a receive
    ///  that is cancelled ends its socket, so the one begun here is left waiting for the next message.
    /// </summary>
    public async Task<bool> SeesNotificationAsync(string method, TimeSpan duration)
    {
        DateTime deadline = DateTime.UtcNow + duration;
        while (true)
        {
            if (Notifications.Exists(n => n.GetProperty("method").GetString() == method))
            {
                return true;
            }

            TimeSpan left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                return false;
            }

            _pending ??= ReceiveMessageAsync(CancellationToken.None);
            if (await Task.WhenAny(_pending, Task.Delay(left)) != _pending)
            {
                return false;
            }

            (WebSocketMessageType type, byte[] data) = await _pending;
            _pending = null;
            if (type == WebSocketMessageType.Binary)
            {
                Frames.Enqueue(data);
            }
            else
            {
                Keep(JsonDocument.Parse(data).RootElement.Clone());
            }
        }
    }

    private async Task<(WebSocketMessageType Type, byte[] Data)> ReceiveAsync(TimeSpan? timeout = null)
    {
        if (_pending is { } pending)
        {
            await pending.WaitAsync(timeout ?? TimeSpan.FromSeconds(10));
            _pending = null;
            return await pending;
        }

        using CancellationTokenSource cancel = new(timeout ?? TimeSpan.FromSeconds(10));
        return await ReceiveMessageAsync(cancel.Token);
    }

    private async Task<(WebSocketMessageType Type, byte[] Data)> ReceiveMessageAsync(CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[64 * 1024];
        using MemoryStream message = new();
        while (true)
        {
            WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new InvalidOperationException($"Closed: {result.CloseStatus} {result.CloseStatusDescription}");
            }

            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                return (result.MessageType, message.ToArray());
            }
        }
    }

    /// <summary>Reads until the server closes; returns the close status.</summary>
    public async Task<WebSocketCloseStatus?> WaitForCloseAsync()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        byte[] buffer = new byte[1024];
        while (true)
        {
            WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, timeout.Token);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return result.CloseStatus;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (socket.State == WebSocketState.Open)
        {
            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "test done", CancellationToken.None);
        }

        socket.Dispose();
    }
}
