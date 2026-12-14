# WinForms-NT Designer

**Downloads (Visual Studio, VS Code, Rider): [winforms-nt.org](https://winforms-nt.org)**

Visual form designer for [WinForms-NT](https://github.com/iceteagroup/WinForms-NT): a .NET designer server, a web
client, and adapters for VS Code, Rider and Visual Studio.

## What you get

- **On the surface:** move, resize and snap controls (Ctrl-drag copies); drag a table's lines, and insert, delete
  and size its rows and columns from their menu or the Column and Row Styles dialog; see where a control will land
  in a flow or table layout panel; type menus and tool strips in place ("Type Here"), with their drop-downs open;
  drag a splitter and a list view's column edges; open a tree's nodes.
- **In the property grid:** editors for the usual types, with pickers for images, image indexes and keys, data
  sources and list view groups; Modifiers and GenerateMember per component; Language and Localizable on a form
  (each language's .resx keeps only its differences).
- **Inherited forms:** base-class components are shown and, where their access allows, changed; the derived file
  holds only the differences.
- **In the IDE** (hosts/visualstudio, hosts/vscode, hosts/rider; each has a README): options that apply at
  once (grid size, snapping, log level and file, build configuration); read-only designers while debugging; the
  designer's problems in Visual Studio's Error List and VS Code's Problems view; **Restart the designer** after a
  server stopped, with the unsaved changes kept; the selected control's bounds in the status bar; a rename that
  reaches the form's other partial files.
- **Visual Basic:** VB forms (Form1.vb with Form1.Designer.vb) in .vbproj projects open, edit and save as
  Visual Studio writes them, with events as Handles clauses (samples/VbForms).
- **For control vendors:** designers, smart tags, editors and input adorners on a public API (docs/EXTENDING.md,
  samples/ThirdPartyControl).

## Copilot (MCP)

With the setting winformsNT.designer.mcp (VS Code, on by default) or "Serve the MCP tools" (Rider), the designer serves MCP tools
that let GitHub Copilot's agent mode see an open form (its outline, properties and a picture of it) and change it the
way the designer does: add controls, set properties, wire events, align, undo, save. VS Code 1.101 and later finds the
tools by itself; in Rider, Tools > WinForms NT Designer > Copy MCP Configuration gives the JSON for the MCP client.

## Dependencies

winforms-nt and System.Drawing.Managed are NuGet packages in packages/ (see packages/README.md). Projects opt in
with `<ReferencesWinFormsNT>true</ReferencesWinFormsNT>`; UseWindowsForms is never set. To move to another
winforms-nt commit: `tools/update-winforms-nt.sh [ref]` (versions live in Versions.props). samples/ are user-style
projects (they import only Versions.props), built by the tests, not part of the solution.

## Build and test

```bash
# web client and protocol types (build before the server: dotnet build copies web-client/dist into wwwroot)
cd shared && npm ci && npm test && npm run build && cd ..
dotnet build WinFormsNT.Designer.slnx -c Release
dotnet test  WinFormsNT.Designer.slnx -c Release
# the full run also sweeps the corpus's editors (over a minute; skipped without the variable)
EDITOR_SWEEP=1 dotnet test WinFormsNT.Designer.slnx -c Release
tools/shared-hash.sh --check
# the hosts' own suites, without an IDE (each against a stand-in server)
dotnet test hosts/visualstudio/tests                 # net472, Windows only
(cd hosts/vscode && npm ci && npm run test:unit)
(cd hosts/rider && ./gradlew test)                   # JDK 21
# end-to-end (Playwright)
cd tests/e2e && npm ci && npx playwright test
# run the server by hand; --samples allows sample documents (open the printed URL with ?open=sample:basic before #token)
dotnet src/WinFormsNT.Designer.Server/bin/Release/net10.0/winforms-nt-designer.dll --port 0 --samples
# with a project: ?open=type:CustomControls.Gauge previews one of its controls; project/build rebuilds and reloads
dotnet src/WinFormsNT.Designer.Server/bin/Release/net10.0/winforms-nt-designer.dll --samples --project samples/CustomControls/CustomControls.csproj
# a form from source: ?open=LoginForm.cs (a .cs or .Designer.cs path in the project's folder)
dotnet src/WinFormsNT.Designer.Server/bin/Release/net10.0/winforms-nt-designer.dll --project samples/Corpus/Corpus.csproj
```

Serialization edits are checked against golden files (tests/WinFormsNT.Designer.Serialization.Tests/Golden); after
an intended change, UPDATE\_GOLDEN=1 dotnet test tests/WinFormsNT.Designer.Serialization.Tests and review the diff.
After changing a protocol contract: dotnet run --project tools/ProtocolGen, then tools/shared-hash.sh, and increment
ProtocolInfo.Version. The public API (src/WinFormsNT.Designer.Extensibility) is declared in PublicAPI.Unshipped.txt.

The designer core uses no P/Invoke, Win32, or stock System.Windows.Forms / PresentationFramework references
(enforced by tests/WinFormsNT.Designer.Architecture.Tests). The server binds to 127.0.0.1 only and requires a
host-supplied token.

## The NT family

| Project | What it is | Website | Source |
|---|---|---|---|
| SystemDrawing-NT | System.Drawing, fully managed: the drawing engine under the other three | [system-drawing.org](https://system-drawing.org) | [iceteagrouplab/System.Drawing.Managed](https://github.com/iceteagrouplab/System.Drawing.Managed) |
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

Created by **Gianluca Pivato** ([Ice Tea Group](https://iceteagroup.com)), developed together with **Claude**
(Anthropic's AI model). See [AUTHORS.md](AUTHORS.md).

## License

MIT, Copyright (c) Ice Tea Group LLC: see [LICENSE](LICENSE). Third-party code and assets: see
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
