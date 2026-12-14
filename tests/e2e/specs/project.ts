// A copy of a project of samples/ in a temporary folder, set up like a user's project outside the repository (its own
// NuGet.config with the repository's packages/ folder, the winforms-nt versions of Versions.props). The same setup as
// tests/Shared/SampleProject.cs in the .NET tests.
import { copyFileSync, mkdirSync, mkdtempSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { extname, join } from "node:path";
import { fileURLToPath } from "node:url";

export const repoRoot = fileURLToPath(new URL("../../../", import.meta.url));

export interface SampleProject {
  directory: string;
  projectPath: string;
  dispose(): void;
}

/** Copies samples/<name> (its folders too, without bin and obj); <project> is the project to open (default <name>.csproj). */
export function copySample(name: string, project = `${name}.csproj`): SampleProject {
  const source = join(repoRoot, "samples", name);
  const directory = mkdtempSync(join(tmpdir(), "designer-e2e-"));
  const copy = (from: string, to: string) => {
    for (const entry of readdirSync(from, { withFileTypes: true })) {
      if (entry.isDirectory() && entry.name !== "bin" && entry.name !== "obj") {
        mkdirSync(join(to, entry.name), { recursive: true });
        copy(join(from, entry.name), join(to, entry.name));
      } else if (entry.isFile() && [".cs", ".csproj", ".resx", ".settings", ".bmp"].includes(extname(entry.name))) {
        copyFileSync(join(from, entry.name), join(to, entry.name));
      }
    }
  };
  copy(source, directory);

  writeFileSync(
    join(directory, "NuGet.config"),
    `<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="winforms-nt" value="${join(repoRoot, "packages")}" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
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
  </packageSourceMapping>
</configuration>
`,
  );
  // The designer's API for design assemblies (samples/ThirdPartyControl), as built by the solution.
  const api = join(repoRoot, "src", "WinFormsNT.Designer.Extensibility", "bin", "Release", "net10.0", "WinFormsNT.Designer.Extensibility.dll");
  writeFileSync(
    join(directory, "Directory.Build.props"),
    `<Project>\n  <Import Project="${join(repoRoot, "Versions.props")}" />\n  <PropertyGroup>\n    <WinFormsNTDesignerApiPath>${api}</WinFormsNTDesignerApiPath>\n  </PropertyGroup>\n</Project>\n`,
  );
  writeFileSync(
    join(directory, "Directory.Packages.props"),
    "<Project>\n  <PropertyGroup>\n    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>\n  </PropertyGroup>\n</Project>\n",
  );
  return {
    directory,
    projectPath: join(directory, project),
    dispose: () => rmSync(directory, { recursive: true, force: true }),
  };
}
