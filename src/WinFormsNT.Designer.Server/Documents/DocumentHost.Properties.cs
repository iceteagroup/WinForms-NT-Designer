// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.ComponentModel.Design;
using System.Globalization;
using System.Text.Json;
using WinFormsNT.Design;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The property grid (Phase 7.1): <c>property/list</c> describes the selection's properties as data;
///  <c>property/set</c> and <c>property/reset</c> change them through their property descriptors, and every property the
///  change touched (recorded by the component change service) is written to the source as one transaction.
///  <c>Name</c> renames the component.
/// </summary>
public sealed partial class DocumentHost
{
    /// <summary>The designer's own property: the component's name (the field in the designer file).</summary>
    private const string NameProperty = "Name";

    private void RegisterProperties(RpcSession session)
    {
        session.Handle<ComponentsRef, PropertyListResult>(RpcMethods.PropertyList, ListPropertiesAsync);
        session.Handle<PropertySetParams, object>(RpcMethods.PropertySet, SetPropertyAsync);
        session.Handle<PropertyResetParams, object>(RpcMethods.PropertyReset, ResetPropertyAsync);
    }

    private async ValueTask<PropertyListResult?> ListPropertiesAsync(ComponentsRef? parameters, CancellationToken cancellationToken)
    {
        (_, DesignerFile file) = Editable(parameters!.DocumentId);
        return await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            IComponent[] components = [.. parameters.ComponentIds.Select(id => Component(design, id))];
            List<PropertyItem> items = components.Length == 0 ? [] : Describe(design, components);
            int at = Math.Min(1, items.Count);
            if (LockedItem(file, parameters.ComponentIds, components) is { } locked)
            {
                items.Insert(at++, locked);
            }

            // The rows the source answers (GenerateMember, Modifiers), in place of a property of the
            // component with their name.
            foreach (PropertyItem item in DesignItems(file, parameters.ComponentIds, components).Concat(RootDesignItems(file, parameters.ComponentIds)))
            {
                if (items.FindIndex(i => i.Name == item.Name) is int same and >= 0)
                {
                    items.RemoveAt(same);
                    at -= same < at ? 1 : 0;
                }

                items.Insert(at++, item);
            }

            // (ApplicationSettings), as a property grid has it for a bindable component, in its Data category.
            if (components is [System.Windows.Forms.IBindableComponent bindable])
            {
                items.Add(ApplicationSettingsItem(bindable, Settings()));
            }

            // A component inherited from a private field of the base class is shown read-only.
            bool readOnly = components.Any(c => DesignGeometry.IsReadOnlyInherited(design, c));
            return new PropertyListResult(readOnly ? ReadOnlyItems(items) : items)
            {
                HasPropertyPages = !readOnly && components is [var only] && HasPropertyPages(only),
            };
        }).ConfigureAwait(false);
    }

    /// <summary>The properties the grid shows for the components: the ones they all have, with mixed values left blank.</summary>
    private static List<PropertyItem> Describe(LoadedDesign design, IComponent[] components)
    {
        List<PropertyItem> items = [];
        if (components.Length == 1)
        {
            string name = DesignGeometry.Name(design, components[0])!;
            // The root's name is its class's; a part's (splitContainer1.Panel1) is its control's property.
            bool isRoot = components[0] == design.Root || DesignGeometry.IsPart(design, components[0]);
            // An inherited component's name is its base class's field.
            bool inherited = components[0] != design.Root && design.InheritanceOf(components[0]) != InheritanceLevel.NotInherited;
            items.Add(new PropertyItem(NameProperty, "(Name)", "Design", typeof(string).FullName!, name, IsReadOnly: isRoot || inherited, IsDefault: false, PropertyEditorKind.None)
            {
                Description = "The name of the component in code.",
                Value = JsonSerializer.SerializeToElement(name),
            });
        }

        PropertyDescriptorCollection first = Browsable(components[0]);
        bool rootSelected = components.Any(c => c == design.Root);
        foreach (PropertyDescriptor property in first)
        {
            // The type descriptor's own rows for the extender providers in the container: the designer lists those
            // itself, after these ("ToolTip on toolTip1").
            if (property.Attributes[typeof(ExtenderProvidedPropertyAttribute)] is ExtenderProvidedPropertyAttribute { Provider: not null })
            {
                continue;
            }

            if (property.Name == NameProperty)
            {
                continue;
            }

            // The root form or user control is not placed in a parent: no Anchor, Dock or tab order, as in
            // Visual Studio.
            if (rootSelected && s_rootHidden.Contains(property.Name))
            {
                continue;
            }

            // A control's data bindings (DB.3): a row per bindable property, with the binding picker.
            if (property.Name == "DataBindings")
            {
                if (components is [System.Windows.Forms.IBindableComponent bindable] && bindable != design.Root)
                {
                    items.Add(DataBindingsItem(bindable));
                }

                continue;
            }

            PropertyDescriptor[] all = [.. components.Select(c => Browsable(c)[property.Name]).OfType<PropertyDescriptor>().Where(p => p.PropertyType == property.PropertyType)];
            if (all.Length != components.Length || Item(design, components, all, property.Name) is not { } item)
            {
                continue;
            }

            items.Add(item);
        }

        // A table layout panel's Columns and Rows: winforms-nt hides its
        // ColumnStyles and RowStyles from the grid, and a property grid has these two rows, whose "…" opens the Column
        // and Row Styles dialog.
        if (components is [System.Windows.Forms.TableLayoutPanel table])
        {
            foreach ((string name, string display) in ((string, string)[])[(nameof(table.ColumnStyles), "Columns"), (nameof(table.RowStyles), "Rows")])
            {
                if (items.TrueForAll(i => i.Name != name) && TypeDescriptor.GetProperties(table)[name] is { } styles && Item(design, components, [styles], name) is { } item)
                {
                    items.Add(item with { DisplayName = display, Category = "Layout", Value = null, Children = null, IsDefault = true });
                }
            }
        }

        // Extender properties ("ToolTip on toolTip1") of one component.
        if (components.Length == 1)
        {
            items.AddRange(ExtenderItems(design, components[0]));
        }

        return items;
    }

    /// <summary>The properties the root does not show: they place a control in its parent.</summary>
    private static readonly HashSet<string> s_rootHidden = ["Anchor", "Dock", "TabIndex", "TabStop"];

    /// <summary>
    ///  The value as its type editor paints it in the grid: a color's swatch, an image's thumbnail (by the
    ///  designer: winforms-nt has no image editor), a PNG data URI of 20 x 14 pixels; null when there is none.
    /// </summary>
    private static string? PaintValue(ITypeDescriptorContext context, PropertyDescriptor property, object? value)
    {
        if (value is null)
        {
            return null;
        }

        try
        {
            System.Drawing.Design.UITypeEditor? editor = value is System.Drawing.Image ? null : DropDownEditor(context, property) ?? property.GetEditor(typeof(System.Drawing.Design.UITypeEditor)) as System.Drawing.Design.UITypeEditor;
            if (value is not System.Drawing.Image && (editor is null || !editor.GetPaintValueSupported(context)))
            {
                return null;
            }

            using System.Drawing.Bitmap bitmap = new(20, 14, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bitmap))
            {
                System.Drawing.Rectangle bounds = new(0, 0, 19, 13);
                if (value is System.Drawing.Image image)
                {
                    float scale = Math.Min(19f / Math.Max(1, image.Width), 13f / Math.Max(1, image.Height));
                    int w = Math.Max(1, (int)(image.Width * scale)), h = Math.Max(1, (int)(image.Height * scale));
                    g.DrawImage(image, new System.Drawing.Rectangle((19 - w) / 2, (13 - h) / 2, w, h));
                }
                else
                {
                    editor!.PaintValue(new System.Drawing.Design.PaintValueEventArgs(context, value, g, bounds));
                }

                g.DrawRectangle(System.Drawing.Pens.Black, bounds);
            }

            using MemoryStream png = new();
            bitmap.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            return "data:image/png;base64," + System.Convert.ToBase64String(png.ToArray());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static PropertyDescriptorCollection Browsable(object component) => TypeDescriptor.GetProperties(component, [BrowsableAttribute.Yes]);

    /// <summary>
    ///  A collection's text in the grid: its number of items ("(3 Items)", "(1 Item)", "(0 Items)") where its converter
    ///  says only "(Collection)", so a collection with items does not look empty. The client translates it.
    /// </summary>
    internal static string? CollectionText(TypeConverter converter, object? value, string? text)
    {
        if (value is not ICollection collection || converter is not CollectionConverter && text != "(Collection)")
        {
            return text;
        }

        try
        {
            int count = collection.Count;
            return count == 1 ? "(1 Item)" : string.Create(CultureInfo.InvariantCulture, $"({count} Items)");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return text;
        }
    }

    /// <summary>One property of the components (one descriptor each), named <paramref name="path"/>; null when it cannot be read.</summary>
    private static PropertyItem? Item(LoadedDesign design, IComponent[] components, PropertyDescriptor[] descriptors, string path, object?[]? owners = null)
    {
        PropertyDescriptor property = descriptors[0];
        owners ??= components;
        object?[] values = new object?[descriptors.Length];
        string?[] texts = new string?[descriptors.Length];
        for (int i = 0; i < descriptors.Length; i++)
        {
            try
            {
                values[i] = descriptors[i].GetValue(owners[i]);
                texts[i] = CollectionText(descriptors[i].Converter, values[i],
                    descriptors[i].Converter.ConvertToString(Context(design, components[i], descriptors[i]), CultureInfo.InvariantCulture, values[i]));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A property whose getter or converter fails is not shown (as in Visual Studio's grid).
                return null;
            }
        }

        // A property the designer shadows (a control's Enabled and Visible stay true while designing): the value the code
        // sets, not the live one; without a statement, the value the property has by itself, which the live
        // component may not show either (the surface keeps the form at its origin, a hidden parent hides a control).
        bool[] shadowed = new bool[descriptors.Length];
        bool[] unset = new bool[descriptors.Length];
        if (owners == components)
        {
            for (int i = 0; i < descriptors.Length; i++)
            {
                string? componentName = components[i] == design.Root ? design.Code.ClassName : DesignGeometry.Name(design, components[i]);
                if (componentName is not null && design.Shadowed.TryGetValue((componentName, path), out object? code))
                {
                    values[i] = code;
                    texts[i] = descriptors[i].Converter.ConvertToString(Context(design, components[i], descriptors[i]), CultureInfo.InvariantCulture, code);
                    shadowed[i] = true;
                }
                else if (IsShadowed(design, components[i], descriptors[i]))
                {
                    try
                    {
                        object? byItself = design.UnsetShadowedValue(components[i], descriptors[i]);
                        texts[i] = descriptors[i].Converter.ConvertToString(Context(design, components[i], descriptors[i]), CultureInfo.InvariantCulture, byItself);
                        values[i] = byItself;
                        unset[i] = true;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        // The live value stays shown.
                    }
                }
            }
        }

        // A font is shown by the family the code asks for (Segoe UI), not the one it is drawn with here (Selawik), as it
        // is written.
        for (int i = 0; i < descriptors.Length; i++)
        {
            if (values[i] is System.Drawing.Font)
            {
                texts[i] = DesignFonts.WithRequestedFamily(values[i], texts[i]);
            }
            else if (owners[i] is System.Drawing.Font owner && descriptors[i].Name == nameof(System.Drawing.Font.Name))
            {
                texts[i] = DesignFonts.RequestedFamily(owner);
                values[i] = texts[i];
            }
        }

        bool mixed = texts.Distinct(StringComparer.Ordinal).Count() > 1;
        ITypeDescriptorContext context = Context(design, components[0], property);
        TypeConverter converter = property.Converter;
        Type type = property.PropertyType;
        bool isFlags = type.IsEnum && type.IsDefined(typeof(FlagsAttribute), inherit: false);
        string[]? standard = null;
        try
        {
            if (isFlags)
            {
                standard = [.. Enum.GetValues(type).Cast<object>().Where(v => IsSingleFlag(System.Convert.ToUInt64(v, CultureInfo.InvariantCulture))).Select(v => v.ToString()!).Distinct()];
            }
            else if (converter.GetStandardValuesSupported(context) && converter.GetStandardValues(context) is { } list)
            {
                standard = [.. list.Cast<object?>().Select(v => converter.ConvertToString(context, CultureInfo.InvariantCulture, v) ?? "")];
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            standard = null;
        }

        // A component's property: the base's value counts as its default when the component is inherited; a
        // sub-property (Font.Size) of a value keeps its own default.
        bool isDefault = descriptors.Select((d, i) => unset[i] || !shadowed[i] && (owners[i] is IComponent owner ? design.IsDefaultValue(owner, d) : !d.ShouldSerializeValue(owners[i]!))).All(b => b);
        // A sub-property has the editor of its type too, as in a property grid.
        PropertyEditorKind editor = owners != components ? (mixed ? PropertyEditorKind.None : SubEditorKind(design, components, path))
            : components.Length > 1 && !EditsSeveral(design, components[0], property) ? PropertyEditorKind.None
            : EditorKind(design, components[0], property);
        List<PropertyItem>? children = null;
        if (!mixed && values[0] is { } parentValue && path.Count(c => c == '.') < MaxPathDepth - 1)
        {
            try
            {
                if (converter.GetPropertiesSupported(context) && converter.GetProperties(context, parentValue, [BrowsableAttribute.Yes]) is { Count: > 0 } subProperties)
                {
                    children = [];
                    // A value made anew from its parts (a Font, which has no setters): its parts are edited through the
                    // converter, as a property grid does, unless the property itself is read-only.
                    bool madeFromParts = !property.IsReadOnly && converter.GetCreateInstanceSupported(context);
                    foreach (PropertyDescriptor sub in subProperties)
                    {
                        // The parts of the value shown: the code's for a shadowed property (the form's Location), else the live one's.
                        object?[] subOwners = [.. descriptors.Select((d, i) => shadowed[i] || unset[i] ? values[i] : d.GetValue(owners[i]!))];
                        PropertyDescriptor[] subDescriptors = [.. subOwners.Select(o => o is null ? null : TypeDescriptor.GetProperties(o)[sub.Name] ?? sub).OfType<PropertyDescriptor>()];
                        if (subDescriptors.Length == components.Length && Item(design, components, subDescriptors, $"{path}.{sub.Name}", subOwners) is { } child)
                        {
                            children.Add(child with { DisplayName = sub.DisplayName, Category = "", IsReadOnly = child.IsReadOnly && !(madeFromParts && sub.IsReadOnly) });
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                children = null;
            }

            // A part's row (a split container's Panel1) shows the part's extender properties too, as a property grid
            // does: its tool tip, its error and help texts.
            if (owners == components && components is [var whole] && parentValue is IComponent { Site: null } part
                && DesignGeometry.Name(design, whole) is { } wholeName && design.Find($"{wholeName}.{path}") == part)
            {
                children ??= [];
                children.AddRange(ExtenderItems(design, part).Select(e => e with { Name = $"{path}.{e.Name}", Category = "" }));
            }
        }

        return new PropertyItem(path, property.DisplayName, property.Category, type.FullName ?? type.Name, mixed ? "" : texts[0] ?? "", property.IsReadOnly, isDefault, editor)
        {
            Description = string.IsNullOrEmpty(property.Description) ? null : property.Description,
            Value = !mixed && values[0] is bool or string or int or long or float or double or decimal ? JsonSerializer.SerializeToElement(values[0]) : null,
            StandardValues = standard,
            PaintValue = !mixed ? PaintValue(context, property, values[0]) : null,
            IsLocalizable = property.Attributes[typeof(LocalizableAttribute)] is LocalizableAttribute { IsLocalizable: true },
            BoundTo = owners == components && components is [System.Windows.Forms.IBindableComponent bindable] && bindable.DataBindings[property.Name] is { } binding ? BindingText(binding) : null,
            IsMixed = mixed,
            IsFlags = isFlags,
            Children = children is { Count: > 0 } ? children : null,
            WebEditor = editor == PropertyEditorKind.None ? PaddingEditor(property, (owners[0] ?? components[0]).GetType()) : WebEditor(context, property, (owners[0] ?? components[0]).GetType()),
        };
    }

    /// <summary>
    ///  The editor the page draws in place of the type's (<see cref="PropertyItem.WebEditor"/>), when the type's is
    ///  winforms-nt's own: <c>color</c> for ColorEditor, <c>font</c> for FontEditor, <c>anchor</c> for AnchorEditor,
    ///  <c>dock</c> for DockEditor and <c>alignment</c> for ContentAlignmentEditor. Null for a vendor's editor, which
    ///  is its own.
    /// </summary>
    internal static string? WebEditor(ITypeDescriptorContext context, PropertyDescriptor property, Type componentType)
    {
        if (StockEditor(property.PropertyType) is not { } stock || EditorType(property, componentType) is not null)
        {
            return null;
        }

        try
        {
            return DropDownEditor(context, property)?.GetType() == stock.Editor ? stock.Web : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>
    ///  <c>padding</c> for a Padding property (Margin, Padding, ImagePadding...) that can be set and has no editor of
    ///  its own (winforms-nt has none for Padding): the page's drop-down of its four sides. Null otherwise.
    /// </summary>
    internal static string? PaddingEditor(PropertyDescriptor property, Type componentType)
        => property.PropertyType == typeof(System.Windows.Forms.Padding) && !property.IsReadOnly && EditorType(property, componentType) is null ? "padding" : null;

    /// <summary>winforms-nt's stock editor of a value type that the page draws itself, and the page's name for it.</summary>
    private static (Type Editor, string Web)? StockEditor(Type type)
    {
        if (type == typeof(System.Drawing.Color))
        {
            return (typeof(System.Drawing.Design.ColorEditor), "color");
        }

        if (type == typeof(System.Drawing.Font))
        {
            return (typeof(System.Drawing.Design.FontEditor), "font");
        }

        if (type == typeof(System.Windows.Forms.AnchorStyles))
        {
            return (typeof(System.Windows.Forms.Design.AnchorEditor), "anchor");
        }

        if (type == typeof(System.Windows.Forms.DockStyle))
        {
            return (typeof(System.Windows.Forms.Design.DockEditor), "dock");
        }

        if (type == typeof(System.Drawing.ContentAlignment))
        {
            return (typeof(System.Drawing.Design.ContentAlignmentEditor), "alignment");
        }

        return null;
    }

    /// <summary>
    ///  The editor a component's property has, as the grid and the smart tags offer it: a vendor's PropertyEditor (a
    ///  drop-down), or the type's own (a drop-down, or a dialog: Modal). None for a collection of an inherited component
    ///  that cannot be edited here (an image list's images).
    /// </summary>
    internal static PropertyEditorKind EditorKind(LoadedDesign design, IComponent component, PropertyDescriptor property)
    {
        if (EditorType(property, component.GetType()) is not null)
        {
            return PropertyEditorKind.DropDown;
        }

        ITypeDescriptorContext context = Context(design, component, property);
        if (InheritedCollectionRefusal(design, component, property) is not null || DropDownEditor(context, property) is not { } editor)
        {
            return PropertyEditorKind.None;
        }

        return editor.GetEditStyle(context) == System.Drawing.Design.UITypeEditorEditStyle.Modal ? PropertyEditorKind.Modal : PropertyEditorKind.DropDown;
    }

    /// <summary>
    ///  Whether a property's editor edits it for several components at once, as a property grid does for a multiple
    ///  selection: a value (a color, a font, anchors, a cursor...) edited by winforms-nt's editor of its type,
    ///  written to every component. Not a collection, an image, a vendor's editor or one of the designer's own (they act
    ///  on one component's items, resources or data).
    /// </summary>
    /// <summary>The grid's Property Pages: the name property/openEditor takes for it.</summary>
    internal const string PropertyPagesRow = "(PropertyPages)";

    /// <summary>
    ///  A component's own editor of its properties: its ComponentEditor. DataGridView's is the designer's Edit Columns
    ///  (winforms-nt leaves DataGridViewComponentEditor to the designer), so a grid has Property Pages too.
    /// </summary>
    internal static ComponentEditor? ComponentEditorOf(IComponent component)
    {
        try
        {
            return TypeDescriptor.GetEditor(component, typeof(ComponentEditor)) as ComponentEditor;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    internal static bool HasPropertyPages(IComponent component) => component is System.Windows.Forms.DataGridView || ComponentEditorOf(component) is not null;

    internal static bool EditsSeveral(LoadedDesign design, IComponent component, PropertyDescriptor property)
    {
        Type type = property.PropertyType;
        if (property.IsReadOnly || (typeof(System.Collections.IEnumerable).IsAssignableFrom(type) && type != typeof(string)) || ImageResourceEditor.IsImage(type))
        {
            return false;
        }

        ResolvedEditor resolved = EditorCatalog.Resolve(Context(design, component, property), property);
        return resolved.Source is EditorSource.Type or EditorSource.Named or EditorSource.Fallback;
    }

    private static bool IsSingleFlag(ulong value) => value != 0 && (value & (value - 1)) == 0;

    private async ValueTask<object?> SetPropertyAsync(PropertySetParams? parameters, CancellationToken cancellationToken)
    {
        PropertySetParams p = parameters!;
        (DesignDocument document, DesignerFile setFile) = Editable(p.DocumentId);
        RefuseReadOnlyInherited(setFile, p.ComponentIds);
        // The root's own rows: the language the form is shown in is a view state, not an edit.
        if (p.Name == LanguageProperty && IsRootAlone(setFile, p.ComponentIds) && (IsLocalizable(setFile) || setFile.Language is not null))
        {
            return await SetLanguageAsync(p.DocumentId, p.Value, cancellationToken).ConfigureAwait(false);
        }

        if (p.Name == LocalizableProperty && IsRootAlone(setFile, p.ComponentIds))
        {
            return await EditAsync(p.DocumentId, file => LocalizableChange(file, p.Value), cancellationToken).ConfigureAwait(false);
        }

        // A row of (ApplicationSettings): the setting a property is bound to.
        if (p.Name.StartsWith(SettingsPrefix, StringComparison.Ordinal))
        {
            return await SetSettingAsync(p, cancellationToken).ConfigureAwait(false);
        }

        if (p.Name == NameProperty)
        {
            // A name is the default language's.
            if (setFile.Language is not null)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, DesignerFile.StructureRefusal);
            }

            RefuseInherited(setFile, p.ComponentIds, "renamed");
            return await EditAsync(p.DocumentId, file => RenameChange(document, file, p), cancellationToken).ConfigureAwait(false);
        }

        if (p.Name.Contains(ExtenderSeparator, StringComparison.Ordinal))
        {
            // A part's (splitContainer1's Panel1.ToolTip@toolTip1) is the part's own.
            (IReadOnlyList<string> extended, string extender) = await _ui.InvokeAsync(() => Routed(setFile.Design!, p.ComponentIds, p.Name)).ConfigureAwait(false);
            return await EditAsync(p.DocumentId, file => ExtenderChange(file, extended, extender, p.Value), cancellationToken).ConfigureAwait(false);
        }

        // The rows the source answers, where they apply; elsewhere a property of the component with that name.
        if (p.Name is ModifiersProperty or GenerateMemberProperty && await HasDesignRowsAsync(setFile, p.ComponentIds).ConfigureAwait(false))
        {
            return await EditAsync(p.DocumentId, file => p.Name == ModifiersProperty ? ModifiersChange(file, p.ComponentIds, p.Value) : GenerateMemberChange(file, p.ComponentIds, p.Value), cancellationToken).ConfigureAwait(false);
        }

        if (p.Name == LockedProperty)
        {
            bool locked = ReadLocked(p.Value);
            return await EditAsync(p.DocumentId, file => LockChange(file, p.ComponentIds, locked), cancellationToken).ConfigureAwait(false);
        }

        return await SetValueAsync(p.DocumentId, setFile, p.ComponentIds, p.Name, (design, component, property) => Read(design, component, property, p.Value), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///  Sets a property, or a sub-property by its path: a part's property as the part's own (a split
    ///  container's <c>Panel1.BackColor</c>), a value changed in place by its own statement (a button's
    ///  <c>FlatAppearance.BorderColor</c>), else the component's property, with a value rebuilt from the part changed.
    ///  <paramref name="read"/> gives the value of the path's last property.
    /// </summary>
    private async ValueTask<object?> SetValueAsync(int documentId, DesignerFile setFile, IReadOnlyList<string> componentIds, string name, Func<LoadedDesign, IComponent, PropertyDescriptor, object?> read, CancellationToken cancellationToken)
    {
        (IReadOnlyList<string> ids, string routed) = await _ui.InvokeAsync(() => Routed(setFile.Design!, componentIds, name)).ConfigureAwait(false);
        if (routed.Contains('.', StringComparison.Ordinal))
        {
            List<(string Id, string Path, object? Value, bool Reset)>? nested = await _ui.InvokeAsync(() => NestedWrites(setFile.Design!, componentIds, name, read)).ConfigureAwait(false);
            if (nested is not null)
            {
                return await EditAsync(documentId, file => NestedChange(file, "Set " + name, nested), cancellationToken).ConfigureAwait(false);
            }
        }

        List<ShadowedWrite> shadowed = [];
        return await EditAsync(documentId, file => PropertyChange(file, ids, "Set " + name, (design, component) =>
        {
            (PropertyDescriptor property, object? owner, PropertyDescriptor? parent) = Resolve(design, component, routed);
            object? value = read(design, component, property);
            if (parent is null)
            {
                // A shadowed property: the statement is written and the live component is left as it is. Setting
                // it there would change the surface (a maximized form, a hidden control) and be recorded with its
                // side effects (the maximized form's Size).
                if (IsShadowed(design, component, property))
                {
                    if (property.IsReadOnly || (value is null && property.PropertyType.IsValueType))
                    {
                        throw new RpcException(RpcErrorCodes.InvalidParams, $"{property.Name} cannot be set to that value.");
                    }

                    shadowed.Add(new ShadowedWrite(component, property, value, Reset: false));
                    return null;
                }

                // The font a control shows and does not hold (its parent's, the base's), given to it as it is shown: the
                // same code as before, so nothing is the control's own and nothing is written. Where Segoe UI is drawn
                // in a stand-in the font set is another object anyway; where it is installed (Windows) it would be held.
                if (value is System.Drawing.Font font && property.GetValue(component) is System.Drawing.Font shown
                    && !property.ShouldSerializeValue(component) && SameFontCode(font, shown))
                {
                    return null;
                }

                property.SetValue(component, value);
                return (property.Name, value);
            }

            // A sub-property of a shadowed property (the form's Location.X): the code's value with the part changed, not
            // the live one's (the surface keeps the form at its origin), and written without touching the live form.
            if (IsShadowed(design, component, parent))
            {
                object? current = design.Shadowed.TryGetValue((DesignGeometry.Name(design, component) ?? "", parent.Name), out object? code) ? code : design.UnsetShadowedValue(component, parent);
                shadowed.Add(new ShadowedWrite(component, parent, WithSubValue(design, component, parent, current ?? owner!, property, value), Reset: false));
                return null;
            }

            // A sub-property (Font.Size): a new value of the parent from its converter, or a changed copy of a struct.
            object? whole = WithSubValue(design, component, parent, owner!, property, value);
            parent.SetValue(component, whole);
            return (parent.Name, whole);
        }, shadowed), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether two fonts are written as the same code (<c>new System.Drawing.Font("Segoe UI", 9F)</c>).</summary>
    private static bool SameFontCode(System.Drawing.Font a, System.Drawing.Font b)
    {
        try
        {
            return string.Equals(CodeValueWriter.Write(a), CodeValueWriter.Write(b), StringComparison.Ordinal);
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    ///  A reference to another component of the design (a context menu, an image list, the accept button) as code:
    ///  <c>this.contextMenu</c>, or its bare name for a local of InitializeComponent; null for any other value.
    /// </summary>
    private static string? ReferenceCode(LoadedDesign design, DesignerFile file, object? value)
    {
        if (value is not IComponent referenced || referenced.Site?.Container != design.Container && referenced != design.Root)
        {
            return null;
        }

        if (referenced == design.Root)
        {
            return "this";
        }

        return DesignGeometry.Name(design, referenced) is { } name ? (file.Editor.IsLocal(name) ? name : "this." + name) : null;
    }

    /// <summary>A shadowed property's change: the value to write as a statement, or the statement's removal; the live component is not touched.</summary>
    private sealed record ShadowedWrite(IComponent Component, PropertyDescriptor Property, object? Value, bool Reset);

    /// <summary>
    ///  Whether a component's property is one the loader keeps instead of applying: the root's window placement
    ///  and state, a designed component's Visible and Enabled. Not a part's (<c>splitContainer1.Panel1</c>): its
    ///  statements are applied.
    /// </summary>
    private static bool IsShadowed(LoadedDesign design, IComponent component, PropertyDescriptor property)
        => component == design.Root
            ? DesignerLoader.IsShadowed(isRoot: true, property.Name)
            : component.Site?.Container == design.Container && DesignerLoader.IsShadowed(isRoot: false, property.Name);

    private async ValueTask<object?> ResetPropertyAsync(PropertyResetParams? parameters, CancellationToken cancellationToken)
    {
        PropertyResetParams p = parameters!;
        (_, DesignerFile resetFile) = Editable(p.DocumentId);
        RefuseReadOnlyInherited(resetFile, p.ComponentIds);
        if (p.Name == LanguageProperty && IsRootAlone(resetFile, p.ComponentIds) && (IsLocalizable(resetFile) || resetFile.Language is not null))
        {
            return await SetLanguageAsync(p.DocumentId, null, cancellationToken).ConfigureAwait(false);
        }

        if (p.Name == LocalizableProperty && IsRootAlone(resetFile, p.ComponentIds))
        {
            return await EditAsync(p.DocumentId, file => LocalizableChange(file, null), cancellationToken).ConfigureAwait(false);
        }

        if (p.Name == LockedProperty)
        {
            return await EditAsync(p.DocumentId, file => LockChange(file, p.ComponentIds, locked: false), cancellationToken).ConfigureAwait(false);
        }

        if (p.Name is ModifiersProperty or GenerateMemberProperty && await HasDesignRowsAsync(resetFile, p.ComponentIds).ConfigureAwait(false))
        {
            return await EditAsync(p.DocumentId, file => p.Name == ModifiersProperty ? ModifiersChange(file, p.ComponentIds, null) : GenerateMemberChange(file, p.ComponentIds, null), cancellationToken).ConfigureAwait(false);
        }

        if (p.Name.Contains(ExtenderSeparator, StringComparison.Ordinal))
        {
            (IReadOnlyList<string> extended, string extender) = await _ui.InvokeAsync(() => Routed(resetFile.Design!, p.ComponentIds, p.Name)).ConfigureAwait(false);
            return await EditAsync(p.DocumentId, file => ExtenderChange(file, extended, extender, null), cancellationToken).ConfigureAwait(false);
        }

        // A sub-property: a part's property is the part's own; one of a value changed in place loses its own
        // statement (this.button1.FlatAppearance.BorderColor).
        (IReadOnlyList<string> resetIds, string resetName) = await _ui.InvokeAsync(() => Routed(resetFile.Design!, p.ComponentIds, p.Name)).ConfigureAwait(false);
        if (resetName.Contains('.', StringComparison.Ordinal)
            && await _ui.InvokeAsync(() => NestedWrites(resetFile.Design!, p.ComponentIds, p.Name, read: null)).ConfigureAwait(false) is { } nested)
        {
            return await EditAsync(p.DocumentId, file => NestedChange(file, "Reset " + p.Name, nested), cancellationToken).ConfigureAwait(false);
        }

        List<ShadowedWrite> shadowed = [];
        return await EditAsync(p.DocumentId, file => PropertyChange(file, resetIds, "Reset " + p.Name, (design, component) =>
        {
            (PropertyDescriptor property, _, PropertyDescriptor? parent) = Resolve(design, component, resetName);
            if (parent is not null || resetName == NameProperty)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{p.Name} cannot be reset on its own.");
            }

            // In a language, a Reset of a value the .resx gives takes the language's own value away, whatever
            // the live value is: an empty text the culture says over the neutral one is the property's default, and
            // would have "no default to go back to".
            if (file.Language is not null && property.Attributes[typeof(LocalizableAttribute)] is LocalizableAttribute { IsLocalizable: true }
                && DesignGeometry.Name(design, component) is { } localizedName && ResxKeyOf(file, localizedName, property.Name) is not null)
            {
                shadowed.Add(new ShadowedWrite(component, property, null, Reset: true));
                return null;
            }

            // A shadowed property: its statement goes; the live component never had the value. So for an
            // inherited component's property: without its statement it has the base class's value again, which
            // is not the property's own default (resetting the live Text of a button the base calls "OK" would give
            // an empty one, and that would be written).
            if (IsShadowed(design, component, property) || design.HasBaseValue(component, property.Name))
            {
                // Nothing to remove, yet the value is not the base's: it comes from elsewhere (another statement, the
                // layout), and a Reset that did nothing would look like one that worked.
                string id = DesignGeometry.Name(design, component) ?? "";
                if (!IsShadowed(design, component, property) && !design.IsDefaultValue(component, property) && LocalizedKey(file, id) is null
                    && !file.Editor.Code.Statements.Any(s => s.Kind == StatementKind.Assign && s.Component == id && s.Member == property.Name))
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, $"{p.Name} of {id} is not set by a statement of this form, so there is none to remove: its value comes from the base class's code or from the layout.");
                }

                shadowed.Add(new ShadowedWrite(component, property, null, Reset: true));
                return null;
            }

            if (property.CanResetValue(component))
            {
                property.ResetValue(component);
            }
            else if (property.Attributes[typeof(DefaultValueAttribute)] is DefaultValueAttribute defaultValue)
            {
                property.SetValue(component, defaultValue.Value);
            }
            else
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{p.Name} has no default value.");
            }

            // A part reports no change of its own: what was reset is said.
            return component.Site is null ? (property.Name, property.GetValue(component)) : null;
        }, shadowed, reset: true), cancellationToken, diverged: () => resetFile.Language is not null).ConfigureAwait(false);
    }

    /// <summary>
    ///  Runs <paramref name="change"/> on each component and writes every property it changed: the current value, or no
    ///  statement when the value is back at its default. One transaction. The property the change set itself (what
    ///  <paramref name="change"/> returns) is written with the value it set: the control may keep an equivalent of it
    ///  (winforms-nt rebuilds a font from the family found on this machine, which is not what the user chose).
    /// </summary>
    /// <param name="reset">A Reset: in a culture, the localizable values it touches lose their element there.</param>
    private TextEdit? PropertyChange(DesignerFile file, IReadOnlyList<string> componentIds, string label, Func<LoadedDesign, IComponent, (string Property, object? Value)?> change, List<ShadowedWrite>? shadowed = null, bool reset = false)
    {
        if (componentIds.Count == 0)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "No component to change.");
        }

        List<(string Component, string Property, string? Code, DesignerFile.LocalizedValue? Resx)> changes = _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            IComponent[] components = [.. componentIds.Select(id => Component(design, id))];
            DesignChanges recorder = design.Container.Services.GetService(typeof(IComponentChangeService)) as DesignChanges
                ?? throw new InvalidOperationException("The design has no change service.");
            IReadOnlyList<(IComponent Component, PropertyDescriptor Property)> recorded;
            Dictionary<(IComponent, string), object?> set = [];
            try
            {
                recorded = recorder.Record(() =>
                {
                    foreach (IComponent component in components)
                    {
                        if (change(design, component) is { } assigned)
                        {
                            set[(component, assigned.Property)] = assigned.Value;
                        }
                    }
                });
            }
            catch (Exception ex) when (ex is not RpcException and not OutOfMemoryException)
            {
                // A value the property refuses (a converter's format error, a setter's validation).
                Exception reason = ex is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : ex;
                throw new RpcException(RpcErrorCodes.InvalidParams, reason.Message);
            }

            // A part (splitContainer1.Panel1) has no site, so its property descriptors report no change: what was
            // set on it is taken as changed.
            recorded = [.. recorded, .. set.Keys
                .Where(k => k.Item1.Site is null && !recorded.Any(r => r.Component == k.Item1 && r.Property.Name == k.Item2))
                .Select(k => (k.Item1, TypeDescriptor.GetProperties(k.Item1)[k.Item2]))
                .Where(k => k.Item2 is not null)
                .Select(k => (k.Item1, k.Item2!))];

            // What the change recorded on the live components, then the shadowed properties it left to the source:
            // their statement is the value given, or none when the property has that value by itself or is reset.
            // An event a designer's handler wired meanwhile (IEventBindingService) is not a property: written only by a designer's change.
            IEnumerable<(IComponent Component, PropertyDescriptor Property, object? Value, string? Code, bool Kept)> written = recorded.Where(c => c.Property is not DesignEventBinding.EventProperty).Select(c =>
            {
                object? value = set.TryGetValue((c.Component, c.Property.Name), out object? assigned) ? assigned : c.Property.GetValue(c.Component);
                // An inherited component's statement holds what differs from its base class.
                return (c.Component, c.Property, value, ReferenceCode(design, file, value) ?? design.ValueCode(c.Component, c.Property, value), false);
            }).Concat((shadowed ?? []).Select(s => (s.Component, s.Property, s.Value, s.Reset ? null : design.ShadowedValueCode(s.Component, s.Property, s.Value), s.Reset)));

            // The .resx file a Reset takes an element from: the shown language's own, else the neutral one.
            string? resetFrom = file.Language is { } shown ? file.CultureText(shown) : file.ResxText;
            return written.SelectMany<(IComponent Component, PropertyDescriptor Property, object? Value, string? Code, bool Kept), (string Component, string Property, string? Code, DesignerFile.LocalizedValue? Resx)>(c =>
            {
                string name = DesignGeometry.Name(design, c.Component) ?? throw new RpcException(RpcErrorCodes.InvalidParams, "The change touched a component that is not designed.");

                // A Reset of a property the designer keeps instead of applying (Visible, Enabled) is its
                // statement's removal; a .resx written by Visual Studio may hold the value too, and the call would
                // apply it when the form runs: that element goes with the statement.
                if (reset && c.Kept && c.Property.Attributes[typeof(LocalizableAttribute)] is LocalizableAttribute { IsLocalizable: true }
                    && ResxKeyOf(file, name, c.Property.Name) is null && LocalizedKey(file, name) is { } keptKey
                    && ResxData.AllNames(resetFrom).Contains($"{keptKey}.{c.Property.Name}"))
                {
                    return
                    [
                        (name, c.Property.Name, null, null),
                        (name, c.Property.Name, null, new DesignerFile.LocalizedValue($"{keptKey}.{c.Property.Name}", null, null, IsDefault: true, Reset: true)),
                    ];
                }

                return [One()];

                (string Component, string Property, string? Code, DesignerFile.LocalizedValue? Resx) One()
                {
                    object? value = c.Value;
                    string? code = c.Code;
                    bool serialized = code is not null;

                    // A Localizable form keeps its components' localizable values in the .resx.
                    if (c.Property.Attributes[typeof(LocalizableAttribute)] is LocalizableAttribute { IsLocalizable: true } && ResxKeyOf(file, name, c.Property.Name) is { } key)
                    {
                        // The text also of a value at its default: a culture's file says it when its parents say otherwise.
                        string? text = value is null ? null : DesignFonts.WithRequestedFamily(value, c.Property.Converter.ConvertToInvariantString(value));
                        return (name, c.Property.Name, (string?)null, new DesignerFile.LocalizedValue($"{key}.{c.Property.Name}", value is string ? null : ResxData.TypeName(c.Property.PropertyType), text, IsDefault: !serialized, Reset: reset));
                    }

                    return (name, c.Property.Name, code, (DesignerFile.LocalizedValue?)null);
                }
            }).ToList();
        }).GetAwaiter().GetResult();

        List<DesignerFile.LocalizedValue> resx = [.. changes.Where(c => c.Resx is not null).Select(c => c.Resx!)];
        return changes.Count == 0 ? null : file.Apply(label, editor =>
        {
            foreach ((string component, string property, string? code, _) in changes.Where(c => c.Resx is null))
            {
                _ = code is null ? editor.ResetProperty(component, property) : editor.SetProperty(component, property, code);
            }
        }, localizedChange: resx);
    }

    /// <summary>
    ///  The .resx key of a component of a Localizable form (<c>button1</c>, <c>$this</c> for the root): the name its
    ///  <c>resources.ApplyResources</c> call gives; null when the component's values are in code.
    /// </summary>
    /// <remarks>
    ///  The key is the call's second argument, not the component's name: a renamed component keeps the key it had
    ///  (<c>resources.ApplyResources(this.ciaoButton, "helloButton")</c>), and its values under it.
    /// </remarks>
    private static string? LocalizedKey(DesignerFile file, string name)
        => name.Contains('.', StringComparison.Ordinal) ? null : file.Editor.ResourcesKey(name);

    /// <summary>
    ///  Where a localizable property's value of a component is written (the review of D-381): the .resx key of
    ///  the component when the .resx is what gives the property its value, else null (the value is a statement). The
    ///  .resx does not give it when the designer keeps the property instead of applying it (Visible, Enabled,
    ///  the form's placement), or when a statement sets it (a value the Localizable switch left in code):
    ///  that statement would win over the .resx, and the edit would not show. In any language.
    /// </summary>
    private static string? ResxKeyOf(DesignerFile file, string name, string property)
        => LocalizedKey(file, name) is { } key && !DesignerLoader.IsShadowed(name == file.Editor.Code.ClassName, property) && !file.Editor.Assigns(name, property) ? key : null;

    /// <summary>The code of the notice of a renamed field that code outside the class may name.</summary>
    public const string RenameNoticeCode = "WFD4007";

    /// <summary>
    ///  Renames a component: the field, its uses and its Name; the selection follows the new name. The uses are renamed
    ///  in the designer file, the code-behind and the other files of the class, as one undo step.
    /// </summary>
    private TextEdit? RenameChange(DesignDocument document, DesignerFile file, PropertySetParams p)
    {
        if (p.ComponentIds.Count != 1)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "Only one component can be renamed at a time.");
        }

        string oldName = p.ComponentIds[0];
        string newName = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : throw new RpcException(RpcErrorCodes.InvalidParams, "A name is a string.");
        if (oldName == file.Editor.Code.ClassName)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "The root's name is its class name; rename the class in code.");
        }

        if (newName == oldName)
        {
            return null;
        }

        if (oldName.Contains('.', StringComparison.Ordinal))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{oldName} is a part of its control and keeps its name.");
        }

        // A base class's component has no field in this file, and the container's names ignore case: neither may
        // be taken (the renamed component would hide the base's field, or fail to load).
        if (NamesInUse(file).Any(n => n != oldName && string.Equals(n, newName, StringComparison.OrdinalIgnoreCase)))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{newName} is not a valid, unused name: a component of the form or of its base class has it.");
        }

        // A local of InitializeComponent has no uses outside it: a name of that spelling in the class's other
        // code is something else.
        string className = file.Editor.Code.ClassName;
        bool local = file.Editor.IsLocal(oldName);
        string? access = local ? null : file.Editor.Code.Fields.FirstOrDefault(f => f.Name == oldName)?.Modifiers;

        // The other files of the class that use the field. One the designer cannot edit refuses the rename:
        // renamed everywhere else, the field would be left unknown there.
        List<(string Path, Func<string?, string?> Change)> parts = [];
        List<DesignerFile.ClassPart> edited = [];
        if (!local)
        {
            string scope = file.Scope();
            foreach (DesignerFile.ClassPart part in file.ClassParts())
            {
                if (file.PartFieldUses(part.Text, scope, oldName) is not { Count: > 0 } lines)
                {
                    continue;
                }

                if (part.Problem is { } problem)
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams,
                        $"{oldName} is not renamed: {part.Name} uses it (line {string.Join(", ", lines)}) and {problem}.");
                }

                edited.Add(part);
                parts.Add((part.Path, text => file.RenamePartField(text ?? throw new InvalidOperationException($"{part.Name} is gone."), scope, oldName, newName)));
            }
        }

        // Its entries in the .resx files follow its name, in the neutral file and in every language's: the
        // values, the usual ">>" entries, the design-time metadata (Locked). A file that holds entries of it and
        // cannot be edited refuses the rename, before anything is renamed: renamed in the code alone, the component
        // would lose that file's values.
        string[] keys = file.Editor.ResourceKeys(oldName);
        string Renamed(string text) => ResxData.RenameComponent(text, keys, oldName, newName);
        bool Renames(string name, string? text)
        {
            if (text is null)
            {
                return false;
            }

            if (ResxData.RenameProblem(text, keys, newName) is { } problem)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{oldName} is not renamed: {name} {problem}.");
            }

            try
            {
                return !string.Equals(Renamed(text), text, StringComparison.Ordinal);
            }
            catch (InvalidOperationException ex)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{oldName} is not renamed: {name}: {ex.Message}");
            }
        }

        bool neutral = Renames(Path.GetFileName(file.ResxPath), file.ResxText);
        if (neutral && file.ResxIsReadOnly)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{oldName} is not renamed: {Path.GetFileName(file.ResxPath)} holds its values and is read-only.");
        }

        List<DesignerFile.CultureFile> cultures = [.. file.CultureFiles().Where(c => Renames(c.Name, c.Text))];
        if (cultures.FirstOrDefault(c => c.Problem is not null) is { } held)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{oldName} is not renamed: {held.Name} holds its values and {held.Problem}.");
        }

        // The designers hear of the rename on the live design (IComponentChangeService.ComponentRename) before it is
        // written; the design loaded from the source next has the new name.
        _ui.InvokeAsync(() =>
        {
            if (file.Design is { } design && design.Find(oldName) is { } renamed)
            {
                DesignChanges.Of(design)?.OnRename(renamed, oldName, newName);
            }
        }).GetAwaiter().GetResult();

        TextEdit? edit;
        try
        {
            // What the writer would refuse is refused before the other files are touched: only the files of a rename
            // that is going to be made follow their files on disk (which may end the undo history).
            if (edited.Count > 0 || cultures.Count > 0)
            {
                new DesignerCodeEditor(file.Editor.Text).RenameComponent(oldName, newName);
                file.Follow(edited);
                file.Follow(cultures);
            }

            // The designer file, the uses in the code-behind and in the class's other files, and the .resx
            // files' entries, as one transaction.
            edit = file.Apply($"Rename {oldName}", editor => editor.RenameComponent(oldName, newName),
                file.CodeText is null || local ? null : code => file.RenameField(code, oldName, newName),
                resxChange: neutral ? text => text is null ? null : Renamed(text) : null,
                projectChanges: parts, parts: true,
                cultureChanges: [.. cultures.Select(c => (c.Culture, (Func<string?, string?>)(text => text is null ? null : Renamed(text))))]);
        }
        catch (InvalidOperationException ex)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, ex.Message);
        }

        // A field that is not private may be named by other classes, which a rename inside the class does not reach.
        if (edit is not null && access is not null and not "private")
        {
            document.EditNotices.Add(new Diagnostic(DiagnosticSeverity.Info, RenameNoticeCode,
                $"{oldName} was renamed to {newName} in the form's class. Its field is {access}: code of other classes that names it is not renamed. Use the IDE's Rename for those references, or fix what the next build reports.")
            {
                Path = file.DesignerPath,
                ComponentId = newName,
            });
        }

        document.SetSelection([.. document.Selection.Select(id => id == oldName ? newName : id)], document.PrimarySelection == oldName ? newName : document.PrimarySelection);
        return edit;
    }

    /// <summary>
    ///  Writes the Location or Size a move or resize gives a component; an inherited component back at its base's value
    ///  has its statement removed instead.
    /// </summary>
    internal static void WriteBound(DesignerCodeEditor editor, LoadedDesign? design, string id, string property, object value)
    {
        if (design?.Find(id) is { } component && design.IsBaseValue(component, property, value))
        {
            editor.ResetProperty(id, property);
        }
        else
        {
            editor.SetProperty(id, property, CodeValueWriter.Write(value));
        }
    }

    private static IComponent Component(LoadedDesign design, string id)
        => design.Find(id) ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"No component named {id}.");

    /// <summary>A property by name or path ("Font.Size"): its descriptor, the object that has it, and the parent property for a path.</summary>
    private static (PropertyDescriptor Property, object? Owner, PropertyDescriptor? Parent) Resolve(LoadedDesign design, IComponent component, string path)
    {
        string[] parts = path.Split('.');
        PropertyDescriptor top = TypeDescriptor.GetProperties(component)[parts[0]] ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{DesignGeometry.Name(design, component)} has no property {parts[0]}.");
        if (parts.Length == 1)
        {
            return (top, component, null);
        }

        if (parts.Length > 2)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{path}: sub-properties are one level deep.");
        }

        object owner = top.GetValue(component) ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{parts[0]} has no value.");
        PropertyDescriptor sub = top.Converter.GetProperties(Context(design, component, top), owner)?[parts[1]] ?? TypeDescriptor.GetProperties(owner)[parts[1]]
            ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{parts[0]} has no property {parts[1]}.");
        return (sub, owner, top);
    }

    /// <summary>The parent's value with one sub-property changed.</summary>
    private static object? WithSubValue(LoadedDesign design, IComponent component, PropertyDescriptor parent, object owner, PropertyDescriptor sub, object? value)
    {
        // A font keeps the family the source names: its Name is the family found on this machine (a substitute when the
        // requested one is not installed), and the converter builds the new font from it, which would change the family
        // in the source when only the size changes.
        if (owner is System.Drawing.Font font && sub.Name != nameof(System.Drawing.Font.Name))
        {
            object? Sub(string name) => name == sub.Name ? value : TypeDescriptor.GetProperties(font)[name]?.GetValue(font);
            // The family the file names (the loader's value of the assignment); the live font may have been rebuilt
            // since, from the family found on this machine (winforms-nt scales fonts with the surface).
            string family = (SourceValue(design, component, parent.Name) as System.Drawing.Font)?.OriginalFontName ?? DesignFonts.RequestedFamily(font);
            return new System.Drawing.Font(
                family,
                System.Convert.ToSingle(Sub(nameof(font.Size)), CultureInfo.InvariantCulture),
                Style(),
                (System.Drawing.GraphicsUnit)(Sub(nameof(font.Unit)) ?? font.Unit),
                System.Convert.ToByte(Sub(nameof(font.GdiCharSet)) ?? font.GdiCharSet, CultureInfo.InvariantCulture),
                (bool)(Sub(nameof(font.GdiVerticalFont)) ?? font.GdiVerticalFont));

            // The style from its flags (Bold, Italic...) or as a whole.
            System.Drawing.FontStyle Style()
            {
                if (sub.Name == nameof(font.Style))
                {
                    return (System.Drawing.FontStyle)value!;
                }

                System.Drawing.FontStyle style = font.Style;
                foreach ((string name, System.Drawing.FontStyle flag) in new[] { ("Bold", System.Drawing.FontStyle.Bold), ("Italic", System.Drawing.FontStyle.Italic), ("Underline", System.Drawing.FontStyle.Underline), ("Strikeout", System.Drawing.FontStyle.Strikeout) })
                {
                    if (sub.Name == name)
                    {
                        style = (bool)value! ? style | flag : style & ~flag;
                    }
                }

                return style;
            }
        }

        ITypeDescriptorContext context = Context(design, component, parent);
        if (parent.Converter.GetCreateInstanceSupported(context))
        {
            Hashtable values = [];
            foreach (PropertyDescriptor p in parent.Converter.GetProperties(context, owner) ?? TypeDescriptor.GetProperties(owner))
            {
                values[p.Name] = p.Name == sub.Name ? value : p.GetValue(owner);
            }


            return parent.Converter.CreateInstance(context, values);
        }

        if (sub.IsReadOnly)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{parent.Name}.{sub.Name} is read-only.");
        }

        // A struct is changed in a boxed copy; a class in place (the parent is set again, so the change is recorded).
        sub.SetValue(owner, value);
        return owner;
    }

    /// <summary>What the designer file assigns to a component's property, as the loader evaluated it; null when it assigns nothing.</summary>
    private static object? SourceValue(LoadedDesign design, IComponent component, string property)
    {
        string name = component == design.Root ? "this" : DesignGeometry.Name(design, component) ?? "";
        DesignerStatement? statement = design.Code.Statements.LastOrDefault(s => s.Kind == StatementKind.Assign && s.Component == name && s.Member == property);
        return statement is not null && design.AssignedValues.TryGetValue(statement.Index, out object? value) ? value : null;
    }

    /// <summary>A value from the client: text read by the property's converter, or JSON of the property's type.</summary>
    private static object? Read(LoadedDesign design, IComponent component, PropertyDescriptor property, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.String && property.PropertyType != typeof(string))
        {
            // A reference to a component (a context menu, an image list, the accept button): its name in the list the
            // grid offers. The design's components by name, as the usual ReferenceConverter finds them.
            if (typeof(IComponent).IsAssignableFrom(property.PropertyType) && value.GetString() is { } reference
                && reference != "(none)" && design.Find(reference) is { } referenced && property.PropertyType.IsInstanceOfType(referenced))
            {
                return referenced;
            }

            object? read = property.Converter.ConvertFromString(Context(design, component, property), CultureInfo.InvariantCulture, value.GetString()!);

            // A ReferenceConverter answers null for a name it does not know, as it does for "(none)": that would clear
            // the reference and look like a change that worked. It answers a component of any type for a name it knows.
            if (IsReference(property) && !property.PropertyType.IsInstanceOfType(read) && value.GetString()!.Trim() is { Length: > 0 } unknown && !unknown.Equals("(none)", StringComparison.OrdinalIgnoreCase))
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{unknown} is not a component of the form that {property.Name} can take.");
            }

            return read;
        }

        return value.Deserialize(property.PropertyType);
    }

    /// <summary>Whether a property's value is another component, given by its name.</summary>
    private static bool IsReference(PropertyDescriptor property)
        => typeof(IComponent).IsAssignableFrom(property.PropertyType) || property.Converter is ReferenceConverter;

    /// <summary>
    ///  Whether the property <paramref name="name"/> (or path: <c>Panel1.ContextMenuStrip</c>) of a component is a
    ///  reference to another one; false when there is no such component or property. UI thread.
    /// </summary>
    internal static bool IsReference(LoadedDesign design, string component, string name)
    {
        object? owner = design.Find(component);
        PropertyDescriptor? property = null;
        foreach (string part in name.Split('.'))
        {
            owner = property is null ? owner : property.GetValue(owner);
            property = owner is null ? null : TypeDescriptor.GetProperties(owner)[part];
            if (property is null)
            {
                return false;
            }
        }

        return property is not null && IsReference(property);
    }

    private static ITypeDescriptorContext Context(LoadedDesign design, IComponent component, PropertyDescriptor property)
        => new DescriptorContext(design.Container, component, property);

    /// <summary>What converters and editors are given: the design's container (for references), the component, the property.</summary>
    private sealed class DescriptorContext(IContainer container, object instance, PropertyDescriptor property) : ITypeDescriptorContext
    {
        public IContainer? Container => container;

        public object? Instance => instance;

        public PropertyDescriptor? PropertyDescriptor => property;

        /// <summary>
        ///  The design's services, but not its <see cref="System.Windows.Forms.Design.IUIService"/>:
        ///  that one is for a designer's callbacks, and an editor that finds none shows its own dialogs and messages as
        ///  it did before the design had one.
        /// </summary>
        public object? GetService(Type serviceType)
            => serviceType == typeof(IContainer) ? container
                : serviceType == typeof(System.Windows.Forms.Design.IUIService) ? null
                : (container as IServiceProvider)?.GetService(serviceType);

        public void OnComponentChanged()
        {
        }

        public bool OnComponentChanging() => true;
    }
}
