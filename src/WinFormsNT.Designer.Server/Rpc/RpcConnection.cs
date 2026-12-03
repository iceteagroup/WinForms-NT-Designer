// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Buffers;
using System.Net.WebSockets;
using System.Text;
using Microsoft.Extensions.Logging;

namespace WinFormsNT.Designer.Server.Rpc;

/// <summary>
///  Runs one WebSocket: text messages are posted to the <see cref="RpcSession"/>, which answers through this peer. The
///  read loop never waits for a handler: it goes on reading while a request runs, so a notification
///  (<c>frame/ack</c>, <c>request/cancel</c>) is taken at once and a response may overtake an earlier request's. Binary
///  messages are server-to-client only (frames); a client that sends one is disconnected.
/// </summary>
public sealed class RpcConnection : IRpcPeer
{
    private readonly WebSocket socket;
    private readonly RpcSession session;
    private readonly ILogger logger;

    public RpcConnection(WebSocket socket, RpcSession session, ILogger logger)
    {
        this.socket = socket;
        this.session = session;
        this.logger = logger;
        session.Peer = this;
    }

    /// <summary>Largest text message accepted from a client.</summary>
    public const int MaxMessageBytes = 16 * 1024 * 1024;

    private readonly SemaphoreSlim _sendLock = new(1, 1);

    /// <summary>
    ///  The connection's own end, the only thing that cancels a write once it has begun: cancelled with
    ///  <see cref="RunAsync"/>'s token and when the read loop ends. A WebSocket whose send is cancelled is aborted,
    ///  so a sender's token (a frame streamer stopped because its surface closed, an editor's popup cancelled a
    ///  moment after it opened) only gives up its turn to write; cancelled in the middle of a frame, it took the
    ///  whole session with it.
    /// </summary>
    private readonly CancellationTokenSource _lifetime = new();

    /// <summary>
    ///  How long a page that is shown may leave one write untaken. A client that stops reading (a page
    ///  frozen in a debugger) would hold the channel, and every sender behind it, for ever now that a sender cannot
    ///  cancel a write: past this the connection is aborted, deliberately, and the session ends as for any lost
    ///  client. The time a page is hidden for is not counted (<see cref="PageVisibility"/>): a browser throttles or
    ///  suspends a hidden page (a minimised IDE, a locked workstation, a screen that is off), it gets no frames by
    ///  then, and it reads what waited when it is shown again; the deadline starts anew at that moment. A client
    ///  that is gone, hidden or not, ends the read loop, which ends its writes: this is not what finds a dead peer.
    /// </summary>
    public TimeSpan WriteDeadline { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    ///  How long a page that is hidden may leave one write untaken: a hidden page whose renderer hangs would
    ///  else hold every sender behind it for ever (an owner's notification waits for every view's write). Past this
    ///  the connection is given up; a page that is only hidden comes back by itself when it is shown (reconnect.ts).
    /// </summary>
    public TimeSpan HiddenWriteCeiling { get; init; } = TimeSpan.FromMinutes(10);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenRegistration stopping = cancellationToken.Register(static state => ((CancellationTokenSource)state!).Cancel(), _lifetime);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        using MemoryStream message = new();
        session.ShutdownAnswered += CloseAfterShutdown;
        try
        {
            // CloseSent: session/shutdown was answered and the close frame sent; the client's own close is read.
            while (socket.State is WebSocketState.Open or WebSocketState.CloseSent)
            {
                WebSocketReceiveResult received = await socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (received.MessageType == WebSocketMessageType.Close)
                {
                    await CloseAsync(WebSocketCloseStatus.NormalClosure, "closing", cancellationToken).ConfigureAwait(false);
                    return;
                }

                if (received.MessageType == WebSocketMessageType.Binary)
                {
                    await CloseAsync(WebSocketCloseStatus.InvalidMessageType, "Binary messages are server-to-client only.", cancellationToken).ConfigureAwait(false);
                    return;
                }

                if (message.Length + received.Count > MaxMessageBytes)
                {
                    await CloseAsync(WebSocketCloseStatus.MessageTooBig, $"Messages are limited to {MaxMessageBytes} bytes.", cancellationToken).ConfigureAwait(false);
                    return;
                }

                message.Write(buffer, 0, received.Count);
                if (!received.EndOfMessage)
                {
                    continue;
                }

                string text;
                try
                {
                    text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(message.GetBuffer(), 0, (int)message.Length);
                }
                catch (DecoderFallbackException)
                {
                    await CloseAsync(WebSocketCloseStatus.InvalidPayloadData, "Text messages must be UTF-8.", cancellationToken).ConfigureAwait(false);
                    return;
                }
                finally
                {
                    message.SetLength(0);
                }

                logger.LogTrace("Received {Length} characters.", text.Length);
                // Complete at once, unless the session's queue is full: then nothing is read until there is room.
                await session.PostAsync(text, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Server stopping.
        }
        catch (WebSocketException ex)
        {
            logger.LogDebug("WebSocket ended: {Error}", ex.WebSocketErrorCode);
        }
        finally
        {
            // No write goes on for a connection whose reads have ended.
            _lifetime.Cancel();
            ArrayPool<byte>.Shared.Return(buffer);
            session.ShutdownAnswered -= CloseAfterShutdown;

            // The requests still running end first (their tokens are cancelled): Close releases what they use.
            await session.StopAsync().ConfigureAwait(false);
            session.Close();
        }
    }

    /// <summary>Sends a text message (responses and notifications share one ordered channel).</summary>
    public Task SendTextAsync(string text, CancellationToken cancellationToken)
        => WriteAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, cancellationToken);

    /// <summary>Sends a binary message (a frame).</summary>
    public Task SendBinaryAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        => WriteAsync(data, WebSocketMessageType.Binary, cancellationToken);

    /// <summary>
    ///  One message, in its turn. <paramref name="cancellationToken"/> gives up the turn (also when it is cancelled
    ///  just as the turn comes: nothing is written then); the write itself ends with the connection, or with
    ///  <see cref="WriteDeadline"/> when the page is shown.
    /// </summary>
    private async Task WriteAsync(ReadOnlyMemory<byte> data, WebSocketMessageType type, CancellationToken cancellationToken)
    {
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            _lifetime.Token.ThrowIfCancellationRequested();
            // Cancelled with the connection, or when the write is given up below: either way the socket is aborted.
            using CancellationTokenSource givenUp = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            ValueTask sending = socket.SendAsync(data, type, endOfMessage: true, givenUp.Token);
            if (sending.IsCompletedSuccessfully)
            {
                return;
            }

            Task write = sending.AsTask();
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            while (true)
            {
                // Shown: the deadline counts from the later of the write's start and the moment the page was shown
                // (the time it was hidden for does not count). Hidden: only the ceiling, from the write's start.
                bool hidden = session.Page.Hidden;
                TimeSpan left = hidden
                    ? HiddenWriteCeiling - System.Diagnostics.Stopwatch.GetElapsedTime(began)
                    : WriteDeadline - System.Diagnostics.Stopwatch.GetElapsedTime(Math.Max(began, session.Page.ShownAt));
                if (left <= TimeSpan.Zero)
                {
                    // A page took nothing for the whole time: the connection is given up (the read loop ends on it).
                    logger.LogWarning("A write of {Bytes} bytes was not taken in {Seconds} s by a page that is {State}: the connection is aborted.",
                        data.Length, (hidden ? HiddenWriteCeiling : WriteDeadline).TotalSeconds, hidden ? "hidden" : "shown");
                    givenUp.Cancel();
                    socket.Abort();
                    await write.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    throw new OperationCanceledException("The client did not take a write in time.");
                }

                try
                {
                    // Looked at again at least every deadline: the page may be shown or hidden meanwhile.
                    await write.WaitAsync(left < WriteDeadline ? left : WriteDeadline, CancellationToken.None).ConfigureAwait(false);
                    return;
                }
                catch (TimeoutException)
                {
                }
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>The response of <c>session/shutdown</c> was sent: the close frame follows it (the read loop takes the client's).</summary>
    private void CloseAfterShutdown() => _ = CloseOutputAsync();

    private async Task CloseOutputAsync()
    {
        try
        {
            await _sendLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "session/shutdown", CancellationToken.None).ConfigureAwait(false);
                }
            }
            finally
            {
                _sendLock.Release();
            }
        }
        catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or InvalidOperationException)
        {
            logger.LogDebug("Closing after session/shutdown failed: {Error}", ex.GetType().Name);
        }
    }

    private async Task CloseAsync(WebSocketCloseStatus status, string reason, CancellationToken cancellationToken)
    {
        if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            await socket.CloseAsync(status, reason, cancellationToken).ConfigureAwait(false);
        }
    }
}
