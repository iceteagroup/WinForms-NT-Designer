// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.ProjectSystem;

/// <summary>
///  What the designer needs to know about a built project (from MSBuild properties), and the configuration and target
///  framework it was built for (the framework is null for a project with one target).
/// </summary>
public sealed record ProjectOutputs(string ProjectPath, string AssemblyName, string TargetPath, string TargetDirectory, string? DepsFile, string? NuGetPackageRoot,
    string Configuration = "Debug", string? Framework = null)
{
    /// <summary>The C# files the project compiles (its <c>Compile</c> items, full paths): where its <c>global using</c>s are read.</summary>
    public IReadOnlyList<string> CompileItems { get; init; } = [];

    /// <summary>
    ///  The namespaces the project imports in every file (its <c>Using</c> items: the SDK's implicit usings, among them
    ///  System.Windows.Forms and System.Drawing, and the project's own). Aliases and static usings are left out.
    /// </summary>
    public IReadOnlyList<string> GlobalUsings { get; init; } = [];

    /// <summary>
    ///  The assemblies the project references that the build does not copy to its output (<c>Private</c> false, "Copy
    ///  Local" off) and those they need, full paths: where a type is looked for that is in neither the output nor a package.
    /// </summary>
    public IReadOnlyList<string> UncopiedReferences { get; init; } = [];

    /// <summary>
    ///  The project's <c>RootNamespace</c>: a VB project's files do not write it, and the classes they declare
    ///  are in it. Null when the evaluation has none.
    /// </summary>
    public string? RootNamespace { get; init; }

    /// <summary>The project's <c>LangVersion</c> (null or empty: the SDK's default), which decides the C# the designer may write.</summary>
    public string? LangVersion { get; init; }

    /// <summary>The <c>TargetFramework</c> the outputs were built for (<c>net10.0</c>), also of a project with one target.</summary>
    public string? TargetFramework { get; init; }

    /// <summary>The project's <c>Nullable</c> (<c>enable</c>), or null.</summary>
    public string? Nullable { get; init; }

    /// <summary>Whether the project is a VB one (<c>.vbproj</c>).</summary>
    public bool IsVisualBasic => ProjectPath.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A build: success, diagnostics and the project's outputs (null when the evaluation failed).</summary>
public sealed record BuildOutcome(bool Succeeded, TimeSpan Duration, IReadOnlyList<Diagnostic> Diagnostics, ProjectOutputs? Outputs);

/// <summary>
///  Builds the user's project with <c>dotnet build</c> (the same build the IDE runs, so outputs and incremental state
///  are shared) and reads its outputs with <c>dotnet msbuild -getProperty</c>.
/// </summary>
public sealed partial class ProjectBuilder(string projectPath, string configuration = "Debug", string? framework = null)
{
    public static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(10);

    private readonly string? _requestedFramework = framework;
    private string? _framework;
    private bool _frameworkResolved;

    public string ProjectPath { get; } = Path.GetFullPath(projectPath);

    /// <summary>The configuration the project is built and evaluated in (Debug unless the host says otherwise).</summary>
    public string Configuration { get; } = configuration;

    /// <summary>
    ///  The target framework the project is built for, once <see cref="FrameworkAsync"/> resolved it: for a project
    ///  with several targets, the one given or the one winforms-nt runs on; null for a project with one target.
    /// </summary>
    public string? Framework => _framework;

    /// <summary>
    ///  Resolves the target framework once: for a project with several targets (<c>TargetFrameworks</c>), the one
    ///  given when it is one of them, else <see cref="ChooseFramework"/>'s; null for a project with a single target, which
    ///  needs none (a framework given for it is ignored: building it for another would restore the project for that one).
    ///  An evaluation that fails is not remembered: the next build tries again (the project may be mid-edit).
    /// </summary>
    public async Task<string?> FrameworkAsync(CancellationToken cancellationToken = default)
    {
        if (_frameworkResolved)
        {
            return _framework;
        }

        CliResult result = await DotNetCli.RunAsync(
            ["msbuild", ProjectPath, "-nologo", $"-p:Configuration={Configuration}", "-getProperty:TargetFramework", "-getProperty:TargetFrameworks"],
            Path.GetDirectoryName(ProjectPath)!, TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || result.Output.IndexOf('{', StringComparison.Ordinal) is not (>= 0 and var start))
        {
            return _requestedFramework;
        }

        JsonElement properties;
        try
        {
            using JsonDocument document = JsonDocument.Parse(result.Output[start..]);
            properties = document.RootElement.GetProperty("Properties").Clone();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return _requestedFramework;
        }

        string single = properties.TryGetProperty("TargetFramework", out JsonElement one) ? one.GetString() ?? "" : "";
        string several = properties.TryGetProperty("TargetFrameworks", out JsonElement many) ? many.GetString() ?? "" : "";
        string[] targets = several.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _framework = single.Length > 0 || targets.Length == 0 ? null
            : _requestedFramework is { } requested && targets.Contains(requested, StringComparer.OrdinalIgnoreCase) ? requested
            : ChooseFramework(targets);
        _frameworkResolved = true;
        return _framework;
    }

    /// <summary>
    ///  The target framework a project with several is designed for: the first of .NET 10 or later without a
    ///  platform or for Windows (<c>net10.0</c>, <c>net11.0-windows</c>; winforms-nt targets .NET 10 and the designer
    ///  cannot load an Android or iOS build), else the first of .NET 10 or later, else the first one.
    /// </summary>
    public static string ChooseFramework(IReadOnlyList<string> targets)
    {
        string? anyPlatform = null;
        foreach (string target in targets)
        {
            Match match = Regex.Match(target, @"^net(?<major>\d+)\.\d+(?:-(?<platform>[A-Za-z]+))?", RegexOptions.CultureInvariant);
            if (match.Success && int.Parse(match.Groups["major"].Value, CultureInfo.InvariantCulture) >= 10)
            {
                string platform = match.Groups["platform"].Value;
                if (platform.Length == 0 || platform.Equals("windows", StringComparison.OrdinalIgnoreCase))
                {
                    return target;
                }

                anyPlatform ??= target;
            }
        }

        return anyPlatform ?? targets[0];
    }

    // "path(line,col): error CODE: message [project]" (MSBuild's canonical format).
    [GeneratedRegex(@"^\s*(?<path>.+?)\((?<line>\d+),(?<col>\d+)(?:,\d+,\d+)?\):\s+(?<sev>error|warning)\s+(?<code>[A-Za-z]+\d+)\s*:\s*(?<msg>.*?)(?:\s+\[[^\]]+\])?\s*$")]
    private static partial Regex LocatedDiagnostic();

    // "file : error CODE: message [project]" or "error CODE: message" (no location).
    [GeneratedRegex(@"^\s*(?:(?<path>[^:]+?)\s*:\s*)?(?<sev>error|warning)\s+(?<code>[A-Za-z]+\d+)\s*:\s*(?<msg>.*?)(?:\s+\[[^\]]+\])?\s*$")]
    private static partial Regex PlainDiagnostic();

    // "Name -> C:\path\Name.dll": what MSBuild writes at minimal verbosity when a project's output is in place.
    [GeneratedRegex(@"^\s*(?<name>[^\s:][^:]*?) -> .*\.(?:dll|exe)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex BuiltProject();

    /// <summary>The project a line of build output names as built ("Name -> output"), or null.</summary>
    public static string? BuiltProjectName(string line) => BuiltProject().Match(line) is { Success: true } match ? match.Groups["name"].Value : null;

    /// <summary>
    ///  Builds the project. <paramref name="progress"/> is told where the build is: <see cref="BuildPhase.Evaluating"/>,
    ///  then <see cref="BuildPhase.Building"/>, again with a project's name each time MSBuild reports one built (a
    ///  name, never a line of output). A cancelled <paramref name="cancellationToken"/> ends the build's processes and
    ///  throws <see cref="OperationCanceledException"/>; <see cref="BuildTimeout"/> throws <see cref="TimeoutException"/>.
    /// </summary>
    public async Task<BuildOutcome> BuildAsync(CancellationToken cancellationToken = default, Action<BuildPhase, string?>? progress = null)
    {
        Stopwatch watch = Stopwatch.StartNew();
        string directory = Path.GetDirectoryName(ProjectPath)!;
        progress?.Invoke(BuildPhase.Evaluating, null);
        string? target = await FrameworkAsync(cancellationToken).ConfigureAwait(false);

        // Minimal verbosity: errors and warnings as with quiet, and the "Name -> output" line of each project built.
        List<string> arguments = ["build", ProjectPath, "-c", Configuration, "-nologo", "-v:m", "-tl:off", "-clp:NoSummary;ForceNoAlign"];
        if (target is not null)
        {
            arguments.AddRange(["-f", target]);
        }

        progress?.Invoke(BuildPhase.Building, null);
        Action<string>? onLine = progress is null ? null : line =>
        {
            if (BuiltProjectName(line) is { } name)
            {
                progress(BuildPhase.Building, name);
            }
        };
        CliResult build = await DotNetCli.RunAsync(arguments, directory, BuildTimeout, cancellationToken, onLine).ConfigureAwait(false);
        List<Diagnostic> diagnostics = ParseDiagnostics(build.Output);
        if (build.ExitCode != 0 && !diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "WFD3001", $"dotnet build exited with code {build.ExitCode}.") { Path = ProjectPath });
        }

        ProjectOutputs? outputs = build.ExitCode == 0 ? await EvaluateAsync(cancellationToken).ConfigureAwait(false) : null;
        return new BuildOutcome(build.ExitCode == 0, watch.Elapsed, diagnostics, outputs);
    }

    /// <summary>Reads the outputs of the last build without building (after a build by the IDE).</summary>
    public async Task<ProjectOutputs> EvaluateAsync(CancellationToken cancellationToken = default)
    {
        // A project with several targets is evaluated for the chosen one: its outer build has no TargetPath.
        string? target = await FrameworkAsync(cancellationToken).ConfigureAwait(false);
        List<string> arguments = ["-nologo", $"-p:Configuration={Configuration}",
            "-getProperty:AssemblyName", "-getProperty:TargetPath", "-getProperty:TargetDir",
            "-getProperty:ProjectDepsFilePath", "-getProperty:NuGetPackageRoot", "-getItem:Using", "-getItem:Compile",
            "-getProperty:RootNamespace", "-getProperty:LangVersion", "-getProperty:TargetFramework", "-getProperty:Nullable", "-getItem:Import",
            "-getItem:ReferencePath", "-getItem:ReferenceDependencyPaths"];
        if (target is not null)
        {
            arguments.Add($"-p:TargetFramework={target}");
        }

        // The references' paths come from MSBuild's own resolution, a target (it builds nothing). When it fails (the
        // project is not restored), the evaluation alone still gives the rest.
        JsonElement document = await QueryAsync([.. arguments, "-t:ResolveAssemblyReferences", "-p:BuildProjectReferences=false"], cancellationToken).ConfigureAwait(false)
            ?? await QueryAsync(arguments, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Could not evaluate {ProjectPath}.");
        JsonElement properties = document.GetProperty("Properties");
        string Get(string name) => properties.TryGetProperty(name, out JsonElement value) ? value.GetString() ?? "" : "";
        string? Optional(string name) => Get(name) is { Length: > 0 } value ? value : null;
        return new ProjectOutputs(ProjectPath, Get("AssemblyName"), Get("TargetPath"), Get("TargetDir"), Optional("ProjectDepsFilePath"), Optional("NuGetPackageRoot"), Configuration, target)
        {
            GlobalUsings = GlobalUsings(document),
            CompileItems = CompileItems(document),
            UncopiedReferences = UncopiedReferences(document),
            // Explicitly empty is no namespace; the SDK gives the project's name otherwise (review of PR 61).
            RootNamespace = properties.TryGetProperty("RootNamespace", out JsonElement rootNamespace) ? rootNamespace.GetString() ?? "" : null,
            LangVersion = Optional("LangVersion"),
            TargetFramework = Optional("TargetFramework"),
            Nullable = Optional("Nullable"),
        };
    }

    /// <summary>
    ///  Runs <c>dotnet msbuild</c> with -getProperty and -getItem arguments and reads its result; null when it fails. The
    ///  result goes to a file: a target's warnings are written among the output's lines.
    /// </summary>
    private async Task<JsonElement?> QueryAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        string file = Path.Combine(Path.GetTempPath(), $"winforms-nt-designer-{Guid.NewGuid():N}.json");
        try
        {
            CliResult result = await DotNetCli.RunAsync(["msbuild", ProjectPath, .. arguments, $"-getResultOutputFile:{file}"],
                Path.GetDirectoryName(ProjectPath)!, TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0 || !File.Exists(file))
            {
                return null;
            }

            using JsonDocument document = JsonDocument.Parse(await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false));
            return document.RootElement.Clone();
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>
    ///  The full paths of the resolved references (<c>ReferencePath</c>, then <c>ReferenceDependencyPaths</c>, what they
    ///  need) that are not copied to the output, without the framework's.
    /// </summary>
    public static List<string> UncopiedReferences(JsonElement evaluation)
    {
        List<string> files = [];
        if (!evaluation.TryGetProperty("Items", out JsonElement items))
        {
            return files;
        }

        foreach (string name in (string[])["ReferencePath", "ReferenceDependencyPaths"])
        {
            if (!items.TryGetProperty(name, out JsonElement list) || list.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (JsonElement item in list.EnumerateArray())
            {
                string Metadata(string key) => item.TryGetProperty(key, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
                if (Metadata("FullPath") is { Length: > 0 } full && Metadata("FrameworkReferenceName").Length == 0
                    && !string.Equals(Metadata("CopyLocal"), "true", StringComparison.OrdinalIgnoreCase) && !files.Contains(full))
                {
                    files.Add(full);
                }
            }
        }

        return files;
    }

    /// <summary>The plain namespaces of the evaluation's <c>Using</c> items: no alias, not static.</summary>
    /// <summary>The full paths of the evaluation's <c>Compile</c> items: the C# files the compiler reads.</summary>
    public static List<string> CompileItems(JsonElement evaluation)
    {
        List<string> files = [];
        if (evaluation.TryGetProperty("Items", out JsonElement items) && items.TryGetProperty("Compile", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in list.EnumerateArray())
            {
                if (item.TryGetProperty("FullPath", out JsonElement path) && path.ValueKind == JsonValueKind.String && path.GetString() is { Length: > 0 } full)
                {
                    files.Add(full);
                }
            }
        }

        return files;
    }

    public static List<string> GlobalUsings(JsonElement evaluation)
    {
        List<string> usings = [];
        // A VB project's are its Import items: the VB SDK's defaults (System, Microsoft.VisualBasic, ...) and the
        // project's own; an alias (<c>Import Include="WF = System.Windows.Forms"</c>) is left out.
        if (evaluation.TryGetProperty("Items", out JsonElement imports) && imports.TryGetProperty("Import", out JsonElement importList) && importList.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in importList.EnumerateArray())
            {
                string identity = item.TryGetProperty("Identity", out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() ?? "" : "";
                if (identity.Length > 0 && !identity.Contains('=', StringComparison.Ordinal) && !identity.Contains('<', StringComparison.Ordinal) && !usings.Contains(identity))
                {
                    usings.Add(identity);
                }
            }
        }

        if (evaluation.TryGetProperty("Items", out JsonElement items) && items.TryGetProperty("Using", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in list.EnumerateArray())
            {
                string Metadata(string name) => item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
                string identity = Metadata("Identity").Trim();
                if (identity.Length > 0 && Metadata("Alias").Length == 0 && !string.Equals(Metadata("Static"), "true", StringComparison.OrdinalIgnoreCase) && !usings.Contains(identity))
                {
                    usings.Add(identity);
                }
            }
        }

        return usings;
    }

    /// <summary>MSBuild diagnostics from build output, without duplicates (MSBuild repeats them in summaries).</summary>
    public static List<Diagnostic> ParseDiagnostics(string output)
    {
        List<Diagnostic> diagnostics = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string line in output.Split('\n'))
        {
            Match located = LocatedDiagnostic().Match(line);
            Match match = located.Success ? located : PlainDiagnostic().Match(line);
            if (!match.Success || !seen.Add(line.Trim()))
            {
                continue;
            }

            Diagnostic diagnostic = new(
                match.Groups["sev"].Value == "error" ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning,
                match.Groups["code"].Value,
                match.Groups["msg"].Value);
            if (match.Groups["path"].Success && match.Groups["path"].Value.Trim() is { Length: > 0 } path)
            {
                diagnostic = diagnostic with { Path = path };
            }

            if (located.Success)
            {
                diagnostic = diagnostic with
                {
                    Line = int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture),
                    Column = int.Parse(match.Groups["col"].Value, CultureInfo.InvariantCulture),
                };
            }

            diagnostics.Add(diagnostic);
        }

        return diagnostics;
    }
}
