// Which projects the extension claims: winforms-nt projects only, never a stock
// Windows Forms project. Plain Node: npm run test:unit.
import * as assert from "node:assert";
import { mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { findDotNet, isWinFormsNTForm, isWinFormsNTProject } from "../../server";

describe("winforms-nt projects", () => {
  let folder = "";
  beforeEach(() => {
    folder = mkdtempSync(join(tmpdir(), "kind-"));
  });
  afterEach(() => rmSync(folder, { recursive: true, force: true }));

  const project = (name: string, text: string) => {
    const file = join(folder, name);
    writeFileSync(file, text);
    return file;
  };

  it("a package or the SDK makes one; UseWindowsForms never does", () => {
    assert.strictEqual(isWinFormsNTProject(project("a.csproj", '<Project><ItemGroup><PackageReference Include="WinFormsNT" /></ItemGroup></Project>')), true);
    assert.strictEqual(isWinFormsNTProject(project("b.csproj", '<Project Sdk="WinForms-NT/1.0.0"></Project>')), true);
    assert.strictEqual(isWinFormsNTProject(project("e.csproj", '<Project Sdk="IceTeaGroup.WinForms-NT/1.0.0"></Project>')), true);
    assert.strictEqual(isWinFormsNTProject(project("f.csproj", '<Project><ItemGroup><PackageReference Include="IceTeaGroup.WinForms-NT" /></ItemGroup></Project>')), true);
    assert.strictEqual(isWinFormsNTProject(project("c.csproj", "<Project><PropertyGroup><UseWindowsForms>true</UseWindowsForms></PropertyGroup></Project>")), false);
    assert.strictEqual(isWinFormsNTProject(project("d.csproj", '<Project Sdk="Microsoft.NET.Sdk"></Project>')), false);
  });

  it("a form of a stock Windows Forms project is not offered", () => {
    project("App.csproj", "<Project><PropertyGroup><UseWindowsForms>true</UseWindowsForms></PropertyGroup></Project>");
    writeFileSync(join(folder, "Form1.cs"), "partial class Form1 : Form { }");
    writeFileSync(join(folder, "Form1.Designer.cs"), "partial class Form1 { void InitializeComponent() { } }");
    assert.strictEqual(isWinFormsNTForm(join(folder, "Form1.cs")), false);
  });
});

describe("findDotNet", () => {
  it("finds dotnet outside the PATH, in the default installation folders", () => {
    const env = { PATH: "/usr/bin:/opt/tools", HOME: "/home/u" };
    assert.strictEqual(findDotNet(env, "linux", (f) => f === join("/opt/tools", "dotnet") || f === "/usr/share/dotnet/dotnet"), join("/opt/tools", "dotnet"));
    assert.strictEqual(findDotNet(env, "darwin", (f) => f === join("/usr/local/share/dotnet", "dotnet")), join("/usr/local/share/dotnet", "dotnet"));
    assert.strictEqual(findDotNet(env, "linux", (f) => f === join("/home/u", ".dotnet", "dotnet")), join("/home/u", ".dotnet", "dotnet"));
    assert.strictEqual(findDotNet({ DOTNET_ROOT: "/r" }, "linux", () => true), join("/r", "dotnet"));
    assert.strictEqual(findDotNet(env, "linux", () => false), null);
  });
});
