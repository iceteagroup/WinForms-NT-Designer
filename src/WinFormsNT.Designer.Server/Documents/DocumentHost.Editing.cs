// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Extensions.Logging;
using WinFormsNT.Designer.ProjectSystem;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  Editing a form opened from source (Phase 5.1): selection, hit-testing, glyphs, the command protocol, delete, undo
///  and redo. Every change is a transaction over the designer file's text, after which the design is reloaded from the
///  text and the client told what changed.
/// </summary>
public sealed partial class DocumentHost
{
    public const string UndoCommand = "edit.undo";
    public const string RedoCommand = "edit.redo";
    public const string DeleteCommand = "edit.delete";
    public const string SelectAllCommand = "edit.selectAll";

    private static readonly IReadOnlyList<CommandInfo> s_commands =
    [
        new(UndoCommand, "Undo", "edit") { Shortcut = "Ctrl+Z" },
        new(RedoCommand, "Redo", "edit") { Shortcut = "Ctrl+Y" },
        new(DeleteCommand, "Delete", "edit") { Shortcut = "Delete" },
        new(SelectAllCommand, "Select All", "edit") { Shortcut = "Ctrl+A" },
        new(CutCommand, "Cut", "edit") { Shortcut = "Ctrl+X" },
        new(CopyCommand, "Copy", "edit") { Shortcut = "Ctrl+C" },
        new(PasteCommand, "Paste", "edit") { Shortcut = "Ctrl+V" },
    ];

    /// <summary>One edit at a time per session: a transaction, its reload and its notifications.</summary>
    private readonly SemaphoreSlim _editGate = new(1, 1);

    private void RegisterEditing(RpcSession session)
    {
        session.Handle<HitTestParams, HitTestResult>(RpcMethods.SelectionHitTest, HitTestAsync);
        session.Handle<SelectionSetParams, object>(RpcMethods.SelectionSet, SetSelectionAsync);
        session.Handle<ComponentsRef, object>(RpcMethods.ComponentDelete, (p, c) => EditAsync(p!.DocumentId, file => DeleteChange(file, p.ComponentIds), c));
        session.Handle<DocumentRef, object>(RpcMethods.Undo, (p, c) => EditAsync(p!.DocumentId, file => file.Undo(), c));
        session.Handle<DocumentRef, object>(RpcMethods.Redo, (p, c) => EditAsync(p!.DocumentId, file => file.Redo(), c));
        session.Handle<DocumentRef, CommandListResult>(RpcMethods.CommandList, ListCommandsAsync);
        session.Handle<DocumentRef, CommandStatusResult>(RpcMethods.CommandStatus, CommandStatusAsync);
        session.Handle<CommandInvokeParams, object>(RpcMethods.CommandInvoke, InvokeCommandAsync);
        RegisterDrag(session);
        RegisterToolbox(session);
        RegisterActions(session);
        RegisterEditors(session);
        RegisterAdorners(session);
        RegisterProperties(session);
        RegisterEvents(session);
        RegisterOutline(session);
        RegisterTabOrder(session);
        RegisterGuides(session);
    }

    /// <summary>How far inside a container's edge a press still moves it (design units).</summary>
    private const int ContainerEdge = 5;

    /// <summary>
    ///  Whether a press at <paramref name="point"/> on <paramref name="container"/> (the deepest designed control there)
    ///  is on its empty client area, where a drag draws a rubber band among its children: a container the form
    ///  can parent into, the point inside its client area and away from its edge. Not a layout panel's (its cells
    ///  place the children) nor a read-only inherited one's.
    /// </summary>
    private static bool BandsInside(LoadedDesign design, Form host, Control container, Point point)
    {
        if (!DesignGeometry.IsContainer(design, container) || container is TableLayoutPanel or FlowLayoutPanel or ToolStrip)
        {
            return false;
        }

        Rectangle client = DesignSnapLines.ClientBounds(container, host);
        Rectangle bounds = DesignGeometry.Bounds(container, host);
        Rectangle inner = Rectangle.Intersect(client, Rectangle.Inflate(bounds, -ContainerEdge, -ContainerEdge));
        return inner.Contains(point);
    }

    private (DesignDocument Document, DesignerFile File) Editable(int documentId)
    {
        (DesignDocument document, _) = Find(documentId) ?? throw NotOpen(documentId);
        return (document, document.File ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"Document {documentId} is not a form opened from source; it cannot be edited."));
    }

    private async ValueTask<HitTestResult?> HitTestAsync(HitTestParams? parameters, CancellationToken cancellationToken)
    {
        (DesignDocument document, DesignerFile file) = Editable(parameters!.DocumentId);
        Point point = new((int)Math.Floor(parameters.Position.X), (int)Math.Floor(parameters.Position.Y));
        (string? hit, bool bands) id = await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            string? hit = DesignGeometry.HitTest(design, document.Form, point);

            // A designer may ask for the click itself (a tab control's headers switch the page shown; Phase 8.1): it goes
            // to the control, then the point is hit-tested again (the page shown may have changed).
            if (hit is not null && design.Find(hit) is Control control)
            {
                Rectangle client = DesignSnapLines.ClientBounds(control, document.Form);
                Point local = new(point.X - client.X, point.Y - client.Y);
                if (ComponentDesigners.Call<WinFormsNT.Design.ControlDesigner, bool>(design, control, d => d.GetHitTest(local)))
                {
                    // The surface's design units are the window's coordinates (its chrome included), as the window takes input.
                    System.Windows.Forms.Platform.Headless.HeadlessWindow window = document.Window.Inner;
                    window.MouseDown(point.X, point.Y, MouseButtons.Left, 1);
                    window.MouseUp(point.X, point.Y, MouseButtons.Left);
                    Core.Platform.UiThread.DoEvents();
                    hit = DesignGeometry.HitTest(design, document.Form, point);
                }
            }

            // The empty client area of a container (not its edge, not a child): a drag there bands.
            bool bands = hit is not null && design.Find(hit) is Control container && container != design.Root && BandsInside(design, document.Form, container, point);
            return (hit, bands);
        }).ConfigureAwait(false);
        return new HitTestResult(id.hit) { BandsInside = id.bands };
    }

    private async ValueTask<object?> SetSelectionAsync(SelectionSetParams? parameters, CancellationToken cancellationToken)
    {
        (DesignDocument document, DesignerFile file) = Editable(parameters!.DocumentId);
        string[] unknown = await _ui.InvokeAsync(() => parameters.ComponentIds.Where(id => file.Design!.Find(id) is null).ToArray()).ConfigureAwait(false);
        if (unknown.Length > 0)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"No component named {string.Join(", ", unknown)}.");
        }

        // Always answered with the selection and its glyphs, changed or not: a view that just joined needs them.
        document.SetSelection(parameters.ComponentIds, parameters.PrimaryId);
        await NotifySelectionAsync(document, file).ConfigureAwait(false);
        return null;
    }

    private ValueTask<CommandListResult?> ListCommandsAsync(DocumentRef? parameters, CancellationToken cancellationToken)
    {
        Editable(parameters!.DocumentId);
        return ValueTask.FromResult<CommandListResult?>(new CommandListResult([.. s_commands, .. s_nudges.Select(n => n.Info), .. KeyboardCommands, .. LayoutCommands, .. s_outlineCommands, s_snapToGrid, s_lockControls, s_tabOrder, s_showHidden, .. ThemeCommands, s_rewriteModern, s_rewriteModernShort, s_convertToXaml, s_convertToCode]));
    }

    private ValueTask<CommandStatusResult?> CommandStatusAsync(DocumentRef? parameters, CancellationToken cancellationToken)
    {
        (DesignDocument document, DesignerFile file) = Editable(parameters!.DocumentId);
        return ValueTask.FromResult<CommandStatusResult?>(new CommandStatusResult(CommandStates(document, file)));
    }

    private async ValueTask<object?> InvokeCommandAsync(CommandInvokeParams? parameters, CancellationToken cancellationToken)
    {
        int id = parameters!.DocumentId;
        (DesignDocument document, DesignerFile file) = Editable(id);

        // A command that edits is refused before any of it runs (Cut would else fill the clipboard, then be refused).
        if (Edits(parameters.CommandId))
        {
            RefuseReadOnly(document);
        }

        // The structure is the default language's: refused before any of it runs, as above.
        if (file.Language is not null && IsStructural(parameters.CommandId))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, DesignerFile.StructureRefusal);
        }

        switch (parameters.CommandId)
        {
            case UndoCommand:
                return await EditAsync(id, f => f.Undo(), cancellationToken).ConfigureAwait(false);
            case RedoCommand:
                return await EditAsync(id, f => f.Redo(), cancellationToken).ConfigureAwait(false);
            case DeleteCommand:
                return await EditAsync(id, f => DeleteChange(f, document.Selection), cancellationToken).ConfigureAwait(false);
            case SelectAllCommand:
                IReadOnlyList<string> all = await _ui.InvokeAsync(() => SelectAll(file.Design!)).ConfigureAwait(false);
                if (document.SetSelection(all))
                {
                    await NotifySelectionAsync(document, file).ConfigureAwait(false);
                }

                return null;
            case CopyCommand:
                await CopyAsync(id, document.Selection).ConfigureAwait(false);
                return null;
            case CutCommand:
                await CopyAsync(id, document.Selection).ConfigureAwait(false);
                return await EditAsync(id, f => DeleteChange(f, document.Selection), cancellationToken).ConfigureAwait(false);
            case PasteCommand:
                await PasteAsync(id, null, cancellationToken).ConfigureAwait(false);
                return null;
            case SnapToGridCommand:
                document.Grid = document.Grid with { SnapToGrid = !document.Grid.SnapToGrid };
                await SyncGridDotsAsync(document).ConfigureAwait(false);
                await _session.NotifyAsync(RpcMethods.CommandsChanged, new CommandsChangedParams(document.Id, CommandStates(document, file)), CancellationToken.None).ConfigureAwait(false);
                return null;
            default:
                return await TryStripKeyAsync(document, parameters.CommandId).ConfigureAwait(false)
                    || await TryNudgeAsync(document, parameters.CommandId, cancellationToken).ConfigureAwait(false)
                    || await TryKeyboardAsync(document, parameters.CommandId, cancellationToken).ConfigureAwait(false)
                    || await TryLayoutAsync(document, parameters.CommandId, cancellationToken).ConfigureAwait(false)
                    || await TryOutlineAsync(document, parameters.CommandId, cancellationToken).ConfigureAwait(false)
                    || await TryLockAsync(document, parameters.CommandId, cancellationToken).ConfigureAwait(false)
                    || await TryTabOrderAsync(document, parameters.CommandId).ConfigureAwait(false)
                    || await TryViewAsync(document, parameters.CommandId).ConfigureAwait(false)
                    || await TryRewriteAsync(document, parameters.CommandId, cancellationToken).ConfigureAwait(false)
                    || await TryConvertAsync(document, parameters.CommandId, cancellationToken).ConfigureAwait(false)
                    ? null
                    : throw new RpcException(RpcErrorCodes.NotFound, $"No command {parameters.CommandId}.");
        }
    }

    private IReadOnlyList<CommandState> CommandStates(DesignDocument document, DesignerFile file)
    {
        string root = file.Editor.Code.ClassName;
        int selected = document.Selection.Count(s => s != root);
        // A selection that holds an inherited component is not deleted or cut: Visual Studio disables both.
        bool removable = selected > 0 && !document.Selection.Any(s => s != root && InheritanceOf(file, s) != System.ComponentModel.InheritanceLevel.NotInherited);
        CommandState[] states =
        [
            new(UndoCommand, file.CanUndo),
            new(RedoCommand, file.CanRedo),
            new(DeleteCommand, removable),
            new(SelectAllCommand, true),
            new(CutCommand, removable),
            new(CopyCommand, selected > 0),
            new(PasteCommand, _registry.Clipboard.Items.Count > 0),
            .. s_nudges.Select(n => new CommandState(n.Info.Id, selected > 0)),
            .. KeyboardStates(selected),
            .. LayoutStates(selected, document.Selection.Any(s => s != root && InheritanceOf(file, s) == System.ComponentModel.InheritanceLevel.InheritedReadOnly)),
            .. OutlineStates(selected),
            new(SnapToGridCommand, true, document.Grid.SnapToGrid),
            LockState(file),
            new(TabOrderCommand, true, document.ShowTabOrder),
            .. ViewStates(document),
            .. RewriteStates(file),
            .. ConvertStates(file),
        ];

        // While a language is shown, the commands that change the structure are disabled.
        if (file.Language is not null)
        {
            states = [.. states.Select(s => s.Enabled && IsStructural(s.Id) ? s with { Enabled = false } : s)];
        }

        // A read-only document: the commands that would change it are disabled (they answer DocumentReadOnly).
        return document.ReadOnlyReason is null ? states : [.. states.Select(s => s.Enabled && Edits(s.Id) ? s with { Enabled = false } : s)];
    }

    /// <summary>Select All selects every designed component but the root, nested controls included, as Visual Studio does.</summary>
    private static IReadOnlyList<string> SelectAll(LoadedDesign design)
    {
        List<string> ids = [];
        foreach (IComponent component in design.Container.Components)
        {
            if (component == design.Root || DesignGeometry.Name(design, component) is not { } name)
            {
                continue;
            }

            // Tray components, not the items of other components (strip items, columns: [DesignTimeVisible(false)]).
            if (!DesignGeometry.InTray(component) ? !DesignGeometry.IsPart(design, (Control)component)
                : TypeDescriptor.GetAttributes(component)[typeof(DesignTimeVisibleAttribute)] is not DesignTimeVisibleAttribute { Visible: false })
            {
                ids.Add(name);
            }
        }

        return ids;
    }

    /// <summary>Deletes components with their designed descendants (deepest first); the root cannot be deleted.</summary>
    private TextEdit? DeleteChange(DesignerFile file, IReadOnlyList<string> ids)
    {
        RefuseInherited(file, ids, "deleted");
        string root = file.Editor.Code.ClassName;
        HashSet<string> components = [];
        List<string> names = _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            components.UnionWith(design.Container.Components.Cast<IComponent>().Select(c => c.Site?.Name).OfType<string>());
            // Each with what goes with it (a strip's items, the children of a part: DesignGeometry.WithOwned).
            List<string> ordered = [];
            foreach (string id in ids)
            {
                if (id != root && design.Find(id) is { } component)
                {
                    foreach (string name in DesignGeometry.WithOwned(design, component).Select(c => DesignGeometry.Name(design, c)!))
                    {
                        if (name != root && !ordered.Contains(name))
                        {
                            ordered.Add(name);
                        }
                    }
                }
            }

            // The designers hear of the deletion on the live design (IComponentChangeService.ComponentRemoving and
            // ComponentRemoved, deepest first) before it is written; the design loaded from the source next has
            // none of them.
            if (DesignChanges.Of(design) is { } changes)
            {
                foreach (IComponent removed in ordered.Select(design.Find).OfType<IComponent>().ToArray())
                {
                    changes.OnRemoving(removed);
                    changes.OnRemoved(removed);
                }
            }

            return ordered;
        }).GetAwaiter().GetResult();

        return names.Count == 0 ? null : file.Apply($"Delete {string.Join(", ", ids)}", editor =>
        {
            // The values its collections are filled with go with a component (a list view's groups): the
            // locals of InitializeComponent that are components themselves do not.
            foreach (string name in names)
            {
                editor.RemoveComponent(name, components);
            }
        });
    }

    /// <summary>
    ///  Runs a change of a form's text, then reloads the design from the text, keeps the selection that still exists
    ///  and tells the client: source, dirty state, diagnostics, size, selection, glyphs and command states.
    /// </summary>
    /// <param name="diverged">
    ///  For a change that runs a designer's code: asked when the change threw or wrote nothing, it answers whether the
    ///  live design was left apart from the source. The design is then loaded again, still inside this edit, so no
    ///  later request meets the half-changed design.
    /// </param>
    /// <param name="announceAdded">
    ///  For a change that adds components the user asked for (a toolbox drop, a paste, a Ctrl-drag copy): once the design
    ///  is loaded with them, the change service tells the designers (ComponentAdding, ComponentAdded), and what
    ///  their handlers change is written into the same undo step (<see cref="AnnounceAdded"/>).
    /// </param>
    private async ValueTask<object?> EditAsync(int documentId, Func<DesignerFile, TextEdit?> change, CancellationToken cancellationToken, bool fromHost = false, Func<bool>? diverged = null, bool announceAdded = false)
    {
        await _editGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            (DesignDocument document, DesignerFile file) = Editable(documentId);

            // A read-only document (document/setReadOnly) takes no edit but the host's own text (document/reload):
            // refused here, on the one path of every edit, before anything of the change runs.
            if (!fromHost)
            {
                RefuseReadOnly(document);
            }

            bool wasDirty = file.IsDirty;
            document.EditNotices.Clear();
            HashSet<string> namesBefore = announceAdded ? await _ui.InvokeAsync(() => ComponentNames(file.Design)).ConfigureAwait(false) : [];
            string textBefore = file.Text;
            int depthBefore = file.UndoDepth;
            TextEdit? edit;
            try
            {
                edit = change(file);
            }
            catch (Exception ex) when (diverged?.Invoke() == true || DesignerFile.IsLanguageRefusal(ex))
            {
                // Also a change of the structure refused while a language is shown: what the handler did to
                // the live design before the transaction refused it is undone by loading the source again.
                await RestoreAsync(document, file).ConfigureAwait(false);
                throw;
            }

            if (edit is null)
            {
                if (diverged?.Invoke() == true)
                {
                    await RestoreAsync(document, file).ConfigureAwait(false);
                }

                return null;
            }

            // A form that is not Localizable any more (an undo of the switch, a host's text) has one language: the
            // design is loaded in the default one, and the views are told.
            bool languageLeft = file.Language is not null && !IsLocalizable(file);
            if (languageLeft)
            {
                file.SetLanguage(null);
            }

            ProjectLoadContext? context = _project?.Current;
            DesignRect before = document.RootBounds;
            DesignPoint beforeOrigin = document.FrameOrigin;
            IReadOnlyList<Diagnostic> diagnostics = await ReloadAsync(document, context).ConfigureAwait(false);
            IReadOnlyList<(string Path, TextEdit Edit)> changedSides = file.LastSideEdits;
            if (announceAdded && !fromHost)
            {
                IReadOnlyList<(string Path, TextEdit Edit)> firstSides = file.LastSideEdits;
                (bool written, bool reload) = AnnounceAdded(file, namesBefore);
                if (written)
                {
                    // The handlers' changes are part of the change: one undo step, one edit of the designer file.
                    file.MergeUndo(depthBefore, file.UndoDescription ?? "Add");
                    edit = WholeEdit(textBefore, file.Text);
                    changedSides = [.. firstSides, .. file.LastSideEdits];
                }

                if (written || reload)
                {
                    diagnostics = await ReloadAsync(document, _project?.Current ?? context).ConfigureAwait(false);
                }
            }

            if (languageLeft)
            {
                await _session.NotifyAsync(RpcMethods.DocumentLanguageChanged, new DocumentLanguageChangedParams(documentId, file.Languages), CancellationToken.None).ConfigureAwait(false);
            }

            if (document.EditNotices.Count > 0)
            {
                // What the edit has to say stays with the document's messages until its next load.
                Diagnostic[] notices = [.. document.EditNotices];
                document.EditNotices.Clear();
                await _ui.InvokeAsync(() => document.DesignerFaults.AddRange(notices)).ConfigureAwait(false);
                diagnostics = [.. diagnostics, .. notices];
            }

            _logger.LogDebug("Document {DocumentId} changed by {Length} characters.", documentId, edit.NewText.Length - (edit.End - edit.Start));

            // The class's other files first: a host that cannot take one of them (it has text of it the
            // designer did not know of) refuses the first edit of the change, and so drops the rest of it.
            (string Path, TextEdit Edit)[] sideEdits = fromHost ? [] : [.. changedSides.OrderByDescending(e => file.IsPart(e.Path))];
            foreach ((string sidePath, TextEdit sideEdit) in sideEdits.Where(e => file.IsPart(e.Path)))
            {
                await _session.NotifyAsync(RpcMethods.DocumentSourceChanged, new SourceChangedParams(documentId, sidePath, [sideEdit]), CancellationToken.None).ConfigureAwait(false);
            }

            // A change that came from the host (document/reload) is already in the host's text: not sent back.
            if (!fromHost && (edit.Start != edit.End || edit.NewText.Length > 0))
            {
                await _session.NotifyAsync(RpcMethods.DocumentSourceChanged, new SourceChangedParams(documentId, file.DesignerPath, [edit]), CancellationToken.None).ConfigureAwait(false);
            }

            // The other files the transaction touched (the code-behind's handler stub, the .resx's metadata).
            foreach ((string sidePath, TextEdit sideEdit) in sideEdits.Where(e => !file.IsPart(e.Path)))
            {
                await _session.NotifyAsync(RpcMethods.DocumentSourceChanged, new SourceChangedParams(documentId, sidePath, [sideEdit]), CancellationToken.None).ConfigureAwait(false);
            }

            await _session.NotifyAsync(RpcMethods.OutlineChanged, new OutlineChangedParams(documentId), CancellationToken.None).ConfigureAwait(false);
            if (file.IsDirty != wasDirty)
            {
                await _session.NotifyAsync(RpcMethods.DocumentDirtyChanged, new DirtyChangedParams(documentId, file.IsDirty), CancellationToken.None).ConfigureAwait(false);
            }

            await _session.NotifyAsync(RpcMethods.DiagnosticsUpdate, new DiagnosticsUpdateParams(documentId, diagnostics), CancellationToken.None).ConfigureAwait(false);
            if (document.RootBounds != before || document.FrameOrigin != beforeOrigin)
            {
                await _session.NotifyAsync(RpcMethods.SurfaceSizeChanged, new SurfaceSizeChangedParams(documentId, document.RootBounds.Width, document.RootBounds.Height) { FrameOrigin = document.FrameOrigin }, CancellationToken.None).ConfigureAwait(false);
            }

            await KeepSelectionAsync(document, file).ConfigureAwait(false);
            return null;
        }
        finally
        {
            _editGate.Release();
        }
    }

    /// <summary>The names of a design's sited components (none without a design). UI thread.</summary>
    private static HashSet<string> ComponentNames(LoadedDesign? design)
        => design is null ? [] : [.. design.Container.Components.Cast<IComponent>().Select(c => c.Site?.Name).OfType<string>()];

    /// <summary>
    ///  Tells the designers of the components a change added (those the design loaded from the source has and the one
    ///  before did not): every designer is created first (one that subscribes when it is initialized hears of them),
    ///  then each component gets ComponentAdding and ComponentAdded, inside one recording through the root's designer's
    ///  fault isolation. What the handlers changed is written (<see cref="DesignerChange"/>). Returns whether it wrote,
    ///  and whether the design must be loaded again (the handlers changed it, and what they changed was not written).
    /// </summary>
    private (bool Written, bool Reload) AnnounceAdded(DesignerFile file, HashSet<string> namesBefore)
    {
        // Nothing added, or no designer listens: nothing to tell, and the design stays as loaded.
        if (!_ui.InvokeAsync(() => file.Design is { } loaded && ComponentNames(loaded).Any(n => !namesBefore.Contains(n))).GetAwaiter().GetResult())
        {
            return (false, false);
        }

        DesignerRun run = new();
        TextEdit? written;
        try
        {
            written = DesignerChange(file, file.UndoDescription ?? "Add", run, design => (design.Root, _ =>
            {
                IComponent[] added = [.. design.Container.Components.Cast<IComponent>().Where(c => c.Site?.Name is { } name && !namesBefore.Contains(name))];
                if (added.Length == 0 || DesignChanges.Of(design) is not { } changes)
                {
                    return false;
                }

                foreach (IComponent component in design.Container.Components.Cast<IComponent>().ToArray())
                {
                    ComponentDesigners.Of(design, component);
                }

                DesignHost.Of(design)?.OnLoaded();
                foreach (IComponent component in added)
                {
                    changes.Announce(component);
                }

                return true;
            }));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // What the handlers changed cannot be written: the components are added without it.
            _logger.LogWarning(ex, "What the designers changed when told of the components added could not be written.");
            return (false, run.Started);
        }

        return (written is not null, run.Diverged);
    }

    /// <summary>One edit that turns <paramref name="before"/> into <paramref name="after"/>: what lies between their common start and end.</summary>
    private static TextEdit WholeEdit(string before, string after)
    {
        int start = 0;
        int max = Math.Min(before.Length, after.Length);
        while (start < max && before[start] == after[start])
        {
            start++;
        }

        int end = 0;
        while (end < max - start && before[before.Length - 1 - end] == after[after.Length - 1 - end])
        {
            end++;
        }

        return new TextEdit(start, before.Length - end, after[start..(after.Length - end)]);
    }

    /// <summary>Recreates the document's root from its source (or the project's types) against <paramref name="context"/>.</summary>
    private async Task<IReadOnlyList<Diagnostic>> ReloadAsync(DesignDocument document, ProjectLoadContext? context)
    {
        Func<ProjectLoadContext?, Root> create;
        lock (_open)
        {
            create = _projectDocuments[document.Id];
        }

        IReadOnlyList<Diagnostic> diagnostics = await _ui.InvokeAsync(() =>
        {
            // The newest generation, read here on the UI thread: an edit that took the project's generation just before
            // a build's load replaced it could else recreate the root, after the load did, from the generation the
            // load retires. The project sets its generation before it asks the documents to reload.
            if (_project?.Current is { } newest && newest.Generation > (context?.Generation ?? 0))
            {
                context = newest;
            }

            Root root = create(context);
            document.Replace(_ui, root.Form, context?.Generation ?? 0, root.Attachment);
            document.DesignerFaults.Clear();
            ApplyVisibility(document);
            return root.Diagnostics;
        }).ConfigureAwait(false);
        document.LoadDiagnostics = diagnostics;
        return diagnostics;
    }

    /// <summary>After a reload: drops selected components that no longer exist (the root when none is left) and re-sends the glyphs.</summary>
    private async Task KeepSelectionAsync(DesignDocument document, DesignerFile file)
    {
        string[] remaining = await _ui.InvokeAsync(() => document.Selection.Where(id => file.Design!.Find(id) is not null).ToArray()).ConfigureAwait(false);
        document.SetSelection(remaining.Length > 0 ? remaining : [file.Editor.Code.ClassName], document.PrimarySelection);
        await NotifySelectionAsync(document, file).ConfigureAwait(false);
    }

    /// <summary>
    ///  Brings the design's selection service up to the document's selection (its events are raised when it changed).
    ///  The first time, every component's designer is created before: one that subscribes to the service when it is
    ///  initialized hears of the first selection too. UI thread.
    /// </summary>
    private void TellSelection(LoadedDesign design, DesignDocument document)
    {
        if (DesignSelection.Of(design) is not { } selection)
        {
            return;
        }

        if (!selection.IsBound)
        {
            foreach (IComponent component in design.Container.Components.Cast<IComponent>().ToArray())
            {
                ComponentDesigners.Of(design, component);
            }

            // Every designer exists: the design is loaded (IDesignerHost.LoadComplete, then Activated).
            DesignHost.Of(design)?.OnLoaded();
        }

        foreach (Exception failure in selection.Sync(document))
        {
            _logger.LogWarning(failure, "A handler of the selection service's events failed and is no longer called (document {DocumentId}).", document.Id);
        }

        foreach (Exception failure in DesignChanges.Of(design)?.TakeFailures() ?? [])
        {
            _logger.LogWarning(failure, "A handler of the component change service's events failed and is no longer called (document {DocumentId}).", document.Id);
        }
    }

    /// <summary>Shows or hides the grid's dots after the document's grid changed.</summary>
    private Task SyncGridDotsAsync(DesignDocument document)
        => _ui.InvokeAsync(() =>
        {
            if (document.File?.Design is { } design)
            {
                document.GridDots.Sync(design, document.Grid);
            }
        });

    private async Task NotifySelectionAsync(DesignDocument document, DesignerFile file)
    {
        (IReadOnlyList<Glyph> glyphs, IReadOnlyList<InputAdornerInfo> inputAdorners, Protocol.Frames.Frame? layer, PopupChange? popups, SelectionChangedParams changed) = await _ui.InvokeAsync(() =>
        {
            // The designers hear of the selection first (the selection service): what they show or select then is part
            // of what is sent.
            TellSelection(file.Design!, document);
            // New containers get the grid's dots.
            document.GridDots.Sync(file.Design!, document.Grid);

            // What they opened or closed over the form (a strip's drop-downs) is found before the glyphs are built:
            // the borders of items in an open drop-down are found there.
            PopupChange? popupChange = SyncPopups(document);
            (IReadOnlyList<Glyph> adorners, Protocol.Frames.Frame? frame) = AdornerLayer(file.Design!, document);
            // While the tab order is shown, its badges replace the selection's glyphs.
            IEnumerable<Glyph> selection = document.ShowTabOrder
                ? TabOrderGlyphs(file.Design!, document.Form)
                : WithoutEditingGlyphs(document, WithoutLockedHandles(file, DesignGeometry.Glyphs(file.Design!, document.Form, document.Selection, document.PrimarySelection)));
            // The inheritance glyphs under the selection's: every inherited control has one, selected or not.
            // The design borders first, under everything: every borderless container has one.
            // (Not while the tab order is shown: its badges are then the only glyphs, as before.)
            Glyph[] glyphs = [.. document.ShowTabOrder ? [] : DesignGeometry.DesignBorderGlyphs(file.Design!, document.Form), .. DesignGeometry.InheritanceGlyphs(file.Design!, document.Form), .. selection, .. adorners];

            // The input adorners last: a designer that failed while the glyphs were built is replaced by now, and
            // sends none.
            // The selection and its primary's bounds, read together and after the designers heard: the bounds are
            // the primary's of this very selection.
            (IReadOnlyList<string> ids, string? primary) = document.SelectionNow;
            SelectionChangedParams selected = new(document.Id, ids, primary) { PrimaryBounds = PrimaryBounds(file.Design!, primary) };
            return ((IReadOnlyList<Glyph>)glyphs, (IReadOnlyList<InputAdornerInfo>)PublishInputAdorners(file, document), frame, popupChange, selected);
        }).ConfigureAwait(false);
        if (popups is not null)
        {
            await AnnouncePopupsAsync(document, popups).ConfigureAwait(false);
        }

        if (layer is not null && _session.Page.Hidden)
        {
            // A hidden page gets no layer. What it shows is then not what the document has, be it a layer
            // with adorners or the empty one that clears them: the layer counts as shown, so that the page gets
            // the one of that moment when it is shown again (viewport/set), or the empty one.
            await _ui.InvokeAsync(() => document.HasAdornerLayer = document.AdornerLayerStale = true).ConfigureAwait(false);
        }
        else if (layer is not null)
        {
            // The designers' adorners, above the surface (the client does not acknowledge this layer).
            await _session.Peer!.SendBinaryAsync(layer.Encode(), CancellationToken.None).ConfigureAwait(false);
        }

        await _session.NotifyAsync(RpcMethods.SelectionChanged, changed, CancellationToken.None).ConfigureAwait(false);
        await _session.NotifyAsync(RpcMethods.GlyphsUpdate, new GlyphsUpdateParams(document.Id, glyphs) { Adorners = inputAdorners.Count > 0 ? inputAdorners : null }, CancellationToken.None).ConfigureAwait(false);
        await _session.NotifyAsync(RpcMethods.CommandsChanged, new CommandsChangedParams(document.Id, CommandStates(document, file)), CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///  The primary selection's bounds for a host's status bar: a control's
    ///  Location in its parent and its Size, read through the properties the grid reads (so a child of a scrolled
    ///  container, or a property a designer shadows, has the value the grid shows); the root's Location is the
    ///  surface's origin; a strip's item's bounds in its strip. Null for what has no bounds (a component of the tray)
    ///  and when nothing is selected. UI thread.
    /// </summary>
    internal static DesignRect? PrimaryBounds(LoadedDesign design, string? primary)
    {
        switch (primary is null ? null : design.Find(primary))
        {
            case Control control:
                PropertyDescriptorCollection properties = TypeDescriptor.GetProperties(control);
                Point location = control == design.Root ? Point.Empty : Value(properties[nameof(Control.Location)]) is Point p ? p : control.Location;
                Size size = Value(properties[nameof(Control.Size)]) is Size s ? s : control.Size;
                return new DesignRect(location.X, location.Y, size.Width, size.Height);

                object? Value(PropertyDescriptor? property)
                {
                    try
                    {
                        return property?.GetValue(control);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        // A property that cannot be read (a vendor's control): the control's own value.
                        return null;
                    }
                }

            case ToolStripItem item:
                return new DesignRect(item.Bounds.X, item.Bounds.Y, item.Bounds.Width, item.Bounds.Height);
            default:
                return null;
        }
    }
}
