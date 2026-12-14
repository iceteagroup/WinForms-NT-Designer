// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Extensions.Logging;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Protocol;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Mcp;

/// <summary>
///  The designer as the MCP tools see it: one in-process session, attached to the documents
///  the tools name as a tool window is, whose requests go through <see cref="RpcSession.HandleAsync"/> to the session
///  that owns the document. Edits are therefore the ones the surface and the grid make: validated, serialized by the
///  designer, one undo step each, shown in every view. One request at a time.
/// </summary>
public sealed class McpDesigner : IDisposable
{
    private readonly DocumentRegistry _registry;
    private readonly UiThread _ui;
    private readonly ILogger _logger;
    private readonly RpcSession _session;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _nextId;
    private bool _initialized;

    public McpDesigner(DocumentRegistry registry, UiThread ui, ServerOptions options, ILogger logger, ProjectHost? project)
    {
        _registry = registry;
        _ui = ui;
        _logger = logger;
        _session = new RpcSession(logger) { Peer = new NullPeer() };
        _ = new DocumentHost(_session, ui, registry, options, logger, project);
    }

    /// <summary>The documents a designer has open (designer files; editors and samples are not designed forms).</summary>
    public IReadOnlyList<DesignDocument> Documents => [.. _registry.All().Where(d => d.File is not null && _registry.Owner(d.Id) is not null).OrderBy(d => d.Id)];

    /// <summary>
    ///  The designer the user works in: of the open designed documents, the one whose view last had focus or
    ///  was last the IDE's active editor (a document just opened counts); null when none is open.
    /// </summary>
    public DesignDocument? Active
    {
        get
        {
            IReadOnlyList<DesignDocument> documents = Documents;
            return _registry.Recent().Select(id => documents.FirstOrDefault(d => d.Id == id)).FirstOrDefault(d => d is not null) ?? documents.LastOrDefault();
        }
    }

    /// <summary>When the user last worked in the document's designer, or null.</summary>
    public DateTimeOffset? ActiveAt(int documentId) => _registry.ActiveAt(documentId);

    /// <summary>The document a tool acts on: the one it names, or else the active designer.</summary>
    public int Resolve(int? documentId)
    {
        if (documentId is { } id)
        {
            return id;
        }

        return Active?.Id ?? throw new McpDesignerException("No form is open in the WinForms designer. Open a form in the designer first (a .cs file of a form, Open in Designer).");
    }

    /// <summary>Sends a protocol request for an open document (attaching to it first) and returns its result.</summary>
    public async Task<TResult?> RequestAsync<TParams, TResult>(string method, TParams parameters, int documentId, CancellationToken cancellationToken)
    {
        JsonElement? result = await RequestAsync(method, ProtocolJson.ToElement(parameters), documentId, cancellationToken).ConfigureAwait(false);
        return result is { ValueKind: not JsonValueKind.Null } element ? (TResult?)ProtocolJson.Deserialize(element, typeof(TResult)) : default;
    }

    /// <summary>Sends a protocol request for an open document whose result is not read.</summary>
    public Task RequestAsync<TParams>(string method, TParams parameters, int documentId, CancellationToken cancellationToken)
        => RequestAsync(method, ProtocolJson.ToElement(parameters), documentId, cancellationToken);

    private async Task<JsonElement?> RequestAsync(string method, JsonElement parameters, int documentId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_initialized)
            {
                await SendAsync(RpcMethods.SessionInitialize, ProtocolJson.ToElement(new InitializeParams(ProtocolInfo.Version, 1, ThemeKind.Light, HostName.Standalone)), cancellationToken).ConfigureAwait(false);
                _initialized = true;
            }

            if (Document(documentId) is null)
            {
                throw new McpDesignerException($"Document {documentId} is not open in a designer. winforms_list_documents lists the open ones.");
            }

            if (!_registry.IsAttached(documentId, _session))
            {
                await SendAsync(RpcMethods.DocumentAttach, ProtocolJson.ToElement(new DocumentRef(documentId)), cancellationToken).ConfigureAwait(false);
            }

            _logger.LogDebug("MCP: {Method} on document {DocumentId}.", method, documentId);
            return await SendAsync(method, parameters, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<JsonElement?> SendAsync(string method, JsonElement parameters, CancellationToken cancellationToken)
    {
        string request = ProtocolJson.Serialize(new RpcMessage { Id = JsonSerializer.SerializeToElement(++_nextId), Method = method, Params = parameters });
        string response = await _session.HandleAsync(request, cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException($"{method} gave no response.");
        RpcMessage message = ProtocolJson.Deserialize<RpcMessage>(response);
        if (message.Error is { } error)
        {
            throw new McpDesignerException(error.Message);
        }

        return message.Result?.Clone();
    }

    /// <summary>An open designed document, or null.</summary>
    public DesignDocument? Document(int documentId) => Documents.FirstOrDefault(d => d.Id == documentId);

    /// <summary>Runs a read of the designed form on the UI thread (after the edits before it).</summary>
    public async Task<T> ReadAsync<T>(int documentId, Func<DesignDocument, LoadedDesign, T> read)
    {
        DesignDocument document = Document(documentId) ?? throw new McpDesignerException($"Document {documentId} is not open in a designer.");
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await _ui.InvokeAsync(() => read(document, document.File!.Design ?? throw new McpDesignerException($"Document {documentId} has not loaded: its diagnostics say why."))).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    ///  Runs the requests of one tool call as one undo step that applies whole or not at all: the steps the requests
    ///  make are folded into one named <paramref name="description"/>; when a request fails, the steps already made
    ///  are undone and forgotten, and the error is thrown.
    /// </summary>
    public async Task<T> BatchAsync<T>(int documentId, string description, Func<Task<T>> body)
    {
        DesignDocument document = Document(documentId) ?? throw new McpDesignerException($"Document {documentId} is not open in a designer.");
        DesignerFile file = document.File!;
        int depth = await _ui.InvokeAsync(() => file.UndoDepth).ConfigureAwait(false);
        T result;
        try
        {
            result = await body().ConfigureAwait(false);
        }
        catch (Exception)
        {
            if (await _ui.InvokeAsync(() => file.MergeUndo(depth, description)).ConfigureAwait(false))
            {
                await RequestAsync(RpcMethods.Undo, new DocumentRef(documentId), documentId, default).ConfigureAwait(false);
                await _ui.InvokeAsync(file.ClearRedo).ConfigureAwait(false);
            }

            throw;
        }

        await _ui.InvokeAsync(() => file.MergeUndo(depth, description)).ConfigureAwait(false);
        return result;
    }

    /// <summary>The surface as a PNG: the form as the designer draws it (device pixels of the last present).</summary>
    public async Task<byte[]> RenderAsync(int documentId)
    {
        DesignDocument document = Document(documentId) ?? throw new McpDesignerException($"Document {documentId} is not open in a designer.");
        // A round trip to the UI thread: the presents queued by the edits before it have run.
        await _ui.InvokeAsync(() => { }).ConfigureAwait(false);
        await _ui.InvokeAsync(() => { }).ConfigureAwait(false);
        Size size = document.Pixels.Size;
        if (size.IsEmpty)
        {
            throw new McpDesignerException($"Document {documentId} has not been drawn yet.");
        }

        byte[] rgba = new byte[size.Width * size.Height * 4];
        document.Pixels.CopyTo(new Rectangle(Point.Empty, size), rgba);
        return Png(rgba, size);
    }

    /// <summary>Encodes RGBA8 rows as a PNG.</summary>
    internal static byte[] Png(byte[] rgba, Size size)
    {
        using Bitmap bitmap = new(size.Width, size.Height, PixelFormat.Format32bppArgb);
        BitmapData data = bitmap.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte[] row = new byte[size.Width * 4];
            for (int y = 0; y < size.Height; y++)
            {
                for (int x = 0; x < size.Width; x++)
                {
                    int i = ((y * size.Width) + x) * 4;
                    row[(x * 4) + 0] = rgba[i + 2];
                    row[(x * 4) + 1] = rgba[i + 1];
                    row[(x * 4) + 2] = rgba[i + 0];
                    row[(x * 4) + 3] = rgba[i + 3];
                }

                Marshal.Copy(row, 0, data.Scan0 + (y * data.Stride), row.Length);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        using MemoryStream png = new();
        bitmap.Save(png, ImageFormat.Png);
        return png.ToArray();
    }

    /// <summary>The design-time value of a property (the designer's shadow, such as Visible), or null.</summary>
    internal static object? Value(IComponent component, string name) => TypeDescriptor.GetProperties(component)[name]?.GetValue(component);

    public void Dispose()
    {
        _registry.Detach(_session);
        _session.Close();
        _gate.Dispose();
    }

    private sealed class NullPeer : IRpcPeer
    {
        public Task SendTextAsync(string text, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SendBinaryAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

/// <summary>An error the model can act on: the tool's result says it (isError).</summary>
public sealed class McpDesignerException(string message) : ModelContextProtocol.McpException(message);
