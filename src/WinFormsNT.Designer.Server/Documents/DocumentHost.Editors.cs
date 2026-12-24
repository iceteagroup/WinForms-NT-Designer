// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Windows.Forms.Platform;
using System.Windows.Forms.Platform.Headless;
using Microsoft.Extensions.Logging;
using WinFormsNT.Design;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;
using ProtocolGlyph = WinFormsNT.Designer.Protocol.Messages.Glyph;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  Property editors and adorners (Phase 6.3). An editor is a winforms-nt control from a design assembly, shown
///  as a document of its own (frames, and the only surfaces that take input: <c>input/pointer</c>, <c>input/key</c>);
///  committing writes the property as one transaction. Adorners are painted by their designers into the glyph layer, a
///  frame drawn above the surface.
/// </summary>
public sealed partial class DocumentHost
{
    /// <summary>Open editors: the editor document's id, the designed document it edits.</summary>
    private readonly Dictionary<int, int> _editors = [];

    /// <summary>The other components an editor's value is written to (a multiple selection), by editor.</summary>
    private readonly Dictionary<int, string[]> _editorAlso = [];

    private void RegisterEditors(RpcSession session)
    {
        session.Handle<PropertyOpenEditorParams, PropertyOpenEditorResult>(RpcMethods.PropertyOpenEditor, OpenEditorAsync);
        session.Handle<PointerInputParams, object>(RpcMethods.InputPointer, PointerAsync);
        session.Handle<KeyInputParams, object>(RpcMethods.InputKey, KeyAsync);
    }

    /// <summary>The editor a property names (<c>[Editor(..., typeof(PropertyEditor))]</c>), or null.</summary>
    internal static Type? EditorType(PropertyDescriptor property, Type componentType) => EditorCatalog.Vendor(property, componentType);

    private async ValueTask<PropertyOpenEditorResult?> OpenEditorAsync(PropertyOpenEditorParams? parameters, CancellationToken cancellationToken)
    {
        PropertyOpenEditorParams p = parameters!;
        (DesignDocument document, DesignerFile file) = Editable(p.DocumentId);
        // Several components (a multiple selection): the editor of a value goes to all of them, as in a property grid
        //; it edits the first one's value and its result is written to each.
        if (p.ComponentIds.Count == 0)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "An editor edits the property of a component.");
        }

        // A sub-property: a part's property is the part's own (a split container's Panel1.BackColor); another
        // is edited where it is (a button's FlatAppearance.BorderColor).
        if (p.Name.Contains('.', StringComparison.Ordinal))
        {
            (IReadOnlyList<string> ids, string name) = await _ui.InvokeAsync(() => Routed(file.Design!, p.ComponentIds, p.Name)).ConfigureAwait(false);
            p = p with { ComponentIds = ids, Name = name };
        }

        if (p.ComponentIds.Count > 1)
        {
            RefuseReadOnlyInherited(file, p.ComponentIds);
            bool several = await _ui.InvokeAsync(() =>
            {
                LoadedDesign design = file.Design!;
                IComponent[] components = [.. p.ComponentIds.Select(id => design.Find(id)).OfType<IComponent>()];
                return components.Length == p.ComponentIds.Count
                    && (p.Name.Contains(ExtenderSeparator, StringComparison.Ordinal)
                        ? components.All(c => ExtenderProperty(design, c, p.Name) is { } d && EditorKind(design, c, d) != Protocol.Messages.PropertyEditorKind.None)
                        : p.Name.Contains('.', StringComparison.Ordinal)
                        ? SubEditorKind(design, components, p.Name) != Protocol.Messages.PropertyEditorKind.None
                        : components.All(c => TypeDescriptor.GetProperties(c)[p.Name] is not null)
                            && EditsSeveral(design, components[0], TypeDescriptor.GetProperties(components[0])[p.Name]!));
            }).ConfigureAwait(false);
            if (!several)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{p.Name} is edited for one component at a time.");
            }

            return await OpenTypeEditorAsync(document, file, p.ComponentIds[0], p.Name, p.InOwner, p.DropDownWidth, [.. p.ComponentIds.Skip(1)]).ConfigureAwait(false);
        }

        // Both kinds of editor (a named PropertyEditor, a type's own) change the component: none on a read-only inherited one.
        RefuseReadOnlyInherited(file, p.ComponentIds);

        // Property Pages: a grid's is its Columns editor, as the usual DataGridViewComponentEditor; another
        // component's is its ComponentEditor.
        if (p.Name == PropertyPagesRow)
        {
            bool grid = await _ui.InvokeAsync(() => file.Design!.Find(p.ComponentIds[0]) is System.Windows.Forms.DataGridView).ConfigureAwait(false);
            return await OpenTypeEditorAsync(document, file, p.ComponentIds[0], grid ? "Columns" : PropertyPagesRow, p.InOwner).ConfigureAwait(false);
        }
        // No PropertyEditor named by attribute: winforms-nt's own editor of the type (a drop-down UITypeEditor).
        string componentId = p.ComponentIds[0];
        bool named = await _ui.InvokeAsync(() => file.Design!.Find(componentId) is { } c && TypeDescriptor.GetProperties(c)[p.Name] is { } d && EditorType(d, c.GetType()) is not null).ConfigureAwait(false);
        if (!named)
        {
            return await OpenTypeEditorAsync(document, file, componentId, p.Name, p.InOwner, p.DropDownWidth).ConfigureAwait(false);
        }

        ThemeKind theme = _session.Client!.Theme;
        Color background = SurfaceTheme.Background(theme);
        int editorId = _registry.NextId();
        RpcSession? viewer = p.InOwner ? null : RpcSession.RoutedFrom;
        DesignDocument editor = await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            IComponent component = design.Find(componentId) ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"No component named {componentId}.");
            PropertyDescriptor property = TypeDescriptor.GetProperties(component)[p.Name] ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{componentId} has no property {p.Name}.");
            Type type = EditorType(property, component.GetType()) ?? throw new RpcException(RpcErrorCodes.NotFound, $"{p.Name} has no editor.");
            PropertyEditorContext context = new(component, property,
                value => _ = EndEditorAsync(editorId, document.Id, componentId, property, value, committed: true),
                () => _ = EndEditorAsync(editorId, document.Id, componentId, property, null, committed: false));

            Control control;
            try
            {
                control = ((PropertyEditor)Activator.CreateInstance(type)!).CreateEditor(context);
            }
            catch (Exception ex)
            {
                // A failing editor is reported like a failing designer (fault isolation); the session goes on.
                throw new RpcException(RpcErrorCodes.InternalError, $"The editor {type.FullName} failed: {ex.GetBaseException().Message}");
            }

            EditorFrame frame = new() { ClientSize = control.Size };
            control.Location = Point.Empty;
            frame.Controls.Add(control);
            SurfaceTheme.ApplyToEditor(frame, theme);
            return DesignDocument.Open(_ui, editorId, $"editor:{componentId}.{p.Name}", frame, background, interactive: true);
        }).ConfigureAwait(false);

        Register(editor, viewer);
        lock (_open)
        {
            _editors[editorId] = document.Id;
        }

        DesignSize size = new(editor.RootBounds.Width, editor.RootBounds.Height);
        await ShownInOwnerAsync(p.InOwner, document.Id, editorId, size, componentId, p.Name).ConfigureAwait(false);
        return new PropertyOpenEditorResult(editorId, size);
    }

    /// <summary>An editor opened for the designer's page: that page shows it.</summary>
    private Task ShownInOwnerAsync(bool inOwner, int documentId, int editorId, DesignSize size, string componentId, string property, DialogContent? content = null)
        => inOwner ? _session.NotifyAsync(RpcMethods.EditorShown, new EditorShownParams(documentId, editorId, size, componentId, property) { Content = content?.Client, Resizable = content?.Resizable }, CancellationToken.None) : Task.CompletedTask;

    /// <summary>A dialog's client area in its surface, and whether its user may resize it.</summary>
    private sealed record DialogContent(DesignRect Client, bool Resizable);

    /// <summary>What a dialog is without its caption and border; null for an editor that is no dialog, or has ended.</summary>
    private async Task<DialogContent?> DialogContentAsync(DesignDocument editor)
        => !editor.IsDialog ? null : await _ui.InvokeAsync(() =>
        {
            Form form = editor.Form;
            if (form.IsDisposed)
            {
                return null;
            }

            Point client = form.PointToScreen(Point.Empty);
            return new DialogContent(new DesignRect(client.X - form.Left, client.Y - form.Top, form.ClientSize.Width, form.ClientSize.Height), IsResizable(form));
        }).ConfigureAwait(false);

    private static bool IsResizable(Form form) => form.FormBorderStyle is FormBorderStyle.Sizable or FormBorderStyle.SizableToolWindow;

    /// <summary>
    ///  <c>viewport/set</c> with <c>Fill</c>: a dialog its user may resize gets the client area <paramref name="area"/>
    ///  (its page's), and no size grip of its own: the page's window is what is resized. The page is told the new size
    ///  with the dialog's caption (<see cref="AnnounceEditorCaptionAsync"/>). UI thread.
    /// </summary>
    private static void FillPage(DesignDocument document, Size area)
    {
        Form form = document.Form;
        if (form.IsDisposed || !IsResizable(form) || area.Width <= 0 || area.Height <= 0)
        {
            return;
        }

        form.SizeGripStyle = SizeGripStyle.Hide;
        Rectangle bounds = document.Window.Bounds;
        Size least = form.MinimumSize;
        Size wanted = new(
            Math.Max(least.Width, area.Width + bounds.Width - form.ClientSize.Width),
            Math.Max(least.Height, area.Height + bounds.Height - form.ClientSize.Height));
        if (wanted != bounds.Size)
        {
            document.Window.Resize(new Rectangle(bounds.Location, wanted));
            UiThread.DoEvents();
        }
    }

    /// <summary>
    ///  <c>document/attach</c> of an editor's surface: <paramref name="viewer"/> shows it from here on, or this session
    ///  again. The editor goes on as it is; its frames start with a full one once the viewer has set its viewport.
    /// </summary>
    private async ValueTask<DocumentAttachResult?> AttachEditorAsync(int editorId, RpcSession viewer)
    {
        DesignDocument editor = EditorSurface(editorId);
        IRpcPeer peer = viewer.Peer ?? throw NotOpen(editorId);

        // Its popups' streams go to who showed it: they end, and the popups are announced to the viewer as new ones.
        await ClosePopupsAsync(editor).ConfigureAwait(false);
        Streaming.FrameStreamer streamer = new((uint)editorId, editor.Pixels, peer, _options.FrameCompression, _logger, viewer.Page);
        streamer.Acknowledged += t => FrameAcknowledged?.Invoke(t);
        Streaming.FrameStreamer? before = null;
        int documentId = 0;
        lock (_open)
        {
            if (_open.TryGetValue(editorId, out var entry) && _editors.TryGetValue(editorId, out documentId))
            {
                before = entry.Streamer;
                _open[editorId] = (editor, streamer);
                _registry.RemoveEditorView(editorId);
                _viewers.Remove(editorId);
                if (viewer != _session)
                {
                    _viewers[editorId] = viewer;
                    _registry.AddEditorView(editorId, _session, viewer, streamer.Acknowledge);
                }
            }
        }

        if (before is null)
        {
            // It ended meanwhile.
            streamer.Dispose();
            throw NotOpen(editorId);
        }

        before.Dispose();
        if (await _ui.InvokeAsync(() => SyncPopups(editor, tooltips: true)).ConfigureAwait(false) is { } popups)
        {
            await AnnouncePopupsAsync(editor, popups).ConfigureAwait(false);
        }

        _logger.LogInformation("Editor {DocumentId} is shown by session {SessionId}.", editorId, viewer.SessionId);

        DialogContent? content = await DialogContentAsync(editor).ConfigureAwait(false);

        // "editor:<component>.<property>".
        string[] edited = editor.Path["editor:".Length..].Split('.', 2);
        return new DocumentAttachResult(editor.Path, [])
        {
            Editor = new EditorShownParams(documentId, editorId, new DesignSize(editor.RootBounds.Width, editor.RootBounds.Height), edited[0], edited.ElementAtOrDefault(1) ?? string.Empty)
            {
                Content = content?.Client,
                Resizable = content?.Resizable,
            },
        };
    }

    /// <summary>Ends an editor: closes its surface, writes a committed value (one transaction), tells the client.</summary>
    private async Task EndEditorAsync(int editorId, int documentId, string componentId, PropertyDescriptor property, object? value, bool committed)
    {
        // The editor called from its own input handling: finish that first.
        await Task.Yield();
        (DesignDocument Document, Streaming.FrameStreamer Streamer)? entry;
        lock (_open)
        {
            if (!_editors.Remove(editorId))
            {
                return;
            }

            entry = _open.TryGetValue(editorId, out var e) ? e : null;
            _open.Remove(editorId);
        }

        string[] also;
        lock (_open)
        {
            also = _editorAlso.Remove(editorId, out string[]? others) ? others : [];
        }

        string[] targets = [componentId, .. also];
        string? path;
        lock (_open)
        {
            path = _editorPaths.Remove(editorId, out string? edited) ? edited : null;
        }

        if (entry is { } open)
        {
            await CloseEntryAsync(open).ConfigureAwait(false);
        }

        // What came from outside while its dialog was open goes first: the value is written into the text as it is now.
        if (!await ReleaseHeldAsync(documentId, componentId).ConfigureAwait(false) && committed)
        {
            committed = false;
            await ReportAsync(documentId, [new Diagnostic(DiagnosticSeverity.Warning, DesignUi.Code, $"{componentId} was removed outside the designer while its {property.Name} editor was open: nothing was written.")]).ConfigureAwait(false);
        }

        // The document became read-only while the editor was open (a debug session began): its value is not written.
        if (committed && Find(documentId)?.Document.ReadOnlyReason is not null)
        {
            committed = false;
        }

        if (committed)
        {
            if (path is not null)
            {
                // A sub-property's editor: written as the grid sets the sub-property.
                committed = await SubValueChangedAsync(documentId, targets, path, value).ConfigureAwait(false);
            }
            else if (value is ImageChoice image)
            {
                try
                {
                    await EditAsync(documentId, f => ImageChange(f, componentId, property, image), CancellationToken.None).ConfigureAwait(false);
                }
                catch (RpcException ex)
                {
                    // Refused (a language that only shows the default language's image; a .resx element the
                    // designer does not edit): nothing was written; the editor closes as not committed and the
                    // reason is among the document's messages.
                    committed = false;
                    await ReportAsync(documentId, [new Diagnostic(DiagnosticSeverity.Warning, DesignUi.Code, ex.Message) { ComponentId = componentId }]).ConfigureAwait(false);
                }
            }
            else if (value is ImageIndexChoice index)
            {
                // As a value set in the grid (a Localizable form's .resx, an inherited component's base value).
                await EditAsync(documentId, f => PropertyChange(f, [componentId], $"Set {property.Name}", (_, component) => ImageIndexEditor.Set(component, property.Name, index)), CancellationToken.None).ConfigureAwait(false);
            }
            else if (value is ImageListImages imageList)
            {
                await EditAsync(documentId, f => ImageListChange(f, componentId, imageList), CancellationToken.None).ConfigureAwait(false);
            }
            else if (value is TableStylesChange styles)
            {
                committed = await TableStylesChangedAsync(documentId, componentId, styles).ConfigureAwait(false);
            }
            else if (value is PropertyPagesChange pages)
            {
                // What the component's Property Pages changed, as the grid writes values, in one undo step.
                await EditAsync(documentId, f => f.Apply("Property Pages", editor =>
                {
                    foreach ((string changed, string? code) in pages.Changes)
                    {
                        if (code is null)
                        {
                            editor.ResetProperty(componentId, changed);
                        }
                        else
                        {
                            editor.SetProperty(componentId, changed, code);
                        }
                    }
                }), CancellationToken.None).ConfigureAwait(false);
            }
            else if (value is SettingsBindings settingsBindings)
            {
                // The Application Settings dialog: the bindings and the settings it created, in one undo step.
                await EditAsync(documentId, f => SettingsBindingsChange(f, componentId, settingsBindings), CancellationToken.None).ConfigureAwait(false);
            }
            else if (value is AdvancedBindings advanced)
            {
                await EditAsync(documentId, f => AdvancedBindingsChange(f, componentId, advanced), CancellationToken.None).ConfigureAwait(false);
            }
            else if (value is BindingChoice binding)
            {
                await EditAsync(documentId, f => BindingChange(f, componentId, binding, f.Design?.Find(componentId) is IBindableComponent c ? c.DataBindings[binding.Property] : null), CancellationToken.None).ConfigureAwait(false);
            }
            else if (value is DataSourceChoice.AddNew or NewDataSource)
            {
                // Told first: the page takes the closed editor away, and what follows opens a dialog or takes a build.
                await _session.NotifyAsync(RpcMethods.EditorClosed, new EditorClosedParams(documentId, editorId, value is NewDataSource), CancellationToken.None).ConfigureAwait(false);
                // Not on the UI thread, where this may still be: the wizard's dialog runs its loop there.
                await Task.Run(() => value is NewDataSource added ? AddDataSourceAsync(documentId, componentId, property, added) : OpenDataSourceWizardAsync(documentId, componentId)).ConfigureAwait(false);
                return;
            }
            else if (value is DataSourceChoice source)
            {
                await EditAsync(documentId, f => DataSourceChange(f, componentId, property, source), CancellationToken.None).ConfigureAwait(false);
            }
            else if (value is "" && property.Name is "DisplayMember" or "ValueMember" or "DataMember" or "DataPropertyName")
            {
                // A member picker's "(none)": back to the default (nothing written).
                await EditAsync(documentId, f => f.Apply($"Edit {property.Name}", editor => editor.ResetProperty(componentId, property.Name)), CancellationToken.None).ConfigureAwait(false);
            }
            else if (value is CollectionRefusal refusal)
            {
                committed = false;
                await RefuseCollectionAsync(documentId, componentId, refusal.Message).ConfigureAwait(false);
            }
            else if (value is ListViewContents contents)
            {
                await EditAsync(documentId, f => f.Apply($"Edit {property.Name}", editor => contents.Apply(editor, componentId)), CancellationToken.None).ConfigureAwait(false);
            }
            else if (value is CollectionItems items)
            {
                // An inherited collection: the editor may have left more in the live collection than is written
                // (the base's items moved, a change on a private item), so a change that writes nothing still loads
                // the design again, and then nothing was committed.
                string? before = items.AddedOnly ? Find(documentId)?.Document.File?.Editor.Text : null;
                await EditAsync(documentId, f => f.Apply($"Edit {property.Name}", editor => items.Apply(editor, componentId, property.Name)), CancellationToken.None, diverged: items.AddedOnly ? () => true : null).ConfigureAwait(false);
                if (items.AddedOnly && string.Equals(before, Find(documentId)?.Document.File?.Editor.Text, StringComparison.Ordinal))
                {
                    committed = false;
                }

                await ReportAsync(documentId, [.. items.Warnings.Select(w => new Diagnostic(DiagnosticSeverity.Warning, DesignUi.Code, w) { ComponentId = componentId })]).ConfigureAwait(false);

                if (items.Skipped.Count > 0)
                {
                    // What could not be written is said, not dropped in silence: the next load will not have it.
                    await ReportAsync(documentId, [new Diagnostic(DiagnosticSeverity.Warning, DesignUi.Code,
                        $"{property.Name} of {componentId}: {string.Join(", ", items.Skipped)} cannot be written as code (no converter describes the value) and {(items.Skipped.Count == 1 ? "is" : "are")} not kept.") { ComponentId = componentId }]).ConfigureAwait(false);
                }
            }
            else if (value is null && !property.IsReadOnly)
            {
                // No value (a Nullable's "(none)", an object's emptied text): set as the grid sets a value, so the
                // statement goes when that is the property's default, or its base class's, and a Localizable
                // form's value is taken from its .resx; "= null" is written only where null is not the default.
                await EditAsync(documentId, f => PropertyChange(f, targets, $"Edit {property.Name}", (_, component) =>
                {
                    PropertyDescriptor live = TypeDescriptor.GetProperties(component)[property.Name] ?? property;
                    live.SetValue(component, null);
                    return (live.Name, null);
                }), CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                // To each component of the selection, one undo step; a cell style as a local with its
                // properties, as Visual Studio writes it.
                await EditAsync(documentId, f => f.Apply($"Edit {property.Name}", editor =>
                {
                    foreach (string target in targets)
                    {
                        WriteValue(editor, target, property.Name, value);
                    }
                }), CancellationToken.None).ConfigureAwait(false);
            }
        }

        await _session.NotifyAsync(RpcMethods.EditorClosed, new EditorClosedParams(documentId, editorId, committed), CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>What a sub-property's editor chose, set as the grid sets it; false when it could not be written (said as a problem of the document).</summary>
    private async Task<bool> SubValueChangedAsync(int documentId, string[] targets, string path, object? value)
    {
        if (Find(documentId)?.Document.File is not { } file)
        {
            return false;
        }

        try
        {
            if (path.Contains(ExtenderSeparator, StringComparison.Ordinal))
            {
                // An extender property's (a tool tip): written as its row sets it.
                System.Text.Json.JsonElement written = System.Text.Json.JsonSerializer.SerializeToElement(value is string or null ? value as string : TypeDescriptor.GetConverter(value).ConvertToInvariantString(value));
                await EditAsync(documentId, f => ExtenderChange(f, targets, path, written), CancellationToken.None).ConfigureAwait(false);
                return true;
            }

            await SetValueAsync(documentId, file, targets, path, (_, _, _) => value, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            await ReportAsync(documentId, [new Diagnostic(DiagnosticSeverity.Warning, DesignUi.Code, $"{path} of {targets[0]} was not set: {ex.Message}") { ComponentId = targets[0] }]).ConfigureAwait(false);
            return false;
        }
    }

    /// <summary>
    ///  A collection editor left an inherited component's collection in a state this form's file cannot hold (the base
    ///  class's items removed, reordered or changed): nothing is written, the design is loaded again from the
    ///  unchanged source (the editor changed the live collection in place), and the reason is a problem of the document
    ///  (the dialog is closed and there is no request to answer).
    /// </summary>
    private async Task RefuseCollectionAsync(int documentId, string componentId, string message)
    {
        try
        {
            await EditAsync(documentId, _ => throw new RpcException(RpcErrorCodes.InvalidParams, message), CancellationToken.None, diverged: () => true).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning("An inherited collection of {Component} was not written (document {DocumentId}): {Reason}", componentId, documentId, ex.Message);
        }

        await ReportAsync(documentId, [new Diagnostic(DiagnosticSeverity.Warning, DesignUi.Code, message) { ComponentId = componentId }]).ConfigureAwait(false);
    }

    ///  Writes what the Column and Row Styles dialog left: the table is changed through
    ///  <see cref="WinFormsNT.Design.Designers.TableTracks"/> inside one recorded change, so the tracks, their styles,
    ///  the controls deleted with a track and the cells and spans of the others are one transaction, as a
    ///  track's menu writes them (<see cref="DesignerChange"/>). False when it could not be written: nothing is
    ///  changed then (the design is loaded again from the source), and the editor closes as not committed.
    /// </summary>
    private async Task<bool> TableStylesChangedAsync(int documentId, string componentId, TableStylesChange styles)
    {
        DesignerRun run = new();
        try
        {
            await EditAsync(documentId, file => DesignerChange(file, "Edit Rows and Columns", run, design =>
            {
                TableLayoutPanel table = design.Find(componentId) as TableLayoutPanel ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"No table layout panel named {componentId}.");

                // Before the designer's code is called: a refusal here has changed nothing and needs no reload.
                styles.Check(table, componentId);
                return (table, _ =>
                {
                    styles.Apply(table);
                    return true;
                });
            }, stylesMustBeWritten: true), CancellationToken.None, diverged: () => run.Diverged).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The dialog is closed already and there is no request to answer: the reason is a problem of the document.
            _logger.LogWarning(ex, "The rows and columns of {Component} could not be written (document {DocumentId}).", componentId, documentId);
            await ReportAsync(documentId, [new Diagnostic(DiagnosticSeverity.Warning, DesignUi.Code, ex is RpcException ? ex.Message : $"The rows and columns of {componentId} could not be written: {ex.GetBaseException().Message}") { ComponentId = componentId }]).ConfigureAwait(false);
            return false;
        }
        finally
        {
            await ReportAsync(documentId, run.Messages).ConfigureAwait(false);
        }
    }

    /// <summary>The id of the drag adorners that stand for the caption of an editor's own window.</summary>
    internal const string CaptionAdornerId = "caption";

    /// <summary>How far down a window its caption is looked for, in design units.</summary>
    private const int CaptionSearchHeight = 96;

    /// <summary>
    ///  How many rows from the top are asked before a window is taken to have no caption: a caption begins under the
    ///  frame's border and its resize edge, a few units down.
    /// </summary>
    private const int CaptionSearchStart = 24;

    /// <summary>
    ///  How far apart the points are that say whether a row answers as the row above it did; a row that does not is
    ///  asked point by point.
    /// </summary>
    private const int CaptionSearchStep = 4;

    /// <summary>
    ///  The parts of a window that move it, as winforms-nt answers a platform that moves its windows
    ///  (<see cref="DesignWindow.HitTest"/>): the caption a form draws itself, without its buttons and its icon, as
    ///  rectangles of the surface in design units. None for a window without a caption (a drop-down editor's frame).
    ///  Asked row by row, so nothing of the theme's metrics is assumed: every point of the first row and of each row
    ///  that differs from the one above it at one of the points <see cref="CaptionSearchStep"/> apart (a caption is a
    ///  few bands of equal rows: its edge, the rows of its buttons); rows with the same parts are one rectangle. So a
    ///  part as narrow as the gap between two caption buttons of the classic theme is found. UI thread.
    /// </summary>
    internal static IReadOnlyList<Rectangle> CaptionRegions(DesignWindow window)
    {
        Size size = window.Bounds.Size;
        int height = Math.Min(size.Height, CaptionSearchHeight);
        List<Rectangle> regions = [];
        List<(int Start, int End)> open = [];
        bool[]? sampledAbove = null;
        int openFrom = 0;
        bool found = false;
        for (int y = 0; y < height; y++)
        {
            bool Caption(int x) => window.HitTest(new Point(x, y)) == PlatformHitTest.Caption;

            bool[] sampled = new bool[(size.Width + CaptionSearchStep - 1) / CaptionSearchStep];
            for (int i = 0; i < sampled.Length; i++)
            {
                sampled[i] = Caption(i * CaptionSearchStep);
            }

            if (sampledAbove is null || !sampled.AsSpan().SequenceEqual(sampledAbove))
            {
                // Not as the row above: this row's parts, point by point.
                List<(int Start, int End)> runs = [];
                int start = -1;
                for (int x = 0; x <= size.Width; x++)
                {
                    bool caption = x < size.Width && (x % CaptionSearchStep == 0 ? sampled[x / CaptionSearchStep] : Caption(x));
                    if (caption && start < 0)
                    {
                        start = x;
                    }
                    else if (!caption && start >= 0)
                    {
                        runs.Add((start, x));
                        start = -1;
                    }
                }

                if (!runs.SequenceEqual(open))
                {
                    regions.AddRange(open.Select(r => new Rectangle(r.Start, openFrom, r.End - r.Start, y - openFrom)));
                    open = runs;
                    openFrom = y;
                }
            }

            sampledAbove = sampled;
            if (open.Count > 0)
            {
                found = true;
            }
            else if (found || y >= CaptionSearchStart)
            {
                // Below the caption: the client area, where a control may answer for itself; that is not looked at.
                // Or no caption this far down: the window has none.
                return regions;
            }
        }

        regions.AddRange(open.Select(r => new Rectangle(r.Start, openFrom, r.End - r.Start, height - openFrom)));
        return regions;
    }

    /// <summary>
    ///  The bare surface of a dialog that has no caption (a borderless form): what none of its visible controls
    ///  covers, as rectangles of the window in design units. Such a dialog is moved by a press there, as borderless
    ///  windows are; its own buttons and Escape close it. UI thread.
    /// </summary>
    internal static IReadOnlyList<Rectangle> BareRegions(Form form, DesignWindow window)
    {
        Size size = window.Bounds.Size;
        Rectangle all = new(Point.Empty, size);

        // The controls' bounds on the window's surface (the client area starts where the frame ends).
        Point client = form.PointToScreen(Point.Empty);
        Point origin = new(client.X - form.Location.X, client.Y - form.Location.Y);
        List<Rectangle> covered = [.. form.Controls.Cast<Control>().Where(c => c.Visible)
            .Select(c => Rectangle.Intersect(all, new Rectangle(origin.X + c.Left, origin.Y + c.Top, c.Width, c.Height)))
            .Where(r => r.Width > 0 && r.Height > 0)];
        int[] rows = [.. covered.SelectMany(r => new[] { r.Top, r.Bottom }).Append(0).Append(size.Height).Distinct().Order()];
        List<Rectangle> regions = [];
        for (int i = 0; i + 1 < rows.Length; i++)
        {
            // Between two rows where a control begins or ends, the same controls cover every row.
            int top = rows[i], bottom = rows[i + 1], x = 0;
            foreach (Rectangle r in covered.Where(r => r.Top <= top && r.Bottom >= bottom).OrderBy(r => r.Left))
            {
                if (r.Left > x)
                {
                    regions.Add(Rectangle.FromLTRB(x, top, r.Left, bottom));
                }

                x = Math.Max(x, r.Right);
            }

            if (x < size.Width)
            {
                regions.Add(Rectangle.FromLTRB(x, top, size.Width, bottom));
            }
        }

        return regions;
    }

    /// <summary>
    ///  Tells whoever shows an editor that it is a dialog, and what moves it: the caption of its own window,
    ///  or for a dialog without one its bare surface, as drag adorners of the editor's surface that move freely
    ///  (<c>glyphs/update</c> with the editor's id; protocol 19's input adorners, as the editor's popups are D-301's
    ///  popup surfaces). The notification itself says that the surface is a dialog (a form another loop shows,
    ///  whatever the editor's style is): it is sent for every dialog, with no adorners when nothing moves it, and
    ///  never for a drop-down or a vendor's editor control. The page moves the editor in itself: the window stays
    ///  where it is on the server, so nothing is sent back when the drag ends. With
    ///  <paramref name="onlyWhenChanged"/> (after an input) nothing is told unless the dialog's size or window state
    ///  is no longer what was told (its own maximize button): then the new size is told first
    ///  (<c>surface/sizeChanged</c> with the editor's id), and the parts that move it are looked for again.
    /// </summary>
    private async Task AnnounceEditorCaptionAsync(DesignDocument document, bool onlyWhenChanged = false)
    {
        if (ChromeViewer(document) is not { } viewer)
        {
            return;
        }

        try
        {
            EditorChrome? chrome = await _ui.InvokeAsync(() => LookAtChrome(document, viewer.Area, onlyWhenChanged)).ConfigureAwait(false);
            await TellChromeAsync(document, viewer.Target, chrome).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The editor closed meanwhile: it is not moved, that is all.
            _logger.LogDebug(ex, "The caption of editor {DocumentId} could not be looked at.", document.Id);
        }
    }

    /// <summary>What whoever shows a dialog is told of its window: what moves it, its size, and whether that size is new.</summary>
    private sealed record EditorChrome(IReadOnlyList<Rectangle> Regions, Size Size, bool Resized);

    /// <summary>
    ///  Who shows a dialog editor, and the design area a maximized dialog fills: that of the page of the designed
    ///  document when that page shows the dialog; a dialog shown by another view (a panel alone in a page) has no
    ///  such area and keeps its size. Null for a surface that is not an open dialog editor.
    /// </summary>
    private (RpcSession Target, Size? Area)? ChromeViewer(DesignDocument document)
    {
        lock (_open)
        {
            if (!document.IsDialog || !_editors.TryGetValue(document.Id, out int designedId) || !_open.ContainsKey(document.Id))
            {
                return null;
            }

            RpcSession target = _viewers.GetValueOrDefault(document.Id, _session);
            return (target, target == _session && _open.TryGetValue(designedId, out var designed) ? designed.Document.ViewSize : null);
        }
    }

    /// <summary>
    ///  Looks at a dialog's window: null when it is gone, or with <paramref name="onlyWhenChanged"/> when its size and
    ///  window state are what was told. A state that changed is acted on first, as a window manager does (the
    ///  headless platform keeps the state it is given and no more): a dialog maximized is given
    ///  <paramref name="area"/>, one restored its bounds back, and its own layout follows. UI thread.
    /// </summary>
    private static EditorChrome? LookAtChrome(DesignDocument document, Size? area, bool onlyWhenChanged)
    {
        Form form = document.Form;
        if (form.IsDisposed)
        {
            return null;
        }

        (Size Size, FormWindowState State)? told = document.ChromeTold;
        DesignWindow window = document.Window;
        if (onlyWhenChanged && told == (window.Bounds.Size, form.WindowState))
        {
            return null;
        }

        if (told is { } last && last.State != form.WindowState)
        {
            if (form.WindowState == FormWindowState.Maximized && area is { Width: > 0, Height: > 0 } fill)
            {
                document.RestoreBounds ??= window.Bounds;
                Size least = form.MinimumSize;
                window.Resize(new Rectangle(window.Bounds.Location, new Size(Math.Max(fill.Width, least.Width), Math.Max(fill.Height, least.Height))));
                UiThread.DoEvents();
            }
            else if (form.WindowState == FormWindowState.Normal && document.RestoreBounds is { } restored)
            {
                document.RestoreBounds = null;
                window.Resize(restored);
                UiThread.DoEvents();
            }

            if (form.IsDisposed)
            {
                return null;
            }
        }

        (Size Size, FormWindowState State) now = (window.Bounds.Size, form.WindowState);
        document.ChromeTold = now;
        IReadOnlyList<Rectangle> regions = form.FormBorderStyle == FormBorderStyle.None ? [] : CaptionRegions(window);
        return new EditorChrome(regions.Count > 0 ? regions : BareRegions(form, window), now.Size, told is { } before && before.Size != now.Size);
    }

    /// <summary>Tells whoever shows a dialog what <see cref="LookAtChrome"/> found; nothing for null.</summary>
    private async Task TellChromeAsync(DesignDocument document, RpcSession target, EditorChrome? chrome)
    {
        if (chrome is null || target.Peer is null)
        {
            return;
        }

        try
        {
            if (chrome.Resized)
            {
                await target.NotifyAsync(RpcMethods.SurfaceSizeChanged, new SurfaceSizeChangedParams(document.Id, chrome.Size.Width, chrome.Size.Height), CancellationToken.None).ConfigureAwait(false);
            }

            // "editor:<component>.<property>": the component the editor edits.
            string path = document.Path;
            int dot = path.IndexOf('.', StringComparison.Ordinal);
            string componentId = path.StartsWith("editor:", StringComparison.Ordinal) && dot > 7 ? path[7..dot] : string.Empty;
            List<InputAdornerInfo> adorners = [.. chrome.Regions.Select((r, i) => new InputAdornerInfo(
                $"{CaptionAdornerId}:{i}", componentId, InputAdornerKind.Drag, new DesignRect(r.X, r.Y, r.Width, r.Height), InputAdornerCursor.Default, InputAdornerLook.None, HasMenu: false)
            {
                Drag = new InputAdornerDrag(InputAdornerAxis.Both),
            })];
            await target.NotifyAsync(RpcMethods.GlyphsUpdate, new GlyphsUpdateParams(document.Id, []) { Adorners = adorners }, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The session that shows the editor is gone: nobody is left to move it.
            _logger.LogDebug(ex, "The caption of editor {DocumentId} could not be told.", document.Id);
        }
    }

    /// <summary>
    ///  An input of an editor with a look at its dialog's window once it is given and its messages have run (///  a maximize button acts through them), in the input's own turn on the UI thread: an input that changes neither the size nor the state costs a comparison and is
    ///  answered when it was before; one that does (the dialog's own maximize or restore button) is told before it
    ///  is answered.
    /// </summary>
    private async Task EditorInputWithChromeAsync(DesignDocument editor, Func<(PopupChange? Earlier, bool Give)> prepare, Action deliver, bool look)
    {
        (RpcSession Target, Size? Area)? viewer = look ? ChromeViewer(editor) : null;
        EditorChrome? chrome = null;
        await EditorInputAsync(editor, prepare, deliver, viewer is not { } shown ? null : () =>
        {
            try
            {
                chrome = LookAtChrome(editor, shown.Area, onlyWhenChanged: true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogDebug(ex, "The window of editor {DocumentId} could not be looked at after an input.", editor.Id);
            }
        }).ConfigureAwait(false);
        if (viewer is { } told)
        {
            await TellChromeAsync(editor, told.Target, Volatile.Read(ref chrome)).ConfigureAwait(false);
        }
    }

    /// <summary>An editor surface; designed surfaces take no input.</summary>
    private DesignDocument EditorSurface(int documentId)
    {
        lock (_open)
        {
            if (!_editors.ContainsKey(documentId) || !_open.TryGetValue(documentId, out var entry))
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"Document {documentId} takes no input: only editor surfaces do.");
            }

            return entry.Document;
        }
    }

    /// <summary>
    ///  After an input of an editor surface: what its controls opened or closed over it (a combo box's list)
    ///  is told to whoever shows the editor. Nothing when the input ended the editor.
    /// </summary>
    private async Task AnnounceEditorPopupsAsync(DesignDocument editor, params PopupChange?[] changes)
    {
        foreach (PopupChange? change in changes)
        {
            if (change is not null)
            {
                await AnnouncePopupsAsync(editor, change).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///  Whether a press at <paramref name="at"/> (the editor's surface) was made on something else than is there now
    ///: winforms-nt's popups are the process's, so a list is closed by a press in another editor, by
    ///  code or by a timer, and the page draws it until it has applied the <c>surface/popups</c> that says so. Such a
    ///  press was meant for the list; given to the editor it would click what the list covered (OK, Delete). The page
    ///  says with each pointer event which change of the popups it had applied (<paramref name="shown"/>): the press is
    ///  swallowed exactly when that is older than the change that removed or moved the popup under the point, or that
    ///  put one there. A tooltip takes no press and hides none. UI thread, after the look before the press.
    /// </summary>
    private static bool OnAStalePopup(DesignDocument editor, DesignPoint at, long shown)
    {
        static bool In(DesignRect r, DesignPoint p) => p.X >= r.X && p.Y >= r.Y && p.X < r.X + r.Width && p.Y < r.Y + r.Height;

        if (shown >= editor.PopupsVersion)
        {
            return false;
        }

        // Only what the press is on counts: a popup the page showed that is gone or elsewhere now, or one it did not
        // show yet. A press on a list that is as the page shows it is given, whatever else changed.
        SurfacePopup[] told = [.. editor.PopupsAt(shown).Where(p => p.Tooltip != true)];
        SurfacePopup[] now = [.. editor.PopupsSent.Where(p => p.Tooltip != true)];
        return told.Any(t => In(t.Bounds, at) && !now.Contains(t))
            || now.Any(a => In(a.Bounds, at) && !told.Any(t => t.SurfaceId == a.SurfaceId));
    }

    /// <summary>The popups of an editor surface as they are now, unless the editor's form is gone (its windows went with it). UI thread.</summary>
    private PopupChange? SyncEditorPopups(DesignDocument editor, bool pump = true)
    {
        bool open;
        lock (_open)
        {
            open = _open.ContainsKey(editor.Id);
        }

        if (!open || editor.Form.IsDisposed)
        {
            return null;
        }

        // A list just opened is rendered at the editor's scale before its pixels are taken, so that its first frame is
        // of that scale (on a dense screen it would be shown small for a moment otherwise). The messages may run here:
        // this is the end of an input's own run, not a notification in the middle of a change.
        bool scaled = false;
        foreach (DesignWindow window in PopupWindows(_ui.Platform.Windows, editor.Window, tooltips: true))
        {
            float wanted = PopupScale(window.Bounds.Size, editor.Window.Scale);
            if (window.Scale != wanted)
            {
                window.SetScale(wanted);
                scaled = true;
            }
        }

        // Not before an input is given (pump false): nothing else may run between the look and the input.
        if (scaled && pump)
        {
            UiThread.DoEvents();
        }

        return SyncPopups(editor, tooltips: true);
    }

    /// <summary>
    ///  Runs an input of an editor surface on the UI thread and tells whoever shows the editor of the popups it
    ///  opened or closed, before the input is answered. <paramref name="prepare"/> looks before the input is given
    ///  (what it found changed, and whether the input is given at all); <paramref name="deliver"/> gives it.
    ///  <para>
    ///  An input may not return: the property grid of a collection editor shows the list of a value in a loop of
    ///  its own, which ends when the list closes. The session's requests are answered one at a time, so
    ///  an input that waited for that would keep the click that closes the list from ever being read. A probe queued
    ///  behind the input finds it: when the UI thread takes the probe while the input has not been given through, a
    ///  loop inside the input is running the thread's messages; the probe looks at the popups there, and the input
    ///  is answered. What the input does when it returns at last is announced then, with nobody waiting.
    ///  </para>
    /// </summary>
    private async Task EditorInputAsync(DesignDocument editor, Func<(PopupChange? Earlier, bool Give)> prepare, Action deliver, Action? settled = null)
    {
        TaskCompletionSource<(PopupChange? Earlier, PopupChange? After)> answered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // These are the UI thread's.
        bool prepared = false, given = false, inALoop = false, earlierTold = false;
        PopupChange? earlier = null;
        Task whole = _ui.InvokeAsync(() =>
        {
            PopupChange? after = null;
            _editorInputs++;
            try
            {
                // What this input opens is placed in the part of the page that shows this editor.
                UseVisibleArea(editor);
                (earlier, bool give) = prepare();
                prepared = true;
                if (give)
                {
                    try
                    {
                        deliver();
                    }
                    finally
                    {
                        given = true;
                    }

                    UiThread.DoEvents();
                    after = SyncEditorPopups(editor);

                    // What the input did is done (its messages have run): the caller's look at the result.
                    settled?.Invoke();
                }

                given = true;
            }
            finally
            {
                given = true;
                if (!inALoop)
                {
                    EditorInputEnded();
                }
            }

            if (!answered.TrySetResult((earlier, after)))
            {
                // Answered from inside the input's loop already: what is left to tell has nobody waiting for it.
                foreach (PopupChange change in new[] { earlierTold ? null : earlier, after }.OfType<PopupChange>())
                {
                    _ = AnnounceQuietlyAsync(editor, change);
                }
            }
        });
        _ = whole.ContinueWith(t =>
        {
            if (!answered.TrySetException(t.Exception!.InnerExceptions))
            {
                // Answered from inside its loop long ago: the failure has no request to go to.
                _logger.LogWarning(t.Exception, "An input of editor {DocumentId} failed after it was answered.", editor.Id);
            }
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        _ui.Post(() =>
        {
            // Not while the input is prepared (nothing runs the thread's messages there), nor once it is given.
            if (!prepared || given || answered.Task.IsCompleted)
            {
                return;
            }

            // The input is still being given and the thread takes its messages: a loop inside it. The popups are
            // looked at while this still counts as an input running (the look may run the messages for a list on a
            // dense screen, and a look queued by that must not announce beside this one); from then on the editors'
            // popups are looked at as when no input runs, and the keys held with this input are let go.
            PopupChange? inside = null;
            try
            {
                inside = SyncEditorPopups(editor);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // The request is answered whatever the look did: unanswered, it would hold every request behind it.
                _logger.LogWarning(ex, "The popups of editor {DocumentId} could not be looked at from inside an input's loop.", editor.Id);
            }
            finally
            {
                inALoop = true;
                _ui.Platform.HeldModifiers = Keys.None;
                earlierTold = true;
                answered.TrySetResult((earlier, inside));
                EditorInputEnded();
            }
        });
        (PopupChange? first, PopupChange? second) = await answered.Task.ConfigureAwait(false);
        await AnnounceEditorPopupsAsync(editor, first, second).ConfigureAwait(false);
    }

    private async ValueTask<object?> PointerAsync(PointerInputParams? parameters, CancellationToken cancellationToken)
    {
        PointerInputParams p = parameters!;
        DesignDocument editor = EditorSurface(p.DocumentId);
        MouseButtons button = p.Button switch
        {
            PointerButton.Right => MouseButtons.Right,
            PointerButton.Middle => MouseButtons.Middle,
            _ => MouseButtons.Left,
        };
        // The keys held with the pointer: Ctrl and Shift add to a list's selection (the tracks of the Column and
        // Row Styles dialog). They are the platform's for the time of this event only
        // (DesignPlatform.HeldModifiers).
        Keys held = (p.Modifiers.Ctrl || p.Modifiers.Meta ? Keys.Control : 0) | (p.Modifiers.Shift ? Keys.Shift : 0) | (p.Modifiers.Alt ? Keys.Alt : 0);
        // A click may have been on the dialog's own maximize or restore button.
        await EditorInputWithChromeAsync(editor, Prepare, Deliver, look: p.Kind is PointerEventKind.Down or PointerEventKind.Up).ConfigureAwait(false);
        return null;

        (PopupChange?, bool) Prepare()
        {
            if (p.Kind == PointerEventKind.Down)
            {
                // The popups as they are before the press: the client pressed on what it showed. A press on a popup
                // that is no longer that is not given to anything.
                // What the page showed: the change it says it had applied, else the last one found before this look.
                long shown = p.PopupsVersion ?? editor.PopupsVersion;
                PopupChange? earlier = SyncEditorPopups(editor, pump: false);
                editor.PointerSwallowed = OnAStalePopup(editor, p.Position, shown);
                if (editor.PointerSwallowed)
                {
                    editor.PointerWindow = null;
                }

                return (earlier, !editor.PointerSwallowed);
            }

            if (editor.PointerSwallowed && p.Kind is not (PointerEventKind.Wheel or PointerEventKind.Leave))
            {
                // The moves and the release of a press that was not given.
                editor.PointerSwallowed = p.Kind != PointerEventKind.Up;
                return (null, false);
            }

            return (null, true);
        }

        void Deliver()
        {
            if (p.Kind == PointerEventKind.Leave)
            {
                // The pointer left the editor and everything over it: its windows are told, so that what
                // follows the pointer ends (a tooltip, the highlight of a button or of a menu's entry).
                foreach (DesignWindow over in PopupWindows(_ui.Platform.Windows, editor.Window).Prepend(editor.Window))
                {
                    over.Inner.Sink.OnMouseLeave();
                }

                return;
            }

            // The event is for the popup under the pointer (a combo box's open list), else for the editor's window.
            (DesignWindow target, Point at) = PointerTarget(editor, new Point((int)Math.Floor(p.Position.X), (int)Math.Floor(p.Position.Y)), p.Kind);
            HeadlessWindow window = target.Inner;
            int x = at.X, y = at.Y;

            // Held for the event itself only, and put back before anything else runs: the messages run after it
            // (DoEvents: other requests' work, timers) are not part of this click.
            DesignPlatform platform = _ui.Platform;
            Keys before = platform.HeldModifiers;
            platform.HeldModifiers = held;
            try
            {
                switch (p.Kind)
                {
                    case PointerEventKind.Down:
                        window.MouseDown(x, y, button, Math.Max(1, p.ClickCount));
                        break;
                    case PointerEventKind.Up:
                        window.MouseUp(x, y, button);
                        break;
                    case PointerEventKind.Wheel:
                        window.Wheel(x, y, (int)-p.DeltaY, (int)p.DeltaX);
                        break;
                    default:
                        window.MouseMove(x, y);
                        break;
                }
            }
            finally
            {
                platform.HeldModifiers = before;
            }
        }
    }

    private async ValueTask<object?> KeyAsync(KeyInputParams? parameters, CancellationToken cancellationToken)
    {
        KeyInputParams p = parameters!;

        // A key's release is given to nothing, so it is not refused either: the page sends the release of every key
        // it sent the press of, also of the key that ended the editor (Enter on a dialog's OK, Escape), and that
        // release may come after the editor is gone. Whether it does is a race with the dialog's end.
        if (p.Kind != KeyEventKind.Down)
        {
            return null;
        }

        DesignDocument editor = EditorSurface(p.DocumentId);

        // The keys are the editor's window's, or, while the editor has a dialog of its own open over it (D-437's
        // overlays: a message box, the Font dialog of a collection editor's grid), that modal dialog's, the one opened
        // last: winforms-nt gives them to an open popup that takes the keyboard (a menu, the property grid's
        // list of values), and a combo box handles its open list's keys itself.
        HeadlessWindow window = await _ui.InvokeAsync(() => KeyWindow(editor).Inner).ConfigureAwait(false);
        await EditorInputWithChromeAsync(editor, () => (null, true), () =>
        {
            if (p.Key.Length == 1 && !p.Modifiers.Ctrl && !p.Modifiers.Alt && !p.Modifiers.Meta)
            {
                window.Type(p.Key);
            }
            else if (KeyOf(p.Key) is { } key)
            {
                Keys modifiers = (p.Modifiers.Ctrl || p.Modifiers.Meta ? Keys.Control : 0) | (p.Modifiers.Shift ? Keys.Shift : 0) | (p.Modifiers.Alt ? Keys.Alt : 0);
                window.KeyPress(key | modifiers);
            }
        }, look: true).ConfigureAwait(false);
        return null;
    }

    /// <summary>
    ///  The window an editor's keys go to: the modal dialog streamed over it that was opened last (an overlay of kind
    ///  <c>Owned</c>), else the editor's own window. UI thread.
    /// </summary>
    private DesignWindow KeyWindow(DesignDocument editor)
        => PopupWindows(_ui.Platform.Windows, editor.Window).LastOrDefault(w => w.Options.Kind == PlatformWindowKind.Owned) ?? editor.Window;

    /// <summary>A browser key name (<c>KeyboardEvent.key</c>) as winforms-nt keys, for keys that type no text.</summary>
    private static Keys? KeyOf(string key) => key switch
    {
        "Enter" => Keys.Enter,
        "Escape" => Keys.Escape,
        "Backspace" => Keys.Back,
        "Tab" => Keys.Tab,
        "Delete" => Keys.Delete,
        "ArrowLeft" => Keys.Left,
        "ArrowRight" => Keys.Right,
        "ArrowUp" => Keys.Up,
        "ArrowDown" => Keys.Down,
        "Home" => Keys.Home,
        "End" => Keys.End,
        // A list's pages, and the key that opens and closes a combo box's list (winforms-nt handles all three).
        "PageUp" => Keys.PageUp,
        "PageDown" => Keys.PageDown,
        "F4" => Keys.F4,
        " " => Keys.Space,
        _ => key.Length == 1 && char.IsAsciiLetterOrDigit(key[0]) ? (Keys)char.ToUpperInvariant(key[0]) : null,
    };

    /// <summary>The adorners of the designed controls, on the surface (design units), with their designers' painting.</summary>
    private static List<(string Id, Rectangle Bounds, Adorner Adorner)> Adorners(LoadedDesign design, Form host)
    {
        List<(string, Rectangle, Adorner)> adorners = [];
        foreach (IComponent component in design.Container.Components)
        {
            if (component is not Control control || !control.Visible || DesignGeometry.Name(design, component) is not { } id)
            {
                continue;
            }

            Rectangle bounds = DesignGeometry.Bounds(control, host);
            IReadOnlyList<Adorner> list = ComponentDesigners.Call<ControlDesigner, IReadOnlyList<Adorner>>(design, control, d => [.. d.Adorners]);
            for (int i = 0; i < list.Count; i++)
            {
                Rectangle r = ComponentDesigners.Call<ControlDesigner, Rectangle>(design, control, _ => list[i].Bounds);
                adorners.Add((id, new Rectangle(bounds.X + r.X, bounds.Y + r.Y, r.Width, r.Height), list[i]));
            }
        }

        return adorners;
    }

    /// <summary>The adorners' glyphs (geometry for the client), and the glyph layer they are painted in.</summary>
    private static (IReadOnlyList<ProtocolGlyph> Glyphs, Frame? Layer) AdornerLayer(LoadedDesign design, DesignDocument document)
    {
        List<(string Id, Rectangle Bounds, Adorner Adorner)> adorners = Adorners(design, document.Form);
        List<ProtocolGlyph> glyphs = [.. adorners.Select((a, i) => new ProtocolGlyph($"{a.Id}:adorner{i}", GlyphKind.Adorner, new DesignRect(a.Bounds.X, a.Bounds.Y, a.Bounds.Width, a.Bounds.Height), "default", a.Id, false))];
        if (adorners.Count == 0)
        {
            // Nothing to paint: clear what the client shows, once (a layer with no rectangles).
            bool shown = document.HasAdornerLayer;
            document.HasAdornerLayer = false;
            return (glyphs, shown ? new Frame(FrameFlags.GlyphLayer, (uint)document.Id, 0, document.Window.Scale, 0, 0, 0, 0, FrameCompression.None, []) : null);
        }

        document.HasAdornerLayer = true;

        // The layer covers the root's window at the surface's scale; transparent where no adorner paints.
        float scale = document.Window.Scale;
        Size size = new((int)Math.Ceiling(document.RootBounds.Width * scale), (int)Math.Ceiling(document.RootBounds.Height * scale));
        using Bitmap layer = new(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(layer))
        {
            g.ScaleTransform(scale, scale);
            foreach ((_, Rectangle bounds, Adorner adorner) in adorners)
            {
                System.Drawing.Drawing2D.GraphicsState state = g.Save();
                g.TranslateTransform(bounds.X, bounds.Y);
                g.SetClip(new Rectangle(Point.Empty, bounds.Size));
                try
                {
                    adorner.Paint(g);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // A failing adorner paints nothing (its designer's other glyphs stay).
                }

                g.Restore(state);
            }
        }

        byte[] rgba = new byte[size.Width * size.Height * 4];
        BitmapData data = layer.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < size.Height; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + (y * data.Stride), rgba, y * size.Width * 4, size.Width * 4);
            }
        }
        finally
        {
            layer.UnlockBits(data);
        }

        // Mostly transparent: LZ4 makes it small.
        Core.Rendering.SurfacePixels.SwapRedBlue(rgba);
        return (glyphs, new Frame(FrameFlags.GlyphLayer, (uint)document.Id, 0, scale, 0, 0, size.Width, size.Height, FrameCompression.Lz4, [new FrameRect(0, 0, size.Width, size.Height, Streaming.FrameCompressor.Compress(rgba))]));
    }

    /// <summary>The frame of an editor surface: borderless, at the origin, activated (it takes input).</summary>
    private sealed class EditorFrame : Form
    {
        public EditorFrame()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Location = Point.Empty;
        }
    }
}
