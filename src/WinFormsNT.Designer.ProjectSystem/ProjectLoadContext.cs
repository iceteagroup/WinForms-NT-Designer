// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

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
///   <item>A reference in neither place (<c>Private</c> false, "Copy Local" off) is loaded from a copy of the file the
///   build referenced, made in the shadow folder when it is first needed.</item>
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
        context.ReadDepsFile();
        context.LoadFromAssemblyPath(Path.Combine(shadow, Path.GetFileName(outputs.TargetPath)));
        return context;
    }

    /// <summary>
    ///  The project's own assemblies: the main one and, transitively, the references it brings itself (project
    ///  references and packages, loaded in this context), not the ones shared with the server (winforms-nt, the
    ///  framework). The settings and data sources look through them; designs and the toolbox use <see cref="DesignAssemblies"/>.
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

    /// <summary>
    ///  The assemblies a design can use, which the toolbox looks through and its items resolve in: <see cref="ProjectAssemblies"/>
    ///  and every other assembly of the project's packages and project references (its deps file), loaded in this
    ///  context. A package whose controls the project's code does not use yet is offered and can be added too. Assemblies
    ///  shared with the server (winforms-nt, the framework) are not among them.
    /// </summary>
    public IReadOnlyList<Assembly> DesignAssemblies()
    {
        List<Assembly> result = [.. ProjectAssemblies()];
        HashSet<string> seen = new(result.Select(a => a.GetName().Name!), StringComparer.OrdinalIgnoreCase);
        foreach (string name in _origins.Keys.Order(StringComparer.OrdinalIgnoreCase))
        {
            if (!seen.Add(name))
            {
                continue;
            }

            try
            {
                Assembly loaded = LoadFromAssemblyName(new AssemblyName(name));
                if (GetLoadContext(loaded) == this)
                {
                    result.Add(loaded);
                }
            }
            catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException or ArgumentException)
            {
                // Not loadable here (a reference assembly, another platform's): it offers nothing.
            }
        }

        return result;
    }

    /// <summary>The names of the assemblies a library of the deps file (a package or a project reference) brings.</summary>
    public IReadOnlyList<string> AssembliesOf(AssemblyOrigin origin)
        => [.. _origins.Where(o => o.Value == origin).Select(o => o.Key).Order(StringComparer.OrdinalIgnoreCase)];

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
        try
        {
            return Default.LoadFromAssemblyName(name);
        }
        catch (FileNotFoundException)
        {
        }
        catch (FileLoadException)
        {
        }

        string local = Path.Combine(ShadowDirectory, name.Name + ".dll");
        if (File.Exists(local))
        {
            return LoadFromAssemblyPath(local);
        }

        if (name.Name is not null && _packageAssets.TryGetValue(name.Name, out string? asset) && File.Exists(asset))
        {
            return LoadFromAssemblyPath(asset);
        }

        return LoadUncopiedReference(name, local);
    }

    /// <summary>
    ///  Loads a reference that the build does not copy to the output, from a copy at <paramref name="local"/>: the IDE
    ///  can rebuild it meanwhile. Null when there is none, or it cannot be loaded (a package's reference assembly).
    /// </summary>
    private Assembly? LoadUncopiedReference(AssemblyName name, string local)
    {
        string? file = Outputs.UncopiedReferences.FirstOrDefault(r => string.Equals(Path.GetFileNameWithoutExtension(r), name.Name, StringComparison.OrdinalIgnoreCase));
        if (file is null || !File.Exists(file))
        {
            return null;
        }

        try
        {
            File.Copy(file, local, overwrite: true);
            return LoadFromAssemblyPath(local);
        }
        catch (Exception ex) when (ex is BadImageFormatException or FileLoadException or IOException or UnauthorizedAccessException)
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
