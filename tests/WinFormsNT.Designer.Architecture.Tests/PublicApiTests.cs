// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Reflection;
using System.Runtime.CompilerServices;

namespace WinFormsNT.Designer.Architecture.Tests;

/// <summary>
///  Phase 6: the public API grants no
///  access to its internals, and the built-in designers reference nothing of the designer but the public API, so a
///  built-in can do nothing a third party cannot.
/// </summary>
public sealed class PublicApiTests
{
    private const string Api = "WinFormsNT.Designer.Extensibility";
    private const string BuiltIns = "WinFormsNT.Designer.Designers";

    [Fact]
    public void TheApi_GrantsNoInternalsVisibleTo()
    {
        Assert.Empty(Assembly.Load(Api).GetCustomAttributes<InternalsVisibleToAttribute>());
    }

    [Fact]
    public void BuiltInDesigners_ReferenceOnlyThePublicApi_OfTheDesigner()
    {
        AssemblyName[] references = Assembly.Load(BuiltIns).GetReferencedAssemblies();
        Assert.Contains(references, r => r.Name == Api);
        Assert.Empty(references.Where(r => r.Name!.StartsWith("WinFormsNT.Designer.", StringComparison.Ordinal) && r.Name != Api).Select(r => r.Name));
        Assert.DoesNotContain(references, r => r.Name == "winforms-nt-designer");
    }

    /// <summary>The types API level 2 added.</summary>
    private static readonly string[] s_levelTwoTypes =
    [
        "DesignerApi", "InputAdorner", "DragAdorner", "ClickAdorner", "TextAdorner", "TextEntry", "AdornerMenuItem", "DropSlot", "NewComponentChild",
        "AdornerCursor", "AdornerLook", "AdornerScope", "DragAxis", "AdornerIcon", "TextActivation", "TextEntryKey", "SnapLinePriority",
    ];

    /// <summary>The types API level 3 added.</summary>
    private static readonly string[] s_levelThreeTypes = ["IToolboxUser"];

    /// <summary>The types API level 4 added.</summary>
    private static readonly string[] s_levelFourTypes = ["DesignerActionService", "DesignerActionUIService"];

    [Fact]
    public void TheApiLevel_IsFour_AndItsTypesAreDocumented()
    {
        Assembly api = Assembly.Load(Api);
        // A property, never a constant: a constant would be compiled into the vendor's design assembly, which would
        // then report the level it was built against instead of the running designer's.
        Type designerApi = api.GetType("WinFormsNT.Design.DesignerApi", throwOnError: true)!;
        Assert.Empty(designerApi.GetFields(BindingFlags.Public | BindingFlags.Static));
        Assert.Equal(4, designerApi.GetProperty("Level", BindingFlags.Public | BindingFlags.Static)!.GetValue(null));

        string extending = File.ReadAllText(Path.Combine(RepoFiles.Root, "docs", "EXTENDING.md"));
        Assert.Contains("## Since API level 2", extending, StringComparison.Ordinal);
        Assert.Contains("## Since API level 3", extending, StringComparison.Ordinal);
        Assert.Contains("## Since API level 4", extending, StringComparison.Ordinal);
        foreach (string name in s_levelTwoTypes.Concat(s_levelThreeTypes).Concat(s_levelFourTypes))
        {
            Assert.True(api.GetType("WinFormsNT.Design." + name) is { IsPublic: true }, $"{name} is not a public type of the API.");
            Assert.True(extending.Contains($"`{name}", StringComparison.Ordinal), $"{name} is not documented in docs/EXTENDING.md.");
        }

        // The list above is every type added: the types of level 1 are the rest.
        string[] levelOne =
        [
            "Adorner", "ComponentDesigner", "ControlDesigner", "DesignerActionHeaderItem", "DesignerActionItem", "DesignerActionList",
            "DesignerActionMethodItem", "DesignerActionPropertyItem", "DesignerActionTextItem", "DocumentDesigner", "NewComponentValues",
            "ParentControlDesigner", "PropertyEditor", "PropertyEditorContext", "PropertyEditorStyle", "SelectionRules", "SnapLine", "SnapLineType",
        ];
        Assert.Equal(levelOne.Concat(s_levelTwoTypes).Concat(s_levelThreeTypes).Concat(s_levelFourTypes).Order(StringComparer.Ordinal), api.GetExportedTypes().Select(t => t.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>An input adorner's kinds are fixed (the client runs each one): a vendor cannot derive a new kind.</summary>
    [Fact]
    public void InputAdorner_CannotBeDerivedOutsideTheApi()
    {
        Assembly api = Assembly.Load(Api);
        Type adorner = api.GetType("WinFormsNT.Design.InputAdorner", throwOnError: true)!;
        Assert.DoesNotContain(adorner.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), c => c.IsPublic || c.IsFamily || c.IsFamilyOrAssembly);
        Assert.All(api.GetExportedTypes().Where(t => t.IsSubclassOf(adorner)), t => Assert.True(t.IsSealed, $"{t.Name} is not sealed."));
    }

    /// <summary>The adorners' callbacks are the host's to call: public (another assembly calls them), hidden from completion.</summary>
    [Fact]
    public void AdornerCallbacks_AreHiddenFromDesigners()
    {
        Assembly api = Assembly.Load(Api);
        (string Type, string Member)[] callbacks = [("DragAdorner", "Dropped"), ("ClickAdorner", "Clicked"), ("TextAdorner", "Entered"), ("AdornerMenuItem", "Invoked")];
        foreach ((string type, string member) in callbacks)
        {
            PropertyInfo property = api.GetType("WinFormsNT.Design." + type, throwOnError: true)!.GetProperty(member)!;
            Assert.True(typeof(Delegate).IsAssignableFrom(property.PropertyType));
            Assert.Equal(System.ComponentModel.EditorBrowsableState.Never, property.GetCustomAttribute<System.ComponentModel.EditorBrowsableAttribute>()?.State);
        }

        // A separator is made by the API only.
        PropertyInfo separator = api.GetType("WinFormsNT.Design.AdornerMenuItem", throwOnError: true)!.GetProperty("IsSeparator")!;
        Assert.False(separator.SetMethod!.IsPublic);
    }

    [Fact]
    public void ThePublicApi_IsDeclared()
    {
        // The analyzers fail the build on undeclared public symbols; the files must exist and declare the types.
        string unshipped = File.ReadAllText(Path.Combine(RepoFiles.Root, "src", Api, "PublicAPI.Unshipped.txt"));
        string shipped = File.ReadAllText(Path.Combine(RepoFiles.Root, "src", Api, "PublicAPI.Shipped.txt"));
        foreach (Type type in Assembly.Load(Api).GetExportedTypes())
        {
            Assert.True(unshipped.Contains($"\n{type.FullName}\n", StringComparison.Ordinal) || shipped.Contains($"\n{type.FullName}\n", StringComparison.Ordinal), $"{type.FullName} is not declared.");
        }
    }
}
