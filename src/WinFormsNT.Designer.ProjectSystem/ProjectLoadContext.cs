// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WinFormsNT.Designer.ProjectSystem;

/// <summary>
///  One generation of the user's project, loaded in a collectible <see cref="AssemblyLoadContext"/>.
///  <list type="bullet">
///   <item>Assemblies the designer server itself can load (winforms-nt, System.Drawing.Managed, the framework, the
///   designer) resolve to the server's copies, so a user's control is a <c>System.Windows.Forms.Control</c> of the
///   server's winforms-nt.</item>
///   <item>The project's own output is copied to a shadow folder first and loaded from there: the IDE can rebuild
///   while the designer has the old generation loaded (no locked files).</item>
///   <item>Package dependencies are found through the project's deps.json in the NuGet package folder.</item>
///   <item>A .NET Framework build (net48) has no deps.json: its packages are read from project.assets.json, and each
///   package assembly is loaded from the package's .NET build (lib/net10.0, ..., lib/netstandard2.1) rather than the
///   .NET Framework copy in the output, which may define again types .NET has (Microsoft.Bcl.AsyncInterfaces). Its
///   references to the framework (mscorlib, System, System.Drawing 4.0.0.0) resolve to .NET's facades, and the ones to
///   winforms-nt (System.Windows.Forms 10.0.0.0) to the server's winforms-nt, whatever its assembly version.</item>
///  </list>
/// </summary>
public sealed class ProjectLoadContext : AssemblyLoadContext
{
    private readonly Dictionary<string, string> _packageAssets = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Where each assembly of the deps file comes from, by assembly name.</summary>
    private readonly Dictionary<string, AssemblyOrigin> _origins = new(StringComparer.OrdinalIgnoreCase);

    private ProjectLoadContext(int generation, ProjectOutputs outputs, string shadowDirectory)
        : base($"Project {outputs.AssemblyName} #{generation}", isCollectible: true)
    {
        Generation = generation;
        Outputs = outputs;
        ShadowDirectory = shadowDirectory;
    }

    public int Generation { get; }

    public ProjectOutputs Outputs { get; }

    /// <summary>The copy of the project's output this generation loads from.</summary>
    public string ShadowDirectory { get; }

    /// <summary>
    ///  The project's main assembly. It is looked up rather than kept in a field: the runtime holds a collectible
    ///  context strongly while its assemblies are alive, so a context that references its own assembly never unloads.
    /// </summary>
    public Assembly MainAssembly => Assemblies.First(a => string.Equals(a.GetName().Name, Outputs.AssemblyName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Copies the outputs to <paramref name="shadowRoot"/>/&lt;generation&gt; and loads the main assembly.</summary>
    public static ProjectLoadContext Create(int generation, ProjectOutputs outputs, string shadowRoot)
    {
        string shadow = Path.Combine(shadowRoot, generation.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (Directory.Exists(shadow))
        {
            Directory.Delete(shadow, recursive: true);
        }

        CopyDirectory(outputs.TargetDirectory, shadow);
        ProjectLoadContext context = new(generation, outputs, shadow);
        if (outputs.IsNetFramework)
        {
            context.ReadAssetsFile();
        }
        else
        {
            context.ReadDepsFile();
        }

        context.LoadFromAssemblyPath(Path.Combine(shadow, Path.GetFileName(outputs.TargetPath)));
        return context;
    }

    /// <summary>
    ///  The project's own assemblies: the main one and, transitively, the references it brings itself (project
    ///  references and packages, loaded in this context), not the ones shared with the server (winforms-nt, the
    ///  framework). Forms use their types, and the toolbox lists them.
    /// </summary>
    public IReadOnlyList<Assembly> ProjectAssemblies()
    {
        List<Assembly> result = [];
        Queue<Assembly> pending = new([MainAssembly]);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase) { MainAssembly.GetName().Name! };
        while (pending.TryDequeue(out Assembly? assembly))
        {
            result.Add(assembly);
            foreach (AssemblyName reference in assembly.GetReferencedAssemblies())
            {
                if (!seen.Add(reference.Name!))
                {
                    continue;
                }

                Assembly? loaded;
                try
                {
                    loaded = LoadFromAssemblyName(reference);
                }
                catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException)
                {
                    continue;
                }

                if (GetLoadContext(loaded) == this)
                {
                    pending.Enqueue(loaded);
                }
            }
        }

        return result;
    }

    /// <summary>The file of a package's assembly (in the NuGet package folder), or null when no package brings it.</summary>
    public string? PackageAsset(string assemblyName) => _packageAssets.GetValueOrDefault(assemblyName);

    /// <summary>The project's exported types, or the ones that loaded when some dependency is missing.</summary>
    public IReadOnlyList<Type> ExportedTypes()
    {
        try
        {
            return MainAssembly.GetExportedTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return [.. ex.Types.OfType<Type>()];
        }
    }

    protected override Assembly? Load(AssemblyName name)
    {
        // Shared with the server: the server's copy wins (one System.Windows.Forms in the process).
        if (LoadShared(name) is { } shared)
        {
            return shared;
        }

        string local = Path.Combine(ShadowDirectory, name.Name + ".dll");
        string? asset = name.Name is not null && _packageAssets.TryGetValue(name.Name, out string? file) && File.Exists(file) ? file : null;

        // .NET Framework: a package's .NET build before the output's .NET Framework copy.
        if (Outputs.IsNetFramework && asset is not null)
        {
            return LoadFromAssemblyPath(asset);
        }

        if (File.Exists(local))
        {
            return LoadFromAssemblyPath(local);
        }

        return asset is not null ? LoadFromAssemblyPath(asset) : null;
    }

    /// <summary>
    ///  The server's copy of an assembly, or null when the server has none. A .NET Framework build references
    ///  versions .NET may not have (System.Windows.Forms 10.0.0.0 against winforms-nt's own assembly version, a package's
    ///  .NET Framework assembly version): for it, an assembly the server has by name is the one, as a binding redirect
    ///  would make it on .NET Framework.
    /// </summary>
    private Assembly? LoadShared(AssemblyName name)
    {
        try
        {
            return Default.LoadFromAssemblyName(name);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (FileLoadException) when (Outputs.IsNetFramework && name.Version is not null)
        {
        }
        catch (FileLoadException)
        {
            return null;
        }

        try
        {
            return Default.LoadFromAssemblyName(new AssemblyName(name.Name!) { CultureName = name.CultureName });
        }
        catch (Exception ex) when (ex is FileNotFoundException or FileLoadException)
        {
            return null;
        }
    }

    /// <summary>Maps assembly names to package files: targets[runtime][library].runtime assets under libraries[library].path.</summary>
    private void ReadDepsFile()
    {
        if (Outputs.DepsFile is not { } depsFile || !File.Exists(depsFile))
        {
            return;
        }

        string? packageRoot = Outputs.NuGetPackageRoot;

        using JsonDocument deps = JsonDocument.Parse(File.ReadAllText(depsFile));
        JsonElement root = deps.RootElement;
        if (!root.TryGetProperty("runtimeTarget", out JsonElement target) || !root.TryGetProperty("targets", out JsonElement targets)
            || !targets.TryGetProperty(target.GetProperty("name").GetString()!, out JsonElement libraries) || !root.TryGetProperty("libraries", out JsonElement info))
        {
            return;
        }

        foreach (JsonProperty library in libraries.EnumerateObject())
        {
            if (!library.Value.TryGetProperty("runtime", out JsonElement runtime) || !info.TryGetProperty(library.Name, out JsonElement libraryInfo))
            {
                continue;
            }

            // "Name/Version", of type "package" or "project": the provenance of the library's assemblies.
            string kind = libraryInfo.TryGetProperty("type", out JsonElement type) ? type.GetString() ?? "" : "";
            int slash = library.Name.LastIndexOf('/');
            AssemblyOrigin origin = new(kind, slash > 0 ? library.Name[..slash] : library.Name, slash > 0 ? library.Name[(slash + 1)..] : "");
            foreach (JsonProperty asset in runtime.EnumerateObject())
            {
                _origins.TryAdd(Path.GetFileNameWithoutExtension(asset.Name), origin);
            }

            if (packageRoot is null || kind != "package" || !libraryInfo.TryGetProperty("path", out JsonElement path))
            {
                continue;
            }

            foreach (JsonProperty asset in runtime.EnumerateObject())
            {
                string file = Path.Combine(packageRoot, path.GetString()!, asset.Name.Replace('/', Path.DirectorySeparatorChar));
                _packageAssets.TryAdd(Path.GetFileNameWithoutExtension(file), file);
            }
        }
    }

    /// <summary>
    ///  For a .NET Framework build: maps assembly names to the .NET build of each package (<see cref="DotNetLibFolder"/>),
    ///  and records where the assemblies come from (packages and project references), from project.assets.json.
    /// </summary>
    private void ReadAssetsFile()
    {
        if (Outputs.ProjectAssetsFile is not { } assetsFile || !File.Exists(assetsFile))
        {
            return;
        }

        using JsonDocument assets = JsonDocument.Parse(File.ReadAllText(assetsFile));
        JsonElement root = assets.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("libraries", out JsonElement libraries) || libraries.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        string? packageRoot = Outputs.NuGetPackageRoot;
        if (packageRoot is null && root.TryGetProperty("packageFolders", out JsonElement folders) && folders.ValueKind == JsonValueKind.Object)
        {
            packageRoot = folders.EnumerateObject().Select(f => f.Name).FirstOrDefault();
        }

        foreach (JsonProperty library in libraries.EnumerateObject())
        {
            string kind = library.Value.TryGetProperty("type", out JsonElement type) ? type.GetString() ?? "" : "";
            int slash = library.Name.LastIndexOf('/');
            string libraryName = slash > 0 ? library.Name[..slash] : library.Name;
            AssemblyOrigin origin = new(kind, libraryName, slash > 0 ? library.Name[(slash + 1)..] : "");
            if (kind == "project")
            {
                // A project reference builds an assembly of the project's name, unless it sets another (not known here).
                _origins.TryAdd(Path.GetFileNameWithoutExtension(libraryName), origin);
                continue;
            }

            if (kind != "package" || !library.Value.TryGetProperty("files", out JsonElement files) || files.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            List<string> paths = [.. files.EnumerateArray().Select(f => f.GetString() ?? "")];
            if (DotNetLibFolder(paths) is not { } folder)
            {
                continue;
            }

            foreach (string path in paths)
            {
                if (!path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) || path.IndexOf('/', folder.Length) >= 0
                    || !path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string assemblyName = Path.GetFileNameWithoutExtension(path);
                _origins.TryAdd(assemblyName, origin);
                if (packageRoot is not null && library.Value.TryGetProperty("path", out JsonElement packagePath) && packagePath.GetString() is { } relative)
                {
                    _packageAssets.TryAdd(assemblyName, Path.Combine(packageRoot, relative, path.Replace('/', Path.DirectorySeparatorChar)));
                }
            }
        }
    }

    /// <summary>
    ///  The lib/ folder of a package (<c>lib/net10.0/</c>, with its slash) whose assemblies the server's .NET loads: the
    ///  highest .NET (5 and later, up to the server's) or .NET Core one, else the highest .NET Standard one; null when the
    ///  package has none, or when the best one is empty (<c>_._</c>: .NET itself has the assemblies).
    /// </summary>
    public static string? DotNetLibFolder(IEnumerable<string> packageFiles)
    {
        string? best = null;
        (int Rank, Version Version) bestKey = (-1, new Version());
        HashSet<string> placeholders = new(StringComparer.OrdinalIgnoreCase);
        foreach (string file in packageFiles)
        {
            string[] parts = file.Split('/');
            if (parts.Length != 3 || !parts[0].Equals("lib", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string folder = $"lib/{parts[1]}/";
            if (parts[2] == "_._")
            {
                placeholders.Add(folder);
            }

            if (FrameworkKey(parts[1]) is { } key && (key.Rank > bestKey.Rank || (key.Rank == bestKey.Rank && key.Version > bestKey.Version)))
            {
                (best, bestKey) = (folder, key);
            }
        }

        return best is null || placeholders.Contains(best) ? null : best;
    }

    /// <summary>How well a lib/ folder's framework suits the server's .NET: 2 for .NET 5 or later and .NET Core, 1 for .NET Standard, null otherwise.</summary>
    private static (int Rank, Version Version)? FrameworkKey(string moniker)
    {
        Match match = Regex.Match(moniker, @"^(?<kind>net|netcoreapp|netstandard)(?<version>\d+\.\d+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        if (!match.Success || !Version.TryParse(match.Groups["version"].Value, out Version? version))
        {
            return null;
        }

        return match.Groups["kind"].Value.ToLowerInvariant() switch
        {
            "netstandard" => (1, version),
            "netcoreapp" => (2, version),
            _ when version.Major >= 5 && version.Major <= Environment.Version.Major => (2, version),
            _ => null,
        };
    }

    /// <summary>Where an assembly of the project comes from (its deps file: a package or a project reference), or null.</summary>
    public AssemblyOrigin? Origin(string assemblyName) => _origins.TryGetValue(assemblyName, out AssemblyOrigin? origin) ? origin : null;

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }

        foreach (string directory in Directory.EnumerateDirectories(source))
        {
            CopyDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
        }
    }
}

/// <summary>The library an assembly comes from: <see cref="Kind"/> is "package" (NuGet) or "project" (a project reference, or the project itself).</summary>
public sealed record AssemblyOrigin(string Kind, string Library, string Version);
