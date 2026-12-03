// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>The <c>global using</c>s of a project's own sources.</summary>
public sealed class ProjectUsingsTests
{
    [Fact]
    public void GlobalUsingsOfSources_AreTheCompiledFiles_OrNotThoseOfANestedProject()
    {
        string folder = Directory.CreateTempSubdirectory("usings").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "App.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(folder, "Usings.cs"), "global using App.Shared;\n");
            File.WriteAllText(Path.Combine(folder, "Removed.cs"), "global using App.Removed;\n");
            Directory.CreateDirectory(Path.Combine(folder, "Tool"));
            File.WriteAllText(Path.Combine(folder, "Tool", "Tool.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(folder, "Tool", "Usings.cs"), "global using Tool.Only;\n");

            // Without an evaluation: the folder's files, not the nested project's.
            Assert.Equal(["App.Removed", "App.Shared"], ProjectUsings.FromSources(folder).Order(StringComparer.Ordinal));
            // With one: only the files it compiles.
            Assert.Equal(["App.Shared"], ProjectUsings.FromSources(folder, [Path.Combine(folder, "Usings.cs")]));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
