// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using System.Windows.Forms.Design;
using Microsoft.Extensions.Logging;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.DataSources;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  winforms-nt's own <see cref="UITypeEditor"/>s in the streamed popup (Phase 7.3): the property's editor from
///  <see cref="TypeDescriptor"/> (the color editor for a <see cref="Color"/>) edits the value with an
///  <see cref="IWindowsFormsEditorService"/> of the server. Its drop-down control is an editor surface (the same
///  <c>property/openEditor</c> and <c>editor/closed</c> as a <c>PropertyEditor</c>'s); <c>EditValue</c> runs on the UI
///  thread in a nested message loop, which also runs the input sent to the surface, until the editor closes the drop-down
///  or the client cancels (<c>document/close</c>).
/// </summary>
public sealed partial class DocumentHost
{
    /// <summary>The drop-downs open, by editor document id (to cancel them).</summary>
    private readonly Dictionary<int, TypeEditorService> _typeEditors = [];

    /// <summary>
    ///  The property's <see cref="UITypeEditor"/> (a drop-down, or a modal one whose dialog is streamed), or null: what
    ///  the <see cref="EditorCatalog"/> resolves for it.
    /// </summary>
    internal static UITypeEditor? DropDownEditor(ITypeDescriptorContext context, PropertyDescriptor property)
        => EditorCatalog.Resolve(context, property).Editor;

    /// <summary>Opens a property's drop-down editor; returns once its control is shown (EditValue goes on in its loop).</summary>
    private async Task<PropertyOpenEditorResult> OpenTypeEditorAsync(DesignDocument document, DesignerFile file, string componentId, string name, bool inOwner = false, int? dropDownWidth = null, string[]? also = null)
    {
        ThemeKind theme = _session.Client!.Theme;
        Color background = SurfaceTheme.Background(theme);
        int editorId = _registry.NextId();
        RpcSession? viewer = inOwner ? null : RpcSession.RoutedFrom; // an attached view (a tool window): the editor shows there
        // The editor's surface once shown; null when its dialog opened as a window of the system instead, whose
        // handle is then nativeHandle (0 where the platform has none).
        TaskCompletionSource<DesignDocument?> shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        long nativeHandle = 0;
        if (also is { Length: > 0 })
        {
            lock (_open)
            {
                _editorAlso[editorId] = also;
            }
        }
        string? baseNote = null;
        _ = _ui.InvokeAsync(() =>
        {
            TypeEditorService? service = null;
            PropertyDescriptor? property = null;
            try
            {
                LoadedDesign design = file.Design!;
                IComponent component = Component(design, componentId);
                // A binding's row of (DataBindings) (DB.3): the binding picker of that property.
                string? bound = name.StartsWith(BindingPrefix, StringComparison.Ordinal) ? name[BindingPrefix.Length..] : null;
                // (ApplicationSettings)'s (PropertyBinding): the Application Settings dialog.
                bool settingsDialog = name == SettingsPrefix + PropertyBindingRow;
                // Property Pages: the component's ComponentEditor; the context names its Name.
                bool pagesDialog = name == PropertyPagesRow;
                // "Add New Data Source..." of a DataSource list: the wizard.
                bool dataSourceWizard = name == DataSourceWizardRow;
                bool special = settingsDialog || pagesDialog || dataSourceWizard;
                // A sub-property's editor: its value is read where it is (the button's FlatAppearance).
                object owner = component;
                if (!special && bound is null && name.Contains(ExtenderSeparator, StringComparison.Ordinal))
                {
                    // An extender property's editor: a tool tip's multi-line text.
                    property = ExtenderProperty(design, component, name) ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{componentId} has no property {name}.");
                    lock (_open)
                    {
                        _editorPaths[editorId] = name;
                    }
                }
                else if (!special && bound is null && name.Contains('.', StringComparison.Ordinal))
                {
                    if (SubEditorKind(design, [component], name) == PropertyEditorKind.None)
                    {
                        throw new RpcException(RpcErrorCodes.NotFound, $"{name} has no editor.");
                    }

                    PathStep last = Steps(design, component, name)[^1];
                    (property, owner) = (last.Property, last.Owner);
                    lock (_open)
                    {
                        _editorPaths[editorId] = name;
                    }
                }
                else
                {
                    property = TypeDescriptor.GetProperties(component)[dataSourceWizard ? "DataSource" : pagesDialog ? "Name" : settingsDialog || bound == AdvancedRow ? "DataBindings" : bound ?? name] ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{componentId} has no property {name}.");
                }

                if (bound is null && !special && InheritedCollectionRefusal(design, component, property) is { } inheritedRefusal)
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, $"{name} of {componentId} is a collection inherited from the base class: {inheritedRefusal} Edit it in the base class.");
                }

                ITypeDescriptorContext context = Context(design, component, property);
                UITypeEditor editor = pagesDialog
                    ? new PropertyPagesEditor(ComponentEditorOf(component) ?? throw new RpcException(RpcErrorCodes.NotFound, $"{componentId} has no Property Pages."))
                    : settingsDialog
                    ? SettingsEditor(component, componentId)
                    : dataSourceWizard
                    ? DataSourceWizard(file, design, componentId)
                    : bound == AdvancedRow
                    ? (component is IBindableComponent bindable ? new AdvancedBindingEditor(bindable, [.. BindableProperties(component).Select(p => p.Name)], ListInstances(design, component), ProjectDataSourceTypes()) : throw new RpcException(RpcErrorCodes.InvalidParams, $"{componentId} has no data bindings."))
                    : bound is not null
                    ? (component is IBindableComponent ? new BindingPickerEditor(bound, ListInstances(design, component), ProjectDataSourceTypes(), file.Editor.Code.ClassName) : throw new RpcException(RpcErrorCodes.InvalidParams, $"{componentId} has no data bindings."))
                    : DropDownEditor(context, property) ?? throw new RpcException(RpcErrorCodes.NotFound, $"{name} has no editor.");
                if (editor is DataSourceEditor)
                {
                    // The form's list instances (not the component itself) and the project's types.
                    editor = new DataSourceEditor(ListInstances(design, component), ProjectDataSourceTypes(), ProjectDataSets(), file.Editor.Code.ClassName);
                }

                if (editor is ImageListImagesEditor && component is ImageList imageList)
                {
                    editor = new ImageListImagesEditor(file, ImageListImagesEditor.Current(file, componentId, imageList));
                }

                if (editor is ImageResourceEditor)
                {
                    // The chooser for this form: its .resx key and what the code assigns now.
                    string key = component == design.Root ? "$this" : componentId;
                    editor = new ImageResourceEditor(file, key, CurrentImage(file, component == design.Root ? file.Editor.Code.ClassName : componentId, property.Name, property.GetValue(component) is not null));
                }

                // A Localizable form's table takes its rows, columns and cells from the .resx: what the dialog
                // does could not be written, so it does not open.
                if (editor is TableStylesEditor && TableInResx(file, componentId) && LocalizedKey(file, componentId) is { } localized)
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, ResxData.Names(file.ResxText).Contains(localized + ".LayoutSettings")
                        ? $"{componentId} keeps its rows, columns and cells in the form's .resx ({localized}.LayoutSettings; the form is Localizable): they cannot be edited here yet."
                        : $"{componentId} takes its layout from the form's .resx (the form is Localizable): its rows and columns cannot be edited here yet.");
                }

                service = new TypeEditorService(context, control =>
                {
                    // A drop-down is streamed under its row of the grid, also while native dialogs are on.
                    using IDisposable streamed = _ui.Platform.StreamedScope();
                    // As wide as the grid's value column when that is wider, as a property grid makes a drop-down; the
                    // editor's pickers stretch with it. A sane bound keeps a bad width from making a huge surface.
                    if (dropDownWidth is int width && width > control.Width && width <= 2000)
                    {
                        control.Width = width;
                    }

                    EditorFrame frame = new() { ClientSize = control.Size };
                    control.Location = Point.Empty;
                    frame.Controls.Add(control);
                    SurfaceTheme.ApplyToEditor(frame, theme);
                    DesignDocument surface = DesignDocument.Open(_ui, editorId, $"editor:{componentId}.{name}", frame, background, interactive: true);
                    Register(surface, viewer);
                    lock (_open)
                    {
                        _editors[editorId] = document.Id;
                        _typeEditors[editorId] = service!;
                    }

                    shown.TrySetResult(surface);
                });

                // A modal editor shows a dialog itself (the font editor's FontDialog.ShowDialog): its window becomes the
                // surface. Work posted to the UI thread runs in the dialog's own loop, after the dialog is shown.
                void OnCreated(DesignWindow window)
                {
                    if (shown.Task.IsCompleted)
                    {
                        return;
                    }

                    // The window exists before ShowDialog registers its form: try again every 10 ms (for up to 10 seconds).
                    int attempts = 0;
                    void TryAttach()
                    {
                        if (shown.Task.IsCompleted)
                        {
                            return;
                        }

                        if (Application.OpenForms.Cast<Form>().LastOrDefault(f => f.Modal && !f.IsDisposed) is not { } dialog)
                        {
                            if (++attempts < 1000)
                            {
                                _ = Task.Delay(10).ContinueWith(_ => _ui.InvokeAsync(TryAttach), TaskScheduler.Default);
                            }

                            return;
                        }

                        // In the IDE's theme, with what it shows (dialogs it owns); the designed forms keep theirs.
                        SurfaceTheme.ApplyToEditor(dialog, theme);
                        DesignDocument surface = DesignDocument.Attach(editorId, $"editor:{componentId}.{name}", dialog, window, background);
                        // A dialog it shows (an Open dialog) is streamed over it.
                        window.HostsDialogs = true;
                        Register(surface, viewer);
                        service!.Dialog = dialog;
                        lock (_open)
                        {
                            _editors[editorId] = document.Id;
                            _typeEditors[editorId] = service;
                            document.DialogOpen = true;
                        }

                        shown.TrySetResult(surface);
                    }

                    _ = _ui.InvokeAsync(TryAttach);
                }

                // With native dialogs on the dialog gets a window of the system: nothing is streamed. The editor is
                // registered as for a streamed dialog, so that document/close (Cancel) and editor/closed work alike.
                void OnNativeCreated(System.Windows.Forms.Platform.IPlatformWindow window)
                {
                    if (shown.Task.IsCompleted)
                    {
                        return;
                    }

                    int attempts = 0;
                    void TryAttachNative()
                    {
                        if (shown.Task.IsCompleted)
                        {
                            return;
                        }

                        if (Application.OpenForms.Cast<Form>().LastOrDefault(f => f.Modal && !f.IsDisposed) is not { } dialog)
                        {
                            if (++attempts < 1000)
                            {
                                _ = Task.Delay(10).ContinueWith(_ => _ui.InvokeAsync(TryAttachNative), TaskScheduler.Default);
                            }

                            return;
                        }

                        CenterOnScreen(dialog);
                        Interlocked.Exchange(ref nativeHandle, window.NativeHandle);
                        service!.Dialog = dialog;
                        lock (_open)
                        {
                            _editors[editorId] = document.Id;
                            _typeEditors[editorId] = service;
                            document.DialogOpen = true;
                        }

                        shown.TrySetResult(null);
                    }

                    _ = _ui.InvokeAsync(TryAttachNative);
                }

                // The Advanced dialog edits every binding: it has no value of its own (null), and returns what it changed.
                object? original = special || bound == AdvancedRow || editor is ImageListImagesEditor or TableStylesEditor ? null : bound is not null ? ((IBindableComponent)component).DataBindings[bound] : property.GetValue(owner);

                // A collection the property cannot replace (a list box's Items) is edited in place: compare its items.
                // So is a list of plain objects, also one that could be replaced.
                bool ofPlain = !special && EditorCatalog.IsPlainList(property.PropertyType);
                if (ofPlain && original is null && bound is null)
                {
                    // Nothing to add items to, and no statement the designer could write would create the list.
                    throw new RpcException(RpcErrorCodes.InvalidParams, $"{name} of {componentId} is null: the control gives it no list to edit. A list of this kind is created by the control (in its constructor) and filled here.");
                }

                object?[]? itemsBefore = (property.IsReadOnly || ofPlain) && original is IEnumerable previous and not string ? [.. previous.Cast<object?>()] : null;
                bool ofControls = itemsBefore is not null && IsControlCollection(property.PropertyType);
                bool ofComponents = itemsBefore is not null && (IsComponentCollection(property.PropertyType) || ofControls);

                // Values edited in place (a tree node's or a list view item's text): the items' code before, to see a
                // change the items' identity does not show.
                string?[]? codesBefore = itemsBefore is not null && !ofComponents ? [.. itemsBefore.Select(ItemCode)] : null;

                // An inherited component's collection: the base class's items stay and as they are; the others
                // are this form's, and only those are written. Values are compared by their state too (a tree node
                // keeps its identity when the dialog changes its text or its children).
                IReadOnlyList<object?>? baseItems = itemsBefore is not null && bound is null ? design.BaseItems(component, property.Name) : null;
                string?[]? baseStates = baseItems is not null && !ofComponents ? [.. baseItems.Select(ItemState)] : null;

                // A tree of values (TreeView.Nodes): written as Visual Studio writes it, every node a local with its
                // properties (its Name), not only its constructor call. Not on an inherited tree (the base's nodes stay).
                bool ofTree = itemsBefore is not null && !ofComponents && !ofPlain && baseItems is null && IsTreeCollection(property.PropertyType);
                string? treeBefore = ofTree ? TreeKey(TreeItems(itemsBefore!)) : null;
                if (baseItems is not null && WithoutBaseItems(itemsBefore!, baseItems, null) is null)
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, $"{name} of {componentId} no longer holds all the items the base class gives it (this form's code removes some): it cannot be edited here.");
                }

                // Said when the dialog opens: it shows the base's items like the others.
                if (baseItems is { Count: > 0 })
                {
                    baseNote = BeginsWith(itemsBefore!, baseItems)
                        ? $"The first {baseItems.Count} item{(baseItems.Count == 1 ? "" : "s")} of {name} of {componentId} {(baseItems.Count == 1 ? "is" : "are")} the base class's and cannot be changed here; items added after them are written in this form."
                        : $"{baseItems.Count} of the items of {name} of {componentId} are the base class's and cannot be changed here; the other items are written in this form.";
                }

                Dictionary<IComponent, List<(string Property, string Code)>> propertiesBefore = ofComponents
                    ? itemsBefore!.OfType<IComponent>().Where(c => c.Site is not null).ToDictionary(c => c, c => SerializedProperties(c))
                    : [];
                // Plain objects are written as locals: the local each has now, and what is written for it.
                IReadOnlyList<string?> localsBefore = ofPlain && itemsBefore is not null ? file.Editor.CollectionLocals(componentId, property.Name) : [];
                List<LocalItem> plainBefore = ofPlain && itemsBefore is not null ? PlainItems(itemsBefore, itemsBefore, localsBefore) : [];
                List<(object Item, PropertyDescriptor Property, object? Value)> plainValues = ofPlain && itemsBefore is not null ? PlainValues(itemsBefore) : [];

                // A list view's groups and its items go together: the groups are locals, which the items name.
                // Not on an inherited list view: there the base's groups and items stay the base's and this form adds
                // after them, the groups it adds written in place.
                ListView? grouped = design.InheritanceOf(component) == InheritanceLevel.NotInherited ? ListViewGroupsEditor.Grouped(component, property) : null;
                bool ofGroups = grouped is not null && property.Name == nameof(ListView.Groups);
                object?[] groupsBefore = grouped is null ? [] : [.. grouped.Groups.Cast<object?>()];
                IReadOnlyList<string?> groupLocals = grouped is null ? [] : file.Editor.CollectionLocals(componentId, nameof(ListView.Groups));
                List<LocalItem> groupItemsBefore = grouped is null ? [] : GroupItems(groupsBefore, groupsBefore, groupLocals);
                List<(string Code, int Group)> listItemsBefore = grouped is null ? [] : ListItems(grouped, groupsBefore);
                Dictionary<ListViewItem, ListViewGroup?> groupOf = ofGroups && !grouped!.VirtualMode ? grouped.Items.Cast<ListViewItem>().ToDictionary(i => i, i => i.Group) : [];
                if (ofGroups)
                {
                    plainValues = PlainValues(groupsBefore);
                }
                object? value;
                _ui.Platform.WindowCreated += OnCreated;
                _ui.Platform.NativeWindowCreated += OnNativeCreated;
                try
                {
                    using IDisposable scope = _ui.Platform.EditorScope();
                    value = editor.EditValue(context, service, original);
                }
                finally
                {
                    _ui.Platform.WindowCreated -= OnCreated;
                    _ui.Platform.NativeWindowCreated -= OnNativeCreated;
                }

                if (!shown.Task.IsCompleted)
                {
                    shown.TrySetException(new RpcException(RpcErrorCodes.InvalidParams, $"The editor of {name} showed nothing."));
                    return;
                }

                if (itemsBefore is not null)
                {
                    object?[] itemsAfter = value is IEnumerable after ? [.. after.Cast<object?>()] : itemsBefore;
                    bool changed = !service.Cancelled && (!itemsBefore.SequenceEqual(itemsAfter) || (codesBefore is not null && !codesBefore.SequenceEqual(itemsAfter.Select(ItemCode))));

                    // An inherited collection. A base item removed or changed: nothing of that can be written
                    // in this form's file, and the dialog changed the live collection in place, so the design is
                    // loaded again. The base's items all there but moved, or items put before them: the items that
                    // are not the base's are written (the user's work is kept), and the design, loaded again, shows
                    // the base's first: said as a warning.
                    List<object?>? ownItems = null;
                    IReadOnlyList<string> warnings = [];
                    if (baseItems is not null && !service.Cancelled)
                    {
                        ownItems = WithoutBaseItems(itemsAfter, baseItems, baseStates);
                        if (ownItems is null)
                        {
                            FinishTypeEditor(editorId, document.Id, componentId, property, new CollectionRefusal($"The base class's items cannot be removed or changed here: {name} of {componentId} is inherited, and this form can only add items to the base's. Nothing was changed; change the base's items in the base class."), committed: true);
                            return;
                        }

                        // A sorted control orders its items itself: there the base's are not first, and nothing is put back.
                        if (BeginsWith(itemsBefore, baseItems) && !BeginsWith(itemsAfter, baseItems) && !IsSorted(component))
                        {
                            warnings = [$"The base class's items of {name} of {componentId} stay first and in the base's order: the items added here were written, and come after them."];
                        }
                    }

                    if (ofComponents)
                    {
                        // Components (ListView.Columns, DataGridView.Columns): their own fields and sections, then the
                        // collection's AddRange of references. Properties changed in the dialog count too.
                        CollectionItems? items = service.Cancelled ? null : ComponentItems(design, property.PropertyType, itemsBefore, itemsAfter, propertiesBefore, ofControls ? componentId : null);
                        CollectionItems? result = items is not null && baseItems is not null ? AddedItems(design, items with { Warnings = warnings }, baseItems) : items;
                        FinishTypeEditor(editorId, document.Id, componentId, property, result, result is not null);
                        return;
                    }

                    if (grouped is not null && (ofGroups || groupsBefore.Length > 0 || grouped.Groups.Count > 0))
                    {
                        // Cancel leaves the groups as they were (as a list of plain objects), and the items in them.
                        bool cancelled = service.Cancelled || service.Dialog is { DialogResult: not DialogResult.OK };
                        if (cancelled && ofGroups)
                        {
                            RestorePlain(value, itemsBefore, plainValues);
                            foreach ((ListViewItem item, ListViewGroup? group) in groupOf.Where(g => !ReferenceEquals(g.Key.Group, g.Value)))
                            {
                                item.Group = group;
                            }
                        }

                        // What would be written now against what the source has: the groups (their locals, headers and
                        // properties, in order) and the items (each with its group).
                        object?[] groupsAfter = [.. grouped.Groups.Cast<object?>()];
                        List<LocalItem> groups = GroupItems(groupsAfter, groupsBefore, groupLocals);
                        List<(string Code, int Group)> listItems = ListItems(grouped, groupsAfter);
                        bool write = !cancelled && (ofGroups
                            ? !groupItemsBefore.Select(PlainKey).SequenceEqual(groups.Select(PlainKey))
                            : changed || !listItemsBefore.SequenceEqual(listItems));
                        ListViewContents? contents = write
                            ? new ListViewContents(groups, listItems, [.. groupLocals.OfType<string>().Except(groups.Select(g => g.Name).OfType<string>())], ofGroups)
                            : null;
                        FinishTypeEditor(editorId, document.Id, componentId, property, contents, contents is not null);
                        return;
                    }

                    if (ofPlain)
                    {
                        // The items in order, each with the local it had: changed when an item came, left, moved, or
                        // has another property value than before (the same objects are edited in the dialog).
                        // Cancel leaves the list as it was: the dialog's grid changed the items themselves, so what
                        // it changed is put back (a later edit would write it otherwise).
                        if (service.Cancelled || service.Dialog is { DialogResult: not DialogResult.OK })
                        {
                            RestorePlain(value, itemsBefore, plainValues);
                            FinishTypeEditor(editorId, document.Id, componentId, property, null, committed: false);
                            return;
                        }

                        List<string> skipped = [];
                        List<LocalItem> plainAfter = PlainItems(itemsAfter, itemsBefore, localsBefore, skipped);
                        bool plainChanged = !plainBefore.Select(PlainKey).SequenceEqual(plainAfter.Select(PlainKey));
                        FinishTypeEditor(editorId, document.Id, componentId, property, plainChanged ? PlainCollection(property.PropertyType, plainAfter) with { Skipped = skipped } : null, plainChanged);
                        return;
                    }

                    if (ofTree)
                    {
                        bool cancelled = service.Cancelled || service.Dialog is { DialogResult: not DialogResult.OK };
                        List<TreeLocal> tree = TreeItems(itemsAfter);
                        bool treeChanged = !cancelled && (changed || TreeKey(tree) != treeBefore);
                        FinishTypeEditor(editorId, document.Id, componentId, property, treeChanged
                            ? new CollectionItems([], CollectionElementType(property.PropertyType)) { Tree = tree, LocalBaseName = LocalBase(ItemType(property.PropertyType)) }
                            : null, treeChanged);
                        return;
                    }

                    FinishTypeEditor(editorId, document.Id, componentId, property, changed
                        ? new CollectionItems([.. (ownItems ?? [.. itemsAfter]).Select(CodeValueWriter.Write)], CollectionElementType(property.PropertyType)) { AddedOnly = baseItems is not null, Warnings = warnings }
                        : null, changed);
                    return;
                }

                // A modal editor's dialog that did not end with OK changed nothing, whatever value the editor returns:
                // the Font dialog returns the font it substituted for one not installed (Selawik on Linux) even
                // on Cancel, which would write that font.
                bool dialogCancelled = service.Dialog is { DialogResult: not DialogResult.OK };
                FinishTypeEditor(editorId, document.Id, componentId, property, dialogCancelled ? null : value, !service.Cancelled && !dialogCancelled && !Equals(value, original));
            }
            catch (Exception ex)
            {
                // A failing editor is reported (fault isolation); a surface already shown is closed.
                if (!shown.TrySetException(ex is RpcException ? ex : new RpcException(RpcErrorCodes.InternalError, $"The editor of {name} failed: {ex.GetBaseException().Message}")) && property is not null)
                {
                    FinishTypeEditor(editorId, document.Id, componentId, property, null, committed: false);
                }
            }
        });

        DesignDocument? surface = await shown.Task.ConfigureAwait(false);
        DesignSize size = surface is null ? new(0, 0) : new(surface.RootBounds.Width, surface.RootBounds.Height);
        DialogContent? content = surface is null ? null : await DialogContentAsync(surface).ConfigureAwait(false);
        // A native dialog is shown by the system: no page shows it.
        if (surface is not null)
        {
            await ShownInOwnerAsync(inOwner, document.Id, editorId, size, componentId, name, content).ConfigureAwait(false);
        }

        if (Volatile.Read(ref baseNote) is { } note)
        {
            await ReportAsync(document.Id, [new Diagnostic(DiagnosticSeverity.Info, DesignUi.Code, note) { ComponentId = componentId }]).ConfigureAwait(false);
        }

        long handle = Interlocked.Read(ref nativeHandle);
        return new PropertyOpenEditorResult(editorId, size, Native: surface is null, NativeHandle: surface is null && handle != 0 ? handle : null) { Content = content?.Client, Resizable = content?.Resizable };
    }

    /// <summary>
    ///  A native dialog placed over its owner, the designed form, whose window is headless: its place means
    ///  nothing on the real screens. The dialog goes to the middle of the working area of the screen it is on (the
    ///  primary one when none). Owning it by the IDE's window, and centering it there, is a later step.
    /// </summary>
    internal static void CenterOnScreen(Form dialog)
    {
        Rectangle area = Screen.FromRectangle(dialog.Bounds).WorkingArea;
        if (area.IsEmpty)
        {
            area = Screen.PrimaryScreen?.WorkingArea ?? area;
        }

        dialog.Location = new Point(area.X + Math.Max(0, (area.Width - dialog.Width) / 2), area.Y + Math.Max(0, (area.Height - dialog.Height) / 2));
    }

    /// <summary>What the code assigns to an image property now: a local resource, a project resource by name, or nothing.</summary>
    private static ImageChoice CurrentImage(DesignerFile file, string component, string property, bool hasValue)
    {
        string target = component == file.Editor.Code.ClassName ? "this" : component;
        DesignerStatement? assignment = file.Editor.Code.Statements.FirstOrDefault(s => s.Kind == StatementKind.Assign && s.Component == target && s.Member == property);
        string value = assignment?.Value?.ToString() ?? "";
        // A static property of the class of one of the project's resource files; else anything that reads
        // like a resource class's property (another assembly's Properties.Resources), which is kept by name.
        if (System.Text.RegularExpressions.Regex.Match(value, @"^(?:global::)?(?<class>[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*)\.(?<name>[A-Za-z_][A-Za-z0-9_]*)$") is { Success: true } named)
        {
            foreach ((string path, _, string? className) in file.ProjectResourceFiles())
            {
                if (className == named.Groups["class"].Value)
                {
                    return new ImageChoice.Project(named.Groups["name"].Value, null, path);
                }
            }
        }

        if (System.Text.RegularExpressions.Regex.Match(value, @"\.Properties\.Resources\.(?<name>[A-Za-z_][A-Za-z0-9_]*)$") is { Success: true } project)
        {
            // The project's own default file when it has no class to tell by (the class is written with the next
            // image chosen); with a class of another name, the code reads another assembly's resources.
            string? own = file.ProjectResourcesPath is { } path && file.ProjectText(path) is not null && file.ProjectText(ProjectResources.ClassPath(path)) is null ? path : null;
            return new ImageChoice.Project(project.Groups["name"].Value, null, own);
        }

        return assignment is not null || hasValue ? new ImageChoice.Local(null) : new ImageChoice.None();
    }

    /// <summary>
    ///  Writes an image chosen in the resource chooser, as one transaction: the property's code (a local resource
    ///  read with resources.GetObject, a project resource by name, or none), the form's .resx (the local image, or its
    ///  removal), and for an imported project image the project's resource file and its class.
    /// </summary>
    /// <summary>
    ///  Writes an ImageList's images: an <c>Images.Add</c> statement each, the bytes in the form's .resx as
    ///  <c>imageList1.Images0</c>... (a .resx is created when the form has none); the ImageStream and the previous images'
    ///  entries leave the .resx.
    /// </summary>
    private static TextEdit? ImageListChange(DesignerFile file, string componentId, ImageListImages images)
    {
        List<(string Key, string ResxName)> names = [.. images.Images.Select((e, i) => (e.Key, $"{componentId}.Images{i}"))];
        return file.Apply("Edit Images", editor => editor.SetImageListImages(componentId, names), resxChange: text =>
        {
            string resx = text ?? ResxMetadata.NewResx(file.Editor.Code.NewLine);
            foreach (string old in ResxData.Names(resx).Where(n => n == $"{componentId}.ImageStream" || n.StartsWith($"{componentId}.Images", StringComparison.Ordinal)).ToList())
            {
                resx = ResxData.SetValue(resx, old, null, null);
            }

            for (int i = 0; i < names.Count; i++)
            {
                resx = ResxData.SetImage(resx, names[i].ResxName, images.Images[i].Bytes);
            }

            return resx;
        });
    }

    /// <summary>The form's list instances a control can bind to (not the component itself), by name.</summary>
    private static List<(string Name, IComponent Component)> ListInstances(LoadedDesign design, IComponent component)
        => [.. design.Container.Components.Cast<IComponent>()
            .Where(c => !ReferenceEquals(c, component) && c != design.Root && DataSourceEditor.IsListInstance(c) && c.Site?.Name is not null)
            .Select(c => (c.Site!.Name!, c))];

    /// <summary>The project's types offered as data sources (its last build).</summary>
    private IReadOnlyList<Type> ProjectDataSourceTypes() => _project?.Current is { } loaded ? DataSourceEditor.DataSourceTypes(loaded.ProjectAssemblies()) : [];

    private IReadOnlyList<TypedDataSetType> ProjectDataSets() => _project?.Current is { } loaded ? TypedDataSetType.Of(loaded.ProjectAssemblies()) : [];

    /// <summary>
    ///  Writes the DataSource picker's choice (DB.2). On a BindingSource a project type is set as <c>typeof(T)</c>; on
    ///  another component it adds a BindingSource on it (named after the type, in
    ///  the components container, <c>DataSource = typeof(T)</c>) and binds the property to it, in one undo step. A table
    ///  of a typed DataSet also adds the DataSet and the table's adapter where the form does not have them.
    /// </summary>
    /// <param name="loading">The code that loads the list, added to the form with its Load handler (a new data source's).</param>
    /// <param name="fill">Whether a table of a typed DataSet is filled when the form loads, as Visual Studio does it.</param>
    private TextEdit? DataSourceChange(DesignerFile file, string componentId, PropertyDescriptor property, DataSourceChoice choice, LoadingCode? loading = null, bool fill = true)
    {
        // The components a table needs: the form's own, or new ones.
        List<NewComponent> added = [];
        string? dataSet = null;
        if (choice is DataSourceChoice.TypedTable typed)
        {
            string ComponentOf(Type type, bool initialize)
            {
                if (file.Design!.Container.Components.Cast<IComponent>().FirstOrDefault(c => c.GetType().FullName == type.FullName)?.Site?.Name is { } existing)
                {
                    return existing;
                }

                string name = NewName(file, Identifiers.Camel(type.Name));
                added.Add(new NewComponent(name, CodeValueWriter.TypeName(type), null, [], IsControl: false) { SupportsInitialize = initialize });
                return name;
            }

            dataSet = ComponentOf(typed.DataSet, initialize: true);
            int before = added.Count;
            if (typed.Adapter is { } adapterType && ComponentOf(adapterType, initialize: false) is { } adapter && added.Count > before && fill && CanLoad(file))
            {
                loading = LoadingCode.TableAdapter(typed.Table, adapter, dataSet);
            }
        }

        // A grid with no columns gets a column per member of its new source (DB.4), as Visual Studio generates them.
        object? source = choice switch
        {
            DataSourceChoice.Component c => file.Design?.Find(c.Name),
            DataSourceChoice.ProjectType p => p.Type,
            DataSourceChoice.TypedTable t => Activator.CreateInstance(t.TableType),
            _ => null,
        };
        CollectionItems? columns = source is not null && file.Design?.Find(componentId) is DataGridView { Columns.Count: 0 } ? GeneratedColumns(file, source) : null;
        bool onBindingSource = file.Design?.Find(componentId) is BindingSource;
        string? bindingSource = onBindingSource ? componentId : choice switch
        {
            DataSourceChoice.ProjectType p => BindingSourceName(file, p.Type),
            DataSourceChoice.TypedTable t => NewName(file, Identifiers.Camel(t.Table) + "BindingSource"),
            _ => null,
        };
        (string Name, string? DelegateType, Func<string, string> AddStub) handler = loading is null ? default : LoadHandler(file);
        return file.Apply($"Set {property.Name}", editor =>
        {
            if (columns is not null)
            {
                editor.SetProperty(componentId, "AutoGenerateColumns", "false");
                columns.Apply(editor, componentId, "Columns");
            }

            switch (choice)
            {
                case DataSourceChoice.None:
                    editor.ResetProperty(componentId, property.Name);
                    break;
                case DataSourceChoice.Component c:
                    editor.SetProperty(componentId, property.Name, $"this.{c.Name}");
                    break;
                case DataSourceChoice.ProjectType p when onBindingSource:
                    // A BindingSource takes the type itself, as Visual Studio sets it.
                    editor.SetProperty(componentId, property.Name, $"typeof({CodeValueWriter.TypeName(p.Type)})");
                    break;
                case DataSourceChoice.ProjectType p:
                    editor.AddComponent(new NewComponent(bindingSource!, "System.Windows.Forms.BindingSource", null, [("DataSource", $"typeof({CodeValueWriter.TypeName(p.Type)})")], "this.components", IsControl: false) { SupportsInitialize = true });
                    editor.SetProperty(componentId, property.Name, $"this.{bindingSource}");
                    break;
                case DataSourceChoice.TypedTable t:
                    foreach (NewComponent component in added)
                    {
                        editor.AddComponent(component);
                    }

                    if (onBindingSource)
                    {
                        editor.SetProperty(componentId, "DataMember", CodeValueWriter.Write(t.Table));
                        editor.SetProperty(componentId, property.Name, $"this.{dataSet}");
                        break;
                    }

                    editor.AddComponent(new NewComponent(bindingSource!, "System.Windows.Forms.BindingSource", null, [("DataMember", CodeValueWriter.Write(t.Table)), ("DataSource", $"this.{dataSet}")], "this.components", IsControl: false) { SupportsInitialize = true });
                    editor.SetProperty(componentId, property.Name, $"this.{bindingSource}");
                    break;
            }

            if (handler.DelegateType is not null)
            {
                editor.AddEventHandler(file.Editor.Code.ClassName, "Load", handler.DelegateType, handler.Name);
            }
        }, loading is null ? null : code => loading.AddTo(handler.AddStub(code), file.Editor.Code.ClassName, handler.Name, bindingSource!));
    }

    /// <summary>
    ///  The columns Visual Studio generates for a grid's source (DB.4): one per member, a check box column for a bool,
    ///  an image column for an image, a text box column otherwise; named <c>idDataGridViewTextBoxColumn</c>, with the
    ///  member as DataPropertyName and HeaderText. Null when the source has no members.
    /// </summary>
    internal static CollectionItems? GeneratedColumns(DesignerFile file, object source)
    {
        PropertyDescriptorCollection members;
        try
        {
            members = ListBindingHelper.GetListItemProperties(source);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }

        HashSet<string> used = [.. file.Editor.Code.DeclaredNames, file.Editor.Code.ClassName, "components"];
        List<NewComponent> added = [];
        foreach (PropertyDescriptor member in members.Cast<PropertyDescriptor>().Where(m => IsColumnValue(m.PropertyType)))
        {
            Type type = Nullable.GetUnderlyingType(member.PropertyType) ?? member.PropertyType;
            string columnType = type == typeof(bool) ? "CheckBox" : typeof(Image).IsAssignableFrom(type) ? "Image" : "TextBox";
            string baseName = char.ToLowerInvariant(member.Name[0]) + member.Name[1..] + "DataGridView" + columnType + "Column";
            string name = baseName;
            for (int n = 1; used.Contains(name); n++)
            {
                name = baseName + n;
            }

            used.Add(name);
            added.Add(new NewComponent(name, $"System.Windows.Forms.DataGridView{columnType}Column", null,
                [("DataPropertyName", CodeValueWriter.Write(member.Name)), ("HeaderText", CodeValueWriter.Write(member.DisplayName)), ("Name", CodeValueWriter.Write(name))], IsControl: false));
        }

        return added.Count == 0 ? null : new CollectionItems([.. added.Select(c => $"this.{c.Name}")], "System.Windows.Forms.DataGridViewColumn") { Added = added };
    }

    /// <summary>A new BindingSource's name, as Visual Studio names it: <c>customerBindingSource</c>, then <c>customerBindingSource1</c>...</summary>
    internal static string BindingSourceName(DesignerFile file, Type type)
        => NewName(file, char.ToLowerInvariant(type.Name[0]) + type.Name[1..] + "BindingSource");

    /// <summary>A name the form does not have yet: the one given, or with a number.</summary>
    private static string NewName(DesignerFile file, string baseName)
    {
        HashSet<string> used = [.. file.Editor.Code.DeclaredNames, file.Editor.Code.ClassName, "components"];
        if (!used.Contains(baseName))
        {
            return baseName;
        }

        for (int n = 1; ; n++)
        {
            if (!used.Contains(baseName + n))
            {
                return baseName + n;
            }
        }
    }

    private TextEdit? ImageChange(DesignerFile file, string componentId, PropertyDescriptor property, ImageChoice choice)
    {
        string root = file.Editor.Code.ClassName;
        string key = componentId == root ? "$this" : componentId;
        string resxName = $"{key}.{property.Name}";
        bool icon = property.PropertyType == typeof(Icon);
        string cast = CodeValueWriter.TypeName(property.PropertyType);
        List<(string Path, Func<string?, string?> Change)> project = [];
        string? projectClass = null;
        if (choice is ImageChoice.Project projectChoice)
        {
            // The file chosen: one of the project's, or the one this import creates (Resource1.resx, with its
            // class, as is usual creates one for a project without a resource file).
            string resources = projectChoice.File ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{projectChoice.Name} is not in a resource file of this project.");
            string classPath = ProjectResources.ClassPath(resources);
            string newLine = file.Editor.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            string? classText = file.ProjectText(classPath);
            string newClass = ProjectResources.NewClassName(ProjectResources.ProjectDirectory(file.DesignerPath) ?? Path.GetDirectoryName(resources)!, resources);
            projectClass = classText is null ? newClass : ProjectResources.ClassName(classText) ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{Path.GetFileName(classPath)} has no class: the resource file's class is needed.");
            if (projectChoice.Imported is { } bytes)
            {
                project.Add((resources, text => ResxData.SetImage(text ?? ResxMetadata.NewResx(newLine), projectChoice.Name, bytes, icon)));
                project.Add((classPath, text => ProjectResources.AddImageProperty(text ?? ProjectResources.NewClass(newClass, newLine), projectChoice.Name, icon ? "System.Drawing.Icon" : ResxData.ImagePropertyType(bytes))));
            }
            else if (classText is null)
            {
                // A resource file without its class (the IDE's generator never ran on it): the class is written with
                // the property of the image chosen.
                project.Add((classPath, text => ProjectResources.AddImageProperty(text ?? ProjectResources.NewClass(newClass, newLine), projectChoice.Name, icon ? "System.Drawing.Icon" : "System.Drawing.Image")));
            }
        }

        // A local image that is kept (no bytes) is one the form's .resx has: without it the statement would read a
        // resource that is not there.
        if (choice is ImageChoice.Local { Bytes: null } && (file.ResxText is null || !ResxData.ImageNames(file.ResxText).Contains(resxName)))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{property.Name} of {componentId} has no local image in the form's .resx: import one.");
        }

        // While a language is shown, a local image is that language's: it goes to the culture's file, and
        // the statement that reads it is the same for every language.
        if (file.Language is { } language && choice is ImageChoice.Local or ImageChoice.None)
        {
            // What the language shows without an entry of its own: its parents' files, then the neutral one.
            string?[] inherited = [.. CultureResx.Chain(language).Skip(1).Select(file.CultureText), file.ResxText];
            byte[]? given = inherited.Select(t => ResxData.GetBytes(t, resxName)).FirstOrDefault(b => b is not null);
            bool own = ResxData.AllNames(file.CultureText(language)).Contains(resxName);
            bool others = file.Languages.Any(c => !string.Equals(c, language, StringComparison.OrdinalIgnoreCase) && ResxData.AllNames(file.CultureText(c)).Contains(resxName));
            if (choice is ImageChoice.Local { Bytes: { } chosen })
            {
                string newLine = (file.ResxText ?? file.Editor.Text).Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
                return file.Apply($"Set {property.Name}", editor =>
                {
                    editor.EnsureResources();
                    editor.SetProperty(componentId, property.Name, $"(({cast})(resources.GetObject(\"{resxName}\")))");
                }, cultureChanges:
                [
                    // Only the differences: the image the rest of the chain gives has no element here.
                    (language, text => given is not null && given.AsSpan().SequenceEqual(chosen)
                        ? text is null ? null : ResxData.SetImage(text, resxName, null)
                        : ResxData.SetImage(text ?? ResxMetadata.NewResx(newLine), resxName, chosen, icon)),
                ]);
            }

            if (choice is ImageChoice.None && (own || given is not null))
            {
                if (!own)
                {
                    // A culture's file cannot say "no image" over the default language's.
                    throw new RpcException(RpcErrorCodes.InvalidParams, $"{language} shows the default language's {property.Name}: switch Language to (Default) to remove it.");
                }

                // The language's own image goes: it shows what its parents and the default language give again. The
                // statement stays while another file has an image for it to read.
                return file.Apply($"Set {property.Name}", editor =>
                {
                    if (given is null && !others)
                    {
                        editor.ResetProperty(componentId, property.Name);
                    }
                }, cultureChanges: [(language, text => text is null ? null : ResxData.SetImage(text, resxName, null))]);
            }

            // None where the language shows no image already, while another language has one: nothing changes (the
            // statement that reads it stays, for that language).
            if (choice is ImageChoice.None && others)
            {
                return null;
            }
        }

        return file.Apply($"Set {property.Name}", editor =>
        {
            switch (choice)
            {
                case ImageChoice.None:
                    editor.ResetProperty(componentId, property.Name);
                    break;
                case ImageChoice.Local:
                    editor.EnsureResources();
                    editor.SetProperty(componentId, property.Name, $"(({cast})(resources.GetObject(\"{resxName}\")))");
                    break;
                case ImageChoice.Project p:
                    editor.SetProperty(componentId, property.Name, $"global::{projectClass}.{p.Name}");
                    break;
            }
        }, resxChange: choice switch
        {
            // A local image goes in (or keeps its place); otherwise the form's .resx loses it.
            // A form without a .resx gets one, as a locked control's or a localizable value's first one does.
            ImageChoice.Local { Bytes: { } bytes } => text => ResxData.SetImage(text ?? ResxMetadata.NewResx(file.Editor.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n"), resxName, bytes, icon),
            ImageChoice.Local => null,
            _ when file.ResxText is not null && ResxData.ImageNames(file.ResxText).Contains(resxName) => text => ResxData.SetImage(text!, resxName, null),
            _ => null,
        }, projectChanges: project);
    }

    /// <summary>
    ///  What a collection editor left of an inherited component's collection cannot be written: the reason. The
    ///  editor changed the live collection in place, so the design is loaded again from the unchanged source.
    /// </summary>
    internal sealed record CollectionRefusal(string Message);

    /// <summary>Whether a collection begins with the base class's items, in their order.</summary>
    private static bool BeginsWith(object?[] items, IReadOnlyList<object?> baseItems)
        => items.Length >= baseItems.Count && items.Take(baseItems.Count).SequenceEqual(baseItems);

    /// <summary>An item as code, or null when it has none (compared before and after an editor).</summary>
    private static string? ItemCode(object? item)
    {
        try
        {
            return CodeValueWriter.Write(item);
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Whether a control orders its items itself (a sorted list box or tree view, a list view with a sorting).</summary>
    private static bool IsSorted(IComponent component)
    {
        try
        {
            return component.GetType().GetProperty("Sorted")?.GetValue(component) is true
                || component.GetType().GetProperty("Sorting")?.GetValue(component) is SortOrder and not SortOrder.None;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>What an item's code does not carry (a list view item's or a tree node's): read to see that a base item is as the base made it.</summary>
    private static readonly string[] s_itemState = ["Checked", "Tag", "Group", "ToolTipText"];

    /// <summary>
    ///  An item as the base class made it, for comparing before and after an editor: its code, and for an object the
    ///  properties its code does not carry (<see cref="s_itemState"/>, where it has them).
    /// </summary>
    private static string? ItemState(object? item)
    {
        string? code = ItemCode(item);
        if (item is null or string || item.GetType().IsPrimitive)
        {
            return code;
        }

        System.Text.StringBuilder state = new(code);
        foreach (string name in s_itemState)
        {
            try
            {
                if (item.GetType().GetProperty(name) is { CanRead: true } property && property.GetIndexParameters().Length == 0)
                {
                    state.Append('\u0001').Append(name).Append('=').Append(System.Convert.ToString(property.GetValue(item), System.Globalization.CultureInfo.InvariantCulture));
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A getter that fails says nothing either way.
            }
        }

        return state.ToString();
    }

    /// <summary>
    ///  A collection without the base class's items: the items this form's file holds, in their order. Null
    ///  when a base item is not there any more, or (with <paramref name="baseStates"/>, for values) is not as the base
    ///  made it. Each base item is taken once, wherever it stands: a sorted list has them among the others, and an
    ///  editor may have moved them.
    /// </summary>
    private static List<object?>? WithoutBaseItems(object?[] items, IReadOnlyList<object?> baseItems, string?[]? baseStates)
    {
        List<object?> rest = [.. items];
        for (int i = 0; i < baseItems.Count; i++)
        {
            // A value compared by its state (not a component) may come back as a copy: winforms-nt's Tree Node Editor
            // edits copies of the nodes and puts them in the tree. A copy of the same type and state is the base's.
            object? baseItem = baseItems[i];
            int at = rest.FindIndex(item => (Equals(item, baseItem) || (baseStates is not null && item is not null and not IComponent && item.GetType() == baseItem?.GetType()))
                && (baseStates is null || ItemState(item) == baseStates[i]));
            if (at < 0)
            {
                return null;
            }

            rest.RemoveAt(at);
        }

        return rest;
    }

    /// <summary>
    ///  What an editor did to an inherited component's collection of components, as this form's file takes it:
    ///  the collection's items that are not the base's; the pages that are not the base's, in their order; a property
    ///  changed on one of the base's items the class can name, written against the base's value, and left out
    ///  when the value is the base's and this file has no statement to remove. A change on an item kept in a private
    ///  field of the base class is not written, with a warning: the user's other work is, and many such changes are
    ///  the control's own doing (the width of a column that fills, a display index).
    /// </summary>
    private static CollectionItems AddedItems(LoadedDesign design, CollectionItems items, IReadOnlyList<object?> baseItems)
    {
        List<(string Component, string Property, string? Code)> changed = [];
        List<string> dropped = [];
        foreach ((string name, string property, string? code) in items.Changed)
        {
            if (design.Find(name) is not { } item || design.InheritanceOf(item) == InheritanceLevel.NotInherited)
            {
                changed.Add((name, property, code));
                continue;
            }

            if (design.InheritanceOf(item) == InheritanceLevel.InheritedReadOnly)
            {
                dropped.Add($"{name}.{property}");
                continue;
            }

            PropertyDescriptor? descriptor = TypeDescriptor.GetProperties(item)[property];
            string? written = descriptor is null ? code : design.ValueCode(item, descriptor, descriptor.GetValue(item));
            if (written is not null || design.Code.Statements.Any(s => s.Kind == StatementKind.Assign && s.Component == name && s.Member == property))
            {
                changed.Add((name, property, written));
            }
        }

        HashSet<string> baseNames = [.. baseItems.OfType<IComponent>().Select(c => "this." + DesignGeometry.Name(design, c))];
        IReadOnlyList<string> added = [.. items.Codes.Where(code => !baseNames.Contains(code))];
        return items with
        {
            Codes = added,
            Changed = changed,
            AddedOnly = true,
            // The pages this form adds, in their order: each Controls.Add of this file in its place.
            Order = items.OfControls ? [.. added.Select(code => code["this.".Length..])] : [],
            Warnings = dropped.Count == 0 ? items.Warnings : [.. items.Warnings, $"Not written: {string.Join(", ", dropped)}. These items are kept in private fields of the base class and can only be changed there; the design shows them as the base class has them again."],
        };
    }

    /// <summary>The items a collection editor left, as code, with the type of the array they are added as.</summary>
    internal sealed record CollectionItems(IReadOnlyList<string> Codes, string ElementType)
    {
        /// <summary>
        ///  The collection is an inherited component's: <see cref="Codes"/> are the items after the base class's,
        ///  the only ones this form's file holds.
        /// </summary>
        public bool AddedOnly { get; init; }

        /// <summary>What is said once the change is written: the base's items put back first, changes not written.</summary>
        public IReadOnlyList<string> Warnings { get; init; } = [];

        /// <summary>For a collection of components: the components removed (by name), added, and the properties changed.</summary>
        public IReadOnlyList<string> Removed { get; init; } = [];

        public IReadOnlyList<NewComponent> Added { get; init; } = [];

        public IReadOnlyList<(string Component, string Property, string? Code)> Changed { get; init; } = [];

        /// <summary>Controls of the owner (a tab control's pages): added and removed as its controls, no AddRange.</summary>
        public bool OfControls { get; init; }

        /// <summary>The controls' new order in their owner (names), when the editor reordered them; else empty.</summary>
        public IReadOnlyList<string> Order { get; init; } = [];

        /// <summary>The owner of the controls (the tab control).</summary>
        public string? Owner { get; init; }

        /// <summary>
        ///  For a collection of plain objects: the items, written as locals of InitializeComponent that the
        ///  collection's statement names (<see cref="Codes"/> is not used).
        /// </summary>
        public IReadOnlyList<LocalItem>? Locals { get; init; }

        /// <summary>
        ///  For a tree of values (TreeView.Nodes): the roots, each with its children, written as locals
        ///  (<see cref="Codes"/> is not used).
        /// </summary>
        public IReadOnlyList<TreeLocal>? Tree { get; init; }

        /// <summary>For <see cref="Locals"/>: whether the collection takes them as one <c>AddRange</c> of an array, else an <c>Add</c> each.</summary>
        public bool AddRange { get; init; } = true;

        /// <summary>For <see cref="Locals"/>: what a new item's local is named after (<c>marker</c> gives <c>marker1</c>).</summary>
        public string LocalBaseName { get; init; } = "item";

        /// <summary>For <see cref="Locals"/>: the items' properties that have a value no code can be written for (<c>Marker.Icon</c>); reported when the change is written.</summary>
        public IReadOnlyList<string> Skipped { get; init; } = [];

        /// <summary>Writes the change: removed components go, new ones come, changed properties, then the collection's items.</summary>
        public void Apply(DesignerCodeEditor editor, string component, string member)
        {
            foreach (string name in Removed)
            {
                editor.RemoveComponent(name);
            }

            foreach (NewComponent added in Added)
            {
                editor.AddComponent(added);
            }

            foreach ((string name, string property, string? code) in Changed)
            {
                _ = code is null ? editor.ResetProperty(name, property) : editor.SetProperty(name, property, code);
            }

            if (Tree is not null)
            {
                editor.SetCollectionTree(component, member, Tree, ElementType, LocalBaseName);
            }
            else if (Locals is not null)
            {
                editor.SetCollectionLocals(component, member, Locals, ElementType, AddRange, LocalBaseName);
            }
            else if (!OfControls)
            {
                _ = AddedOnly ? editor.SetCollectionTail(component, member, Codes, ElementType) : editor.SetCollection(component, member, Codes, ElementType);
            }

            for (int i = 0; i < Order.Count; i++)
            {
                editor.SetParent(Order[i], Owner, i);
            }
        }
    }

    /// <summary>
    ///  The items of a collection of plain objects as they are written: each created by its parameterless
    ///  constructor, with the properties it serializes, under the local it had before the edit (by its place in
    ///  <paramref name="before"/>, which is the order of <paramref name="locals"/>) or none for a new item.
    /// </summary>
    /// <param name="items">The items to write.</param>
    /// <param name="before">The items the collection had when the editor opened.</param>
    /// <param name="locals">The locals the collection's statements name, in order.</param>
    /// <param name="skipped">Receives the properties whose value no code can be written for (<c>Marker.Icon</c>): they are reported, not dropped in silence.</param>
    private static List<LocalItem> PlainItems(object?[] items, object?[] before, IReadOnlyList<string?> locals, List<string>? skipped = null)
    {
        // The locals are the items' only when the source fills the collection with exactly the items it has (one
        // statement's argument each): a collection also filled another way (a loop, the control's own items) has no
        // such order, and every item is written as new.
        bool aligned = locals.Count == before.Length;
        List<LocalItem> list = [];
        foreach (object item in items.OfType<object>())
        {
            int index = Array.FindIndex(before, b => ReferenceEquals(b, item));
            string type = CodeValueWriter.TypeName(item.GetType());
            List<string> unwritten = [];

            // An item that keeps its local keeps its creation as the file has it (a constructor call or an initializer
            // written by hand): the parameterless constructor written here is only for a new one.
            list.Add(new LocalItem(aligned && index >= 0 ? locals[index] : null, type, $"new {type}()", SerializedProperties(item, skipped: unwritten)) { KeepCreation = true });
            skipped?.AddRange(unwritten.Select(property => $"{item.GetType().Name}.{property}").Where(n => !skipped.Contains(n)));
        }

        return list;
    }

    /// <summary>
    ///  A list view's groups as they are written: each a local created as its converter describes it
    ///  (<c>new ListViewGroup("Header", HorizontalAlignment.Left)</c>), with the other properties it serializes (its
    ///  <c>Name</c>), under the local it had before the edit or none for a new group.
    /// </summary>
    private static List<LocalItem> GroupItems(object?[] groups, object?[] before, IReadOnlyList<string?> locals)
    {
        // As for plain items: the locals are the groups' only when the source's statements name exactly the groups.
        bool aligned = locals.Count == before.Length;
        List<LocalItem> list = [];
        foreach (ListViewGroup group in groups.OfType<ListViewGroup>())
        {
            int index = Array.FindIndex(before, b => ReferenceEquals(b, group));
            list.Add(new LocalItem(aligned && index >= 0 ? locals[index] : null, CodeValueWriter.TypeName(typeof(ListViewGroup)), CodeValueWriter.Write(group),
                // Its header and alignment are the constructor's; a name it does not have is not written as null.
                [.. SerializedProperties(group).Where(p => p.Property is not (nameof(ListViewGroup.Header) or nameof(ListViewGroup.HeaderAlignment))
                    && !(p.Property == nameof(ListViewGroup.Name) && string.IsNullOrEmpty(group.Name)))]));
        }

        return list;
    }

    /// <summary>
    ///  A list view's items as code (their converter's constructor call), each with the place of its group among the
    ///  groups, or -1. None for a virtual list: its items are the application's, asked for when it runs.
    /// </summary>
    private static List<(string Code, int Group)> ListItems(ListView list, object?[] groups)
        => list.VirtualMode
            ? []
            : [.. list.Items.Cast<ListViewItem>().Select(i => (CodeValueWriter.Write(i), i.Group is null ? -1 : Array.FindIndex(groups, g => ReferenceEquals(g, i.Group))))];

    /// <summary>The values of the properties that can be set on the items of a list of plain objects: what a cancelled dialog puts back.</summary>
    private static List<(object Item, PropertyDescriptor Property, object? Value)> PlainValues(object?[] items)
    {
        List<(object, PropertyDescriptor, object?)> values = [];
        foreach (object item in items.OfType<object>())
        {
            foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(item).Cast<PropertyDescriptor>().Where(p => !p.IsReadOnly))
            {
                try
                {
                    values.Add((item, property, property.GetValue(item)));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // A property that cannot be read is not put back.
                }
            }
        }

        return values;
    }

    /// <summary>Puts a list of plain objects back as it was before its dialog: the items, in order, and their properties.</summary>
    private static void RestorePlain(object? collection, object?[] before, List<(object Item, PropertyDescriptor Property, object? Value)> values)
    {
        foreach ((object item, PropertyDescriptor property, object? value) in values)
        {
            try
            {
                if (!Equals(property.GetValue(item), value))
                {
                    property.SetValue(item, value);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // The next load of the design puts it back.
            }
        }

        if (collection is IList list && !list.Cast<object?>().SequenceEqual(before))
        {
            list.Clear();
            foreach (object? item in before)
            {
                list.Add(item);
            }
        }
    }

    /// <summary>What makes two written items the same: the local, the creation and the properties.</summary>
    private static string PlainKey(LocalItem item)
        => $"{item.Name}|{item.CreationCode}|{string.Join(";", item.Properties.Select(p => $"{p.Property}={p.Code}"))}";

    /// <summary>The change that writes a collection of plain objects: an AddRange of the locals when the collection has one that takes an array, else an Add each.</summary>
    private static CollectionItems PlainCollection(Type collection, IReadOnlyList<LocalItem> items)
    {
        Type item = ItemType(collection);
        bool addRange = collection.GetMethods().Any(m => m.Name == "AddRange" && m.GetParameters() is [{ ParameterType: var parameter }] && parameter.IsAssignableFrom(item.MakeArrayType()));
        return new CollectionItems([], CollectionElementType(collection))
        {
            Locals = items,
            AddRange = addRange,
            LocalBaseName = char.ToLowerInvariant(item.Name[0]) + item.Name[1..],
        };
    }

    /// <summary>A tab control's pages: a collection of controls edited with the collection editor.</summary>
    internal static bool IsControlCollection(Type type) => typeof(TabControl.TabPageCollection).IsAssignableFrom(type);

    /// <summary>A control's designed and undesigned descendants, parents before children.</summary>
    private static IEnumerable<Control> Descendants(Control control)
    {
        foreach (Control child in control.Controls)
        {
            yield return child;
            foreach (Control grandchild in Descendants(child))
            {
                yield return grandchild;
            }
        }
    }

    /// <summary>A collection of components that are not controls (ColumnHeader, DataGridViewColumn): each item is a component of the design.</summary>
    internal static bool IsComponentCollection(Type type)
        => typeof(IEnumerable).IsAssignableFrom(type) && ItemType(type) is var item && typeof(IComponent).IsAssignableFrom(item) && !typeof(Control).IsAssignableFrom(item);

    /// <summary>
    ///  What a collection editor did to a collection of components, or null when it changed nothing: the components it
    ///  removed, the new ones (named as Visual Studio names them, <c>columnHeader3</c>, and sited so they are written with
    ///  their properties), the properties changed on the others, and the items in order. UI thread.
    /// </summary>
    /// <param name="parent">For a collection of controls (a tab control's pages): the owner they are added to as
    /// controls (no AddRange of the collection is written); null for components.</param>
    private static CollectionItems? ComponentItems(LoadedDesign design, Type collection, object?[] before, object?[] after, Dictionary<IComponent, List<(string Property, string Code)>> propertiesBefore, string? parent = null)
    {
        List<string> removed = [.. before.OfType<IComponent>().Where(c => !after.Contains(c) && c.Site is not null).Select(c => DesignGeometry.Name(design, c)!).Where(n => n is not null)];
        if (parent is not null)
        {
            // A removed page takes its controls with it (the deepest first): no statement refers to it any more.
            removed = [.. removed.SelectMany(name => design.Find(name) is Control page
                ? Descendants(page).Reverse().Select(c => DesignGeometry.Name(design, c)).OfType<string>().Append(name)
                : [name]).Distinct()];
        }

        List<NewComponent> added = [];
        HashSet<string> taken = [];
        // New items: not in the collection before. A control added to a designed parent may already be sited by the
        // design's container (a tab page): it is named and sited here like the others.
        foreach (IComponent item in after.OfType<IComponent>().Where(c => c.Site is null || (parent is not null && !before.Contains(c))))
        {
            if (item.Site is not null)
            {
                design.Container.Remove(item);
            }

            // Visual Studio names a grid's new columns Column1, Column2... and writes their Name (their key in Columns).
            bool gridColumn = item is DataGridViewColumn;
            string baseName = gridColumn ? "Column" : char.ToLowerInvariant(item.GetType().Name[0]) + item.GetType().Name[1..];
            string name = Enumerable.Range(1, int.MaxValue).Select(n => baseName + n).First(n => design.Find(n) is null && !design.Code.Declares(n) && n != "components" && taken.Add(n));
            bool ownName = item.GetType().GetProperty("Name") is { CanWrite: true, CanRead: true } own && own.PropertyType == typeof(string) && string.IsNullOrEmpty(own.GetValue(item) as string);
            design.Container.Add(item, name);

            // A new grid column's header is its name, as Visual Studio's Add Column writes it (Column1).
            if (item is DataGridViewColumn column && (string.IsNullOrEmpty(column.HeaderText) || column.HeaderText == "Column"))
            {
                column.HeaderText = name;
            }

            // A new tool strip item shows its name, as Visual Studio's Items editor makes it (toolStripButton1); a
            // separator and a hosted control (combo box, text box, progress bar) have none.
            if (item is ToolStripItem { Text: null or "" } stripItem and not (ToolStripSeparator or ToolStripControlHost))
            {
                stripItem.Text = name;
            }

            // A new tab page as the smart tag's Add Tab and Visual Studio make it: padded, with the visual style's back color.
            if (parent is not null && item is TabPage newPage)
            {
                newPage.Padding = new Padding(3);
                newPage.UseVisualStyleBackColor = true;
            }

            // A Name of the item's own (a DataGridView column's key in its collection) is the field's name, as Visual Studio
            // writes it; a Name that is the site's (a ColumnHeader's) is not written.
            // A page's Visible is the tab control's doing (it shows one page and hides the others): not written.
            // A new column header's text is the placeholder the control shows for none ("ColumnHeader"): not written.
            List<(string, string)> properties = [.. SerializedProperties(item).Where(p => p.Property != "Name" && !(parent is not null && p.Property == nameof(Control.Visible))
                && !(item is ColumnHeader && p.Property == nameof(ColumnHeader.Text) && p.Code == "\"ColumnHeader\""))];
            // A tool strip item's Name answers its site's name: it is written as Visual Studio writes it.
            if (ownName && item.GetType().GetProperty("Name") is { } nameProperty && (gridColumn || item is ToolStripItem || string.IsNullOrEmpty(nameProperty.GetValue(item) as string)))
            {
                nameProperty.SetValue(item, name);
                properties.Add(("Name", CodeValueWriter.Write(name)));
            }

            // A control (a tab page) is named in the code as every control is (this.tabPage3.Name = "tabPage3").
            if (parent is not null && item is Control && !properties.Any(p => p.Item1 == "Name"))
            {
                properties.Add(("Name", CodeValueWriter.Write(name)));
            }

            // A new tab page is named in its tab, as Visual Studio names it (tabPage3).
            if (parent is not null && item is TabPage page && string.IsNullOrEmpty(page.Text))
            {
                page.Text = name;
                properties.Add(("Text", CodeValueWriter.Write(name)));
            }

            added.Add(new NewComponent(name, CodeValueWriter.TypeName(item.GetType()), parent, properties, IsControl: parent is not null));
        }

        List<(string, string, string?)> changed = [];
        foreach ((IComponent item, List<(string Property, string Code)> old) in propertiesBefore)
        {
            if (!after.Contains(item) || DesignGeometry.Name(design, item) is not { } name)
            {
                continue;
            }

            List<(string Property, string Code)> now = SerializedProperties(item);
            foreach ((string property, string code) in now.Where(n => !old.Contains(n)))
            {
                changed.Add((name, property, code));
            }

            foreach ((string property, _) in old.Where(o => now.All(n => n.Property != o.Property)))
            {
                changed.Add((name, property, null));
            }
        }

        // A tab control shows one page and hides the others (adding a page selects it): a page's Visible is the tab
        // control's doing, not a change made in the dialog.
        if (parent is not null)
        {
            changed.RemoveAll(c => c.Item2 == nameof(Control.Visible));
        }

        bool sameOrder = before.SequenceEqual(after);
        if (sameOrder && removed.Count == 0 && added.Count == 0 && changed.Count == 0)
        {
            return null;
        }

        string[] codes = [.. after.OfType<IComponent>().Select(c => "this." + DesignGeometry.Name(design, c))];
        // Pages in a new order: each page's Controls.Add in its place (the tab control's order is the pages' order).
        // Pages added: the same, so that a new page goes where the dialog put it (last when added), among the pages this
        // file adds (a base class's page has no Controls.Add here).
        bool reordered = !before.Where(after.Contains).SequenceEqual(after.Where(before.Contains));
        string[] order = parent is not null && (reordered || added.Count > 0)
            ? [.. after.OfType<IComponent>().Select(c => DesignGeometry.Name(design, c)).OfType<string>()
                .Where(n => reordered || added.Any(a => a.Name == n) || design.Code.Declares(n))]
            : [];
        return new CollectionItems(codes, CollectionElementType(collection)) { Removed = removed, Added = added, Changed = changed, OfControls = parent is not null, Order = order, Owner = parent };
    }

    /// <summary>
    ///  A collection of values that hold children of their own type (TreeView.Nodes): its item's converter describes
    ///  an item by a constructor that takes the children as an array.
    /// </summary>
    internal static bool IsTreeCollection(Type type)
        => typeof(IEnumerable).IsAssignableFrom(type) && ItemType(type) is var item && item != typeof(object) && !typeof(IComponent).IsAssignableFrom(item)
            && item.GetConstructors().Any(c => c.GetParameters().Any(p => p.ParameterType == item.MakeArrayType()))
            && TypeDescriptor.GetConverter(item).CanConvertTo(typeof(System.ComponentModel.Design.Serialization.InstanceDescriptor));

    /// <summary>The locals of a tree's items: <c>treeNode</c> for a TreeNode.</summary>
    private static string LocalBase(Type item) => char.ToLowerInvariant(item.Name[0]) + item.Name[1..];

    /// <summary>
    ///  A tree's items as they are written: each created by its converter's constructor call, its children's array
    ///  standing for their locals, with every property it serializes (Name, Text...) set on its local.
    /// </summary>
    private static List<TreeLocal> TreeItems(IEnumerable<object?> items)
    {
        List<TreeLocal> tree = [];
        foreach (object item in items.OfType<object>())
        {
            Type type = item.GetType();
            if (TypeDescriptor.GetConverter(item).ConvertTo(item, typeof(System.ComponentModel.Design.Serialization.InstanceDescriptor)) is not System.ComponentModel.Design.Serialization.InstanceDescriptor { MemberInfo: System.Reflection.ConstructorInfo constructor } descriptor)
            {
                tree.Add(new TreeLocal(CodeValueWriter.TypeName(type), CodeValueWriter.Write(item), [], []));
                continue;
            }

            List<TreeLocal> children = [];
            List<string> arguments = [];
            foreach (object? argument in descriptor.Arguments)
            {
                if (argument is Array array && argument.GetType().GetElementType() is { } element && element.IsAssignableFrom(type))
                {
                    children.AddRange(TreeItems(array.Cast<object?>()));
                    arguments.Add(TreeLocal.ChildrenToken);
                }
                else
                {
                    arguments.Add(CodeValueWriter.Write(argument));
                }
            }

            string creation = $"new {CodeValueWriter.TypeName(constructor.DeclaringType!)}({string.Join(", ", arguments)})";
            tree.Add(new TreeLocal(CodeValueWriter.TypeName(type), creation, SerializedProperties(item), children));
        }

        return tree;
    }

    /// <summary>What a tree writes, to tell whether an edit changed it.</summary>
    private static string TreeKey(IEnumerable<TreeLocal> tree)
        => string.Join(";", tree.Select(t => $"{t.CreationCode}{{{string.Join(",", t.Properties.Select(p => p.Property + "=" + p.Code))}}}[{TreeKey(t.Children)}]"));

    /// <summary>A collection whose items are values written as code (strings, objects): its indexer's type is one.</summary>
    internal static bool IsValueCollection(Type type)
        => typeof(IEnumerable).IsAssignableFrom(type) && type != typeof(string) && ItemType(type) is var item
            && (item == typeof(object) || item == typeof(string) || item.IsPrimitive
                // Items written as a constructor call (TreeNode, ListViewItem): their converter gives an InstanceDescriptor.
                || (!typeof(IComponent).IsAssignableFrom(item) && TypeDescriptor.GetConverter(item).CanConvertTo(typeof(System.ComponentModel.Design.Serialization.InstanceDescriptor))));

    internal static Type ItemType(Type collection)
        => collection.GetProperties().FirstOrDefault(p => p.GetIndexParameters() is [{ ParameterType: var index }] && index == typeof(int))?.PropertyType ?? typeof(object);

    /// <summary>The element type of a collection's <c>AddRange</c> array: its indexer's type (<c>object</c> for a list box's items).</summary>
    private static string CollectionElementType(Type collection)
        => CodeValueWriter.TypeName(ItemType(collection));

    private void FinishTypeEditor(int editorId, int documentId, string componentId, PropertyDescriptor property, object? value, bool committed)
    {
        lock (_open)
        {
            _typeEditors.Remove(editorId);
        }

        _ = EndEditorAsync(editorId, documentId, componentId, property, value, committed);
    }

    /// <summary>
    ///  Closes a drop-down keeping what was set in it; true when <paramref name="editorId"/> is a type editor's
    ///  drop-down. A dialog is not one (its own buttons end it).
    /// </summary>
    private bool AcceptTypeEditor(int editorId)
    {
        TypeEditorService? service;
        lock (_open)
        {
            _typeEditors.TryGetValue(editorId, out service);
        }

        if (service is null || service.Dialog is not null)
        {
            return false;
        }

        ClosePopupsBeforeCancel([editorId]);
        service.CloseDropDown();
        return true;
    }

    /// <summary>Cancels a drop-down (the client closed its surface); true when <paramref name="editorId"/> is one.</summary>
    private bool CancelTypeEditor(int editorId)
    {
        TypeEditorService? service;
        lock (_open)
        {
            _typeEditors.TryGetValue(editorId, out service);
        }

        if (service is not null)
        {
            ClosePopupsBeforeCancel([editorId]);
            service.Cancel();
        }

        return service is not null;
    }

    /// <summary>
    ///  Before editors are cancelled, what their controls have open over them is closed: the property grid of
    ///  a collection editor shows a value's list in a loop of its own, inside the input that opened it, and the
    ///  dialog's own loop cannot end under it. A press that is on nothing of the editor is given to its window, which
    ///  is how winforms-nt closes popups for a press elsewhere; the list's loop ends, and the cancel queued behind
    ///  this finds the dialog free to close. Queued on the UI thread, where the innermost loop takes it.
    /// </summary>
    private void ClosePopupsBeforeCancel(IReadOnlyCollection<int> editorIds)
    {
        DesignDocument[] editors;
        lock (_open)
        {
            editors = [.. editorIds.Select(id => _open.TryGetValue(id, out var entry) ? entry.Document : null).OfType<DesignDocument>()];
        }

        if (editors.Length == 0)
        {
            return;
        }

        _ui.Post(() =>
        {
            foreach (DesignDocument editor in editors)
            {
                try
                {
                    if (!editor.Form.IsDisposed && PopupWindows(_ui.Platform.Windows, editor.Window).Count > 0)
                    {
                        editor.PointerWindow = null;
                        editor.Window.Inner.MouseDown(-10000, -10000, MouseButtons.Left, 1);
                        editor.Window.Inner.MouseUp(-10000, -10000, MouseButtons.Left);
                    }

                    // The dialogs the editor's dialog opened itself (a message box, the Font dialog of a
                    // collection editor's grid) run their loops inside its loop, which cannot end under them: each is
                    // answered Cancel, the one opened last first (a Yes/No box too, which has no Cancel of its own).
                    static bool OwnedBy(Form form, Form owner)
                    {
                        for (Form? f = form.Owner; f is not null; f = f.Owner)
                        {
                            if (ReferenceEquals(f, owner))
                            {
                                return true;
                            }
                        }

                        return false;
                    }

                    foreach (Form dialog in Application.OpenForms.Cast<Form>().Where(f => f.Modal && !f.IsDisposed && OwnedBy(f, editor.Form)).Reverse().ToList())
                    {
                        dialog.DialogResult = DialogResult.Cancel;
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _logger.LogDebug(ex, "The popups of editor {DocumentId} could not be closed before it was cancelled.", editor.Id);
                }
            }
        });
    }

    /// <summary>Cancels the open type editors: all, or those of one document.</summary>
    private void CancelTypeEditors(int? documentId = null)
    {
        TypeEditorService[] services;
        int[] ids;
        lock (_open)
        {
            KeyValuePair<int, TypeEditorService>[] cancelled = [.. _typeEditors.Where(e => documentId is null || (_editors.TryGetValue(e.Key, out int owner) && owner == documentId))];
            services = [.. cancelled.Select(e => e.Value)];
            ids = [.. cancelled.Select(e => e.Key)];
        }

        ClosePopupsBeforeCancel(ids);
        foreach (TypeEditorService service in services)
        {
            service.Cancel();
        }
    }

    /// <summary>The editor service a <see cref="UITypeEditor"/> gets: its drop-down is a streamed surface.</summary>
    private sealed class TypeEditorService(ITypeDescriptorContext context, Action<Control> show) : IWindowsFormsEditorService, IServiceProvider
    {
        private volatile bool _closed;

        public bool Cancelled { get; private set; }

        /// <summary>The dialog of a modal editor, once shown.</summary>
        public Form? Dialog { get; set; }

        public void Cancel()
        {
            Cancelled = true;
            _closed = true;

            // A modal editor's dialog: Cancel ends its ShowDialog (posted to the UI thread, which runs the dialog's loop).
            if (Dialog is { IsDisposed: false } dialog)
            {
                dialog.BeginInvoke(() => dialog.DialogResult = DialogResult.Cancel);
            }
        }

        public void CloseDropDown() => _closed = true;

        /// <summary>Shows the control and runs the UI thread's messages (the surface's input among them) until it closes.</summary>
        public void DropDownControl(Control? control)
        {
            if (control is null)
            {
                return;
            }

            _closed = false;
            show(control);
            while (!_closed)
            {
                UiThread.DoEvents();
                if (!_closed)
                {
                    Thread.Sleep(4);
                }
            }
        }

        /// <summary>A dialog shown through the service: its window becomes the surface (see the creation hook).</summary>
        public DialogResult ShowDialog(Form dialog) => dialog.ShowDialog();

        public object? GetService(Type serviceType)
            => serviceType == typeof(IWindowsFormsEditorService) ? this : context.GetService(serviceType);
    }
}
