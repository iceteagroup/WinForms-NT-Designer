// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Architecture.Tests;

internal static class RepoFiles
{
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WinFormsNT.Designer.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("WinFormsNT.Designer.slnx not found above " + AppContext.BaseDirectory);
    }

    /// <summary>Files under <paramref name="folder"/> (relative to the root), skipping bin/ and obj/.</summary>
    public static IEnumerable<string> Enumerate(string folder, string pattern)
    {
        string path = Path.Combine(Root, folder);
        if (!Directory.Exists(path))
        {
            return [];
        }

        char sep = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(path, pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}bin{sep}", StringComparison.Ordinal) && !f.Contains($"{sep}obj{sep}", StringComparison.Ordinal));
    }

    public static string Relative(string path) => Path.GetRelativePath(Root, path);
}
