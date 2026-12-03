// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.ProjectSystem.Tests;

public class DiagnosticParsingTests
{
    [Fact]
    public void LocatedErrorsAndWarnings_AreParsed_WithoutTheProjectSuffix()
    {
        List<Diagnostic> diagnostics = ProjectBuilder.ParseDiagnostics("""
            /src/App/Gauge.cs(26,22): error CS0103: The name 'Mathh' does not exist in the current context [/src/App/App.csproj]
            C:\src\App\Form1.cs(3,1,3,9): warning CS0105: The using directive for 'System' appeared previously [C:\src\App\App.csproj]
            """);

        Assert.Equal(2, diagnostics.Count);
        Assert.Equal(new Diagnostic(DiagnosticSeverity.Error, "CS0103", "The name 'Mathh' does not exist in the current context") { Path = "/src/App/Gauge.cs", Line = 26, Column = 22 }, diagnostics[0]);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostics[1].Severity);
        Assert.Equal(@"C:\src\App\Form1.cs", diagnostics[1].Path);
        Assert.Equal((3, 1), (diagnostics[1].Line, diagnostics[1].Column));
    }

    [Fact]
    public void UnlocatedDiagnostics_AreParsed()
    {
        List<Diagnostic> diagnostics = ProjectBuilder.ParseDiagnostics("""
            /src/App/App.csproj : error NU1101: Unable to find package Nope. [/src/App/App.csproj]
            error MSB1009: Project file does not exist.
            """);

        Assert.Equal(["NU1101", "MSB1009"], diagnostics.Select(d => d.Code));
        Assert.Equal("/src/App/App.csproj", diagnostics[0].Path);
        Assert.Null(diagnostics[1].Path);
        Assert.Null(diagnostics[0].Line);
    }

    [Fact]
    public void RepeatedLines_AreReportedOnce_AndOtherOutputIsIgnored()
    {
        List<Diagnostic> diagnostics = ProjectBuilder.ParseDiagnostics("""
              Determining projects to restore...
            /a.cs(1,1): error CS1002: ; expected [/p.csproj]
            /a.cs(1,1): error CS1002: ; expected [/p.csproj]
            Build FAILED.
            """);

        Assert.Single(diagnostics);
    }
}
