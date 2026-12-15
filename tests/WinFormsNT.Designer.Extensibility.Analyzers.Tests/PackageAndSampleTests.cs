// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Diagnostics;
using System.IO.Compression;
using WinFormsNT.Design.Analyzers;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Extensibility.Analyzers.Tests;

/// <summary>
///  The analyzer where a vendor meets it: in the IceTeaGroup.WinForms-NT.Designer.Extensibility package, and in
///  a build of the sample's design assembly, which it has nothing to say about.
/// </summary>
public sealed class PackageAndSampleTests
{
    /// <summary>The configuration this test assembly was built in (bin/&lt;configuration&gt;/net10.0).</summary>
    private static string Configuration => new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;

    [Fact]
    public void TheApiPackage_BringsTheAnalyzer_ToAProjectThatReferencesIt()
    {
        string feed = Directory.CreateTempSubdirectory("designer-api-feed-").FullName;
        string consumer = Directory.CreateTempSubdirectory("designer-api-consumer-").FullName;

        // A version of its own (a prerelease one, as its dependencies are), so the NuGet cache never has an older build.
        string version = "0.1.0-t" + DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            // The API and the analyzer are built (this project references both): packing packs what is there.
            string project = Path.Combine(SampleProject.RepoRoot, "src", "WinFormsNT.Designer.Extensibility", "WinFormsNT.Designer.Extensibility.csproj");
            (int exitCode, string log) = DotNet(SampleProject.RepoRoot, "pack", project, "-c", Configuration, "--no-build", "-o", feed, $"-p:Version={version}");
            Assert.True(exitCode == 0, log);

            using (ZipArchive package = ZipFile.OpenRead(Directory.EnumerateFiles(feed, "IceTeaGroup.WinForms-NT.Designer.Extensibility.*.nupkg").Single()))
            {
                string[] entries = [.. package.Entries.Select(e => e.FullName)];

                // analyzers/dotnet/cs is where NuGet looks for a C# analyzer; build/<package id>.props is imported by the
                // referencing project and shows the analyzer the WinFormsNTDesignerApiLevel property.
                Assert.Contains("analyzers/dotnet/cs/WinFormsNT.Designer.Extensibility.Analyzers.dll", entries);
                Assert.Contains("build/IceTeaGroup.WinForms-NT.Designer.Extensibility.props", entries);
                Assert.Contains("lib/net10.0/WinFormsNT.Designer.Extensibility.dll", entries);

                // The analyzer is no dependency of the package and not part of the API's lib folder.
                using StreamReader nuspec = new(package.Entries.Single(e => e.FullName.EndsWith(".nuspec", StringComparison.Ordinal)).Open());
                string metadata = nuspec.ReadToEnd();
                Assert.DoesNotContain("WinFormsNT.Designer.Extensibility.Analyzers", metadata, StringComparison.Ordinal);

                // Nor is winforms-nt: the design assembly gets it from its control's reference.
                Assert.DoesNotContain("<dependency ", metadata, StringComparison.Ordinal);
                Assert.DoesNotContain(entries, e => e.StartsWith("lib/", StringComparison.Ordinal) && e.Contains("Analyzers", StringComparison.Ordinal));
            }

            // A vendor's design assembly outside this repository, with a package reference and nothing else of the
            // designer: the analyzer runs in its build and reads the level from the project (the props file's doing).
            File.WriteAllText(Path.Combine(consumer, "NuGet.config"), $"""
                <?xml version="1.0" encoding="utf-8"?>
                <configuration>
                  <packageSources>
                    <clear />
                    <add key="winforms-nt" value="{Path.Combine(SampleProject.RepoRoot, "packages")}" />
                    <add key="designer-api" value="{feed}" />
                    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
                  </packageSources>
                  <packageSourceMapping>
                    <packageSource key="winforms-nt">
                      <package pattern="WinFormsNT" />
                      <package pattern="Managed.System.Drawing" />
                    </packageSource>
                    <packageSource key="designer-api">
                      <package pattern="IceTeaGroup.WinForms-NT.Designer.Extensibility" />
                    </packageSource>
                    <packageSource key="nuget.org">
                      <package pattern="*" />
                    </packageSource>
                  </packageSourceMapping>
                </configuration>
                """);
            File.WriteAllText(Path.Combine(consumer, "Vendor.Design.csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <WinFormsNTDesignerApiLevel>1</WinFormsNTDesignerApiLevel>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="IceTeaGroup.WinForms-NT.Designer.Extensibility" Version="{version}" />
                    <PackageReference Include="WinFormsNT" Version="*-*" />
                    <PackageReference Include="System.Drawing.Common" Version="10.0.0" ExcludeAssets="compile" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(consumer, "DialDesigner.cs"), """
                using System.Collections.Generic;
                using WinFormsNT.Design;

                namespace Vendor.Design;

                public class DialDesigner : ControlDesigner
                {
                    public override IReadOnlyList<InputAdorner> InputAdorners => [];
                }
                """);

            (exitCode, log) = DotNet(consumer, "build", "Vendor.Design.csproj", "-c", "Release");
            Assert.True(exitCode == 0, log);
            Assert.Contains("warning WFDA005: 'ControlDesigner.InputAdorners' is of API level 2, above level 1", log, StringComparison.Ordinal);
            Assert.DoesNotContain("WFDA006", log, StringComparison.Ordinal);

            // The property's other values reach it too: its own level, and one that is none.
            (exitCode, log) = DotNet(consumer, "build", "Vendor.Design.csproj", "-c", "Release", "--no-restore", "-p:WinFormsNTDesignerApiLevel=2", "-warnaserror");
            Assert.True(exitCode == 0, log);
            Assert.DoesNotContain("WFDA", log, StringComparison.Ordinal);

            (exitCode, log) = DotNet(consumer, "build", "Vendor.Design.csproj", "-c", "Release", "--no-restore", "-p:WinFormsNTDesignerApiLevel=02");
            Assert.True(exitCode == 0, log);
            Assert.Contains("warning WFDA006: WinFormsNTDesignerApiLevel is '02'", log, StringComparison.Ordinal);
            Assert.DoesNotContain("WFDA005", log, StringComparison.Ordinal);
        }
        finally
        {
            // The package of this run only: what restore put in the user's package folder for it.
            string packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } set ? set
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
            foreach (string folder in (string[])[feed, consumer, Path.Combine(packages, "winformsnt.designer.api", version)])
            {
                try
                {
                    if (Directory.Exists(folder))
                    {
                        Directory.Delete(folder, recursive: true);
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    [Fact]
    public void TheSample_BuildsWithoutWarnings_AndIsReportedOnAtLevelOne()
    {
        using SampleProject sample = SampleProject.Copy("ThirdPartyControl", Path.Combine("Vendor.Gauges.Design", "Vendor.Gauges.Design.csproj"),
            typeof(WinFormsNT.Design.ComponentDesigner).Assembly.Location,
            properties: new Dictionary<string, string> { ["WinFormsNTDesignerAnalyzersPath"] = typeof(DesignAssemblyAnalyzer).Assembly.Location });

        // As the sample is (it says level 2, the level of the folder it is packed in): any warning fails the build.
        (int exitCode, string log) = DotNet(sample.Directory, "build", sample.ProjectPath, "-c", "Release", "-warnaserror");
        Assert.True(exitCode == 0, log);
        Assert.DoesNotContain("WFDA", log, StringComparison.Ordinal);

        // The same source said to target level 1: the analyzer runs in that build, and names the dial's input adorners.
        (exitCode, log) = DotNet(sample.Directory, "build", sample.ProjectPath, "-c", "Release", "--no-restore", "-p:WinFormsNTDesignerApiLevel=1");
        Assert.True(exitCode == 0, log);
        Assert.Contains("warning WFDA005: 'ControlDesigner.InputAdorners' is of API level 2, above level 1", log, StringComparison.Ordinal);
        Assert.Contains("DialDesigner.cs", log, StringComparison.Ordinal);
        Assert.DoesNotContain("WFDA001", log, StringComparison.Ordinal);
        Assert.DoesNotContain("WFDA002", log, StringComparison.Ordinal);
        Assert.DoesNotContain("WFDA003", log, StringComparison.Ordinal);
        Assert.DoesNotContain("WFDA004", log, StringComparison.Ordinal);
    }

    private static (int ExitCode, string Log) DotNet(string directory, params string[] arguments)
    {
        ProcessStartInfo start = new("dotnet") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        // As the designer runs dotnet: no build servers that outlive the test and hold its folders.
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        start.Environment["UseSharedCompilation"] = "false";
        using Process process = Process.Start(start)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        if (!process.WaitForExit(TimeSpan.FromMinutes(5)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"dotnet {string.Join(' ', arguments)} did not end.\n{output}");
        }

        return (process.ExitCode, output + error.GetAwaiter().GetResult());
    }
}
