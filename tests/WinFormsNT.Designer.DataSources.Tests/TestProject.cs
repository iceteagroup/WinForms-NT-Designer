// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using WinFormsNT.Designer.ProjectSystem;

namespace WinFormsNT.Designer.DataSources.Tests;

/// <summary>A console project in a temporary folder: data sources are added to it, then it is built and run.</summary>
internal sealed class TestProject : IDisposable
{
    public const string DefaultProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net10.0</TargetFramework>
            <Nullable>enable</Nullable>
            <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
          </PropertyGroup>
        </Project>

        """;

    public TestProject(string project = DefaultProject)
    {
        Directory = System.IO.Directory.CreateTempSubdirectory("designer-data-").FullName;
        ProjectPath = Path.Combine(Directory, "Shop.csproj");
        File.WriteAllText(ProjectPath, project);
    }

    public string Directory { get; }

    public string ProjectPath { get; }

    /// <summary>The helpers built by these tests, kept between runs as the designer keeps its own.</summary>
    public static DataToolHost Tools { get; } = new(Path.Combine(Path.GetTempPath(), "designer-data-tools-tests"));

    public static string Northwind { get; } = Path.Combine(AppContext.BaseDirectory, "northwind.db");

    public TargetProject Target => new(ProjectPath, "Shop", 10, nullable: true);

    public DatabaseClient Client => new(Tools, 10, Directory);

    public string Read(string file) => File.ReadAllText(Path.Combine(Directory, file));

    public void Write(string file, string text) => File.WriteAllText(Path.Combine(Directory, file), text);

    /// <summary>Builds the project and runs it, in a folder that is not its own; returns what it printed.</summary>
    public async Task<string> RunAsync()
    {
        CliResult build = await DotNetCli.RunAsync(["build", ProjectPath, "-nologo", "-v:q"], Directory, TimeSpan.FromMinutes(3), CancellationToken.None);
        Assert.True(build.ExitCode == 0, build.Output);
        CliResult run = await DotNetCli.RunAsync([Path.Combine(Directory, "bin", "Debug", "net10.0", "Shop.dll")], Path.GetTempPath(), TimeSpan.FromMinutes(1), CancellationToken.None);
        Assert.True(run.ExitCode == 0, run.Output);
        return run.Output.ReplaceLineEndings("\n").Trim();
    }

    public void Dispose()
    {
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
