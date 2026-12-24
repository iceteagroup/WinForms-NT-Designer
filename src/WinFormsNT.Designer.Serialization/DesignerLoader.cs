// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WinFormsNT.Designer.Protocol.Messages;
using Diagnostic = WinFormsNT.Designer.Protocol.Messages.Diagnostic;
using DiagnosticSeverity = WinFormsNT.Designer.Protocol.Messages.DiagnosticSeverity;

namespace WinFormsNT.Designer.Serialization;

/// <summary>An event hookup found in InitializeComponent (recorded, never wired at design time).</summary>
public sealed record EventBinding(string Component, string Event, string Handler);

/// <summary>What the loader needs: the designer file, the main file (for the base class), resources and assemblies.</summary>
public sealed record DesignerSource(string DesignerText, string? MainText = null, string? DesignerPath = null, string? ResxPath = null)
{
    /// <summary>The .resx's text when it differs from the file (an edit not saved yet); null reads <see cref="ResxPath"/>.</summary>
    public string? ResxText { get; init; }

    /// <summary>
    ///  The full name of a class designed as itself: one without InitializeComponent, built by its constructor.
    ///  The root is an instance of it from the project's build, its constructor's controls in its fields read-only; when
    ///  the build has no such class, its base type is the root.
    /// </summary>
    public string? SelfType { get; init; }

    /// <summary>
    ///  The namespaces every file of the project imports: its global usings (the SDK's implicit ones, the
    ///  project's <c>Using</c> items, <c>global using</c> directives in its sources). Short names such as
    ///  <c>new MenuStrip()</c> in a file without usings, as Visual Studio and <c>dotnet new winforms</c> write it, resolve
    ///  through them.
    /// </summary>
    public IReadOnlyList<string> GlobalUsings { get; init; } = [];

    /// <summary>The project's resource file, for <c>App.Properties.Resources.name</c>; null when there is none.</summary>
    public ProjectResources? ProjectResources { get; init; }

    /// <summary>
    ///  The project's resource files by the full name of their class, for <c>App.Resource1.name</c>: a value
    ///  imported a moment ago is read from the file's text, before the project is built with it.
    /// </summary>
    public IReadOnlyDictionary<string, ProjectResources> ClassResources { get; init; } = new Dictionary<string, ProjectResources>();

    /// <summary>
    ///  The files of the language the design is shown in: the culture's own, then its parents', the most
    ///  specific first; empty for the default language. Their values are read over the neutral .resx's.
    /// </summary>
    public IReadOnlyList<CultureResx> Cultures { get; init; } = [];

    /// <summary>
    ///  This source shown in <paramref name="language"/> (a culture name; null or empty: the default language): the
    ///  culture files that exist beside the neutral .resx, for the culture and its parents (<c>it</c> under
    ///  <c>it-IT</c>). A culture without a file reads as the neutral one.
    /// </summary>
    public DesignerSource WithLanguage(string? language)
    {
        string? neutral = ResxPath ?? (DesignerPath is null ? null
            : (DesignerPath.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase) || DesignerPath.EndsWith(".Designer.vb", StringComparison.OrdinalIgnoreCase)
                ? DesignerPath[..^".Designer.cs".Length] : Path.ChangeExtension(DesignerPath, null)) + ".resx");
        return this with
        {
            Cultures = neutral is null ? [] : [.. CultureResx.Chain(language).Select(c => new CultureResx(c, CultureResx.PathOf(neutral, c))).Where(c => File.Exists(c.Path))],
        };
    }

    public static DesignerSource FromFiles(string designerPath)
    {
        string main = designerPath.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase) ? designerPath[..^".Designer.cs".Length] + ".cs" : designerPath;
        string resx = Path.ChangeExtension(main, ".resx");
        string? project = ProjectResources.ProjectDirectory(designerPath);
        string? resources = project is null ? null : ProjectResources.DefaultPath(project);
        return new DesignerSource(File.ReadAllText(designerPath), File.Exists(main) && main != designerPath ? File.ReadAllText(main) : null, designerPath, File.Exists(resx) ? resx : null)
        {
            ProjectResources = resources is not null && File.Exists(resources) ? new ProjectResources(resources, File.ReadAllText(resources)) : null,
        };
    }
}

/// <summary>The result of loading: the live root and components, the code model, and what could not be applied.</summary>
public sealed class LoadedDesign
{
    internal LoadedDesign(DesignerCode code, IComponent root, Type rootType, DesignContainer container)
    {
        Code = code;
        Root = root;
        RootType = rootType;
        Container = container;
    }

    public DesignerCode Code { get; }

    /// <summary>The types the design was loaded with (the file's usings and the project's assemblies): what resolves the names its code writes.</summary>
    public TypeResolver? Types { get; internal init; }

    /// <summary>An instance of the designed class's base type (the designed class's constructor never runs).</summary>
    public IComponent Root { get; }

    public Type RootType { get; }

    public DesignContainer Container { get; }

    /// <summary>
    ///  Design-time values that are kept rather than applied: <c>Visible</c> and <c>Enabled</c> of controls, and
    ///  the root form's window placement, so that every control stays visible and editable on the surface.
    /// </summary>
    public Dictionary<(string Component, string Property), object?> Shadowed { get; } = [];

    public List<EventBinding> Events { get; } = [];

    /// <summary>
    ///  The evaluated value of each property assignment, by the statement's
    ///  <see cref="DesignerStatement.Index"/>: what the file says, before layout or the component change it.
    /// </summary>
    public Dictionary<int, object?> AssignedValues { get; } = [];

    public List<Diagnostic> Diagnostics { get; } = [];

    /// <summary>
    ///  The components the designed class inherits (visual inheritance): created by a base class and kept in one of
    ///  its fields, sited under the field's name. <see cref="InheritanceLevel.Inherited"/> for a field the designed class
    ///  sees (public, protected, or internal in its own assembly), <see cref="InheritanceLevel.InheritedReadOnly"/> for one
    ///  it does not (private, or internal to another assembly).
    /// </summary>
    public Dictionary<IComponent, InheritanceLevel> Inheritance { get; } = [];

    /// <summary>A component's inheritance level: <see cref="InheritanceLevel.NotInherited"/> for the designed class's own.</summary>
    public InheritanceLevel InheritanceOf(IComponent component) => Inheritance.TryGetValue(component, out InheritanceLevel level) ? level : InheritanceLevel.NotInherited;

    /// <summary>
    ///  What the base class alone gives each inherited component: its properties' values on a second instance of
    ///  the base type, read at load (empty when that instance could not be made).
    /// </summary>
    internal Dictionary<(string Component, string Property), object?> BaseValues { get; } = [];

    /// <summary>
    ///  What the base class alone gives each inherited component through an inherited extender provider: the
    ///  value of <c>baseToolTip.GetToolTip(okButton)</c> on the second instance of the base type.
    /// </summary>
    internal Dictionary<(string Provider, string Property, string Component), object?> BaseExtenderValues { get; } = [];

    /// <summary>
    ///  What the base class alone gives the root's shadowed properties (a base form that is topmost, or centered
    ///  on the screen), read from the second instance of the base type; empty when the base is a framework type.
    /// </summary>
    internal Dictionary<string, object?> BaseRootValues { get; } = [];

    /// <summary>
    ///  Whether the base class's instance serializes each of <see cref="BaseValues"/>: false for a value the
    ///  base's code does not set, such as a font or a color the control takes from its parent.
    /// </summary>
    internal Dictionary<(string Component, string Property), bool> BaseSerializes { get; } = [];

    /// <summary>
    ///  The objects the base class's constructor gave this design's own inherited components, before the designer file's
    ///  statements ran: an image read from the base's resources is another object on every instance, equal to
    ///  none, and is the base's value as long as the component still holds this very object.
    /// </summary>
    internal Dictionary<(string Component, string Property), object> InitialReferences { get; } = [];

    /// <summary>
    ///  The items the base class's constructor put into the collections of this design's inherited components, before
    ///  the designer file's statements ran: the designed class can add to them and cannot take from them.
    /// </summary>
    internal Dictionary<(string Component, string Property), object?[]> BaseItemLists { get; } = [];

    /// <summary>
    ///  The items the base class gives a collection of an inherited component (a list box's <c>Items</c>, a list
    ///  view's <c>Columns</c>, a tab control's <c>TabPages</c>), in order: the very objects, as the live collection
    ///  held them before this file's statements ran. Null when the component is not inherited or the collection was not
    ///  read. The file's own statements only add after them, so they are the collection's first items.
    /// </summary>
    public IReadOnlyList<object?>? BaseItems(IComponent component, string property)
        => component != Root && InheritanceOf(component) != InheritanceLevel.NotInherited && component.Site?.Name is { } name
            && BaseItemLists.TryGetValue((name, property), out object?[]? items) ? items : null;

    /// <summary>
    ///  Whether <paramref name="value"/> is what the base class gives an inherited component's property;
    ///  null when the component is not inherited or the base's value is not known. In order. Not the base's: a value
    ///  the component holds and serializes while the base's instance does not serialize the property (a color given to
    ///  a label that equals the one the base's label takes from its form: here it is the label's own, and stays when
    ///  the form has another). The base's: an equal value; a value neither side serializes (an ambient font or color,
    ///  which follows the parent on each side). Then by what the value is: one written by a constructor and property
    ///  assignments (an incomplete instance descriptor: a cell style, a row template) is the base's only when equal,
    ///  since its code says nothing of its content; one with no code at all (an image) or a component is the base's
    ///  when it is the object the base's constructor put there; any other is the base's when it is written as the
    ///  same code (a font made anew by each instance).
    /// </summary>
    private bool? IsBase(IComponent component, PropertyDescriptor property, object? value)
    {
        if (InheritanceOf(component) == InheritanceLevel.NotInherited || component.Site?.Name is not { } name
            || !BaseValues.TryGetValue((name, property.Name), out object? baseValue))
        {
            return null;
        }

        bool baseSerializes = !BaseSerializes.TryGetValue((name, property.Name), out bool serialized) || serialized;
        bool? liveSerializes = baseSerializes ? null : LiveSerializes(component, property, value);
        if (liveSerializes == true)
        {
            return false;
        }

        if (Equals(baseValue, value) || liveSerializes == false)
        {
            return true;
        }

        if (value is null || baseValue is null || HasIncompleteDescriptor(value))
        {
            return false;
        }

        bool isInitial = InitialReferences.TryGetValue((name, property.Name), out object? initial) && ReferenceEquals(initial, value);
        if (value is IComponent)
        {
            return isInitial;
        }

        Type type = value.GetType();
        try
        {
            string code = CodeValueWriter.Write(value);
            return type == baseValue.GetType() && !type.IsPrimitive && !type.IsEnum && value is not (string or System.Collections.ICollection)
                && string.Equals(code, CodeValueWriter.Write(baseValue), StringComparison.Ordinal);
        }
        catch (NotSupportedException)
        {
            // No code for it: only its identity says whose it is.
            return isInitial;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>
    ///  Whether the component serializes the property while holding <paramref name="value"/>; null when it holds
    ///  another value (the question is about a value passed in, which the component's state does not answer).
    /// </summary>
    private static bool? LiveSerializes(IComponent component, PropertyDescriptor property, object? value)
    {
        try
        {
            return Equals(property.GetValue(component), value) ? property.ShouldSerializeValue(component) : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>
    ///  Whether a value's code is a constructor call that does not give its whole content (its converter's instance
    ///  descriptor is not complete: <c>new DataGridViewCellStyle()</c> for every cell style).
    /// </summary>
    private static bool HasIncompleteDescriptor(object value)
    {
        try
        {
            TypeConverter converter = TypeDescriptor.GetConverter(value);
            return converter.CanConvertTo(typeof(System.ComponentModel.Design.Serialization.InstanceDescriptor))
                && converter.ConvertTo(value, typeof(System.ComponentModel.Design.Serialization.InstanceDescriptor)) is System.ComponentModel.Design.Serialization.InstanceDescriptor { IsComplete: false };
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>
    ///  The base's value of an extender property (<c>ToolTip</c> of <paramref name="provider"/>) on an inherited component;
    ///  false when the base's code gives none (the provider or the component is the form's own).
    /// </summary>
    public bool TryGetBaseExtenderValue(string provider, string property, string component, out object? value)
        => BaseExtenderValues.TryGetValue((provider, property, component), out value);

    /// <summary>
    ///  How a property's value is written, or null when no statement is needed: for an inherited component,
    ///  null when the value is the base's (the base's code sets it), else the value, even a default the base changed; for
    ///  the form's own components, the value when the property serializes it.
    /// </summary>
    public string? ValueCode(IComponent component, PropertyDescriptor property, object? value)
    {
        if (IsBase(component, property, value) is { } isBase)
        {
            return isBase ? null : CodeValueWriter.Write(value);
        }

        return property.ShouldSerializeValue(component) ? CodeValueWriter.Write(value) : null;
    }

    /// <summary>
    ///  Whether a property has the value no statement needs (the grid's plain, not bold, text and its Reset): the base's
    ///  value for an inherited component, the property's default for the form's own.
    /// </summary>
    public bool IsDefaultValue(IComponent component, PropertyDescriptor property)
        => IsBase(component, property, property.GetValue(component)) ?? !property.ShouldSerializeValue(component);

    /// <summary>
    ///  The value a shadowed property (<see cref="DesignerLoader.IsShadowed"/>) has when no statement sets it.
    ///  The live component is no measure of it for the root (the surface places the form itself) nor, for
    ///  <c>Visible</c> and <c>Enabled</c>, for another component (its parent's state shows through: a control under a
    ///  hidden one, a menu item in a closed drop-down). In order: what the base class gives the root of an inherited
    ///  form (its own instance, never shown); the base's value for an inherited component (its own state, not
    ///  its parent's); the property's <see cref="DefaultValueAttribute"/>; true for <c>Visible</c> and <c>Enabled</c>
    ///  of any component but the root; what the component has (the loader never applied a statement to it).
    /// </summary>
    public object? UnsetShadowedValue(IComponent component, PropertyDescriptor property)
    {
        if (component == Root && BaseRootValues.TryGetValue(property.Name, out object? rootValue))
        {
            return rootValue;
        }

        if (component != Root && InheritanceOf(component) != InheritanceLevel.NotInherited && component.Site?.Name is { } name
            && BaseValues.TryGetValue((name, property.Name), out object? baseValue))
        {
            return baseValue;
        }

        if (property.Attributes[typeof(DefaultValueAttribute)] is DefaultValueAttribute { Value: { } value } && property.PropertyType.IsInstanceOfType(value))
        {
            return value;
        }

        // Visible and Enabled of any component but the root: true. Its getter may say false for its parent's sake (a
        // control under a hidden one, a menu item in a closed drop-down).
        return component != Root && property.PropertyType == typeof(bool) && DesignerLoader.IsShadowed(isRoot: false, property.Name)
            ? true
            : property.GetValue(component);
    }

    /// <summary>
    ///  How a value of a shadowed property is written, or null when no statement is needed (the value is the one
    ///  the property has without a statement). The live component is not asked: it never has the code's value.
    /// </summary>
    public string? ShadowedValueCode(IComponent component, PropertyDescriptor property, object? value)
        => Equals(UnsetShadowedValue(component, property), value) ? null : CodeValueWriter.Write(value);

    /// <summary>
    ///  Whether the base class's value of an inherited component's property is known: the value the property
    ///  has without a statement in this file, which a Reset goes back to by removing the statement.
    /// </summary>
    public bool HasBaseValue(IComponent component, string property)
        => component != Root && InheritanceOf(component) != InheritanceLevel.NotInherited && component.Site?.Name is { } name && BaseValues.ContainsKey((name, property));

    /// <summary>Whether <paramref name="value"/> is the base's value of an inherited component's property.</summary>
    public bool IsBaseValue(IComponent component, string property, object? value)
        => TypeDescriptor.GetProperties(component)[property] is { } descriptor && IsBase(component, descriptor, value) == true;

    /// <summary>The component named <paramref name="name"/> (<c>this</c> or the class name for the root).</summary>
    public IComponent? Find(string name)
    {
        if (name == "this" || name == Code.ClassName)
        {
            return Root;
        }

        // A component's part (splitContainer1.Panel1): the component's read-only property of that name.
        int dot = name.IndexOf('.', StringComparison.Ordinal);
        if (dot < 0)
        {
            return Container.Find(name);
        }

        return Find(name[..dot]) is { } owner && owner.GetType().GetProperty(name[(dot + 1)..], System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance) is { CanWrite: false } property
            && property.GetIndexParameters().Length == 0 && property.GetValue(owner) is IComponent part && part.Site is null
            ? part
            : null;
    }
}

/// <summary>
///  Loads a .Designer.cs file: creates the root from the designed class's base type, then interprets each statement of
///  InitializeComponent against live components sited in a <see cref="DesignContainer"/>.
///  A statement that cannot be interpreted is reported and stays in the file verbatim. UI thread.
/// </summary>
public static class DesignerLoader
{
    private static readonly HashSet<string> s_shadowedOnControls = ["Visible", "Enabled"];
    // AutoScaleDimensions: applied, a form made with another font or DPI would be auto-scaled while designing,
    // and the surface would no longer show the code's coordinates (placing, dragging and resizing would write scaled
    // numbers into unscaled code). The design keeps the code's coordinates; the application scales at run time.
    private static readonly HashSet<string> s_shadowedOnRoot = ["Visible", "Enabled", "Location", "StartPosition", "WindowState", "TopMost", "Opacity", "ShowInTaskbar", "IsMdiContainer", "AutoScaleDimensions"];

    /// <summary>
    ///  Whether a property's value is kept rather than applied while designing: on the root, its window
    ///  placement and state; on every other component, <c>Visible</c> and <c>Enabled</c>. A statement that sets one is
    ///  recorded in <see cref="LoadedDesign.Shadowed"/>, and an edit of one writes the statement without touching the
    ///  live component. A member of a part (<c>splitContainer1.Panel1.Enabled</c>) is not shadowed.
    /// </summary>
    public static bool IsShadowed(bool isRoot, string property) => (isRoot ? s_shadowedOnRoot : s_shadowedOnControls).Contains(property);

    /// <summary>
    ///  What the names of a designer file mean: the types of the project's assemblies and of the namespaces the file
    ///  sees, the class's base type (reported to <paramref name="diagnostics"/> when it is not found) and the assembly
    ///  the class is compiled into (the project's main one when the class is not built yet).
    /// </summary>
    internal static (TypeResolver Types, Type RootType, Assembly? Project, ClassDeclarationSyntax? Main) ResolveClass(DesignerSource source, DesignerCode code, IEnumerable<Assembly> projectAssemblies, List<Diagnostic> diagnostics)
    {
        List<string> namespaces = [.. code.Usings];
        if (code.Namespace is { } ns)
        {
            for (string current = ns; ; current = current[..current.LastIndexOf('.')])
            {
                namespaces.Add(current);
                if (!current.Contains('.', StringComparison.Ordinal))
                {
                    break;
                }
            }
        }

        // The project's global usings come after the form's namespaces: C# finds a type of the form's namespace before one
        // a global using imports.
        namespaces.AddRange(source.GlobalUsings.Where(u => !namespaces.Contains(u)));

        ClassDeclarationSyntax? main = null;
        if (source.MainText is { } mainText)
        {
            CompilationUnitSyntax mainRoot = CSharpSyntaxTree.ParseText(mainText).GetCompilationUnitRoot();
            namespaces.AddRange(mainRoot.Usings.Where(u => u.Alias is null).Select(u => u.Name!.ToString()));
            main = mainRoot.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(c => c.Identifier.Text == code.ClassName);
        }

        TypeResolver types = new(projectAssemblies, namespaces.Distinct());
        Type rootType = RootType(code, main, types, diagnostics, source.DesignerPath);
        Assembly? project = types.Resolve(code.Namespace is { } designed ? $"{designed}.{code.ClassName}" : code.ClassName)?.Assembly ?? projectAssemblies.FirstOrDefault();
        return (types, rootType, project, main);
    }

    public static LoadedDesign Load(DesignerSource source, IEnumerable<Assembly> projectAssemblies)
    {
        DesignerCode code = DesignerCode.Parse(source.DesignerText);
        List<Diagnostic> diagnostics = [.. SyntaxErrors(code.Tree, source.DesignerPath)];

        // The project assembly decides whether the class sees a base's internal fields.
        (TypeResolver types, Type rootType, Assembly? projectAssembly, ClassDeclarationSyntax? main) = ResolveClass(source, code, projectAssemblies, diagnostics);
        if (source.SelfType is { } self)
        {
            // A class built by its constructor: itself, as the project's build has it, when it can be created.
            if (types.Resolve(self) is { IsClass: true, IsAbstract: false } built && typeof(IComponent).IsAssignableFrom(built) && built.GetConstructor(Type.EmptyTypes) is not null)
            {
                rootType = built;
            }
            else
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Info, "WFD4005", $"{self} is not in the project's build (or has no parameterless constructor): it is shown as its base type, without what its constructor builds. Build the project to see it.") { Path = source.DesignerPath });
            }
        }
        // Components the class's constructors create beside InitializeComponent: a designer does not show
        // them, nor does this one; said once, so that a control missing from the surface is not a mystery.
        if (source.SelfType is null && main is not null && !code.InConstructor
            && main.Members.OfType<ConstructorDeclarationSyntax>().SelectMany(c => c.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
                .FirstOrDefault(n => types.Resolve(n.Type.ToString()) is { } created && typeof(IComponent).IsAssignableFrom(created)) is { } created)
        {
            diagnostics.Add(new Diagnostic(DiagnosticSeverity.Info, "WFD4006", $"The constructor of {code.ClassName} also creates components ({created.Type}): the designer shows what InitializeComponent does, as Visual Studio's does.") { Path = source.DesignerPath });
        }

        IComponent root = (IComponent)Activator.CreateInstance(rootType)!;
        DesignContainer container = new();
        container.Add(root, code.ClassName);

        // Visual inheritance: what the base classes created (their constructors ran with the root's) is part of
        // the design under the names of their fields, and the designer file's statements on it resolve to it.
        IReadOnlyList<(string Name, IComponent Component, InheritanceLevel Level)> inherited = InheritedComponents(root, rootType, code.ClassName, projectAssembly);

        // Their names make a statement on one of them that component's, also outside a section headed by its name.
        code = code.WithInheritedNames(inherited.Select(i => i.Name).ToHashSet(StringComparer.Ordinal));
        LoadedDesign design = new(code, root, rootType, container) { Types = types };
        design.Diagnostics.AddRange(diagnostics);
        Scope scope = new(types, root, container) { ProjectResources = source.ProjectResources, ClassResources = source.ClassResources, BareMembersOfRoot = true };
        foreach ((string name, IComponent component, InheritanceLevel level) in inherited)
        {
            container.Add(component, name);
            design.Inheritance[component] = level;
            scope.Variables[name] = component;
        }

        RecordInitialReferences(design);
        ExpressionEvaluator evaluator = new(scope);

        foreach (DesignerStatement statement in code.Statements)
        {
            // A value an object initializer sets: its creation applied it; its value is kept as a statement's is.
            if (statement.Element is not null)
            {
                try
                {
                    design.AssignedValues[statement.Index] = evaluator.Evaluate(statement.Value!);
                }
                catch (EvaluationException)
                {
                    // Its creation reported it.
                }

                continue;
            }

            // A call to a method the designed class declares itself (not its base type) is the user's code, which never
            // runs at design time: kept as written, like any statement the designer does not interpret.
            if (statement is { Kind: StatementKind.Call, Component: "this", Member: { } method } && !method.Contains('.', StringComparison.Ordinal)
                && rootType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).All(m => m.Name != method))
            {
                design.Diagnostics.Add(Report(DiagnosticSeverity.Info, "WFD4002", $"{method} is a method of {code.ClassName}; the call is kept as written and does not run in the designer.", statement, code, source));
                continue;
            }

            try
            {
                Execute(statement, design, scope, evaluator, source);
            }
            catch (Exception ex) when (ex is EvaluationException or TargetInvocationException or ArgumentException or InvalidOperationException or NotSupportedException or MissingMemberException or FormatException)
            {
                string message = ex is TargetInvocationException { InnerException: { } inner } ? inner.Message : ex.Message;
                design.Diagnostics.Add(Report(DiagnosticSeverity.Warning, "WFD4001", $"Not applied at design time: {message}", statement, code, source));
            }
        }

        // The base's values, and the root's own shadowed ones: whenever a class of the project is the
        // base. Read after the statements ran: the base's instance takes the size this file gives the root.
        if (design.Inheritance.Count > 0 || IsDesignedBase(rootType))
        {
            RecordBaseValues(design, rootType, projectAssembly);
        }

        return design;
    }

    /// <summary>
    ///  Whether a property is a collection whose items the designed class adds to, the only ones the loader
    ///  reads the base's items of: serialized by its content (or a tab control's pages), indexed by position, with
    ///  items that are values (objects, strings, numbers, or written as a constructor call: list view items, tree
    ///  nodes) or components (column headers, grid columns, strip items). Not a control's <c>Controls</c>, its
    ///  bindings, or a table's styles.
    /// </summary>
    public static bool IsItemCollection(PropertyDescriptor property)
    {
        Type type = property.PropertyType;
        if (type == typeof(string) || !typeof(System.Collections.IEnumerable).IsAssignableFrom(type))
        {
            return false;
        }

        if (typeof(System.Windows.Forms.TabControl.TabPageCollection).IsAssignableFrom(type))
        {
            return true;
        }

        if (property.SerializationVisibility != DesignerSerializationVisibility.Content
            || type.GetProperties().FirstOrDefault(p => p.GetIndexParameters() is [{ ParameterType: var index }] && index == typeof(int))?.PropertyType is not { } item)
        {
            return false;
        }

        if (typeof(IComponent).IsAssignableFrom(item))
        {
            return !typeof(System.Windows.Forms.Control).IsAssignableFrom(item);
        }

        try
        {
            return item == typeof(object) || item == typeof(string) || item.IsPrimitive
                || TypeDescriptor.GetConverter(item).CanConvertTo(typeof(System.ComponentModel.Design.Serialization.InstanceDescriptor));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>
    ///  The objects the inherited components hold before the file's statements run (<see cref="LoadedDesign.InitialReferences"/>):
    ///  the values of their writable properties of a reference type other than a string; and the items of their
    ///  collections (<see cref="LoadedDesign.BaseItemLists"/>).
    /// </summary>
    private static void RecordInitialReferences(LoadedDesign design)
    {
        foreach (IComponent component in design.Inheritance.Keys)
        {
            if (component.Site?.Name is not { } name)
            {
                continue;
            }

            foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(component))
            {
                // A collection the code fills and an editor adds to: its items.
                if (property.IsReadOnly && IsItemCollection(property))
                {
                    try
                    {
                        if (property.GetValue(component) is System.Collections.IEnumerable items)
                        {
                            design.BaseItemLists[(name, property.Name)] = [.. items.Cast<object?>()];
                        }
                    }
                    catch (Exception e) when (e is not OutOfMemoryException)
                    {
                        // A collection that cannot be read on a component not shown yet: not edited here (the server refuses it).
                    }

                    continue;
                }

                if (property.SerializationVisibility != DesignerSerializationVisibility.Visible || property.IsReadOnly
                    || property.PropertyType.IsValueType || property.PropertyType == typeof(string))
                {
                    continue;
                }

                try
                {
                    if (property.GetValue(component) is { } value and not string)
                    {
                        design.InitialReferences[(name, property.Name)] = value;
                    }
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    // A getter that throws on a component not shown yet: nothing to compare with.
                }
            }
        }
    }

    /// <summary>
    ///  The C# syntax errors of the designer file (WFD4004), at their lines: the statements around them may be read
    ///  differently from what was meant, so they are shown even when the design loads.
    /// </summary>
    public static IEnumerable<Diagnostic> SyntaxErrors(SyntaxTree tree, string? path) => tree.GetDiagnostics()
        .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
        .Take(20)
        .Select(d =>
        {
            FileLinePositionSpan position = d.Location.GetLineSpan();
            return new Diagnostic(DiagnosticSeverity.Error, "WFD4004", $"{d.Id}: {d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}")
            {
                Path = path,
                Line = position.StartLinePosition.Line + 1,
                Column = position.StartLinePosition.Character + 1,
            };
        });

    /// <summary>
    ///  The components the root's base classes keep in fields: the root type and its bases from the project (or
    ///  its references), up to the framework's own types (Form, UserControl, Control), base-most first; each component
    ///  once, under its field's name, with its level from the field's accessibility. A field the compiler made (an
    ///  auto-property's <c>&lt;X&gt;k__BackingField</c>) has no name code can use and is skipped; so is a field whose name
    ///  differs only by case from the class's or an earlier field's (the container's names ignore case).
    /// </summary>
    internal static IReadOnlyList<(string Name, IComponent Component, InheritanceLevel Level)> InheritedComponents(IComponent root, Type rootType, string className, Assembly? projectAssembly)
    {
        List<Type> designed = [];
        for (Type? type = rootType; type is not null && IsDesignedBase(type); type = type.BaseType)
        {
            designed.Insert(0, type);
        }

        List<(string, IComponent, InheritanceLevel)> found = [];
        HashSet<IComponent> seen = new(ReferenceEqualityComparer.Instance) { root };
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase) { className };
        foreach (Type type in designed)
        {
            foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                // A VB WithEvents field is compiled as a property of its name over a private _name field: the
                // component goes by the property's name, as accessible as the property.
                (string name, MethodBase? accessor) = WithEventsProperty(field) is { } property ? (property.Name, property.GetMethod) : (field.Name, null);
                if (!typeof(IComponent).IsAssignableFrom(field.FieldType) || !SyntaxFacts.IsValidIdentifier(name)
                    || field.GetValue(root) is not IComponent component || names.Contains(name) || !seen.Add(component))
                {
                    continue;
                }

                names.Add(name);
                bool accessible = accessor is null ? IsAccessible(field.IsPublic, field.IsFamily, field.IsFamilyOrAssembly, field.IsPrivate, field.DeclaringType!)
                    : IsAccessible(accessor.IsPublic, accessor.IsFamily, accessor.IsFamilyOrAssembly, accessor.IsPrivate, accessor.DeclaringType!);
                found.Add((name, component, accessible ? InheritanceLevel.Inherited : InheritanceLevel.InheritedReadOnly));
            }
        }

        return found;

        // Whether the designed class's code can name the field: public and protected ones anywhere; internal and
        // private protected ones only in the base's own assembly, or one it names in InternalsVisibleTo.
        bool IsAccessible(bool isPublic, bool isFamily, bool isFamilyOrAssembly, bool isPrivate, Type declaringType)
        {
            if (isPublic || isFamily || isFamilyOrAssembly)
            {
                return true;
            }

            if (isPrivate || projectAssembly is null)
            {
                return false;
            }

            Assembly declaring = declaringType.Assembly;
            string? project = projectAssembly.GetName().Name;
            return declaring == projectAssembly || declaring.GetCustomAttributes<System.Runtime.CompilerServices.InternalsVisibleToAttribute>()
                .Any(a => string.Equals(a.AssemblyName.Split(',')[0].Trim(), project, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    ///  The property a VB <c>WithEvents</c> field is accessed through: the compiler keeps the field as <c>_name</c>
    ///  with <see cref="System.Runtime.CompilerServices.AccessedThroughPropertyAttribute"/>, and the property <c>name</c>
    ///  is what code uses. Null for any other field.
    /// </summary>
    public static PropertyInfo? WithEventsProperty(FieldInfo field)
        => field.GetCustomAttribute<System.Runtime.CompilerServices.AccessedThroughPropertyAttribute>() is { } through
            ? field.DeclaringType!.GetProperty(through.PropertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            : null;

    // The framework's types (winforms-nt's assembly, the BCL) are not designed: their fields are their own.
    private static bool IsDesignedBase(Type type)
        => type != typeof(object) && type.Assembly != typeof(System.Windows.Forms.Control).Assembly && type.Assembly != typeof(Component).Assembly
            && !(type.Assembly.GetName().Name ?? "").StartsWith("System.", StringComparison.Ordinal) && type.Assembly.GetName().Name != "System";

    /// <summary>
    ///  A property's value as the component itself has it. <c>Visible</c> and <c>Enabled</c> report their parents' state
    ///  too (a control of a form never shown is not visible; an item of a closed drop-down neither), which says nothing
    ///  of the component: for those, when true is the default, the value is whether the property would be serialized
    ///  (winforms-nt answers that from the component's own state, as is usual).
    /// </summary>
    internal static object? OwnValue(IComponent component, PropertyDescriptor property)
    {
        if (property.PropertyType == typeof(bool) && property.Name is "Visible" or "Enabled"
            && property.Attributes[typeof(DefaultValueAttribute)] is not DefaultValueAttribute { Value: false })
        {
            return !property.ShouldSerializeValue(component);
        }

        return property.GetValue(component);
    }

    /// <summary>
    ///  The base's values of the inherited components: a second instance of the base type (its constructor, as
    ///  for the root), each inherited field's component read by property, then disposed. A base that cannot be made a
    ///  second time leaves no values: properties then serialize as for the form's own components.
    /// </summary>
    private static void RecordBaseValues(LoadedDesign design, Type rootType, Assembly? projectAssembly)
    {
        IComponent? second = null;
        try
        {
            second = (IComponent)Activator.CreateInstance(rootType)!;
            ApplyRootSize(design, second);
            Dictionary<string, IComponent> byName = InheritedComponents(second, rootType, design.Code.ClassName, projectAssembly).ToDictionary(c => c.Name, c => c.Component, StringComparer.Ordinal);
            foreach (IComponent component in design.Inheritance.Keys)
            {
                if (component.Site?.Name is not { } name || !byName.TryGetValue(name, out IComponent? baseComponent))
                {
                    continue;
                }

                foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(baseComponent))
                {
                    if (property.SerializationVisibility == DesignerSerializationVisibility.Visible && !property.IsReadOnly)
                    {
                        try
                        {
                            design.BaseValues[(name, property.Name)] = OwnValue(baseComponent, property);
                            design.BaseSerializes[(name, property.Name)] = property.ShouldSerializeValue(baseComponent);
                        }
                        catch (Exception e) when (e is not OutOfMemoryException)
                        {
                            // A getter that throws on an instance never shown: no base value for it.
                        }
                    }
                }
            }

            RecordBaseExtenderValues(design, byName);

            // The root's shadowed properties as the base class leaves them: the live root is no measure of them
            // (the surface shows it, at its origin), this instance, never shown, is.
            foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(second))
            {
                if (IsShadowed(isRoot: true, property.Name) && !property.IsReadOnly)
                {
                    try
                    {
                        design.BaseRootValues[property.Name] = property.GetValue(second);
                    }
                    catch (Exception e) when (e is not OutOfMemoryException)
                    {
                        // As above: no base value for it.
                    }
                }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            design.BaseValues.Clear();
            design.BaseSerializes.Clear();
            design.BaseExtenderValues.Clear();
            design.BaseRootValues.Clear();
        }
        finally
        {
            (second as IDisposable)?.Dispose();
        }
    }

    /// <summary>
    ///  Gives the base's instance the size the designer file gives the root, the way the file gives it: the
    ///  root's <c>ClientSize</c> and <c>Size</c> assignments, with what else of the root places and sizes the base's
    ///  controls (<c>Font</c>, <c>Padding</c>, <c>AutoScaleMode</c>), and its <c>SuspendLayout</c>,
    ///  <c>ResumeLayout</c> and <c>PerformLayout</c> calls, in the file's order. A control the base anchors to the right or the bottom is then
    ///  where this design has it, and that place is the base's, which needs no statement. The calls matter as much as
    ///  the size: a size set between <c>SuspendLayout</c> and <c>ResumeLayout(false)</c> leaves an anchored control where
    ///  it was, one set outside them moves it.
    /// </summary>
    private static void ApplyRootSize(LoadedDesign design, IComponent second)
    {
        if (second is not System.Windows.Forms.Control root
            || !design.Code.Statements.Any(s => s is { Kind: StatementKind.Assign, Component: "this", Member: "ClientSize" or "Size" or "Font" or "Padding" or "AutoScaleMode" } && design.AssignedValues.ContainsKey(s.Index)))
        {
            return;
        }

        try
        {
            foreach (DesignerStatement statement in design.Code.Statements.Where(s => s.Component == "this"))
            {
                switch (statement)
                {
                    case { Kind: StatementKind.Assign, Member: "ClientSize" or "Size" or "Font" or "Padding" or "AutoScaleMode" } when design.AssignedValues.TryGetValue(statement.Index, out object? size):
                        SetProperty(root, statement.Member, size);
                        break;
                    case { Kind: StatementKind.Call, Member: "SuspendLayout" }:
                        root.SuspendLayout();
                        break;
                    case { Kind: StatementKind.Call, Member: "ResumeLayout" }:
                        // ResumeLayout(false), as the designer writes it; any other argument performs the layout.
                        root.ResumeLayout(statement.Node is not ExpressionStatementSyntax { Expression: InvocationExpressionSyntax { ArgumentList.Arguments: [{ Expression: LiteralExpressionSyntax literal }] } }
                            || !literal.IsKind(SyntaxKind.FalseLiteralExpression));
                        break;
                    case { Kind: StatementKind.Call, Member: "PerformLayout" }:
                        root.PerformLayout();
                        break;
                }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A base that refuses the size keeps its own: the base's bounds are then those of its own size.
        }
    }

    /// <summary>
    ///  The base's extender values: what each inherited provider (a ToolTip the base keeps in a field) gives each
    ///  inherited component on the base's second instance, read with the provider's <c>Get</c> method of each
    ///  <see cref="ProvidePropertyAttribute"/>.
    /// </summary>
    private static void RecordBaseExtenderValues(LoadedDesign design, Dictionary<string, IComponent> baseComponents)
    {
        foreach ((string providerName, IComponent provider) in baseComponents)
        {
            if (provider is not IExtenderProvider extender)
            {
                continue;
            }

            foreach (ProvidePropertyAttribute attribute in TypeDescriptor.GetAttributes(provider).OfType<ProvidePropertyAttribute>())
            {
                foreach ((string componentName, IComponent component) in baseComponents)
                {
                    MethodInfo? getter = provider.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                        .FirstOrDefault(m => m.Name == "Get" + attribute.PropertyName && m.GetParameters() is [var receiver] && receiver.ParameterType.IsInstanceOfType(component));
                    if (getter is null || ReferenceEquals(provider, component))
                    {
                        continue;
                    }

                    try
                    {
                        if (extender.CanExtend(component))
                        {
                            design.BaseExtenderValues[(providerName, attribute.PropertyName, componentName)] = getter.Invoke(provider, [component]);
                        }
                    }
                    catch (Exception e) when (e is not OutOfMemoryException)
                    {
                        // A provider that fails on an instance never shown: no base value for it.
                    }
                }
            }
        }
    }

    private static Type RootType(DesignerCode code, ClassDeclarationSyntax? main, TypeResolver types, List<Diagnostic> diagnostics, string? path)
    {
        foreach (ClassDeclarationSyntax declaration in new[] { main, code.Class }.OfType<ClassDeclarationSyntax>())
        {
            foreach (BaseTypeSyntax baseType in declaration.BaseList?.Types ?? default)
            {
                if (types.Resolve(baseType.Type.ToString()) is { IsClass: true } type && typeof(IComponent).IsAssignableFrom(type))
                {
                    return type;
                }
            }
        }

        diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, "WFD4003", $"The base class of {code.ClassName} was not found; it is designed as a Form.") { Path = path });
        return typeof(System.Windows.Forms.Form);
    }

    private static void Execute(DesignerStatement statement, LoadedDesign design, Scope scope, ExpressionEvaluator evaluator, DesignerSource source)
    {
        switch (statement.Kind)
        {
            case StatementKind.Create:
                // new T(...), or the target-typed new(...) of a field whose type its declaration writes.
                ObjectCreationExpressionSyntax creationOfField = design.Code.ExplicitCreation(statement)
                    ?? throw new EvaluationException($"The type {statement.Component} is created as is not written.");
                Type created = evaluator.ResolveType(creationOfField.Type);
                if (statement.Component == "components" && typeof(IContainer).IsAssignableFrom(created))
                {
                    scope.Variables["components"] = design.Container;
                    break;
                }

                object? instance;
                try
                {
                    instance = evaluator.Evaluate(creationOfField);
                }
                catch (EvaluationException ex) when (ex.InnerException is not null && typeof(System.Windows.Forms.Control).IsAssignableFrom(created))
                {
                    // A control whose constructor threw: a box in its place says so, instead of the
                    // control silently missing; its statements are kept as written.
                    instance = new DesignErrorPlaceholder(created, ex.InnerException.Message);
                    design.Diagnostics.Add(Report(DiagnosticSeverity.Warning, "WFD4001",
                        $"{statement.Component} could not be created: the constructor of {created.Name} threw \"{ex.InnerException.Message}\". A placeholder shows it; its code is kept as written.", statement, design.Code, source));
                }

                if (instance is IComponent component)
                {
                    if (component.Site?.Container == design.Container)
                    {
                        design.Container.Rename(component, statement.Component!);
                    }
                    else
                    {
                        // The designed class's own field hides a base's field of the same name (of any access:
                        // C# lets a field hide an inherited one): the name is the derived component's; the
                        // base's stays on the form, no longer a part of the design.
                        if (design.Container.Find(statement.Component!) is { } hidden && !ReferenceEquals(hidden, component)
                            && design.InheritanceOf(hidden) != InheritanceLevel.NotInherited)
                        {
                            string hiddenName = hidden.Site!.Name!;
                            design.Container.Remove(hidden);
                            design.Inheritance.Remove(hidden);
                            scope.Variables.Remove(hiddenName);
                            foreach ((string, string) key in design.InitialReferences.Keys.Where(k => k.Component == hiddenName).ToList())
                            {
                                design.InitialReferences.Remove(key);
                            }

                            foreach ((string, string) key in design.BaseItemLists.Keys.Where(k => k.Component == hiddenName).ToList())
                            {
                                design.BaseItemLists.Remove(key);
                            }
                        }

                        design.Container.Add(component, statement.Component);
                    }
                }

                scope.Variables[statement.Component!] = instance;
                break;

            case StatementKind.Local:
                VariableDeclaratorSyntax variable = ((LocalDeclarationStatementSyntax)statement.Node).Declaration.Variables[0];
                if (design.Code.ExplicitCreation(statement) is { } creation && evaluator.ResolveType(creation.Type) is var localType
                    && typeof(System.ComponentModel.ComponentResourceManager).IsAssignableFrom(localType))
                {
                    scope.Variables[variable.Identifier.Text] = new DesignResources(source.ResxPath, scope.Types, source.ResxText, source.Cultures);
                }
                else
                {
                    // A target-typed creation (Label label1 = new();) is the creation of the declared type.
                    ExpressionSyntax? initializer = statement.Value is ImplicitObjectCreationExpressionSyntax targetTyped
                        && ((LocalDeclarationStatementSyntax)statement.Node).Declaration.Type is { IsVar: false } declaredType
                        ? SyntaxFactory.ObjectCreationExpression(declaredType.WithoutTrivia(), targetTyped.ArgumentList, targetTyped.Initializer)
                        : statement.Value;
                    object? local = initializer is null ? null : evaluator.Evaluate(initializer);

                    // A component the local creates (GenerateMember False) is a component of the design under the
                    // local's name, as one a field keeps. Any other local stays a value (a cell style, a list item); so
                    // does one whose name a component already has (a local may hide a field, or a base class's).
                    if (local is IComponent sited && statement.Value is BaseObjectCreationExpressionSyntax && design.Code.IsLocal(variable.Identifier.Text)
                        && design.Container.Find(variable.Identifier.Text) is null && !scope.Variables.ContainsKey(variable.Identifier.Text))
                    {
                        if (sited.Site is null)
                        {
                            design.Container.Add(sited, variable.Identifier.Text);
                        }
                        else if (sited.Site.Container == design.Container)
                        {
                            // Its constructor joined the container (new ToolTip(this.components)), as a field's does.
                            design.Container.Rename(sited, variable.Identifier.Text);
                        }
                    }

                    scope.Variables[variable.Identifier.Text] = local;
                }

                break;

            case StatementKind.Assign:
                AssignmentExpressionSyntax assignment = (AssignmentExpressionSyntax)((ExpressionStatementSyntax)statement.Node).Expression;
                string property = statement.Member!.Split('.')[^1];
                bool isRoot = statement.Component == "this";

                // A constructor's bare member (Text = "...") is the root's.
                object? OwnerOfProperty() => (assignment.Left is MemberAccessExpressionSyntax target ? evaluator.Evaluate(target.Expression) : design.Root)
                    ?? throw new EvaluationException($"The owner of {property} is null.");

                // new(...) or [...]: a value of the property's type.
                object? value = ExpressionEvaluator.IsTargetTyped(assignment.Right)
                    ? evaluator.Evaluate(assignment.Right, PropertyType(OwnerOfProperty(), property, scope.Types) ?? throw new EvaluationException($"The type of {property} is not known."))
                    : evaluator.Evaluate(assignment.Right);
                design.AssignedValues[statement.Index] = value;
                if (!statement.Member.Contains('.', StringComparison.Ordinal) && IsShadowed(isRoot, property))
                {
                    design.Shadowed[(isRoot ? design.Code.ClassName : statement.Component!, property)] = value;
                    break;
                }

                SetProperty(OwnerOfProperty()!, property, value, scope.Types);
                break;

            case StatementKind.AttachEvent:
                design.Events.Add(new EventBinding(statement.Component == "this" ? design.Code.ClassName : statement.Component!, statement.Member!, HandlerName(statement.Value!)));
                break;

            case StatementKind.DetachEvent:
                break;

            case StatementKind.Call:
                evaluator.Evaluate(((ExpressionStatementSyntax)statement.Node).Expression);
                break;

            default:
                design.Diagnostics.Add(Report(DiagnosticSeverity.Info, "WFD4002", "A statement the designer does not understand is kept as written.", statement, design.Code, source));
                break;
        }
    }

    /// <summary>The type of the property <see cref="SetProperty"/> sets (a C# 14 extension property's too), or null.</summary>
    internal static Type? PropertyType(object? owner, string name, TypeResolver? types = null)
        => owner is null ? null
            : TypeDescriptor.GetProperties(owner)[name]?.PropertyType
                ?? ExpressionEvaluator.FindProperty(owner.GetType(), name, BindingFlags.Public | BindingFlags.Instance)?.PropertyType
                ?? types?.ExtensionAccessor("set_" + name, owner.GetType())?.GetParameters()[1].ParameterType;

    internal static void SetProperty(object owner, string name, object? value, TypeResolver? types = null)
    {
        PropertyDescriptor? descriptor = TypeDescriptor.GetProperties(owner)[name];
        if (descriptor is not null && !descriptor.IsReadOnly)
        {
            if (!ExpressionEvaluator.TryConvert(value, descriptor.PropertyType, out object? converted, out _))
            {
                throw new EvaluationException($"{name} expects {descriptor.PropertyType.Name}, not {value?.GetType().Name ?? "null"}.");
            }

            descriptor.SetValue(owner, converted);
            return;
        }

        PropertyInfo? property = ExpressionEvaluator.FindProperty(owner.GetType(), name, BindingFlags.Public | BindingFlags.Instance);
        if (property is null && types?.ExtensionAccessor("set_" + name, owner.GetType()) is { } setter)
        {
            // A C# 14 extension property: its static setter, the owner first.
            Type valueType = setter.GetParameters()[1].ParameterType;
            if (!ExpressionEvaluator.TryConvert(value, valueType, out object? argument, out _))
            {
                throw new EvaluationException($"{name} expects {valueType.Name}, not {value?.GetType().Name ?? "null"}.");
            }

            try
            {
                setter.Invoke(null, [owner, argument]);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw new EvaluationException($"{setter.DeclaringType?.Name}.{name} failed: {ex.InnerException.Message}", ex.InnerException);
            }

            return;
        }

        if (property is null)
        {
            throw new EvaluationException($"{owner.GetType().Name} has no writable property {name}.");
        }
        if (!property.CanWrite || !ExpressionEvaluator.TryConvert(value, property.PropertyType, out object? fallback, out _))
        {
            throw new EvaluationException($"{owner.GetType().Name}.{name} cannot be set to {value?.GetType().Name ?? "null"}.");
        }

        property.SetValue(owner, fallback);
    }

    /// <summary><c>new System.EventHandler(this.button1_Click)</c> or <c>this.button1_Click</c> → <c>button1_Click</c>.</summary>
    internal static string HandlerName(ExpressionSyntax value) => value switch
    {
        ObjectCreationExpressionSyntax { ArgumentList.Arguments: [var argument] } => HandlerName(argument.Expression),
        MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
        IdentifierNameSyntax identifier => identifier.Identifier.Text,
        _ => value.ToString(),
    };

    private static Diagnostic Report(DiagnosticSeverity severity, string code, string message, DesignerStatement statement, DesignerCode designer, DesignerSource source)
    {
        FileLinePositionSpan position = designer.Tree.GetLineSpan(statement.Node.Span);
        return new Diagnostic(severity, code, message)
        {
            Path = source.DesignerPath,
            Line = position.StartLinePosition.Line + 1,
            Column = position.StartLinePosition.Character + 1,
            ComponentId = statement.Component == "this" ? designer.ClassName : statement.Component,
        };
    }

    private sealed class Scope(TypeResolver types, object root, DesignContainer container) : IEvaluationScope
    {
        public Dictionary<string, object?> Variables { get; } = new(StringComparer.Ordinal) { ["components"] = container };

        public TypeResolver Types => types;

        public object Root => root;

        public bool TryGetVariable(string name, out object? value) => Variables.TryGetValue(name, out value);

        public bool BareMembersOfRoot { get; init; }

        public ProjectResources? ProjectResources { get; init; }

        private IReadOnlyDictionary<string, object?>? _resources;

        public bool TryGetProjectResource(string name, out object? value)
        {
            value = null;
            _resources ??= ProjectResources?.Entries(new DesignResources.TypeResolution(types));
            return _resources is not null && _resources.TryGetValue(name, out value);
        }

        public IReadOnlyDictionary<string, ProjectResources> ClassResources { get; init; } = new Dictionary<string, ProjectResources>();

        private readonly Dictionary<string, IReadOnlyDictionary<string, object?>> _classResources = new(StringComparer.Ordinal);

        public bool TryGetClassResource(string className, string name, out object? value)
        {
            value = null;
            if (!ClassResources.TryGetValue(className, out ProjectResources? file))
            {
                return false;
            }

            if (!_classResources.TryGetValue(className, out IReadOnlyDictionary<string, object?>? entries))
            {
                _classResources[className] = entries = file.Entries(new DesignResources.TypeResolution(types));
            }

            return entries.TryGetValue(name, out value);
        }
    }
}
