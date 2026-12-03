// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Vb = Microsoft.CodeAnalysis.VisualBasic;
using VbSyntax = Microsoft.CodeAnalysis.VisualBasic.Syntax;
using VbKind = Microsoft.CodeAnalysis.VisualBasic.SyntaxKind;

namespace WinFormsNT.Designer.Serialization.VisualBasic;

/// <summary>A Visual Basic construct the projection does not translate: its statement stays as written.</summary>
public sealed class UntranslatableException(string message) : Exception(message);

/// <summary>
///  Visual Basic to C#, for the designer's subset: the statements, expressions and types Visual Studio writes in
///  a <c>.Designer.vb</c> and the ones people write by hand beside them. Names are written with the case of their
///  declaration (<see cref="Names"/>): VB ignores case, the designer's C# pipeline does not. Anything else throws
///  <see cref="UntranslatableException"/>, and the statement stays VB text the designer keeps and reports.
/// </summary>
public sealed class VisualBasicToCSharp
{
    /// <summary>The declared spelling of the class's fields and InitializeComponent's locals, by any case.</summary>
    public Dictionary<string, string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The designed class's name, as declared (<c>GetType(form1)</c> names it).</summary>
    public string? ClassName { get; init; }

    public string Statement(VbSyntax.StatementSyntax statement)
    {
        switch (statement)
        {
            case VbSyntax.AssignmentStatementSyntax assignment:
                string op = assignment.Kind() switch
                {
                    VbKind.SimpleAssignmentStatement => "=",
                    VbKind.AddAssignmentStatement => "+=",
                    VbKind.SubtractAssignmentStatement => "-=",
                    VbKind.MultiplyAssignmentStatement => "*=",
                    VbKind.DivideAssignmentStatement => "/=",
                    VbKind.ConcatenateAssignmentStatement => "+=",
                    _ => throw new UntranslatableException($"The assignment {assignment.OperatorToken.Text} is not translated."),
                };

                // C#'s += and -= on a member are an event's hookup to the designer: VB's are arithmetic, kept as written.
                if (op is "+=" or "-=")
                {
                    throw new UntranslatableException($"{assignment.OperatorToken.Text} is kept as written.");
                }

                return $"{Expression(assignment.Left)} {op} {Expression(assignment.Right)};";

            case VbSyntax.ExpressionStatementSyntax { Expression: var expression }:
                if (expression is not VbSyntax.InvocationExpressionSyntax and not VbSyntax.MemberAccessExpressionSyntax)
                {
                    throw new UntranslatableException("Only calls are translated as statements.");
                }

                return $"{Call(expression)};";

            case VbSyntax.CallStatementSyntax call:
                return $"{Call(call.Invocation)};";

            case VbSyntax.AddRemoveHandlerStatementSyntax handler:
                string target = Expression(handler.EventExpression);
                string method = handler.DelegateExpression is VbSyntax.UnaryExpressionSyntax { RawKind: (int)VbKind.AddressOfExpression, Operand: var operand }
                    ? Expression(operand)
                    : throw new UntranslatableException("A handler other than AddressOf is kept as written.");
                return $"{target} {(handler.IsKind(VbKind.AddHandlerStatement) ? "+=" : "-=")} {method};";

            case VbSyntax.LocalDeclarationStatementSyntax local:
                if (local.Modifiers.Any(m => !m.IsKind(VbKind.DimKeyword)) || local.Declarators.Count != 1 || local.Declarators[0].Names.Count != 1)
                {
                    throw new UntranslatableException("Only Dim of one variable is translated.");
                }

                return Declarator(local.Declarators[0], local.Declarators[0].Names[0], field: false) + ";";

            default:
                throw new UntranslatableException($"{statement.Kind()} is kept as written.");
        }
    }

    // A call written without parentheses (Me.SuspendLayout, Me.PerformLayout) is a call all the same.
    private string Call(VbSyntax.ExpressionSyntax expression)
        => expression is VbSyntax.InvocationExpressionSyntax ? Expression(expression) : Expression(expression) + "()";

    /// <summary>
    ///  A field's or a local's declarator as C# declares it: <c>T name</c>, <c>T name = value</c>; <c>As New T(...)</c> as
    ///  <c>T name = new T(...)</c>. A local without a type is <c>var</c>.
    /// </summary>
    public string Declarator(VbSyntax.VariableDeclaratorSyntax declarator, VbSyntax.ModifiedIdentifierSyntax name, bool field)
    {
        if (name.ArrayBounds is not null || name.Nullable.RawKind != 0)
        {
            throw new UntranslatableException("A name with bounds or a ? is kept as written.");
        }

        string identifier = Identifier(name.Identifier);
        string type;
        string? value = null;
        switch (declarator.AsClause)
        {
            case VbSyntax.SimpleAsClauseSyntax simple:
                type = Type(simple.Type) + string.Concat(name.ArrayRankSpecifiers.Select(r => "[" + new string(',', r.Rank - 1) + "]"));
                break;
            case VbSyntax.AsNewClauseSyntax asNew when asNew.NewExpression is VbSyntax.ObjectCreationExpressionSyntax creation:
                type = Type(creation.Type);
                value = Expression(creation);
                break;
            case null when !field:
                type = "var";
                break;
            default:
                throw new UntranslatableException("A declaration without a type is kept as written.");
        }

        if (declarator.Initializer is { Value: var initial })
        {
            value = Expression(initial);
        }

        return value is null ? $"{type} {identifier}" : $"{type} {identifier} = {value}";
    }

    public string Expression(VbSyntax.ExpressionSyntax expression)
    {
        switch (expression)
        {
            case VbSyntax.LiteralExpressionSyntax literal:
                return Literal(literal);
            case VbSyntax.MeExpressionSyntax or VbSyntax.MyClassExpressionSyntax:
                return "this";
            case VbSyntax.MyBaseExpressionSyntax:
                return "base";
            case VbSyntax.ParenthesizedExpressionSyntax p:
                return $"({Expression(p.Expression)})";
            case VbSyntax.IdentifierNameSyntax identifier:
                return Name(identifier.Identifier);
            case VbSyntax.GenericNameSyntax or VbSyntax.QualifiedNameSyntax or VbSyntax.GlobalNameSyntax or VbSyntax.PredefinedTypeSyntax:
                return Type((VbSyntax.TypeSyntax)expression);
            case VbSyntax.MemberAccessExpressionSyntax member:
                if (member.Expression is null || !member.OperatorToken.IsKind(VbKind.DotToken))
                {
                    throw new UntranslatableException("A member of With or a dictionary access is kept as written.");
                }

                // Members keep their spelling: they are another type's (Text, Controls). Global.N is global::N.
                return member.Expression is VbSyntax.GlobalNameSyntax
                    ? $"global::{SimpleName(member.Name, declared: false)}"
                    : $"{Expression(member.Expression)}.{SimpleName(member.Name, declared: member.Expression is VbSyntax.MeExpressionSyntax or VbSyntax.MyClassExpressionSyntax)}";
            case VbSyntax.InvocationExpressionSyntax invocation:
                if (invocation.Expression is null)
                {
                    throw new UntranslatableException("A call without a target is kept as written.");
                }

                if (Constant(invocation) is { } constant)
                {
                    return constant;
                }

                return $"{Expression(invocation.Expression)}({Arguments(invocation.ArgumentList)})";
            case VbSyntax.ObjectCreationExpressionSyntax creation:
                return Creation(creation);
            case VbSyntax.ArrayCreationExpressionSyntax array:
                return ArrayCreation(array);
            case VbSyntax.CollectionInitializerSyntax collection:
                return $"new[] {{{string.Join(", ", collection.Initializers.Select(Expression))}}}";
            case VbSyntax.CastExpressionSyntax cast:
                string castType = Type(cast.Type);
                if (cast.IsKind(VbKind.CTypeExpression) && cast.Expression is VbSyntax.ObjectCreationExpressionSyntax created && Type(created.Type) == castType)
                {
                    // CType(New ColumnHeader(), ColumnHeader), as Visual Studio writes a column's creation: the creation.
                    return Expression(created);
                }

                RefuseRounding(castType, cast.Expression);
                return cast.IsKind(VbKind.TryCastExpression) ? $"({Expression(cast.Expression)} as {castType})" : $"(({castType})({Expression(cast.Expression)}))";
            case VbSyntax.PredefinedCastExpressionSyntax predefined:
                RefuseRounding(Predefined(predefined.Keyword), predefined.Expression);
                return $"(({Predefined(predefined.Keyword)})({Expression(predefined.Expression)}))";
            case VbSyntax.GetTypeExpressionSyntax getType:
                return $"typeof({Type(getType.Type)})";
            case VbSyntax.TypeOfExpressionSyntax typeOf when typeOf.IsKind(VbKind.TypeOfIsExpression):
                return $"({Expression(typeOf.Expression)} is {Type(typeOf.Type)})";
            case VbSyntax.NameOfExpressionSyntax nameOf:
                return $"nameof({Expression(nameOf.Argument)})";
            case VbSyntax.TernaryConditionalExpressionSyntax ternary:
                return $"({Expression(ternary.Condition)} ? {Expression(ternary.WhenTrue)} : {Expression(ternary.WhenFalse)})";
            case VbSyntax.BinaryConditionalExpressionSyntax coalesce:
                return $"({Expression(coalesce.FirstExpression)} ?? {Expression(coalesce.SecondExpression)})";
            case VbSyntax.UnaryExpressionSyntax unary:
                return unary.Kind() switch
                {
                    VbKind.UnaryMinusExpression => "-" + Expression(unary.Operand),
                    VbKind.UnaryPlusExpression => "+" + Expression(unary.Operand),
                    // Not is logical on a Boolean and bitwise on a number or an enum: only a Boolean-shaped operand is
                    // translated, the rest is kept as written (review of PR 61).
                    VbKind.NotExpression when IsBooleanShaped(unary.Operand) => "!" + Expression(unary.Operand),
                    VbKind.AddressOfExpression => Expression(unary.Operand),
                    _ => throw new UntranslatableException($"{unary.Kind()} is kept as written."),
                };
            case VbSyntax.BinaryExpressionSyntax binary:
                if (binary.IsKind(VbKind.ConcatenateExpression) && Constant(binary) is { } concatenated)
                {
                    return concatenated;
                }

                string op = binary.Kind() switch
                {
                    VbKind.OrExpression => "|",
                    VbKind.AndExpression => "&",
                    VbKind.ExclusiveOrExpression => "^",
                    VbKind.OrElseExpression => "||",
                    VbKind.AndAlsoExpression => "&&",
                    VbKind.AddExpression or VbKind.ConcatenateExpression => "+",
                    VbKind.SubtractExpression => "-",
                    VbKind.MultiplyExpression => "*",
                    // VB's / divides as floating point (7 / 2 is 3.5) and C#'s truncates integers: kept as written (review of PR 61).
                    VbKind.IntegerDivideExpression => "/",
                    VbKind.ModuloExpression => "%",
                    VbKind.EqualsExpression or VbKind.IsExpression => "==",
                    VbKind.NotEqualsExpression or VbKind.IsNotExpression => "!=",
                    VbKind.LessThanExpression => "<",
                    VbKind.LessThanOrEqualExpression => "<=",
                    VbKind.GreaterThanExpression => ">",
                    VbKind.GreaterThanOrEqualExpression => ">=",
                    VbKind.LeftShiftExpression => "<<",
                    VbKind.RightShiftExpression => ">>",
                    _ => throw new UntranslatableException($"{binary.Kind()} is kept as written."),
                };
                return $"{Expression(binary.Left)} {op} {Expression(binary.Right)}";
            default:
                throw new UntranslatableException($"{expression.Kind()} is kept as written.");
        }
    }

    // CInt(2.5) and CType(x, Integer) round to even in VB and (int) truncates in C#: a conversion to an integral type of
    // something that can have a fraction is kept as written (review of PR 61).
    private static void RefuseRounding(string type, VbSyntax.ExpressionSyntax operand)
    {
        if (type is "int" or "long" or "short" or "byte" or "sbyte" or "uint" or "ulong" or "ushort"
            && operand.DescendantNodesAndSelf().Any(n => n.IsKind(VbKind.DivideExpression)
                || n is VbSyntax.LiteralExpressionSyntax { Token.Value: double or float or decimal }))
        {
            throw new UntranslatableException("A conversion that VB rounds is kept as written.");
        }
    }

    private static bool IsBooleanShaped(VbSyntax.ExpressionSyntax operand) => operand switch
    {
        VbSyntax.ParenthesizedExpressionSyntax p => IsBooleanShaped(p.Expression),
        VbSyntax.LiteralExpressionSyntax l => l.IsKind(VbKind.TrueLiteralExpression) || l.IsKind(VbKind.FalseLiteralExpression),
        VbSyntax.UnaryExpressionSyntax u => u.IsKind(VbKind.NotExpression) && IsBooleanShaped(u.Operand),
        VbSyntax.BinaryExpressionSyntax b => b.Kind() is VbKind.AndAlsoExpression or VbKind.OrElseExpression or VbKind.EqualsExpression
            or VbKind.NotEqualsExpression or VbKind.LessThanExpression or VbKind.LessThanOrEqualExpression or VbKind.GreaterThanExpression
            or VbKind.GreaterThanOrEqualExpression or VbKind.IsExpression or VbKind.IsNotExpression,
        VbSyntax.TypeOfExpressionSyntax => true,
        _ => false,
    };

    private string Arguments(VbSyntax.ArgumentListSyntax? list)
    {
        if (list is null)
        {
            return "";
        }

        return string.Join(", ", list.Arguments.Select(argument => argument switch
        {
            VbSyntax.SimpleArgumentSyntax { NameColonEquals: null } simple => Expression(simple.Expression),
            VbSyntax.SimpleArgumentSyntax named => $"{named.NameColonEquals!.Name.Identifier.ValueText}: {Expression(named.Expression)}",
            _ => throw new UntranslatableException("An omitted or range argument is kept as written."),
        }));
    }

    private string Creation(VbSyntax.ObjectCreationExpressionSyntax creation)
    {
        StringBuilder text = new($"new {Type(creation.Type)}({Arguments(creation.ArgumentList)})");
        switch (creation.Initializer)
        {
            case null:
                break;
            case VbSyntax.ObjectMemberInitializerSyntax members:
                text.Append(" { ").Append(string.Join(", ", members.Initializers.Select(i => i is VbSyntax.NamedFieldInitializerSyntax named
                    ? $"{named.Name.Identifier.ValueText} = {Expression(named.Expression)}"
                    : throw new UntranslatableException("An inferred member is kept as written.")))).Append(" }");
                break;
            case VbSyntax.ObjectCollectionInitializerSyntax collection:
                text.Append(" { ").Append(string.Join(", ", collection.Initializer.Initializers.Select(Expression))).Append(" }");
                break;
            default:
                throw new UntranslatableException("This initializer is kept as written.");
        }

        return text.ToString();
    }

    private string ArrayCreation(VbSyntax.ArrayCreationExpressionSyntax array)
    {
        string element = Type(array.Type);
        string ranks = string.Concat(array.RankSpecifiers.Select(r => "[" + new string(',', r.Rank - 1) + "]"));
        if (array.ArrayBounds is { Arguments.Count: > 0 } bounds)
        {
            // New T(n) {}: n is the upper bound, C#'s size is n + 1.
            if (array.Initializer.Initializers.Count > 0)
            {
                throw new UntranslatableException("An array with bounds and items is kept as written.");
            }

            string sizes = string.Join(", ", bounds.Arguments.Select(a => a is VbSyntax.SimpleArgumentSyntax s
                ? (s.Expression is VbSyntax.LiteralExpressionSyntax { Token.Value: int n } ? (n + 1).ToString(CultureInfo.InvariantCulture) : $"({Expression(s.Expression)}) + 1")
                : throw new UntranslatableException("A range bound is kept as written.")));
            return $"new {element}[{sizes}]{ranks}";
        }

        int rank = array.ArrayBounds?.Arguments.Count ?? 0;
        string outer = array.ArrayBounds is null ? "" : "[" + new string(',', Math.Max(0, rank - 1)) + "]";
        return $"new {element}{(outer.Length > 0 ? outer : "")}{ranks} {{{string.Join(", ", array.Initializer.Initializers.Select(Expression))}}}";
    }

    /// <summary>A constant string of literals, <c>ChrW(n)</c>, <c>vbCrLf</c> and the like joined by <c>&amp;</c> (how VB writes line breaks), as one C# literal.</summary>
    private static string? Constant(VbSyntax.ExpressionSyntax expression)
        => ConstantText(expression) is not { } text ? null
            // ChrW(42) alone is a Char (a PasswordChar); joined by & it is part of a String.
            : expression is VbSyntax.InvocationExpressionSyntax && text.Length == 1 ? SymbolDisplay.FormatLiteral(text[0], quote: true)
            : SymbolDisplay.FormatLiteral(text, quote: true);

    private static string? ConstantText(VbSyntax.ExpressionSyntax expression)
    {
        switch (expression)
        {
            case VbSyntax.LiteralExpressionSyntax { Token.Value: string s }:
                return s;
            case VbSyntax.LiteralExpressionSyntax { Token.Value: char c }:
                return c.ToString();
            case VbSyntax.ParenthesizedExpressionSyntax p:
                return ConstantText(p.Expression);
            case VbSyntax.BinaryExpressionSyntax binary when binary.IsKind(VbKind.ConcatenateExpression):
                return ConstantText(binary.Left) is { } left && ConstantText(binary.Right) is { } right ? left + right : null;
            case VbSyntax.InvocationExpressionSyntax { Expression: { } target, ArgumentList.Arguments: [VbSyntax.SimpleArgumentSyntax { Expression: VbSyntax.LiteralExpressionSyntax { Token.Value: int code } }] }
                // Chr above 127 goes through the ANSI code page (Chr(128) is '€' on 1252): only ChrW, and Chr of ASCII, are constant.
                when (LastName(target) is "ChrW" && code is >= 0 and <= 0xFFFF) || (LastName(target) is "Chr" && code is >= 0 and < 128):
                return ((char)code).ToString();
            case VbSyntax.IdentifierNameSyntax or VbSyntax.MemberAccessExpressionSyntax when IsConstantsOwner(expression):
                return LastName(expression) switch
                {
                    "vbCrLf" or "vbNewLine" or "CrLf" or "NewLine" => "\r\n",
                    "vbCr" or "Cr" => "\r",
                    "vbLf" or "Lf" => "\n",
                    "vbTab" or "Tab" => "\t",
                    "vbNullChar" or "NullChar" => "\0",
                    "vbBack" or "Back" => "\b",
                    "vbFormFeed" or "FormFeed" => "\f",
                    "vbVerticalTab" or "VerticalTab" => "\v",
                    "Quote" => "\"",
                    _ => null,
                };
            default:
                return null;
        }
    }

    // vbCrLf bare or as Microsoft.VisualBasic.Constants.vbCrLf; CrLf as ControlChars.CrLf.
    private static bool IsConstantsOwner(VbSyntax.ExpressionSyntax expression)
    {
        string text = expression.ToString().Replace(" ", "", StringComparison.Ordinal);
        string last = LastName(expression) ?? "";
        return last.StartsWith("vb", StringComparison.Ordinal)
            ? text == last || text.EndsWith("Constants." + last, StringComparison.OrdinalIgnoreCase)
            : text.EndsWith("ControlChars." + last, StringComparison.OrdinalIgnoreCase);
    }

    private static string? LastName(VbSyntax.ExpressionSyntax expression) => expression switch
    {
        VbSyntax.IdentifierNameSyntax i => i.Identifier.ValueText,
        VbSyntax.MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText,
        VbSyntax.QualifiedNameSyntax q => q.Right.Identifier.ValueText,
        _ => null,
    };

    private static string Literal(VbSyntax.LiteralExpressionSyntax literal)
    {
        object? value = literal.Token.Value;
        return literal.Kind() switch
        {
            VbKind.NothingLiteralExpression => "null",
            VbKind.TrueLiteralExpression => "true",
            VbKind.FalseLiteralExpression => "false",
            VbKind.StringLiteralExpression => SymbolDisplay.FormatLiteral((string)value!, quote: true),
            VbKind.CharacterLiteralExpression => SymbolDisplay.FormatLiteral((char)value!, quote: true),
            VbKind.DateLiteralExpression => $"new System.DateTime({((DateTime)value!).Ticks.ToString(CultureInfo.InvariantCulture)}L)",
            VbKind.NumericLiteralExpression => Number(value!),
            _ => throw new UntranslatableException($"{literal.Kind()} is kept as written."),
        };
    }

    /// <summary>A number as C# writes a literal of its type (a type without a suffix as a cast, as Visual Studio writes C#).</summary>
    public static string Number(object value) => value switch
    {
        int i => i.ToString(CultureInfo.InvariantCulture),
        long l => l.ToString(CultureInfo.InvariantCulture) + "L",
        uint u => u.ToString(CultureInfo.InvariantCulture) + "U",
        ulong ul => ul.ToString(CultureInfo.InvariantCulture) + "UL",
        float f => f.ToString("R", CultureInfo.InvariantCulture) + "F",
        double d => d.ToString("R", CultureInfo.InvariantCulture) + "D",
        decimal m => m.ToString(CultureInfo.InvariantCulture) + "M",
        short s => $"((short)({s.ToString(CultureInfo.InvariantCulture)}))",
        ushort us => $"((ushort)({us.ToString(CultureInfo.InvariantCulture)}))",
        byte b => $"((byte)({b.ToString(CultureInfo.InvariantCulture)}))",
        sbyte sb => $"((sbyte)({sb.ToString(CultureInfo.InvariantCulture)}))",
        _ => throw new UntranslatableException($"A {value.GetType().Name} literal is kept as written."),
    };

    /// <summary>A type as C# names it: keywords for VB's (<c>Integer</c> as <c>int</c>), <c>(Of T)</c> as <c>&lt;T&gt;</c>, <c>Global.</c> as <c>global::</c>.</summary>
    public string Type(VbSyntax.TypeSyntax type) => type switch
    {
        VbSyntax.PredefinedTypeSyntax p => Predefined(p.Keyword),
        VbSyntax.IdentifierNameSyntax i => TypeName(i.Identifier.ValueText),
        VbSyntax.GenericNameSyntax g => $"{g.Identifier.ValueText}<{string.Join(", ", g.TypeArgumentList.Arguments.Select(Type))}>",
        VbSyntax.QualifiedNameSyntax { Left: VbSyntax.GlobalNameSyntax } q => "global::" + SimpleType(q.Right),
        VbSyntax.QualifiedNameSyntax q => $"{Type(q.Left)}.{SimpleType(q.Right)}",
        VbSyntax.ArrayTypeSyntax a => Type(a.ElementType) + string.Concat(a.RankSpecifiers.Select(r => "[" + new string(',', r.Rank - 1) + "]")),
        VbSyntax.NullableTypeSyntax n => Type(n.ElementType) + "?",
        _ => throw new UntranslatableException($"The type {type} is kept as written."),
    };

    // A type named bare: the class itself is spelled as declared; Date is DateTime.
    private string TypeName(string name)
        => ClassName is not null && string.Equals(name, ClassName, StringComparison.OrdinalIgnoreCase) ? ClassName : name;

    private string SimpleType(VbSyntax.SimpleNameSyntax name) => name switch
    {
        VbSyntax.GenericNameSyntax g => $"{g.Identifier.ValueText}<{string.Join(", ", g.TypeArgumentList.Arguments.Select(Type))}>",
        _ => name.Identifier.ValueText,
    };

    private string SimpleName(VbSyntax.SimpleNameSyntax name, bool declared) => name switch
    {
        VbSyntax.GenericNameSyntax g => $"{g.Identifier.ValueText}<{string.Join(", ", g.TypeArgumentList.Arguments.Select(Type))}>",
        _ => declared ? Name(name.Identifier) : Escape(name.Identifier.ValueText),
    };

    /// <summary>A name in an expression: a field's or local's as declared; any other as written.</summary>
    private string Name(SyntaxToken identifier)
    {
        string text = identifier.ValueText;
        if (Names.TryGetValue(text, out string? declared))
        {
            return Escape(declared);
        }

        return text.Equals(ClassName, StringComparison.OrdinalIgnoreCase) ? ClassName! : Escape(text);
    }

    /// <summary>A declared name as C# writes it (<c>@class</c> for a C# keyword).</summary>
    public string Identifier(SyntaxToken identifier)
    {
        string text = identifier.ValueText;
        return Escape(Names.TryGetValue(text, out string? declared) ? declared : text);
    }

    private static string Escape(string name) => SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    private static string Predefined(SyntaxToken keyword) => (VbKind)keyword.RawKind switch
    {
        VbKind.ObjectKeyword => "object",
        VbKind.StringKeyword => "string",
        VbKind.IntegerKeyword => "int",
        VbKind.BooleanKeyword => "bool",
        VbKind.ByteKeyword => "byte",
        VbKind.SByteKeyword => "sbyte",
        VbKind.ShortKeyword => "short",
        VbKind.UShortKeyword => "ushort",
        VbKind.UIntegerKeyword => "uint",
        VbKind.LongKeyword => "long",
        VbKind.ULongKeyword => "ulong",
        VbKind.SingleKeyword => "float",
        VbKind.DoubleKeyword => "double",
        VbKind.DecimalKeyword => "decimal",
        VbKind.CharKeyword => "char",
        VbKind.DateKeyword => "System.DateTime",
        VbKind.CBoolKeyword => "bool",
        VbKind.CByteKeyword => "byte",
        VbKind.CCharKeyword => "char",
        VbKind.CDateKeyword => "System.DateTime",
        VbKind.CDecKeyword => "decimal",
        VbKind.CDblKeyword => "double",
        VbKind.CIntKeyword => "int",
        VbKind.CLngKeyword => "long",
        VbKind.CObjKeyword => "object",
        VbKind.CSByteKeyword => "sbyte",
        VbKind.CShortKeyword => "short",
        VbKind.CSngKeyword => "float",
        VbKind.CStrKeyword => "string",
        VbKind.CUIntKeyword => "uint",
        VbKind.CULngKeyword => "ulong",
        VbKind.CUShortKeyword => "ushort",
        _ => throw new UntranslatableException($"{keyword.Text} is kept as written."),
    };
}
