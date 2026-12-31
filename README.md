<p align="center">
<a href="https://winforms-nt.org/designer"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/banner/banner-dark.svg"><img src="docs/images/banner/banner-light.svg" alt="WinForms-NT Designer: one designer, every IDE, every OS. Visual Studio, VS Code and Rider." width="100%"></picture></a>
</p>

# WinForms-NT Designer

**Downloads (Visual Studio, VS Code, Rider): [winforms-nt.org](https://winforms-nt.org)**

The visual form designer for [WinForms-NT](https://github.com/iceteagroup/WinForms-NT), the Windows Forms that runs on
Windows, macOS, Linux, Android, iOS and in the browser. Open a form in **Visual Studio**, **VS Code** or **Rider**, on
Windows, Linux or macOS, and design it as in Visual Studio's Windows Forms designer: the designer writes the same
`InitializeComponent` code, in C# or Visual Basic.

![The designer in Visual Studio: the toolbox, the form, the outline and the property grid](docs/images/visual-studio-designer.png)

| VS Code | Rider |
|---|---|
| ![The designer in VS Code](docs/images/vs-code-designer.png) | ![The designer in Rider](docs/images/rider-designer.png) |

## What you get

- **On the surface:** move, resize and snap controls (Ctrl-drag copies); drag a table's lines, and insert, delete
  and size its rows and columns from their menu or the Column and Row Styles dialog; see where a control will land
  in a flow or table layout panel; type menus and tool strips in place ("Type Here"), with their drop-downs open;
  drag a splitter and a list view's column edges; open a tree's nodes.
- **In the property grid:** editors for the usual types, with pickers for images, image indexes and keys, data
  sources and list view groups; Modifiers and GenerateMember per component; Language and Localizable on a form
  (each language's .resx keeps only its differences).
- **Data sources:** "Add New Data Source..." in a DataSource list opens a wizard that binds a control to a class of the
  project, to a SQL Server, SQLite or PostgreSQL database (Entity Framework Core classes or a typed DataSet), or to a REST
  service, with a client generated from its OpenAPI description or from an answer. It shows every file it adds before
  writing it, loads the data when the form opens, and keeps passwords and tokens out of the project.
- **Inherited forms:** base-class components are shown and, where their access allows, changed; the derived file
  holds only the differences. **New inherited form or user control** in the three IDEs: the Inheritance Picker lists the
  forms or user controls of the project, its references and its packages to inherit from.
- **In the IDE** (hosts/visualstudio, hosts/vscode, hosts/rider; each has a README): options that apply at
  once (grid size, snapping, log level and file, build configuration); read-only designers while debugging; the
  designer's problems in Visual Studio's Error List and VS Code's Problems view; **Restart the designer** after a
  server stopped, with the unsaved changes kept; the selected control's bounds in the status bar; a rename that
  reaches the form's other partial files.
- **Visual Basic:** VB forms (Form1.vb with Form1.Designer.vb) in .vbproj projects open, edit and save as
  Visual Studio writes them, with events as Handles clauses (samples/VbForms).
- **For control vendors:** designers, smart tags, editors and input adorners on a public API, shipped as a NuGet
  package ([below](#extending-the-designer-the-iceteagroupwinforms-ntdesignerextensibility-package)).

## Copilot (MCP)

With the setting winformsNT.designer.mcp (VS Code, on by default) or "Serve the MCP tools" (Rider), the designer serves MCP tools
that let GitHub Copilot's agent mode see an open form (its outline, properties and a picture of it) and change it the
way the designer does: add controls, set properties, wire events, align, undo, save. VS Code 1.101 and later finds the
tools by itself; in Rider, Tools > WinForms NT Designer > Copy MCP Configuration gives the JSON for the MCP client.

## Extending the designer: the IceTeaGroup.WinForms-NT.Designer.Extensibility package

Control vendors give their controls designers, smart tags, property editors and input adorners with the NuGet
package `IceTeaGroup.WinForms-NT.Designer.Extensibility` (formerly WinForms-NT.Designer.Extensibility: the NT
packages are published under the IceTeaGroup.* prefix on nuget.org), built from
[src/WinFormsNT.Designer.Extensibility](src/WinFormsNT.Designer.Extensibility). The designers go in a
separate design assembly that applications never ship, and the control names its designer by type name:

```csharp
// Vendor.Gauges.dll, the control
[Designer("Vendor.Gauges.Design.DialDesigner, Vendor.Gauges.Design")]
public class Dial : Control { ... }

// Vendor.Gauges.Design.dll, the design assembly (references IceTeaGroup.WinForms-NT.Designer.Extensibility)
public class DialDesigner : ControlDesigner
{
    public override IReadOnlyList<DesignerActionList> ActionLists => [new DialActions((Dial)Control)];
}
```

![A vendor control's smart tag](docs/images/visual-studio-smart-tag.png)

- The package's own page: [src/WinFormsNT.Designer.Extensibility/README.md](src/WinFormsNT.Designer.Extensibility/README.md).
- The guide (design assemblies, where the designer finds them, API levels, packing):
  [docs/EXTENDING.md](docs/EXTENDING.md).
- A complete vendor sample: [samples/ThirdPartyControl](samples/ThirdPartyControl).
- The package goes to nuget.org with the Publish workflow (`.github/workflows/publish.yml`, run by hand or by a
  pushed `v<version>` tag, whose prerelease part is the suffix); `dotnet pack
  src/WinFormsNT.Designer.Extensibility -c Release` builds it locally.

A release needs passing tests: run `tools/test-release.sh` on Linux with everything committed and merge the record it writes
(`tools/release-tests.txt`) with the pull request. The Publish and Release workflows' first job looks for the record of exactly this source and runs no
tests itself, so any later change needs a new run. A manual run can go without in an emergency ("Publish without
tests"); a tag can not. `--no-record` only runs the tests; `tools/release-tests.sh` lists them.

## Building

The designer is a .NET server (`src/`), a web client written in TypeScript (`shared/`) and one host per IDE
(`hosts/visualstudio`, `hosts/vscode`, `hosts/rider`, each with its own README). WinForms-NT is the
IceTeaGroup.WinForms-NT package from nuget.org, which brings System.Drawing.Managed (IceTeaGroup.SystemDrawing-NT);
the newest version is always used (Versions.props). Projects opt in with
`<ReferencesWinFormsNT>true</ReferencesWinFormsNT>` and never set UseWindowsForms.

```bash
# the web client and protocol types first: dotnet build copies web-client/dist into wwwroot
(cd shared && npm ci && npm test && npm run build)
dotnet build WinFormsNT.Designer.slnx -c Release
dotnet test  WinFormsNT.Designer.slnx -c Release
EDITOR_SWEEP=1 dotnet test WinFormsNT.Designer.slnx -c Release   # also sweeps the corpus's editors (over a minute)
tools/shared-hash.sh --check
```

The hosts' own tests run without an IDE, each against a stand-in server; the end-to-end tests use Playwright:

```bash
dotnet test hosts/visualstudio/tests                 # net472, Windows only
(cd hosts/vscode && npm ci && npm run test:unit)
(cd hosts/rider && ./gradlew test)                   # JDK 21
(cd tests/e2e && npm ci && npx playwright test)
```

Run the server by hand and open the URL it prints (`--samples` allows the built-in sample documents: add
`?open=sample:basic` before `#token`):

```bash
dotnet src/WinFormsNT.Designer.Server/bin/Release/net10.0/winforms-nt-designer.dll --port 0 --samples
# a project: ?open=type:CustomControls.Gauge previews one of its controls; project/build rebuilds and reloads
dotnet src/WinFormsNT.Designer.Server/bin/Release/net10.0/winforms-nt-designer.dll --samples --project samples/CustomControls/CustomControls.csproj
# a form from source: ?open=LoginForm.cs (a .cs or .Designer.cs path in the project's folder)
dotnet src/WinFormsNT.Designer.Server/bin/Release/net10.0/winforms-nt-designer.dll --project samples/Corpus/Corpus.csproj
```

`samples/` holds user-style projects (they import only Versions.props), built by the tests and not part of the
solution.

**Golden files.** Serialization edits are checked against tests/WinFormsNT.Designer.Serialization.Tests/Golden; after
an intended change, run `UPDATE_GOLDEN=1 dotnet test tests/WinFormsNT.Designer.Serialization.Tests` and review the
diff. **Protocol changes:** `dotnet run --project tools/ProtocolGen`, then `tools/shared-hash.sh`, and increment
ProtocolInfo.Version. **Public API:** src/WinFormsNT.Designer.Extensibility is declared in PublicAPI.Unshipped.txt.

The designer core uses no P/Invoke, Win32, or stock System.Windows.Forms / PresentationFramework references
(enforced by tests/WinFormsNT.Designer.Architecture.Tests). The server binds to 127.0.0.1 only and requires a
host-supplied token.

## The NT family

| Project | What it is | Website | Source |
|---|---|---|---|
| SystemDrawing-NT | System.Drawing, fully managed: the drawing engine under the other three | [systemdrawing-nt.org](https://systemdrawing-nt.org) | [iceteagroup/System.Drawing.Managed](https://github.com/iceteagroup/System.Drawing.Managed) |
| WinForms-NT | Windows Forms on every platform | [winforms-nt.org](https://winforms-nt.org) | [iceteagroup/WinForms-NT](https://github.com/iceteagroup/WinForms-NT) |
| WPF-NT | WPF on every platform | [wpf-nt.org](https://wpf-nt.org) | [iceteagroup/WPF-NT](https://github.com/iceteagroup/WPF-NT) |
| MAUI-NT | .NET MAUI on every platform, every control drawn | [maui-nt.org](https://maui-nt.org) | [iceteagroup/MAUI-NT](https://github.com/iceteagroup/MAUI-NT) |

Tools for each framework:

| | WinForms-NT | WPF-NT | MAUI-NT |
|---|---|---|---|
| Visual designer | **WinForms-NT-Designer** (this repository) | [WPF-NT-Designer](https://github.com/iceteagroup/WPF-NT-Designer) | [MAUI-NT-Designer](https://github.com/iceteagroup/MAUI-NT-Designer) |
| PDF viewer | [WinForms-NT.PdfViewer](https://github.com/iceteagroup/WinForms-NT.PdfViewer) | [WPF-NT.PdfViewer](https://github.com/iceteagroup/WPF-NT.PdfViewer) | [MAUI-NT.PdfViewer](https://github.com/iceteagroup/MAUI-NT.PdfViewer) |

Benchmarks of the drawing engine: [SDM-Benchmarks](https://github.com/iceteagroup/SDM-Benchmarks).

## Authors

Created by **Gianluca Pivato** and **Alaa Trigui** ([Ice Tea Group](https://iceteagroup.com)), developed together with
**Claude** (Anthropic's AI model). See [AUTHORS.md](AUTHORS.md).

## License

MIT, Copyright (c) Ice Tea Group LLC: see [LICENSE](LICENSE). Third-party code and assets: see
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
