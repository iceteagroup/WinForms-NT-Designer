// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Globalization;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WinFormsNT.Designer.Serialization;

/// <summary>An expression the designer cannot evaluate (unsupported syntax, unknown type or member).</summary>
public sealed class EvaluationException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>What expressions in InitializeComponent can refer to.</summary>
public interface IEvaluationScope
{
    TypeResolver Types { get; }

    /// <summary>The root component (<c>this</c>).</summary>
    object Root { get; }

    /// <summary>A field of the designed class (a component, or <c>components</c>), or a local variable.</summary>
    bool TryGetVariable(string name, out object? value);

    /// <summary>
    ///  Whether a bare name or call that is the root's member is the root's (a constructor writes
    ///  <c>Text = "..."</c> and <c>Controls.Add(x)</c> without <c>this.</c>); InitializeComponent always writes it.
    /// </summary>
    bool BareMembersOfRoot => false;

    /// <summary>
    ///  A value of the project's resource file, for <c>App.Properties.Resources.name</c>; false when the scope
    ///  has no project resources or no value of that name.
    /// </summary>
    bool TryGetProjectResource(string name, out object? value)
    {
        value = null;
        return false;
    }

    /// <summary>
    ///  A value of one of the project's resource files by its class's full name, for <c>App.Resource1.name</c>
    ///; false when the scope has no resource file of that class or the file no value of that name.
    /// </summary>
    bool TryGetClassResource(string className, string name, out object? value)
    {
        value = null;
        return false;
    }
}

/// <summary>
///  Evaluates the expressions that designer code is made of, by reflection, without a compilation: literals, member
///  chains (<c>this.x.Y</c>, <c>System.Drawing.Color.Red</c>), object and array creation, casts, enum flags, static
///  and instance method calls, <c>typeof</c>. Written for this project.
/// </summary>
public sealed class ExpressionEvaluator(IEvaluationScope scope)
{
    public object? Evaluate(ExpressionSyntax expression) => expression switch
    {
        LiteralExpressionSyntax literal => literal.Token.Value,
        ParenthesizedExpressionSyntax p => Evaluate(p.Expression),
        CastExpressionSyntax cast => Convert(Evaluate(cast.Expression), ResolveType(cast.Type)),
        PrefixUnaryExpressionSyntax unary => EvaluateUnary(unary),
        BinaryExpressionSyntax binary => EvaluateBinary(binary),
        ThisExpressionSyntax => scope.Root,
        TypeOfExpressionSyntax typeOf => ResolveType(typeOf.Type),
        IdentifierNameSyntax or MemberAccessExpressionSyntax or QualifiedNameSyntax => EvaluateName(expression),
        ObjectCreationExpressionSyntax creation => Create(ResolveType(creation.Type), creation.ArgumentList, creation.Initializer),
        ArrayCreationExpressionSyntax array => CreateArray(ResolveType(array.Type.ElementType), array.Type.RankSpecifiers, array.Initializer),
        ImplicitArrayCreationExpressionSyntax implicitArray => CreateImplicitArray(implicitArray.Initializer),
        InvocationExpressionSyntax invocation => Invoke(invocation),
        DefaultExpressionSyntax d => ResolveType(d.Type) is { IsValueType: true } t ? Activator.CreateInstance(t) : null,
        ImplicitObjectCreationExpressionSyntax or CollectionExpressionSyntax => throw new EvaluationException($"{expression} takes its type from where it is written: it has none here."),
        _ => throw new EvaluationException($"Unsupported expression: {expression.Kind()}."),
    };

    /// <summary>
    ///  Evaluates <paramref name="expression"/> as a value of <paramref name="target"/>: a target-typed
    ///  <c>new(...)</c> creates that type, a collection expression (<c>[a, b]</c>) makes an array of it (or fills a
    ///  collection with a parameterless constructor and an <c>Add</c>); any other expression is evaluated as it is.
    /// </summary>
    public object? Evaluate(ExpressionSyntax expression, Type target) => expression switch
    {
        ParenthesizedExpressionSyntax p => Evaluate(p.Expression, target),
        ImplicitObjectCreationExpressionSyntax creation => Create(Nullable.GetUnderlyingType(target) ?? target, creation.ArgumentList, creation.Initializer),
        CollectionExpressionSyntax collection => CreateCollection(collection, target),
        _ => Evaluate(expression),
    };

    /// <summary>Whether an expression takes its type from where it is written (<c>new(...)</c>, <c>[a, b]</c>).</summary>
    public static bool IsTargetTyped(ExpressionSyntax expression)
        => expression is ImplicitObjectCreationExpressionSyntax or CollectionExpressionSyntax
            || expression is ParenthesizedExpressionSyntax p && IsTargetTyped(p.Expression);

    /// <summary>
    ///  An argument or an initializer's value: a target-typed one is evaluated once its parameter's or member's type is
    ///  known (<see cref="TryConvert"/>, which <see cref="InvokeBest"/> and <see cref="SetMember"/> call).
    /// </summary>
    private object? EvaluateArgument(ExpressionSyntax expression) => IsTargetTyped(expression) ? new TargetTyped(this, expression) : Evaluate(expression);

    /// <summary>A target-typed argument, evaluated for the parameter an overload gives it.</summary>
    private sealed class TargetTyped(ExpressionEvaluator evaluator, ExpressionSyntax expression)
    {
        public bool TryEvaluate(Type target, out object? value)
        {
            value = null;
            if (target == typeof(object) || target.IsAbstract && !target.IsArray || target.IsInterface && !IsCollectionInterface(target)
                || expression is ImplicitObjectCreationExpressionSyntax && (target.IsArray || target.IsInterface))
            {
                // new() of object, of an abstract class or an interface does not compile; [...] needs a collection type.
                return false;
            }

            try
            {
                value = evaluator.Evaluate(expression, target);
                return true;
            }
            catch (EvaluationException)
            {
                return false;
            }
        }
    }

    private static bool IsCollectionInterface(Type type)
        => type.IsGenericType && type.GetGenericTypeDefinition() is var definition
            && (definition == typeof(IEnumerable<>) || definition == typeof(IReadOnlyCollection<>) || definition == typeof(IReadOnlyList<>)
                || definition == typeof(ICollection<>) || definition == typeof(IList<>));

    /// <summary>
    ///  A collection expression as <paramref name="target"/>: an array of its element type (also for the generic
    ///  collection interfaces), or a new collection filled by its <c>Add</c>. Spreads (<c>..x</c>) are not designer code.
    /// </summary>
    private object CreateCollection(CollectionExpressionSyntax collection, Type target)
    {
        List<ExpressionSyntax> elements = [];
        foreach (CollectionElementSyntax element in collection.Elements)
        {
            elements.Add(element is ExpressionElementSyntax { Expression: var e } ? e : throw new EvaluationException($"Unsupported collection element: {element}."));
        }

        Type? elementType = target.IsArray ? target.GetElementType()
            : target.IsInterface && IsCollectionInterface(target) ? target.GetGenericArguments()[0]
            : null;
        if (elementType is not null)
        {
            Array array = Array.CreateInstance(elementType, elements.Count);
            for (int i = 0; i < elements.Count; i++)
            {
                array.SetValue(Convert(Evaluate(elements[i], elementType), elementType), i);
            }

            return array;
        }

        if (target.GetConstructor(Type.EmptyTypes) is null || !typeof(System.Collections.IEnumerable).IsAssignableFrom(target))
        {
            throw new EvaluationException($"A collection expression cannot make a {target.Name}.");
        }

        object instance = Activator.CreateInstance(target)!;
        MethodInfo[] adds = [.. target.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == "Add" && m.GetParameters().Length == 1)];
        foreach (ExpressionSyntax element in elements)
        {
            InvokeBest(adds, [EvaluateArgument(element)], $"{target.Name}.Add", (m, a) => ((MethodInfo)m).Invoke(instance, a));
        }

        return instance;
    }

    /// <summary>Resolves a type syntax (predefined, dotted, nested, array).</summary>
    public Type ResolveType(TypeSyntax type) => type switch
    {
        ArrayTypeSyntax array => ResolveType(array.ElementType).MakeArrayType(),
        NullableTypeSyntax nullable => typeof(Nullable<>).MakeGenericType(ResolveType(nullable.ElementType)),
        _ => scope.Types.Resolve(type.ToString()) ?? throw new EvaluationException($"Unknown type {type}."),
    };

    private object? EvaluateUnary(PrefixUnaryExpressionSyntax unary)
    {
        object? operand = Evaluate(unary.Operand);
        return (unary.Kind(), operand) switch
        {
            (SyntaxKind.UnaryMinusExpression, int i) => -i,
            (SyntaxKind.UnaryMinusExpression, long l) => -l,
            (SyntaxKind.UnaryMinusExpression, float f) => -f,
            (SyntaxKind.UnaryMinusExpression, double d) => -d,
            (SyntaxKind.UnaryMinusExpression, decimal m) => -m,
            (SyntaxKind.UnaryPlusExpression, _) => operand,
            (SyntaxKind.LogicalNotExpression, bool b) => !b,
            (SyntaxKind.BitwiseNotExpression, int i) => ~i,
            _ => throw new EvaluationException($"Unsupported operator {unary.OperatorToken.Text} on {operand?.GetType().Name ?? "null"}."),
        };
    }

    private object? EvaluateBinary(BinaryExpressionSyntax binary)
    {
        object? left = Evaluate(binary.Left);
        object? right = Evaluate(binary.Right);
        if (left is Enum && right is Enum && left.GetType() == right.GetType())
        {
            long l = System.Convert.ToInt64(left, CultureInfo.InvariantCulture);
            long r = System.Convert.ToInt64(right, CultureInfo.InvariantCulture);
            long result = binary.Kind() switch
            {
                SyntaxKind.BitwiseOrExpression => l | r,
                SyntaxKind.BitwiseAndExpression => l & r,
                SyntaxKind.ExclusiveOrExpression => l ^ r,
                _ => throw new EvaluationException($"Unsupported operator {binary.OperatorToken.Text} on enums."),
            };
            return Enum.ToObject(left.GetType(), result);
        }

        return (binary.Kind(), left, right) switch
        {
            (SyntaxKind.BitwiseOrExpression, int a, int b) => a | b,
            (SyntaxKind.AddExpression, string a, _) => a + right,
            (SyntaxKind.AddExpression, int a, int b) => a + b,
            (SyntaxKind.AddExpression, float a, float b) => a + b,
            (SyntaxKind.AddExpression, double a, double b) => a + b,
            (SyntaxKind.SubtractExpression, int a, int b) => a - b,
            (SyntaxKind.MultiplyExpression, int a, int b) => a * b,
            _ => throw new EvaluationException($"Unsupported operator {binary.OperatorToken.Text}."),
        };
    }

    /// <summary>
    ///  A name chain: variables (<c>button1</c>, <c>resources</c>), <c>this.member</c>, or a type followed by static
    ///  members (<c>System.Drawing.Color.Red</c>); then instance members.
    /// </summary>
    private object? EvaluateName(ExpressionSyntax expression)
    {
        if (expression is MemberAccessExpressionSyntax access && !IsNameChain(access.Expression))
        {
            return GetMember(Evaluate(access.Expression), access.Name.Identifier.Text);
        }

        List<string> parts = SplitName(expression);
        object? current;
        int index;
        if (parts[0] == "this")
        {
            if (parts.Count > 1 && scope.TryGetVariable(parts[1], out object? field))
            {
                (current, index) = (field, 2);
            }
            else
            {
                (current, index) = (scope.Root, 1);
            }
        }
        else if (scope.TryGetVariable(parts[0], out object? variable))
        {
            (current, index) = (variable, 1);
        }
        else if (scope.BareMembersOfRoot && HasMember(scope.Root, parts[0]) && !NamesItsType(parts))
        {
            // A constructor's bare member: the class's own, which hides a type of that name.
            (current, index) = (scope.Root, 0);
        }
        else if (parts.Count >= 2 && scope.TryGetClassResource(string.Join('.', parts.Take(parts.Count - 1)), parts[^1], out object? ofClass))
        {
            // App.Resource1.logo: one of the project's resource files, by its class.
            return ofClass;
        }
        else if (parts.Count >= 3 && parts[^2] == "Resources" && (parts[^3] == "Properties" || IsMyResources(parts)) && scope.TryGetProjectResource(parts[^1], out object? resource))
        {
            // App.Properties.Resources.logo: the project's resource file; a VB project's
            // App.My.Resources.Resources.logo or My.Resources.logo.
            return resource;
        }
        else
        {
            // The longest prefix that is a type, then its static members.
            Type? type = null;
            for (index = parts.Count; index > 0; index--)
            {
                type = scope.Types.Resolve(string.Join('.', parts.Take(index)));
                if (type is not null)
                {
                    break;
                }
            }

            if (type is null)
            {
                throw new EvaluationException($"Unknown name {string.Join('.', parts)}.");
            }

            if (index == parts.Count)
            {
                return type;
            }

            current = GetStatic(type, parts[index]);
            index++;
        }

        for (; index < parts.Count; index++)
        {
            current = GetMember(current, parts[index]);
        }

        return current;
    }

    private static bool IsNameChain(ExpressionSyntax expression) => expression switch
    {
        IdentifierNameSyntax or ThisExpressionSyntax or QualifiedNameSyntax or AliasQualifiedNameSyntax => true,
        MemberAccessExpressionSyntax m => IsNameChain(m.Expression),
        _ => false,
    };

    internal static List<string> SplitName(ExpressionSyntax expression)
    {
        List<string> parts = [];
        void Walk(ExpressionSyntax e)
        {
            switch (e)
            {
                case MemberAccessExpressionSyntax m:
                    Walk(m.Expression);
                    parts.Add(m.Name.Identifier.Text);
                    break;
                case QualifiedNameSyntax q:
                    Walk(q.Left);
                    parts.Add(q.Right.Identifier.Text);
                    break;
                case AliasQualifiedNameSyntax a:
                    parts.Add(a.Name.Identifier.Text);
                    break;
                case IdentifierNameSyntax i:
                    parts.Add(i.Identifier.Text);
                    break;
                case ThisExpressionSyntax:
                    parts.Add("this");
                    break;
                case ParenthesizedExpressionSyntax p:
                    Walk(p.Expression);
                    break;
                default:
                    throw new EvaluationException($"Unsupported name: {e.Kind()}.");
            }
        }

        Walk(expression);
        return parts;
    }

    private static object? GetStatic(Type type, string name)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        if (type.IsEnum)
        {
            return Enum.Parse(type, name);
        }

        if (FindProperty(type, name, flags) is { } property)
        {
            return property.GetValue(null);
        }

        if (type.GetField(name, flags) is { } field)
        {
            return field.GetValue(null);
        }

        if (type.GetNestedType(name, BindingFlags.Public) is { } nested)
        {
            return nested;
        }

        throw new EvaluationException($"{type.FullName} has no static member {name}.");
    }

    /// <summary>
    ///  A non-indexed property by name, the most derived declaration first: a property redeclared with <c>new</c>
    ///  (TableLayoutPanel.Controls, CheckedListBox.Items) is otherwise ambiguous for reflection.
    /// </summary>
    internal static PropertyInfo? FindProperty(Type type, string name, BindingFlags flags)
    {
        BindingFlags declared = (flags & ~BindingFlags.FlattenHierarchy) | BindingFlags.DeclaredOnly;
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            if (current.GetProperties(declared).FirstOrDefault(p => p.Name == name && p.GetIndexParameters().Length == 0) is { } property)
            {
                return property;
            }
        }

        return null;
    }

    private static object? GetMember(object? target, string name)
    {
        if (target is null)
        {
            throw new EvaluationException($"Member {name} of null.");
        }

        if (target is Type type)
        {
            return GetStatic(type, name);
        }

        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        Type targetType = target.GetType();
        if (FindProperty(targetType, name, flags) is { } property)
        {
            return property.GetValue(target);
        }

        if (targetType.GetField(name, flags) is { } field)
        {
            return field.GetValue(target);
        }

        throw new EvaluationException($"{targetType.Name} has no member {name}.");
    }

    private object Create(Type type, ArgumentListSyntax? arguments, InitializerExpressionSyntax? initializer)
    {
        object?[] args = arguments?.Arguments.Select(a => EvaluateArgument(a.Expression)).ToArray() ?? [];
        object instance = args.Length == 0 && type.IsValueType
            ? Activator.CreateInstance(type)!
            : InvokeBest(type.GetConstructors(), args, $"constructor of {type.Name}", (m, a) => ((ConstructorInfo)m).Invoke(a))!;
        if (initializer is not null)
        {
            foreach (ExpressionSyntax e in initializer.Expressions)
            {
                if (e is AssignmentExpressionSyntax { Left: IdentifierNameSyntax member } assignment)
                {
                    SetMember(instance, member.Identifier.Text, EvaluateArgument(assignment.Right));
                }
                else
                {
                    throw new EvaluationException("Unsupported object initializer.");
                }
            }
        }

        return instance;
    }

    private Array CreateArray(Type elementType, SyntaxList<ArrayRankSpecifierSyntax> ranks, InitializerExpressionSyntax? initializer)
    {
        if (initializer is not null)
        {
            Array array = Array.CreateInstance(elementType, initializer.Expressions.Count);
            for (int i = 0; i < initializer.Expressions.Count; i++)
            {
                array.SetValue(Convert(Evaluate(initializer.Expressions[i], elementType), elementType), i);
            }

            return array;
        }

        ExpressionSyntax size = ranks[0].Sizes[0];
        return Array.CreateInstance(elementType, System.Convert.ToInt32(Evaluate(size), CultureInfo.InvariantCulture));
    }

    private Array CreateImplicitArray(InitializerExpressionSyntax initializer)
    {
        object?[] values = initializer.Expressions.Select(Evaluate).ToArray();
        Type elementType = values.FirstOrDefault(v => v is not null)?.GetType() ?? typeof(object);
        Array array = Array.CreateInstance(elementType, values.Length);
        for (int i = 0; i < values.Length; i++)
        {
            array.SetValue(values[i], i);
        }

        return array;
    }

    /// <summary>
    ///  Whether a bare name that is both the root's member and a type is the type (C#'s "Color Color" rule):
    ///  <c>AutoScaleMode = AutoScaleMode.Font;</c> names the enum on the right, as the member's type has that name and
    ///  the next part is one of its static members.
    /// </summary>
    /// <summary>A VB project's resources: <c>My.Resources.Resources.name</c> (as Visual Studio writes it) or <c>My.Resources.name</c>.</summary>
    private static bool IsMyResources(List<string> parts)
        => (parts.Count >= 4 && parts[^3] == "Resources" && string.Equals(parts[^4], "My", StringComparison.OrdinalIgnoreCase))
            || string.Equals(parts[^3], "My", StringComparison.OrdinalIgnoreCase);

    private bool NamesItsType(List<string> parts)
    {
        if (parts.Count < 2 || scope.Types.Resolve(parts[0]) is not { } type)
        {
            return false;
        }

        Type? memberType = scope.Root.GetType().GetMember(parts[0], BindingFlags.Public | BindingFlags.Instance).FirstOrDefault() switch
        {
            PropertyInfo property => property.PropertyType,
            FieldInfo field => field.FieldType,
            _ => null,
        };
        return memberType == type && type.GetMember(parts[1], BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy).Length > 0;
    }

    /// <summary>Whether an object has a public instance property, field or method of that name.</summary>
    private static bool HasMember(object target, string name)
        => target.GetType().GetMember(name, BindingFlags.Public | BindingFlags.Instance).Length > 0;

    private object? Invoke(InvocationExpressionSyntax invocation)
    {
        object?[] args = invocation.ArgumentList.Arguments.Select(a => EvaluateArgument(a.Expression)).ToArray();
        object? target;
        string name;
        if (invocation.Expression is MemberAccessExpressionSyntax access)
        {
            target = Evaluate(access.Expression);
            name = access.Name.Identifier.Text;
        }
        else if (invocation.Expression is IdentifierNameSyntax bare && scope.BareMembersOfRoot)
        {
            // A constructor's call of the class's own method: SuspendLayout().
            (target, name) = (scope.Root, bare.Identifier.Text);
        }
        else
        {
            throw new EvaluationException("Only member method calls are supported.");
        }
        if (target is Type type)
        {
            MethodInfo[] statics = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy).Where(m => m.Name == name).ToArray();
            return InvokeBest(statics, args, $"{type.Name}.{name}", (m, a) => ((MethodInfo)m).Invoke(null, a));
        }

        if (target is null)
        {
            throw new EvaluationException($"Call of {name} on null.");
        }

        MethodInfo[] methods = target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == name).ToArray();
        if (methods.Length == 0)
        {
            // Explicit interface implementations (ISupportInitialize.BeginInit on some controls).
            methods = target.GetType().GetInterfaces().SelectMany(i => i.GetMethods()).Where(m => m.Name == name).ToArray();
        }

        return InvokeBest(methods, args, $"{target.GetType().Name}.{name}", (m, a) => ((MethodInfo)m).Invoke(target, a));
    }

    /// <summary>Calls the overload whose parameters accept the arguments, preferring exact type matches.</summary>
    private static object? InvokeBest(IEnumerable<MethodBase> candidates, object?[] args, string what, Func<MethodBase, object?[], object?> call)
    {
        MethodBase? best = null;
        object?[]? bestArgs = null;
        int bestScore = -1;
        foreach (MethodBase candidate in candidates)
        {
            ParameterInfo[] parameters = candidate.GetParameters();
            object?[] converted = new object?[parameters.Length];
            int score = 0;
            bool ok;
            if (parameters.Length == args.Length)
            {
                ok = true;
                for (int i = 0; i < args.Length && ok; i++)
                {
                    ok = TryConvert(args[i], parameters[i].ParameterType, out converted[i], out bool exact);
                    score += exact ? 2 : 1;
                }
            }
            else if (parameters.Length > 0 && parameters[^1].IsDefined(typeof(ParamArrayAttribute)) && args.Length >= parameters.Length - 1)
            {
                ok = true;
                for (int i = 0; i < parameters.Length - 1 && ok; i++)
                {
                    ok = TryConvert(args[i], parameters[i].ParameterType, out converted[i], out _);
                }

                Type element = parameters[^1].ParameterType.GetElementType()!;
                Array rest = Array.CreateInstance(element, args.Length - parameters.Length + 1);
                for (int i = 0; i < rest.Length && ok; i++)
                {
                    ok = TryConvert(args[parameters.Length - 1 + i], element, out object? item, out _);
                    rest.SetValue(item, i);
                }

                converted[^1] = rest;
            }
            else if (parameters.Length > args.Length && parameters.Skip(args.Length).All(p => p.IsOptional))
            {
                // Optional parameters left out (Icon("revenue", color) for Icon(string, Color, int size = 18)): their
                // defaults; scored below an overload that takes exactly the arguments.
                ok = true;
                for (int i = 0; i < args.Length && ok; i++)
                {
                    ok = TryConvert(args[i], parameters[i].ParameterType, out converted[i], out bool exact);
                    score += exact ? 2 : 1;
                }

                for (int i = args.Length; i < parameters.Length; i++)
                {
                    converted[i] = parameters[i].HasDefaultValue && parameters[i].DefaultValue is not DBNull
                        ? parameters[i].DefaultValue
                        : parameters[i].ParameterType.IsValueType ? Activator.CreateInstance(parameters[i].ParameterType) : null;
                }

                score -= 1;
            }
            else
            {
                continue;
            }

            if (ok && score > bestScore)
            {
                (best, bestArgs, bestScore) = (candidate, converted, score);
            }
        }

        if (best is null)
        {
            throw new EvaluationException($"No {what} accepts ({string.Join(", ", args.Select(a => a?.GetType().Name ?? "null"))}).");
        }

        try
        {
            return call(best, bestArgs!);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw new EvaluationException($"{what} failed: {ex.InnerException.Message}", ex.InnerException);
        }
    }

    internal static bool TryConvert(object? value, Type target, out object? converted, out bool exact)
    {
        exact = false;
        converted = value;
        if (value is TargetTyped targetTyped)
        {
            // new(...) or [...]: made for this parameter, which then takes it as it is.
            if (!targetTyped.TryEvaluate(target, out converted))
            {
                return false;
            }

            value = converted;
        }

        if (value is null)
        {
            return !target.IsValueType || Nullable.GetUnderlyingType(target) is not null;
        }

        if (target.IsInstanceOfType(value))
        {
            exact = target == value.GetType();
            return true;
        }

        Type actual = Nullable.GetUnderlyingType(target) ?? target;
        if (actual.IsEnum && value is int or long)
        {
            converted = Enum.ToObject(actual, value);
            return true;
        }

        if (IsNumeric(value.GetType()) && IsNumeric(actual))
        {
            try
            {
                converted = System.Convert.ChangeType(value, actual, CultureInfo.InvariantCulture);
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        return false;
    }

    private static bool IsNumeric(Type type) => type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort)
        || type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong) || type == typeof(float)
        || type == typeof(double) || type == typeof(decimal) || type == typeof(char);

    private static object? Convert(object? value, Type type)
    {
        if (type.IsEnum && value is not null && !type.IsInstanceOfType(value))
        {
            return Enum.ToObject(type, value);
        }

        return TryConvert(value, type, out object? converted, out _) ? converted : value;
    }

    private static void SetMember(object target, string name, object? value)
    {
        if (FindProperty(target.GetType(), name, BindingFlags.Public | BindingFlags.Instance) is { CanWrite: true } property && TryConvert(value, property.PropertyType, out object? converted, out _))
        {
            property.SetValue(target, converted);
            return;
        }

        throw new EvaluationException($"Cannot set {target.GetType().Name}.{name}.");
    }
}
