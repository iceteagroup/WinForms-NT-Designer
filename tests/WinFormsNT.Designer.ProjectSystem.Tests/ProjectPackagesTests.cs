// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.ProjectSystem.Tests;

/// <summary>
///  The designer ships no winforms-nt: the server finds it, and what it brings, in the restore of the project it
///  opens (ProjectPackages). These read a project.assets.json written for the test.
/// </summary>
public sealed class ProjectPackagesTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("designer-assets-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    // The generic rid of this operating system, which every machine of it matches.
    private static string Rid => OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";

    private string Assets()
    {
        string folder = Path.Combine(_directory, "packages").Replace('\\', '/') + "/";
        string rid = Rid;
        string path = Path.Combine(_directory, "project.assets.json");
        File.WriteAllText(path, $$"""
            {
              "version": 3,
              "targets": {
                "net8.0": {
                  "IceTeaGroup.WinForms-NT/1.0.0-preview.3": { "type": "package", "runtime": { "lib/net8.0/System.Windows.Forms.dll": {} } }
                },
                "net10.0": {
                  "IceTeaGroup.WinForms-NT/1.0.0-preview.5": {
                    "type": "package",
                    "runtime": { "lib/net10.0/System.Windows.Forms.dll": {}, "lib/net10.0/System.Windows.Forms.Design.dll": {} }
                  },
                  "IceTeaGroup.SystemDrawing-NT/4.2.1-beta.2": { "type": "package", "runtime": { "lib/net10.0/System.Drawing.Managed.dll": {} } },
                  "ppy.SDL3-CS/2026.1002.1": {
                    "type": "package",
                    "runtime": { "lib/net8.0/SDL3-CS.dll": {} },
                    "runtimeTargets": {
                      "runtimes/{{rid}}/lib/net10.0/SDL3-CS.Platform.dll": { "assetType": "runtime", "rid": "{{rid}}" },
                      "runtimes/other-arm/lib/net10.0/SDL3-CS.Other.dll": { "assetType": "runtime", "rid": "other-arm" },
                      "runtimes/{{rid}}/native/SDL3.dll": { "assetType": "native", "rid": "{{rid}}" }
                    }
                  },
                  "Empty/1.0.0": { "type": "package", "runtime": { "lib/net10.0/_._": {} } },
                  "Library/1.0.0": { "type": "project", "runtime": { "bin/placeholder/Library.dll": {} } }
                }
              },
              "libraries": {
                "IceTeaGroup.WinForms-NT/1.0.0-preview.3": { "type": "package", "path": "iceteagroup.winforms-nt/1.0.0-preview.3" },
                "IceTeaGroup.WinForms-NT/1.0.0-preview.5": { "type": "package", "path": "iceteagroup.winforms-nt/1.0.0-preview.5" },
                "IceTeaGroup.SystemDrawing-NT/4.2.1-beta.2": { "type": "package", "path": "iceteagroup.systemdrawing-nt/4.2.1-beta.2" },
                "ppy.SDL3-CS/2026.1002.1": { "type": "package", "path": "ppy.sdl3-cs/2026.1002.1" },
                "Empty/1.0.0": { "type": "package", "path": "empty/1.0.0" },
                "Library/1.0.0": { "type": "project", "path": "../Library/Library.csproj" }
              },
              "packageFolders": { "{{folder}}": {} }
            }
            """);
        return path;
    }

    private string Package(string relative) => Path.Combine(_directory, "packages", relative.Replace('/', Path.DirectorySeparatorChar));

    [Fact]
    public void ThePackagesAssemblies_AreTheProjectsVersions_InThePackageFolder()
    {
        Dictionary<string, string> managed = new(StringComparer.OrdinalIgnoreCase);
        ProjectPackages.Read(Assets(), framework: null, managed);

        Assert.Equal(Package("iceteagroup.winforms-nt/1.0.0-preview.5/lib/net10.0/System.Windows.Forms.dll"), managed["System.Windows.Forms"]);
        Assert.Equal(Package("iceteagroup.winforms-nt/1.0.0-preview.5/lib/net10.0/System.Windows.Forms.Design.dll"), managed["System.Windows.Forms.Design"]);
        Assert.Equal(Package("iceteagroup.systemdrawing-nt/4.2.1-beta.2/lib/net10.0/System.Drawing.Managed.dll"), managed["System.Drawing.Managed"]);
        Assert.Equal(Package("ppy.sdl3-cs/2026.1002.1/lib/net8.0/SDL3-CS.dll"), managed["SDL3-CS"]);
        // A runtime-specific assembly only for this machine; native libraries are not the server's to load.
        Assert.Equal(Package($"ppy.sdl3-cs/2026.1002.1/runtimes/{Rid}/lib/net10.0/SDL3-CS.Platform.dll"), managed["SDL3-CS.Platform"]);
        // No assembly for a package without one ("_._"), nor for a project reference (the project's own output).
        Assert.Equal(5, managed.Count);
    }

    [Fact]
    public void AGivenFramework_IsTheOneRead()
    {
        Dictionary<string, string> managed = new(StringComparer.OrdinalIgnoreCase);
        ProjectPackages.Read(Assets(), framework: "net8.0", managed);

        Assert.Equal(Package("iceteagroup.winforms-nt/1.0.0-preview.3/lib/net8.0/System.Windows.Forms.dll"), Assert.Single(managed).Value);
    }
}
