// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The request queue of a connection: what <see cref="RpcSession.PostAsync"/> does with the messages a
///  connection reads, without waiting for their handlers.
/// </summary>
public partial class RpcSessionTests
{
    /// <summary>The connection's end of a session: what the session sends, in order.</summary>
    private sealed class RecordingPeer : IRpcPeer
    {
        private readonly Channel<string> _sent = Channel.CreateUnbounded<string>();

        public Task SendTextAsync(string text, CancellationToken cancellationToken)
        {
            _sent.Writer.TryWrite(text);
            return Task.CompletedTask;
        }

        public Task SendBinaryAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken) => Task.CompletedTask;

        public async Task<JsonElement> NextAsync()
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            return JsonDocument.Parse(await _sent.Reader.ReadAsync(timeout.Token)).RootElement;
        }

        /// <summary>Whether nothing is sent for a while.</summary>
        public async Task<bool> IsSilentAsync()
        {
            await Task.Delay(200);
            return !_sent.Reader.TryPeek(out _);
        }
    }

    private static async Task<(RpcSession Session, RecordingPeer Peer)> PostedSession()
    {
        RpcSession session = NewSession();
        RecordingPeer peer = new();
        session.Peer = peer;
        await session.PostAsync(Initialize, CancellationToken.None);
        Assert.Equal("1", (await peer.NextAsync()).GetProperty("id").GetRawText());
        return (session, peer);
    }

    private static string Call(int id, string method) => $$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"{{{method}}}","params":{"documentId":1}}""";

    private static string Build(int id) => $$"""{"jsonrpc":"2.0","id":{{id}},"method":"project/build"}""";

    private static string Cancel(long id) => $$$"""{"jsonrpc":"2.0","method":"request/cancel","params":{"id":{{{id}}}}}""";

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task<string> NextIdAsync(RecordingPeer peer) => (await peer.NextAsync()).GetProperty("id").GetRawText();

    [Fact]
    public async Task PostedRequests_RunOneAtATime_AndAnswerInArrivalOrder()
    {
        (RpcSession session, RecordingPeer peer) = await PostedSession();
        TaskCompletionSource hold = NewSignal();
        List<string> ran = [];
        int running = 0, most = 0;
        async ValueTask<object?> Handler(string name, bool wait)
        {
            most = Math.Max(most, Interlocked.Increment(ref running));
            if (wait)
            {
                await hold.Task;
            }

            lock (ran)
            {
                ran.Add(name);
            }

            Interlocked.Decrement(ref running);
            return null;
        }

        session.Handle<object, object>(RpcMethods.Undo, (_, _) => Handler("undo", wait: true));
        session.Handle<object, object>(RpcMethods.Redo, (_, _) => Handler("redo", wait: false));

        // Posting returns at once, also while the first request is held.
        await session.PostAsync(Call(2, "undo"), CancellationToken.None);
        await session.PostAsync(Call(3, "redo"), CancellationToken.None);
        await session.PostAsync(Call(4, "redo"), CancellationToken.None);
        Assert.True(await peer.IsSilentAsync());
        hold.SetResult();

        Assert.Equal("2", await NextIdAsync(peer));
        Assert.Equal("3", await NextIdAsync(peer));
        Assert.Equal("4", await NextIdAsync(peer));
        Assert.Equal(["undo", "redo", "redo"], ran);
        Assert.Equal(1, most);
    }

    [Fact]
    public async Task AConcurrentMethod_AnswersWhileAQueuedRequestIsHeld_AndDoesNotHoldTheQueue()
    {
        (RpcSession session, RecordingPeer peer) = await PostedSession();
        Assert.True(RpcMethods.Find(RpcMethods.ProjectBuild)!.Concurrent);
        TaskCompletionSource holdUndo = NewSignal(), holdBuild = NewSignal();
        session.Handle<object, object>(RpcMethods.Undo, async (_, _) =>
        {
            await holdUndo.Task;
            return null;
        });
        session.Handle<object, object>(RpcMethods.Redo, (_, _) => default);
        session.Handle<object, ProjectBuildResult>(RpcMethods.ProjectBuild, async (_, _) =>
        {
            await holdBuild.Task;
            return new ProjectBuildResult(true, 1, 0, []);
        });

        // A build that runs does not hold the queue: redo answers during it.
        await session.PostAsync(Build(2), CancellationToken.None);
        await session.PostAsync(Call(3, "redo"), CancellationToken.None);
        Assert.Equal("3", await NextIdAsync(peer));

        // A queued request that is held does not hold a build: the build's response overtakes it.
        await session.PostAsync(Call(4, "undo"), CancellationToken.None);
        await session.PostAsync(Build(5), CancellationToken.None);
        holdBuild.SetResult();
        JsonElement[] builds = [await peer.NextAsync(), await peer.NextAsync()];
        Assert.Equal(["2", "5"], builds.Select(b => b.GetProperty("id").GetRawText()).Order());
        Assert.All(builds, b => Assert.True(b.GetProperty("result").GetProperty("succeeded").GetBoolean()));
        holdUndo.SetResult();
        Assert.Equal("4", await NextIdAsync(peer));
    }

    [Fact]
    public async Task ACancelledQueuedRequest_NeverRuns_AndAnswersRequestCancelled()
    {
        (RpcSession session, RecordingPeer peer) = await PostedSession();
        TaskCompletionSource hold = NewSignal();
        int redone = 0;
        session.Handle<object, object>(RpcMethods.Undo, async (_, _) =>
        {
            await hold.Task;
            return null;
        });
        session.Handle<object, object>(RpcMethods.Redo, (_, _) =>
        {
            redone++;
            return default;
        });

        await session.PostAsync(Call(2, "undo"), CancellationToken.None);
        await session.PostAsync(Call(3, "redo"), CancellationToken.None);
        await session.PostAsync(Call(4, "redo"), CancellationToken.None);
        await session.PostAsync(Cancel(3), CancellationToken.None);

        // Answered at once, before the request ahead of it ends.
        AssertError(await peer.NextAsync(), RpcErrorCodes.RequestCancelled, "3");
        hold.SetResult();
        Assert.Equal("2", await NextIdAsync(peer));
        Assert.Equal("4", await NextIdAsync(peer));
        Assert.Equal(1, redone);
        Assert.True(await peer.IsSilentAsync());
    }

    [Fact]
    public async Task ARunningRequest_IsCancelledThroughItsToken_AndOneThatCannotStopAnswersNormally()
    {
        (RpcSession session, RecordingPeer peer) = await PostedSession();
        TaskCompletionSource<CancellationToken> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Handle<object, object>(RpcMethods.Undo, async (_, token) =>
        {
            started.SetResult(token);
            await Task.Delay(Timeout.Infinite, token);
            return null;
        });
        TaskCompletionSource hold = NewSignal(), entered = NewSignal();
        session.Handle<object, object>(RpcMethods.Redo, async (_, _) =>
        {
            entered.SetResult();
            await hold.Task;
            return null;
        });

        await session.PostAsync(Call(2, "undo"), CancellationToken.None);
        CancellationToken token = await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(token.IsCancellationRequested);
        await session.PostAsync(Cancel(2), CancellationToken.None);
        AssertError(await peer.NextAsync(), RpcErrorCodes.RequestCancelled, "2");

        // A handler that does not look at its token runs to its end and answers normally.
        await session.PostAsync(Call(3, "redo"), CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await session.PostAsync(Cancel(3), CancellationToken.None);
        Assert.True(await peer.IsSilentAsync());
        hold.SetResult();
        JsonElement response = await peer.NextAsync();
        Assert.Equal("3", response.GetProperty("id").GetRawText());
        Assert.Equal(JsonValueKind.Null, response.GetProperty("result").ValueKind);
    }

    [Fact]
    public async Task ARunningConcurrentMethod_IsCancelledThroughItsToken()
    {
        (RpcSession session, RecordingPeer peer) = await PostedSession();
        TaskCompletionSource started = NewSignal();
        session.Handle<object, ProjectBuildResult>(RpcMethods.ProjectBuild, async (_, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return null;
        });

        await session.PostAsync(Build(2), CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await session.PostAsync(Cancel(2), CancellationToken.None);

        AssertError(await peer.NextAsync(), RpcErrorCodes.RequestCancelled, "2");
    }

    [Fact]
    public async Task CancelOfAnUnknownOrAnsweredId_IsIgnored()
    {
        (RpcSession session, RecordingPeer peer) = await PostedSession();
        session.Handle<object, object>(RpcMethods.Undo, (_, _) => default);

        await session.PostAsync(Cancel(99), CancellationToken.None);
        await session.PostAsync(Cancel(1), CancellationToken.None);
        await session.PostAsync("""{"jsonrpc":"2.0","method":"request/cancel","params":{"id":"x"}}""", CancellationToken.None);
        await session.PostAsync("""{"jsonrpc":"2.0","method":"request/cancel"}""", CancellationToken.None);
        Assert.True(await peer.IsSilentAsync());

        // The session still works, and an id cancelled before it was used is a request like any other.
        await session.PostAsync(Call(99, "undo"), CancellationToken.None);
        Assert.Equal(JsonValueKind.Null, (await peer.NextAsync()).GetProperty("result").ValueKind);
    }

    [Fact]
    public async Task ANotification_IsHandledWhileARequestRuns()
    {
        (RpcSession session, RecordingPeer peer) = await PostedSession();
        TaskCompletionSource hold = NewSignal();
        List<uint> acks = [];
        session.OnNotification<FrameAckParams>(RpcMethods.FrameAck, p => acks.Add(p!.Seq));
        session.Handle<object, object>(RpcMethods.Undo, async (_, _) =>
        {
            await hold.Task;
            return null;
        });

        await session.PostAsync(Call(2, "undo"), CancellationToken.None);
        await session.PostAsync("""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":1,"seq":7}}""", CancellationToken.None);
        await session.PostAsync("""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":1,"seq":8}}""", CancellationToken.None);

        // Handled by the time PostAsync returned, in order, with the request still running.
        Assert.Equal([7u, 8u], acks);
        Assert.True(await peer.IsSilentAsync());
        hold.SetResult();
        Assert.Equal("2", await NextIdAsync(peer));
    }

    [Fact]
    public async Task UnreadableMessages_AreAnsweredAtOnce_WhileARequestRuns()
    {
        (RpcSession session, RecordingPeer peer) = await PostedSession();
        TaskCompletionSource hold = NewSignal();
        session.Handle<object, object>(RpcMethods.Undo, async (_, _) =>
        {
            await hold.Task;
            return null;
        });

        await session.PostAsync(Call(2, "undo"), CancellationToken.None);
        await session.PostAsync("{not json", CancellationToken.None);
        AssertError(await peer.NextAsync(), RpcErrorCodes.ParseError, "null");
        hold.SetResult();
        Assert.Equal("2", await NextIdAsync(peer));
    }

    [Fact]
    public async Task WhenTheConnectionEnds_QueuedRequestsAreDropped_RunningOnesCancelled_AndNothingIsAnswered()
    {
        (RpcSession session, RecordingPeer peer) = await PostedSession();
        int redone = 0;
        TaskCompletionSource started = NewSignal();
        session.Handle<object, object>(RpcMethods.Undo, async (_, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return null;
        });
        session.Handle<object, object>(RpcMethods.Redo, (_, _) =>
        {
            redone++;
            return default;
        });
        session.Handle<object, ProjectBuildResult>(RpcMethods.ProjectBuild, async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return null;
        });

        await session.PostAsync(Call(2, "undo"), CancellationToken.None);
        await session.PostAsync(Call(3, "redo"), CancellationToken.None);
        await session.PostAsync(Build(4), CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await session.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(0, redone);
        Assert.True(await peer.IsSilentAsync());
        await session.PostAsync(Call(5, "redo"), CancellationToken.None);
        Assert.Equal(0, redone);
    }

    [Fact]
    public async Task AfterShutdownIsAnswered_TheConnectionIsTold_AndNothingElseRuns()
    {
        (RpcSession session, RecordingPeer peer) = await PostedSession();
        int undone = 0, told = 0;
        TaskCompletionSource answered = NewSignal();
        session.Handle<object, object>(RpcMethods.Undo, (_, _) =>
        {
            undone++;
            return default;
        });
        session.ShutdownAnswered += () =>
        {
            told++;
            answered.SetResult();
        };

        await session.PostAsync("""{"jsonrpc":"2.0","id":2,"method":"session/shutdown"}""", CancellationToken.None);
        await session.PostAsync(Call(3, "undo"), CancellationToken.None);

        Assert.Equal("2", await NextIdAsync(peer));
        await answered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await session.PostAsync(Call(4, "undo"), CancellationToken.None);
        Assert.True(await peer.IsSilentAsync());
        Assert.Equal(0, undone);
        Assert.Equal(1, told);
    }

    [Fact]
    public async Task AFullQueue_RefusesOneMoreRequest_AndStillTakesCancelAndNotifications()
    {
        (RpcSession session, RecordingPeer peer) = await PostedSession();
        TaskCompletionSource hold = NewSignal(), started = NewSignal();
        int ran = 0;
        List<uint> acks = [];
        session.OnNotification<FrameAckParams>(RpcMethods.FrameAck, p => acks.Add(p!.Seq));
        session.Handle<object, object>(RpcMethods.Undo, async (_, _) =>
        {
            Interlocked.Increment(ref ran);
            started.TrySetResult();
            await hold.Task;
            return null;
        });

        // One runs, and as many as the queue takes wait behind it: posting never waits.
        await session.PostAsync(Call(2, "undo"), CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        for (int i = 0; i < RpcSession.MaxQueuedRequests; i++)
        {
            Assert.True(session.PostAsync(Call(3 + i, "undo"), CancellationToken.None).IsCompleted);
        }

        // One more is refused at once and never runs; the connection is not held.
        int over = 3 + RpcSession.MaxQueuedRequests;
        await session.PostAsync(Call(over, "undo"), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        JsonElement refused = await peer.NextAsync();
        AssertError(refused, RpcErrorCodes.InvalidRequest, over.ToString(CultureInfo.InvariantCulture));
        Assert.Contains("busy", refused.GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);

        // A notification and a cancel still get through the full queue; the cancel makes room.
        await session.PostAsync("""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":1,"seq":9}}""", CancellationToken.None);
        Assert.Equal([9u], acks);
        await session.PostAsync(Cancel(3), CancellationToken.None);
        AssertError(await peer.NextAsync(), RpcErrorCodes.RequestCancelled, "3");

        hold.SetResult();
        Assert.Equal("2", await NextIdAsync(peer));
        for (int i = 1; i < RpcSession.MaxQueuedRequests; i++)
        {
            Assert.Equal((3 + i).ToString(CultureInfo.InvariantCulture), await NextIdAsync(peer));
        }

        Assert.True(await peer.IsSilentAsync());
        Assert.Equal(RpcSession.MaxQueuedRequests, Volatile.Read(ref ran));
    }

    [Fact]
    public async Task ANotificationKeptUntilInitialized_IsHandledOnce_WithItsLastValue_WhenTheSessionInitializes()
    {
        RpcSession session = NewSession();
        RecordingPeer peer = new();
        session.Peer = peer;
        List<string> order = [];
        session.OnNotification<ProjectBuildStateParams>(RpcMethods.ProjectBuildState, p => order.Add($"building:{p!.Building}"), keepUntilInitialized: true);
        session.OnNotification<FrameAckParams>(RpcMethods.FrameAck, p => order.Add("ack"));
        session.Initialized += _ => order.Add("initialized");
        static string State(bool building) => "{\"jsonrpc\":\"2.0\",\"method\":\"project/buildState\",\"params\":{\"building\":" + (building ? "true" : "false") + "}}";

        // Before session/initialize: kept (the last one); another notification is ignored, as ever.
        await session.PostAsync(State(false), CancellationToken.None);
        await session.PostAsync(State(true), CancellationToken.None);
        await session.PostAsync("""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":1,"seq":1}}""", CancellationToken.None);
        Assert.Empty(order);

        await session.PostAsync(Initialize, CancellationToken.None);
        Assert.Equal("1", await NextIdAsync(peer));
        Assert.Equal(["initialized", "building:True"], order);

        // After it: handled as it arrives.
        await session.PostAsync(State(false), CancellationToken.None);
        Assert.Equal(["initialized", "building:True", "building:False"], order);
    }

    [Fact]
    public async Task TheConnectionsEnd_WaitsForARequestAnotherSessionRoutedHere()
    {
        (RpcSession owner, _) = await PostedSession();
        (RpcSession view, RecordingPeer viewPeer) = await PostedSession();
        TaskCompletionSource hold = NewSignal(), started = NewSignal();
        owner.Handle<object, object>(RpcMethods.Undo, async (_, _) =>
        {
            started.SetResult();
            await hold.Task;
            return null;
        });
        view.Route = (_, _) => owner;

        // The view's request runs in the view's queue, on the owner (under the owner's gate).
        await view.PostAsync(Call(2, "undo"), CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Task stopped = owner.StopAsync();
        await Task.Delay(300);
        Assert.False(stopped.IsCompleted, "The owner's connection ended while a request routed to it still ran.");

        hold.SetResult();
        await stopped.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("2", await NextIdAsync(viewPeer));
    }

}
