// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace WinFormsNT.Designer.Tests.Shared;

/// <summary>
///  A copy of a project of samples/ in a temporary folder, set up like a user's project outside this repository: its
///  own NuGet.config (this repository's packages/ folder and nuget.org) and the winforms-nt versions of Versions.props.
///  Tests edit and rebuild it freely.
/// </summary>
internal sealed partial class SampleProject : IDisposable
{
    private SampleProject(string directory, string project)
    {
        Directory = directory;
        ProjectPath = Path.Combine(directory, project);
    }

    public string Directory { get; }

    public string ProjectPath { get; }

    public static string RepoRoot { get; } = FindRepoRoot();

    [GeneratedRegex(@"FillColor => Color\.FromArgb\([^)]*\);")]
    private static partial Regex FillColorLine();

    public static SampleProject CopyCustomControls() => Copy("CustomControls");

    /// <summary>
    ///  Copies samples/<paramref name="name"/> (projects, sources and resources, in their folders) and opens
    ///  <paramref name="project"/> (default: <paramref name="name"/>.csproj). <paramref name="designerApi"/> is the path
    ///  of the designer's API assembly, for samples with design assemblies. <paramref name="feed"/> is a local package
    ///  source for packages named <c>Vendor.*</c> (samples packed by the test), <paramref name="properties"/> MSBuild
    ///  properties for every project of the copy.
    /// </summary>
    public static SampleProject Copy(string name, string? project = null, string? designerApi = null, string? feed = null, IReadOnlyDictionary<string, string>? properties = null)
    {
        string source = Path.Combine(RepoRoot, "samples", name);
        string target = System.IO.Directory.CreateTempSubdirectory("designer-sample-").FullName;
        string[] extensions = [".cs", ".csproj", ".vb", ".vbproj", ".resx", ".settings", ".bmp", ".png"];
        foreach (string file in System.IO.Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Where(f => extensions.Contains(Path.GetExtension(f), StringComparer.Ordinal)))
        {
            string relative = Path.GetRelativePath(source, file);
            if (relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            {
                continue;
            }

            string destination = Path.Combine(target, relative);
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }

        string packages = Path.Combine(RepoRoot, "packages");
        File.WriteAllText(Path.Combine(target, "NuGet.config"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="winforms-nt" value="{packages}" />
                <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
                {(feed is null ? "" : $"<add key=\"vendor\" value=\"{feed}\" />")}
              </packageSources>
              <packageSourceMapping>
                <packageSource key="winforms-nt">
                  <package pattern="WinFormsNT" />
                  <package pattern="WinFormsNT.*" />
                  <package pattern="Managed.System.Drawing" />
                </packageSource>
                <packageSource key="nuget.org">
                  <package pattern="*" />
                </packageSource>
                {(feed is null ? "" : "<packageSource key=\"vendor\"><package pattern=\"Vendor.*\" /></packageSource>")}
              </packageSourceMapping>
            </configuration>
            """);
        File.WriteAllText(Path.Combine(target, "Directory.Build.props"), $"""
            <Project>
              <Import Project="{Path.Combine(RepoRoot, "Versions.props")}" />
              <PropertyGroup>
                <WinFormsNTDesignerApiPath>{designerApi}</WinFormsNTDesignerApiPath>
                {string.Concat((properties ?? new Dictionary<string, string>()).Select(p => $"<{p.Key}>{p.Value}</{p.Key}>"))}
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(target, "Directory.Packages.props"), """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
              </PropertyGroup>
            </Project>
            """);
        // A VB sample's project is its .vbproj.
        return new SampleProject(target, project ?? (File.Exists(Path.Combine(source, name + ".vbproj")) ? name + ".vbproj" : name + ".csproj"));
    }

    private static readonly ConcurrentDictionary<string, Lazy<SampleProject>> s_built = new(StringComparer.Ordinal);

    /// <summary>
    ///  A copy of samples/<paramref name="name"/> as <see cref="Copy"/> makes it, with the output of a build: one build per
    ///  test run, copied with its files' times, so a server opening the copy loads that output instead of building the
    ///  project again (the output is newer than every source). A test that edits a source still gets a build.
    /// </summary>
    public static SampleProject CopyBuilt(string name)
    {
        SampleProject built = s_built.GetOrAdd(name, n => new Lazy<SampleProject>(() => Build(n))).Value;
        string target = System.IO.Directory.CreateTempSubdirectory("designer-sample-").FullName;
        foreach (string file in System.IO.Directory.EnumerateFiles(built.Directory, "*", SearchOption.AllDirectories))
        {
            string destination = Path.Combine(target, Path.GetRelativePath(built.Directory, file));
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
            File.SetLastWriteTimeUtc(destination, File.GetLastWriteTimeUtc(file));
        }

        return new SampleProject(target, Path.GetFileName(built.ProjectPath));
    }

    /// <summary>Copies samples/<paramref name="name"/> and builds it as the designer does (Debug), for <see cref="CopyBuilt"/>.</summary>
    private static SampleProject Build(string name)
    {
        SampleProject sample = Copy(name);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => sample.Dispose();
        ProcessStartInfo start = new("dotnet") { WorkingDirectory = sample.Directory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in new[] { "build", sample.ProjectPath, "-c", "Debug", "-nologo", "-v:q" })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        start.Environment["UseSharedCompilation"] = "false";
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"The build of samples/{name} failed:\n{output.Result}{error.Result}");
        }

        return sample;
    }

    /// <summary>Changes the gauge's fill color in the source (the next build changes the rendering).</summary>
    public void SetFillColor(int r, int g, int b)
    {
        string path = Path.Combine(Directory, "GaugeStyle.cs");
        string source = File.ReadAllText(path);
        string replaced = FillColorLine().Replace(source, string.Create(CultureInfo.InvariantCulture, $"FillColor => Color.FromArgb(0x{r:X2}, 0x{g:X2}, 0x{b:X2});"));
        if (replaced == source)
        {
            throw new InvalidOperationException("GaugeStyle.FillColor was not found in the sample.");
        }

        File.WriteAllText(path, replaced);
    }

    /// <summary>Breaks the build (a compile error at a known place).</summary>
    public void BreakBuild() => File.WriteAllText(Path.Combine(Directory, "Broken.cs"), "namespace CustomControls;\n\ninternal static class Broken\n{\n    public static int Value => Missing.Value;\n}\n");

    public void FixBuild() => File.Delete(Path.Combine(Directory, "Broken.cs"));

    public void Dispose()
    {
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string FindRepoRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WinFormsNT.Designer.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}
