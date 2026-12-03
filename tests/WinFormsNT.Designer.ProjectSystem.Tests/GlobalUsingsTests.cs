// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.ProjectSystem.Tests;

/// <summary>The project's global usings, read from its evaluation's <c>Using</c> items.</summary>
public sealed class GlobalUsingsTests
{
    [Fact]
    public void UsingItems_AreThePlainNamespaces()
    {
        using JsonDocument evaluation = JsonDocument.Parse("""
            {
              "Properties": { "AssemblyName": "App" },
              "Items": {
                "Using": [
                  { "Identity": "System", "FullPath": "/p/System" },
                  { "Identity": "System.Drawing" },
                  { "Identity": "System.Windows.Forms", "Alias": "", "Static": "" },
                  { "Identity": "System.Math", "Static": "true" },
                  { "Identity": "System.Drawing", "Alias": "Drawing" },
                  { "Identity": "System" }
                ]
              }
            }
            """);

        Assert.Equal(["System", "System.Drawing", "System.Windows.Forms"], ProjectBuilder.GlobalUsings(evaluation.RootElement));
    }

    [Fact]
    public void NoItems_NoUsings()
    {
        using JsonDocument evaluation = JsonDocument.Parse("""{ "Properties": { "AssemblyName": "App" } }""");
        Assert.Empty(ProjectBuilder.GlobalUsings(evaluation.RootElement));
    }

    [Fact]
    public void CompileItems_AreTheirFullPaths()
    {
        using JsonDocument evaluation = JsonDocument.Parse("""
            { "Items": { "Compile": [ { "Identity": "Form1.cs", "FullPath": "/p/Form1.cs" }, { "Identity": "x.cs" } ] } }
            """);
        Assert.Equal(["/p/Form1.cs"], ProjectBuilder.CompileItems(evaluation.RootElement));
    }
}
