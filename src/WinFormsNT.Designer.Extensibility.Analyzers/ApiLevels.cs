// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Globalization;
using Microsoft.CodeAnalysis;

namespace WinFormsNT.Design.Analyzers;

/// <summary>
///  The API level each type and member of WinFormsNT.Designer.Extensibility came with (docs/EXTENDING.md, "Since API level 2").
///  What is not listed is of level 1. The analyzer does not reference the API, so the names are written here; its tests
///  check them against the API assembly, with a list of every member of level 1 (a member that is in neither fails
///  them). A new level adds its names here.
/// </summary>
internal static class ApiLevels
{
    /// <summary>The namespace of the API.</summary>
    public const string Namespace = "WinFormsNT.Design";

    /// <summary>The API's assembly.</summary>
    public const string Assembly = "WinFormsNT.Designer.Extensibility";

    /// <summary>The highest level this analyzer knows.</summary>
    public const int Highest = 4;

    /// <summary>The types a level added, by name.</summary>
    public static readonly IReadOnlyDictionary<string, int> Types = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["DesignerApi"] = 2,
        ["InputAdorner"] = 2,
        ["DragAdorner"] = 2,
        ["ClickAdorner"] = 2,
        ["TextAdorner"] = 2,
        ["TextEntry"] = 2,
        ["AdornerMenuItem"] = 2,
        ["DropSlot"] = 2,
        ["NewComponentChild"] = 2,
        ["AdornerCursor"] = 2,
        ["AdornerLook"] = 2,
        ["AdornerScope"] = 2,
        ["DragAxis"] = 2,
        ["AdornerIcon"] = 2,
        ["TextActivation"] = 2,
        ["TextEntryKey"] = 2,
        ["SnapLinePriority"] = 2,
        ["IToolboxUser"] = 3,
        ["DesignerActionService"] = 4,
        ["DesignerActionUIService"] = 4,
    };

    /// <summary>
    ///  The members a level added to a type of a lower level: <c>Type.Member</c> for every overload of the name, or
    ///  <c>Type.Member(Parameter,Parameter)</c> for one overload, with the parameters' type names as
    ///  <see cref="Signature"/> writes them; a constructor's name is <c>.ctor</c>.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> Members = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["ComponentDesigner.GetProperty"] = 2,
        ["ComponentDesigner.SetProperty"] = 2,
        ["ControlDesigner.InputAdorners"] = 2,
        ["ControlDesigner.GetDropSlots"] = 2,
        ["ControlDesigner.OnDrop"] = 2,
        ["NewComponentValues.AddChild"] = 2,
        ["NewComponentValues.AddItem"] = 2,
        ["NewComponentValues.Children"] = 2,
        ["NewComponentValues.Items"] = 2,
        ["NewComponentValues..ctor(String,Func)"] = 2,
        ["SnapLine.Priority"] = 2,
        ["DesignerActionList.AutoShow"] = 2,
    };

    /// <summary>
    ///  The identifiers a source may name a type or member of a later level by: the analyzer asks for the symbol of
    ///  these names only. (A constructor is named by its type.)
    /// </summary>
    public static readonly HashSet<string> Names = new(
        Types.Keys.Concat(Members.Keys.Select(key =>
        {
            int dot = key.IndexOf('.');
            string member = key.Substring(dot + 1);
            int parameters = member.IndexOf('(');
            member = parameters < 0 ? member : member.Substring(0, parameters);
            return member == ".ctor" ? key.Substring(0, dot) : member;
        })),
        StringComparer.Ordinal);

    /// <summary>
    ///  An API level as the property WinFormsNTDesignerApiLevel and a <c>design/&lt;level&gt;/</c> folder write it: an
    ///  integer from 1 in plain digits (<c>2</c>; not <c>02</c>, <c>+2</c>, <c>2.0</c>).
    /// </summary>
    public static bool TryParseLevel(string text, out int level)
        => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out level) && level >= 1 && level.ToString(CultureInfo.InvariantCulture) == text;

    /// <summary>
    ///  The member a symbol first was: an accessor's property, and for an override (a vendor's own, or the API's of its
    ///  own member) the declaration it overrides in the end.
    /// </summary>
    public static ISymbol Declaration(ISymbol symbol)
    {
        symbol = symbol.OriginalDefinition;
        if (symbol is IMethodSymbol { AssociatedSymbol: { } accessorOf })
        {
            symbol = accessorOf.OriginalDefinition;
        }

        while (true)
        {
            ISymbol? overridden = symbol switch
            {
                IMethodSymbol method => method.OverriddenMethod,
                IPropertySymbol property => property.OverriddenProperty,
                IEventSymbol @event => @event.OverriddenEvent,
                _ => null,
            };
            if (overridden is null)
            {
                return symbol;
            }

            symbol = overridden.OriginalDefinition;
        }
    }

    /// <summary>
    ///  The level a symbol needs when named in source: a type's own level, or a listed member's, for the member first
    ///  declared (<see cref="Declaration"/>). A member of a type of a higher level is not counted again (1): whoever
    ///  reaches it named the type or a listed member first. A constructor has its type's level, or its own when listed.
    ///  Null for a symbol that is not the API's.
    /// </summary>
    public static int? Of(ISymbol symbol)
    {
        symbol = Declaration(symbol);
        if (symbol.ContainingAssembly?.Name != Assembly)
        {
            return null;
        }

        if (symbol is INamedTypeSymbol type)
        {
            return type.ContainingType is null && Types.TryGetValue(type.Name, out int typeLevel) ? typeLevel : 1;
        }

        if (symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor)
        {
            return Math.Max(Of(constructor.ContainingType) ?? 1, OfListedMember(constructor) ?? 1);
        }

        return OfListedMember(symbol) ?? 1;
    }

    /// <summary>The level of a member that <see cref="Members"/> lists (one overload, or its name); null when it does not.</summary>
    public static int? OfListedMember(ISymbol symbol)
    {
        symbol = Declaration(symbol);
        if (symbol.ContainingAssembly?.Name != Assembly || symbol.ContainingType is not { } declaring || symbol is not (IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol))
        {
            return null;
        }

        string name = declaring.Name + "." + symbol.Name;
        return symbol is IMethodSymbol method && Members.TryGetValue(name + Signature(method), out int overload) ? overload
            : Members.TryGetValue(name, out int level) ? level
            : null;
    }

    /// <summary>A method's parameters as the table writes them: <c>(String,Func)</c>, the types' names without namespaces or type arguments.</summary>
    public static string Signature(IMethodSymbol method) => "(" + string.Join(",", method.Parameters.Select(p => TypeName(p.Type))) + ")";

    private static string TypeName(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => TypeName(array.ElementType) + "[]",
        IPointerTypeSymbol pointer => TypeName(pointer.PointedAtType) + "*",
        _ => type.MetadataName.Split('`')[0],
    };
}
