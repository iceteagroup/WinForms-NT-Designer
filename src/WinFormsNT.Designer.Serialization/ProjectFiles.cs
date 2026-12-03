// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Serialization;

/// <summary>
///  The project files the designer knows: C# (<c>.csproj</c>) and VB (<c>.vbproj</c>) ones, and the language of
///  a project's sources.
/// </summary>
public static class ProjectFiles
{
    /// <summary>The project files of a folder (not its subfolders), C# ones first, each kind by name.</summary>
    public static IEnumerable<string> In(string folder)
        => Directory.EnumerateFiles(folder, "*.csproj").Order(StringComparer.OrdinalIgnoreCase)
            .Concat(Directory.EnumerateFiles(folder, "*.vbproj").Order(StringComparer.OrdinalIgnoreCase));

    /// <summary>Whether a folder holds a project file.</summary>
    public static bool Any(string folder) => In(folder).Any();

    /// <summary>Whether <paramref name="path"/> names a project file the designer knows.</summary>
    public static bool IsProject(string? path)
        => path is not null && (path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether <paramref name="path"/> names a VB project file.</summary>
    public static bool IsVisualBasic(string? path) => path is not null && path.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the project in <paramref name="projectDirectory"/> is a VB one: it has a .vbproj and no .csproj.</summary>
    public static bool IsVisualBasicFolder(string projectDirectory)
        => Directory.Exists(projectDirectory) && In(projectDirectory).FirstOrDefault() is { } project && IsVisualBasic(project);

    /// <summary>The source file extension of the project's language: <c>.vb</c> or <c>.cs</c>.</summary>
    public static string SourceExtension(string projectDirectory) => IsVisualBasicFolder(projectDirectory) ? ".vb" : ".cs";
}
