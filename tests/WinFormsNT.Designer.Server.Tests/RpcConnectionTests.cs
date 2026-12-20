// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Net.WebSockets;
using Microsoft.Extensions.Logging.Abstractions;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  A sender's cancellation and the connection. A WebSocket whose send is cancelled is aborted: a frame
///  streamer stopped in the middle of a frame (its editor's popup closed a moment after it opened, as a quick Escape
///  or a click on a value does) took the whole session with it, and the page lost its designer. A sender's token
///  gives up its turn to write; a write that has begun ends with the connection, or with its deadline.
/// </summary>
public sealed class RpcConnectionTests
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(10);

    private static RpcConnection Connection(GatedSocket socket, TimeSpan? deadline = null, RpcSession? session = null)
        => new(socket, session ?? new RpcSession(NullLogger.Instance), NullLogger.Instance) { WriteDeadline = deadline ?? TimeSpan.FromSeconds(30) };

    [Fact]
    public async Task ASenderCancelledInTheMiddleOfAWrite_DoesNotCancelTheWrite()
    {
        GatedSocket socket = new();
        RpcConnection connection = Connection(socket);
        using CancellationTokenSource sender = new();

        Task frame = connection.SendBinaryAsync(new byte[] { 1, 2, 3 }, sender.Token);
        await socket.Writing.Task.WaitAsync(s_wait);
        sender.Cancel();
        socket.Finish.SetResult();
        await frame.WaitAsync(s_wait);

        Assert.False(socket.WriteCancelled);
        Assert.False(socket.Aborted);
        Assert.Equal(1, socket.Written);

        // The connection is whole: the next message goes out.
        socket.Finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        socket.Finish.SetResult();
        await connection.SendTextAsync("{}", CancellationToken.None).WaitAsync(s_wait);
        Assert.Equal(2, socket.Written);
    }

    [Fact]
    public async Task ASenderCancelledBeforeItsTurn_WritesNothing()
    {
        GatedSocket socket = new();
        RpcConnection connection = Connection(socket);
        using CancellationTokenSource sender = new();

        // The first write holds the channel; the second waits for its turn and is cancelled there.
        Task first = connection.SendTextAsync("{}", CancellationToken.None);
        await socket.Writing.Task.WaitAsync(s_wait);
        Task second = connection.SendBinaryAsync(new byte[] { 1 }, sender.Token);
        sender.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(s_wait));
        socket.Finish.SetResult();
        await first.WaitAsync(s_wait);
        Assert.Equal(1, socket.Started);
        Assert.False(socket.Aborted);
    }

    /// <summary>The sender is cancelled by the very write it waits behind, as that write ends: its turn comes cancelled.</summary>
    [Fact]
    public async Task ASenderCancelledAsItsTurnComes_WritesNothing()
    {
        GatedSocket socket = new();
        RpcConnection connection = Connection(socket);
        using CancellationTokenSource sender = new();

        Task first = connection.SendTextAsync("{}", CancellationToken.None);
        await socket.Writing.Task.WaitAsync(s_wait);
        Task second = connection.SendBinaryAsync(new byte[] { 1 }, sender.Token);
        socket.Ending = sender.Cancel;
        socket.Finish.SetResult();
        await first.WaitAsync(s_wait);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(s_wait));
        Assert.Equal(1, socket.Started);
        Assert.False(socket.Aborted);

        // A sender that comes cancelled writes nothing either.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connection.SendTextAsync("{}", sender.Token).WaitAsync(s_wait));
        Assert.Equal(1, socket.Started);
    }

    [Fact]
    public async Task TheConnectionsEnd_CancelsAWriteInProgress()
    {
        GatedSocket socket = new();
        RpcConnection connection = Connection(socket);
        using CancellationTokenSource server = new();
        Task run = connection.RunAsync(server.Token);

        Task frame = connection.SendBinaryAsync(new byte[] { 1, 2, 3 }, CancellationToken.None);
        await socket.Writing.Task.WaitAsync(s_wait);
        server.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => frame.WaitAsync(s_wait));
        Assert.True(socket.WriteCancelled);
        await run.WaitAsync(s_wait);

        // And none begins after it.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connection.SendTextAsync("{}", CancellationToken.None).WaitAsync(s_wait));
        Assert.Equal(1, socket.Started);
    }

    /// <summary>A client that takes nothing: the write is given up at its deadline and the connection aborted, so that the senders behind it are not held for ever.</summary>
    [Fact]
    public async Task AWriteThatStalls_AbortsTheConnectionAtItsDeadline()
    {
        GatedSocket socket = new();
        RpcConnection connection = Connection(socket, TimeSpan.FromMilliseconds(200));

        Task stalled = connection.SendBinaryAsync(new byte[] { 1, 2, 3 }, CancellationToken.None);
        Task behind = connection.SendTextAsync("{}", CancellationToken.None);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stalled.WaitAsync(s_wait));
        Assert.True(socket.Aborted);

        // The channel is free again: the sender behind it is not held (its own write stalls the same way here).
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => behind.WaitAsync(s_wait));
        Assert.Equal(2, socket.Started);
    }

    /// <summary>
    ///  A page that said it is hidden (the IDE minimised, the workstation locked) may take nothing for as long
    ///  as it is: a browser throttles or suspends it. The write waits, far beyond the deadline, and goes out whole
    ///  when the page reads again.
    /// </summary>
    [Fact]
    public async Task AWriteAHiddenPageDoesNotTake_IsNotGivenUp()
    {
        GatedSocket socket = new();
        RpcSession session = new(NullLogger.Instance);
        RpcConnection connection = Connection(socket, TimeSpan.FromMilliseconds(300), session);
        session.Page.Set(hidden: true);

        Task stalled = connection.SendTextAsync("{}", CancellationToken.None);
        Task behind = connection.SendTextAsync("{}", CancellationToken.None);
        await socket.Writing.Task.WaitAsync(s_wait);
        // Five deadlines; the deadline leaves a busy runner room between the page shown again and its read below.
        await Task.Delay(TimeSpan.FromMilliseconds(1500));

        Assert.False(stalled.IsCompleted);
        Assert.False(socket.Aborted);
        Assert.False(socket.WriteCancelled);

        // The page is shown again and reads: what waited goes out, and what waited behind it.
        session.Page.Set(hidden: false);
        socket.Finish.SetResult();
        await stalled.WaitAsync(s_wait);
        await behind.WaitAsync(s_wait);
        Assert.Equal(2, socket.Written);
        Assert.False(socket.Aborted);
    }

    /// <summary>The deadline counts from the moment a hidden page is shown again: a page that is shown and still takes nothing is given up then.</summary>
    [Fact]
    public async Task AWriteAPageShownAgainDoesNotTake_IsGivenUpAfterTheDeadline()
    {
        GatedSocket socket = new();
        RpcSession session = new(NullLogger.Instance);
        RpcConnection connection = Connection(socket, TimeSpan.FromMilliseconds(300), session);
        session.Page.Set(hidden: true);

        Task stalled = connection.SendTextAsync("{}", CancellationToken.None);
        await socket.Writing.Task.WaitAsync(s_wait);
        await Task.Delay(TimeSpan.FromMilliseconds(700));
        Assert.False(socket.Aborted);

        // Shown in the middle of a period: that period does not count either, the next one does.
        long shown = System.Diagnostics.Stopwatch.GetTimestamp();
        session.Page.Set(hidden: false);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stalled.WaitAsync(s_wait));
        Assert.True(socket.Aborted);
        Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(shown) >= TimeSpan.FromMilliseconds(250), "given up before a whole deadline had passed since the page was shown");
    }

    /// <summary>
    ///  A client that is gone is found by the read loop, hidden or not: the connection ends, and the write that
    ///  waited for the hidden page with it. The deadline is not what finds a dead peer.
    /// </summary>
    [Fact]
    public async Task APeerThatIsGone_EndsTheWriteToAHiddenPage()
    {
        GatedSocket socket = new();
        RpcSession session = new(NullLogger.Instance);
        RpcConnection connection = Connection(socket, TimeSpan.FromMilliseconds(100), session);
        session.Page.Set(hidden: true);
        Task run = connection.RunAsync(CancellationToken.None);

        Task stalled = connection.SendBinaryAsync(new byte[] { 1, 2, 3 }, CancellationToken.None);
        await socket.Writing.Task.WaitAsync(s_wait);
        await Task.Delay(TimeSpan.FromMilliseconds(400));
        Assert.False(stalled.IsCompleted);

        // The peer's process ended: its socket is reset, and the read that waited fails.
        socket.Gone.SetResult();
        await run.WaitAsync(s_wait);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stalled.WaitAsync(s_wait));
        Assert.True(socket.WriteCancelled);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connection.SendTextAsync("{}", CancellationToken.None).WaitAsync(s_wait));
        Assert.Equal(1, socket.Started);
    }

    /// <summary>A socket whose writes wait until the test lets them end (or their token is cancelled), and whose reads wait for the connection's end.</summary>
    private sealed class GatedSocket : WebSocket
    {
        public TaskCompletionSource Writing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Finish { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Run as a write ends, while it still holds the channel.</summary>
        public Action? Ending { get; set; }

        /// <summary>Writes begun, and writes that ended whole.</summary>
        public int Started { get; private set; }

        public int Written { get; private set; }

        public bool WriteCancelled { get; private set; }

        public bool Aborted { get; private set; }

        public override WebSocketCloseStatus? CloseStatus => null;

        public override string? CloseStatusDescription => null;

        public override WebSocketState State => Aborted ? WebSocketState.Aborted : WebSocketState.Open;

        public override string? SubProtocol => null;

        public override void Abort() => Aborted = true;

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;

        public override void Dispose()
        {
        }

        /// <summary>Completed by a test: the peer is gone, and the read that waits fails as a reset connection's does.</summary>
        public TaskCompletionSource Gone { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            await Gone.Task.WaitAsync(cancellationToken);
            throw new WebSocketException(WebSocketError.ConnectionClosedPrematurely);
        }

        public override async Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
        {
            Started++;
            Writing.TrySetResult();
            try
            {
                await Finish.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                WriteCancelled = true;
                throw;
            }

            Written++;
            Ending?.Invoke();
        }
    }
}
