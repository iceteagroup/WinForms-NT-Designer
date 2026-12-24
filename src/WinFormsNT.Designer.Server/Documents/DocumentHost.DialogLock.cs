// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using WinFormsNT.Designer.ProjectSystem;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  A document while an editor's dialog is open on it. The dialog is modal for the document whatever window shows it:
///  its loop holds the live design it edits, so an edit from elsewhere is refused
///  (<see cref="RpcErrorCodes.DocumentReadOnly"/>), and what comes from outside (the host's new text, a build's new
///  types) is held and applied when the dialog has ended, before what it chose is written.
/// </summary>
public sealed partial class DocumentHost
{
    /// <summary>What an edit is answered while a dialog is open on its document.</summary>
    public const string DialogOpenReason = "An editor's dialog is open on this form: close it first.";

    /// <summary>What came from outside while a dialog was open, by document (guarded by <c>_open</c>).</summary>
    private readonly Dictionary<int, HeldChanges> _held = [];

    private sealed class HeldChanges
    {
        /// <summary>The files' newest text in the host, by path.</summary>
        public Dictionary<string, string> Texts { get; } = [];

        /// <summary>The project was loaded again.</summary>
        public bool Project { get; set; }
    }

    private static void RefuseWhileDialogOpen(DesignDocument document)
    {
        if (document.DialogOpen)
        {
            throw ReadOnly(DialogOpenReason);
        }
    }

    /// <summary><c>document/reload</c>: taken at once, or held while a dialog is open.</summary>
    private ValueTask<object?> ReloadFromHostAsync(DocumentReloadParams p, CancellationToken cancellationToken)
        => Hold(p.DocumentId, held => held.Texts[p.Path] = p.Text)
            ? ValueTask.FromResult<object?>(null)
            : EditAsync(p.DocumentId, f => f.Replace(p.Path, p.Text), cancellationToken, fromHost: true);

    /// <summary>Holds a reload of the project's types when a dialog is open; false when there is none.</summary>
    private bool HoldProjectReload(int documentId) => Hold(documentId, held => held.Project = true);

    private bool Hold(int documentId, Action<HeldChanges> add)
    {
        lock (_open)
        {
            if (!_open.TryGetValue(documentId, out var entry) || !entry.Document.DialogOpen)
            {
                return false;
            }

            if (!_held.TryGetValue(documentId, out HeldChanges? held))
            {
                _held[documentId] = held = new HeldChanges();
            }

            add(held);
            return true;
        }
    }

    /// <summary>
    ///  A document's dialog has ended: what was held is applied, then the document takes edits again. Returns whether
    ///  <paramref name="componentId"/> is still there for the dialog's value.
    /// </summary>
    private async Task<bool> ReleaseHeldAsync(int documentId, string componentId)
    {
        bool applied = false;
        while (true)
        {
            string? path = null;
            string? text = null;
            lock (_open)
            {
                DesignDocument? document = _open.TryGetValue(documentId, out var entry) ? entry.Document : null;
                if (document is null || !_held.TryGetValue(documentId, out HeldChanges? held))
                {
                    // Released with nothing left to apply, in one step: a change that comes now is taken at once.
                    _held.Remove(documentId);
                    document?.DialogOpen = false;
                    break;
                }

                if (held.Texts.Count > 0)
                {
                    (path, text) = held.Texts.First();
                    held.Texts.Remove(path);
                }
                else
                {
                    _held.Remove(documentId);
                }

                if (path is null && !held.Project)
                {
                    continue;
                }
            }

            applied = true;
            try
            {
                if (path is not null)
                {
                    await EditAsync(documentId, f => f.Replace(path, text!), CancellationToken.None, fromHost: true).ConfigureAwait(false);
                }
                else
                {
                    await ReloadProjectDocumentAsync(documentId, _project?.Current).ConfigureAwait(false);
                }
            }
            catch (RpcException ex)
            {
                await ReportAsync(documentId, [.. ex.Diagnostics ?? [new Diagnostic(DiagnosticSeverity.Error, DesignUi.Code, ex.Message)]]).ConfigureAwait(false);
            }
        }

        return !applied || (Find(documentId)?.Document.File is { } file
            && await _ui.InvokeAsync(() => file.Design?.Find(componentId) is IComponent).ConfigureAwait(false));
    }
}
