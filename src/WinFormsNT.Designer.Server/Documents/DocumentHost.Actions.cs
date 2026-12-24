// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Extensions.Logging;
using WinFormsNT.Design;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  Smart tags (Phase 6.2): <c>action/list</c> describes a component's action lists as data; <c>action/invoke</c>
///  sets a property item or runs a method item, and the property changes it makes (recorded through the component
///  change service) are written to the source as one transaction. Designer failures are reported as diagnostics.
/// </summary>
public sealed partial class DocumentHost
{
    private void RegisterActions(RpcSession session)
    {
        session.Handle<ComponentRef, ActionListResult>(RpcMethods.ActionList, ListActionsAsync);
        session.Handle<ActionInvokeParams, object>(RpcMethods.ActionInvoke, InvokeActionAsync);
        ComponentDesigners.Faulted += OnDesignerFaulted;
        ComponentDesigners.DesignerNotFound += OnDesignerNotFound;
    }

    /// <summary>
    ///  Gives a loaded design its services: the component change service (what records the changes designers make, and
    ///  tells them of every change), the designer host, the names, references, extender providers and event bindings
    ///  services, the selection service (bound to its document when the selection is first told), the service
    ///  designers ask the host for editors and messages with, and the one that answers the values the design keeps
    ///  without applying them (<see cref="DesignValues"/>).
    /// </summary>
    /// <param name="design">The design loaded.</param>
    /// <param name="structureFixed">Whether its file is shown in a language other than the default; never, when not given.</param>
    /// <param name="file">The designer file it was loaded from (its code-behind's methods are the event handlers); none for a sample.</param>
    internal static void Prepare(LoadedDesign design, Func<bool>? structureFixed = null, DesignerFile? file = null)
    {
        DesignChanges changes = new(design);
        design.Container.Services.AddService(typeof(IComponentChangeService), changes);
        design.Container.Services.AddService(typeof(IDesignerHost), new DesignHost(design, changes));
        design.Container.Services.AddService(typeof(System.ComponentModel.Design.Serialization.INameCreationService), new DesignNames(design));
        design.Container.Services.AddService(typeof(IReferenceService), new DesignReferences(design));
        DesignExtenders extenders = new(design);
        design.Container.Services.AddService(typeof(IExtenderProviderService), extenders);
        design.Container.Services.AddService(typeof(IExtenderListService), extenders);
        design.Container.Services.AddService(typeof(IEventBindingService), new DesignEventBinding(design, file, changes));
        design.Container.Services.AddService(typeof(ISelectionService), new DesignSelection(design));
        design.Container.Services.AddService(typeof(System.Windows.Forms.Design.IUIService), new DesignUi(design));
        design.Container.Services.AddService(typeof(WinFormsNT.Design.Designers.IDesignValues), new DesignValues(design, structureFixed ?? (() => false)));

        // A designer or an editor that reads InheritanceAttribute (as Visual Studio's do) finds the component's level
        //; the server still enforces it.
        foreach (IComponent component in design.Container.Components)
        {
            if (component != design.Root && design.InheritanceOf(component) is var level and not InheritanceLevel.NotInherited)
            {
                TypeDescriptor.AddAttributes(component, level == InheritanceLevel.InheritedReadOnly ? InheritanceAttribute.InheritedReadOnly : InheritanceAttribute.Inherited);
            }
        }
    }

    private async ValueTask<ActionListResult?> ListActionsAsync(ComponentRef? parameters, CancellationToken cancellationToken)
    {
        (DesignDocument document, DesignerFile file) = Editable(parameters!.DocumentId);
        return await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            IComponent component = design.Find(parameters.ComponentId) ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"No component named {parameters.ComponentId}.");
            List<ActionItem> items = [];
            // A component inherited read-only has no smart tag: nothing here could be invoked.
            if (DesignGeometry.IsReadOnlyInherited(design, component))
            {
                return new ActionListResult(items);
            }

            IReadOnlyList<DesignerActionList> lists = ComponentDesigners.ActionLists(design, component);
            for (int l = 0; l < lists.Count; l++)
            {
                foreach (DesignerActionItem item in ComponentDesigners.Items(design, lists[l]))
                {
                    items.Add(Describe(design, lists[l], l, item));
                }
            }

            return new ActionListResult(items) { Title = $"{component.GetType().Name} Tasks" };
        }).ConfigureAwait(false);
    }

    private static ActionItem Describe(LoadedDesign design, DesignerActionList list, int index, DesignerActionItem item)
    {
        (ActionItemKind kind, string member) = item switch
        {
            DesignerActionHeaderItem => (ActionItemKind.Header, ""),
            DesignerActionTextItem => (ActionItemKind.Text, ""),
            DesignerActionPropertyItem p => (ActionItemKind.Property, p.MemberName),
            DesignerActionMethodItem m => (ActionItemKind.Method, m.MemberName),
            _ => (ActionItemKind.Text, ""),
        };

        ActionItem described = new($"{index}:{(member.Length > 0 ? member : item.DisplayName)}", kind, item.DisplayName, item.Category ?? "") { Description = item.Description };
        // A property marked with [DesignerActionList]: the grid's row of it.
        if (list is MarkedPropertiesActions marked)
        {
            return marked.Find(member) is { } own ? described with { Property = Item(design, [list.Component], [own], member) } : described;
        }

        if (item is DesignerActionPropertyItem property && list.GetType().GetProperty(property.MemberName, BindingFlags.Public | BindingFlags.Instance) is { } info)
        {
            object? value = info.GetValue(list);
            TypeConverter converter = TypeDescriptor.GetConverter(info.PropertyType);
            string[]? standard = converter.GetStandardValuesSupported() && converter.GetStandardValues() is { } values
                ? [.. values.Cast<object?>().Select(v => converter.ConvertToInvariantString(v) ?? "")]
                : null;
            // The component's property of the same name may have an editor (a streamed surface, property/openEditor): the
            // one the property grid offers for it, of the same kind (a drop-down or a dialog), the designer's own dialogs
            // included (image, string collections).
            PropertyDescriptor? componentProperty = TypeDescriptor.GetProperties(list.Component)[property.MemberName];
            // A reference to another component (an image list): the names the grid offers, read in the
            // design's container ("(none)" and the components of the type), and the value's name.
            string? referenceText = null;
            if (componentProperty is not null && typeof(IComponent).IsAssignableFrom(info.PropertyType))
            {
                ITypeDescriptorContext context = Context(design, list.Component, componentProperty);
                TypeConverter reference = componentProperty.Converter;
                try
                {
                    standard = reference.GetStandardValuesSupported(context) && reference.GetStandardValues(context) is { } names
                        ? [.. names.Cast<object?>().Select(v => reference.ConvertToString(context, CultureInfo.InvariantCulture, v) ?? "")]
                        : standard;
                    referenceText = reference.ConvertToString(context, CultureInfo.InvariantCulture, value);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    referenceText = null;
                }
            }

            PropertyEditorKind editor = componentProperty is null ? PropertyEditorKind.None : EditorKind(design, list.Component, componentProperty);
            // An item typed object stands for that property (Items, Columns, Nodes): shown as the grid shows it
            // ("(3 Items)"), not as the value's type name.
            string? text = null;
            if (componentProperty is not null && info.PropertyType == typeof(object))
            {
                try
                {
                    text = CollectionText(componentProperty.Converter, value,
                        componentProperty.Converter.ConvertToString(Context(design, list.Component, componentProperty), CultureInfo.InvariantCulture, value));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    text = null;
                }
            }

            described = described with
            {
                Property = new PropertyItem(property.MemberName, property.DisplayName, item.Category ?? "", info.PropertyType.FullName ?? info.PropertyType.Name,
                    referenceText ?? text ?? converter.ConvertToInvariantString(value) ?? "", !info.CanWrite, IsDefault: false, editor)
                {
                    Description = item.Description,
                    StandardValues = standard,
                    Value = value is bool or string or int or double ? JsonSerializer.SerializeToElement(value) : null,
                },
            };
        }

        return described;
    }

    private async ValueTask<object?> InvokeActionAsync(ActionInvokeParams? parameters, CancellationToken cancellationToken)
    {
        ActionInvokeParams p = parameters!;
        (_, DesignerFile actionFile) = Editable(p.DocumentId);
        RefuseReadOnlyInherited(actionFile, [p.ComponentId]);
        DesignerRun run = new();
        object? result;
        try
        {
            result = await EditAsync(p.DocumentId, file => ActionChange(file, p, run), cancellationToken, diverged: () => run.Diverged).ConfigureAwait(false);
        }
        finally
        {
            await ReportAsync(p.DocumentId, run.Messages).ConfigureAwait(false);
        }

        await OpenRequestedEditorAsync(p.DocumentId, run).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    ///  Opens the editor a designer's callback asked for (<see cref="DesignUi"/>), once the callback's change
    ///  has ended: in the designer's page, which is told with <c>editor/shown</c>. What the editor does is a
    ///  change, and an undo step, of its own. When the editor is refused (a Localizable form's table): a callback
    ///  that wrote nothing has done nothing, and the refusal answers its request; a callback that also changed the
    ///  form has had its change written, which stays, so the request succeeds and the refusal is reported as a problem
    ///  of the document (a failed request would tell the client that nothing happened).
    /// </summary>
    private async Task OpenRequestedEditorAsync(int documentId, DesignerRun run)
    {
        // The designer's own commands the callback invoked (IMenuCommandService, IDesignerSerializationService), when its change was written.
        if (run.Completed)
        {
            await RunRequestedCommandsAsync(documentId, run).ConfigureAwait(false);
        }

        if (run.Editor is not { } editor)
        {
            return;
        }

        (DesignDocument document, DesignerFile file) = Editable(documentId);
        try
        {
            await OpenTypeEditorAsync(document, file, editor.Component, editor.Property, inOwner: true).ConfigureAwait(false);
        }
        catch (RpcException ex) when (run.Written)
        {
            await ReportAsync(documentId, [new Diagnostic(DiagnosticSeverity.Warning, DesignUi.Code, ex.Message) { ComponentId = editor.Component }]).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///  Reports what a designer's code said through the design's <see cref="DesignUi"/> (its messages and errors) and
    ///  what the host has to say about a callback after its request was answered, as problems of the document
    ///  (<see cref="DesignUi.Code"/>): added to the designers' reports, which a reload of the design starts anew, and
    ///  sent with the load's diagnostics.
    /// </summary>
    private async Task ReportAsync(int documentId, IReadOnlyList<Diagnostic> messages)
    {
        if (messages.Count == 0)
        {
            return;
        }

        DesignDocument? document;
        lock (_open)
        {
            document = _open.TryGetValue(documentId, out var entry) ? entry.Document : null;
        }

        if (document is null)
        {
            return;
        }

        Diagnostic[] all = await _ui.InvokeAsync(() =>
        {
            document.DesignerFaults.AddRange(messages);
            return (Diagnostic[])[.. document.LoadDiagnostics, .. document.DesignerFaults];
        }).ConfigureAwait(false);
        _logger.LogDebug("Document {DocumentId}: {Count} message(s) of its designers reported.", documentId, messages.Count);
        await _session.NotifyAsync(RpcMethods.DiagnosticsUpdate, new DiagnosticsUpdateParams(documentId, all), CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Runs a smart-tag item and writes what it did, as one transaction (<see cref="DesignerChange"/>).</summary>
    private TextEdit? ActionChange(DesignerFile file, ActionInvokeParams p, DesignerRun run) => DesignerChange(file, "Smart tag", run, design =>
    {
        IComponent component = design.Find(p.ComponentId) ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"No component named {p.ComponentId}.");
        string[] parts = p.ActionId.Split(':', 2);
        IReadOnlyList<DesignerActionList> lists = ComponentDesigners.ActionLists(design, component);
        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index >= lists.Count)
        {
            throw new RpcException(RpcErrorCodes.NotFound, $"No smart-tag item {p.ActionId}.");
        }

        DesignerActionList list = lists[index];
        DesignerActionItem item = ComponentDesigners.Items(design, list).FirstOrDefault(i => i is DesignerActionPropertyItem pi && pi.MemberName == parts[1] || i is DesignerActionMethodItem mi && mi.MemberName == parts[1])
            ?? throw new RpcException(RpcErrorCodes.NotFound, $"No smart-tag item {p.ActionId}.");

        // An item that only opens an editor (Edit Items, Choose Image) takes no value: refused here, not as a failure of
        // its designer.
        PropertyDescriptor? marked = (list as MarkedPropertiesActions)?.Find(parts[1]);
        if (marked?.IsReadOnly
            ?? (item is DesignerActionPropertyItem readOnly && list.GetType().GetProperty(readOnly.MemberName, BindingFlags.Public | BindingFlags.Instance) is { CanWrite: false }))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{item.DisplayName} is changed in its editor, not by a value.");
        }

        return (component, _ =>
        {
            if (marked is not null)
            {
                marked.SetValue(component, p.Value is { ValueKind: JsonValueKind.String } text && !typeof(IComponent).IsAssignableFrom(marked.PropertyType)
                    ? marked.Converter.ConvertFromString(Context(design, component, marked), CultureInfo.InvariantCulture, text.GetString()!)
                    : Convert(design, p.Value, marked.PropertyType));
            }
            else if (item is DesignerActionPropertyItem property)
            {
                PropertyInfo info = list.GetType().GetProperty(property.MemberName, BindingFlags.Public | BindingFlags.Instance)
                    ?? throw new RpcException(RpcErrorCodes.NotFound, $"The action list has no property {property.MemberName}.");
                info.SetValue(list, Convert(design, p.Value, info.PropertyType));
            }
            else
            {
                MethodInfo method = list.GetType().GetMethod(((DesignerActionMethodItem)item).MemberName, BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes)
                    ?? throw new RpcException(RpcErrorCodes.NotFound, $"The action list has no method {((DesignerActionMethodItem)item).MemberName}.");
                method.Invoke(list, null);
            }

            return true;
        });
    });

    /// <summary>
    ///  The one writer of what a designer's code changes (a smart-tag item, an input adorner's callback):
    ///  <paramref name="prepare"/> finds, on the UI thread, the component whose designer is called
    ///  and what to run; that runs inside one recording, through the designer's fault isolation, and what it did is
    ///  written as one transaction: the components it removed (with the designer host), those it added, then the
    ///  properties it changed, and the cells and spans it gave controls of a table layout panel (<see cref="TableEdits"/>). The code run answers whether its changes are written: false drops them. Null when
    ///  nothing is written. <paramref name="run"/> tells the caller how far it got: once the designer's code started,
    ///  anything short of the end (it threw, its changes were dropped, they could not be turned into code, the text
    ///  refused them) leaves the live design apart from the source, and <see cref="EditAsync"/> loads it again
    ///  (<see cref="DesignerRun.Diverged"/>). <paramref name="stylesMustBeWritten"/>: a change of a table's row or
    ///  column styles that cannot be written, because a Localizable form keeps them in its .resx, refuses the
    ///  whole change with a message (an input adorner's: a moved line would not be kept); without it such
    ///  styles are left out and the rest is written (the smart tag's Add Row).
    /// </summary>
    private TextEdit? DesignerChange(DesignerFile file, string description, DesignerRun run, Func<LoadedDesign, (IComponent Component, Func<ComponentDesigner, bool> Run)> prepare, bool stylesMustBeWritten = false)
    {
        bool written = true;
        // What goes to the .resx of a Localizable form instead of the code: the localizable values of
        // the components changed and of those added.
        List<DesignerFile.LocalizedValue> resx = [];
        // The images of the components added (the standard items'): the form's .resx entries their code reads.
        List<(string Key, byte[] Bytes)> images = [];
        // The events the designer's code wired or unwired (IEventBindingService), written with the rest.
        IReadOnlyList<EventWiring> wirings = [];
        (List<(string Component, string Property, string? Code)> changes, List<NewComponent> added, IReadOnlyList<string> removed, List<(string Owner, string Member, string[] Items)> collections,
            List<(string Owner, string Member, string[] Items)> styleCollections, List<(string Table, Action<DesignerCodeEditor> Write)> tableEdits) = _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            (IComponent component, Func<ComponentDesigner, bool> code) = prepare(design);
            DesignChanges recorder = design.Container.Services.GetService(typeof(IComponentChangeService)) as DesignChanges
                ?? throw new InvalidOperationException("The design has no change service.");
            bool write = false;
            Dictionary<Control, NotedCell> places = NotedCells(design);
            run.Started = true;
            // An editor asked for before this run is forgotten; one asked for by this run is opened when it has ended.
            DesignUi? ui = design.Container.Services.GetService(typeof(System.Windows.Forms.Design.IUIService)) as DesignUi;
            ui?.TakeRequest();
            DesignEventBinding? events = DesignEventBinding.Of(design);
            events?.TakeWirings();
            DesignMenuCommands? commands = DesignMenuCommands.Of(design);
            commands?.TakeRequests();
            DesignRecording recorded;
            try
            {
                recorded = recorder.RecordAll(() => write = ComponentDesigners.Call<ComponentDesigner, bool>(design, component, code));
            }
            finally
            {
                run.Editor = ui?.TakeRequest();
                run.Messages = ui?.TakeMessages() ?? [];
                wirings = events?.TakeWirings() ?? [];
                run.Commands = commands?.TakeRequests() ?? [];
            }

            if (!write)
            {
                wirings = [];
                written = false;
                return (new List<(string, string, string?)>(), new List<NewComponent>(), (IReadOnlyList<string>)[], new List<(string, string, string[])>(), new List<(string, string, string[])>(),
                    new List<(string, Action<DesignerCodeEditor>)>());
            }

            // Each changed property's value after the action (layout included); a value back at its default is removed
            // from the source (as the property grid's Reset does). A table's RowStyles or ColumnStyles (changed in place,
            // D-136) are written as their Add statements instead.
            string NameOf(IComponent c) => DesignGeometry.Name(design, c) ?? throw new RpcException(RpcErrorCodes.InvalidParams, "A designer changed a component that is not designed.");
            List<(string, string, string?)> properties = [];
            // An event's handler (IEventBindingService) is written as its wiring, below.
            foreach ((IComponent changed, PropertyDescriptor property) in recorded.Changed.Where(c => c.Property is not DesignEventBinding.EventProperty
                && c.Property.GetValue(c.Component) is not (TableLayoutStyleCollection or ToolStripItemCollection or DataGridViewColumnCollection)))
            {
                string changedName = NameOf(changed);

                // The control a strip item hosts (a combo box's, a text box's) answers to the item's name and reports
                // where the strip puts it: that is layout, not a value of the item, and is not written.
                if (changed is Control && design.Find(changedName) is ToolStripItem)
                {
                    continue;
                }

                object? value = property.GetValue(changed);
                // A reference to another component is its name (an image list), as the property grid writes it.
                string? valueCode = ReferenceCode(design, file, value) ?? design.ValueCode(changed, property, value);

                // A Localizable form keeps its components' localizable values in the .resx, as the property grid's
                // edit writes them (PropertyChange): a caption typed on the surface goes there too.
                // A value the code itself sets stays in the code (a localized table's RowCount beside its styles in
                // the .resx): the value is written where it is.
                if (property.Attributes[typeof(LocalizableAttribute)] is LocalizableAttribute { IsLocalizable: true } && ResxKeyOf(file, changedName, property.Name) is { } key)
                {
                    resx.Add(new DesignerFile.LocalizedValue($"{key}.{property.Name}", value is string ? null : ResxData.TypeName(property.PropertyType), value is null ? null : property.Converter.ConvertToInvariantString(value), IsDefault: valueCode is null));
                }
                else
                {
                    properties.Add((changedName, property.Name, valueCode));
                }
            }

            List<(string, string, string[])> styles = [.. recorded.Changed.Where(c => c.Property.GetValue(c.Component) is TableLayoutStyleCollection).Select(c => (NameOf(c.Component), c.Property.Name,
                ((TableLayoutStyleCollection)c.Property.GetValue(c.Component)!).Cast<TableLayoutStyle>().Select(s => CodeValueWriter.Write(s)).ToArray()))];
            // In a Localizable form (the root's values are applied from the .resx) a new component is written as
            // Visual Studio writes it: resources.ApplyResources(this.x, "x") and its localizable values in the .resx.
            bool localizable = LocalizedKey(file, design.Code.ClassName) is not null;
            List<NewComponent> components = [.. recorded.Added.OrderBy(Depth).Select(c => New(design, c, localizable ? resx : null, images))];
            // A strip item added to a designed strip (or menu item): the owner's Items (DropDownItems) is written again
            //. So is a collection of strip items a designer announced as changed (an item put in another
            // place, moved to another menu, inserted before another), in the
            // order it has now; one that is empty now loses its statement. An announced collection of a component the
            // change itself added is written with that component's items, above.
            List<(string, string, string[])> collections = [];
            void Collect(IComponent? owner, string member, ToolStripItemCollection? items)
            {
                if (owner is null || items is null || DesignGeometry.Name(design, owner) is not { } ownerName || collections.Any(c => c.Item1 == ownerName && c.Item2 == member))
                {
                    return;
                }

                // The items of an inherited strip or menu item begin with the base class's, which this form's file
                // does not name (WriteItems writes the items after them alone). A change that removed one of
                // them, moved one or put an item before or among them cannot be written: refused, as the Items
                // editor refuses it. One whose base items could not be read is not written at all.
                if (owner != design.Root && design.InheritanceOf(owner) != InheritanceLevel.NotInherited)
                {
                    if (design.BaseItems(owner, member) is not { } baseItems)
                    {
                        throw new RpcException(RpcErrorCodes.InvalidParams, $"{ownerName} is inherited from the base class and its items could not be read: they cannot be changed here. Nothing was changed.");
                    }

                    if (items.Count < baseItems.Count || !baseItems.Select((item, i) => ReferenceEquals(item, items[i])).All(same => same))
                    {
                        throw new RpcException(RpcErrorCodes.InvalidParams, $"{ownerName} is inherited from the base class: its first {baseItems.Count} item(s) are the base class's, and an item can only be added after them here, not put before or among them, and none of them moved or removed; change them in the base class. Nothing was changed.");
                    }
                }

                // An item the code creates without a field (Items.Add("text"), an inline new) has no name to write:
                // the collection is not written again, or that item would be lost.
                if (items.Cast<ToolStripItem>().Any(i => DesignGeometry.Name(design, i) is null))
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, $"{ownerName}.{member} holds an item the form's code creates without a field: the items cannot be added to, removed or put in another order on the design surface. Nothing was changed.");
                }

                collections.Add((ownerName, member, [.. items.Cast<ToolStripItem>().Select(i => "this." + DesignGeometry.Name(design, i))]));
            }

            foreach (ToolStripItem stripItem in recorded.Added.OfType<ToolStripItem>())
            {
                // The items of a designed drop-down (a context menu strip an item has as its menu) are that strip's.
                if (stripItem.OwnerItem is ToolStripDropDownItem parent && parent.DropDownItems.Contains(stripItem) && (stripItem.Owner is null || DesignGeometry.Name(design, stripItem.Owner) is null))
                {
                    Collect(parent, "DropDownItems", parent.DropDownItems);
                }
                else
                {
                    Collect(stripItem.Owner, "Items", stripItem.Owner?.Items);
                }
            }

            foreach ((IComponent announcer, PropertyDescriptor announced) in recorded.Changed)
            {
                if (announced.GetValue(announcer) is ToolStripItemCollection items)
                {
                    Collect(announcer, announced.Name, items);
                }

                // A grid's columns a designer announced as changed (Add Column): written again as its AddRange,
                // as the Columns editor writes them. A column the code creates without a field cannot be named: refused.
                if (announced.GetValue(announcer) is DataGridViewColumnCollection columns && DesignGeometry.Name(design, announcer) is { } gridName
                    && !collections.Any(c => c.Item1 == gridName && c.Item2 == announced.Name))
                {
                    if (columns.Cast<DataGridViewColumn>().Any(c => DesignGeometry.Name(design, c) is null))
                    {
                        throw new RpcException(RpcErrorCodes.InvalidParams, $"{gridName}.{announced.Name} holds a column the form's code creates without a field: columns cannot be added here. Nothing was changed.");
                    }

                    collections.Add((gridName, announced.Name, [.. columns.Cast<DataGridViewColumn>().Select(c => "this." + DesignGeometry.Name(design, c))]));
                }
            }

            return (properties, components, recorded.Removed, collections, styles, TableEdits(design, places));
        }).GetAwaiter().GetResult();

        if (!written)
        {
            return null;
        }

        // A Localizable form's table keeps its styles in the .resx (its LayoutSettings, without Add statements).
        // TODO(wave-B): write them there, so a line drag and the tracks' menu work in such a table.
        static bool StylesInResx(DesignerFile file, DesignerCodeEditor editor, string owner, string member)
            => LocalizedKey(file, owner) is not null && !editor.Code.Statements.Any(s => s.Kind == StatementKind.Call && s.Component == owner
                && (s.Member == member + ".Add" || s.Member == member + ".AddRange"));

        // The cells and spans of its controls are there too: a change of those is refused with the styles'.
        if (stylesMustBeWritten && (styleCollections.Find(c => StylesInResx(file, file.Editor, c.Owner, c.Member)).Owner
            ?? tableEdits.Find(e => TableInResx(file, e.Table)).Table) is { } kept)
        {
            string setting = LocalizedKey(file, kept) + ".LayoutSettings";
            throw new RpcException(RpcErrorCodes.InvalidParams, ResxData.Names(file.ResxText).Contains(setting)
                ? $"{kept} keeps its rows, columns and cells in the form's .resx ({setting}; the form is Localizable): they cannot be changed on the design surface yet. Nothing was changed."
                : $"{kept} takes its layout from the form's .resx (the form is Localizable): its rows, columns and cells cannot be changed on the design surface yet. Nothing was changed.");
        }

        TextEdit? edit = changes.Count == 0 && added.Count == 0 && removed.Count == 0 && collections.Count == 0 && styleCollections.Count == 0 && tableEdits.Count == 0 && resx.Count == 0 && !wirings.Any(w => w.Written != w.Handler) ? null : file.Apply(description, editor =>
        {
            if (images.Count > 0)
            {
                editor.EnsureResources();
            }

            foreach (string name in removed)
            {
                editor.RemoveComponent(name);
            }

            foreach (NewComponent component in added)
            {
                editor.AddComponent(component);
            }

            foreach ((string component, string property, string? code) in changes)
            {
                _ = code is null ? editor.ResetProperty(component, property) : editor.SetProperty(component, property, code);
            }

            foreach ((string owner, string member, string[] items) in collections)
            {
                WriteItems(editor, file.Design, owner, member, items, file.Design?.Find(owner) is DataGridView ? "System.Windows.Forms.DataGridViewColumn" : "System.Windows.Forms.ToolStripItem");
            }

            foreach ((string owner, string member, string[] items) in styleCollections)
            {
                // No style statements are written into the code beside the .resx' styles; only the count changes.
                if (StylesInResx(file, editor, owner, member))
                {
                    continue;
                }

                editor.SetCollectionItems(owner, member, items);
            }

            tableEdits.ForEach(edit => edit.Write(editor));
            WriteWirings(editor, wirings);
        }, codeChange: StubsOf(file, wirings), resxChange: images.Count == 0 ? null : text => images.Aggregate(text ?? ResxMetadata.NewResx(file.Editor.Code.NewLine), (r, image) => ResxData.SetImage(r, image.Key, image.Bytes)), localizedChange: resx);
        run.Completed = true;
        run.Written = edit is not null;
        return edit;

        static int Depth(IComponent component)
        {
            int depth = 0;
            for (Control? c = (component as Control)?.Parent; c is not null; c = c.Parent)
            {
                depth++;
            }

            return depth;
        }
    }

    /// <summary>A control's place in a table layout panel as its code asks for it: the cell and the spans.</summary>
    private readonly record struct NotedCell(TableLayoutPanel Table, TableLayoutPanelCellPosition Cell, int ColumnSpan, int RowSpan);

    /// <summary>The place of every designed control that is in a designed table layout panel, noted before a designer's code runs.</summary>
    private static Dictionary<Control, NotedCell> NotedCells(LoadedDesign design)
    {
        Dictionary<Control, NotedCell> places = [];
        foreach (TableLayoutPanel table in design.Container.Components.OfType<TableLayoutPanel>())
        {
            foreach (Control control in table.Controls)
            {
                if (control.Site?.Container == design.Container)
                {
                    places[control] = new NotedCell(table, table.GetCellPosition(control), table.GetColumnSpan(control), table.GetRowSpan(control));
                }
            }
        }

        return places;
    }

    /// <summary>
    ///  What a designer's code changed of the places noted before it ran (step 8: the designer
    ///  only calls <c>SetCellPosition</c>, <c>SetColumnSpan</c> and <c>SetRowSpan</c>), for the controls that are still
    ///  in their table: a cell is written as <c>Controls.Add(this.x, column, row)</c>, a span as the table's
    ///  extender call (<c>SetColumnSpan</c>), which goes when the span is back at one.
    /// </summary>
    private static List<(string Table, Action<DesignerCodeEditor> Write)> TableEdits(LoadedDesign design, Dictionary<Control, NotedCell> before)
    {
        List<(string Table, Action<DesignerCodeEditor> Write)> edits = [];
        foreach ((Control control, NotedCell was) in before)
        {
            if (control.Parent != was.Table || control.Site?.Container != design.Container || DesignGeometry.Name(design, control) is not { } name
                || DesignGeometry.Name(design, was.Table) is not { } table)
            {
                continue;
            }

            TableLayoutPanelCellPosition cell = was.Table.GetCellPosition(control);
            if (cell != was.Cell && cell is { Column: >= 0, Row: >= 0 })
            {
                edits.Add((table, editor => editor.SetCell(name, table, cell.Column, cell.Row)));
            }

            foreach ((string property, int now, int then) in ((string, int, int)[])[("ColumnSpan", was.Table.GetColumnSpan(control), was.ColumnSpan), ("RowSpan", was.Table.GetRowSpan(control), was.RowSpan)])
            {
                if (now != then)
                {
                    edits.Add((table, editor => editor.SetExtender(table, property, name, now == 1 ? null : now.ToString(CultureInfo.InvariantCulture))));
                }
            }
        }

        return edits;
    }

    /// <summary>
    ///  Writes a collection of components a designer's change left (a strip's items after an item was added, moved or
    ///  deleted): the whole collection as one <c>AddRange</c>, or, for a collection of an inherited component,
    ///  only the items that are not the base class's, which the base's code adds itself. Every write of such a
    ///  collection by a designer's change goes through here, so the base's items are never written a second time.
    /// </summary>
    internal static void WriteItems(DesignerCodeEditor editor, LoadedDesign? design, string owner, string member, IReadOnlyList<string> items, string elementType)
    {
        if (design?.Find(owner) is { } component && design.BaseItems(component, member) is { } baseItems)
        {
            HashSet<string> baseNames = [.. baseItems.OfType<IComponent>().Select(c => "this." + DesignGeometry.Name(design, c))];
            editor.SetCollectionTail(owner, member, [.. items.Where(item => !baseNames.Contains(item))], elementType);
            return;
        }

        editor.SetCollection(owner, member, items, elementType);
    }

    /// <summary>
    ///  Loads the design again from its unchanged source after a designer's code left it changed without a written
    ///  change, keeping the designers' failures reported so far (a reload starts with new designers), and tells the
    ///  client. Called with the edit gate held.
    /// </summary>
    private async Task RestoreAsync(DesignDocument document, DesignerFile file)
    {
        Diagnostic[] faults = await _ui.InvokeAsync(() => document.DesignerFaults.ToArray()).ConfigureAwait(false);
        IReadOnlyList<Diagnostic> diagnostics = await ReloadAsync(document, _project?.Current).ConfigureAwait(false);
        await _ui.InvokeAsync(() => document.DesignerFaults.AddRange(faults)).ConfigureAwait(false);
        await _session.NotifyAsync(RpcMethods.DiagnosticsUpdate, new DiagnosticsUpdateParams(document.Id, [.. diagnostics, .. faults]), CancellationToken.None).ConfigureAwait(false);
        await KeepSelectionAsync(document, file).ConfigureAwait(false);
    }

    /// <summary>
    ///  A component a designer created, as code: every property it serializes (visible to the serializer and not at its
    ///  default), and its place among its parent's controls (last: behind its siblings, as a new tab goes after the others).
    /// </summary>
    /// <param name="resx">
    ///  The .resx values of a Localizable form's change, or null when the form is not Localizable: the component's
    ///  localizable values are added there under its name, and its code applies them
    ///  (<c>resources.ApplyResources(this.x, "x")</c>).
    /// </param>
    /// <param name="images">
    ///  Receives the images the component has (a standard item's): each is an entry of the form's .resx, which its code
    ///  reads (<c>resources.GetObject("x.Image")</c>), as Visual Studio writes it. Null: images are not written.
    /// </param>
    private static NewComponent New(LoadedDesign design, IComponent component, List<DesignerFile.LocalizedValue>? resx = null, List<(string Key, byte[] Bytes)>? images = null)
    {
        string name = component.Site?.Name ?? throw new RpcException(RpcErrorCodes.InternalError, "A created component has no name.");
        int resxBefore = resx?.Count ?? 0;
        List<(string, string)> properties = SerializedProperties(component, resx);
        if (images is not null)
        {
            foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(component))
            {
                if (!typeof(System.Drawing.Image).IsAssignableFrom(property.PropertyType) || property.IsReadOnly || property.SerializationVisibility != DesignerSerializationVisibility.Visible
                    || !property.ShouldSerializeValue(component) || property.GetValue(component) is not System.Drawing.Image image)
                {
                    continue;
                }

                string key = $"{name}.{property.Name}";
                using MemoryStream png = new();
                image.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                images.Add((key, png.ToArray()));
                properties.RemoveAll(p => p.Item1 == property.Name);
                resx?.RemoveAll(v => v.Name == key);
                properties.Add((property.Name, $"(({CodeValueWriter.TypeName(property.PropertyType)})(resources.GetObject(\"{key}\")))"));
            }
        }

        IReadOnlyList<string> statements = resx is not null && HasLocalizableProperties(component) ? [DesignerCodeEditor.ApplyResourcesCall(name)] : [];
        string? applyAt = FirstResxProperty(name, resx?.Skip(resxBefore) ?? []);

        string typeName = CodeValueWriter.TypeName(component.GetType());
        if (component is not Control control)
        {
            string? arguments = component.GetType().GetConstructor([typeof(IContainer)]) is not null ? "this.components" : null;
            return new NewComponent(name, typeName, null, properties, arguments, IsControl: false) { SupportsInitialize = component is ISupportInitialize, Statements = statements, ApplyResourcesAt = applyAt };
        }

        Control? parent = control.Parent;
        string? parentName = parent is null || parent == design.Root ? null : DesignGeometry.Name(design, parent);
        bool last = parent is not null && parent.Controls.Count > 1 && parent.Controls.IndexOf(control) == parent.Controls.Count - 1;
        return new NewComponent(name, typeName, parentName, properties) { AtBack = last, SupportsInitialize = component is ISupportInitialize, Statements = statements, ApplyResourcesAt = applyAt };
    }

    /// <summary>
    ///  The properties a component's code sets: visible to the serializer, not read-only and not at their default, with
    ///  their values as code. A control's Visible and Enabled are design-time values, written only when false (a tab page
    ///  reports them as always set: its own Visible and Enabled have no default). Name is included. With
    ///  <paramref name="resx"/> (a Localizable form), the localizable values go there, under the component's name,
    ///  and are left out of the code.
    /// </summary>
    /// <param name="component">The component, or the plain object, whose properties are written.</param>
    /// <param name="resx">For a Localizable form: receives the localizable values.</param>
    /// <param name="skipped">Receives the properties that have a value no code can be written for.</param>
    internal static List<(string Property, string Code)> SerializedProperties(object component, List<DesignerFile.LocalizedValue>? resx = null, List<string>? skipped = null)
    {
        List<(string, string)> properties = [];
        foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(component))
        {
            if (property.IsReadOnly || property.SerializationVisibility != DesignerSerializationVisibility.Visible || property.DesignTimeOnly || !property.ShouldSerializeValue(component))
            {
                continue;
            }

            object? value = property.GetValue(component);
            // A control the outline's eye hides is not hidden in the code.
            if (component is Control && property.Name is nameof(Control.Visible) or nameof(Control.Enabled) && (value is true || (property.Name == nameof(Control.Visible) && IsHiddenOnSurface(component))))
            {
                continue;
            }

            // A grid column's Width at its default (100), or set by Fill, is not written, as Visual Studio's column
            // designer leaves it out.
            if (component is DataGridViewColumn column && property.Name == nameof(DataGridViewColumn.Width)
                && (value is 100 || column.InheritedAutoSizeMode == DataGridViewAutoSizeColumnMode.Fill))
            {
                continue;
            }

            try
            {
                // A reference to another component of the design, or to the form (an error provider's ContainerControl,
                // which it takes from the designer host when sited): this.name, or this, as Visual Studio writes it.
                string code = ReferenceTo(component, value) ?? CodeValueWriter.Write(value);
                if (resx is not null && (component as IComponent)?.Site?.Name is { } key && ResxValueOf(key, property, value) is { } localized)
                {
                    resx.Add(localized);
                    continue;
                }

                properties.Add((property.Name, code));
            }
            catch (NotSupportedException)
            {
                // A value with no code form (no instance descriptor) is not written, as Visual Studio skips it.
                skipped?.Add(property.Name);
            }
        }

        return properties;
    }

    /// <summary>The code of <paramref name="value"/> when it is a component of the same design as <paramref name="component"/>: <c>this</c> for the form, <c>this.name</c> for another; null otherwise.</summary>
    private static string? ReferenceTo(object component, object? value)
    {
        if (value is not IComponent { Site: { } site } referenced || component is not IComponent { Site: { } own } || site.Container != own.Container)
        {
            return null;
        }

        return own.GetService(typeof(IDesignerHost)) is IDesignerHost host && host.RootComponent == referenced ? "this"
            : site.Name is { Length: > 0 } name ? "this." + name : null;
    }

    /// <summary>
    ///  Whether a table's rows, columns and cells are the .resx's: the table is a localized component whose
    ///  .resx has its <c>LayoutSettings</c>, or whose code has no style statement at all. A localized table whose
    ///  styles are statements (one the toolbox added, one of a form the Localizable switch made localizable) is edited
    ///  as any table: being localized does not put the styles in the .resx.
    /// </summary>
    internal static bool TableInResx(DesignerFile file, string table)
        => LocalizedKey(file, table) is { } key
            && (ResxData.AllNames(file.ResxText).Contains(key + ".LayoutSettings")
                || !file.Editor.Code.Statements.Any(s => s.Kind == StatementKind.Call && s.Component == table && s.Member is "RowStyles.Add" or "RowStyles.AddRange" or "ColumnStyles.Add" or "ColumnStyles.AddRange"));

    /// <summary>
    ///  The one rule of where a new component's value goes in a Localizable form: the value of a
    ///  <c>[Localizable(true)]</c> property is a .resx value under the component's name; null for any other property
    ///  (it is written as code). Used for what a designer's code adds, what the toolbox adds, and the Localizable switch.
    /// </summary>
    internal static DesignerFile.LocalizedValue? ResxValueOf(string key, PropertyDescriptor property, object? value)
        // Not what the designer keeps instead of applying (Visible, Enabled): the call would apply it.
        => property.Attributes[typeof(LocalizableAttribute)] is LocalizableAttribute { IsLocalizable: true } && !DesignerLoader.IsShadowed(isRoot: false, property.Name)
            ? new DesignerFile.LocalizedValue($"{key}.{property.Name}", value is string ? null : ResxData.TypeName(property.PropertyType), value is null ? null : property.Converter.ConvertToInvariantString(value))
            : null;

    /// <summary>Whether a component (or its type) has a localizable property: only then is its <c>resources.ApplyResources</c> call written.</summary>
    internal static bool HasLocalizableProperties(object componentOrType)
        => (componentOrType is Type type ? TypeDescriptor.GetProperties(type) : TypeDescriptor.GetProperties(componentOrType)).Cast<PropertyDescriptor>()
            .Any(p => p.Attributes[typeof(LocalizableAttribute)] is LocalizableAttribute { IsLocalizable: true });

    /// <summary>
    ///  A new component's values as they are written: as code, or, in a Localizable form (<paramref name="resx"/> is
    ///  not null), the localized way: the localizable ones go to <paramref name="resx"/> under its name, the
    ///  rest is code, and its <c>resources.ApplyResources</c> call is the statement returned.
    /// </summary>
    internal static (List<(string Property, string Code)> Properties, List<string> Statements, string? ApplyAt) WrittenValues(string name, Type type, IEnumerable<(string Property, object? Value)> values, List<DesignerFile.LocalizedValue>? resx)
    {
        PropertyDescriptorCollection members = TypeDescriptor.GetProperties(type);
        List<(string, string)> code = [];
        int resxBefore = resx?.Count ?? 0;
        foreach ((string property, object? value) in values)
        {
            if (resx is not null && members[property] is { } descriptor && ResxValueOf(name, descriptor, value) is { Text: not null } localized)
            {
                resx.Add(localized);
                continue;
            }

            code.Add((property, CodeValueWriter.Write(value)));
        }

        return (code, resx is not null && HasLocalizableProperties(type) ? [DesignerCodeEditor.ApplyResourcesCall(name)] : [], FirstResxProperty(name, resx?.Skip(resxBefore) ?? []));
    }

    /// <summary>
    ///  The first, by name, of a new component's properties among the .resx values: where its
    ///  <c>resources.ApplyResources</c> call is written (<see cref="NewComponent.ApplyResourcesAt"/>), as is usual.
    /// </summary>
    private static string? FirstResxProperty(string name, IEnumerable<DesignerFile.LocalizedValue> values)
        => values.Where(v => v.Name.StartsWith(name + ".", StringComparison.Ordinal)).Select(v => v.Name[(name.Length + 1)..]).Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();

    /// <summary>A smart-tag value from the client: JSON, or text read by the property type's converter.</summary>
    private static object? Convert(LoadedDesign design, JsonElement? value, Type type)
    {
        if (value is not { } v || v.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        // A reference to a component: its name in the design, "(none)" for none.
        if (typeof(IComponent).IsAssignableFrom(type) && v.ValueKind == JsonValueKind.String)
        {
            return v.GetString() is not { } name || name is "(none)" or "" ? null
                : design.Find(name) is { } found && type.IsInstanceOfType(found) ? found
                : throw new RpcException(RpcErrorCodes.InvalidParams, $"{name} is not a {type.Name} of the form.");
        }

        if (v.ValueKind == JsonValueKind.String)
        {
            return TypeDescriptor.GetConverter(type).ConvertFromInvariantString(v.GetString()!);
        }

        return v.Deserialize(type);
    }

    /// <summary>A designer failed and was replaced (fault isolation): its document reports it, with the stack trace.</summary>
    /// <summary>
    ///  A component's Designer attribute names a designer that is not there (a design assembly missing): said once per
    ///  designer in the document's problems and in the log; the built-in designer stands in.
    /// </summary>
    private void OnDesignerNotFound(IComponent component, string designer)
    {
        // .NET's own DataSet names one that exists in Visual Studio only.
        if (designer.Contains(", Microsoft.VSDesigner,", StringComparison.Ordinal))
        {
            return;
        }

        DesignDocument? document;
        lock (_open)
        {
            document = _open.Values.Select(e => e.Document).FirstOrDefault(d => d.File?.Design?.Container == component.Site?.Container);
        }

        if (document is null)
        {
            return;
        }

        string message = $"The designer {designer} that {component.GetType().FullName} names was not found (its design assembly is missing next to the control's assembly and in its package): the default designer is used.";
        if (document.DesignerFaults.Any(d => d.Message == message))
        {
            return;
        }

        _logger.LogWarning("{Message}", message);
        document.DesignerFaults.Add(new Diagnostic(DiagnosticSeverity.Warning, "WFD6003", message) { ComponentId = component.Site?.Name });
        _ = _session.NotifyAsync(RpcMethods.DiagnosticsUpdate, new DiagnosticsUpdateParams(document.Id, [.. document.LoadDiagnostics, .. document.DesignerFaults]), CancellationToken.None);
    }

    private void OnDesignerFaulted(IComponent component, Type designer, Exception exception)
    {
        DesignDocument? document;
        lock (_open)
        {
            document = _open.Values.Select(e => e.Document).FirstOrDefault(d => d.File?.Design?.Container == component.Site?.Container);
        }

        if (document is null)
        {
            return;
        }

        string name = component.Site?.Name ?? component.GetType().Name;
        document.DesignerFaults.Add(new Diagnostic(DiagnosticSeverity.Warning, "WFD6001",
            $"The designer {designer.FullName} of {name} failed and was replaced by the default designer: {exception}") { ComponentId = name });
        _ = _session.NotifyAsync(RpcMethods.DiagnosticsUpdate, new DiagnosticsUpdateParams(document.Id, [.. document.LoadDiagnostics, .. document.DesignerFaults]), CancellationToken.None);
    }
}

/// <summary>How far a run of a designer's code got (<c>DocumentHost.DesignerChange</c>).</summary>
internal sealed class DesignerRun
{
    /// <summary>The designer's code was called: the live design may have changed.</summary>
    public bool Started { get; set; }

    /// <summary>The run ended as meant: what the code recorded is in the source (or it recorded nothing).</summary>
    public bool Completed { get; set; }

    /// <summary>The source changed.</summary>
    public bool Written { get; set; }

    /// <summary>The editor the designer's code asked the host to open when the run has ended (<see cref="DesignUi"/>), or null.</summary>
    public (string Component, string Property)? Editor { get; set; }

    /// <summary>The designer's commands the code asked for through the design's <see cref="IMenuCommandService"/> or <see cref="System.ComponentModel.Design.Serialization.IDesignerSerializationService"/>: run when the run has ended.</summary>
    public IReadOnlyList<string> Commands { get; set; } = [];

    /// <summary>What the designer's code said through the design's <see cref="DesignUi"/> (ShowMessage, ShowError) so far: reported when the run has ended.</summary>
    public IReadOnlyList<Diagnostic> Messages { get; set; } = [];

    /// <summary>The live design may differ from the source: the code ran and the run did not end as meant.</summary>
    public bool Diverged => Started && !Completed;
}
