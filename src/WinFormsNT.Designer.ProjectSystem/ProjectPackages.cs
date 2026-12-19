// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

namespace WinFormsNT.Designer.ProjectSystem;

/// <summary>
///  The packages of the project the designer server opens, for the assemblies the server does not ship: winforms-nt
///  and what it brings (System.Drawing.Managed, SDL3-CS, WebView2...) are private to the designer's build and not
///  published (Directory.Build.targets). When the server asks for one of them, it is loaded from the project's restore
///  (obj/project.assets.json, the files in the NuGet package folder), so the designer runs the user's winforms-nt.
///  A server started from its build folder (the tests, development) has its own copies there and never asks.
/// </summary>
public static class ProjectPackages
{
    private static readonly object s_gate = new();
    private static string? s_projectPath;
    private static string? s_framework;
    private static Dictionary<string, string>? s_managed;

    /// <summary>The project whose packages are used, once <see cref="Install"/> ran.</summary>
    public static string? ProjectPath => s_projectPath;

    /// <summary>
    ///  Whether winforms-nt can be loaded: the server has it (its build folder), or the restore of the project
    ///  <see cref="Install"/> was given has the IceTeaGroup.WinForms-NT package. A project without the package (one that
    ///  does not use winforms-nt, or references its source with a ProjectReference) has none to give.
    /// </summary>
    public static bool HasWinFormsNT
    {
        get
        {
            if (File.Exists(Path.Combine(AppContext.BaseDirectory, "System.Windows.Forms.dll")))
            {
                return true;
            }

            if (s_projectPath is null)
            {
                return false;
            }

            Load();
            return s_managed!.ContainsKey("System.Windows.Forms");
        }
    }

    /// <summary>
    ///  Loads the assemblies the server does not have from the packages of
    ///  <paramref name="projectPath"/>, restoring it first when it was never restored. One project per process:
    ///  the first call wins.
    /// </summary>
    public static void Install(string projectPath, string? framework)
    {
        lock (s_gate)
        {
            if (s_projectPath is not null)
            {
                return;
            }

            s_projectPath = Path.GetFullPath(projectPath);
            s_framework = framework;
        }

        AssemblyLoadContext.Default.Resolving += (context, name) => Resolve(context, name);
    }

    private static Assembly? Resolve(AssemblyLoadContext context, AssemblyName name)
    {
        Load();
        return name.Name is not null && s_managed!.TryGetValue(name.Name, out string? file) ? context.LoadFromAssemblyPath(file) : null;
    }

    /// <summary>Reads the project's restore once (restoring the project when it has none).</summary>
    private static void Load()
    {
        if (s_managed is not null)
        {
            return;
        }

        lock (s_gate)
        {
            if (s_managed is not null)
            {
                return;
            }

            Dictionary<string, string> managed = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                string assets = Path.Combine(Path.GetDirectoryName(s_projectPath!)!, "obj", "project.assets.json");
                if (!File.Exists(assets))
                {
                    Task.Run(() => DotNetCli.RunAsync(["restore", s_projectPath!, "-nologo"], Path.GetDirectoryName(s_projectPath!)!, TimeSpan.FromMinutes(5), CancellationToken.None)).GetAwaiter().GetResult();
                }

                if (File.Exists(assets))
                {
                    Read(assets, s_framework, managed);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or TimeoutException)
            {
                // No packages: the load that asked fails with its own error (the project does not reference winforms-nt,
                // or cannot be restored).
            }

            s_managed = managed;
        }
    }

    /// <summary>
    ///  The runtime assemblies of every package of <paramref name="assetsFile"/>'s target
    ///  <paramref name="framework"/> (the one the designer would choose when null), for this operating system and
    ///  processor.
    /// </summary>
    public static void Read(string assetsFile, string? framework, Dictionary<string, string> managed)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(assetsFile));
        JsonElement root = document.RootElement;
        string? packageFolder = root.GetProperty("packageFolders").EnumerateObject().Select(p => p.Name).FirstOrDefault();
        if (packageFolder is null)
        {
            return;
        }

        string[] frameworks = [.. root.GetProperty("targets").EnumerateObject().Select(t => t.Name).Where(n => !n.Contains('/', StringComparison.Ordinal))];
        if (frameworks.Length == 0)
        {
            return;
        }

        string chosen = framework is not null && frameworks.Contains(framework, StringComparer.OrdinalIgnoreCase)
            ? frameworks.First(f => string.Equals(f, framework, StringComparison.OrdinalIgnoreCase))
            : ProjectBuilder.ChooseFramework(frameworks);
        JsonElement libraries = root.GetProperty("libraries");
        string[] rids = RuntimeIdentifiers();
        foreach (JsonProperty library in root.GetProperty("targets").GetProperty(chosen).EnumerateObject())
        {
            if (!library.Value.TryGetProperty("type", out JsonElement type) || type.GetString() != "package"
                || !libraries.TryGetProperty(library.Name, out JsonElement info) || !info.TryGetProperty("path", out JsonElement path))
            {
                continue;
            }

            string folder = Path.GetFullPath(Path.Combine(packageFolder, path.GetString()!));
            if (library.Value.TryGetProperty("runtime", out JsonElement runtime))
            {
                foreach (JsonProperty asset in runtime.EnumerateObject())
                {
                    AddManaged(managed, folder, asset.Name);
                }
            }

            if (library.Value.TryGetProperty("runtimeTargets", out JsonElement targets))
            {
                // The most specific rid first (win-x64 before win), as the host chooses.
                foreach (string rid in rids)
                {
                    foreach (JsonProperty asset in targets.EnumerateObject())
                    {
                        if (asset.Value.TryGetProperty("rid", out JsonElement assetRid) && assetRid.GetString() == rid && asset.Value.TryGetProperty("assetType", out JsonElement kind))
                        {
                            if (kind.GetString() == "runtime")
                            {
                                AddManaged(managed, folder, asset.Name);
                            }
                        }
                    }
                }
            }
        }
    }

    private static void AddManaged(Dictionary<string, string> managed, string folder, string asset)
    {
        // "_._" marks a package that has no assembly for this framework.
        if (asset.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            managed.TryAdd(Path.GetFileNameWithoutExtension(asset), Path.Combine(folder, asset.Replace('/', Path.DirectorySeparatorChar)));
        }
    }

    /// <summary>This machine's runtime identifiers, the most specific first (win-x64, win; osx-arm64, osx; linux-x64, linux, unix).</summary>
    private static string[] RuntimeIdentifiers()
    {
        string os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : OperatingSystem.IsFreeBSD() ? "freebsd" : "linux";
        string arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        return OperatingSystem.IsWindows() ? [$"{os}-{arch}", os, "any"] : [$"{os}-{arch}", os, "unix", "any"];
    }
}
