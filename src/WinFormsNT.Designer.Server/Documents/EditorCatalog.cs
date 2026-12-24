// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Drawing.Design;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Forms;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>Where the editor of a property comes from, in the order tried.</summary>
internal enum EditorSource
{
    /// <summary>The property has no editor: it is edited as text, as a list of values, by its parts, or not at all.</summary>
    None,

    /// <summary>A vendor's <c>PropertyEditor</c> (<c>[Editor(..., typeof(PropertyEditor))]</c>).</summary>
    Vendor,

    /// <summary>One of the designer's own editors: it needs the design (the form's components, its files).</summary>
    Designer,

    /// <summary>The editor the property's <c>[Editor]</c> names, found in winforms-nt by its simple name (the name as written finds nothing).</summary>
    Named,

    /// <summary>The editor <see cref="TypeDescriptor"/> gives the property or its type.</summary>
    Type,

    /// <summary>The designer's editor for a type that has none (<see cref="FallbackEditors"/>).</summary>
    Fallback,
}

/// <summary>What the catalog resolved for a property: the editor (null for none and for a vendor's), and its source.</summary>
internal readonly record struct ResolvedEditor(UITypeEditor? Editor, EditorSource Source, string Name)
{
    public static readonly ResolvedEditor None = new(null, EditorSource.None, "");
}

/// <summary>
///  The one place that decides which editor a property has. In order: a vendor's
///  <c>PropertyEditor</c>; the designer's own editors (they need the design); the editor type the property's
///  <c>[Editor]</c> names, when that type cannot be found as it is written and winforms-nt has a type of that simple
///  name (so an editor winforms-nt gains is used with no change here; a vendor's own editor is never taken
///  for one of winforms-nt's); what <see cref="TypeDescriptor"/> gives; the fallback by type. The grid's "…" and
///  drop-down button, the smart tags, a designer's request for an editor (the Column and Row Styles dialog of a
///  table's Edit Rows and Columns) and <c>property/openEditor</c> all ask here, so they always agree.
///  <see cref="Audit"/> lists the answer for every property of the toolbox's types: a checked-in snapshot.
/// </summary>
internal static class EditorCatalog
{
    /// <summary>
    ///  The designer's own editors, in the order they are asked. An editor that needs more than the context to work
    ///  (the form's file, its list instances) is made empty here and filled when it opens.
    /// </summary>
    private static readonly (string Name, Func<ITypeDescriptorContext, PropertyDescriptor, UITypeEditor?> Create)[] s_own =
    [
        // An ImageList's images.
        ("ImageListImages", (context, property) => property.Name == "Images" && context.Instance is ImageList ? new ImageListImagesEditor(null, []) : null),

        // A table layout panel's rows and columns: the Column and Row Styles dialog (registered here by D-356).
        ("TableStyles", (context, property) => TableStylesEditor.Edits(context.Instance, property) ? new TableStylesEditor() : null),

        // Data binding (DB.2): the DataSource tree and the member pickers.
        ("DataSource", (_, property) => DataSourceEditor.IsDataSource(property) ? new DataSourceEditor([], [], [], "") : null),
        ("DataMember", (context, property) => DataMemberEditor.For(context.Instance, property)),

        // Images (Image, BackgroundImage, Icon...): the resource chooser.
        ("ImageResource", (_, property) => !property.IsReadOnly && ImageResourceEditor.IsImage(property.PropertyType) ? new ImageResourceEditor(null, "", new ImageChoice.None()) : null),

        // An image of the related image list, by index or by key.
        ("ImageIndex", (_, property) => ImageIndexEditor.Edits(property) ? new ImageIndexEditor() : null),

        // A list view's groups: winforms-nt's collection editor, naming the groups it adds as is usual names them.
        ("ListViewGroups", (context, property) => ListViewGroupsEditor.Edits(context.Instance, property) ? new ListViewGroupsEditor() : null),

        // A tab control's pages: winforms-nt's collection editor; the pages are written as controls of the tab control.
        ("TabPages", (context, property) => DocumentHost.IsControlCollection(property.PropertyType) && context.Instance is Control
            ? new System.ComponentModel.Design.CollectionEditor(property.PropertyType)
            : null),
    ];

    /// <summary>
    ///  winforms-nt's editor types by simple name (<c>ColorEditor</c>): what an <c>[Editor]</c> attribute can name. They
    ///  are in System.Windows.Forms and, since winforms-nt moved them there, in its design assembly
    ///  (System.Windows.Forms.Design, next to it; absent from an older winforms-nt).
    /// </summary>
    private static readonly Lazy<Dictionary<string, Type>> s_named = new(() =>
    {
        Dictionary<string, Type> types = new(StringComparer.Ordinal);
        List<Assembly> assemblies = [typeof(Control).Assembly, typeof(UITypeEditor).Assembly];
        try
        {
            assemblies.Add(Assembly.Load(new AssemblyName("System.Windows.Forms.Design")));
        }
        catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            // An older winforms-nt has no design assembly: its editors are all in System.Windows.Forms.
        }

        foreach (Assembly assembly in assemblies.Distinct())
        {
            Type?[] all;
            try
            {
                all = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                all = ex.Types;
            }

            foreach (Type type in all.OfType<Type>().Where(t => typeof(UITypeEditor).IsAssignableFrom(t) && t != typeof(UITypeEditor) && t is { IsAbstract: false, IsNested: false }))
            {
                types.TryAdd(type.Name, type);
            }
        }

        return types;
    });

    /// <summary>The editor of a property and where it comes from. UI thread.</summary>
    public static ResolvedEditor Resolve(ITypeDescriptorContext context, PropertyDescriptor property)
    {
        if (context.Instance is { } instance && Vendor(property, instance.GetType()) is { } vendor)
        {
            return new ResolvedEditor(null, EditorSource.Vendor, vendor.Name);
        }

        foreach ((string name, Func<ITypeDescriptorContext, PropertyDescriptor, UITypeEditor?> create) in s_own)
        {
            if (create(context, property) is { } own)
            {
                return new ResolvedEditor(own, EditorSource.Designer, name);
            }
        }

        // A property that cannot be set is edited only as a collection, changed in place: of values (Items, written as
        // one AddRange) or of components (ListView.Columns). Any other read-only property has no editor of its type.
        if (!property.IsReadOnly || DocumentHost.IsValueCollection(property.PropertyType) || DocumentHost.IsComponentCollection(property.PropertyType))
        {
            if (Named(property, context.Instance?.GetType()) is { } named && Shown(named, context))
            {
                return new ResolvedEditor(named, EditorSource.Named, named.GetType().Name);
            }

            // winforms-nt registers its intrinsic editors (Color, Font...) when UITypeEditor is first used.
            RuntimeHelpers.RunClassConstructor(typeof(UITypeEditor).TypeHandle);
            try
            {
                // winforms-nt's plain collection editor shows the items of an array of simple values (numbers, dates)
                // and cannot change one (its grid has no row for a value that has no properties): such an array is
                // edited as lines of text instead (FallbackEditors). A winforms-nt with its design assembly gives
                // arrays its ArrayEditor, which edits such a value as Value in its grid: that one is used.
                if (property.GetEditor(typeof(UITypeEditor)) is UITypeEditor editor && Shown(editor, context)
                    && !(editor.GetType() == typeof(System.ComponentModel.Design.CollectionEditor) && LinesEditor.Edits(property.PropertyType)))
                {
                    return new ResolvedEditor(editor, EditorSource.Type, editor.GetType().Name);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A failing editor attribute: the property is edited without one.
            }
        }

        return FallbackEditors.For(context, property) is { } fallback
            ? new ResolvedEditor(fallback.Editor, EditorSource.Fallback, fallback.Name)
            : ResolvedEditor.None;
    }

    /// <summary>The editor of a property of a component outside any design (the audit's way, and the tests'). UI thread.</summary>
    public static ResolvedEditor Resolve(object instance, PropertyDescriptor property) => Resolve(new AuditContext(instance, property), property);

    /// <summary>
    ///  The component types the audit lists: the toolbox's built-in types, and the types a form is made of that the
    ///  toolbox does not offer (the form and the user control themselves, a tab page, a list view's column, the items
    ///  of the strips, the columns of a grid).
    /// </summary>
    public static IReadOnlyList<Type> AuditTypes()
        => [.. DocumentHost.BuiltInToolboxTypes(),
            typeof(Form), typeof(UserControl), typeof(TabPage), typeof(ColumnHeader),
            typeof(ToolStripButton), typeof(ToolStripLabel), typeof(ToolStripSplitButton), typeof(ToolStripDropDownButton), typeof(ToolStripSeparator),
            typeof(ToolStripComboBox), typeof(ToolStripTextBox), typeof(ToolStripProgressBar), typeof(ToolStripMenuItem), typeof(ToolStripStatusLabel),
            typeof(DataGridViewTextBoxColumn), typeof(DataGridViewCheckBoxColumn), typeof(DataGridViewComboBoxColumn), typeof(DataGridViewButtonColumn),
            typeof(DataGridViewImageColumn), typeof(DataGridViewLinkColumn)];

    /// <summary>The <c>PropertyEditor</c> a property names (<c>[Editor(..., typeof(PropertyEditor))]</c>), or null.</summary>
    public static Type? Vendor(PropertyDescriptor property, Type componentType)
        => property.Attributes.OfType<EditorAttribute>()
            .Where(a => a.EditorBaseTypeName?.StartsWith("WinFormsNT.Design.PropertyEditor", StringComparison.Ordinal) == true)
            .Select(a => ComponentDesigners.Resolve(a.EditorTypeName, componentType.Assembly))
            .FirstOrDefault(t => t is not null && typeof(WinFormsNT.Design.PropertyEditor).IsAssignableFrom(t) && !t.IsAbstract);

    /// <summary>
    ///  The simple name of the <see cref="UITypeEditor"/> a property's <c>[Editor]</c> names
    ///  (<c>ImageIndexEditor</c> of <c>System.Windows.Forms.Design.ImageIndexEditor, System.Design, ...</c>), or null.
    /// </summary>
    public static string? NamedEditor(PropertyDescriptor property)
    {
        foreach (EditorAttribute attribute in property.Attributes.OfType<EditorAttribute>())
        {
            if (attribute.EditorBaseTypeName?.StartsWith("System.Drawing.Design.UITypeEditor", StringComparison.Ordinal) != true || string.IsNullOrEmpty(attribute.EditorTypeName))
            {
                continue;
            }

            // The base type itself names no editor (the attribute of a control's DataBindings).
            string type = attribute.EditorTypeName.Split(',')[0].Trim();
            string name = type[(type.LastIndexOfAny(['.', '+']) + 1)..];
            if (name != nameof(UITypeEditor))
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>
    ///  The editor the property's <c>[Editor]</c> names, when winforms-nt has a type of that simple name. Not when the
    ///  attribute's own type exists (by its full name, or in the component's assembly or its design assembly): that
    ///  editor is the one meant, a vendor's <c>ColorEditor</c> is not winforms-nt's, and the type's own way finds it.
    /// </summary>
    private static UITypeEditor? Named(PropertyDescriptor property, Type? componentType)
    {
        if (NamedEditor(property) is not { } name || !s_named.Value.TryGetValue(name, out Type? type) || NamesItsOwnEditor(property, componentType))
        {
            return null;
        }

        try
        {
            // A collection editor takes the collection's type; any other editor nothing.
            const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            return type.GetConstructor(Any, [typeof(Type)]) is { } ofType
                ? (UITypeEditor)ofType.Invoke([property.PropertyType])
                : type.GetConstructor(Any, Type.EmptyTypes)?.Invoke(null) as UITypeEditor;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>Whether the type a property's <c>[Editor]</c> names can be found as it is written, and is a <see cref="UITypeEditor"/>.</summary>
    private static bool NamesItsOwnEditor(PropertyDescriptor property, Type? componentType)
    {
        foreach (EditorAttribute attribute in property.Attributes.OfType<EditorAttribute>())
        {
            if (attribute.EditorBaseTypeName?.StartsWith("System.Drawing.Design.UITypeEditor", StringComparison.Ordinal) != true || string.IsNullOrEmpty(attribute.EditorTypeName))
            {
                continue;
            }

            try
            {
                string bare = attribute.EditorTypeName.Split(',')[0].Trim();
                Type? own = Type.GetType(attribute.EditorTypeName, throwOnError: false)
                    ?? componentType?.Assembly.GetType(bare, throwOnError: false)
                    ?? (componentType is null ? null : ComponentDesigners.Resolve(attribute.EditorTypeName, componentType.Assembly));
                if (own is not null && typeof(UITypeEditor).IsAssignableFrom(own))
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A name that cannot be read names nothing.
            }
        }

        return false;
    }

    /// <summary>Whether an editor shows something: a drop-down or a dialog (an editor that only paints the value does not).</summary>
    private static bool Shown(UITypeEditor editor, ITypeDescriptorContext context)
    {
        try
        {
            return editor.GetEditStyle(context) is UITypeEditorEditStyle.DropDown or UITypeEditorEditStyle.Modal;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>
    ///  The audit: every browsable property of the given component types, the editor
    ///  its <c>[Editor]</c> names and what the catalog resolves, one line per property of the type that declares it
    ///  (the types that answer differently are listed apart). The first section is the list of the editors named and
    ///  not found in winforms-nt: what request R-3 is to bring. Compared with a checked-in snapshot. UI thread.
    /// </summary>
    public static string Audit(IEnumerable<Type> componentTypes)
    {
        // Declaring type and property, then each distinct answer with the component types that gave it.
        SortedDictionary<string, Dictionary<string, List<string>>> lines = new(StringComparer.Ordinal);
        SortedDictionary<string, SortedSet<string>> missing = new(StringComparer.Ordinal);
        foreach (Type type in componentTypes.OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            IComponent? component = Create(type);
            if (component is null)
            {
                continue;
            }

            try
            {
                // What the grid shows: the browsable properties, and a table layout panel's ColumnStyles and RowStyles,
                // which winforms-nt hides and the grid shows as Columns and Rows.
                List<PropertyDescriptor> properties = [.. TypeDescriptor.GetProperties(component, [BrowsableAttribute.Yes]).Cast<PropertyDescriptor>()];
                if (component is TableLayoutPanel)
                {
                    properties.AddRange(new[] { nameof(TableLayoutPanel.ColumnStyles), nameof(TableLayoutPanel.RowStyles) }
                        .Select(name => TypeDescriptor.GetProperties(component)[name]).OfType<PropertyDescriptor>().Where(p => !properties.Contains(p)));
                }

                foreach (PropertyDescriptor property in properties)
                {
                    string declaring = Declaring(type, property.Name).Name;
                    ResolvedEditor resolved;
                    string kind;
                    AuditContext context = new(component, property);
                    try
                    {
                        resolved = Resolve(context, property);
                        kind = resolved.Source switch
                        {
                            EditorSource.None => Unedited(context, property),
                            EditorSource.Vendor => "drop-down",
                            _ => resolved.Editor!.GetEditStyle(context) == UITypeEditorEditStyle.Modal ? "dialog" : "drop-down",
                        };
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        resolved = ResolvedEditor.None;
                        kind = "failed: " + ex.GetType().Name;
                    }

                    string? named = NamedEditor(property);
                    if (named is not null && !s_named.Value.ContainsKey(named))
                    {
                        if (!missing.TryGetValue(named, out SortedSet<string>? users))
                        {
                            missing[named] = users = new SortedSet<string>(StringComparer.Ordinal);
                        }

                        users.Add($"{declaring}.{property.Name}");
                    }

                    string answer = string.Create(CultureInfo.InvariantCulture, $"{TypeName(property.PropertyType)} | [Editor] {named ?? "-"} | {(resolved.Source == EditorSource.None ? "none" : $"{resolved.Source.ToString().ToLowerInvariant()} {resolved.Name}")} ({kind})");
                    string key = $"{declaring}.{property.Name}";
                    if (!lines.TryGetValue(key, out Dictionary<string, List<string>>? answers))
                    {
                        lines[key] = answers = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                    }

                    if (!answers.TryGetValue(answer, out List<string>? types))
                    {
                        answers[answer] = types = [];
                    }

                    types.Add(type.Name);
                }
            }
            finally
            {
                component.Dispose();
            }
        }

        StringBuilder text = new();
        text.Append("# The editors of the toolbox types' browsable properties (EditorCatalog.Audit).\n");
        text.Append("# Regenerate with UPDATE_GOLDEN=1 and review the difference.\n\n");
        text.Append("## Editors named by [Editor] that winforms-nt does not have (request R-3)\n\n");
        foreach ((string name, SortedSet<string> users) in missing)
        {
            text.Append(CultureInfo.InvariantCulture, $"{name}: {string.Join(", ", users)}\n");
        }

        text.Append("\n## Properties (declaring type, property: type | the editor named | the editor resolved)\n\n");
        foreach ((string key, Dictionary<string, List<string>> answers) in lines)
        {
            if (answers.Count == 1)
            {
                text.Append(CultureInfo.InvariantCulture, $"{key}: {answers.Keys.First()}\n");
                continue;
            }

            foreach ((string answer, List<string> types) in answers.OrderBy(a => a.Value[0], StringComparer.Ordinal))
            {
                text.Append(CultureInfo.InvariantCulture, $"{key} [{string.Join(", ", types)}]: {answer}\n");
            }
        }

        return text.ToString();
    }

    /// <summary>How a property without an editor is edited: what the grid offers for it.</summary>
    private static string Unedited(ITypeDescriptorContext context, PropertyDescriptor property)
    {
        Type type = property.PropertyType;
        TypeConverter converter = property.Converter;
        bool parts = converter.GetPropertiesSupported(context);
        if (property.IsReadOnly)
        {
            return parts ? "read-only, parts" : "read-only";
        }

        if (type.IsEnum && type.IsDefined(typeof(FlagsAttribute), inherit: false))
        {
            return "flags";
        }

        if (converter.GetStandardValuesSupported(context))
        {
            return converter.GetStandardValuesExclusive(context) ? "list" : "text, list";
        }

        return converter.CanConvertFrom(context, typeof(string)) ? (parts ? "text, parts" : "text") : parts ? "parts" : "not editable";
    }

    private static IComponent? Create(Type type)
    {
        try
        {
            return (IComponent?)(type.GetConstructor(Type.EmptyTypes) is not null ? Activator.CreateInstance(type) : Activator.CreateInstance(type, new Container()));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>The type that declares a property (the most derived one, for a property declared again).</summary>
    private static Type Declaring(Type type, string property)
    {
        for (Type? t = type; t is not null; t = t.BaseType)
        {
            if (t.GetProperty(property, BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly) is not null)
            {
                return t;
            }
        }

        return type;
    }

    private static string TypeName(Type type)
        => Nullable.GetUnderlyingType(type) is { } inner ? TypeName(inner) + "?"
            : type.IsArray ? TypeName(type.GetElementType()!) + "[]"
            : type.IsNested ? $"{type.DeclaringType!.Name}.{type.Name}"
            : type.Name;

    /// <summary>The context the audit resolves in: a component outside any design.</summary>
    private sealed class AuditContext(object instance, PropertyDescriptor property) : ITypeDescriptorContext
    {
        public IContainer? Container => null;

        public object? Instance => instance;

        public PropertyDescriptor? PropertyDescriptor => property;

        public object? GetService(Type serviceType) => null;

        public void OnComponentChanged()
        {
        }

        public bool OnComponentChanging() => true;
    }

    /// <summary>
    ///  Whether a collection is a list of plain objects: a list (not an
    ///  array) whose items are of a class with a public parameterless constructor that is neither a component nor a
    ///  value written as code (those have their own ways: <see cref="DocumentHost.IsComponentCollection"/>,
    ///  <see cref="DocumentHost.IsValueCollection"/>). Its items are written as locals of InitializeComponent.
    /// </summary>
    public static bool IsPlainList(Type type)
    {
        if (!typeof(IList).IsAssignableFrom(type) || type.IsArray || DocumentHost.IsValueCollection(type) || DocumentHost.IsComponentCollection(type) || DocumentHost.IsControlCollection(type))
        {
            return false;
        }

        Type item = DocumentHost.ItemType(type);
        return item is { IsClass: true, IsAbstract: false } && item != typeof(object) && item != typeof(string) && !typeof(IComponent).IsAssignableFrom(item)
            && item.GetConstructor(Type.EmptyTypes) is not null;
    }
}
