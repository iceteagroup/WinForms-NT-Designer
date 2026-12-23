# Visual Studio extension

The designer in Visual Studio 2022 and 2026 (Phase 12): a VSIX with an editor factory and WebView2.

Build and pack (works on Linux and macOS too):

```bash
cd shared && npm ci && npm run build && cd ..
dotnet build hosts/visualstudio -c Release
dotnet publish src/WinFormsNT.Designer.Server -c Release -o hosts/visualstudio/server
python3 hosts/visualstudio/fetch-templates.py                 # IceTeaGroup.WinForms-NT.Templates (nuget.org, or --pack-from ../WinForms-NT)
python3 hosts/visualstudio/pack-vsix.py --version 0.1.250
python3 hosts/visualstudio/test_pack_vsix.py                  # the VSIX's contents, manifest and pkgdef GUIDs
```

Tests (Windows; net472): `dotnet test hosts/visualstudio/tests`. The project links the sources that need no Visual
Studio (`ServerManager.cs`, `Messages.cs`, `LogQueue.cs`, `RestartPlan.cs`, `EditGate.cs`, `Problems.cs`) and starts a stand-in server
(`tests/FakeServer`) in place of `dotnet`; a `using Microsoft.VisualStudio` in one of those files breaks its build.

Install `hosts/visualstudio/winforms-nt-designer.vsix` (double-click it, or `VSIXInstaller.exe`). The server runs with
the `dotnet` of `DOTNET_ROOT`, else the PATH, else `%ProgramFiles%\dotnet`, and builds each project in its
active configuration.

Templates: the VSIX bundles the template pack IceTeaGroup.WinForms-NT.Templates (`ProjectTemplates/`, registered by `Templates.pkgdef`),
so File > New > Project lists the WinForms NT app, library, control library and UI test templates, and Add > New Item
lists form, dialog, user control, component, markup form, theme and PDF viewer form, without `dotnet new install`. The
templates are those of `dotnet new` (WinForms-NT's `templates/README.md`); the app's options (theme, MCP, designer or
markup, Android, iOS, browser) show in the New Project dialog.

Add > New Item also lists WinForms NT Inherited Form and WinForms NT Inherited User Control, C# and Visual Basic. These two
are the extension's own item templates (`vsix/ItemTemplates/`, `.vstemplate` files), because they run a wizard
(`InheritedItemWizard`): the project's designer server builds it and shows the Inheritance Picker with the forms or user
controls of the project, its references and its packages, and the chosen one is the new file's base class. Cancel adds
nothing. `pack-vsix.py` writes their template manifest (`.vstman`).

Use: double-click a form's `.cs` in Solution Explorer (or View Designer, Shift+F7, or Open With... > WinForms NT
Designer). Only winforms-nt projects (a WinFormsNT package reference, no UseWindowsForms) are taken; other `.cs` files
open in the code editor, and stock WinForms projects keep their usual designer. Forms show the form icon. The toolbox, properties and outline open as tool windows ("WinForms NT Toolbox", ...) docked with
Visual Studio's. The server's log is in the Output window, pane "WinForms NT Designer". If a project's server stops
unexpectedly (or does not start within Tools > Options > WinForms NT Designer > Server start timeout), its designers say
so and offer **Restart the designer**; unsaved changes stay in Visual Studio's buffers and reach the new server.

Copilot: when a solution opens, the designer servers of its projects with forms start with the MCP tools and
are written into `<solution>\.vs\mcp.json`, where Copilot's agent mode finds them (the tools act on forms open in a
designer). Tools > Options > WinForms NT Designer turns this off.

Options (Tools > Options > WinForms NT Designer): Visual Studio 2026's Options page shows them from
`vsix/registration.json`, Visual Studio 2022 (and 2026 with the older dialog turned on) in the older dialog. The values the
older dialog saved are copied to the new page's settings once. Every option applies when it is changed, in the older
dialog when the page is applied. A change of
Serve the MCP tools, Log level or Log file restarts the running designer servers (unsaved changes stay in the editors);
the log file is a full path in a folder that exists, written once per project (`designer.log` gives
`designer.<Project>-<hash>.log`). Grid size,
Snap to grid and Write modern C# go to the open designers at once.

While a debug session runs the designers are read-only, and a build of Visual Studio reloads them once, at its end. A
designer change to a file Visual Studio does not let be edited (read-only, a check-out refused) is taken back, with an
info bar on the designer. The designer's own problems (`WFD...`) are in the Error List, where a double click
opens the line; "the project did not build" shows as an info bar with Build. While a designer is the
document in front, the status bar's text shows the selected control: its name, its Location in its parent and its
Size (`okButton  164, 108  75 × 26`); a component without bounds by its name. The designer's page has no
status line of its own: a build of the project by the designer server shows among Visual Studio's background
tasks (the Task Status Center at the left of the status bar), with Cancel while it can be cancelled, and what the
designer has to say that nothing else shows (a request the server refused) is an info bar on the designer, taken
away when the request later works. A designer that lost its connection offers Restart the designer, which starts it
again as after a server that exited. The host says that it shows this itself with `status=host` in the page's address.

Renaming a component in the designer also renames the field's uses in the other files of the form's class
(`Form1.Logic.cs`, a `partial class Form1`), in one designer undo step; Visual Studio saves and asks about those
files with the form. When such a file has text the designer does not know (unsaved changes), nothing is renamed and
the designer says to rename again. Uses in other classes are not renamed: a field that is not private gets a note
(`WFD4007`).

Menu commands: "Open in WinForms NT Designer" on a form in Solution Explorer, and View > Other Windows >
WinForms NT Toolbox / WinForms NT Properties. Visual Studio's Layout toolbar and Format menu show while the designer is
active. The command table is `vsix/Commands.vsct`: a build on Windows compiles it into `vsix/Commands.cto` and records
the `.vsct`'s hash in `vsix/Commands.vsct.sha256` (commit both with the change, and increase the menu version in the
pkgdef); a build on Linux or macOS embeds the committed `.cto` and fails if the `.vsct` no longer matches the hash.

The look: the toolbox, the properties and the Document Outline are drawn in Visual Studio's own colors and
font, in every theme. `ThemeColors` lists the theme colors the pages read, by Visual Studio's names
("TreeView.SelectedItemActive"; Visual Studio 2026's `Shell` category first, which its own tool windows are drawn
with), `WebViews.ThemeMessage` reads them from the color service with the environment font, and they go out with
the bridge's `theme` message when a page says it listens and when the theme changes; the client maps them to its
panels (`shared/web-client/src/hosttheme.ts`).
