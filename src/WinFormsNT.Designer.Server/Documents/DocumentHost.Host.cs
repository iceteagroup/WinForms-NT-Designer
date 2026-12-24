// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using Microsoft.Extensions.Logging;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  What an IDE host says about a document and about the designer:
///  <c>document/setReadOnly</c> holds a document read-only (a debug session, a file that may not be edited) and
///  <c>settings/changed</c> gives the designer options the IDE keeps. While a document is read-only every edit answers
///  <see cref="RpcErrorCodes.DocumentReadOnly"/> with the reason; <c>document/reload</c> is still taken (the text is
///  the IDE's), and so is everything that only looks: the selection, the lists, copy, the view commands.
/// </summary>
public sealed partial class DocumentHost
{
    /// <summary>The reason of a document held read-only without one.</summary>
    public const string DefaultReadOnlyReason = "The document is read-only.";

    /// <summary>The longest reason kept, in characters (it is shown in a banner).</summary>
    public const int MaxReadOnlyReasonLength = 500;

    /// <summary>
    ///  The requests that edit a document and name it: refused before they run while it is read-only. Not here, as they
    ///  are refused where the edit is made (<see cref="EditAsync"/>, the one path of every edit): <c>drag/commit</c>
    ///  (it names a drag session) and <c>command/invoke</c> (only some commands edit); and <c>event/set</c>, which
    ///  still goes to a handler that exists.
    /// </summary>
    private static readonly HashSet<string> s_editingMethods =
    [
        RpcMethods.ComponentAdd, RpcMethods.ComponentDelete, RpcMethods.ComponentMove, RpcMethods.Undo, RpcMethods.Redo,
        RpcMethods.DragBegin, RpcMethods.ClipboardCut, RpcMethods.ClipboardPaste,
        RpcMethods.PropertySet, RpcMethods.PropertyReset, RpcMethods.PropertyOpenEditor, RpcMethods.ActionInvoke,
        RpcMethods.AdornerDrag, RpcMethods.AdornerClick, RpcMethods.AdornerText, RpcMethods.AdornerMenuInvoke,
        RpcMethods.TabOrderSet, RpcMethods.GuideSet, RpcMethods.GuideMove,
    ];

    /// <summary>The session whose own <c>settings/changed</c> is being told to the sessions, on this thread: it applies the whole of it itself.</summary>
    [ThreadStatic]
    private static DocumentHost? t_settingsFrom;

    private void RegisterHost(RpcSession session)
    {
        session.Handle<DocumentReadOnlyParams, object>(RpcMethods.DocumentSetReadOnly, SetReadOnlyAsync);
        session.OnNotification<SettingsChangedParams>(RpcMethods.SettingsChanged, p => ChangeSettings(p!));
        _registry.Preferences.Changed += OnPreferencesChanged;
        _ui.Platform.PopupVisibilityChanged += OnPopupVisibilityChanged;
    }

    private static RpcException ReadOnly(string reason) => new(RpcErrorCodes.DocumentReadOnly, reason);

    /// <summary>Refuses an edit of a read-only document, with its reason.</summary>
    private static void RefuseReadOnly(DesignDocument document)
    {
        if (document.ReadOnlyReason is { } reason)
        {
            throw ReadOnly(reason);
        }

        RefuseWhileDialogOpen(document);
    }

    /// <summary>Refuses a request that edits (<see cref="s_editingMethods"/>) a read-only document of this session, or one it is a view of.</summary>
    private void RefuseEditOfReadOnly(string method, int documentId)
    {
        if (s_editingMethods.Contains(method) && _registry.Find(documentId) is { ReadOnlyReason: { } reason }
            && (_registry.Owner(documentId) == _session || _registry.IsAttached(documentId, _session)))
        {
            throw ReadOnly(reason);
        }
    }

    /// <summary>
    ///  <c>document/setReadOnly</c>: holds the document read-only, or releases it. In order with the session's edits
    ///  (an edit that began before ends first). The owner and its attached views are told
    ///  (<c>document/readOnlyChanged</c>), each time: a page that asks again is answered the same. A form's glyphs and
    ///  command states are sent again, without what edits (grab handles, smart tags, input adorners; the editing
    ///  commands disabled) while it is read-only.
    /// </summary>
    private async ValueTask<object?> SetReadOnlyAsync(DocumentReadOnlyParams? parameters, CancellationToken cancellationToken)
    {
        DocumentReadOnlyParams p = parameters!;
        (DesignDocument document, _) = Find(p.DocumentId) ?? throw NotOpen(p.DocumentId);
        // A class without InitializeComponent stays read-only when the host ends its own reason.
        string? reason = !p.ReadOnly ? (document.File?.CodeFirst == true ? DesignerFile.CodeFirstReason : null)
            : p.Reason?.Trim() is { Length: > 0 } given ? (given.Length > MaxReadOnlyReasonLength ? given[..MaxReadOnlyReasonLength] : given)
            : DefaultReadOnlyReason;
        await _editGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            bool changed = document.ReadOnlyReason != reason;
            document.ReadOnlyReason = reason;
            if (changed)
            {
                // The reason is the host's text for the user: the log says the state only.
                _logger.LogInformation("Document {DocumentId} is {State}.", document.Id, reason is null ? "editable again" : "read-only");
            }

            if (reason is not null)
            {
                // The editors open on it end without a value (a drop-down or dialog of a property's type editor).
                CancelTypeEditors(document.Id);
            }

            await _session.NotifyAsync(RpcMethods.DocumentReadOnlyChanged, new DocumentReadOnlyParams(document.Id, reason is not null, reason), CancellationToken.None).ConfigureAwait(false);
            if (document.File is { } file)
            {
                await NotifySelectionAsync(document, file).ConfigureAwait(false);
            }
        }
        finally
        {
            _editGate.Release();
        }

        return null;
    }

    /// <summary>
    ///  The glyphs of a read-only document: no grab handles, no container move, no smart tag (nothing that edits);
    ///  the selection's borders stay, without the move cursor.
    /// </summary>
    private static IEnumerable<Glyph> WithoutEditingGlyphs(DesignDocument document, IEnumerable<Glyph> glyphs)
        => document.ReadOnlyReason is null ? glyphs
            : glyphs.Where(g => g.Kind is not (GlyphKind.GrabHandle or GlyphKind.ContainerMove or GlyphKind.SmartTag))
                .Select(g => g.Kind == GlyphKind.SelectionBorder ? g with { Cursor = "default" } : g);

    /// <summary>Whether a command changes the document: disabled while it is read-only. The view and selection commands and Copy do not.</summary>
    private static bool Edits(string commandId)
        => !commandId.StartsWith("view.", StringComparison.Ordinal)
            && commandId is not (SelectAllCommand or CopyCommand or SelectNextCommand or SelectPreviousCommand or SelectParentCommand or SelectChildCommand);

    /// <summary>
    ///  <c>settings/changed</c>: the options given are applied at once to this session's documents (the page of a host
    ///  that says its options again gets them again), kept for the documents opened later, and, where they differ from
    ///  what the process had, applied to every other session's documents too.
    /// </summary>
    private void ChangeSettings(SettingsChangedParams settings)
    {
        SettingsChangedParams valid = DesignerPreferences.Valid(settings);
        if (settings.GridSize is not null && valid.GridSize is null)
        {
            _logger.LogWarning("settings/changed: a grid size outside {Minimum} to {Maximum} was ignored.", DesignerPreferences.MinGridSize, DesignerPreferences.MaxGridSize);
        }

        if (valid.GridSize is null && valid.SnapToGrid is null && valid.ModernCode is null)
        {
            return;
        }

        t_settingsFrom = this;
        try
        {
            _registry.Preferences.Set(valid);
        }
        finally
        {
            t_settingsFrom = null;
        }

        _ = ApplySettingsAsync(valid);
    }

    private void OnPreferencesChanged(SettingsChangedParams changed)
    {
        if (t_settingsFrom != this)
        {
            _ = ApplySettingsAsync(changed);
        }
    }

    /// <summary>
    ///  Gives this session's forms the grid options and tells their pages (the Snap to Grid toggle follows). Under the
    ///  session's edit gate, as everything that sends a document's command states: the states are computed and sent
    ///  whole, in order with an edit's. Not awaited by the notification (it may come from another session's
    ///  connection); the calls take the gate in the order they were made.
    /// </summary>
    private async Task ApplySettingsAsync(SettingsChangedParams settings)
    {
        try
        {
            await _editGate.WaitAsync().ConfigureAwait(false);
            try
            {
                DesignDocument[] documents;
                lock (_open)
                {
                    documents = [.. _open.Values.Select(e => e.Document).Where(d => d.File is not null)];
                }

                foreach (DesignDocument document in documents)
                {
                    if (settings.ModernCode is not null)
                    {
                        document.File!.CodeStyle = CodeStyle();
                    }

                    GridSettings grid = new(settings.GridSize ?? document.Grid.Size, settings.SnapToGrid ?? document.Grid.SnapToGrid);
                    if (grid == document.Grid)
                    {
                        continue;
                    }

                    document.Grid = grid;
                    await SyncGridDotsAsync(document).ConfigureAwait(false);
                    await _session.NotifyAsync(RpcMethods.CommandsChanged, new CommandsChangedParams(document.Id, CommandStates(document, document.File!)), CancellationToken.None).ConfigureAwait(false);
                }
            }
            finally
            {
                _editGate.Release();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The session ended meanwhile (its gate is disposed, its connection closed).
            _logger.LogDebug("The designer options could not be applied to session {SessionId}: {Error}", _session.SessionId, ex.GetType().Name);
        }
    }
}
