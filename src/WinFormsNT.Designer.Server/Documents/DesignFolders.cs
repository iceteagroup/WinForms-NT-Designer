// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Globalization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  What looking for a design assembly gave: its file (null: none this designer can use), the folder it is in as
///  docs/EXTENDING.md names it (<c>design/2/net10.0</c>; <c>.</c> next to the runtime assembly), the API level of that
///  folder (null when the folder has none) and the levels of the package that hold the assembly but are above the
///  running designer's, which were passed over.
/// </summary>
internal sealed record DesignAssemblyLocation(string AssemblyName, string? Path, string? Folder, int? Level, IReadOnlyList<int> LevelsAbove);

/// <summary>
///  Where a design assembly is looked for (docs/EXTENDING.md, "Where the designer finds design assemblies"):
///  next to the runtime assembly, then in the package of the runtime assembly, <c>design/&lt;level&gt;/&lt;tfm&gt;/</c> and
///  <c>design/&lt;level&gt;/</c> for the highest API level not above the running designer's that holds the assembly, then
///  <c>design/&lt;tfm&gt;/</c> and <c>design/</c>. A level is a folder named by an integer from 1, written plainly
///  (<c>2</c>, not <c>02</c>): the integer of <c>DesignerApi.Level</c>, not an assembly version.
/// </summary>
internal static class DesignFolders
{
    /// <summary>
    ///  The design assembly <paramref name="assemblyName"/> for a runtime assembly found in
    ///  <paramref name="runtimeDirectories"/> (where it was loaded from, and its folder in its package), for a designer of
    ///  API level <paramref name="apiLevel"/>. Its <see cref="DesignAssemblyLocation.Path"/> is null when there is none
    ///  the designer can use.
    /// </summary>
    public static DesignAssemblyLocation Find(IEnumerable<string> runtimeDirectories, string assemblyName, int apiLevel)
    {
        string file = assemblyName + ".dll";
        List<int> passedOver = [];
        foreach (string directory in runtimeDirectories)
        {
            string beside = Path.Combine(directory, file);
            if (File.Exists(beside))
            {
                return new DesignAssemblyLocation(assemblyName, beside, ".", null, []);
            }

            // A package: <package>/lib/<tfm>/Runtime.dll, and <package>/design/[<level>/][<tfm>/]Runtime.Design.dll.
            if (Directory.GetParent(directory) is not { Name: "lib" } lib || lib.Parent is not { } package)
            {
                continue;
            }

            string design = Path.Combine(package.FullName, "design");
            string tfm = Path.GetFileName(directory);
            List<int> above = [];
            DesignAssemblyLocation? found = null;
            foreach (int level in Levels(design))
            {
                string[] folders = [Path.Combine(level.ToString(CultureInfo.InvariantCulture), tfm), level.ToString(CultureInfo.InvariantCulture)];
                if (folders.FirstOrDefault(f => File.Exists(Path.Combine(design, f, file))) is not { } folder)
                {
                    continue;
                }

                if (level > apiLevel)
                {
                    above.Add(level);
                }
                else
                {
                    // Levels come highest first: this is the highest one not above the designer's.
                    found = new DesignAssemblyLocation(assemblyName, Path.Combine(design, folder, file), Name(folder), level, above);
                    break;
                }
            }

            found ??= new[] { tfm, "" }.Where(f => File.Exists(Path.Combine(design, f, file)))
                .Select(f => new DesignAssemblyLocation(assemblyName, Path.Combine(design, f, file), Name(f), null, above)).FirstOrDefault();
            if (found is not null)
            {
                return found;
            }

            passedOver.AddRange(above);
        }

        return new DesignAssemblyLocation(assemblyName, null, null, null, passedOver);

        static string Name(string folder) => folder.Length == 0 ? "design" : "design/" + folder.Replace(Path.DirectorySeparatorChar, '/');
    }

    /// <summary>The API levels a package's design folder has folders for, highest first.</summary>
    private static List<int> Levels(string design)
    {
        List<int> levels = [];
        if (!Directory.Exists(design))
        {
            return levels;
        }

        foreach (string directory in Directory.EnumerateDirectories(design))
        {
            string name = Path.GetFileName(directory);
            if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int level) && level >= 1 && level.ToString(CultureInfo.InvariantCulture) == name)
            {
                levels.Add(level);
            }
        }

        levels.Sort((a, b) => b.CompareTo(a));
        return levels;
    }
}
