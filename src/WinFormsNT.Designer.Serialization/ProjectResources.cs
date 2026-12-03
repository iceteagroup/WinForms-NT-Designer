// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections;
using System.ComponentModel.Design;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WinFormsNT.Designer.Serialization;

/// <summary>
///  A project resource file: <c>Properties/Resources.resx</c>, whose values designer code uses as
///  <c>global::App.Properties.Resources.logo</c>. The designer reads them from the file's text, not from the compiled
///  <c>Resources</c> class, so a resource just imported shows at once, without a build.
/// </summary>
public sealed class ProjectResources(string path, string text)
{
    /// <summary>
    ///  The project's default resource file: <c>Properties/Resources.resx</c> of the project's folder, or a VB project's
    ///  <c>My Project/Resources.resx</c> (its class is <c>App.My.Resources.Resources</c>).
    /// </summary>
    public static string DefaultPath(string projectDirectory)
        => System.IO.Path.Combine(projectDirectory, ProjectFiles.IsVisualBasicFolder(projectDirectory) ? "My Project" : "Properties", "Resources.resx");

    /// <summary>
    ///  The folder of the nearest .csproj at or above <paramref name="file"/>'s, or null. The file and its folder need
    ///  not exist: a project without a <c>Properties</c> folder is asked for the project of
    ///  <c>Properties/Resources.resx</c>, the resource file it does not have yet.
    /// </summary>
    public static string? ProjectDirectory(string file)
    {
        for (DirectoryInfo? folder = new FileInfo(file).Directory; folder is not null; folder = folder.Parent)
        {
            if (folder.Exists && ProjectFiles.Any(folder.FullName))
            {
                return folder.FullName;
            }
        }

        return null;
    }

    /// <summary>
    ///  The project's resource files, as the usual picker lists them: every .resx of the project's folders
    ///  that is not a form's (a form's .resx stands beside its X.cs, and the languages' files beside those). The
    ///  default one (<c>Properties/Resources.resx</c>) first, the others by path. Folders of other projects, and
    ///  <c>bin</c>, <c>obj</c> and hidden folders, are passed over.
    /// </summary>
    public static IReadOnlyList<string> Files(string projectDirectory)
    {
        List<string> files = [];
        void Walk(DirectoryInfo folder, bool top)
        {
            if (!folder.Exists || (!top && ProjectFiles.Any(folder.FullName)))
            {
                return;
            }

            // A VB form's X.vb counts as X.cs does.
            HashSet<string> sources = new(folder.EnumerateFiles("*.cs").Concat(folder.EnumerateFiles("*.vb")).Select(f => System.IO.Path.ChangeExtension(f.Name, ".cs")), StringComparer.OrdinalIgnoreCase);
            foreach (FileInfo resx in folder.EnumerateFiles("*.resx"))
            {
                // Form1.resx beside Form1.cs, and Form1.it.resx beside them.
                string name = System.IO.Path.GetFileNameWithoutExtension(resx.Name);
                string neutral = name.Contains('.') ? name[..name.LastIndexOf('.')] : name;
                if (!sources.Contains(name + ".cs") && !(neutral != name && sources.Contains(neutral + ".cs")))
                {
                    files.Add(resx.FullName);
                }
            }

            foreach (DirectoryInfo child in folder.EnumerateDirectories())
            {
                if (child.Name is not ("bin" or "obj") && !child.Name.StartsWith('.'))
                {
                    Walk(child, top: false);
                }
            }
        }

        try
        {
            Walk(new DirectoryInfo(projectDirectory), top: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A folder that cannot be read has no resource files to offer.
        }

        string first = DefaultPath(projectDirectory);
        return [.. files.OrderBy(f => string.Equals(f, first, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(f => f, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The file created for a project that has no resource file: <c>Resource1.resx</c> in the project's folder.</summary>
    public static string FirstPath(string projectDirectory) => System.IO.Path.Combine(projectDirectory, "Resource1.resx");

    /// <summary>
    ///  The project's root namespace: the project file's <c>RootNamespace</c>, else the project file's name (the
    ///  SDK's default), as an identifier.
    /// </summary>
    public static string RootNamespace(string projectDirectory)
    {
        string? project = Directory.Exists(projectDirectory) ? ProjectFiles.In(projectDirectory).FirstOrDefault() : null;
        string name = project is null ? new DirectoryInfo(projectDirectory).Name : System.IO.Path.GetFileNameWithoutExtension(project);
        if (project is not null)
        {
            try
            {
                System.Text.RegularExpressions.Match root = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(project), @"<RootNamespace>\s*(?<name>[^<$\s]+)\s*</RootNamespace>");
                if (root.Success)
                {
                    return root.Groups["name"].Value;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The file's name is the default.
            }
        }

        return Identifier(name.Replace(' ', '_').Replace('-', '_'), dots: true);
    }

    private static string Identifier(string text, bool dots = false)
    {
        string name = new([.. text.Select(c => char.IsLetterOrDigit(c) || c == '_' || (dots && c == '.') ? c : '_')]);
        return name.Length == 0 || char.IsDigit(name[0]) ? "_" + name : name;
    }

    /// <summary>
    ///  The full name of the class of a resource file that has none yet: the root namespace, the file's folders and
    ///  the file's name (<c>App.Resource1</c>), which is also the name its resources are embedded under.
    /// </summary>
    public static string NewClassName(string projectDirectory, string resxPath)
    {
        string relative = System.IO.Path.GetRelativePath(projectDirectory, System.IO.Path.ChangeExtension(resxPath, null));
        return string.Join('.', relative.Split(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar).Select(p => Identifier(p)).Prepend(RootNamespace(projectDirectory)));
    }

    /// <summary>
    ///  The class of a resource file, new: a strongly typed class without resources yet, in the shape the
    ///  resource code generator gives one; <see cref="AddImageProperty(string, string, string)"/> adds a property each.
    /// </summary>
    public static string NewClass(string fullName, string newLine)
    {
        int dot = fullName.LastIndexOf('.');
        (string ns, string name) = dot < 0 ? ("", fullName) : (fullName[..dot], fullName[(dot + 1)..]);
        string indent = ns.Length == 0 ? "" : "    ";
        List<string> lines =
        [
            "//------------------------------------------------------------------------------",
            "// <auto-generated>",
            "//     The strongly typed resources of " + name + ".resx; the designer adds a property for each image it imports.",
            "// </auto-generated>",
            "//------------------------------------------------------------------------------",
            "",
        ];
        if (ns.Length > 0)
        {
            lines.AddRange(["namespace " + ns, "{"]);
        }

        lines.AddRange(new[]
        {
            "[global::System.Diagnostics.DebuggerNonUserCodeAttribute()]",
            "[global::System.Runtime.CompilerServices.CompilerGeneratedAttribute()]",
            "internal class " + name,
            "{",
            "    private static global::System.Resources.ResourceManager resourceMan;",
            "",
            "    private static global::System.Globalization.CultureInfo resourceCulture;",
            "",
            "    internal " + name + "()",
            "    {",
            "    }",
            "",
            "    internal static global::System.Resources.ResourceManager ResourceManager",
            "    {",
            "        get",
            "        {",
            "            if (object.ReferenceEquals(resourceMan, null))",
            "            {",
            "                resourceMan = new global::System.Resources.ResourceManager(\"" + fullName + "\", typeof(" + name + ").Assembly);",
            "            }",
            "            return resourceMan;",
            "        }",
            "    }",
            "",
            "    internal static global::System.Globalization.CultureInfo Culture",
            "    {",
            "        get { return resourceCulture; }",
            "        set { resourceCulture = value; }",
            "    }",
            "}",
        }.Select(l => l.Length == 0 ? l : indent + l));
        if (ns.Length > 0)
        {
            lines.Add("}");
        }

        return string.Join(newLine, lines) + newLine;
    }

    public string Path { get; } = path;

    public string Text { get; } = text;

    /// <summary>The value named <paramref name="name"/> (a bitmap, a string...), or null when the file has none.</summary>
    public object? Get(string name, ITypeResolutionService? types = null) => Entries(types).TryGetValue(name, out object? value) ? value : null;

    /// <summary>The names and values of the file, in order (images first for a chooser to filter).</summary>
    public IReadOnlyDictionary<string, object?> Entries(ITypeResolutionService? types = null)
    {
        Dictionary<string, object?> entries = new(StringComparer.Ordinal);
        // The designer's types (System.Drawing.Managed's Bitmap), not whatever "System.Drawing" would load.
        using System.Resources.ResXResourceReader reader = System.Resources.ResXResourceReader.FromFileContents(Text, types ?? new DesignResources.TypeResolution(new TypeResolver([], [])));
        reader.BasePath = System.IO.Path.GetDirectoryName(Path);
        foreach (DictionaryEntry entry in reader)
        {
            entries[(string)entry.Key] = entry.Value;
        }

        return entries;
    }

    /// <summary>The class of a resource file, generated beside it (<c>Properties/Resources.Designer.cs</c>).</summary>
    public static string ClassPath(string resxPath) => System.IO.Path.ChangeExtension(resxPath, ".Designer.cs");

    /// <summary>The full name of the generated class (<c>Corpus.Properties.Resources</c>), or null when the file has none.</summary>
    public static string? ClassName(string? classText)
    {
        if (classText is null)
        {
            return null;
        }

        ClassDeclarationSyntax? type = CSharpSyntaxTree.ParseText(classText).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault();
        if (type is null)
        {
            return null;
        }

        string ns = type.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault()?.Name.ToString() ?? "";
        return ns.Length == 0 ? type.Identifier.Text : $"{ns}.{type.Identifier.Text}";
    }

    /// <summary>
    ///  The generated class with a property for the image <paramref name="name"/>, as Visual Studio's
    ///  ResXFileCodeGenerator writes it, before the class's closing brace (unchanged when the class has it already).
    /// </summary>
    public static string AddImageProperty(string classText, string name, bool icon = false)
        => AddImageProperty(classText, name, icon ? "System.Drawing.Icon" : "System.Drawing.Bitmap");

    /// <summary>
    ///  Adds the property of an image resource to the resource class, of <paramref name="valueType"/>: Bitmap for a
    ///  raster image, Image for a vector one (an SVG or a metafile loads as an SvgImage or a Metafile, not a Bitmap).
    /// </summary>
    public static string AddImageProperty(string classText, string name, string valueType)
    {
        SyntaxNode root = CSharpSyntaxTree.ParseText(classText).GetRoot();
        ClassDeclarationSyntax type = root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault()
            ?? throw new InvalidOperationException("The resource class file has no class.");
        if (type.Members.OfType<PropertyDeclarationSyntax>().Any(p => p.Identifier.Text == name))
        {
            return classText;
        }

        string newLine = classText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string indent = new(' ', type.GetLeadingTrivia().ToString().Replace("\r", "").Split('\n')[^1].Length + 4);
        string property = string.Join(newLine,
            "",
            $"{indent}internal static {valueType} {name}",
            $"{indent}{{",
            $"{indent}    get",
            $"{indent}    {{",
            $"{indent}        object obj = ResourceManager.GetObject(\"{name}\", resourceCulture);",
            $"{indent}        return (({valueType})(obj));",
            $"{indent}    }}",
            $"{indent}}}",
            "");
        // Before the line of the class's closing brace.
        int close = type.CloseBraceToken.SpanStart;
        int lineStart = classText.LastIndexOf('\n', close - 1) + 1;
        int previousLineEnd = lineStart - newLine.Length;
        return classText[..previousLineEnd] + property + classText[previousLineEnd..];
    }
}
