# WinForms NT Designer for Rider

A frontend plugin: a form's `.cs` file (with a `.Designer.cs` part) gets a **WinForms NT Designer** tab after the code editor,
a JCEF browser on the project's designer server. The IDE keeps the text: each designer change is one write command
(one undo step), and edits made in the code editor reach the designer as `document/reload`.

- Open in WinForms NT Designer (right-click menu of a form's file, or Tools > WinForms NT Designer) opens the designer
  in a tab of its own, "Form1 · WinForms NT Designer". Rider's own Open Designer (Shift+F7) is Rider's designer, not this one.
- Designer: Undo, Redo, Delete, Select All (for keymaps), in Tools > WinForms NT Designer.
- The server is the plugin's `server/winforms-nt-designer.dll` or the one set in Settings > Tools > WinForms NT Designer;
  it needs `dotnet` (the .NET SDK) on the PATH.
- A server that does not start listening within the start timeout (Settings > Tools > WinForms NT Designer, 60
  seconds, at least 5) is stopped, with the processes it started. A designer whose server stopped, or did not start,
  says so above the browser and offers **Restart the designer**: a new server and page, and the form's unsaved changes
  go to it.
- Settings > Tools > WinForms NT Designer apply at once. The server dll, the build configuration, MCP, the
  log level and the log file (an absolute path in a folder that exists) are what a server is started with: a change
  restarts the servers it concerns, each with the build it runs, and their designers come back with their unsaved
  changes. The grid size, Snap to grid and Write modern C# go to the open designers without a restart.
- The build configuration is empty by default: the designer follows Rider's active solution configuration and its
  servers start again when it changes (read from Rider's model by name, without Rider's SDK; where it cannot be read,
  the IDE's log says so and the designer builds Debug). A name in the setting builds that configuration.
- While a .NET debug session runs the designers are read-only ("Read-only while debugging."). A designer change
  Rider does not take (a file that stays read-only after Rider's question, a file that changed at the same moment)
  is undone in the designer, with one notification, and the changes behind it are not applied. While Rider builds,
  the designers reload once, at the build's end.
- While a designer's tab is selected, the status bar's info shows the selected control: its name, its Location in
  its parent and its Size (`okButton  164, 108  75 × 26`); a component without bounds by its name.
- The designer's page has no status line of its own. A build of the project by the designer server is a
  background task of the IDE (the status bar's progress), with Cancel while it can be cancelled. What the designer
  has to say that nothing else shows (a request the server refused) is a notification (its text is not read as
  HTML). A designer that lost its connection offers Restart the designer, which starts it again as after a server
  that stopped. The host says that it shows this itself with `status=host` in the page's address.
- Renaming a component in the designer also renames the field's uses in the other files of the form's class (a
  `partial class Form1` in `Form1.Logic.cs`), in one designer undo step. When such a file has unsaved text the
  designer does not know, nothing is renamed and the designer says to rename again. Uses in other classes are not
  renamed.
- The designer's MCP tools (`winforms_*`, with "Serve the MCP tools" on) are also tools of the IDE's own MCP server
  (the MCP Server plugin, bundled since 2025.2): AI Assistant, Junie and the agents connected to the IDE's MCP server
  get them with nothing to configure. A call goes to the designer server the user works in (the one of the call's
  project, else the one used last), found by its discovery file in `~/.nt-designer/winforms`; a rendered image comes
  back as the path of a PNG file, since the IDE's MCP server passes text only. Before a designer has run with MCP
  on, the tools listed are the plugin's `mcp/tools.json` (kept equal to the server's list by
  `McpConformanceTests`). The plugin is built against 2024.3, which has no MCP server plugin: `src/mcpApi` declares
  the two interfaces it implements, and the IDE's objects are made by reflection (`McpServerApi`), because their
  constructors differ between 2025.2 and 2026.x. `McpServerApiTest` checks both against the real jars when
  `MCPSERVER_JARS_2025` / `MCPSERVER_JARS_2026` name them (`-PtestJavaVersion=25` for the 2026 classes).
- The designer's own problems (the `WFD...` codes) show in the designer's problems bar, not in Rider's error views
  (those belong to Rider's backend, out of reach of a frontend plugin).
- The IDE's log (Help > Show Log) has the servers' output, each start's time, a form's open and first frame, and
  the exit codes.

Build (JDK 21): `dotnet publish ../../src/WinFormsNT.Designer.Server -c Release -o server`, then `./gradlew buildPlugin
test`; the plugin zip, with the server, is in `build/distributions/`.
Rider's active configuration, its build state and its debug sessions are read by name, without Rider's SDK.
Starting a server is `ServerLauncher` (no IntelliJ API); `ServerLauncherTest` drives it with a stand-in server run by
the tests' JVM (`StandInServer`), without dotnet.

The look: the toolbox, the properties and the outline are drawn in the IDE's own colors and font.
`ThemeColors` reads the look and feel's colors by their UIManager keys and the labels' font, and the plugin sends
them with the bridge's `theme` message when a page says it listens and when the theme changes
(`LafManagerListener`); the client maps them to its panels (`shared/web-client/src/hosttheme.ts`).
## Templates

The plugin bundles the WinForms NT project and item templates (IceTeaGroup.WinForms-NT.Templates, the `dotnet new` templates) and installs them when
a project opens, once per IDE session, if no IceTeaGroup.WinForms-NT.Templates or an older one is installed (a notification says so). File > New
Solution then lists the WinForms NT project templates, and the terminal has them all (`dotnet new winforms-nt -n MyApp`). Tools >
WinForms NT Designer > Install WinForms NT Templates installs the bundled pack again. Rider's Add > New File uses its own file templates,
so the item templates (`dotnet new winforms-nt-...`) are used from the terminal there.

Two of them have a command of their own: right-click a WinForms NT project, folder or file in the solution explorer >
**Add WinForms NT Inherited Form...** or **Inherited User Control...** asks for the name, opens the Inheritance Picker (the
designer server builds the project and lists the forms or user controls of the project, its references and its packages)
and creates the item with the chosen base class.

The pack is not in the repository: `python3 hosts/visualstudio/fetch-templates.py --out hosts/rider/templates` gets it
(the newest on nuget.org) before `./gradlew buildPlugin`; CI does that.

