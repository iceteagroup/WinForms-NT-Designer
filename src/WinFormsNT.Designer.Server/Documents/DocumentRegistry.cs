// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections.Concurrent;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>The documents open in this server (all sessions); ids are unique for the process lifetime.</summary>
public sealed class DocumentRegistry
{
    private readonly ConcurrentDictionary<int, DesignDocument> _documents = new();
    private readonly ConcurrentDictionary<int, RpcSession> _owners = new();

    /// <summary>The sessions attached to each document (<c>document/attach</c>), besides its owner.</summary>
    private readonly Dictionary<int, List<RpcSession>> _views = [];
    private int _lastId;

    /// <summary>The documents the user worked in, the most recent first (<c>document/activate</c>).</summary>
    private readonly List<int> _recent = [];

    private readonly Dictionary<int, DateTimeOffset> _activeAt = [];

    public int NextId() => Interlocked.Increment(ref _lastId);

    /// <summary>The editors opened from an attached view: the session that holds them, the view, and their frames' acknowledgement.</summary>
    private readonly ConcurrentDictionary<int, (RpcSession Host, RpcSession Viewer, Action<uint> Acknowledge)> _editorViews = new();

    /// <summary>Records an editor opened from a view: its input comes from the view, its frames go to it.</summary>
    public void AddEditorView(int editorId, RpcSession host, RpcSession viewer, Action<uint> acknowledge) => _editorViews[editorId] = (host, viewer, acknowledge);

    /// <summary>Whether a document is an editor's surface.</summary>
    public bool IsEditor(int id) => Find(id)?.Path.StartsWith("editor:", StringComparison.Ordinal) == true;

    /// <summary>A surface shown in a view is gone (a popup of an editor; an editor's own entry goes with <see cref="Remove"/>).</summary>
    public void RemoveEditorView(int editorId) => _editorViews.TryRemove(editorId, out _);

    /// <summary>The session holding an editor <paramref name="viewer"/> opened from its view, or null.</summary>
    public RpcSession? EditorHost(int editorId, RpcSession viewer)
        => _editorViews.TryGetValue(editorId, out var view) && view.Viewer == viewer ? view.Host : null;

    /// <summary>A frame of an editor shown in <paramref name="viewer"/> was painted; false when it is not one.</summary>
    public bool AcknowledgeEditorView(int editorId, RpcSession viewer, uint seq)
    {
        if (_editorViews.TryGetValue(editorId, out var view) && view.Viewer == viewer)
        {
            view.Acknowledge(seq);
            return true;
        }

        return false;
    }

    /// <summary>The designer options the IDE told the server (<c>settings/changed</c>), for every session of the server.</summary>
    public DesignerPreferences Preferences { get; } = new();

    /// <summary>The designer's clipboard, shared by every document and session of the server.</summary>
    public DesignClipboard Clipboard { get; } = new();

    public void Add(DesignDocument document, RpcSession? owner = null)
    {
        _documents[document.Id] = document;
        if (owner is not null)
        {
            _owners[document.Id] = owner;
            Activate(document.Id);
        }
    }

    /// <summary>The user is working in this document's view (a document just opened is too).</summary>
    public void Activate(int id)
    {
        lock (_recent)
        {
            _recent.Remove(id);
            _recent.Insert(0, id);
            _activeAt[id] = DateTimeOffset.UtcNow;
        }

        Activated?.Invoke(id);
    }

    /// <summary>Raised after the user activated a document (the MCP discovery file records when).</summary>
    public event Action<int>? Activated;

    /// <summary>When the user last worked in the document's view (UTC), or null (MCP: which designer the user is in).</summary>
    public DateTimeOffset? ActiveAt(int id)
    {
        lock (_recent)
        {
            return _activeAt.TryGetValue(id, out DateTimeOffset at) ? at : null;
        }
    }

    /// <summary>The open documents the user worked in, the most recent first.</summary>
    public IReadOnlyList<int> Recent()
    {
        lock (_recent)
        {
            return [.. _recent.Where(_documents.ContainsKey)];
        }
    }

    public void Remove(int id)
    {
        _documents.TryRemove(id, out _);
        _owners.TryRemove(id, out _);
        _editorViews.TryRemove(id, out _);
        lock (_recent)
        {
            _recent.Remove(id);
            _activeAt.Remove(id);
        }

        lock (_views)
        {
            _views.Remove(id);
        }
    }

    /// <summary>The session that opened a document, or null.</summary>
    public RpcSession? Owner(int id) => _owners.GetValueOrDefault(id);

    /// <summary>Attaches <paramref name="view"/> to a document another session opened.</summary>
    public void Attach(int id, RpcSession view)
    {
        lock (_views)
        {
            List<RpcSession> list = _views.TryGetValue(id, out List<RpcSession>? existing) ? existing : _views[id] = [];
            if (!list.Contains(view))
            {
                list.Add(view);
            }
        }
    }

    /// <summary>Detaches a view from one document (<paramref name="id"/>) or from all (null). Returns whether it was attached.</summary>
    public bool Detach(RpcSession view, int? id = null)
    {
        bool found = false;
        lock (_views)
        {
            foreach ((int document, List<RpcSession> list) in _views)
            {
                if (id is null || id == document)
                {
                    found |= list.Remove(view);
                }
            }
        }

        return found;
    }

    public bool IsAttached(int id, RpcSession view)
    {
        lock (_views)
        {
            return _views.TryGetValue(id, out List<RpcSession>? list) && list.Contains(view);
        }
    }

    /// <summary>The views attached to a document (not its owner).</summary>
    public IReadOnlyList<RpcSession> Views(int id)
    {
        lock (_views)
        {
            return _views.TryGetValue(id, out List<RpcSession>? list) ? [.. list] : [];
        }
    }

    /// <summary>Every document, editors' surfaces included.</summary>
    public IReadOnlyList<DesignDocument> All() => [.. _documents.Values];

    public DesignDocument? Find(int id) => _documents.TryGetValue(id, out DesignDocument? document) ? document : null;
}
