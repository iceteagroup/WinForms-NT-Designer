// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using WinFormsNT.Design.Analyzers;

namespace WinFormsNT.Designer.Extensibility.Analyzers.Tests;

/// <summary>
///  One design assembly compiled in memory with the analyzer: the source (diagnostics expected where the markup says,
///  <c>{|WFDA002:name|}</c>), against the running .NET, winforms-nt and the designer's API as this test project has
///  them. Its assembly is named <see cref="AssemblyName"/>. Nothing is downloaded.
/// </summary>
internal sealed class DesignAssemblyTest : CSharpAnalyzerTest<DesignAssemblyAnalyzer, DefaultVerifier>
{
    /// <summary>The name of the compiled design assembly (the testing library's).</summary>
    public const string AssemblyName = "TestProject";

    /// <summary>What every test source starts with.</summary>
    public const string Usings = """
        using System;
        using System.Collections.Generic;
        using System.ComponentModel;
        using System.Runtime.InteropServices;
        using System.Windows.Forms;
        using WinFormsNT.Design;

        """;

    private static readonly Lazy<IReadOnlyList<MetadataReference>> s_platform = new(() => [.. PlatformFiles().Select(f => (MetadataReference)MetadataReference.CreateFromFile(f))]);
    private static readonly Lazy<MetadataReference> s_api = new(() => MetadataReference.CreateFromFile(typeof(WinFormsNT.Design.ComponentDesigner).Assembly.Location));

    /// <param name="source">The design assembly's source, after <see cref="Usings"/>.</param>
    /// <param name="level">The value of WinFormsNTDesignerApiLevel, when the project sets it.</param>
    /// <param name="api">False for an assembly that does not reference the designer's API.</param>
    /// <param name="references">Further assemblies it references (a runtime assembly made by <see cref="Compile"/>).</param>
    public DesignAssemblyTest(string source, string? level = null, bool api = true, params MetadataReference[] references)
    {
        TestCode = (api ? Usings : Usings.Replace("using WinFormsNT.Design;", "", StringComparison.Ordinal)) + source;

        // The running framework's own assemblies stand in for the reference assemblies a build would download.
        ReferenceAssemblies = new ReferenceAssemblies("net10.0");
        TestState.AdditionalReferences.AddRange(s_platform.Value);
        if (api)
        {
            TestState.AdditionalReferences.Add(s_api.Value);
        }

        TestState.AdditionalReferences.AddRange(references);
        if (level is not null)
        {
            // What <CompilerVisibleProperty Include="WinFormsNTDesignerApiLevel" /> gives the compiler.
            TestState.AnalyzerConfigFiles.Add(("/.globalconfig", $"is_global = true\n{DesignAssemblyAnalyzer.LevelOption} = {level}\n"));
        }
    }

    /// <summary>The .NET runtime's assemblies, winforms-nt and System.Drawing.Managed.</summary>
    private static IEnumerable<string> PlatformFiles()
    {
        string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        return trusted.Where(f => string.Equals(Path.GetDirectoryName(f), runtime, StringComparison.OrdinalIgnoreCase))
            .Append(typeof(System.Windows.Forms.Control).Assembly.Location)
            .Append(typeof(System.Drawing.Bitmap).Assembly.Location);
    }

    /// <summary>
    ///  Another assembly the design assembly references, compiled from <paramref name="source"/>: the vendor's runtime
    ///  assembly with its controls, or a stand-in for an assembly of a given name. It does not reference the API.
    /// </summary>
    public static MetadataReference Compile(string name, string source = "")
    {
        CSharpCompilation compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(Usings.Replace("using WinFormsNT.Design;", "", StringComparison.Ordinal) + source)],
            s_platform.Value, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using MemoryStream image = new();
        Microsoft.CodeAnalysis.Emit.EmitResult result = compilation.Emit(image);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    /// <summary>A diagnostic without a place in the source (about the assembly, or about a control of another one).</summary>
    public static DiagnosticResult NoLocation(DiagnosticDescriptor descriptor, params object[] arguments) => new DiagnosticResult(descriptor).WithArguments(arguments);
}
