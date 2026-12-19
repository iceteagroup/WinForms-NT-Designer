// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Globalization;
using System.Reflection;

namespace WinFormsNT.Designer.Serialization;

/// <summary>
///  How the designer writes the code it adds or rewrites in a .Designer.cs file. <see cref="Classic"/> is Visual
///  Studio's CodeDom style (<c>this.button1 = new System.Windows.Forms.Button();</c>,
///  <c>this.button1.Click += new System.EventHandler(this.button1_Click);</c>); <see cref="Modern(string?)"/> writes
///  today's C# where the project's language version has it: target-typed <c>new()</c> (C# 9), method group event
///  handlers and collection expressions (C# 12). The designer reads either style, and lines it does not touch stay
///  as they are written.
/// </summary>
public sealed record DesignerCodeStyle
{
    /// <summary>Visual Studio's style: every type written out.</summary>
    public static DesignerCodeStyle Classic { get; } = new();

    /// <summary>
    ///  <c>this.button1 = new();</c>, <c>Label label1 = new();</c>, and a value of the property's own type as
    ///  <c>new(12, 12)</c>.
    /// </summary>
    public bool TargetTypedNew { get; init; }

    /// <summary><c>this.button1.Click += this.button1_Click;</c>.</summary>
    public bool MethodGroupEvents { get; init; }

    /// <summary><c>this.Controls.AddRange([this.button1, this.label1]);</c>.</summary>
    public bool CollectionExpressions { get; init; }

    /// <summary>
    ///  The modern style a project's <c>LangVersion</c> allows: none, <c>default</c>, <c>latest</c>, <c>latestMajor</c>
    ///  and <c>preview</c> allow all of it (the designer works on .NET 10 projects, C# 14); a number turns off what
    ///  came later than it (<c>8.0</c>: no target-typed new, <c>11</c>: no collection expressions).
    /// </summary>
    public static DesignerCodeStyle Modern(string? langVersion = null)
    {
        double version = Version(langVersion);
        return new DesignerCodeStyle
        {
            TargetTypedNew = version >= 9,
            MethodGroupEvents = version >= 2,
            CollectionExpressions = version >= 12,
        };
    }

    /// <summary>The style for the "Write modern C#" option: <see cref="Modern(string?)"/> when on, else <see cref="Classic"/>.</summary>
    public static DesignerCodeStyle For(bool modern, string? langVersion = null) => modern ? Modern(langVersion) : Classic;

    private static double Version(string? langVersion)
    {
        string text = (langVersion ?? "").Trim();
        if (text.Length == 0 || text.StartsWith("latest", StringComparison.OrdinalIgnoreCase)
            || text.Equals("default", StringComparison.OrdinalIgnoreCase) || text.Equals("preview", StringComparison.OrdinalIgnoreCase))
        {
            return double.MaxValue;
        }

        return text.ToUpperInvariant() switch
        {
            "ISO-1" => 1,
            "ISO-2" => 2,
            _ => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : double.MaxValue,
        };
    }

    /// <summary>
    ///  The type of a member path of <paramref name="owner"/> (<c>Location</c>, <c>Panel1.BackColor</c>): each part a
    ///  public instance property, the most derived declaration first. Null when a part is not one.
    /// </summary>
    public static Type? MemberType(Type owner, string path)
    {
        Type? type = owner;
        foreach (string part in path.Split('.'))
        {
            type = type is null ? null : ExpressionEvaluator.FindProperty(type, part, BindingFlags.Public | BindingFlags.Instance)?.PropertyType;
        }

        return type;
    }

    /// <summary>
    ///  Whether <c>owner.member.AddRange([...])</c> calls the overload that takes an array, as
    ///  <c>AddRange(new T[] { ... })</c> does: the collection has one <c>AddRange</c> of one array parameter, and no
    ///  other one-parameter <c>AddRange</c> that a collection expression could also make (an interface such as
    ///  <c>IEnumerable&lt;T&gt;</c>, a span, or a class with a parameterless constructor).
    /// </summary>
    public static bool AddRangeTakesCollectionExpression(Type collection)
    {
        MethodInfo[] addRanges = [.. collection.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == "AddRange" && m.GetParameters().Length == 1)];
        int arrays = addRanges.Count(m => m.GetParameters()[0].ParameterType.IsArray);
        return arrays == 1 && addRanges.All(m => m.GetParameters()[0].ParameterType is var p && (p.IsArray || !CollectionExpressionCanMake(p)));
    }

    private static bool CollectionExpressionCanMake(Type type)
        => type.IsInterface || type.IsValueType || type.IsGenericType && type.Name.StartsWith("ReadOnlySpan", StringComparison.Ordinal)
            || type.IsClass && !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) is not null;
}
