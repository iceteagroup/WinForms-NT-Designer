// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace WinFormsNT.Designer.Serialization;

/// <summary>
///  The namespaces a project imports in every file, besides what its evaluation lists (its <c>Using</c> items):
///  the <c>global using</c> directives of its own sources, and, before the project could be evaluated, the implicit
///  usings its project file turns on.
/// </summary>
public static partial class ProjectUsings
{
    /// <summary>
    ///  What <c>ImplicitUsings</c> imports in a winforms-nt project: the .NET SDK's set for a console or library
    ///  project, and the WinForms-NT SDK's System.Drawing and System.Windows.Forms (as Microsoft.NET.Sdk.WindowsDesktop
    ///  does for Windows Forms).
    /// </summary>
    public static IReadOnlyList<string> ImplicitDefaults { get; } =
    [
        "System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading",
        "System.Threading.Tasks", "System.Drawing", "System.Windows.Forms",
    ];

    /// <summary>What the VB SDK imports in every file of a VB project (its default <c>Import</c> items).</summary>
    public static IReadOnlyList<string> VisualBasicDefaults { get; } =
    [
        "Microsoft.VisualBasic", "System", "System.Collections", "System.Collections.Generic", "System.Diagnostics", "System.Linq",
        "System.Xml.Linq", "System.Threading.Tasks",
    ];

    private static readonly ConcurrentDictionary<string, (DateTime Stamp, IReadOnlyList<string> Usings)> s_files = new(StringComparer.Ordinal);

    /// <summary>
    ///  The implicit usings the project file turns on (<c>&lt;ImplicitUsings&gt;enable&lt;/ImplicitUsings&gt;</c>), for
    ///  a project not evaluated yet (its first build failed); empty when it does not, or cannot be read.
    /// </summary>
    public static IReadOnlyList<string> FromProjectFile(string projectPath)
    {
        try
        {
            if (ProjectFiles.IsVisualBasic(projectPath))
            {
                // A VB project imports the VB SDK's namespaces and its Import items in every file.
                string text = File.ReadAllText(projectPath);
                return [.. VisualBasicDefaults.Concat(ImportItem().Matches(text).Select(m => m.Groups["ns"].Value)).Distinct(StringComparer.Ordinal)];
            }

            return ImplicitUsingsOn().IsMatch(File.ReadAllText(projectPath)) ? ImplicitDefaults : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    ///  The namespaces of the <c>global using N;</c> directives in the project's C# files: <paramref name="compiled"/>,
    ///  the files its evaluation compiles, when known; else the files under <paramref name="projectDirectory"/> (bin, obj
    ///  and the folders of other projects left out: obj's generated file repeats the project's items, perhaps from an
    ///  older evaluation). A file is read again only when it changed.
    /// </summary>
    public static IReadOnlyList<string> FromSources(string projectDirectory, IReadOnlyList<string>? compiled = null)
    {
        List<string> usings = [];
        try
        {
            IEnumerable<string> files = compiled is { Count: > 0 }
                ? compiled.Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && File.Exists(f))
                : Directory.EnumerateFiles(projectDirectory, "*.cs", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                    .Where(f => !InBuildFolder(Path.GetRelativePath(projectDirectory, f)) && !InOtherProject(projectDirectory, f));
            foreach (string file in files)
            {
                DateTime stamp = File.GetLastWriteTimeUtc(file);
                if (!s_files.TryGetValue(file, out var cached) || cached.Stamp != stamp)
                {
                    cached = (stamp, Parse(File.ReadAllText(file)));
                    s_files[file] = cached;
                }

                usings.AddRange(cached.Usings.Where(u => !usings.Contains(u)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // What could be read is enough: a name that does not resolve is reported as before.
        }

        return usings;
    }

    /// <summary>The plain namespaces of a file's <c>global using</c> directives (not aliases, not static).</summary>
    public static IReadOnlyList<string> Parse(string text)
        => text.Contains("global using", StringComparison.Ordinal)
            ? [.. GlobalUsing().Matches(text).Select(m => m.Groups["ns"].Value.Replace("global::", "", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal)]
            : [];

    /// <summary>Whether a folder between the file and the project's folder holds another project file (a nested project's sources).</summary>
    private static bool InOtherProject(string projectDirectory, string file)
    {
        string root = Path.GetFullPath(projectDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        for (string? folder = Path.GetDirectoryName(Path.GetFullPath(file)); folder is not null && folder.Length > root.Length; folder = Path.GetDirectoryName(folder))
        {
            if (ProjectFiles.Any(folder))
            {
                return true;
            }
        }

        return false;
    }

    private static bool InBuildFolder(string relative)
    {
        string first = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        return first.Equals("bin", StringComparison.OrdinalIgnoreCase) || first.Equals("obj", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"^[ \t]*global[ \t]+using[ \t]+(?!static\b)(?<ns>(?:global::)?[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*)[ \t]*;", RegexOptions.Multiline)]
    private static partial Regex GlobalUsing();

    [GeneratedRegex(@"<Import\s+Include\s*=\s*""(?<ns>[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*)""", RegexOptions.IgnoreCase)]
    private static partial Regex ImportItem();

    [GeneratedRegex(@"<ImplicitUsings>\s*(?:enable|true)\s*</ImplicitUsings>", RegexOptions.IgnoreCase)]
    private static partial Regex ImplicitUsingsOn();
}
