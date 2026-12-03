// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Serialization.VisualBasic;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The form's code in its language: what the server reads and writes in the code-behind and the class's other
///  files, with <see cref="CodeBehind"/> for a C# form and <see cref="VisualBasicCode"/> for a VB one. VB names ignore case.
/// </summary>
internal static class CodeLanguage
{
    /// <summary>How the form's language compares names: VB ignores case.</summary>
    public static StringComparison Names(this DesignerFile file) => file.IsVisualBasic ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>The class's methods in <paramref name="code"/> (a file of the class): parameter types as C# names them.</summary>
    public static IReadOnlyList<CodeMethod> Methods(this DesignerFile file, string code)
        => file.IsVisualBasic ? VisualBasicCode.Methods(code, file.Editor.Code.ClassName) : CodeBehind.Methods(code, file.Editor.Code.ClassName);

    /// <summary>A new handler stub in the code-behind: a C# <c>private void</c> or a VB <c>Private Sub</c>.</summary>
    public static (string Text, int Line) AddMethod(this DesignerFile file, string code, string name, IReadOnlyList<(string Type, string Name)> parameters)
        => file.IsVisualBasic ? VisualBasicCode.AddMethod(code, file.Editor.Code.ClassName, name, parameters) : CodeBehind.AddMethod(code, file.Editor.Code.ClassName, name, parameters);

    /// <summary>Whether the code file sees <paramref name="typeNamespace"/> (its usings or Imports, the project's imports).</summary>
    public static bool Imports(this DesignerFile file, string code, string typeNamespace, IReadOnlyList<string> projectImports)
        => file.IsVisualBasic
            ? VisualBasicCode.Imports(code, file.Editor.Code.ClassName, typeNamespace, projectImports)
            : CodeBehind.Imports(code, file.Editor.Code.ClassName, typeNamespace);

    /// <summary>Whether <paramref name="name"/> can name a method in the form's language (not a keyword of it).</summary>
    public static bool IsMethodName(this DesignerFile file, string name)
        => Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(name)
            && (file.IsVisualBasic
                ? Microsoft.CodeAnalysis.VisualBasic.SyntaxFacts.GetKeywordKind(name) == Microsoft.CodeAnalysis.VisualBasic.SyntaxKind.None
                : Microsoft.CodeAnalysis.CSharp.SyntaxFacts.GetKeywordKind(name) == Microsoft.CodeAnalysis.CSharp.SyntaxKind.None);

    /// <summary>Where the class is declared (to know its parts in other files).</summary>
    public static string Scope(this DesignerFile file) => file.VisualBasic?.Scope ?? CodeBehind.Scope(file.Editor.Code.Class);

    public static IReadOnlyList<int> FieldUses(this DesignerFile file, string code, string name)
        => file.IsVisualBasic ? VisualBasicCode.FieldUses(code, file.Editor.Code.ClassName, name) : CodeBehind.FieldUses(code, file.Editor.Code.ClassName, name);

    public static IReadOnlyList<int> PartFieldUses(this DesignerFile file, string code, string scope, string name)
        => file.IsVisualBasic ? VisualBasicCode.PartFieldUses(code, file.Editor.Code.ClassName, scope, name) : CodeBehind.PartFieldUses(code, file.Editor.Code.ClassName, scope, name);

    public static string RenameField(this DesignerFile file, string code, string oldName, string newName)
        => file.IsVisualBasic ? VisualBasicCode.RenameField(code, file.Editor.Code.ClassName, oldName, newName) : CodeBehind.RenameField(code, file.Editor.Code.ClassName, oldName, newName);

    public static string RenamePartField(this DesignerFile file, string code, string scope, string oldName, string newName)
        => file.IsVisualBasic
            ? VisualBasicCode.RenamePartField(code, file.Editor.Code.ClassName, scope, oldName, newName)
            : CodeBehind.RenamePartField(code, file.Editor.Code.ClassName, scope, oldName, newName);
}
