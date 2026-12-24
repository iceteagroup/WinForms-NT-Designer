// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Windows.Forms;
using WinFormsNT.Design;
using WinFormsNT.Design.Designers;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The designer of each designed component (Phase 6), created on first use and kept as long as the
///  component lives: the one its <see cref="DesignerAttribute"/> names in a design assembly, else the built-in one.
///  Every call into a designer goes through <see cref="Call"/>: a designer that throws is replaced by the built-in one
///  for its component, the failure is reported (<see cref="Faulted"/>), and a designer type that fails
///  <see cref="FailuresBeforeDisabled"/> times is no longer used in this server. UI thread.
/// </summary>
public static class ComponentDesigners
{
    /// <summary>Failures after which a designer type is disabled for the session.</summary>
    public const int FailuresBeforeDisabled = 3;

    /// <summary>Assemblies named by winforms-nt's own [Designer] attributes (designers of another product): not here, never probed.</summary>
    private static readonly HashSet<string> s_stockDesignAssemblies = new(StringComparer.OrdinalIgnoreCase) { "System.Design", "System.Windows.Forms.Design" };

    private static readonly ConditionalWeakTable<IComponent, ComponentDesigner> s_designers = [];
    private static readonly Dictionary<Type, int> s_failures = [];

    /// <summary>What was said about design assemblies, per load of a project: a new load context says it again.</summary>
    private static readonly ConditionalWeakTable<AssemblyLoadContext, HashSet<string>> s_reported = [];

    /// <summary>A designer failed: the component, the designer's type and the exception. Raised on the UI thread.</summary>
    public static event Action<IComponent, Type, Exception>? Faulted;

    /// <summary>
    ///  A component's <see cref="DesignerAttribute"/> names a designer that is not found (its design assembly is
    ///  missing, or has no such type): the component and the name. The built-in designer is used. Raised on the UI thread.
    /// </summary>
    public static event Action<IComponent, string>? DesignerNotFound;

    /// <summary>
    ///  A design assembly was found and is about to be loaded: its file and the folder chosen (the server logs it).
    ///  Also raised with no file when a package has the assembly only for API levels above this designer's. Each is
    ///  raised once per load of the project (a file that cannot be loaded is found again with every component).
    ///  Raised on the thread that resolves the designer or editor.
    /// </summary>
    internal static event Action<DesignAssemblyLocation>? DesignAssemblyFound;

    /// <summary>The designer of a component of <paramref name="design"/> (its root gets a document designer).</summary>
    public static ComponentDesigner Of(LoadedDesign design, IComponent component) => Of(component, component == design.Root);

    /// <summary>The designer of a component; <paramref name="isRoot"/> says whether it is the root of its design.</summary>
    public static ComponentDesigner Of(IComponent component, bool isRoot)
    {
        if (s_designers.TryGetValue(component, out ComponentDesigner? designer) && designer is DocumentDesigner == isRoot)
        {
            return designer;
        }

        designer = Create(component, isRoot);
        s_designers.AddOrUpdate(component, designer);
        return designer;
    }

    /// <summary>The control designer of a control (every control has one).</summary>
    public static ControlDesigner OfControl(LoadedDesign design, Control control) => (ControlDesigner)Of(design, control);

    /// <summary>
    ///  Calls into a component's designer. If it throws, the component gets its built-in designer (which is called
    ///  instead), and the failure is reported.
    /// </summary>
    public static T Call<TDesigner, T>(LoadedDesign design, IComponent component, Func<TDesigner, T> call)
        where TDesigner : ComponentDesigner
    {
        ComponentDesigner designer = Of(design, component);
        try
        {
            return call((TDesigner)designer);
        }
        catch (Exception ex) when (!IsBuiltIn(designer))
        {
            ComponentDesigner fallback = Fail(component, designer, ex, component == design.Root);
            return call((TDesigner)fallback);
        }
    }

    /// <summary>The selection rules of a control's designer.</summary>
    public static SelectionRules Rules(LoadedDesign design, Control control) => Call<ControlDesigner, SelectionRules>(design, control, d => d.SelectionRules);

    /// <summary>The snaplines of a control's designer (its own lines; the host adds edges, margins and padding).</summary>
    public static IReadOnlyList<SnapLine> SnapLines(LoadedDesign design, Control control) => Call<ControlDesigner, IReadOnlyList<SnapLine>>(design, control, d => [.. d.SnapLines]);

    /// <summary>
    ///  The smart tag's action lists of a component: its designer's, those added with the design's
    ///  DesignerActionService, and the properties its type marks with <c>[DesignerActionList]</c>
    ///  (<see cref="MarkedPropertiesActions"/>), except those another list has. Dock in Parent Container stays last.
    /// </summary>
    public static IReadOnlyList<DesignerActionList> ActionLists(LoadedDesign design, IComponent component)
    {
        List<DesignerActionList> lists = [.. Call<ComponentDesigner, IReadOnlyList<DesignerActionList>>(design, component, d => [.. d.ActionLists]), .. DocumentHost.DesignActions.Added(design, component)];
        PropertyDescriptor[] marked = MarkedPropertiesActions.Marked(component);
        if (marked.Length > 0)
        {
            HashSet<string> listed = [.. lists.SelectMany(l => Items(design, l)).OfType<DesignerActionPropertyItem>().Select(i => i.MemberName)];
            marked = [.. marked.Where(p => !listed.Contains(p.Name))];
        }

        if (marked.Length > 0)
        {
            int dock = lists.FindIndex(l => l is DockActions);
            lists.Insert(dock < 0 ? lists.Count : dock, new MarkedPropertiesActions(component, marked));
        }

        return lists;
    }

    /// <summary>
    ///  Whether a component just added from the toolbox shows its smart tag: it has an item, and the item's list does not
    ///  refuse (<see cref="DesignerActionList.AutoShow"/>).
    /// </summary>
    public static bool ShowsActionsWhenAdded(LoadedDesign design, IComponent component)
        => ActionLists(design, component).Any(l => Call<ComponentDesigner, bool>(design, component, _ => l.AutoShow) && Items(design, l).Count > 0);

    /// <summary>The items of an action list, through the same fault isolation as its designer.</summary>
    public static IReadOnlyList<DesignerActionItem> Items(LoadedDesign design, DesignerActionList list)
        => Call<ComponentDesigner, IReadOnlyList<DesignerActionItem>>(design, list.Component, _ => [.. list.GetItems()]);

    /// <summary>
    ///  The input adorners of a control's designer (API level 2). A list the host cannot publish
    ///  is its designer's failure, as an exception is: two adorners of one id, one that stands for a component which
    ///  is not designed, a drag adorner whose minimum is above its maximum, a menu or a text that is null, or a value
    ///  outside its enumeration.
    /// </summary>
    public static IReadOnlyList<InputAdorner> InputAdorners(LoadedDesign design, Control control) => Call<ControlDesigner, IReadOnlyList<InputAdorner>>(design, control, d =>
    {
        InputAdorner[] adorners = [.. d.InputAdorners];
        if (adorners.Any(a => a is null))
        {
            throw new InvalidOperationException("An input adorner is null.");
        }

        if (adorners.FirstOrDefault(a => a.Component is { } c && DesignGeometry.Name(design, c) is null) is { } foreign)
        {
            throw new InvalidOperationException($"The input adorner {foreign.Id} stands for a component that is not part of the design.");
        }

        if (adorners.GroupBy(a => a.Id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            throw new InvalidOperationException($"Two input adorners have the id {twice.Key}.");
        }

        if (adorners.OfType<DragAdorner>().FirstOrDefault(a => a.Minimum > a.Maximum) is { } inverted)
        {
            throw new InvalidOperationException($"The drag adorner {inverted.Id} has a minimum above its maximum.");
        }

        if (adorners.FirstOrDefault(a => !IsWellFormed(a)) is { } malformed)
        {
            throw new InvalidOperationException($"The input adorner {malformed.Id} has a null menu, item or text, or a value outside its enumeration.");
        }

        return adorners;
    });

    private static bool IsWellFormed(InputAdorner adorner)
    {
        static bool Menu(IReadOnlyList<AdornerMenuItem>? items) => items is not null && items.All(i => i is { DisplayName: not null } && Menu(i.Items));
        return Enum.IsDefined(adorner.Cursor) && Enum.IsDefined(adorner.Look) && Enum.IsDefined(adorner.Scope) && Menu(adorner.Menu) && adorner switch
        {
            DragAdorner drag => Enum.IsDefined(drag.Axis),
            ClickAdorner click => Enum.IsDefined(click.Icon),
            TextAdorner text => text.Text is not null && (text.Activation & ~(TextActivation.Click | TextActivation.ClickWhenSelected | TextActivation.Typing)) == 0,
            _ => false,
        };
    }

    /// <summary>
    ///  A designer failed in code the host did not call through <see cref="Call"/> (a handler of an event it subscribed
    ///  to): as there, its component gets the built-in designer and the failure is reported. Nothing happens when the
    ///  designer was already replaced.
    /// </summary>
    internal static void Failed(LoadedDesign design, ComponentDesigner designer, Exception exception)
    {
        IComponent component = designer.Component;
        if (!IsBuiltIn(designer) && s_designers.TryGetValue(component, out ComponentDesigner? current) && ReferenceEquals(current, designer))
        {
            Fail(component, designer, exception, component == design.Root);
        }
    }

    private static bool IsBuiltIn(ComponentDesigner designer) => designer.GetType().Assembly == typeof(BuiltInDesigners).Assembly || designer.GetType().Assembly == typeof(ComponentDesigner).Assembly;

    private static ComponentDesigner Fail(IComponent component, ComponentDesigner designer, Exception ex, bool isRoot)
    {
        Type type = designer.GetType();
        lock (s_failures)
        {
            s_failures[type] = s_failures.GetValueOrDefault(type) + 1;
        }

        ComponentDesigner fallback = BuiltInDesigners.Create(component, isRoot);
        s_designers.AddOrUpdate(component, fallback);

        // The replaced designer lets go of what it holds (its subscriptions to the design's services).
        try
        {
            designer.Dispose();
        }
        catch (Exception disposal) when (disposal is not OutOfMemoryException)
        {
            // It failed already; that failure is the one reported.
        }

        Faulted?.Invoke(component, type, ex);
        return fallback;
    }

    private static ComponentDesigner Create(IComponent component, bool isRoot)
    {
        Type? custom = DesignerTypeFromAttributes(component, isRoot);
        if (custom is not null)
        {
            ComponentDesigner? designer = null;
            try
            {
                designer = (ComponentDesigner)Activator.CreateInstance(custom)!;
                designer.Initialize(component);
                return designer;
            }
            catch (Exception ex)
            {
                return Fail(component, designer ?? new ComponentDesigner(), ex is TargetInvocationException { InnerException: { } inner } ? inner : ex, isRoot);
            }
        }

        return BuiltInDesigners.Create(component, isRoot);
    }

    /// <summary>
    ///  The designer type a component's <see cref="DesignerAttribute"/> names, when it is one of ours (a
    ///  <see cref="ComponentDesigner"/>, a <see cref="ControlDesigner"/> for controls, a <see cref="DocumentDesigner"/> for
    ///  the root) and its type is not disabled; null otherwise.
    /// </summary>
    private static Type? DesignerTypeFromAttributes(IComponent component, bool isRoot)
    {
        Type required = isRoot ? typeof(DocumentDesigner) : component is Control ? typeof(ControlDesigner) : typeof(ComponentDesigner);
        foreach (DesignerAttribute attribute in TypeDescriptor.GetAttributes(component).OfType<DesignerAttribute>())
        {
            Type? resolved = Resolve(attribute.DesignerTypeName, component.GetType().Assembly);
            if (resolved is null && !NamesStockAssembly(attribute.DesignerTypeName))
            {
                DesignerNotFound?.Invoke(component, attribute.DesignerTypeName);
            }

            if (resolved is { } type && required.IsAssignableFrom(type) && !type.IsAbstract)
            {
                lock (s_failures)
                {
                    if (s_failures.GetValueOrDefault(type) >= FailuresBeforeDisabled)
                    {
                        return null;
                    }
                }

                return type;
            }
        }

        return null;
    }

    /// <summary>Whether "Type, Assembly" names a type of System.Design or System.Windows.Forms.Design (the built-in designers stand for them).</summary>
    private static bool NamesStockAssembly(string typeName)
    {
        int comma = typeName.IndexOf(',', StringComparison.Ordinal);
        try
        {
            return comma >= 0 && s_stockDesignAssemblies.Contains(new AssemblyName(typeName[(comma + 1)..].Trim()).Name!);
        }
        catch (Exception ex) when (ex is ArgumentException or FileLoadException)
        {
            return false;
        }
    }

    /// <summary>
    ///  Resolves "Type, Assembly" in the load context of the component's assembly: an assembly already loaded there, or a
    ///  design assembly next to the runtime assembly or in its package's <c>design/</c> folder (docs/EXTENDING.md).
    /// </summary>
    internal static Type? Resolve(string typeName, Assembly runtime)
    {
        int comma = typeName.IndexOf(',', StringComparison.Ordinal);
        if (comma < 0)
        {
            return runtime.GetType(typeName, throwOnError: false);
        }

        string name = typeName[..comma].Trim();
        string assemblyName = new AssemblyName(typeName[(comma + 1)..].Trim()).Name!;
        if (s_stockDesignAssemblies.Contains(assemblyName))
        {
            return null;
        }

        AssemblyLoadContext context = AssemblyLoadContext.GetLoadContext(runtime) ?? AssemblyLoadContext.Default;
        Assembly? assembly = context.Assemblies.FirstOrDefault(a => string.Equals(a.GetName().Name, assemblyName, StringComparison.OrdinalIgnoreCase));
        if (assembly is null && DesignAssemblyPath(runtime, assemblyName) is { } path)
        {
            assembly = context.LoadFromAssemblyPath(path);
        }

        return assembly?.GetType(name, throwOnError: false);
    }

    /// <summary>
    ///  Where a design assembly is looked for: next to the runtime assembly, then in its package's design/ folder, the
    ///  folder of the highest API level not above this designer's first (<see cref="DesignFolders"/>).
    /// </summary>
    internal static string? DesignAssemblyPath(Assembly runtime, string assemblyName)
    {
        if (string.IsNullOrEmpty(runtime.Location))
        {
            return null;
        }

        // Where the runtime assembly was loaded from (a project's output), and, when a package brings it, its file in the
        // package folder (the output has a copy of lib/ only).
        List<string> directories = [Path.GetDirectoryName(runtime.Location)!];
        AssemblyLoadContext context = AssemblyLoadContext.GetLoadContext(runtime) ?? AssemblyLoadContext.Default;
        if (context is ProjectSystem.ProjectLoadContext project && project.PackageAsset(runtime.GetName().Name!) is { } asset)
        {
            directories.Add(Path.GetDirectoryName(asset)!);
        }

        DesignAssemblyLocation location = DesignFolders.Find(directories, assemblyName, DesignerApi.Level);

        if (FirstInContext(context, location, directories[^1]))
        {
            DesignAssemblyFound?.Invoke(location);
        }

        return location.Path;
    }

    /// <summary>
    ///  Whether a find is the first of its kind in a load context: a file found, or none usable in a place although the
    ///  package has levels above this designer's (a place without any is nothing to say).
    /// </summary>
    internal static bool FirstInContext(AssemblyLoadContext context, DesignAssemblyLocation location, string place)
    {
        if (location.Path is null && location.LevelsAbove.Count == 0)
        {
            return false;
        }

        HashSet<string> reported = s_reported.GetValue(context, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        lock (reported)
        {
            return reported.Add(location.AssemblyName + "|" + (location.Path ?? place));
        }
    }
}
