// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using VbFacts = Microsoft.CodeAnalysis.VisualBasic.SyntaxFacts;
using VbKind = Microsoft.CodeAnalysis.VisualBasic.SyntaxKind;

namespace WinFormsNT.Designer.Serialization.VisualBasic;

/// <summary>
///  C# to Visual Basic, for what the designer writes: the statements, fields and values of
///  <see cref="DesignerCodeEditor"/> and <see cref="CodeValueWriter"/>, written as Visual Studio writes a
///  <c>.Designer.vb</c> (<c>Me.Button1.Location = New System.Drawing.Point(12, 12)</c>,
///  <c>CType(CType(192, Byte), Integer)</c>, <c>12.0!</c>, line breaks as <c>ChrW(13)</c>). What it cannot write throws
///  <see cref="NotSupportedException"/>: the change is refused rather than written wrong.
/// </summary>
public static class CSharpToVisualBasic
{
    /// <summary>A statement of InitializeComponent, on one line (the indentation is the caller's).</summary>
    public static string Statement(StatementSyntax statement)
    {
        switch (statement)
        {
            case ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax assignment }:
                return assignment.Kind() switch
                {
                    SyntaxKind.SimpleAssignmentExpression => $"{Expression(assignment.Left)} = {Expression(assignment.Right)}",
                    SyntaxKind.AddAssignmentExpression when IsHandler(assignment.Right) => $"AddHandler {Expression(assignment.Left)}, AddressOf {Handler(assignment.Right)}",
                    SyntaxKind.SubtractAssignmentExpression when IsHandler(assignment.Right) => $"RemoveHandler {Expression(assignment.Left)}, AddressOf {Handler(assignment.Right)}",
                    SyntaxKind.AddAssignmentExpression => $"{Expression(assignment.Left)} += {Expression(assignment.Right)}",
                    SyntaxKind.SubtractAssignmentExpression => $"{Expression(assignment.Left)} -= {Expression(assignment.Right)}",
                    _ => throw Unsupported(assignment),
                };
            case ExpressionStatementSyntax { Expression: InvocationExpressionSyntax invocation }:
                return Expression(invocation);
            case LocalDeclarationStatementSyntax local when local.Declaration.Variables.Count == 1 && local.Modifiers.Count == 0:
                VariableDeclaratorSyntax variable = local.Declaration.Variables[0];
                string name = Identifier(variable.Identifier.ValueText);
                if (variable.Initializer is not { Value: var value })
                {
                    return local.Declaration.Type.IsVar ? throw Unsupported(local) : $"Dim {name} As {Type(local.Declaration.Type)}";
                }

                return local.Declaration.Type.IsVar ? $"Dim {name} = {Expression(value)}" : $"Dim {name} As {Type(local.Declaration.Type)} = {Expression(value)}";
            default:
                throw Unsupported(statement);
        }
    }

    /// <summary>
    ///  A field declaration as a designer file's: <c>Friend WithEvents Button1 As System.Windows.Forms.Button</c> (one
    ///  declaration per variable, joined by line breaks when the C# declares several).
    /// </summary>
    /// <param name="field">The C# field.</param>
    /// <param name="withEvents">Whether the field is declared WithEvents (a component's field, so its events take Handles).</param>
    /// <param name="newField">A field the designer adds: C#'s private is VB's Friend, Visual Studio's default for a designer field.</param>
    public static IReadOnlyList<string> Field(FieldDeclarationSyntax field, Func<string, bool> withEvents, bool newField)
    {
        string access = FieldAccess.Of(field.Modifiers);
        string vbAccess = access switch
        {
            "private" => newField ? "Friend" : "Private",
            "protected" => "Protected",
            "internal" => "Friend",
            "protected internal" => "Protected Friend",
            "public" => "Public",
            "private protected" => "Private Protected",
            _ => "Private",
        };
        if (field.AttributeLists.Count > 0 || field.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword) || m.IsKind(SyntaxKind.VolatileKeyword)))
        {
            throw Unsupported(field);
        }

        string extra = (field.Modifiers.Any(SyntaxKind.StaticKeyword) ? " Shared" : "") + (field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword) ? " ReadOnly" : "");
        List<string> lines = [];
        foreach (VariableDeclaratorSyntax variable in field.Declaration.Variables)
        {
            string name = variable.Identifier.ValueText;
            string events = withEvents(name) && !field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword) ? " WithEvents" : "";
            string value = variable.Initializer is { Value: var initial } ? $" = {Expression(initial)}" : "";
            lines.Add($"{vbAccess}{extra}{events} {Identifier(name)} As {Type(field.Declaration.Type)}{value}");
        }

        return lines;
    }

    /// <summary>A comment line: <c>// text</c> as <c>'text</c> (Visual Studio's section headers have no space).</summary>
    public static string Comment(string csharpComment)
    {
        string text = csharpComment.StartsWith("//", StringComparison.Ordinal) ? csharpComment[2..] : csharpComment.TrimStart('/', '*').TrimEnd('*', '/');
        return "'" + (text.StartsWith(' ') ? text[1..] : text);
    }

    private static bool IsHandler(ExpressionSyntax value) => value is MemberAccessExpressionSyntax or IdentifierNameSyntax
        || value is ObjectCreationExpressionSyntax { ArgumentList.Arguments: [{ Expression: MemberAccessExpressionSyntax or IdentifierNameSyntax }] };

    private static string Handler(ExpressionSyntax value) => value is ObjectCreationExpressionSyntax creation
        ? Expression(creation.ArgumentList!.Arguments[0].Expression)
        : Expression(value);

    public static string Expression(ExpressionSyntax expression)
    {
        switch (expression)
        {
            case ThisExpressionSyntax:
                return "Me";
            case BaseExpressionSyntax:
                return "MyBase";
            case LiteralExpressionSyntax literal:
                return Literal(literal);
            case ParenthesizedExpressionSyntax p:
                // VB's casts (CType) and names are primary expressions: Visual Studio writes no parentheses around them,
                // and a statement cannot start with one ("(CType(Me.x, T)).BeginInit()" is a syntax error).
                return Unparenthesized(p) is var inner && Inner(p) is CastExpressionSyntax or IdentifierNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax
                    or ThisExpressionSyntax or BaseExpressionSyntax or TypeOfExpressionSyntax or ElementAccessExpressionSyntax
                    ? inner
                    : $"({inner})";
            case IdentifierNameSyntax identifier:
                return Identifier(identifier.Identifier.ValueText);
            case GenericNameSyntax or QualifiedNameSyntax or AliasQualifiedNameSyntax or PredefinedTypeSyntax or ArrayTypeSyntax:
                return Type((TypeSyntax)expression);
            case MemberAccessExpressionSyntax member when member.IsKind(SyntaxKind.SimpleMemberAccessExpression):
                return $"{Expression(member.Expression)}.{Member(member.Name)}";
            case InvocationExpressionSyntax invocation:
                return $"{Expression(invocation.Expression)}({Arguments(invocation.ArgumentList.Arguments)})";
            case ElementAccessExpressionSyntax element:
                return $"{Expression(element.Expression)}({Arguments(element.ArgumentList.Arguments)})";
            case ObjectCreationExpressionSyntax creation:
                return Creation(Type(creation.Type), creation.ArgumentList, creation.Initializer);
            case ImplicitObjectCreationExpressionSyntax:
                throw Unsupported(expression);
            case ArrayCreationExpressionSyntax array:
                return ArrayCreation(array);
            case ImplicitArrayCreationExpressionSyntax implicitArray:
                return $"{{{string.Join(", ", implicitArray.Initializer.Expressions.Select(Expression))}}}";
            case CastExpressionSyntax cast:
                return $"CType({Unparenthesized(cast.Expression)}, {Type(cast.Type)})";
            case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AsExpression } asCast:
                return $"TryCast({Expression(asCast.Left)}, {Type((TypeSyntax)asCast.Right)})";
            case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.IsExpression } isType:
                return $"TypeOf {Expression(isType.Left)} Is {Type((TypeSyntax)isType.Right)}";
            case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression } coalesce:
                return $"If({Expression(coalesce.Left)}, {Expression(coalesce.Right)})";
            case BinaryExpressionSyntax binary:
                string op = binary.Kind() switch
                {
                    SyntaxKind.BitwiseOrExpression => "Or",
                    SyntaxKind.BitwiseAndExpression => "And",
                    SyntaxKind.ExclusiveOrExpression => "Xor",
                    SyntaxKind.LogicalOrExpression => "OrElse",
                    SyntaxKind.LogicalAndExpression => "AndAlso",
                    SyntaxKind.AddExpression => "+",
                    SyntaxKind.SubtractExpression => "-",
                    SyntaxKind.MultiplyExpression => "*",
                    SyntaxKind.DivideExpression => "/",
                    SyntaxKind.ModuloExpression => "Mod",
                    SyntaxKind.EqualsExpression => binary.Right.IsKind(SyntaxKind.NullLiteralExpression) ? "Is" : "=",
                    SyntaxKind.NotEqualsExpression => binary.Right.IsKind(SyntaxKind.NullLiteralExpression) ? "IsNot" : "<>",
                    SyntaxKind.LessThanExpression => "<",
                    SyntaxKind.LessThanOrEqualExpression => "<=",
                    SyntaxKind.GreaterThanExpression => ">",
                    SyntaxKind.GreaterThanOrEqualExpression => ">=",
                    SyntaxKind.LeftShiftExpression => "<<",
                    SyntaxKind.RightShiftExpression => ">>",
                    _ => throw Unsupported(binary),
                };
                return $"{Expression(binary.Left)} {op} {Expression(binary.Right)}";
            case PrefixUnaryExpressionSyntax unary:
                return unary.Kind() switch
                {
                    SyntaxKind.UnaryMinusExpression => "-" + Expression(unary.Operand),
                    SyntaxKind.UnaryPlusExpression => "+" + Expression(unary.Operand),
                    SyntaxKind.LogicalNotExpression or SyntaxKind.BitwiseNotExpression => "Not " + Expression(unary.Operand),
                    _ => throw Unsupported(unary),
                };
            case ConditionalExpressionSyntax conditional:
                return $"If({Expression(conditional.Condition)}, {Expression(conditional.WhenTrue)}, {Expression(conditional.WhenFalse)})";
            case TypeOfExpressionSyntax typeOf:
                return $"GetType({Type(typeOf.Type)})";
            case DefaultExpressionSyntax:
                return "Nothing";
            case InitializerExpressionSyntax collection when collection.IsKind(SyntaxKind.ArrayInitializerExpression):
                return $"{{{string.Join(", ", collection.Expressions.Select(Expression))}}}";
            default:
                throw Unsupported(expression);
        }
    }

    // CType's operand needs no parentheses of its own: ((int)(x)) is CType(x, Integer), as Visual Studio writes it.
    private static ExpressionSyntax Inner(ExpressionSyntax expression) => expression is ParenthesizedExpressionSyntax p ? Inner(p.Expression) : expression;

    private static string Unparenthesized(ExpressionSyntax expression) => expression is ParenthesizedExpressionSyntax p ? Unparenthesized(p.Expression) : Expression(expression);

    private static string Arguments(SeparatedSyntaxList<ArgumentSyntax> arguments)
        => string.Join(", ", arguments.Select(a => a.RefKindKeyword.IsKind(SyntaxKind.None)
            ? (a.NameColon is { } named ? $"{named.Name.Identifier.ValueText}:={Expression(a.Expression)}" : Expression(a.Expression))
            : throw Unsupported(a.Expression)));

    private static string Creation(string type, ArgumentListSyntax? arguments, InitializerExpressionSyntax? initializer)
    {
        StringBuilder text = new($"New {type}({(arguments is null ? "" : Arguments(arguments.Arguments))})");
        if (initializer is not null)
        {
            if (initializer.IsKind(SyntaxKind.ObjectInitializerExpression))
            {
                text.Append(" With {").Append(string.Join(", ", initializer.Expressions.Select(e => e is AssignmentExpressionSyntax { Left: IdentifierNameSyntax member } assignment
                    ? $".{member.Identifier.ValueText} = {Expression(assignment.Right)}"
                    : throw Unsupported(e)))).Append('}');
            }
            else if (initializer.IsKind(SyntaxKind.CollectionInitializerExpression))
            {
                text.Append(" From {").Append(string.Join(", ", initializer.Expressions.Select(Expression))).Append('}');
            }
            else
            {
                throw Unsupported(initializer);
            }
        }

        return text.ToString();
    }

    private static string ArrayCreation(ArrayCreationExpressionSyntax array)
    {
        ArrayTypeSyntax type = array.Type;
        string element = Type(type.ElementType);
        ArrayRankSpecifierSyntax first = type.RankSpecifiers[0];
        string inner = string.Concat(type.RankSpecifiers.Skip(1).Select(r => "(" + new string(',', r.Rank - 1) + ")"));
        if (first.Sizes.Any(s => s is not OmittedArraySizeExpressionSyntax))
        {
            // new T[n]: VB's bound is the last index, n - 1.
            if (array.Initializer is { Expressions.Count: > 0 })
            {
                throw Unsupported(array);
            }

            string bounds = string.Join(", ", first.Sizes.Select(s => s is LiteralExpressionSyntax { Token.Value: int n } ? (n - 1).ToString(CultureInfo.InvariantCulture) : $"{Expression(s)} - 1"));
            return $"New {element}({bounds}){inner} {{}}";
        }

        string items = array.Initializer is null ? "" : string.Join(", ", array.Initializer.Expressions.Select(Expression));
        return $"New {element}({new string(',', first.Rank - 1)}){inner} {{{items}}}";
    }

    private static string Member(SimpleNameSyntax name) => name switch
    {
        // After a dot VB takes keywords as names (Me.Text, x.Next).
        GenericNameSyntax g => $"{g.Identifier.ValueText}(Of {string.Join(", ", g.TypeArgumentList.Arguments.Select(Type))})",
        _ => name.Identifier.ValueText,
    };

    /// <summary>A name standing alone: <c>[Next]</c> for a VB keyword.</summary>
    public static string Identifier(string name)
        => VbFacts.GetKeywordKind(name) is var kind && kind != VbKind.None && VbFacts.IsReservedKeyword(kind) ? $"[{name}]" : name;

    /// <summary>A type as VB names it: <c>Integer</c> for <c>int</c>, <c>(Of T)</c>, <c>()</c> for arrays, <c>Global.</c>.</summary>
    public static string Type(TypeSyntax type) => type switch
    {
        PredefinedTypeSyntax p => p.Keyword.Kind() switch
        {
            SyntaxKind.ObjectKeyword => "Object",
            SyntaxKind.StringKeyword => "String",
            SyntaxKind.IntKeyword => "Integer",
            SyntaxKind.BoolKeyword => "Boolean",
            SyntaxKind.ByteKeyword => "Byte",
            SyntaxKind.SByteKeyword => "SByte",
            SyntaxKind.ShortKeyword => "Short",
            SyntaxKind.UShortKeyword => "UShort",
            SyntaxKind.UIntKeyword => "UInteger",
            SyntaxKind.LongKeyword => "Long",
            SyntaxKind.ULongKeyword => "ULong",
            SyntaxKind.FloatKeyword => "Single",
            SyntaxKind.DoubleKeyword => "Double",
            SyntaxKind.DecimalKeyword => "Decimal",
            SyntaxKind.CharKeyword => "Char",
            _ => throw Unsupported(type),
        },
        IdentifierNameSyntax i => Identifier(i.Identifier.ValueText),
        GenericNameSyntax g => $"{g.Identifier.ValueText}(Of {string.Join(", ", g.TypeArgumentList.Arguments.Select(Type))})",
        AliasQualifiedNameSyntax { Alias.Identifier.ValueText: "global" } a => "Global." + Member(a.Name),
        QualifiedNameSyntax q => $"{Type(q.Left)}.{Member(q.Right)}",
        ArrayTypeSyntax a => Type(a.ElementType) + string.Concat(a.RankSpecifiers.Select(r => "(" + new string(',', r.Rank - 1) + ")")),
        NullableTypeSyntax n => Type(n.ElementType) + "?",
        _ => throw Unsupported(type),
    };

    private static string Literal(LiteralExpressionSyntax literal)
    {
        object? value = literal.Token.Value;
        return literal.Kind() switch
        {
            SyntaxKind.NullLiteralExpression => "Nothing",
            SyntaxKind.TrueLiteralExpression => "True",
            SyntaxKind.FalseLiteralExpression => "False",
            SyntaxKind.StringLiteralExpression => String((string)value!),
            SyntaxKind.CharacterLiteralExpression => Char((char)value!),
            SyntaxKind.NumericLiteralExpression => Number(value!),
            _ => throw Unsupported(literal),
        };
    }

    /// <summary>
    ///  A string as Visual Studio writes it in VB: <c>"a ""quoted"" word"</c>, control characters joined in as
    ///  <c>Global.Microsoft.VisualBasic.ChrW(13)</c>.
    /// </summary>
    public static string String(string value)
    {
        if (value.Length == 0)
        {
            return "\"\"";
        }

        List<string> parts = [];
        StringBuilder run = new();
        foreach (char c in value)
        {
            // VB's lexer reads the typographic quotes (U+201C, U+201D) and the full-width one (U+FF02) as '"', and a pair
            // of any of them as one ASCII '"': they are joined in as ChrW too (review of PR 61).
            if (char.IsControl(c) || c is '\u2028' or '\u2029' or '\u0085' or '\u201C' or '\u201D' or '\uFF02')
            {
                if (run.Length > 0)
                {
                    parts.Add("\"" + run.ToString().Replace("\"", "\"\"", StringComparison.Ordinal) + "\"");
                    run.Clear();
                }

                parts.Add($"Global.Microsoft.VisualBasic.ChrW({((int)c).ToString(CultureInfo.InvariantCulture)})");
            }
            else
            {
                run.Append(c);
            }
        }

        if (run.Length > 0)
        {
            parts.Add("\"" + run.ToString().Replace("\"", "\"\"", StringComparison.Ordinal) + "\"");
        }

        return string.Join(" & ", parts);
    }

    // A Char as Visual Studio's VB writer has it, whatever the character: Global.Microsoft.VisualBasic.ChrW(42).
    private static string Char(char c) => $"Global.Microsoft.VisualBasic.ChrW({((int)c).ToString(CultureInfo.InvariantCulture)})";

    /// <summary>A number with VB's suffix for its type: <c>12.0!</c> (Single), <c>1.5R</c> (Double), <c>3D</c> (Decimal), <c>5L</c>.</summary>
    public static string Number(object value) => value switch
    {
        int i => i.ToString(CultureInfo.InvariantCulture),
        long l => l.ToString(CultureInfo.InvariantCulture) + "L",
        uint u => u.ToString(CultureInfo.InvariantCulture) + "UI",
        ulong ul => ul.ToString(CultureInfo.InvariantCulture) + "UL",
        float f when float.IsFinite(f) => Real(f.ToString("R", CultureInfo.InvariantCulture)) + "!",
        double d when double.IsFinite(d) => Real(d.ToString("R", CultureInfo.InvariantCulture)) + "R",
        decimal m => m.ToString(CultureInfo.InvariantCulture) + "D",
        _ => throw new NotSupportedException($"A {value.GetType().Name} literal cannot be written in Visual Basic."),
    };

    // 12 as 12.0, as Visual Studio writes a Single; 1E+20 stays.
    private static string Real(string text) => text.Contains('.', StringComparison.Ordinal) || text.Contains('E', StringComparison.Ordinal)
        ? text
        : text + ".0";

    private static NotSupportedException Unsupported(SyntaxNode node)
        => new($"The designer cannot write this in Visual Basic: {node.ToString().Trim()}");
}
