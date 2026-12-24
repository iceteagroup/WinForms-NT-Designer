# WinForms NT Designer for VS Code

A visual designer for WinForms NT forms: open a form's `.cs` file (one with a `.Designer.cs` part) and run
**WinForms NT: Open in Designer** (or the editor title button). The designer is a custom editor beside the code editor;
VS Code keeps the text, so its undo, dirty state, save and git see every designer change.

- The extension starts one designer server per project (the nearest `.csproj`) with `dotnet`; the server is in the
  extension's `server/` folder, or set `winformsNT.designer.serverPath`.
- A server that does not start listening within `winformsNT.designer.startTimeout` seconds (60; at least 5) is
  stopped, with the processes it started. A designer whose server stopped, or did not start, says so and offers
  **Restart the designer**: a new server and page, and the form's unsaved changes go to it.
- Settings (`winformsNT.designer.*`): `configuration`, `mcp`, `serverPath`, `logLevel` and `logFile` are what a
  server is started with; a change of one restarts the servers at once (the forms' unsaved changes are kept and go to
  the new server). `gridSize`, `snapToGrid` and `modernCode` are sent to the open designers at once. The output channel
  **WinForms NT Designer** has each server's start time, each form's open and first frame, and each exit's code
.
- While a .NET debug session runs every designer is read-only ("Read-only while debugging."). While a build task
  runs (a task of the build group, or one that runs `dotnet build` or `msbuild`; at most ten minutes), the designers
  wait for its end before they load the new build. A designer change VS Code does not apply is undone in the
  designer, with a warning; when the file is read-only the designer is too, until you switch to it again.
- While a designer is the active editor, the status bar shows the selected control: its name, its Location in its
  parent and its Size (`okButton  164, 108  75 × 26`); a component without bounds by its name.
- The designer's page has no status line of its own. A build of the project by the designer server shows in
  the status bar, at the left (`Building the project… 12 s`); while it can be cancelled a click on it cancels it,
  and so does *WinForms NT: Designer: Cancel Build*. What the designer has to say that nothing else shows (a request
  the server refused) is an error message of VS Code's (its text is not read as links). A designer that lost its
  connection offers Restart the designer, which starts it again as after a server that exited. The host says that
  it shows this itself with `status=host` in the page's address.
- The designer's own problems of an open form (the `WFD...` codes: a type that was not found, a statement that was
  not understood, a project that was never built) are in VS Code's **Problems** view, on the file and line they are
  about, while its designer is open.
- Renaming a component in the designer also renames the field's uses in the other files of the form's class (a
  `partial class Form1` in `Form1.Logic.cs`), in one designer undo step. When such a file has unsaved text the
  designer does not know, nothing is renamed and the designer says to rename again. Uses in other classes are not
  renamed: a field that is not private gets a note (`WFD4007`).
- Remote SSH and WSL: the server runs on the remote side and the webview reaches it through VS Code's port forwarding
  (`asExternalUri`); see docs/VSCODE.md for how to try it by hand.
- A form can keep its design in XAML, `Form1.Designer.xaml`, nested under `Form1.cs` and embedded in the build. The
  designer edits it as it edits code, and what is typed in the XAML shows in the designer. *Convert Design to XAML* and
  *Convert Design to Code* (Command Palette; also in the designer's context menu) move a form between the two. XAML the
  designer cannot read is in the Problems view (`WFD4008`). The project needs a WinForms-NT version that loads forms
  from XAML (`XamlLoader`).
- Commands: Open in Designer, and Designer: Undo, Redo, Delete and Select All (for keybindings).

`docs/VSCODE.md` says how to install the extension.

Build and test (from this folder): `npm ci`, `npm run compile`, `xvfb-run -a node out/test/runTests.js` (after
`dotnet build` of the solution); package: `dotnet publish ../../src/WinFormsNT.Designer.Server -c Release -o server`
then `npm run package` (writes `winforms-nt-designer.vsix`). `npm run test:unit` is the fast suite on plain Node, without
VS Code and without the server (`src/test/unit`: the server manager against a stand-in script, the designer's session, the options, VS Code's state and
the edit gate, the problems, the path helpers).

The look: the toolbox, the properties and the outline are drawn in VS Code's own colors and font, in any
color theme. The wrapper pages (`src/pages.ts`) read the webview's `--vscode-*` variables of the ids in
`themeColorIds` and post them to the client's frame with the bridge's `theme` message, when the client says it
listens and whenever the theme changes; the client maps them to its panels (`shared/web-client/src/hosttheme.ts`).

## Templates

The extension bundles the WinForms NT project and item templates (IceTeaGroup.WinForms-NT.Templates, the `dotnet new` templates) and installs them
when it starts, if no IceTeaGroup.WinForms-NT.Templates or an older one is installed (`winformsNT.designer.installTemplates`, on by default; the
output channel says what was installed). Then:

- **WinForms NT: New Project...** (Command Palette): pick the template (app, libraries, UI tests), for the app the UI and
  the platforms (Android, iOS, browser), a folder and a name; the project is created with `dotnet new` and can be opened
  or added to the workspace.
- **WinForms NT: New Item...** (Command Palette, or a folder's context menu in the Explorer): pick the item, name it; it
  takes the project's namespace and opens. An inherited form or user control also asks for its base class: the
  Inheritance Picker lists those of the project, its references and its packages (in a remote window, a list of VS Code's own).
  A form or user control asks whether its design is written in code or in XAML.
- **WinForms NT: Install Templates** installs the bundled pack again.
- C# Dev Kit's **.NET: New Project...** and the terminal (`dotnet new winforms-nt -n MyApp`, `dotnet new winforms-nt-form -n Form2`) list the
  same templates once they are installed.

The pack is not in the repository: `python3 hosts/visualstudio/fetch-templates.py --out hosts/vscode/templates` gets it
(the newest on nuget.org) before `npm run package`; CI does that.

## Running and debugging

The extension designs, creates projects and gives Copilot its MCP tools. Building, running and debugging come from
Microsoft's .NET tooling, which an extension cannot bundle:

- **The .NET SDK, 10 or later** ([download](https://dotnet.microsoft.com/download)). At start the extension checks
  `dotnet --list-sdks` and says when it is missing or older, with **Download .NET**.
- **A C# extension**, for IntelliSense, code navigation and the debugger. At start the extension says when none is
  installed, with **Install C#**: Microsoft's C# extension (`ms-dotnettools.csharp`) in VS Code, the open-source one
  with netcoredbg (`muhammad-sammy.csharp`) in editors that use Open VSX (VSCodium, Cursor), where Microsoft's debugger
  is not licensed. It is not a hard dependency, so the extension still installs there. C# Dev Kit is optional.

**Run and Debug** lists the WinForms NT targets (no launch.json needed; **Add Configuration...** writes them into one):

| Target | What runs |
|---|---|
| WinForms NT: Windows | The Windows desktop (on Windows) |
| WinForms NT: Linux (WSL) | The Linux desktop through WSL 2 and WSLg (on Windows) |
| WinForms NT: Linux | The Linux desktop, X11 or Wayland (on Linux) |
| WinForms NT: macOS | The macOS desktop (on macOS) |
| WinForms NT: Browser | The remote backend; the page opens in the browser once the application listens |
| WinForms NT: Headless | No display, MCP on: automated tests and AI agents |

A target builds the project (the active designer's or editor's, else the workspace's application; `"project"` in
launch.json chooses one) with `dotnet build`, then starts it under the C# extension's debugger with the variable that
picks the backend. `"mcp"`, `"env"` and `"args"` add to it. **F5** in a designer starts the selected launch.json
configuration, or the system's own desktop when there is none; **Ctrl+F5** runs without debugging.

Linux (WSL) runs the assembly built on Windows inside WSL, under the .NET debugger installed there. It checks WSL first and
offers to install what is missing in a terminal: WSL itself (`wsl --install`), the .NET runtime in WSL (dotnet-install)
and the debugger in WSL (`~/vsdbg`). Without WSLg it offers `wsl --update`.

## Requirements

- The .NET SDK, 10 or later (`dotnet`, found on the PATH, through `DOTNET_ROOT` or in its default installation folder),
  and a C# extension for IntelliSense and debugging: see [Running and debugging](#running-and-debugging).
- **Linux only: `python3`** (any 3.x, standard library only; most distributions have it). It keeps an editor's dialog
  (a collection editor, a color picker) above VS Code's window under X11 or XWayland
  (`resources/native-dialog-x11.py`). Without it the dialog still works but opens as a separate window, and the extension
  says once what to install. Windows uses PowerShell, which is part of Windows; macOS needs nothing.

## Known limits

- **Not the default editor.** A double-click on a form's `.cs` opens the code, as VS Code opens any `.cs`; the designer
  opens from the title bar's button, **Open With**, or the command **WinForms NT: Open in Designer**. To open forms in the
  designer by default, add `"workbench.editorAssociations": { "*.cs": "winformsNT.designer" }` for the folder of your forms.
- **Unsaved changes.** A designer change is written into the form's `.Designer.cs` (and `.resx`) documents: their tabs
  show the unsaved marker, not the designer's tab. Save with Ctrl+S in the designer or in any of them.
- **Outline.** VS Code's own Outline view has nothing for the designer; the form's tree is in the extension's
  **Document Outline** view.
