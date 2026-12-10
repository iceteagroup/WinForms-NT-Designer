// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.ProjectSystem.Tests;

/// <summary>
///  the project is built and evaluated in a configuration and, when it has several targets, for one target
///  framework. A small library with two targets (no winforms-nt) is generated in a temporary folder.
/// </summary>
public sealed class ConfigurationTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("designer-multitarget-").FullName;

    public ConfigurationTests()
    {
        File.WriteAllText(Path.Combine(_directory, "Multi.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net8.0;net10.0</TargetFrameworks>
                <Nullable>enable</Nullable>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(_directory, "Widget.cs"), "namespace Multi; public sealed class Widget { }\n");
        // The repository's SDK (global.json), not whatever the machine has newest.
        File.Copy(Path.Combine(SampleProject.RepoRoot, "global.json"), Path.Combine(_directory, "global.json"));
    }

    private string ProjectPath => Path.Combine(_directory, "Multi.csproj");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Theory]
    [InlineData(new[] { "net8.0", "net10.0" }, "net10.0")]
    [InlineData(new[] { "net10.0-windows", "net11.0" }, "net10.0-windows")]
    [InlineData(new[] { "net8.0", "net9.0" }, "net8.0")]
    [InlineData(new[] { "netstandard2.0", "net10.0" }, "net10.0")]
    [InlineData(new[] { "net10.0-android", "net10.0" }, "net10.0")]
    [InlineData(new[] { "net10.0-android", "net10.0-ios" }, "net10.0-android")]
    [InlineData(new[] { "net472", "netcoreapp3.1" }, "net472")]
    [InlineData(new[] { "net48", "net10.0" }, "net10.0")]
    [InlineData(new[] { "net10.0-android", "net48" }, "net48")]
    [InlineData(new[] { "netstandard2.0", "net48", "net472" }, "net48")]
    public void ChooseFramework_TakesTheFirstOfDotNet10OrLater_ThenDotNetFramework(string[] targets, string expected)
        => Assert.Equal(expected, ProjectBuilder.ChooseFramework(targets));

    [Theory]
    [InlineData("net48", true)]
    [InlineData("net472", true)]
    [InlineData("net4.8", true)]
    [InlineData("net35", true)]
    [InlineData("net10.0", false)]
    [InlineData("net5.0", false)]
    [InlineData("netstandard2.0", false)]
    [InlineData("netcoreapp3.1", false)]
    public void IsNetFrameworkMoniker_RecognizesDotNetFrameworkTargets(string target, bool expected)
        => Assert.Equal(expected, ProjectBuilder.IsNetFrameworkMoniker(target));

    [Fact]
    public async Task AMultiTargetedProject_IsBuiltForItsFirstDotNet10Target()
    {
        ProjectBuilder builder = new(ProjectPath);
        BuildOutcome outcome = await builder.BuildAsync();

        Assert.True(outcome.Succeeded, string.Join("\n", outcome.Diagnostics.Select(d => d.Message)));
        Assert.Equal("net10.0", outcome.Outputs!.Framework);
        Assert.Equal("net10.0", builder.Framework);
        Assert.Contains($"{Path.DirectorySeparatorChar}net10.0{Path.DirectorySeparatorChar}", outcome.Outputs.TargetPath, StringComparison.Ordinal);
        Assert.True(File.Exists(outcome.Outputs.TargetPath), outcome.Outputs.TargetPath);
    }

    [Fact]
    public async Task AGivenFramework_AndConfiguration_AreUsed()
    {
        BuildOutcome outcome = await new ProjectBuilder(ProjectPath, "Release", "net8.0").BuildAsync();

        Assert.True(outcome.Succeeded, string.Join("\n", outcome.Diagnostics.Select(d => d.Message)));
        Assert.Equal(("Release", "net8.0"), (outcome.Outputs!.Configuration, outcome.Outputs.Framework));
        string separator = Path.DirectorySeparatorChar.ToString();
        Assert.Contains($"{separator}Release{separator}net8.0{separator}", outcome.Outputs.TargetPath, StringComparison.Ordinal);
        Assert.True(File.Exists(outcome.Outputs.TargetPath), outcome.Outputs.TargetPath);
    }

    [Fact]
    public async Task AFrameworkTheProjectDoesNotTarget_IsNotUsed()
    {
        ProjectBuilder builder = new(ProjectPath, "Debug", "net9.0");

        Assert.Equal("net10.0", await builder.FrameworkAsync());
    }

    [Fact]
    public async Task AFailedEvaluation_IsTriedAgain()
    {
        string good = File.ReadAllText(ProjectPath);
        File.WriteAllText(ProjectPath, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>");
        ProjectBuilder builder = new(ProjectPath);

        Assert.Null(await builder.FrameworkAsync());
        File.WriteAllText(ProjectPath, good);
        Assert.Equal("net10.0", await builder.FrameworkAsync());
    }

    [Fact]
    public async Task ASingleTargetProject_NeedsNoFramework()
    {
        File.WriteAllText(ProjectPath, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """);
        ProjectBuilder builder = new(ProjectPath, "Release");
        BuildOutcome outcome = await builder.BuildAsync();

        Assert.True(outcome.Succeeded, string.Join("\n", outcome.Diagnostics.Select(d => d.Message)));
        Assert.Null(builder.Framework);
        Assert.Null(outcome.Outputs!.Framework);
        Assert.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", outcome.Outputs.TargetPath, StringComparison.Ordinal);
    }
}
