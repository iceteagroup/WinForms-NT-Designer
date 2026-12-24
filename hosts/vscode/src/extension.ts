// The WinForms NT Designer extension (Phase 10): a thin adapter. It starts the project's designer
// server, shows the web client as a custom editor, and keeps VS Code the owner of the text.
import { join } from "node:path";
import * as vscode from "vscode";
import { applySourceChange, revertForm } from "./bridge";
import { fromHost } from "./messages";
import { designerFileOf, fileKey, isSourceFile } from "./paths";
import { buildCapMilliseconds, isBuildTask, isDotNetDebugSession, Running, taskInfo, type HostState } from "./hoststate";
import { configurationName, Delayed, designerSettings, logFile, logLevel, SaidOnce, type Logging } from "./options";
import { cancelBuildCommand, debuggingChanged, DesignerBuildBar, DesignerEditorProvider, DesignerProblems, DesignerStatusBar, postToDesigners, settingsApplied, toolWindowsChanged, viewType, views, windowFocused } from "./provider";
import { toolWindowIds, ToolWindowProvider } from "./toolwindows";
import { FormDecorationProvider } from "./decorations";
import { mcpEnabled, registerMcp } from "./mcp";
import { setExtensionPath, setMissingRequirementNotice } from "./nativedialog";
import { findDotNet, findProject, isDesignable, isWinFormsNTForm, ServerManager, SupersededStart } from "./server";
import { registerTemplates } from "./templates";
import { checkRequirements, registerDebugging, type DebuggingHost } from "./debugging";

export interface ExtensionApi {
  readonly servers: ServerManager;
  readonly applySourceChange: typeof applySourceChange;
  /** VS Code's state as the designers are told it (the settings, a debug session, a build task). */
  readonly state: () => HostState;
  /** The designers' problems in the Problems view. */
  readonly problems: DesignerProblems;
}

let servers: ServerManager | undefined;

/** How long after the last change of the settings the servers it concerns are restarted, in milliseconds. */
export const optionsDelay = 750;

export function activate(context: vscode.ExtensionContext): ExtensionApi {
  const output = vscode.window.createOutputChannel("WinForms NT Designer");
  // The template pack: installed when missing or older, and the New Project and New Item commands.
  registerTemplates(context, output, () => findDotNet() ?? "dotnet", () => servers!);
  // The .NET SDK and a C# extension (the extension cannot bring them), the debug targets, and F5 in a designer.
  const debuggingHost: DebuggingHost = { dotnet: () => findDotNet() ?? "dotnet", log: (line) => output.appendLine(line), viewType, commandPrefix: "winformsNT", displayName: "WinForms NT Designer" };
  void checkRequirements(context, debuggingHost);
  context.subscriptions.push(...registerDebugging(context, debuggingHost));
  const serverDll = () => {
    const configured = vscode.workspace.getConfiguration("winformsNT.designer").get<string>("serverPath");
    return configured && configured.length > 0 ? configured : join(context.extensionPath, "server", "winforms-nt-designer.dll");
  };
  // The configuration the servers build the projects in: VS Code has no active configuration of its own.
  // A name the server accepts (the setting's pattern is advisory: a workspace's settings.json may hold anything).
  // A value that is not one is said once per value (the setting is read at every start and every change).
  const refusedConfiguration = new SaidOnce((line) => output.appendLine(line));
  const configuration = () => {
    const read = configurationName(vscode.workspace.getConfiguration("winformsNT.designer").get<unknown>("configuration"));
    refusedConfiguration.say(read.problem);
    return read.name;
  };
  // How long a server may take to start listening, read at each start (as in Visual Studio).
  const startTimeout = () => vscode.workspace.getConfiguration("winformsNT.designer").get<unknown>("startTimeout");
  // The servers' log level and file; a log file that cannot be passed is said once per value.
  const refusedLogFile = new SaidOnce((line) => output.appendLine(line));
  const logging = (): Logging => {
    const values = vscode.workspace.getConfiguration("winformsNT.designer");
    const file = logFile(values.get<unknown>("logFile"));
    refusedLogFile.say(file.problem);
    return { logLevel: logLevel(values.get<unknown>("logLevel")), logFile: file.path };
  };
  // The designer options every page is sent when it is ready and when they change.
  const settings = () => {
    const values = vscode.workspace.getConfiguration("winformsNT.designer");
    return designerSettings(values.get<unknown>("gridSize"), values.get<unknown>("snapToGrid"), values.get<unknown>("modernCode"));
  };
  // The .NET debug sessions and the build tasks that run: the designers are read-only while one debugs, and
  // the servers hold their reload while one builds. Both are VS Code's, not a project's: every designer is told. A
  // build task whose end never comes is dropped after ten minutes.
  const debugging = new Running<string>();
  const building = new Running<vscode.TaskExecution>(buildCapMilliseconds, () => postToDesigners(fromHost.buildState(false)));
  // The sessions that run already: VS Code names only the active one, so it and the sessions it is a child of.
  for (let session = vscode.debug.activeDebugSession; session !== undefined; session = session.parentSession) {
    if (isDotNetDebugSession(session)) {
      debugging.add(session.id);
    }
  }

  for (const execution of vscode.tasks.taskExecutions) {
    if (isBuildTask(taskInfo(execution.task))) {
      building.add(execution);
    }
  }

  const state = (): HostState => ({ settings: settings(), debugging: debugging.any, building: building.any });
  const problems = new DesignerProblems();
  // The active designer's selection in the status bar.
  const statusBar = new DesignerStatusBar();
  // The designer server's build in the status bar, with Cancel.
  const buildBar = new DesignerBuildBar();
  // A local workspace's servers run on the user's desktop: editor dialogs as windows of the system, owned by VS Code's
  // window; a remote one's run elsewhere and keep them in the page.
  setExtensionPath(context.extensionPath);
  // python3 is a requirement on Linux: its absence is said once, not only in the log.
  setMissingRequirementNotice((text) => void vscode.window.showWarningMessage(text));
  const manager = new ServerManager(serverDll, (line) => output.appendLine(line), mcpEnabled, configuration, findDotNet() ?? "dotnet", startTimeout, logging, () => vscode.env.remoteName === undefined);
  servers = manager;
  // A setting a server is started with changed: the servers it concerns are restarted at once, a moment after the
  // last change (the Settings editor writes a text while it is typed).
  // Then the designers whose last start failed try again: a setting is the usual reason (a path still being typed).
  const applying = new Delayed(() => {
    manager.applyOptions();
    settingsApplied();
  }, optionsDelay);
  // The designer servers of the workspace's projects with forms start now, in the background: the first
  // build is done by the time a form is opened.
  void prewarm(servers, (line) => output.appendLine(line));
  const active = vscode.window.activeTextEditor;
  void vscode.commands.executeCommand("setContext", "winformsNT.isForm", active !== undefined && isWinFormsNTForm(active.document.uri.fsPath));
  context.subscriptions.push(
    output,
    problems,
    statusBar,
    buildBar,
    vscode.commands.registerCommand(cancelBuildCommand, () => buildBar.cancel()),
    applying,
    building,
    vscode.debug.onDidStartDebugSession((session) => {
      if (isDotNetDebugSession(session) && debugging.add(session.id)) {
        debuggingChanged();
      }
    }),
    vscode.debug.onDidTerminateDebugSession((session) => {
      if (debugging.delete(session.id)) {
        debuggingChanged();
      }
    }),
    vscode.tasks.onDidStartTask((e) => {
      if (isBuildTask(taskInfo(e.execution.task)) && building.add(e.execution)) {
        postToDesigners(fromHost.buildState(true));
      }
    }),
    vscode.tasks.onDidEndTask((e) => {
      if (building.delete(e.execution)) {
        postToDesigners(fromHost.buildState(false));
      }
    }),
    vscode.window.onDidChangeWindowState((window) => {
      if (window.focused) {
        windowFocused();
      }
    }),
    vscode.workspace.onDidChangeConfiguration((e) => {
      if (!e.affectsConfiguration("winformsNT.designer")) {
        return;
      }

      if (e.affectsConfiguration("winformsNT.designer.gridSize") || e.affectsConfiguration("winformsNT.designer.snapToGrid") || e.affectsConfiguration("winformsNT.designer.modernCode")) {
        postToDesigners(fromHost.settings(settings()));
      }

      if (e.affectsConfiguration("winformsNT.designer.toolWindows")) {
        toolWindowsChanged();
      }

      applying.trigger();
    }),
    // Copilot (MCP): the running servers, when winformsNT.designer.mcp is on (VS Code 1.101 and later).
    ...registerMcp(() => findDotNet() ?? "dotnet", serverDll, (context.extension.packageJSON as { version: string }).version),
    // Forms in the Explorer: a badge on the .cs files that open in the designer.
    (() => {
      const decorations = new FormDecorationProvider();
      return vscode.Disposable.from(decorations, vscode.window.registerFileDecorationProvider(decorations));
    })(),
    vscode.window.registerCustomEditorProvider(viewType, new DesignerEditorProvider(servers, state, (line) => output.appendLine(line), problems, statusBar, buildBar, context.extensionUri), { webviewOptions: { retainContextWhenHidden: true } }),
    // The toolbox, properties and outline as tool windows, following the active designer.
    ...(["toolbox", "properties", "outline"] as const).map((kind) =>
      vscode.window.registerWebviewViewProvider(toolWindowIds[kind], new ToolWindowProvider(kind, buildBar), { webviewOptions: { retainContextWhenHidden: true } }),
    ),
    // The title button is offered on winforms-nt forms only.
    vscode.window.onDidChangeActiveTextEditor((e) => void vscode.commands.executeCommand("setContext", "winformsNT.isForm", e !== undefined && isWinFormsNTForm(e.document.uri.fsPath))),
    vscode.commands.registerCommand("winformsNT.openDesigner", async (uri?: vscode.Uri) => {
      const target = uri ?? vscode.window.activeTextEditor?.document.uri;
      if (!target || !isDesignable(target.fsPath)) {
        void vscode.window.showWarningMessage("Open a form's, a user control's or a control's .cs or .vb file to design it.");
        return;
      }

      await vscode.commands.executeCommand("vscode.openWith", target, viewType);
    }),
    // Revert Form: the designer tab's form files go back to what is on disk (File: Revert File reverts the code file only).
    vscode.commands.registerCommand("winformsNT.revertForm", async (uri?: vscode.Uri) => {
      const input = vscode.window.tabGroups.activeTabGroup.activeTab?.input;
      const target = uri ?? (input instanceof vscode.TabInputCustom && input.viewType === viewType ? input.uri : undefined);
      if (target) {
        await revertForm(target.fsPath);
      }
    }),
    // Designer commands for keybindings and the command palette: run in the active designer view.
    ...([["winformsNT.undo", "edit.undo"], ["winformsNT.redo", "edit.redo"], ["winformsNT.delete", "edit.delete"], ["winformsNT.selectAll", "edit.selectAll"]] as const).map(([command, commandId]) =>
      vscode.commands.registerCommand(command, () => views[0]?.post(fromHost.command(commandId))),
    ),
    // Visual Studio's Format menu: align, make same size, spacing, center, order, on the active designer's
    // selection (the primary is the reference), from the command palette and keybindings.
    ...formatCommands.map((id) => vscode.commands.registerCommand(`winformsNT.format.${id}`, () => views[0]?.post(fromHost.command(`format.${id}`)))),
    // Rewrite in Modern C#: the active designer's InitializeComponent, rewritten in place (one undo step).
    ...["rewriteModern", "rewriteModernShort", "convertToXaml", "convertToCode"].map((id) => vscode.commands.registerCommand(`winformsNT.code.${id}`, () => views[0]?.post(fromHost.command(`code.${id}`)))),
  );
  return { servers, applySourceChange, state, problems };
}

/** The server's layout commands (format.*) the command palette offers. */
const formatCommands = ["alignLefts", "alignCenters", "alignRights", "alignTops", "alignMiddles", "alignBottoms", "alignToGrid", "makeSameWidth", "makeSameHeight", "makeSameSize", "sizeToGrid", "horizontalSpacingEqual", "horizontalSpacingIncrease", "horizontalSpacingDecrease", "horizontalSpacingRemove", "verticalSpacingEqual", "verticalSpacingIncrease", "verticalSpacingDecrease", "verticalSpacingRemove", "centerHorizontally", "centerVertically", "bringToFront", "sendToBack"];

export async function deactivate(): Promise<void> {
  await servers?.dispose();
}

/** Starts the servers of up to three winforms-nt projects whose forms VS Code reopened. */
async function prewarm(manager: ServerManager, log: (line: string) => void): Promise<void> {
  try {
    const files = await vscode.workspace.findFiles("**/*.Designer.{cs,vb}", "**/{bin,obj,node_modules,.git}/**", 50);
    // The forms whose tabs VS Code restored (their code file or their designer file).
    const open = new Set<string>();
    for (const tab of vscode.window.tabGroups.all.flatMap((g) => g.tabs)) {
      const input = tab.input as { uri?: vscode.Uri } | undefined;
      if (input?.uri) {
        const file = input.uri.fsPath;
        open.add(fileKey(isSourceFile(file) ? designerFileOf(file) : file));
        open.add(fileKey(file));
      }
    }

    const projects = new Set<string>();
    for (const file of files) {
      // Only winforms-nt projects whose forms are open: a server, a build and an MCP entry each.
      const project = isWinFormsNTForm(file.fsPath) && open.has(fileKey(file.fsPath)) ? findProject(file.fsPath) : null;
      if (project) {
        projects.add(project);
      }

      if (projects.size >= 3) {
        break;
      }
    }

    await Promise.all([...projects].map((project) => manager.get(project).catch((e: unknown) => {
      // Replaced by a restart (a setting changed while it started): the new start is the project's.
      if (!(e instanceof SupersededStart)) {
        log(`The designer server of ${project} did not start: ${String(e)}`);
      }
    })));
  } catch (e) {
    log(`Starting the designer servers failed: ${String(e)}`);
  }
}
