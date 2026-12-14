// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

namespace WinFormsNT.Designer.Architecture.Tests;

/// <summary>
///  The vendor analyzer runs in the vendor's compiler, not in the designer: it
///  references nothing of the server or of the designer at all, not even the API whose use it checks, and nothing the
///  compiler does not give it.
/// </summary>
public sealed partial class VendorAnalyzerTests
{
    private const string Analyzers = "WinFormsNT.Designer.Extensibility.Analyzers";

    [GeneratedRegex(@"<ProjectReference\b")]
    private static partial Regex ProjectReference();

    [GeneratedRegex("<PackageReference\\s+Include=\"([^\"]+)\"")]
    private static partial Regex PackageReference();

    [Fact]
    public void TheAnalyzerProject_ReferencesNoProject_AndOnlyTheCompiler()
    {
        string project = File.ReadAllText(Path.Combine(RepoFiles.Root, "src", Analyzers, Analyzers + ".csproj"));
        Assert.DoesNotMatch(ProjectReference(), project);
        Assert.Equal(["Microsoft.CodeAnalysis.CSharp"], PackageReference().Matches(project).Select(m => m.Groups[1].Value));
        Assert.Contains("<TargetFramework>netstandard2.0</TargetFramework>", project, StringComparison.Ordinal);
        Assert.DoesNotContain("ReferencesWinFormsNT", project, StringComparison.Ordinal);
    }

    [Fact]
    public void TheAnalyzerAssembly_ReferencesNothingOfTheDesigner()
    {
        // Read as a file: the assembly is for the compiler's process, and this one has another Roslyn.
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string path = Path.Combine(RepoFiles.Root, "src", Analyzers, "bin", configuration, "netstandard2.0", Analyzers + ".dll");
        using PEReader image = new(File.OpenRead(path));
        MetadataReader metadata = image.GetMetadataReader();
        string[] references = [.. metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))];

        Assert.Contains("Microsoft.CodeAnalysis", references);
        string[] allowed = ["netstandard", "Microsoft.CodeAnalysis", "Microsoft.CodeAnalysis.CSharp", "System.Collections.Immutable", "System.Memory"];
        Assert.Empty(references.Except(allowed));
    }

    [Fact]
    public void NoDesignerProject_ReferencesTheAnalyzer_AsCode()
    {
        // The API project builds it first to pack it, and a test project may read it; none of the designer loads it.
        string[] offenders = [.. RepoFiles.Enumerate("src", "*.csproj")
            .Where(f => Regex.Matches(File.ReadAllText(f), "<ProjectReference[^>]*" + Regex.Escape(Analyzers) + "[^>]*>").Any(m => !m.Value.Contains("ReferenceOutputAssembly=\"false\"", StringComparison.Ordinal)))
            .Select(RepoFiles.Relative)];
        Assert.Empty(offenders);
    }
}
