// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WinFormsNT.Design;
using WinFormsNT.Designer.ProjectSystem;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;
using ProtocolToolboxItem = WinFormsNT.Designer.Protocol.Messages.ToolboxItem;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The toolbox, adding components and the clipboard (Phase 5.3): <c>toolbox/list</c>, <c>component/add</c>,
///  <c>clipboard/copy</c>, <c>clipboard/cut</c>, <c>clipboard/paste</c> and their commands.
/// </summary>
public sealed partial class DocumentHost
{
    public const string CopyCommand = "edit.copy";
    public const string CutCommand = "edit.cut";
    public const string PasteCommand = "edit.paste";

    /// <summary>
    ///  The winforms-nt types the toolbox offers, found in its assemblies (the editor catalog's audit lists their
    ///  properties). Without a project: those of System.Windows.Forms.
    /// </summary>
    internal static IReadOnlyList<Type> BuiltInToolboxTypes() => [.. WinFormsNTAssemblies(null).SelectMany(OfferedTypes)];

    private void RegisterToolbox(RpcSession session)
    {
        session.Handle<ToolboxListParams, ToolboxListResult>(RpcMethods.ToolboxList, ListToolboxAsync);
        session.Handle<ComponentAddParams, ComponentAddResult>(RpcMethods.ComponentAdd, AddComponentAsync);
        session.Handle<ComponentsRef, object>(RpcMethods.ClipboardCopy, async (p, c) =>
        {
            await CopyAsync(p!.DocumentId, p.ComponentIds).ConfigureAwait(false);
            return null;
        });
        session.Handle<ComponentsRef, object>(RpcMethods.ClipboardCut, async (p, c) =>
        {
            (_, DesignerFile cutFile) = Editable(p!.DocumentId);
            RefuseInherited(cutFile, p.ComponentIds, "cut");
            await CopyAsync(p.DocumentId, p.ComponentIds).ConfigureAwait(false);
            return await EditAsync(p.DocumentId, f => DeleteChange(f, p.ComponentIds), c).ConfigureAwait(false);
        });
        session.Handle<ClipboardPasteParams, ClipboardPasteResult>(RpcMethods.ClipboardPaste, (p, c) => PasteAsync(p!.DocumentId, p.ParentId, c));
    }

    private async ValueTask<ToolboxListResult?> ListToolboxAsync(ToolboxListParams? parameters, CancellationToken cancellationToken)
    {
        (_, DesignerFile file) = Editable(parameters!.DocumentId);
        ProjectLoadContext? context = _project?.Current;
        string? selected = parameters.ComponentId;
        IReadOnlyList<ToolboxCategory> categories = await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            IComponent? where = design.Root is null ? null : ContainerAt(design, selected);
            return ToolboxCategories(context, where is null ? null : type => Takes(design, where, type));
        }).ConfigureAwait(false);
        return new ToolboxListResult(categories);
    }

    /// <summary>
    ///  Whether a component of <paramref name="type"/> may be added to <paramref name="where"/> (the context: the selected
    ///  container, else the nearest container of the selection, else the root; <see cref="ContainerAt"/>), by the
    ///  [ToolboxItemFilter]s of the type and of the context component and its designer (<see cref="FiltersAllow"/>); a
    ///  designer that implements <see cref="WinFormsNT.Design.IToolboxUser"/> decides when a Custom filter asks it. UI thread.
    /// </summary>
    internal static bool Takes(LoadedDesign design, IComponent where, Type type)
    {
        ComponentDesigner whereDesigner = ComponentDesigners.Of(design, where);
        ToolboxItemFilterAttribute[] designer = [.. TypeDescriptor.GetAttributes(where).OfType<ToolboxItemFilterAttribute>(), .. TypeDescriptor.GetAttributes(whereDesigner).OfType<ToolboxItemFilterAttribute>()];
        ToolboxItemFilterAttribute[] item;
        try
        {
            item = [.. TypeDescriptor.GetAttributes(type).OfType<ToolboxItemFilterAttribute>()];
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            return false;
        }

        return FiltersAllow(item, designer, () => ComponentDesigners.Call<ComponentDesigner, bool>(design, where, d => d is not WinFormsNT.Design.IToolboxUser user || user.GetToolSupported(type)));
    }

    /// <summary>
    ///  Visual Studio's rules for [ToolboxItemFilter]: an item is refused when a Require filter of either side has no
    ///  filter of the same string on the other, or when a filter string both share is Prevent on either side. It is asked
    ///  for (<paramref name="custom"/>: the root designer's IToolboxUser) when the designer has a Custom filter, or the
    ///  item a Custom filter whose string the designer shares. Allow filters change nothing.
    /// </summary>
    internal static bool FiltersAllow(IReadOnlyCollection<ToolboxItemFilterAttribute> item, IReadOnlyCollection<ToolboxItemFilterAttribute> designer, Func<bool> custom)
    {
        static bool Has(IEnumerable<ToolboxItemFilterAttribute> side, string filter) => side.Any(f => string.Equals(f.FilterString, filter, StringComparison.Ordinal));
        if (designer.Any(d => d.FilterType == ToolboxItemFilterType.Require && !Has(item, d.FilterString))
            || item.Any(i => i.FilterType == ToolboxItemFilterType.Require && !Has(designer, i.FilterString)))
        {
            return false;
        }

        bool ask = designer.Any(d => d.FilterType == ToolboxItemFilterType.Custom);
        foreach (ToolboxItemFilterAttribute i in item)
        {
            foreach (ToolboxItemFilterAttribute d in designer.Where(d => string.Equals(d.FilterString, i.FilterString, StringComparison.Ordinal)))
            {
                if (i.FilterType == ToolboxItemFilterType.Prevent || d.FilterType == ToolboxItemFilterType.Prevent)
                {
                    return false;
                }

                ask |= i.FilterType == ToolboxItemFilterType.Custom;
            }
        }

        return !ask || custom();
    }

    /// <summary>
    ///  The toolbox: what winforms-nt's assemblies offer (<see cref="OfferedTypes"/>), then the project's own
    ///  assemblies, its packages' and its project references'. No type is listed by name. A type is in the category its
    ///  [Category] names; else winforms-nt's are in the category of their kind (<see cref="KindCategory"/>), and the others
    ///  in their assembly's, as Visual Studio's "&lt;Assembly&gt; Components". winforms-nt's categories come first, in
    ///  alphabetical order; each lists its items by name. Without a build: winforms-nt's System.Windows.Forms only. UI thread.
    /// </summary>
    /// <remarks>An item <paramref name="takes"/> refuses is listed disabled (ToolboxItem.Disabled), as Visual Studio greys it.</remarks>
    internal static IReadOnlyList<ToolboxCategory> ToolboxCategories(ProjectLoadContext? context, Func<Type, bool>? takes = null)
    {
        List<(string Name, List<(Type Type, ProtocolToolboxItem Item)> Items)> categories = [];
        void Add(Type type, Func<string> category)
        {
            string name;
            ProtocolToolboxItem item;
            try
            {
                name = category();
                item = Item(type, context);
                if (takes is not null && !takes(type))
                {
                    // The context does not take it ([ToolboxItemFilter]): listed, greyed.
                    item = item with { Disabled = true };
                }
            }
            catch (Exception ex) when (IsLoadFailure(ex))
            {
                // A type that cannot be inspected (a dependency missing) is not offered.
                return;
            }

            int at = categories.FindIndex(c => c.Name == name);
            if (at < 0)
            {
                categories.Add((name, []));
                at = categories.Count - 1;
            }

            categories[at].Items.Add((type, item));
        }

        foreach (Type type in WinFormsNTAssemblies(context).SelectMany(OfferedTypes))
        {
            Add(type, () => WinFormsNTCategory(type));
        }

        categories.Sort((x, y) => string.CompareOrdinal(x.Name, y.Name));
        foreach (Assembly assembly in context?.DesignAssemblies() ?? [])
        {
            string assemblyCategory = $"{assembly.GetName().Name} Components";
            foreach (Type type in OfferedTypes(assembly))
            {
                Add(type, () => OwnCategory(type) ?? assemblyCategory);
            }
        }

        return [.. categories.Select(c => new ToolboxCategory(c.Name,
            [.. c.Items.OrderBy(i => i.Type.Name, StringComparer.Ordinal).ThenBy(i => i.Type.FullName, StringComparer.Ordinal).Select(i => i.Item)]))];
    }

    /// <summary>
    ///  winforms-nt's assemblies: System.Windows.Forms and the others its package brings (WebView2's...), as the
    ///  project's deps file names them, those the server can load (it shares winforms-nt with the project).
    /// </summary>
    private static IReadOnlyList<Assembly> WinFormsNTAssemblies(ProjectLoadContext? context)
    {
        Assembly forms = typeof(Control).Assembly;
        List<Assembly> result = [forms];
        if (context?.Origin(forms.GetName().Name!) is { } package)
        {
            foreach (string name in context.AssembliesOf(package))
            {
                try
                {
                    Assembly assembly = System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(name));
                    if (!result.Contains(assembly))
                    {
                        result.Add(assembly);
                    }
                }
                catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException or ArgumentException)
                {
                    // Not loadable on this platform: it offers nothing.
                }
            }
        }

        return result;
    }

    /// <summary>
    ///  The types of an assembly the toolbox offers: its <see cref="IsToolboxType">toolbox types</see> but those hidden by
    ///  what they say of themselves: [Browsable(false)] or [Obsolete] (winforms-nt's MainMenu, DataGrid...), and the roots
    ///  of documents (forms, and a user control, which declares its root designer), unless the type itself asks for a
    ///  toolbox item (a print preview dialog). Whether a type is an item is its [ToolboxItem]'s to say, read inherited as
    ///  Visual Studio reads it (<see cref="IsToolboxType"/>): winforms-nt marks its base and helper types
    ///  [ToolboxItem(false)].
    /// </summary>
    private static IEnumerable<Type> OfferedTypes(Assembly assembly)
    {
        return ExportedTypes(assembly).Where(Offered);

        // A type whose attributes or base types cannot be loaded is not offered.
        static bool Offered(Type type)
        {
            try
            {
                return IsToolboxType(type)
                    && type.GetCustomAttribute<BrowsableAttribute>() is not { Browsable: false }
                    && type.GetCustomAttribute<EditorBrowsableAttribute>() is not { State: EditorBrowsableState.Never }
                    && type.GetCustomAttribute<ObsoleteAttribute>() is null
                    && (type.GetCustomAttribute<ToolboxItemAttribute>(inherit: false) is not null || !IsDocumentRoot(type));
            }
            catch (Exception ex) when (IsLoadFailure(ex))
            {
                return false;
            }
        }

        static bool IsDocumentRoot(Type type)
            => typeof(Form).IsAssignableFrom(type)
                || type.GetCustomAttributes<DesignerAttribute>(inherit: false).Any(d => d.DesignerBaseTypeName.StartsWith(typeof(System.ComponentModel.Design.IRootDesigner).FullName!, StringComparison.Ordinal));
    }

    /// <summary>The category of a winforms-nt type: its own [Category] ("Modern"), else that of its kind.</summary>
    internal static string WinFormsNTCategory(Type type) => OwnCategory(type) ?? KindCategory(type);

    /// <summary>The category a type names itself ([Category] on the type), or null.</summary>
    private static string? OwnCategory(Type type)
        => type.GetCustomAttribute<CategoryAttribute>() is { Category: { Length: > 0 } category } ? category : null;

    /// <summary>
    ///  The category of a winforms-nt type by its kind: Printing when its default property is a print document; Data
    ///  when it binds a list (a binding source, a data source or binding source by default, [ComplexBindingProperties] on
    ///  a control); Menus &amp; Toolbars for a tool strip; Containers for a control whose designer takes children or that
    ///  is made of panels (a split container); Dialogs for a common dialog; else Common Controls or Components.
    /// </summary>
    private static string KindCategory(Type type)
    {
        bool isControl = typeof(Control).IsAssignableFrom(type);
        PropertyDescriptor? defaultProperty = TypeDescriptor.GetDefaultProperty(type);
        if (defaultProperty is not null && typeof(System.Drawing.Printing.PrintDocument).IsAssignableFrom(defaultProperty.PropertyType))
        {
            return "Printing";
        }

        if (typeof(BindingSource).IsAssignableFrom(type)
            || defaultProperty is not null && (typeof(BindingSource).IsAssignableFrom(defaultProperty.PropertyType)
                || defaultProperty.Attributes[typeof(AttributeProviderAttribute)] is AttributeProviderAttribute { TypeName: { } provider }
                    && provider.StartsWith(typeof(IListSource).FullName!, StringComparison.Ordinal))
            || isControl && type.GetCustomAttribute<ComplexBindingPropertiesAttribute>() is { DataSource.Length: > 0 })
        {
            return "Data";
        }

        if (typeof(ToolStrip).IsAssignableFrom(type))
        {
            return "Menus & Toolbars";
        }

        if (isControl && (typeof(ParentControlDesigner).IsAssignableFrom(WinFormsNT.Design.Designers.BuiltInDesigners.DesignerType(type, isRoot: false))
            || type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Any(p => typeof(Panel).IsAssignableFrom(p.PropertyType) && p.GetIndexParameters().Length == 0)))
        {
            return "Containers";
        }

        return typeof(CommonDialog).IsAssignableFrom(type) ? "Dialogs" : isControl ? "Common Controls" : "Components";
    }

    /// <summary>The winforms-nt package the designer runs (the project's, ProjectHost.ServerWinFormsNTVersion), or null.</summary>
    private static string? WinFormsNTVersion { get; } = ProjectHost.ServerWinFormsNTVersion is { Length: > 0 } v ? v : null;

    /// <summary>
    ///  A toolbox item with what its tooltip shows: the full name, the assembly and its version, the type's description
    ///  and where it comes from (winforms-nt, the project, a NuGet package or a project reference).
    /// </summary>
    internal static ProtocolToolboxItem Item(Type type, ProjectLoadContext? context)
    {
        Assembly assembly = type.Assembly;
        AssemblyName name = assembly.GetName();
        string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion is { } informational
            ? informational.Split('+')[0]
            : name.Version?.ToString() ?? "";
        if (assembly == typeof(Control).Assembly && WinFormsNTVersion is { } package)
        {
            version = package;
        }

        string origin = assembly == typeof(Control).Assembly ? $"WinForms-NT (package IceTeaGroup.WinForms-NT {version})" : OriginOf(assembly, context);
        string? description = type.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()?.Description;
        return new ProtocolToolboxItem(type.FullName!, type.Name)
        {
            Description = string.IsNullOrEmpty(description) ? null : description,
            FullName = type.FullName,
            Assembly = $"{name.Name} {version}",
            Origin = origin,
            // A vendor's own image ([ToolboxBitmap] or Type.Icon.png); winforms-nt's controls embed none.
            Icon = assembly == typeof(Control).Assembly ? null : ToolboxIcons.For(type),
        };
    }

    /// <summary>Where an assembly of a design comes from, as the toolbox's tooltip says it: the project, a NuGet package or a project reference.</summary>
    internal static string OriginOf(Assembly assembly, ProjectLoadContext? context)
        => context is not null && string.Equals(assembly.GetName().Name, context.Outputs.AssemblyName, StringComparison.OrdinalIgnoreCase) ? $"This project ({Path.GetFileName(context.Outputs.ProjectPath)})"
            : context?.Origin(assembly.GetName().Name!) switch
            {
                { Kind: "package" } p => $"NuGet package {p.Library} {p.Version}",
                { Kind: "project" } p => $"Project reference {p.Library}",
                _ => $"Referenced assembly {Path.GetFileName(assembly.Location)}",
            };

    private static Type[] ExportedTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetExportedTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return [.. ex.Types.OfType<Type>()];
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            // A dependency of the assembly is missing: it offers nothing.
            return [];
        }
    }

    /// <summary>A type or assembly that cannot be loaded or inspected (a dependency missing, another platform's).</summary>
    internal static bool IsLoadFailure(Exception ex)
        => ex is FileNotFoundException or FileLoadException or BadImageFormatException or TypeLoadException or NotSupportedException or MissingMemberException or CustomAttributeFormatException;

    /// <summary>
    ///  Refuses a toolbox item the container it goes in does not take (<paramref name="parentId"/>'s container, else the
    ///  root; [ToolboxItemFilter], <see cref="Takes"/>).
    /// </summary>
    private async ValueTask RefuseNotTakenAsync(DesignerFile file, Type type, string? parentId)
    {
        if (!await _ui.InvokeAsync(() => file.Design!.Root is null || Takes(file.Design, ContainerAt(file.Design, parentId), type)).ConfigureAwait(false))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{type.Name} cannot be added here: its [ToolboxItemFilter] and the container's do not match.");
        }
    }

    /// <summary>
    ///  A type the toolbox offers: a public, concrete component that can be created and is not hidden from the toolbox
    ///  ([DesignTimeVisible(false)], or [ToolboxItem(false)] as <see cref="ToolboxItemHides"/> reads it).
    /// </summary>
    private static bool IsToolboxType(Type type)
        => type is { IsPublic: true, IsAbstract: false, IsGenericTypeDefinition: false }
            && typeof(IComponent).IsAssignableFrom(type)
            && (type.GetConstructor(Type.EmptyTypes) is not null || type.GetConstructor([typeof(IContainer)]) is not null)
            && !ToolboxItemHides(type)
            && type.GetCustomAttribute<DesignTimeVisibleAttribute>() is not { Visible: false };

    /// <summary>
    ///  Whether [ToolboxItem] hides a type, as the three designers read it (WinForms, WPF, MAUI): the nearest declaration
    ///  up the base chain decides; false hides, true or none shows. A false declared in another assembly than the type's
    ///  own does not hide it: winforms-nt marks Control, ScrollableControl and ContainerControl false and each of its
    ///  items true, and a user's or a vendor's control derived from them is still an item.
    /// </summary>
    internal static bool ToolboxItemHides(Type type)
    {
        for (Type? t = type; t is not null; t = t.BaseType)
        {
            if (t.GetCustomAttribute<ToolboxItemAttribute>(inherit: false) is { } attribute)
            {
                return attribute.ToolboxItemTypeName.Length == 0 && t.Assembly == type.Assembly;
            }
        }

        return false;
    }

    /// <summary>
    ///  Adds a component from the toolbox at a place on the surface (a click: the default size; a drag: the dragged
    ///  rectangle), in the container under it, with Visual Studio's initial values; it becomes the selection.
    /// </summary>
    private async ValueTask<ComponentAddResult?> AddComponentAsync(ComponentAddParams? parameters, CancellationToken cancellationToken)
    {
        ComponentAddParams p = parameters!;
        (DesignDocument document, DesignerFile file) = Editable(p.DocumentId);
        if (p.ParentId is { } addParent)
        {
            RefuseReadOnlyInherited(file, [addParent]);
        }

        ProjectLoadContext? context = _project?.Current;
        Type type = new TypeResolver(context?.DesignAssemblies() ?? []).Resolve(p.ToolboxItemId) is { } t && IsToolboxType(t)
            ? t
            : throw new RpcException(RpcErrorCodes.NotFound, $"No toolbox item {p.ToolboxItemId}.");
        await RefuseNotTakenAsync(file, type, p.ParentId).ConfigureAwait(false);

        LayoutPlace? place = null;
        // The controls a container drawn around them takes in: their names and their locations in it.
        List<(string Id, Point Location)> taken = [];
        // The components its designer adds with it (NewComponentValues.AddChild: a tab control's pages), after it.
        List<NewComponent> children = [];
        // In a Localizable form the component is written the localized way, as one a designer's code adds (// D-387): its localizable values, and its children's, are these .resx values.
        List<DesignerFile.LocalizedValue>? resx = IsLocalizable(file) ? [] : null;
        NewComponent component = await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            string name = UniqueName(file, ComponentBaseName(type), 1);
            string typeName = CodeValueWriter.TypeName(type);
            bool takesContainer = type.GetConstructor([typeof(IContainer)]) is not null;
            using Container holder = new();
            using IComponent instance = (IComponent)(type.GetConstructor(Type.EmptyTypes) is not null ? Activator.CreateInstance(type)! : Activator.CreateInstance(type, holder)!);

            // A component sited by a designer host takes what it needs from it (an error provider's ContainerControl is
            // the form): sited so for its values, as the usual surface sites it, and the references it took written
            // (this.errorProvider1.ContainerControl = this;). Not a control: its site would join it to the surface.
            List<(string Property, string Code)> references = [];
            if (instance is not Control && design.Container.Services.GetService(typeof(System.ComponentModel.Design.IDesignerHost)) is System.ComponentModel.Design.IDesignerHost designerHost)
            {
                try
                {
                    instance.Site = new HostedSite(instance, name, designerHost);
                    references = DesignReferences(design, instance);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    references = [];
                }
                finally
                {
                    try
                    {
                        instance.Site = null;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        // Nothing to undo: the instance is only read.
                    }
                }
            }

            // The designer's initial values (Text = name for buttons, labels and group boxes; AutoSize...), its child
            // components and collection items, through the same public API a vendor's designer uses. The host names the
            // children: the type's name with the first free number, as the component itself is named. Everything that
            // can fail by the designer's doing is inside: its own code, a child it asks for that cannot be created, a
            // value that has no code.
            (List<(string Property, object? Value)> Values, List<string> Statements, List<NewComponent> Children, List<DesignerFile.LocalizedValue> Resx) Designed(ComponentDesigner designer)
            {
                HashSet<string> named = [name];
                string NameChild(Type childType)
                {
                    ArgumentNullException.ThrowIfNull(childType);
                    string childName = UniqueName(file, ComponentBaseName(childType), 1, named);
                    named.Add(childName);
                    return childName;
                }

                NewComponentValues values = new(name, NameChild);
                designer.InitializeNewComponent(values);
                List<NewComponent> added = [];
                List<DesignerFile.LocalizedValue> childResx = [];
                List<string> itemStatements = NewComponentParts(values, type, added, resx is null ? null : childResx);
                // A value that has no code fails here, with the designer that gave it.
                foreach (KeyValuePair<string, object?> value in values.Values)
                {
                    CodeValueWriter.Write(value.Value);
                }

                return ([.. values.Values.Select(v => (v.Key, v.Value))], itemStatements, added, childResx);
            }

            (List<(string Property, object? Value)> Values, List<string> Statements, List<NewComponent> Children, List<DesignerFile.LocalizedValue> Resx) designed;
            try
            {
                designed = Designed(ComponentDesigners.Of(instance, isRoot: false));
            }
            catch (Exception ex) when (ex is not RpcException)
            {
                // A third-party designer failed: the built-in one gives the values (fault isolation). The names
                // the failed one took for children are free again (each attempt names from the start).
                designed = Designed(Design.Designers.BuiltInDesigners.Create(instance, isRoot: false));
            }

            children.AddRange(designed.Children);
            resx?.AddRange(designed.Resx);
            bool supportsInitialize = typeof(ISupportInitialize).IsAssignableFrom(type);
            if (DesignGeometry.InTray(instance))
            {
                // Components that take a container (Timer, ToolTip...) join the form's components container.
                (List<(string Property, string Code)> written, List<string> applied, string? applyAt) = WrittenValues(name, type, designed.Values, resx);
                written.AddRange(references.Where(r => !written.Any(w => w.Property == r.Property)));
                return new NewComponent(name, typeName, null, written, takesContainer ? "this.components" : null, IsControl: false)
                {
                    ApplyResourcesAt = applyAt,
                    SupportsInitialize = supportsInitialize,
                    Statements = [.. applied, .. designed.Statements],
                };
            }

            Control sample = (Control)instance;
            Control parent = ContainerAt(design, p.ParentId);
            Rectangle client = DesignSnapLines.ClientBounds(parent, document.Form);
            // Each dimension given is kept, the other is the control's default: an agent sets only a TextBox's width.
            Size size = new(
                p.Bounds.Width >= 1 ? (int)Math.Round(p.Bounds.Width) : sample.Width,
                p.Bounds.Height >= 1 ? (int)Math.Round(p.Bounds.Height) : sample.Height);
            Point location = new((int)Math.Round(p.Bounds.X) - client.X, (int)Math.Round(p.Bounds.Y) - client.Y);
            // A control that docks by itself (the runtime's DockingAttribute, AutoDock: a split container), alone in a
            // container that is neither a layout panel nor the root, fills it: no Location, no Size. Decided
            // after the designer's values: one that sets Dock itself is placed as it asks.
            bool placedByLayout = parent is TableLayoutPanel or FlowLayoutPanel;
            bool fills = !placedByLayout && parent != design.Root
                && type.GetCustomAttribute<DockingAttribute>(inherit: true)?.DockingBehavior == DockingBehavior.AutoDock
                && !parent.Controls.Cast<Control>().Any(c => DesignGeometry.Name(design, c) is not null)
                && !designed.Values.Exists(v => v.Property == nameof(Control.Dock));
            // A layout panel places its children itself: no Location.
            List<(string Property, object? Value)> properties = placedByLayout || fills ? [] : [("Location", location)];
            properties.Add(("Name", name));
            if (fills)
            {
                properties.Add((nameof(Control.Dock), DockStyle.Fill));
            }
            else
            {
                properties.Add(("Size", size));
            }

            // After the parent's highest tab index, as a pasted control gets.
            properties.Add(("TabIndex", parent.Controls.Count == 0 ? 0 : parent.Controls.Cast<Control>().Max(c => c.TabIndex) + 1));
            // The designer's values win over the placement's (one that sets Size or Location).
            properties.RemoveAll(h => designed.Values.Exists(v => v.Property == h.Property));
            properties.AddRange(designed.Values);
            List<string> statements = designed.Statements;

            // A panel or a group box drawn around controls of its parent takes them in, as in Visual Studio: the
            // controls wholly inside the drawn rectangle move into it, where they are on the surface.
            if (p.Bounds.Width >= 1 && p.Bounds.Height >= 1 && sample is GroupBox or Panel && sample is not TableLayoutPanel and not FlowLayoutPanel && parent is not TableLayoutPanel and not FlowLayoutPanel)
            {
                Rectangle drawn = new(location.X + client.X, location.Y + client.Y, size.Width, size.Height);
                sample.Size = size;
                Size border = new((sample.Width - sample.ClientSize.Width) / 2, (sample.Height - sample.ClientSize.Height) / 2);
                foreach (Control child in parent.Controls)
                {
                    Rectangle r = DesignGeometry.Bounds(child, document.Form);
                    if (DesignGeometry.Name(design, child) is { } childName && !IsLocked(file, childName) && drawn.Contains(r))
                    {
                        taken.Add((childName, new Point(r.X - drawn.X - border.Width, r.Y - drawn.Y - border.Height)));
                    }
                }
            }

            // A layout panel places it where it is dropped: a table's cell, a flow's position.
            Point at = p.Bounds.Width >= 1 && p.Bounds.Height >= 1 ? new Point((int)Math.Round(p.Bounds.X + (p.Bounds.Width / 2)), (int)Math.Round(p.Bounds.Y + (p.Bounds.Height / 2))) : new Point((int)Math.Round(p.Bounds.X), (int)Math.Round(p.Bounds.Y));
            string parentName = DesignGeometry.Name(design, parent)!;
            place = parent switch
            {
                TableLayoutPanel table => TablePlace(design, table, document.Form, sample, at, parentName),
                FlowLayoutPanel flow => new LayoutPlace(parentName, FlowIndexAt(design, flow, document.Form, at, null), null, null),
                _ => null,
            };

            (List<(string Property, string Code)> writtenValues, List<string> appliedResources, string? appliedAt) = WrittenValues(name, type, properties, resx);
            return new NewComponent(name, typeName, parent == design.Root ? null : DesignGeometry.Name(design, parent), writtenValues)
            {
                ApplyResourcesAt = appliedAt,
                SupportsInitialize = supportsInitialize,
                Statements = [.. appliedResources, .. statements],
            };
        }).ConfigureAwait(false);

        await EditAsync(p.DocumentId, f => f.Apply($"Add {component.Name}", editor =>
        {
            // The component and what its designer adds with it, in the one transaction.
            editor.AddComponents([component, .. children]);
            place?.Apply(editor, component.Name);
            foreach ((string id, Point at) in taken)
            {
                editor.SetParent(id, component.Name);
                editor.SetProperty(id, "Location", CodeValueWriter.Write(at));
            }
        }, localizedChange: resx), cancellationToken, announceAdded: true).ConfigureAwait(false);
        document.SetSelection([component.Name]);
        await NotifySelectionAsync(document, file).ConfigureAwait(false);

        // The smart tag opens by itself when one of the new component's action lists asks for it (AutoShow).
        bool showActions = await _ui.InvokeAsync(() => file.Design is { } design && design.Find(component.Name) is { } added
            && ComponentDesigners.Call<ComponentDesigner, bool>(design, added, d => d.ActionLists.Any(l => l.AutoShow))).ConfigureAwait(false);
        return new ComponentAddResult(component.Name) { ShowActions = showActions ? true : null };
    }

    /// <summary>A new component's name without its number: the type's name with a small first letter (<c>tabPage</c>).</summary>
    private static string ComponentBaseName(Type type) => char.ToLowerInvariant(type.Name[0]) + type.Name[1..];

    /// <summary>The name a component of the type named <paramref name="typeName"/> starts from (a full name: its last part, without generic arity).</summary>
    private static string TypeBaseName(string typeName)
    {
        string name = typeName.Split('[', ',')[0];
        name = name[(name.LastIndexOfAny(['.', '+']) + 1)..];
        int arity = name.IndexOf('`');
        name = arity > 0 ? name[..arity] : name;
        return name.Length == 0 ? "component" : char.ToLowerInvariant(name[0]) + name[1..];
    }

    /// <summary>
    ///  What a designer adds with a new component of <paramref name="type"/> (API level 2). Its collection items
    ///  (<see cref="NewComponentValues.AddItem"/>) are returned as statements of the component's section, one
    ///  <c>this.x.Collection.Add(item);</c> each. Its child components (<see cref="NewComponentValues.AddChild"/>) are
    ///  appended to <paramref name="components"/>, each with its own children after it: a control that goes into
    ///  <c>Controls</c> (or a tab page into <c>TabPages</c>) is parented with <c>Controls.Add</c>, in the order added;
    ///  any other child is added to its collection by a statement of the parent's section. What the designer asks for
    ///  and cannot be written (a type that is no component, a collection the component does not have, a child that is
    ///  no control without a collection) is its failure, an <see cref="InvalidOperationException"/> as any it throws.
    /// </summary>
    /// <param name="resx">For a Localizable form: receives the children's localizable values.</param>
    private static List<string> NewComponentParts(NewComponentValues values, Type type, List<NewComponent> components, List<DesignerFile.LocalizedValue>? resx = null)
    {
        PropertyDescriptorCollection members = TypeDescriptor.GetProperties(type);
        List<string> statements = [];
        foreach ((string collection, object item) in values.Items)
        {
            if (members[collection] is null)
            {
                throw new InvalidOperationException($"The designer of {type.Name} adds an item to {collection}, which {type.Name} does not have.");
            }

            statements.Add($"this.{values.Name}.{collection}.Add({CodeValueWriter.Write(item)});");
        }

        int index = 0;
        foreach (NewComponentChild child in values.Children)
        {
            Type childType = child.Type;
            string collection = child.Collection ?? nameof(Control.Controls);
            bool takesContainer = childType.GetConstructor([typeof(IContainer)]) is not null;
            if (!typeof(IComponent).IsAssignableFrom(childType) || childType.IsAbstract || (childType.GetConstructor(Type.EmptyTypes) is null && !takesContainer))
            {
                throw new InvalidOperationException($"The designer of {type.Name} adds a {childType.Name}, which is not a component that can be created.");
            }

            if (child.Collection is null && !typeof(Control).IsAssignableFrom(childType))
            {
                throw new InvalidOperationException($"The designer of {type.Name} adds a {childType.Name} without naming the collection it goes into: only a control goes into Controls.");
            }

            if (members[collection] is null)
            {
                throw new InvalidOperationException($"The designer of {type.Name} adds a {childType.Name} to {collection}, which {type.Name} does not have.");
            }

            NewComponentValues childValues = child.Values;
            bool isControl = typeof(Control).IsAssignableFrom(childType);
            // A tab control's pages are its child controls: the source parents them with Controls.Add.
            bool inControls = isControl && (collection == nameof(Control.Controls) || (collection == nameof(TabControl.TabPages) && typeof(TabControl).IsAssignableFrom(type)));
            List<(string Property, object? Value)> properties = [];
            if (TypeDescriptor.GetProperties(childType)["Name"] is { IsReadOnly: false })
            {
                properties.Add(("Name", childValues.Name));
            }

            if (inControls)
            {
                // A tab page is placed and sized by its tab control; another child has its type's own size.
                if (!typeof(TabPage).IsAssignableFrom(childType) && !childValues.Values.Any(v => v.Key == nameof(Control.Size)) && childType.GetConstructor(Type.EmptyTypes) is not null)
                {
                    using Control sample = (Control)Activator.CreateInstance(childType)!;
                    properties.Add((nameof(Control.Size), sample.Size));
                }

                if (!childValues.Values.Any(v => v.Key == nameof(Control.TabIndex)))
                {
                    properties.Add((nameof(Control.TabIndex), index));
                }

                index++;
            }
            else
            {
                statements.Add($"this.{values.Name}.{collection}.Add(this.{childValues.Name});");
            }

            properties.AddRange(childValues.Values.Select(v => (v.Key, v.Value)));
            int at = components.Count;
            components.Add(null!);
            List<string> childStatements = NewComponentParts(childValues, childType, components, resx);
            (List<(string Property, string Code)> written, List<string> applied, string? applyAt) = WrittenValues(childValues.Name, childType, properties, resx);
            components[at] = new NewComponent(childValues.Name, CodeValueWriter.TypeName(childType), inControls ? values.Name : null, written, !isControl && takesContainer ? "this.components" : null, inControls)
            {
                ApplyResourcesAt = applyAt,
                SupportsInitialize = typeof(ISupportInitialize).IsAssignableFrom(childType),
                Statements = [.. applied, .. childStatements],
                // In the order added: each behind the one before it (Controls.Add order is front first).
                AtBack = true,
            };
        }

        return statements;
    }

    /// <summary>The container for a drop on <paramref name="id"/>: itself, or its nearest container, or the root.</summary>
    private static Control ContainerAt(LoadedDesign design, string? id)
    {
        Control root = (Control)design.Root;
        for (Control? c = id is null ? root : design.Find(id) as Control; c is not null; c = c.Parent)
        {
            if (c == root || DesignGeometry.IsContainer(design, c) && DesignGeometry.Name(design, c) is not null)
            {
                return c;
            }
        }

        return root;
    }

    /// <summary>
    ///  The names a new component cannot take: the file's fields and the locals of InitializeComponent, the root's
    ///  and the container's, and every component of the design, inherited ones too (a base class's field has no field in
    ///  the derived file).
    /// </summary>
    private static HashSet<string> NamesInUse(DesignerFile file)
        => [.. file.Editor.Code.DeclaredNames, file.Editor.Code.ClassName, "components",
            .. file.Design?.Container.Components.Cast<IComponent>().Select(c => c.Site?.Name).OfType<string>() ?? []];

    /// <summary><paramref name="baseName"/> followed by the first number from <paramref name="from"/> that no field, component or the root uses.</summary>
    private static string UniqueName(DesignerFile file, string baseName, int from, ICollection<string>? taken = null)
    {
        HashSet<string> used = [.. NamesInUse(file), .. taken ?? []];
        for (int n = from; ; n++)
        {
            if (!used.Contains(baseName + n))
            {
                return baseName + n;
            }
        }
    }

    /// <summary>Copies components to the designer's clipboard (<see cref="Copies"/>), with the document they come from.</summary>
    private async Task CopyAsync(int documentId, IReadOnlyList<string> ids)
    {
        (DesignDocument document, DesignerFile file) = Editable(documentId);
        List<ClipboardComponent> items = await _ui.InvokeAsync(() => Copies(file, ids)).ConfigureAwait(false);
        if (items.Count > 0)
        {
            _registry.Clipboard.Set(items, document.Path);
            await _session.NotifyAsync(RpcMethods.CommandsChanged, new CommandsChangedParams(documentId, CommandStates(document, file)), CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///  The copy half of the clipboard (also Ctrl-drag's, which does not touch the clipboard): components (with their
    ///  designed descendants) as the code that creates them: the creation's type and arguments, every property set, the
    ///  other statements of their sections (collections) except layout calls. On the UI thread.
    /// </summary>
    private static List<ClipboardComponent> Copies(DesignerFile file, IReadOnlyList<string> ids)
    {
        string root = file.Editor.Code.ClassName;
        LoadedDesign design = file.Design!;
        DesignerCode code = file.Editor.Code;
        List<ClipboardComponent> list = [];
        HashSet<string> copied = [];

        // The components that are locals of InitializeComponent: the clipboard names them as fields are named
        // (this.label1), which is what pasting renames and the writer turns back for the file it writes into.
        HashSet<string> locals = [.. code.Locals.Select(l => l.Name).Where(l => file.Editor.IsLocal(l) && design.Container.Find(l) is not null)];

        void Copy(IComponent component, string? parent)
        {
            if (DesignGeometry.Name(design, component) is not { } name || name == root || !copied.Add(name))
            {
                return;
            }

            // Its creation: a field's assignment, or a local's declaration (a copy of a local is a local).
            bool isLocal = locals.Contains(name);
            DesignerStatement? create = isLocal
                ? code.Locals.First(l => l.Name == name).Statement
                : code.Statements.FirstOrDefault(s => s.Kind == StatementKind.Create && s.Component == name);
            string typeName;
            string? arguments;
            List<(string, string)> properties = [];
            List<string> statements = [];
            // The copied code as syntax: what is looked through for the value locals it names.
            List<Microsoft.CodeAnalysis.SyntaxNode> copiedCode = [];
            // The components it holds in a collection (a list view's columns, a strip's items): copied with it.
            List<IComponent> owned = [];
            // new T(...), or a target-typed new(...), whose type is the field's or the local's declaration's.
            string? createdType = create is null ? null : code.CreatedTypeName(create);
            if (createdType is not null && create!.Value is BaseObjectCreationExpressionSyntax creation)
            {
                typeName = createdType;
                arguments = creation.ArgumentList is { Arguments.Count: > 0 } a ? string.Join(", ", a.Arguments.Select(argument => DesignerCode.Qualify(argument, locals))) : null;
                if (creation.ArgumentList is { } creationArguments)
                {
                    copiedCode.Add(creationArguments);
                }

                // A component of a Localizable form (resources.ApplyResources(this.x, "x")) has its values in
                // the .resx, under its own name: its copy is made from the live values, as an inherited one's is, so
                // it neither loses them nor shares the original's keys.
                bool localized = LocalizedKey(file, name) is not null;
                foreach (DesignerStatement s in code.Statements.Where(s => s.Component == name))
                {
                    if (s.Kind == StatementKind.Assign && s.Member is { } member && member != "Name")
                    {
                        if (!localized)
                        {
                            properties.Add((member, DesignerCode.Qualify(s.Value!, locals)));
                            copiedCode.Add(s.Value!);
                        }
                    }
                    else if (s.Kind == StatementKind.Call && !s.IsLayoutCall && !IsControlsAdd(s.Member) && !IsLayoutOfAPart(s.Member) && !s.Node.ToString().Contains(".ApplyResources(", StringComparison.Ordinal))
                    {
                        // Not the Controls.Add of its children, nor of its parts' (splitContainer1.Panel1.Controls.Add):
                        // the copies of the children are added to the copy, the originals stay where they are.
                        statements.Add(DesignerCode.Qualify(s.Node, locals));
                        copiedCode.Add(s.Node);

                        // this.listView1.Columns.AddRange(new ColumnHeader[] { this.nameColumn }): the column is the
                        // list view's alone. Its copy goes to the copy (the names follow), or the paste would take it
                        // from the original.
                        if (s.Member is { } collection && (collection.EndsWith(".Add", StringComparison.Ordinal) || collection.EndsWith(".AddRange", StringComparison.Ordinal)))
                        {
                            owned.AddRange(AddedComponents(s.Node).Select(n => design.Find(n)).OfType<IComponent>().Where(c => DesignGeometry.InTray(c) && c != component && c != design.Root));
                        }
                    }
                }

                if (localized)
                {
                    properties.AddRange(SerializedProperties(component).Where(p => p.Property != "Name"));
                }
            }
            else if (design.InheritanceOf(component) != System.ComponentModel.InheritanceLevel.NotInherited)
            {
                // A copy of an inherited component is the form's own: no statement creates it here, so it is
                // made from its live values (its type, and every property it serializes, as a new component's).
                Type type = component.GetType();
                typeName = type.FullName!.Replace('+', '.');
                arguments = DesignGeometry.InTray(component) && type.GetConstructor([typeof(IContainer)]) is not null ? "this.components" : null;
                properties.AddRange(SerializedProperties(component).Where(p => p.Property != "Name"));
            }
            else
            {
                return;
            }

            // The values the copied code reads from the form's .resx (an image): copied with it, as the file has them.
            List<ClipboardResource> resources = [];
            foreach (string key in properties.Select(p => p.Item2).Concat(statements).SelectMany(c => ResourceKey().Matches(c).Select(m => m.Groups["key"].Value)).Distinct())
            {
                if (ResxData.GetRaw(file.ResxText, key) is { } raw)
                {
                    resources.Add(new ClipboardResource(key, raw.Attributes, raw.Value));
                }
            }

            Control? control = component as Control;
            list.Add(new ClipboardComponent(name, typeName, arguments, control is not null, parent, properties, statements)
            {
                QualifiedTypeName = CodeValueWriter.TypeName(component.GetType()),
                Resources = resources,
                Locals = ValueLocals(file, copiedCode, locals),
                SupportsInitialize = component is ISupportInitialize,
                IsLocal = isLocal,
                HasName = TypeDescriptor.GetProperties(component)["Name"] is { IsReadOnly: false },
                // Where a top-level copy was: what a paste places it by.
                SourceParent = parent is null && control?.Parent is { } from ? DesignGeometry.Name(design, from) : null,
                Bounds = control?.Bounds ?? default,
                TabIndex = control?.TabIndex ?? 0,
                IsDocked = control is not null && control.Dock != DockStyle.None,
            });
            if (control is not null)
            {
                // Children back to front: pasting adds each in front of the previous, which restores the z-order.
                foreach (Control child in control.Controls.Cast<Control>().Reverse())
                {
                    if (DesignGeometry.IsPart(design, child) && DesignGeometry.Name(design, child) is { } part)
                    {
                        // A part (a split container's Panel1) is not copied, it comes with its control: what it
                        // contains is, as children of the copy's part.
                        foreach (Control inner in child.Controls.Cast<Control>().Reverse())
                        {
                            Copy(inner, part);
                        }
                    }
                    else
                    {
                        Copy(child, name);
                    }
                }
            }

            foreach (IComponent item in owned)
            {
                Copy(item, name);
            }
        }

        // Top-level copies back to front too (Controls order is front first).
        foreach (string id in ids.Where(id => design.Find(id) is not null).OrderByDescending(id => design.Find(id) is Control c && c.Parent is { } p ? p.Controls.IndexOf(c) : -1))
        {
            if (design.Find(id) is { } component)
            {
                Copy(component, null);
            }
        }

        return list;
    }

    /// <summary>
    ///  The value locals copied code names: the locals of InitializeComponent that are not components (a list
    ///  view's groups, the items of a list of plain objects, a cell style), named bare, with those their own
    ///  declarations and statements name. Not the resource manager (a paste makes sure the form has one), and not a
    ///  local declared without a type and a creation to read it from.
    /// </summary>
    private static List<ClipboardLocal> ValueLocals(DesignerFile file, IEnumerable<Microsoft.CodeAnalysis.SyntaxNode> copied, HashSet<string> componentLocals)
    {
        DesignerCode code = file.Editor.Code;
        List<ClipboardLocal> found = [];
        HashSet<string> seen = [];
        Queue<Microsoft.CodeAnalysis.SyntaxNode> pending = new(copied);
        while (pending.TryDequeue(out Microsoft.CodeAnalysis.SyntaxNode? node))
        {
            foreach (IdentifierNameSyntax identifier in node.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
            {
                string name = identifier.Identifier.Text;
                if (componentLocals.Contains(name) || !file.Editor.IsLocal(name) || !IsBareReference(identifier)
                    || code.Locals.FirstOrDefault(l => l.Name == name) is not { Statement.Value: { } creation } local
                    || local.TypeName.Contains("ResourceManager", StringComparison.Ordinal))
                {
                    continue;
                }

                string type = local.TypeName == "var" && creation is ObjectCreationExpressionSyntax created ? created.Type.ToString() : local.TypeName;
                if (type == "var" || !seen.Add(name))
                {
                    continue;
                }

                List<DesignerStatement> own = [.. code.Statements.Where(s => s.Component == name && s.Kind is StatementKind.Assign or StatementKind.Call)];
                found.Add(new ClipboardLocal(name, type, DesignerCode.Qualify(creation, componentLocals), [.. own.Select(s => DesignerCode.Qualify(s.Node, componentLocals))]));
                pending.Enqueue(creation);
                own.ForEach(s => pending.Enqueue(s.Node));
            }
        }

        return found;
    }

    /// <summary>Whether an identifier names a local or a field bare (<c>listViewGroup1</c>, not <c>this.listViewGroup1</c>, a member of something or a type).</summary>
    private static bool IsBareReference(IdentifierNameSyntax identifier)
        => DesignerCode.IsReference(identifier) && !(identifier.Parent is MemberAccessExpressionSyntax member && member.Name == identifier);

    /// <summary>Code with the given locals named anew (bare names only, by the syntax tree: a string that holds a name is left alone).</summary>
    private static string RenameLocals(string code, IReadOnlyDictionary<string, string> names)
    {
        if (!names.Any(n => n.Key != n.Value && code.Contains(n.Key, StringComparison.Ordinal)))
        {
            return code;
        }

        // An expression, a list of arguments, or statements (as DesignerCodeEditor reads the code it is given).
        bool statements = code.AsSpan().TrimEnd().EndsWith(";");
        string prefix = statements ? "{" : "_(";
        Microsoft.CodeAnalysis.SyntaxNode root = statements
            ? Microsoft.CodeAnalysis.CSharp.SyntaxFactory.ParseStatement($"{prefix}{code}}}")
            : Microsoft.CodeAnalysis.CSharp.SyntaxFactory.ParseExpression($"{prefix}{code})");
        foreach (IdentifierNameSyntax identifier in root.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Where(i => names.ContainsKey(i.Identifier.Text) && IsBareReference(i)).OrderByDescending(i => i.SpanStart))
        {
            int at = identifier.SpanStart - prefix.Length;
            code = string.Concat(code.AsSpan(0, at), names[identifier.Identifier.Text], code.AsSpan(at + identifier.Span.Length));
        }

        return code;
    }

    /// <summary>Whether a call's member is a control's (or one of its parts') <c>Controls.Add</c> or <c>Controls.AddRange</c>.</summary>
    private static bool IsControlsAdd(string? member)
        => member is "Controls.Add" or "Controls.AddRange"
            || member is not null && (member.EndsWith(".Controls.Add", StringComparison.Ordinal) || member.EndsWith(".Controls.AddRange", StringComparison.Ordinal));

    /// <summary>Whether a call's member is a layout call of a part (<c>Panel1.SuspendLayout</c>): the paste's writer has no use for it.</summary>
    private static bool IsLayoutOfAPart(string? member)
        => member is not null && (member.EndsWith(".SuspendLayout", StringComparison.Ordinal) || member.EndsWith(".ResumeLayout", StringComparison.Ordinal) || member.EndsWith(".PerformLayout", StringComparison.Ordinal));

    /// <summary>
    ///  The components a collection's <c>Add</c> or <c>AddRange</c> statement adds by name: its arguments, or the
    ///  elements of an array among them, that are <c>this.name</c> or a bare name (a local). A component named inside
    ///  another expression (<c>new Binding("Text", this.source, ...)</c>) is used, not owned.
    /// </summary>
    private static IEnumerable<string> AddedComponents(Microsoft.CodeAnalysis.SyntaxNode statement)
    {
        if (statement is not ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call })
        {
            yield break;
        }

        foreach (ExpressionSyntax argument in call.ArgumentList.Arguments.Select(a => a.Expression))
        {
            IEnumerable<ExpressionSyntax> elements = argument switch
            {
                ArrayCreationExpressionSyntax { Initializer: { } initializer } => initializer.Expressions,
                ImplicitArrayCreationExpressionSyntax implicitArray => implicitArray.Initializer.Expressions,
                CollectionExpressionSyntax list => list.Elements.OfType<ExpressionElementSyntax>().Select(e => e.Expression),
                _ => [argument],
            };
            foreach (ExpressionSyntax element in elements)
            {
                if (element is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: IdentifierNameSyntax field })
                {
                    yield return field.Identifier.Text;
                }
                else if (element is IdentifierNameSyntax local)
                {
                    yield return local.Identifier.Text;
                }
            }
        }
    }

    /// <summary>A value read from the form's .resx in designer code: <c>resources.GetObject("pictureBox1.Image")</c>.</summary>
    [GeneratedRegex("""\bresources\.Get(?:Object|String)\(\s*"(?<key>[^"\\]+)"\s*\)""")]
    private static partial Regex ResourceKey();

    /// <summary>
    ///  Pastes the clipboard into a container (the given one, the selected container, or the root), placed by the rules
    ///  of <see cref="Pastes"/>; the pasted components become the selection.
    /// </summary>
    private async ValueTask<ClipboardPasteResult?> PasteAsync(int documentId, string? parentId, CancellationToken cancellationToken)
    {
        (DesignDocument document, DesignerFile file) = Editable(documentId);
        if (parentId is not null)
        {
            RefuseReadOnlyInherited(file, [parentId]);
        }

        (IReadOnlyList<ClipboardComponent> items, string? source) = _registry.Clipboard.Content;
        if (items.Count == 0)
        {
            return new ClipboardPasteResult([]);
        }

        PastePlan plan = await _ui.InvokeAsync(() =>
        {
            Control parent = ContainerAt(file.Design!, parentId ?? document.PrimarySelection);
            return Pastes(document, file, items, parent, sameDocument: string.Equals(source, document.Path, StringComparison.Ordinal), at: null);
        }).ConfigureAwait(false);

        await EditAsync(documentId, f => f.Apply("Paste", plan.Apply, resxChange: plan.ResxChange(f.Editor.Code.NewLine)), cancellationToken, announceAdded: true).ConfigureAwait(false);
        document.SetSelection(plan.TopLevel);
        await NotifySelectionAsync(document, file).ConfigureAwait(false);
        return new ClipboardPasteResult(plan.TopLevel);
    }

    /// <summary>
    ///  What a paste writes: the components, as one batch, the cells or flow positions a layout panel gives them, and
    ///  the .resx values their code reads (each under the copy's own key).
    /// </summary>
    /// <param name="Components">The new components, in the order they are written.</param>
    /// <param name="Places">The cell or the flow position of those a layout panel places.</param>
    /// <param name="Resources">The .resx values the components' code reads.</param>
    /// <param name="TopLevel">The copies that are neither inside another copy nor owned by one (a column): the selection.</param>
    private sealed record PastePlan(IReadOnlyList<NewComponent> Components, IReadOnlyList<(string Name, LayoutPlace Place)> Places, IReadOnlyList<ClipboardResource> Resources, string[] TopLevel)
    {
        public void Apply(DesignerCodeEditor editor)
        {
            if (Resources.Count > 0)
            {
                // The pasted code reads the form's .resx: the form declares its resource manager.
                editor.EnsureResources();
            }

            // As one batch: a pasted component may name a local pasted after it.
            editor.AddComponents(Components);
            foreach ((string name, LayoutPlace place) in Places)
            {
                place.Apply(editor, name);
            }
        }

        /// <summary>The change of the form's .resx (created when the form has none), or null when the paste has no values for it.</summary>
        /// <remarks>A new .resx takes the code file's line ends, not the system's.</remarks>
        public Func<string?, string?>? ResxChange(string newLine) => Resources.Count == 0
            ? null
            : text => Resources.Aggregate(text ?? ResxMetadata.NewResx(newLine), (resx, r) => ResxData.GetRaw(resx, r.Key) is null ? ResxData.SetRaw(resx, r.Key, r.Attributes, r.Value) : resx);
    }

    /// <summary>
    ///  The paste half of the clipboard (also Ctrl-drag's): copied components as new components of
    ///  <paramref name="parent"/>, under new names where the copied ones are taken (references among the copies follow).
    ///  The top-level controls are placed by this project's rules:
    ///  <list type="number">
    ///   <item>Into the parent they were copied from, in the same document: at their copied locations.</item>
    ///   <item>Into another parent or another form: the group's box centered in the parent's display rectangle (on the grid
    ///    with Snap to Grid), each copy keeping its place in the group; an axis the group does not fit on starts at the
    ///    rectangle's origin.</item>
    ///   <item>Either way the group then steps by the grid while one of its top-left corners is a sibling's.</item>
    ///   <item>A layout panel gives no Location: a flow panel appends them, a table gives them its first free cells in
    ///    reading order (none left: the table places them as it does a control without a cell).</item>
    ///   <item>Their tab indexes follow the parent's highest, in the order of their copied indexes; controls inside a
    ///    pasted container keep theirs.</item>
    ///  </list>
    ///  With <paramref name="at"/> (a drop: the surface bounds of each top-level copy by its copied name) the copies are
    ///  placed there instead of by rules 1 to 3, and one copy dropped on a layout panel goes where it is dropped (a
    ///  table's cell when it is free, a flow's position; with <paramref name="slot"/>, the cell or the position of the
    ///  slot it was dropped in). <paramref name="taken"/>: names other copies of the same edit take. On the UI thread.
    /// </summary>
    private static PastePlan Pastes(DesignDocument document, DesignerFile file, IReadOnlyList<ClipboardComponent> items, Control parent, bool sameDocument, IReadOnlyDictionary<string, Rectangle>? at, IReadOnlyCollection<string>? taken = null, SlotPlace? slot = null)
    {
        LoadedDesign design = file.Design!;
        string targetName = DesignGeometry.Name(design, parent)!;
        string? parentName = parent == design.Root ? null : targetName;
        bool placedByLayout = parent is TableLayoutPanel or FlowLayoutPanel;

        // New names: the copied name when it is free (another form), else the type's name with the first free number,
        // as a new control from the toolbox is named (button3, not okButton1).
        Dictionary<string, string> names = [];
        HashSet<string> inUse = [.. NamesInUse(file), .. taken ?? []];
        foreach (ClipboardComponent item in items)
        {
            bool free = !inUse.Contains(item.Name) && !names.ContainsValue(item.Name);
            names[item.Name] = free ? item.Name : UniqueName(file, TypeBaseName(item.TypeName), 1, [.. names.Values, .. taken ?? []]);
        }

        // The value locals the copies' code names: each copy declares its own, under the copied name when
        // the target has none of it (another form), else its base with the first free number. A list view's copy
        // must not share the original's groups, nor name a local the other form does not declare.
        Dictionary<string, string> localNames = [];
        foreach (ClipboardLocal local in items.SelectMany(i => i.Locals))
        {
            HashSet<string> used = [.. inUse, .. names.Values, .. localNames.Values];
            string baseName = local.Name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            localNames[local.Name] = used.Contains(local.Name)
                ? Enumerable.Range(1, int.MaxValue).Select(n => baseName + n).First(n => !used.Contains(n))
                : local.Name;
        }

        string Rename(string code) => RenameLocals(Regex.Replace(code, @"\bthis\.([A-Za-z_][A-Za-z0-9_]*)\b", m => names.TryGetValue(m.Groups[1].Value, out string? to) ? "this." + to : m.Value), localNames);

        // In another form the code cannot name what was not copied with it (an image list, a context menu, a binding
        // source of the source form): such a property or statement is left out. this.components is every form's.
        bool NamesAnother(string code) => !sameDocument
            && Regex.Matches(code, @"\bthis\.([A-Za-z_][A-Za-z0-9_]*)\b").Any(m => m.Groups[1].Value != "components" && !names.ContainsKey(m.Groups[1].Value));

        // A copy inside a part of a copied control (splitContainer1.Panel1): the part of that control's copy.
        string CopyOf(string parent) => parent.IndexOf('.', StringComparison.Ordinal) is int dot and >= 0 ? names[parent[..dot]] + parent[dot..] : names[parent];

        List<ClipboardResource> resources = [];
        List<ClipboardComponent> top = [.. items.Where(i => i.Parent is null && i.IsControl)];

        // The places of the top-level controls that have one (a docked control is placed by its parent).
        Dictionary<string, Point> locations = [];
        if (!placedByLayout)
        {
            List<ClipboardComponent> placed = [.. top.Where(t => !t.IsDocked)];
            int grid = Math.Max(1, (int)document.Grid.Size);
            if (at is not null)
            {
                Rectangle client = DesignSnapLines.ClientBounds(parent, document.Form);
                foreach (ClipboardComponent item in placed.Where(t => at.ContainsKey(t.Name)))
                {
                    locations[item.Name] = new Point(at[item.Name].X - client.X, at[item.Name].Y - client.Y);
                }
            }
            else if (placed.Count > 0)
            {
                Size offset = Size.Empty;
                if (!sameDocument || top.Any(t => t.SourceParent != targetName))
                {
                    Rectangle box = placed.Select(t => t.Bounds).Aggregate(Rectangle.Union);
                    Rectangle display = parent.DisplayRectangle;
                    Point origin = new(Centered(display.X, display.Width, box.Width), Centered(display.Y, display.Height, box.Height));
                    offset = new Size(origin.X - box.X, origin.Y - box.Y);

                    int Centered(int start, int room, int size)
                    {
                        if (size > room)
                        {
                            return start;
                        }

                        int centered = start + ((room - size) / 2);
                        return document.Grid.SnapToGrid ? Math.Max(start, (int)Math.Round((double)centered / grid, MidpointRounding.AwayFromZero) * grid) : centered;
                    }
                }

                foreach (ClipboardComponent item in placed)
                {
                    locations[item.Name] = item.Bounds.Location + offset;
                }

                // The whole group steps, so the copies keep their places in it.
                HashSet<Point> occupied = [.. parent.Controls.Cast<Control>().Select(c => c.Location)];
                while (locations.Values.Any(occupied.Contains))
                {
                    foreach (string name in locations.Keys.ToList())
                    {
                        locations[name] += new Size(grid, grid);
                    }
                }
            }
        }

        // Tab indexes after the parent's highest, in the order of the copied ones (ties: back to front, as copied).
        Dictionary<string, int> tabIndexes = [];
        int nextTabIndex = parent.Controls.Count == 0 ? 0 : parent.Controls.Cast<Control>().Max(c => c.TabIndex) + 1;
        foreach (ClipboardComponent item in top.OrderBy(t => t.TabIndex))
        {
            tabIndexes[item.Name] = nextTabIndex++;
        }

        // A table's free cells, in reading order.
        Queue<(int Column, int Row)> freeCells = [];
        if (parent is TableLayoutPanel table)
        {
            for (int row = 0; row < table.RowCount; row++)
            {
                for (int column = 0; column < table.ColumnCount; column++)
                {
                    if (table.GetControlFromPosition(column, row) is null)
                    {
                        freeCells.Enqueue((column, row));
                    }
                }
            }
        }

        List<NewComponent> result = [];
        List<(string, LayoutPlace)> places = [];
        // A flow panel appends: its order is the order of Controls, so each copy goes behind the last, the front one
        // first (the copies come back to front; each is followed by what it contains).
        IEnumerable<ClipboardComponent> ordered = parent is FlowLayoutPanel ? FrontFirst(items) : items;
        foreach (ClipboardComponent item in ordered)
        {
            string name = names[item.Name];
            bool isTop = item.Parent is null && item.IsControl;
            // The values read from the .resx go under the copy's own key (pictureBox2.Image), so neither the copy nor
            // the original loses its image when the other is changed or deleted.
            Dictionary<string, string> keys = [];
            foreach (ClipboardResource resource in item.Resources)
            {
                keys[resource.Key] = resource.Key.StartsWith(item.Name + ".", StringComparison.Ordinal) ? name + resource.Key[item.Name.Length..] : resource.Key;
                resources.Add(resource with { Key = keys[resource.Key] });
            }

            string Rekey(string code) => keys.Count == 0 ? code : ResourceKey().Replace(code, m => keys.TryGetValue(m.Groups["key"].Value, out string? key) ? m.Value.Replace($"\"{m.Groups["key"].Value}\"", $"\"{key}\"", StringComparison.Ordinal) : m.Value);

            List<(string Property, string Code)> properties = [.. item.Properties.Where(p => !NamesAnother(p.Code)).Select(p => (p.Property, Rekey(Rename(p.Code))))];
            if (item.HasName)
            {
                properties.Add(("Name", CodeValueWriter.Write(name)));
            }

            if (isTop)
            {
                // A tab index is written when the copy had one, or needs another than the one it has by itself.
                if (properties.Exists(p => p.Property == "TabIndex") || tabIndexes[item.Name] != item.TabIndex)
                {
                    Set("TabIndex", CodeValueWriter.Write(tabIndexes[item.Name]));
                }

                if (placedByLayout)
                {
                    properties.RemoveAll(p => p.Property == "Location");
                }
                else if (locations.TryGetValue(item.Name, out Point location) && (location != Point.Empty || properties.Exists(p => p.Property == "Location")))
                {
                    Set("Location", CodeValueWriter.Write(location));
                }

                void Set(string property, string code)
                {
                    properties.RemoveAll(p => p.Property == property);
                    properties.Add((property, code));
                }
            }

            string? itemParent = item.Parent is null ? parentName : CopyOf(item.Parent);
            // In another form the type is written by its full name: that form's usings may not have the source's.
            string typeName = sameDocument ? item.TypeName : item.QualifiedTypeName ?? item.TypeName;
            result.Add(new NewComponent(name, typeName, item.IsControl ? itemParent : null, properties, item.ConstructorArguments is { } a ? Rename(a) : null, item.IsControl)
            {
                Statements = [.. item.Statements.Where(s => !NamesAnother(s)).Select(s => Rekey(Rename(s)))],
                Locals = [.. item.Locals.Select(l => new NewLocal(localNames[l.Name], l.TypeName, Rekey(Rename(l.CreationCode)), [.. l.Statements.Where(s => !NamesAnother(s)).Select(s => Rekey(Rename(s)))]))],
                SupportsInitialize = item.SupportsInitialize,
                IsLocal = item.IsLocal,
                AtBack = isTop && parent is FlowLayoutPanel,
            });
        }

        // One copy dropped on a layout panel: the cell under the drop when it is free, the flow's position there. Dropped
        // in a slot, the slot names the cell or the position.
        Point? drop = at is not null && top.Count == 1 && at.TryGetValue(top[0].Name, out Rectangle dropped) ? Center(dropped) : null;
        if (drop is { } point && parent is FlowLayoutPanel flow)
        {
            int index = slot?.Index is { } named ? CopyIndex(design, flow, named, design.Find(top[0].Name) as Control) : FlowIndexAt(design, flow, document.Form, point, null);
            places.Add((names[top[0].Name], new LayoutPlace(targetName, index, null, null)));
        }
        else if (drop is { } inTable && parent is TableLayoutPanel cells && (slot?.Cell is { } inSlot ? CellOf(cells, inSlot, top[0].Name) : CellAt(cells, document.Form, inTable)) is var under && cells.GetControlFromPosition(under.Column, under.Row) is null)
        {
            places.Add((names[top[0].Name], new LayoutPlace(targetName, null, under, null)));
        }
        else if (parent is TableLayoutPanel)
        {
            // The cells, in the copies' reading order (by row, then by column of where they were).
            foreach (ClipboardComponent item in top.OrderBy(t => t.Bounds.Y).ThenBy(t => t.Bounds.X))
            {
                if (freeCells.TryDequeue(out (int Column, int Row) cell))
                {
                    places.Add((names[item.Name], new LayoutPlace(targetName, null, cell, null)));
                }
            }
        }

        return new PastePlan(result, places, resources, [.. result.Select(c => c.Name).Where(n => items.Any(i => i.Parent is null && names[i.Name] == n))]);
    }

    /// <summary>
    ///  Ctrl-drag copy: the dragged controls stay where they are and copies of them
    ///  (with what they contain) are added at the dropped bounds, in <paramref name="targetParent"/> or else in each
    ///  one's own parent, by the clipboard's two halves without touching the clipboard. One transaction, "Copy"; the
    ///  copies become the selection. A copy of an inherited control is the form's own. With
    ///  <paramref name="slot"/> (one copy dropped in a slot of the target) the copy takes the slot's place.
    /// </summary>
    private async ValueTask<object?> CopyDropAsync(DesignDocument document, IReadOnlyDictionary<string, Rectangle> bounds, string? targetParent, SlotPlace? slot, CancellationToken cancellationToken)
    {
        DesignerFile file = document.File!;
        if (targetParent is not null)
        {
            RefuseReadOnlyInherited(file, [targetParent]);
        }

        PastePlan plan = await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            Control? target = targetParent is null ? null : design.Find(targetParent) as Control
                ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{targetParent} is not a control.");
            if (target is not null && target != design.Root && !DesignGeometry.IsContainer(design, target))
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{targetParent} does not accept children.");
            }

            List<Control> dragged = [];
            foreach (string id in bounds.Keys)
            {
                Control control = design.Find(id) as Control ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} is not a control.");
                if (control == design.Root || DesignGeometry.IsPart(design, control))
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} cannot be copied.");
                }

                dragged.Add(control);
            }

            // A control dragged with its container is copied with it, once.
            bool IsInsideAnother(Control control)
            {
                for (Control? c = control.Parent; c is not null; c = c.Parent)
                {
                    if (dragged.Contains(c))
                    {
                        return true;
                    }
                }

                return false;
            }

            // The copies go into the drop's target, else each beside its original: one paste per parent.
            List<NewComponent> components = [];
            List<(string, LayoutPlace)> places = [];
            List<ClipboardResource> resources = [];
            List<string> selection = [];
            foreach (IGrouping<Control, Control> group in dragged.Where(c => !IsInsideAnother(c)).GroupBy(c => target ?? c.Parent!))
            {
                if (DesignGeometry.Name(design, group.Key) is not { } groupParent)
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, $"The parent of {DesignGeometry.Name(design, group.First())} is not part of the design: drop the copy on a container.");
                }

                // Also without a target: a copy beside its original is a new child of that parent.
                RefuseReadOnlyInherited(file, [groupParent.Split('.')[0]]);

                List<ClipboardComponent> copies = Copies(file, [.. group.Select(c => DesignGeometry.Name(design, c)!)]);
                PastePlan part = Pastes(document, file, copies, group.Key, sameDocument: true, bounds, [.. components.Select(c => c.Name), .. components.SelectMany(c => c.Locals.Select(l => l.Name))], slot);
                components.AddRange(part.Components);
                places.AddRange(part.Places);
                resources.AddRange(part.Resources);
                selection.AddRange(part.TopLevel);
            }

            return new PastePlan(components, places, resources, [.. selection]);
        }).ConfigureAwait(false);

        if (plan.Components.Count == 0)
        {
            return null;
        }

        object? result = await EditAsync(document.Id, f => f.Apply("Copy", plan.Apply, resxChange: plan.ResxChange(f.Editor.Code.NewLine)), cancellationToken, announceAdded: true).ConfigureAwait(false);
        document.SetSelection(plan.TopLevel);
        await NotifySelectionAsync(document, file).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    ///  The copies with the top-level ones in front-to-back order (they are kept back to front), each still followed by
    ///  the copies it contains.
    /// </summary>
    private static IEnumerable<ClipboardComponent> FrontFirst(IReadOnlyList<ClipboardComponent> items)
    {
        List<List<ClipboardComponent>> groups = [];
        foreach (ClipboardComponent item in items)
        {
            if (item.Parent is null || groups.Count == 0)
            {
                groups.Add([]);
            }

            groups[^1].Add(item);
        }

        groups.Reverse();
        return groups.SelectMany(g => g);
    }

    /// <summary>The site of a new component while it takes its values: its name and the design's designer host.</summary>
    private sealed class HostedSite(IComponent component, string name, System.ComponentModel.Design.IDesignerHost host) : ISite
    {
        public IComponent Component => component;

        public IContainer? Container => null;

        public bool DesignMode => true;

        public string? Name { get => name; set { } }

        public object? GetService(Type serviceType) => serviceType == typeof(System.ComponentModel.Design.IDesignerHost) ? host : null;
    }

    /// <summary>
    ///  The properties of a new component that refer to the form or to another component of the design, as code
    ///  (<c>this</c>, <c>this.name</c>): what it took from its designer host.
    /// </summary>
    private static List<(string Property, string Code)> DesignReferences(LoadedDesign design, IComponent component)
    {
        List<(string, string)> references = [];
        foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(component))
        {
            if (property.IsReadOnly || property.SerializationVisibility != DesignerSerializationVisibility.Visible || !typeof(IComponent).IsAssignableFrom(property.PropertyType))
            {
                continue;
            }

            object? value = property.GetValue(component);
            string? code = value == design.Root ? "this"
                : value is IComponent { Site: { } site } && site.Container == design.Container && DesignGeometry.Name(design, (IComponent)value) is { } referenced ? "this." + referenced
                : null;
            if (code is not null)
            {
                references.Add((property.Name, code));
            }
        }

        return references;
    }
}
