// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  Where a class's design is, for the file the designer is asked to open, as Visual Studio finds it from either
///  half of a form, and further:
///  <list type="number">
///   <item>its <c>.Designer.cs</c> beside it, spelled as it is on disk (older projects have <c>Form1.designer.cs</c>);</item>
///   <item>another part of the class, in any file of the project, that declares <c>InitializeComponent</c>
///   (<c>Form1.Layout.cs</c>, <c>Form1.UI.cs</c>): the designer edits that part, and the opened file is the code;</item>
///   <item>the file itself when it declares <c>InitializeComponent</c>: a form kept in one file, whose event handlers
///   go in the same file;</item>
///   <item>none: a class that builds its controls in its constructor, or a control drawn by its own code. It is shown
///   as its constructor builds it (<see cref="CodeFirst"/>).</item>
///  </list>
/// </summary>
internal sealed record DesignParts(string DesignerPath, string? CodePath, string ResxPath, bool OneFile, CodeFirstClass? CodeFirst)
{
    /// <summary>The parts of the class <paramref name="full"/> declares (a full path of a .cs file inside <paramref name="projectDirectory"/>).</summary>
    public static DesignParts Locate(string full, string projectDirectory)
    {
        if (full.EndsWith(".vb", StringComparison.OrdinalIgnoreCase))
        {
            return LocateVisualBasic(full, projectDirectory);
        }

        string directory = Path.GetDirectoryName(full)!;
        string name = Path.GetFileName(full);
        bool isDesignerFile = name.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase);

        // 1. The pair Visual Studio makes: Form1.cs and Form1.Designer.cs, from either half.
        if (isDesignerFile)
        {
            string? main = OnDisk(directory, name[..^".Designer.cs".Length] + ".cs");
            return new DesignParts(full, main, ResxBeside(main ?? full, isDesignerFile: main is null), OneFile: false, CodeFirst: null);
        }

        if (OnDisk(directory, name[..^".cs".Length] + ".Designer.cs") is { } beside)
        {
            return new DesignParts(beside, full, ResxBeside(full, isDesignerFile: false), OneFile: false, CodeFirst: null);
        }

        string text = File.Exists(full) ? File.ReadAllText(full) : "";
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Latest)).GetCompilationUnitRoot();
        List<ClassDeclarationSyntax> classes = [.. root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Parent is not ClassDeclarationSyntax)];

        // 3. A part that declares InitializeComponent is the design, wherever it is: the opened file first.
        if (classes.FirstOrDefault(DeclaresInitializeComponent) is { } own)
        {
            // Opened from a part that is not the class's main one (Form1.Layout.cs): the main part is the code.
            string? main = OtherParts(own, full, projectDirectory).FirstOrDefault(p => !p.DeclaresInitializeComponent && p.HasBaseList)?.Path;
            return new DesignParts(full, main, ResxBeside(main ?? full, isDesignerFile: false), OneFile: main is null, CodeFirst: null);
        }

        // 2. Another part of the class declares it (Form1.Layout.cs beside Form1.cs, or anywhere in the project).
        foreach (ClassDeclarationSyntax declared in classes.Where(c => c.Modifiers.Any(SyntaxKind.PartialKeyword)))
        {
            if (OtherParts(declared, full, projectDirectory).FirstOrDefault(p => p.DeclaresInitializeComponent) is { } design)
            {
                return new DesignParts(design.Path, full, ResxBeside(full, isDesignerFile: false), OneFile: false, CodeFirst: null);
            }
        }

        // 4. None: the class the file declares with a base type, built by its constructor.
        ClassDeclarationSyntax designed = classes.FirstOrDefault(c => c.BaseList is not null)
            ?? throw new Rpc.RpcException(Protocol.JsonRpc.RpcErrorCodes.NotFound, $"{name} declares no class to design: neither an InitializeComponent nor a class with a base type.");

        // A form's or a user control's constructor the designer can read statement by statement is the design, edited
        // where it stands: the file is its own design and code. A control is drawn as itself, as it runs: what
        // it looks like is its own code.
        string baseName = designed.BaseList!.Types[0].Type.ToString().Split('.')[^1];
        if (StraightLine(designed) && (baseName.EndsWith("Form", StringComparison.Ordinal) || baseName.EndsWith("UserControl", StringComparison.Ordinal)))
        {
            return new DesignParts(full, null, ResxBeside(full, isDesignerFile: false), OneFile: true, CodeFirst: null);
        }
        // Its design part is one the designer makes up and never writes (the document is read-only): the class's own
        // file stays its code, which a host's edits keep current.
        return new DesignParts(full[..^".cs".Length] + ".Designer.cs", full, ResxBeside(full, isDesignerFile: false), OneFile: false,
            new CodeFirstClass(NamespaceOf(designed), designed.Identifier.Text, designed.BaseList!.Types[0].Type.ToString()));
    }

    /// <summary>
    ///  A VB form's parts, found as a C# form's are: its <c>.Designer.vb</c> and code file, from either half, as Visual
    ///  Studio pairs them; else the opened file when it declares InitializeComponent (a form kept in one file, or a part
    ///  named otherwise whose other part is the code); else another part of the class in the project's VB files that
    ///  declares InitializeComponent. A VB class without one (built by its constructor) is not designed: VB forms keep
    ///  their design in InitializeComponent.
    /// </summary>
    private static DesignParts LocateVisualBasic(string full, string projectDirectory)
    {
        string directory = Path.GetDirectoryName(full)!;
        string name = Path.GetFileName(full);
        if (name.EndsWith(".Designer.vb", StringComparison.OrdinalIgnoreCase))
        {
            string? main = OnDisk(directory, name[..^".Designer.vb".Length] + ".vb");
            return new DesignParts(full, main, ResxBeside(main ?? full, isDesignerFile: main is null), OneFile: false, CodeFirst: null);
        }

        if (OnDisk(directory, name[..^".vb".Length] + ".Designer.vb") is { } beside)
        {
            return new DesignParts(beside, full, ResxBeside(full, isDesignerFile: false), OneFile: false, CodeFirst: null);
        }

        string text = File.Exists(full) ? File.ReadAllText(full) : "";
        SyntaxTree tree = WinFormsNT.Designer.Serialization.VisualBasic.VisualBasicCode.Parse(text);
        List<Microsoft.CodeAnalysis.VisualBasic.Syntax.ClassBlockSyntax> classes = [.. tree.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.VisualBasic.Syntax.ClassBlockSyntax>()
            .Where(c => c.Parent is not Microsoft.CodeAnalysis.VisualBasic.Syntax.TypeBlockSyntax)];
        // The opened file declares InitializeComponent: it is the design. Opened from a part that is not the class's only
        // one (Form1.Layout.vb beside Form1.vb), the other part is the code; else the form is kept in one file, whose
        // handlers go in the same file.
        if (classes.FirstOrDefault(VbDeclaresInitializeComponent) is { } own)
        {
            string ownName = own.ClassStatement.Identifier.ValueText;
            string ownScope = WinFormsNT.Designer.Serialization.VisualBasic.VisualBasicCode.Scope(own);
            string? main = VbOtherParts(ownName, ownScope, full, projectDirectory).FirstOrDefault(p => !p.DeclaresInitializeComponent)?.Path;
            return new DesignParts(full, main, ResxBeside(main ?? full, isDesignerFile: false), OneFile: main is null, CodeFirst: null);
        }

        foreach (Microsoft.CodeAnalysis.VisualBasic.Syntax.ClassBlockSyntax declared in classes)
        {
            string className = declared.ClassStatement.Identifier.ValueText;
            string scope = WinFormsNT.Designer.Serialization.VisualBasic.VisualBasicCode.Scope(declared);
            if (VbOtherParts(className, scope, full, projectDirectory).FirstOrDefault(p => p.DeclaresInitializeComponent) is { } design)
            {
                return new DesignParts(design.Path, full, ResxBeside(full, isDesignerFile: false), OneFile: false, CodeFirst: null);
            }
        }

        throw new Rpc.RpcException(Protocol.JsonRpc.RpcErrorCodes.NotFound,
            $"{name} declares no VB form to design: no class of it has an InitializeComponent (in a .Designer.vb or another part).");
    }

    /// <summary>
    ///  The other parts of a VB class (same name, ignoring case, and scope) in the project's VB files, the files beside
    ///  <paramref name="full"/> first; not in bin or obj. A VB part need not say Partial when another part does.
    /// </summary>
    private static IEnumerable<Part> VbOtherParts(string className, string scope, string full, string projectDirectory)
    {
        string directory = Path.GetDirectoryName(full)!;
        IEnumerable<string> beside = Directory.EnumerateFiles(directory, "*.vb");
        IEnumerable<string> elsewhere = Directory.EnumerateFiles(projectDirectory, "*.vb", SearchOption.AllDirectories)
            .Where(f => !string.Equals(Path.GetDirectoryName(f), directory, StringComparison.OrdinalIgnoreCase) && !IsBuildOutput(f, projectDirectory));
        foreach (string file in beside.Concat(elsewhere))
        {
            if (string.Equals(file, full, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch (IOException)
            {
                continue;
            }

            // Only a file that names the class is parsed.
            if (!text.Contains(className, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (Microsoft.CodeAnalysis.VisualBasic.Syntax.ClassBlockSyntax part in WinFormsNT.Designer.Serialization.VisualBasic.VisualBasicCode.Classes(WinFormsNT.Designer.Serialization.VisualBasic.VisualBasicCode.Parse(text), className)
                .Where(c => string.Equals(WinFormsNT.Designer.Serialization.VisualBasic.VisualBasicCode.Scope(c), scope, StringComparison.OrdinalIgnoreCase)))
            {
                yield return new Part(file, VbDeclaresInitializeComponent(part), part.Inherits.Count > 0);
            }
        }
    }

    private static bool VbDeclaresInitializeComponent(Microsoft.CodeAnalysis.VisualBasic.Syntax.ClassBlockSyntax type)
        => type.Members.OfType<Microsoft.CodeAnalysis.VisualBasic.Syntax.MethodBlockSyntax>().Any(m =>
            string.Equals(m.SubOrFunctionStatement.Identifier.ValueText, "InitializeComponent", StringComparison.OrdinalIgnoreCase)
            && (m.SubOrFunctionStatement.ParameterList?.Parameters.Count ?? 0) == 0);

    /// <summary>
    ///  Whether a class's parameterless constructor builds it in straight-line code the designer edits in place:
    ///  statements and declarations only (no condition, loop, try or block), and no call of a method the class declares
    ///  (a helper may build controls the designer would not see). Otherwise the class is shown as it runs, read-only.
    /// </summary>
    internal static bool StraightLine(ClassDeclarationSyntax declaration)
    {
        if (declaration.Members.OfType<ConstructorDeclarationSyntax>().FirstOrDefault(c => c.ParameterList.Parameters.Count == 0 && c.Body is not null && !c.Modifiers.Any(SyntaxKind.StaticKeyword)) is not { } constructor)
        {
            return false;
        }

        HashSet<string> methods = [.. declaration.Members.OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text)];
        return constructor.Body!.Statements.All(s => s is ExpressionStatementSyntax or LocalDeclarationStatementSyntax)
            && !constructor.Body.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => i.Expression switch
            {
                IdentifierNameSyntax bare => methods.Contains(bare.Identifier.Text),
                MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: var member } => methods.Contains(member.Identifier.Text),
                _ => false,
            });
    }

    /// <summary>Whether a class declaration has a parameterless <c>InitializeComponent</c> with a body.</summary>
    private static bool DeclaresInitializeComponent(ClassDeclarationSyntax declaration)
        => declaration.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.Text == "InitializeComponent" && m.ParameterList.Parameters.Count == 0 && m.Body is not null);

    /// <summary>A part of a class in another file of the project.</summary>
    private sealed record Part(string Path, bool DeclaresInitializeComponent, bool HasBaseList);

    /// <summary>
    ///  The other parts of <paramref name="declaration"/>'s class (same namespace and name, declared partial) in the
    ///  project's C# files, the files beside it first; not in bin or obj.
    /// </summary>
    private static IEnumerable<Part> OtherParts(ClassDeclarationSyntax declaration, string full, string projectDirectory)
    {
        if (!declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
        {
            yield break;
        }

        string className = declaration.Identifier.Text;
        string? ns = NamespaceOf(declaration);
        string directory = Path.GetDirectoryName(full)!;
        IEnumerable<string> beside = Directory.EnumerateFiles(directory, "*.cs");
        IEnumerable<string> elsewhere = Directory.EnumerateFiles(projectDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(f => !string.Equals(Path.GetDirectoryName(f), directory, StringComparison.OrdinalIgnoreCase) && !IsBuildOutput(f, projectDirectory));
        foreach (string file in beside.Concat(elsewhere))
        {
            if (string.Equals(file, full, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch (IOException)
            {
                continue;
            }

            // Only a file that names the class is parsed.
            if (!text.Contains(className, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (ClassDeclarationSyntax part in CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Latest)).GetCompilationUnitRoot()
                .DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Where(c => c.Parent is not ClassDeclarationSyntax && c.Identifier.Text == className && c.Modifiers.Any(SyntaxKind.PartialKeyword) && NamespaceOf(c) == ns))
            {
                yield return new Part(file, DeclaresInitializeComponent(part), part.BaseList is not null);
            }
        }
    }

    private static bool IsBuildOutput(string file, string projectDirectory)
    {
        string relative = Path.GetRelativePath(projectDirectory, file);
        string first = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        return first.Equals("bin", StringComparison.OrdinalIgnoreCase) || first.Equals("obj", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The namespace a class is declared in (block or file-scoped, nested ones joined), or null.</summary>
    internal static string? NamespaceOf(SyntaxNode node)
    {
        List<string> names = [.. node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Select(n => n.Name.ToString()).Reverse()];
        return names.Count == 0 ? null : string.Join('.', names);
    }

    /// <summary>A file of the folder by its name, spelled as the folder has it (any case), or null.</summary>
    private static string? OnDisk(string directory, string fileName)
        => Directory.EnumerateFiles(directory).FirstOrDefault(f => string.Equals(Path.GetFileName(f), fileName, StringComparison.OrdinalIgnoreCase));

    /// <summary>The .resx of the class: beside its main part, with its name (Form1.resx), as Visual Studio keeps it.</summary>
    private static string ResxBeside(string path, bool isDesignerFile)
    {
        // Form1.Designer.cs or .Designer.vb; Form1.cs or .vb.
        string stem = isDesignerFile ? path[..^".Designer.cs".Length] : path[..path.LastIndexOf('.')];
        string directory = Path.GetDirectoryName(path)!;
        return OnDisk(directory, Path.GetFileName(stem) + ".resx") ?? stem + ".resx";
    }
}

/// <summary>A class without <c>InitializeComponent</c>: its namespace, its name and its base type as the code writes it.</summary>
internal sealed record CodeFirstClass(string? Namespace, string ClassName, string BaseTypeName)
{
    public string FullName => Namespace is null ? ClassName : $"{Namespace}.{ClassName}";

    /// <summary>The design part the designer makes up for it: the class, with an empty <c>InitializeComponent</c>.</summary>
    public string DesignerText(string newLine)
    {
        string body = $"partial class {ClassName}{newLine}{{{newLine}    private void InitializeComponent(){newLine}    {{{newLine}    }}{newLine}}}{newLine}";
        return Namespace is null ? body : $"namespace {Namespace}{newLine}{{{newLine}{string.Join(newLine, body.Split(newLine).Select(l => l.Length == 0 ? l : "    " + l))}}}{newLine}";
    }
}
