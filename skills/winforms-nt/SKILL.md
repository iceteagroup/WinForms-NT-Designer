---
name: winforms-nt
description: Build, change, run and fix WinForms NT apps (Windows Forms on Windows, macOS, Linux, Android, iOS and the browser). Use for projects that reference IceTeaGroup.WinForms-NT, the winforms-nt dotnet new templates, forms open in the WinForms NT designer, themes, modern controls, fluent markup and the winforms_ designer tools. Rule: never edit a form's .Designer.cs (InitializeComponent) or .resx by hand; change forms with the winforms_ designer MCP tools (winforms_apply, then winforms_save).
---

<!-- Installed by the WinForms NT designer, which replaces this file when it changes. To keep your own edits, copy the folder under another name. -->

# Building WinForms NT apps

WinForms NT is the Windows Forms API, rewritten without native calls or window messages, running on Windows, macOS,
Linux, Android, iOS and in the browser (WebAssembly). Its main assembly is named System.Windows.Forms, so forms,
controls, data binding and `.Designer.cs` files work as in Windows Forms. An app is a plain .NET project with
`<TargetFramework>net10.0</TargetFramework>` (not `net10.0-windows`, no `UseWindowsForms`) that gets WinForms NT
from one NuGet package, `IceTeaGroup.WinForms-NT`. Docs: https://winforms-nt.org.

## Tools

Three MCP servers can be connected. Pick by what you need:

| Server | What it is for |
|---|---|
| `winforms-nt-designer` (tools `winforms_*`) | See and change the forms and user controls open in the WinForms NT designer: add, move, resize and delete controls, set properties, wire events, set the tab order, render, check, save. |
| `winforms-nt-docs` (`https://winforms-nt.org/mcp`: `search_docs`, `read_doc`, `list_docs`) | The WinForms NT documentation and the System.Windows.Forms API reference with what WinForms NT adds: themes, modern controls, markup, mobile, printing, web content. Search it before guessing a WinForms NT API. |
| `winforms-nt` (the runner: `winforms-nt mcp`) | Drive a running app: launch it (headless too), read the control tree and properties, click, type, take screenshots, read exceptions. The app template's `.mcp.json` registers it. Install the runner with `dotnet tool install -g IceTeaGroup.WinForms-NT.Runner --prerelease`. |

## New projects and items

Install the templates once: `dotnet new install IceTeaGroup.WinForms-NT.Templates`.

| Short name | Creates |
|---|---|
| `winforms-nt` | An app: one project for Windows, macOS and Linux, with optional Android and iOS targets and a browser head |
| `winforms-nt-lib` | A class library (forms, controls and code shared by apps) |
| `winforms-nt-controllib` | A user control library; its controls show in the designer's toolbox |
| `winforms-nt-test` | xUnit UI tests on the headless platform (`--app <path to .csproj>` references the app) |
| `winforms-nt-form` | A form (Form1.cs, Form1.Designer.cs, Form1.resx) that opens in the designer |
| `winforms-nt-usercontrol` | A user control (.cs, .Designer.cs, .resx) that opens in the designer |
| `winforms-nt-inheritedform` | A form that inherits from another one: `--base MyApp.BaseForm` (required) |
| `winforms-nt-inheritedusercontrol` | A user control that inherits from another one: `--base MyApp.BaseControl` (required) |
| `winforms-nt-dialog` | A modal dialog with OK and Cancel, shown with `ShowDialog(owner)` |
| `winforms-nt-component` | A non-visual component for the designer's component tray |
| `winforms-nt-markupform` | A form written in fluent markup (C#, no designer file) |
| `winforms-nt-theme` | A theme file (Themes/Theme1.json) built on a built-in theme |
| `winforms-nt-pdfform` | A form with the PDF viewer (adds IceTeaGroup.WinForms-NT.PdfViewer) |

Run item templates inside the project folder with `-n <Name>`; they take the project's root namespace.

App options (`dotnet new winforms-nt -n MyApp ...`):

- `--theme default|windows11|macos|gnome|android|ios|bootstrap|react|classic|light|dark` (default `default`: the
  platform's own, windows11 on the desktop, android and ios on phones): `Application.SetTheme(...)` in Program.cs.
- `--ui designer|markup` (default `designer`): MainForm with .Designer.cs and .resx, or a fluent markup MainForm.
- `--mcp debug|always|off` (default `debug`): calls `Application.EnableMcp()` in Main in Debug builds, always, or
  never, so the `winforms-nt` runner can drive the app.
- `--android`, `--ios`: add `net10.0-android` or `net10.0-ios` to the app's `TargetFrameworks`; the phone entry
  points are in `Platforms/Android/MainActivity.cs` (a `WinFormsActivity`) and `Platforms/iOS/AppDelegate.cs`
  (a `WinFormsApplicationDelegate`). They need the android or ios workload.
- `--browser`: adds a `MyApp.Browser` head project and a solution.
- `--reference package|sdk` (default `package`): a `PackageReference` to IceTeaGroup.WinForms-NT, or the MSBuild
  project SDK `Sdk="IceTeaGroup.WinForms-NT"` with its version in global.json.
- `--nt-version <version>|float` (default `float`: `Version="*-*"`, the newest prerelease).

The app includes `Properties/launchSettings.json` with the profiles "Headless (MCP on)", "Remote (browser)" and
"MCP on". Prefer the templates over writing project files by hand. To move an existing Windows Forms project:
target `net10.0`, remove `UseWindowsForms` and add `<PackageReference Include="IceTeaGroup.WinForms-NT" Version="*-*" />`.

## The designer's files

- `Form1.Designer.cs` (`InitializeComponent` and the control fields) and `Form1.resx` belong to the designer. Do not
  edit them with your file editing tools, not even a one-line change: change the form with the `winforms_*` tools,
  and the designer writes `InitializeComponent` itself, as Visual Studio does. A hand edit races the designer's, and
  the designer overwrites it on its next save.
- A form's design can be in `Form1.Designer.xaml` instead (`InitializeComponent` calls `XamlLoader.Load`): the same rule
  and the same tools. `winforms_convert_design` moves a form to XAML or back to code, when the user asks for it.
  `design` in `winforms_get_context`, `winforms_list_documents` and each result's `at` says `xaml` or `code`.
  `winforms_write_source` writes the XAML of such a form as text (edits, or the whole file): it returns
  the problems with their lines. When the XAML does not load, the form shows the last one that did: fix the text. A form in code has no XAML: use `winforms_apply`.
- A form that is not open: open it with `winforms_open_document` (its `.cs` or `.Designer.cs`), then change it. When
  the tools say no designer is running, ask the user to open the form in the WinForms NT designer; do not fall back
  to editing the `.Designer.cs`.
- Call `winforms_get_context` first when the user says "this", "here" or "the selected control". Controls are named
  by their `Name` (the form by its own name).
- Build or change a layout with `winforms_apply`: many operations in one call and one undo step, with `$refs` to the
  controls it adds (`set_tab_order` sets the tab order). `winforms_list_toolbox` lists what can be added.
- After a change, fix what `winforms_check` reports (overlaps, clipped text, controls outside their parent, designer
  errors), look with `winforms_render`, then `winforms_save`, which writes the designer file, the code file and the
  .resx. Nothing reaches the disk before `winforms_save`.
- Event handlers: `winforms_set_event` wires the event and creates an empty method in the form's own code file
  (`Form1.cs`); write the body there. `Form1.cs`, view models and other .cs files are normal source: edit them.
- `winforms_set_preview` draws the forms in another theme without changing the source.
- Markup forms are C# and do not open in the designer. Build the project after adding a control or a control
  library so the toolbox shows it.

## Themes

Every pixel is drawn by managed code, so the whole UI follows the theme. Set it before the first form:

```csharp
Application.SetTheme("macos");               // a family: macos-light or macos-dark, following the color mode
Application.SetTheme("Themes/Theme1.json");  // a theme file
Application.SetColorMode(SystemColorMode.Dark);
```

Built-in families: `windows11` (the default), `macos`, `gnome`, `android`, `ios`, `bootstrap`, `react`, each with
`-light` and `-dark`, and `classic`. A family follows `Application.SetColorMode` (`System` follows the OS). On
Android and iOS the default is `android-*` or `ios-*`; call `Application.SetTheme("windows11")` in the activity's
`OnInitializeApplication` for the desktop look. `Application.SetTheme(control, file)` gives one part of the UI its own
theme; `WINFORMS_NT_THEME` overrides the theme at startup.

Theme files are JSON: a `base` theme plus `palette` and `metrics` overrides (the `winforms-nt-theme` template). The
project copies `Themes/**/*.json` next to the app. Every built-in theme has the same control metrics, so layouts do
not move between themes. The Theme Builder edits theme files.

## Modern controls

Part of System.Windows.Forms; they are in the designer's toolbox: `ChipLabel`, `Avatar`, `AvatarGroup`,
`SegmentedButton`, `ChipGroup`, `MeterBar`, `RadialGauge`, `Sparkline`, `KpiPanel`, `HeatmapCalendar`, `ChartView`,
`EmptyState`, `Stepper`, `Timeline`, `ApprovalTrail`, `ActionCard`, `ActionCardList`, `CommandPalette`, `DropZone`,
`QueryBuilder`, `DiffViewer`, `KanbanBoard`, `GanttView`, `SchedulerView`, `OrgChart`, `MapView`,
`MediaPlayerView`, and DataGridView columns (`DataGridViewChipColumn`, `DataGridViewAvatarColumn`,
`DataGridViewMeterColumn`, `DataGridViewSparklineColumn`, `DataGridViewActionsColumn`,
`DataGridViewSubtitleColumn`). Their colors are theme palette names (`"ChipLabel.Success"`), so a theme file can
restyle them. Look up a control's members with the docs server.

## Fluent markup

Forms can be C# expressions instead of a designer file (namespace `System.Windows.Forms.Markup`; the markup template
adds the usings, including `using static System.Windows.Forms.Markup.GridSize`):

```csharp
new TableLayoutPanel()
    .DockFill()
    .Columns(Auto, Star)
    .Children(
        new Label().Text("Name").Cell(0, 0).CenterVertical(),
        new TextBox().Bind(nameof(Customer.Name)).Cell(0, 1).FillHorizontal())
    .DataContext(customer);
```

Every property has a setter method, every collection an adder, every event `.OnClick(b => ...)`. A form that
implements `IMarkupView` puts its tree in `Build()`, which `dotnet watch` runs again after a code change.

## Build and run

```sh
dotnet build
dotnet run                                          # the desktop window: Windows, macOS, Linux (X11 or Wayland)
dotnet publish -c Release -r osx-arm64              # linux-x64, win-x64, ... for others
WINFORMS_NT_PLATFORM=Headless dotnet run            # no window: for tests, CI and agents
dotnet build -f net10.0-android -t:Run              # Android (the android workload, a device or an emulator)
```

- The browser head needs the `wasm-tools` workload (`dotnet workload install wasm-tools`):
  `dotnet publish MyApp.Browser -c Release`, then serve `bin/Release/net10.0/publish/wwwroot` with any static file
  server. The SDK writes the page and runs `Program.Main` in it. Blocking calls (`ShowDialog`, `MessageBox.Show`,
  `Application.Run`) need JavaScript Promise Integration (Chrome and Edge 137 and later); for every browser use the
  asynchronous calls: an `async Task Main` with `await Application.RunAsync(new MainForm())`, `ShowDialogAsync`,
  `MessageBox.ShowAsync`.
- `WINFORMS_NT_PLATFORM` picks the backend (`Win32`, `Mac`, `Wayland`, `X11`, `Sdl`, `Remote`, `Headless`); without
  it the native backend of the session is used, and headless only when there is no display. The "Remote (browser)"
  profile serves the app to a web browser on http://127.0.0.1:8090/.

To check a change in the running app, enable MCP (`Application.EnableMcp()` from the template, or
`WINFORMS_NT_MCP=1`), then use the `winforms-nt` server's `apps_launch`, `tree`, `invoke`, `screenshot` and
`exceptions`.

## Common errors

- `WFNT0100` (WinForms NT replaces Windows Forms): remove `UseWindowsForms`, and the `-windows` target framework if
  it was only for Windows Forms.
- `WFNT0001` (obsolete member): `Handle`, `WndProc`, `Message`, `CreateParams`, `NativeWindow` and the other
  members that only make sense with native windows are kept and marked obsolete, since there are no native windows.
  Replace their use with the managed API; search the docs for the member.
- `WebBrowser` or `WebView2` throws `WebView2RuntimeNotFoundException` on Linux: install WebKitGTK 6.0
  (`libwebkitgtk-6.0-4` on Ubuntu and Debian, `webkitgtk6.0` on Fedora); the rest of the app runs without it.
- A blocking call fails in Safari or Firefox: use the `...Async` form.
- Startup code in `Program.Main` does not run on the phone: on Android and iOS the app starts from `Platforms/`
  (`OnInitializeApplication` for setup such as the theme, `CreateMainForm` for the main form).
- The designer shows an old control or none: build the project; the designer loads the project's build output.
