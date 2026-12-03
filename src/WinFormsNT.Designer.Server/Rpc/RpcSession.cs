// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WinFormsNT.Designer.Protocol;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Server.Rpc;

/// <summary>An error a handler reports to the client as a JSON-RPC error response.</summary>
public sealed class RpcException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;

    /// <summary>
    ///  What went wrong, by file and line (a form that could not be loaded): sent as the error's <c>data</c>, in the
    ///  shape of <see cref="DiagnosticsUpdateParams"/> (document 0), for the client's error page.
    /// </summary>
    public IReadOnlyList<Diagnostic>? Diagnostics { get; init; }
}

/// <summary>
///  The JSON-RPC side of one WebSocket connection, independent of the socket (tested directly). The connection posts
///  each message (<see cref="PostAsync"/>) and never waits for a handler: notifications are handled at once, in order;
///  requests go to a queue run one at a time in arrival order (the order the client relies on: edits of a document stay
///  ordered), except the protocol's concurrent methods (<see cref="RpcMethodInfo.Concurrent"/>: <c>project/build</c>),
///  which run at once, outside the queue and outside the dispatch gate, so their response may overtake a queued one.
///  <c>request/cancel</c> drops a queued request and cancels a running one's token. Methods of the protocol that
///  this server does not handle yet answer <see cref="RpcErrorCodes.NotImplemented"/>; names outside the protocol answer
///  <see cref="RpcErrorCodes.MethodNotFound"/>.
/// </summary>
public sealed class RpcSession
{
    private readonly ILogger _logger;
    private readonly Dictionary<string, Func<object?, CancellationToken, ValueTask<object?>>> _handlers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Action<object?>> _notificationHandlers = new(StringComparer.Ordinal);
    private readonly List<IDisposable> _resources = [];

    /// <summary>One request at a time, whichever session sent it (a view attached to one of this session's documents).</summary>
    private readonly SemaphoreSlim _dispatchGate = new(1, 1);

    /// <summary>
    ///  Most requests waiting in the queue. One more is refused with <see cref="RpcErrorCodes.InvalidRequest"/> and
    ///  never runs: the connection goes on reading, so <c>request/cancel</c>, <c>frame/ack</c> and
    ///  <c>session/shutdown</c>'s answer still get through a queue that is full.
    /// </summary>
    public const int MaxQueuedRequests = 256;

    private readonly object _queueLock = new();
    private readonly Queue<PendingRequest> _queue = new();
    private readonly Dictionary<long, PendingRequest> _pending = [];
    private readonly HashSet<Task> _concurrent = [];
    private readonly CancellationTokenSource _ended = new();
    private Task _pump = Task.CompletedTask;
    private bool _pumping;

    /// <summary>Notifications kept until the session is initialized (the last of each method), then handled.</summary>
    private readonly HashSet<string> _keptMethods = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object?> _kept = new(StringComparer.Ordinal);

    private enum RequestState
    {
        Queued,
        Running,
        Dropped,
    }

    /// <summary>A request posted by the connection: queued or running, with the token <c>request/cancel</c> cancels.</summary>
    private sealed class PendingRequest(JsonElement id, string method, JsonElement? parameters, CancellationTokenSource cancel)
    {
        public JsonElement Id { get; } = id;

        public string Method { get; } = method;

        public JsonElement? Parameters { get; } = parameters;

        public CancellationTokenSource Cancel { get; } = cancel;

        public RequestState State { get; set; }

        /// <summary>The client cancelled it (else a cancelled token means the connection ended: no answer is due).</summary>
        public bool CancelRequested { get; set; }
    }

    public RpcSession(ILogger logger)
    {
        _logger = logger;
        Handle<InitializeParams, InitializeResult>(RpcMethods.SessionInitialize, Initialize);
        Handle<object, object>(RpcMethods.SessionShutdown, (_, _) =>
        {
            ShutdownRequested = true;
            return ValueTask.FromResult<object?>(null);
        });
    }

    /// <summary>The server version reported in <c>session/initialize</c>.</summary>
    public static string ServerVersion { get; } = typeof(RpcSession).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public bool IsInitialized => Client is not null;

    /// <summary>The client's <c>session/initialize</c> parameters, once initialized.</summary>
    public InitializeParams? Client { get; private set; }

    /// <summary>The client changed its theme (<c>session/setTheme</c>).</summary>
    public void SetTheme(ThemeKind theme) => Client = Client! with { Theme = theme };

    public string SessionId { get; } = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

    /// <summary><c>session/shutdown</c> was answered: the connection closes after sending the response.</summary>
    public bool ShutdownRequested { get; private set; }

    /// <summary>Raised once the response of <c>session/shutdown</c> was sent to a posted request: the connection closes.</summary>
    public event Action? ShutdownAnswered;

    /// <summary>The connection, for server notifications and frames (set by <see cref="RpcConnection"/>).</summary>
    public IRpcPeer? Peer { get; set; }

    /// <summary>Whether the session's page is shown: frames are not streamed to a hidden one.</summary>
    public PageVisibility Page { get; } = new();

    /// <summary>
    ///  For a view attached to another session's document (<c>document/attach</c>): the session that owns the document a
    ///  request names, which handles it; null to handle it here.
    /// </summary>
    public Func<string, JsonElement?, RpcSession?>? Route { get; set; }

    /// <summary>The other sessions attached to a document of this session: its notifications go to them too.</summary>
    public Func<int, IReadOnlyList<RpcSession>>? Views { get; set; }

    private static readonly AsyncLocal<RpcSession?> s_routedFrom = new();

    /// <summary>
    ///  The session a request routed to its document's owner came from (an attached view), while the owner handles it;
    ///  null for the owner's own requests. An editor opened from a view streams its frames to the view.
    /// </summary>
    public static RpcSession? RoutedFrom => s_routedFrom.Value;

    /// <summary>Raised once <c>session/initialize</c> succeeded (on the thread that runs the request, before its response is sent).</summary>
    public event Action<RpcSession>? Initialized;

    /// <summary>Disposed when the connection ends (documents, streamers).</summary>
    public void OwnResource(IDisposable resource)
    {
        lock (_resources)
        {
            _resources.Add(resource);
        }
    }

    /// <summary>The connection ended: releases what the session owns, newest first.</summary>
    public void Close()
    {
        IDisposable[] resources;
        lock (_resources)
        {
            resources = [.. _resources];
            _resources.Clear();
        }

        for (int i = resources.Length - 1; i >= 0; i--)
        {
            try
            {
                resources[i].Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Releasing a session resource failed.");
            }
        }
    }

    /// <summary>Sends a server notification of the protocol to the client (no-op before initialization).</summary>
    public Task NotifyAsync<TParams>(string method, TParams parameters, CancellationToken cancellationToken)
    {
        RpcMethodInfo info = RpcMethods.Find(method) ?? throw new ArgumentException($"{method} is not a protocol method.", nameof(method));
        if (info.Kind != RpcMethodKind.ServerNotification || info.ParamsType != typeof(TParams))
        {
            throw new ArgumentException($"{method} is not a server notification taking {typeof(TParams).Name}.", nameof(method));
        }

        if (!IsInitialized || Peer is not { } peer)
        {
            return Task.CompletedTask;
        }

        JsonElement element = ProtocolJson.ToElement(parameters);
        string text = ProtocolJson.Serialize(new RpcMessage { Method = method, Params = element });
        IReadOnlyList<RpcSession> views = Views is { } find && element.ValueKind == JsonValueKind.Object && element.TryGetProperty("documentId", out JsonElement id) && id.TryGetInt32(out int documentId)
            ? find(documentId)
            : [];
        if (views.Count == 0)
        {
            return peer.SendTextAsync(text, cancellationToken);
        }

        return Task.WhenAll([peer.SendTextAsync(text, cancellationToken), .. views.Where(v => v != this && v.IsInitialized && v.Peer is not null).Select(v => v.Peer!.SendTextAsync(text, cancellationToken))]);
    }

    /// <summary>
    ///  Registers a handler for a client notification of the protocol. Notifications are handled when they arrive, in
    ///  their order, and not in the request queue: one sent after a request may be handled before that request ran.
    ///  Before the session is initialized they are ignored, unless <paramref name="keepUntilInitialized"/>: then the
    ///  last one is handled once <c>session/initialize</c> succeeded (a state the host says once, as its page starts).
    /// </summary>
    public void OnNotification<TParams>(string method, Action<TParams?> handler, bool keepUntilInitialized = false)
    {
        RpcMethodInfo info = RpcMethods.Find(method) ?? throw new ArgumentException($"{method} is not a protocol method.", nameof(method));
        if (info.Kind != RpcMethodKind.ClientNotification)
        {
            throw new ArgumentException($"{method} is not a client notification.", nameof(method));
        }

        _notificationHandlers[method] = p => handler((TParams?)p);
        if (keepUntilInitialized)
        {
            _keptMethods.Add(method);
        }
    }

    /// <summary>Registers a handler for a request of the protocol (<see cref="RpcMethods.All"/>).</summary>
    public void Handle<TParams, TResult>(string method, Func<TParams?, CancellationToken, ValueTask<TResult?>> handler)
    {
        RpcMethodInfo info = RpcMethods.Find(method) ?? throw new ArgumentException($"{method} is not a protocol method.", nameof(method));
        if (info.Kind != RpcMethodKind.ClientRequest)
        {
            throw new ArgumentException($"{method} is not a client request.", nameof(method));
        }

        _handlers[method] = async (p, ct) => await handler((TParams?)p, ct).ConfigureAwait(false);
    }

    /// <summary>A parsed message: an answer due at once (an unreadable envelope), a notification (no id), or a request.</summary>
    private readonly record struct Incoming(string? Response, string? Method, JsonElement? Id, JsonElement? Parameters);

    private Incoming Parse(string text)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            return new(Error(null, RpcErrorCodes.ParseError, "The message is not valid JSON."), null, null, null);
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                return new(Error(null, RpcErrorCodes.InvalidRequest, "Batch requests are not supported."), null, null, null);
            }

            if (root.ValueKind != JsonValueKind.Object)
            {
                return new(Error(null, RpcErrorCodes.InvalidRequest, "A JSON-RPC message is an object."), null, null, null);
            }

            JsonElement? id = root.TryGetProperty("id", out JsonElement idElement) ? idElement.Clone() : null;
            if (id is { ValueKind: not (JsonValueKind.Number or JsonValueKind.String) })
            {
                return new(Error(null, RpcErrorCodes.InvalidRequest, "The id must be a number or a string."), null, null, null);
            }

            if (!root.TryGetProperty("jsonrpc", out JsonElement version) || version.ValueKind != JsonValueKind.String || version.GetString() != RpcMessage.Version)
            {
                return new(Error(id, RpcErrorCodes.InvalidRequest, "The jsonrpc member must be \"2.0\"."), null, null, null);
            }

            if (!root.TryGetProperty("method", out JsonElement methodElement))
            {
                // A response: the server sends no requests, so there is nothing to match it with.
                _logger.LogDebug("Ignored a response from the client.");
                return default;
            }

            if (methodElement.ValueKind != JsonValueKind.String)
            {
                return new(Error(id, RpcErrorCodes.InvalidRequest, "The method must be a string."), null, null, null);
            }

            JsonElement? parameters = root.TryGetProperty("params", out JsonElement p) && p.ValueKind != JsonValueKind.Null ? p.Clone() : null;
            return new(null, methodElement.GetString()!, id, parameters);
        }
    }

    /// <summary>
    ///  Handles one text message to its end; returns the JSON response, or null when none is due. For callers that are
    ///  not a connection (the MCP endpoint, tests): the request runs now, not in the queue of <see cref="PostAsync"/>.
    /// </summary>
    public async ValueTask<string?> HandleAsync(string text, CancellationToken cancellationToken)
    {
        Incoming message = Parse(text);
        if (message.Response is not null || message.Method is null)
        {
            return message.Response;
        }

        if (message.Id is not { } id)
        {
            HandleNotification(message.Method, message.Parameters);
            return null;
        }

        return await RunAsync(message.Method, id, message.Parameters, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs a request and returns its response; throws <see cref="OperationCanceledException"/> when its token was cancelled and the handler stopped.</summary>
    private async ValueTask<string> RunAsync(string method, JsonElement id, JsonElement? parameters, CancellationToken cancellationToken)
    {
        try
        {
            object? result = await DispatchAsync(method, parameters, cancellationToken).ConfigureAwait(false);
            RpcMethodInfo info = RpcMethods.Find(method)!;
            JsonElement resultElement = info.ResultType is null
                ? JsonDocument.Parse("null").RootElement
                : JsonSerializer.SerializeToElement(result, info.ResultType, ProtocolJsonContext.Default);
            return ProtocolJson.Serialize(new RpcMessage { Id = id, Result = resultElement });
        }
        catch (RpcException ex)
        {
            return Error(id, ex.Code, ex.Message, ex.Diagnostics is { } diagnostics ? ProtocolJson.ToElement(new DiagnosticsUpdateParams(0, diagnostics)) : null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The handler of {Method} failed.", method);
            return Error(id, RpcErrorCodes.InternalError, $"The server failed to handle {method}: {ex.GetType().Name}.");
        }
    }

    /// <summary>
    ///  Takes one text message from the connection without waiting for its handler. A notification is handled
    ///  here, in order; a request is queued (or started, when its method is concurrent) and its response goes to
    ///  <see cref="Peer"/> when it is done. The task returned ends when an answer due at once was sent (an unreadable
    ///  message, a request refused because <see cref="MaxQueuedRequests"/> wait); it never waits for a handler.
    /// </summary>
    public Task PostAsync(string text, CancellationToken connection)
    {
        if (ShutdownRequested || _ended.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        Incoming message = Parse(text);
        if (message.Response is not null)
        {
            return SendAsync(message.Response);
        }

        if (message.Method is null)
        {
            return Task.CompletedTask;
        }

        if (message.Id is not { } id)
        {
            HandleNotification(message.Method, message.Parameters);
            return Task.CompletedTask;
        }

        PendingRequest request = new(id, message.Method, message.Parameters, CancellationTokenSource.CreateLinkedTokenSource(connection, _ended.Token));
        lock (_queueLock)
        {
            if (id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out long number))
            {
                _pending[number] = request;
            }

            if (RpcMethods.Find(message.Method) is { Kind: RpcMethodKind.ClientRequest, Concurrent: true })
            {
                request.State = RequestState.Running;
                Task running = Task.Run(() => ExecuteAsync(request));
                _concurrent.Add(running);
                _ = running.ContinueWith(
                    t =>
                    {
                        lock (_queueLock)
                        {
                            _concurrent.Remove(t);
                        }
                    },
                    TaskScheduler.Default);
                return Task.CompletedTask;
            }

            if (_queue.Count < MaxQueuedRequests)
            {
                _queue.Enqueue(request);
                if (!_pumping)
                {
                    _pumping = true;
                    _pump = Task.Run(PumpAsync);
                }

                return Task.CompletedTask;
            }

            Forget(request);
        }

        _logger.LogWarning("Refused {Method}: {Count} requests of the connection wait already.", request.Method, MaxQueuedRequests);
        return SendAsync(Error(id, RpcErrorCodes.InvalidRequest, $"The server is busy: {MaxQueuedRequests} requests of this connection wait already. {request.Method} was not run."));
    }

    /// <summary>Runs the queued requests one at a time, in arrival order.</summary>
    private async Task PumpAsync()
    {
        while (true)
        {
            PendingRequest? request;
            lock (_queueLock)
            {
                if (ShutdownRequested || _ended.IsCancellationRequested)
                {
                    // Nothing runs after session/shutdown or once the connection ended.
                    foreach (PendingRequest dropped in _queue)
                    {
                        if (dropped.State != RequestState.Dropped)
                        {
                            Forget(dropped);
                        }
                    }

                    _queue.Clear();
                }

                if (!_queue.TryDequeue(out request))
                {
                    _pumping = false;
                    return;
                }

                if (request.State == RequestState.Dropped)
                {
                    continue;
                }

                request.State = RequestState.Running;
            }

            await ExecuteAsync(request).ConfigureAwait(false);
        }
    }

    private async Task ExecuteAsync(PendingRequest request)
    {
        string? response;
        try
        {
            response = await RunAsync(request.Method, request.Id, request.Parameters, request.Cancel.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Cancelled by the client: it gets its answer. Else the connection ended: there is nobody to answer.
            response = request.CancelRequested ? Cancelled(request) : null;
        }
        finally
        {
            lock (_queueLock)
            {
                Forget(request);
            }
        }

        if (response is not null)
        {
            await SendAsync(response).ConfigureAwait(false);
            if (ShutdownRequested && request.Method == RpcMethods.SessionShutdown)
            {
                ShutdownAnswered?.Invoke();
            }
        }
    }

    /// <summary>Under the queue's lock: the request is over.</summary>
    private void Forget(PendingRequest request)
    {
        if (request.Id.ValueKind == JsonValueKind.Number && request.Id.TryGetInt64(out long number) && _pending.TryGetValue(number, out PendingRequest? known) && known == request)
        {
            _pending.Remove(number);
        }

        request.Cancel.Dispose();
    }

    private static string Cancelled(PendingRequest request) => Error(request.Id, RpcErrorCodes.RequestCancelled, $"{request.Method} was cancelled.");

    /// <summary>
    ///  <c>request/cancel</c>: a request still in the queue is dropped and never runs; a running one has its token
    ///  cancelled. Either answers <see cref="RpcErrorCodes.RequestCancelled"/>, but a running handler that cannot stop
    ///  (one already on the designer's UI thread runs to its end) answers normally. An id that is not pending (unknown,
    ///  or already answered) is ignored.
    /// </summary>
    private void CancelRequest(long id)
    {
        PendingRequest? request;
        bool queued;
        lock (_queueLock)
        {
            if (!_pending.TryGetValue(id, out request))
            {
                _logger.LogDebug("Ignored request/cancel for {Id}: no such request is pending.", id);
                return;
            }

            request.CancelRequested = true;
            queued = request.State == RequestState.Queued;
            if (queued)
            {
                request.State = RequestState.Dropped;
                Forget(request);
            }
        }

        if (queued)
        {
            _ = SendAsync(Cancelled(request));
            return;
        }

        try
        {
            // Not on this thread: what the handler does when its token is cancelled (ending a build's processes) would
            // hold the connection's read loop.
            _ = request.Cancel.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            // It ended meanwhile.
        }
    }

    private async Task SendAsync(string response)
    {
        if (Peer is not { } peer)
        {
            return;
        }

        try
        {
            await peer.SendTextAsync(response, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogDebug("A response could not be sent ({Error}): the connection ended.", ex.GetType().Name);
        }
    }

    /// <summary>
    ///  The connection ended: the queued requests are dropped, the running ones have their tokens cancelled, and the task
    ///  ends when none runs any more, this connection's or one an attached view routed to this session (before
    ///  <see cref="Close"/> releases what they use).
    /// </summary>
    public async Task StopAsync()
    {
        Task[] running;
        lock (_queueLock)
        {
            running = [_pump, .. _concurrent];
        }

        await _ended.CancelAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(running).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogError(ex, "A request failed while the connection ended.");
        }

        // A request an attached view routed here runs in that view's queue, under this session's gate: it is over too
        // once the gate was had. (One that arrives later finds the documents closed and says so.)
        await _dispatchGate.WaitAsync().ConfigureAwait(false);
        _dispatchGate.Release();
    }

    private async ValueTask<object?> DispatchAsync(string method, JsonElement? parameters, CancellationToken cancellationToken)
    {
        RpcMethodInfo? info = RpcMethods.Find(method);
        if (info is null || info.Kind != RpcMethodKind.ClientRequest)
        {
            throw new RpcException(RpcErrorCodes.MethodNotFound, $"Unknown method {method}.");
        }

        if (!IsInitialized && method != RpcMethods.SessionInitialize)
        {
            throw new RpcException(RpcErrorCodes.NotInitialized, $"{method} was sent before session/initialize.");
        }

        if (Route?.Invoke(method, parameters) is { } owner && owner != this)
        {
            s_routedFrom.Value = this;
            try
            {
                return await owner.DispatchAsync(method, parameters, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                s_routedFrom.Value = null;
            }
        }

        if (!_handlers.TryGetValue(method, out Func<object?, CancellationToken, ValueTask<object?>>? handler))
        {
            // TODO(phase-3+): every protocol method gets a handler in the phase that implements it.
            throw new RpcException(RpcErrorCodes.NotImplemented, $"{method} is not implemented by this server yet.");
        }

        object? arguments = null;
        if (info.ParamsType is null)
        {
            if (parameters is { } extra && !(extra.ValueKind == JsonValueKind.Object && !extra.EnumerateObject().Any()))
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{method} takes no parameters.");
            }
        }
        else
        {
            if (parameters is null)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{method} needs parameters.");
            }

            try
            {
                arguments = ProtocolJson.Deserialize(parameters.Value, info.ParamsType);
            }
            catch (JsonException ex)
            {
                // The exception names the JSON path, not the values.
                throw new RpcException(RpcErrorCodes.InvalidParams, $"Invalid parameters for {method}: {ex.Message}");
            }
        }

        if (info.Concurrent)
        {
            // Outside the gate (project/build): the session's other requests are answered meanwhile. What a concurrent
            // method touches has its own lock (ProjectHost keeps builds and loads one at a time).
            return await handler(arguments, cancellationToken).ConfigureAwait(false);
        }

        await _dispatchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await handler(arguments, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _dispatchGate.Release();
        }
    }

    private void HandleNotification(string method, JsonElement? parameters)
    {
        RpcMethodInfo? info = RpcMethods.Find(method);
        if (info is null || info.Kind != RpcMethodKind.ClientNotification)
        {
            _logger.LogDebug("Ignored the notification {Method}: not a client notification of the protocol.", method);
            return;
        }

        if (method == RpcMethods.RequestCancel)
        {
            // Also before the session is initialized: session/initialize itself may wait in the queue.
            try
            {
                if (parameters is { } p && ProtocolJson.Deserialize(p, typeof(RequestCancelParams)) is RequestCancelParams cancel)
                {
                    CancelRequest(cancel.Id);
                }
            }
            catch (JsonException ex)
            {
                _logger.LogWarning("Ignored the notification {Method}: invalid parameters ({Error}).", method, ex.Message);
            }

            return;
        }

        if (!_notificationHandlers.TryGetValue(method, out Action<object?>? handler) || (!IsInitialized && !_keptMethods.Contains(method)))
        {
            _logger.LogDebug("Ignored the notification {Method}: no handler, or the session is not initialized.", method);
            return;
        }

        object? arguments;
        try
        {
            arguments = info.ParamsType is null || parameters is null ? null : ProtocolJson.Deserialize(parameters.Value, info.ParamsType);
        }
        catch (JsonException ex)
        {
            // Notifications have no response to carry the error.
            _logger.LogWarning("Ignored the notification {Method}: invalid parameters ({Error}).", method, ex.Message);
            return;
        }

        if (info.ParamsType is not null && arguments is null)
        {
            _logger.LogWarning("Ignored the notification {Method}: missing parameters.", method);
            return;
        }

        lock (_kept)
        {
            if (!IsInitialized)
            {
                // Handled once session/initialize succeeded (the last one of the method).
                _kept[method] = arguments;
                return;
            }
        }

        RunNotification(method, handler, arguments);
    }

    private void RunNotification(string method, Action<object?> handler, object? arguments)
    {
        try
        {
            handler(arguments);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The handler of the notification {Method} failed.", method);
        }
    }

    private ValueTask<InitializeResult?> Initialize(InitializeParams? parameters, CancellationToken cancellationToken)
    {
        if (IsInitialized)
        {
            throw new RpcException(RpcErrorCodes.AlreadyInitialized, "The session is already initialized.");
        }

        if (parameters!.ProtocolVersion != ProtocolInfo.Version)
        {
            throw new RpcException(
                RpcErrorCodes.ProtocolVersionMismatch,
                $"The client speaks protocol version {parameters.ProtocolVersion} and this server speaks version {ProtocolInfo.Version}. Install the same release of the designer extension and the designer server.");
        }

        KeyValuePair<string, object?>[] kept;
        lock (_kept)
        {
            Client = parameters;
            kept = [.. _kept];
            _kept.Clear();
        }

        Initialized?.Invoke(this);
        foreach ((string method, object? arguments) in kept)
        {
            RunNotification(method, _notificationHandlers[method], arguments);
        }

        _logger.LogInformation("Session {SessionId} initialized (host {Host}, theme {Theme}, dpr {Dpr}).", SessionId, parameters.Host, parameters.Theme, parameters.Dpr);
        return ValueTask.FromResult<InitializeResult?>(new InitializeResult(ProtocolInfo.Version, ServerVersion, SessionId, Documents.SurfaceTheme.BackgroundHex(parameters.Theme)));
    }

    private static string Error(JsonElement? id, int code, string message, JsonElement? data = null)
    {
        // JSON-RPC: errors about requests whose id could not be read carry "id": null.
        string json = ProtocolJson.Serialize(new RpcMessage { Id = id, Error = new RpcError(code, message) { Data = data } });
        return id is null ? json.Replace("{\"jsonrpc\":\"2.0\",", "{\"jsonrpc\":\"2.0\",\"id\":null,", StringComparison.Ordinal) : json;
    }
}
