// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Architecture.Tests;

/// <summary>
///  No .NET Foundation source is copied: such files carry the .NET Foundation
///  license header, so no source file of this repository may contain it.
/// </summary>
public class NoCopiedDesignerCodeTests
{
    // Split so that this file does not match itself.
    private static readonly string[] s_markers =
    [
        "Licensed to the .NET " + "Foundation",
        "The .NET Foundation licenses " + "this file",
    ];

    private static readonly string[] s_sourcePatterns = ["*.cs", "*.ts", "*.tsx", "*.js", "*.kt", "*.resx", "*.xlf"];

    [Fact]
    public void Sources_DoNotContainDotNetFoundationHeaders()
    {
        string[] folders = ["src", "shared", "hosts", "samples", "tests", "tools"];
        string[] files = [.. folders.SelectMany(folder => s_sourcePatterns.SelectMany(pattern => RepoFiles.Enumerate(folder, pattern)))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}", StringComparison.Ordinal))];
        string[] offenders = [.. files
            .Where(f => File.ReadAllText(f) is string text && s_markers.Any(m => text.Contains(m, StringComparison.OrdinalIgnoreCase)))
            .Select(RepoFiles.Relative)];

        Assert.NotEmpty(files);
        Assert.Empty(offenders);
    }
}
