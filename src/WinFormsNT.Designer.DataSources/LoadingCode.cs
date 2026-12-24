// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace WinFormsNT.Designer.DataSources;

/// <summary>
///  The code that loads a list into the form's BindingSource: a method of the form, called by its Load handler. The body
///  writes <see cref="SourcePlaceholder"/> where the name of the BindingSource goes.
/// </summary>
public sealed record LoadingCode
{
    public const string SourcePlaceholder = "{source}";

    public required string Method { get; init; }

    /// <summary>What the method does, for its summary.</summary>
    public required string Summary { get; init; }

    public required IReadOnlyList<string> Body { get; init; }

    public IReadOnlyList<string> Usings { get; init; } = [];

    /// <summary>A field the method uses, as (type, name), added when the class does not have it.</summary>
    public (string Type, string Name)? Field { get; init; }

    public bool IsAsync { get; init; }

    internal static LoadingCode EntityFramework(string @namespace, string context, EntityMap entity, bool tracked, bool nullable)
    {
        string field = "_" + Identifiers.Camel(context);
        List<string> body =
        [
            $"if ({field} is null)",
            "{",
            $"    {field} = new {context}();",
            $"    Disposed += (_, _) => {field}.Dispose();",
            "}",
            "",
        ];
        body.AddRange(tracked
            ? [$"{field}.{entity.Set}.Load();", $"{SourcePlaceholder}.DataSource = {field}.{entity.Set}.Local.ToBindingList();"]
            : [$"{SourcePlaceholder}.DataSource = {field}.{entity.Set}.ToList();"]);
        return new LoadingCode
        {
            Method = "Load" + entity.Set,
            Summary = tracked ? $"Loads {entity.Set}. Changes made in the form are saved by {field}.SaveChanges()." : $"Loads {entity.Set}.",
            Body = body,
            Usings = tracked ? ["Microsoft.EntityFrameworkCore", @namespace] : ["System.Linq", @namespace],
            Field = (nullable ? context + "?" : context, field),
        };
    }

    /// <summary>A table of a typed DataSet on the form, loaded by the table adapter on it.</summary>
    public static LoadingCode TableAdapter(string table, string adapter, string dataSet) => new()
    {
        Method = "Load" + table,
        Summary = $"Loads {table}. Changes made in the form are saved by {adapter}.Update({dataSet}.{table}).",
        Body = [$"{adapter}.Fill({dataSet}.{table});"],
    };

    /// <summary>A list or an object of a service, asked for without holding up the form.</summary>
    internal static LoadingCode Service(string @namespace, string service, ServiceOperation operation)
    {
        string call = $"await {service}.Client.{operation.Name}({operation.Arguments})";
        return new LoadingCode
        {
            Method = "Load" + (operation.Name.StartsWith("Get", StringComparison.Ordinal) ? operation.Name[3..^5] : operation.Name[..^5]),
            Summary = $"Loads the answer of {operation.Method} {operation.Path}.",
            IsAsync = true,
            Usings = ["System", "System.Windows.Forms", @namespace],
            Body =
            [
                "try",
                "{",
                operation.ListMember is null ? $"    var data = {call};" : $"    var data = ({call}).{operation.ListMember};",
                "    if (!IsDisposed)",
                "    {",
                $"        {SourcePlaceholder}.DataSource = data;",
                "    }",
                "}",
                "catch (Exception ex) when (!IsDisposed)",
                "{",
                "    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);",
                "}",
            ],
        };
    }

    /// <summary>
    ///  A code file with the method added to a class and called at the end of <paramref name="handler"/>, a method the
    ///  class has. The text around stays as it is.
    /// </summary>
    public string AddTo(string text, string className, string handler, string bindingSource)
    {
        string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        ClassDeclarationSyntax[] parts = [.. root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className)];
        MethodDeclarationSyntax called = parts.SelectMany(p => p.Members).OfType<MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.Text == handler)
            ?? throw new DataSourceException($"{className} has no method {handler} in its code file.");
        ClassDeclarationSyntax type = (ClassDeclarationSyntax)called.Parent!;
        HashSet<string> members = [.. parts.SelectMany(p => p.Members).SelectMany(Names)];
        string method = Method;
        for (int n = 1; members.Contains(method); n++)
        {
            method = Method + n;
        }

        SourceText source = SourceText.From(text);
        string memberIndent = Indent(source, called.SpanStart);
        string unit = memberIndent.Contains('\t') ? "\t" : "    ";
        string bodyIndent = memberIndent + unit;
        List<TextChange> changes = [];

        // The field first in the class, as fields are written.
        if (Field is { } field && !members.Contains(field.Name))
        {
            int start = source.Lines.GetLineFromPosition(type.OpenBraceToken.Span.End).EndIncludingLineBreak;
            changes.Add(new TextChange(new TextSpan(start, 0), $"{memberIndent}private {field.Type} {field.Name};{newLine}{newLine}"));
        }

        // The call, last in the handler.
        string call = $"{bodyIndent}{method}();{newLine}";
        if (called.Body is not { } block)
        {
            throw new DataSourceException($"{handler} has no body in braces.");
        }

        TextLine close = source.Lines.GetLineFromPosition(block.CloseBraceToken.SpanStart);
        if (block.Statements.Count == 0 && string.IsNullOrWhiteSpace(text[block.OpenBraceToken.Span.End..block.CloseBraceToken.SpanStart]))
        {
            // An empty stub, with its blank line.
            changes.Add(new TextChange(TextSpan.FromBounds(block.OpenBraceToken.Span.End, block.CloseBraceToken.SpanStart), newLine + call + memberIndent));
        }
        else if (string.IsNullOrWhiteSpace(text[close.Start..block.CloseBraceToken.SpanStart]))
        {
            changes.Add(new TextChange(new TextSpan(close.Start, 0), call));
        }
        else
        {
            changes.Add(new TextChange(new TextSpan(block.CloseBraceToken.SpanStart, 0), $"{method}(); "));
        }

        // The method after the handler.
        IEnumerable<string> lines =
        [
            "",
            $"{memberIndent}/// <summary>{Summary}</summary>",
            $"{memberIndent}private {(IsAsync ? "async void" : "void")} {method}()",
            $"{memberIndent}{{",
            .. Body.Select(l => l.Length == 0 ? "" : bodyIndent + l.Replace("    ", unit, StringComparison.Ordinal).Replace(SourcePlaceholder, bindingSource, StringComparison.Ordinal)),
            $"{memberIndent}}}",
        ];
        int after = source.Lines.GetLineFromPosition(called.Span.End).EndIncludingLineBreak;
        changes.Add(new TextChange(new TextSpan(after, 0), string.Concat(lines.Select(l => l + newLine))));

        // The usings the file does not have, after its own.
        HashSet<string> existing = [.. root.DescendantNodes().OfType<UsingDirectiveSyntax>().Where(u => u.Alias is null && u.StaticKeyword == default).Select(u => u.Name?.ToString() ?? "")];
        string own = type.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault()?.Name.ToString() ?? "";
        string usings = string.Concat(Usings.Where(u => !existing.Contains(u) && u != own && !own.StartsWith(u + ".", StringComparison.Ordinal)).Select(u => $"using {u};{newLine}"));
        if (usings.Length > 0)
        {
            int position = root.Usings.Count > 0 ? source.Lines.GetLineFromPosition(root.Usings[^1].Span.End).EndIncludingLineBreak
                : root.Externs.Count > 0 ? source.Lines.GetLineFromPosition(root.Externs[^1].Span.End).EndIncludingLineBreak
                : root.Members.Count > 0 ? source.Lines.GetLineFromPosition(root.Members[0].SpanStart).Start : 0;
            changes.Add(new TextChange(new TextSpan(position, 0), root.Usings.Count > 0 ? usings : usings + newLine));
        }

        return source.WithChanges(changes.OrderBy(c => c.Span.Start)).ToString();
    }

    private static IEnumerable<string> Names(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax m => [m.Identifier.Text],
        PropertyDeclarationSyntax p => [p.Identifier.Text],
        FieldDeclarationSyntax f => f.Declaration.Variables.Select(v => v.Identifier.Text),
        _ => [],
    };

    private static string Indent(SourceText source, int position)
    {
        string line = source.Lines.GetLineFromPosition(position).ToString();
        return line[..(line.Length - line.TrimStart().Length)];
    }
}
