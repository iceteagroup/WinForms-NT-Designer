// The designer as a VS Code custom editor (Phase 10). The webview shows the web client, served by the project's
// designer server, in an iframe (through asExternalUri, so Remote SSH and WSL forward the port); the webview's script
// relays messages between the iframe and the extension, and a DocumentFollower keeps VS Code's documents the truth.
// A designer whose server stopped, or did not start, says so and offers Restart (as in Visual Studio).
// The designers are also told VS Code's state (its settings, a debug session, a build: D-260), and their
// problems go to the Problems view.
import * as path from "node:path";
import * as vscode from "vscode";
import { currentText, DocumentFollower } from "./bridge";
import type { EditorDialogs } from "./editordialogs";
import { problems, problemSource, ProblemStore, type Problem } from "./diagnostics";
import type { HostState } from "./hoststate";
import { fromHost, type HostDiagnostic } from "./messages";
import { designerPage, statusPage } from "./pages";
import { projectFile } from "./paths";
import { SelectionStatus } from "./selectionstatus";
import { toggleToolWindow } from "./toolwindows";
import { BuildStatus, plainMessage, plainStatus, type BuildLine } from "./buildstatus";
import { findProject, type RunningServer, type ServerManager } from "./server";
import { DesignerSession } from "./session";

export { projectFile };

export const viewType = "winformsNT.designer";

/** An open designer view: how to post to its client, and (once ready) its document on its server. */
export interface DesignerView {
  post: (message: unknown) => void;
  /** The server's address as the webview reaches it (asExternalUri) and the session token. */
  base: string;
  token: string;
  /** The project's folder (the files the client may ask to open). */
  projectDirectory: string;
  /** The designed document's id on the server, once the client is ready; null before. */
  documentId: number | null;
}

/** The open designer views, the active one first (the commands and the tool windows follow it). */
export const views: DesignerView[] = [];

const viewsChanged = new vscode.EventEmitter<void>();

/** Fired when the active designer view or its document changes (the tool windows follow). */
export const onViewsChanged = viewsChanged.event;

/** The open designers (also one whose page is not shown yet): each one's session and panel. */
const panels = new Map<DesignerSession<RunningServer>, vscode.WebviewPanel>();

/** The settings the servers are started with were applied: the designers whose last start failed try again. */
export function settingsApplied(): void {
  for (const session of panels.keys()) {
    void session.settingsApplied();
  }
}

/**
 * The setting toolWindows changed: the open designers show their pages again, with their own panels or without, and
 * the tool windows' container opens when they are turned on.
 */
export function toolWindowsChanged(): void {
  toolWindowsShown = toolWindowsEnabled() && panels.size > 0;
  if (toolWindowsShown) {
    void vscode.commands.executeCommand("workbench.view.extension.winformsNT").then(() => vscode.commands.executeCommand("workbench.action.focusActiveEditorGroup"));
  }

  for (const session of panels.keys()) {
    void session.pageSettingsChanged();
  }
}

/** A debug session started, or the last one ended: every designer tells its page (read-only while debugging). */
export function debuggingChanged(): void {
  for (const session of panels.keys()) {
    session.debuggingChanged();
  }
}

/** VS Code's window has the focus again: the active designer is the one the user came back to. */
export function windowFocused(): void {
  for (const [session, panel] of panels) {
    if (panel.active) {
      session.activated();
    }
  }
}

/** Sends a message to every designer page (a setting or a state of VS Code that changed). */
export function postToDesigners(message: unknown): void {
  for (const view of views) {
    view.post(message);
  }
}

/** Opens one of the project's files beside the designer, at a line (1-based) when given. */
export async function openProjectFile(projectDirectory: string, file: string, line?: number, column?: number): Promise<void> {
  const target = projectFile(projectDirectory, file);
  if (target) {
    const at = typeof line === "number" && line > 0 ? line - 1 : 0;
    // At the column too when there is one: an error page's place opens at the error.
    const position = new vscode.Position(at, typeof column === "number" && column > 0 ? column - 1 : 0);
    await vscode.window.showTextDocument(vscode.Uri.file(target), { viewColumn: codeColumn(target), preview: false, selection: new vscode.Range(position, position) });
  }
}

/**
 * Where a file of the form's code opens: in the group that shows it already as text; else in another group than the
 * designer's (the first one); beside the designer, in a new group, only when it is alone.
 */
function codeColumn(file: string): vscode.ViewColumn {
  const groups = vscode.window.tabGroups.all;
  const showing = groups.find((g) => g.tabs.some((t) => t.input instanceof vscode.TabInputText && isSamePath(t.input.uri.fsPath, file)));
  if (showing) {
    return showing.viewColumn;
  }

  const other = groups.find((g) => !g.isActive);
  return other?.viewColumn ?? vscode.ViewColumn.Beside;
}

function isSamePath(a: string, b: string): boolean {
  return process.platform === "win32" || process.platform === "darwin" ? a.toLowerCase() === b.toLowerCase() : a === b;
}

/**
 * An agent's open_document (MCP): the form's file in the designer, only a file of the project. A .Designer.cs opens
 * its form's .cs, as the designer opens forms by their code file.
 */
export async function openProjectDesigner(projectDirectory: string, file: string): Promise<void> {
  const target = projectFile(projectDirectory, file.replace(/\.Designer\.(cs|vb)$/i, ".$1"));
  if (target) {
    await vscode.commands.executeCommand("vscode.openWith", vscode.Uri.file(target), viewType);
  }
}

/** Whether the designer pages leave the toolbox, properties and outline to the tool windows (the setting toolWindows). */
let toolWindowsShown = false;

export function toolWindowsEnabled(): boolean {
  return vscode.workspace.getConfiguration("winformsNT.designer").get<boolean>("toolWindows", true);
}

/**
 * The designers' problems in VS Code's Problems view: one DiagnosticCollection for the extension, filled
 * from each designer's list (diagnostics.ts says what is shown and on which file).
 */
export class DesignerProblems implements vscode.Disposable {
  private readonly collection = vscode.languages.createDiagnosticCollection("winformsNT");
  private readonly store = new ProblemStore<object>();
  private disposed = false;

  /** Replaces a designer's problems with its page's list; null: the designer has none any more (closed, its page gone). */
  update(designer: object, formFile: string, projectDirectory: string, diagnostics: readonly HostDiagnostic[] | null): void {
    if (this.disposed) {
      // The extension is being deactivated: the designers that close now have nothing left to remove.
      return;
    }

    const changed = diagnostics === null ? this.store.delete(designer) : this.store.set(designer, problems(formFile, projectDirectory, diagnostics));
    for (const file of changed) {
      const list = this.store.of(file);
      const uri = vscode.Uri.file(file);
      if (list.length === 0) {
        this.collection.delete(uri);
      } else {
        this.collection.set(uri, list.map(toDiagnostic));
      }
    }
  }

  dispose(): void {
    this.disposed = true;
    this.collection.dispose();
  }
}

function toDiagnostic(problem: Problem): vscode.Diagnostic {
  // An empty range: VS Code marks the word at the position.
  const diagnostic = new vscode.Diagnostic(
    new vscode.Range(problem.line, problem.column, problem.line, problem.column),
    problem.message,
    problem.severity === "error" ? vscode.DiagnosticSeverity.Error : problem.severity === "warning" ? vscode.DiagnosticSeverity.Warning : vscode.DiagnosticSeverity.Information,
  );
  diagnostic.code = problem.code;
  diagnostic.source = problemSource;
  return diagnostic;
}

/**
 * The active designer's primary selection in VS Code's status bar: one item,
 * shown while a designer is the active editor and has something selected (selectionstatus.ts says which text).
 */
export class DesignerStatusBar implements vscode.Disposable {
  private readonly item = vscode.window.createStatusBarItem("winformsNT.selection", vscode.StatusBarAlignment.Right, 200);
  /** The designers' texts and the active one. */
  readonly selections = new SelectionStatus<object>((text) => this.show(text));
  private disposed = false;

  constructor() {
    this.item.name = "WinForms NT Designer: Selection";
    this.item.tooltip = "The selected control: its name, its Location in its parent and its Size";
  }

  private show(text: string | null): void {
    if (this.disposed) {
      // The extension is being deactivated: the designers that close now have nothing left to hide.
      return;
    }

    if (text === null) {
      this.item.hide();
    } else {
      this.item.text = text;
      this.item.show();
    }
  }

  dispose(): void {
    this.disposed = true;
    this.item.dispose();
  }
}

/** The command of the status bar's build item: cancels the build the item shows, when it can be. */
export const cancelBuildCommand = "winformsNT.cancelBuild";

/**
 * The designer server's build in VS Code's status bar: the designer's page has no status line. One item at
 * the left, where VS Code shows its own progress, with its spinner: "Building the project… 12 s". While the build
 * is one a designer asked for, a click on the item cancels it (so does the command WinForms NT: Designer: Cancel
 * Build); buildstatus.ts says which designer's line is shown.
 */
export class DesignerBuildBar implements vscode.Disposable {
  private readonly item = vscode.window.createStatusBarItem("winformsNT.build", vscode.StatusBarAlignment.Left, 0);
  /** The pages' lines (the designers', a toolbox tool window's own); the key is the page's view, which Cancel is posted to. */
  readonly builds = new BuildStatus<{ post: (message: unknown) => void }>((line) => this.show(line));
  private disposed = false;

  constructor() {
    this.item.name = "WinForms NT Designer: Build";
  }

  /** Cancels the build shown, in each designer whose page can cancel its own. */
  cancel(): void {
    for (const view of this.builds.cancellable) {
      view.post(fromHost.cancelBuild());
    }
  }

  private show(line: BuildLine | null): void {
    if (this.disposed) {
      return;
    }

    // The command is offered (the palette, a keybinding) only while there is a build to cancel.
    void vscode.commands.executeCommand("setContext", "winformsNT.buildCancellable", line?.cancellable === true);
    if (line === null) {
      this.item.hide();
      return;
    }

    // The line is the page's text: nothing of it is an icon of the status bar.
    const text = plainStatus(line.text);
    this.item.text = `$(sync~spin) ${text}`;
    this.item.tooltip = line.cancellable ? "The designer builds the project. Click to cancel the build." : "The designer builds the project.";
    this.item.command = line.cancellable ? cancelBuildCommand : undefined;
    this.item.accessibilityInformation = line.cancellable ? { label: `${text}. Cancel the build`, role: "button" } : { label: text };
    this.item.show();
  }

  dispose(): void {
    this.disposed = true;
    this.item.dispose();
  }
}

export class DesignerEditorProvider implements vscode.CustomTextEditorProvider {
  constructor(
    private readonly servers: ServerManager,
    /** VS Code's state, which a ready page is sent. */
    private readonly state: () => HostState,
    private readonly log: (line: string) => void,
    private readonly problems: DesignerProblems,
    private readonly statusBar: DesignerStatusBar,
    private readonly buildBar: DesignerBuildBar,
    private readonly dialogs: EditorDialogs,
    /** The extension's folder, for the tab's icon. */
    private readonly extensionUri?: vscode.Uri,
  ) {}

  async resolveCustomTextEditor(document: vscode.TextDocument, panel: vscode.WebviewPanel): Promise<void> {
    if (this.extensionUri) {
      // The WinForms NT mark on the designer's tab (where VS Code shows a custom editor's own icon).
      panel.iconPath = {
        light: vscode.Uri.joinPath(this.extensionUri, "media", "designer-light.svg"),
        dark: vscode.Uri.joinPath(this.extensionUri, "media", "designer-dark.svg"),
      };
    }
    const file = document.uri.fsPath;
    const project = findProject(file);
    if (!project) {
      panel.webview.html = statusPage("This file is not in a .NET project (no .csproj or .vbproj above it).", false);
      return;
    }

    panel.webview.options = { enableScripts: true };
    // The first designer of a session shows its tool windows: their container stays closed otherwise, and the
    // page's own panels are hidden while the tool windows are on. The designer keeps the focus.
    if (toolWindowsEnabled() && !toolWindowsShown) {
      toolWindowsShown = true;
      void vscode.commands.executeCommand("workbench.view.extension.winformsNT").then(() => panel.reveal(panel.viewColumn, false));
    }

    const view: DesignerView = { post: (message: unknown) => void panel.webview.postMessage(message), base: "", token: "", projectDirectory: path.dirname(project), documentId: null };
    const follower = new DocumentFollower(file, view.post);
    // The designer's states (starting, shown, stopped or failed with Restart) are the session's (session.ts).
    const session = new DesignerSession<RunningServer>({
      file,
      projectName: path.basename(project),
      server: () => this.servers.get(project),
      showDesigner: async (server, current) => {
        const local = vscode.Uri.parse(`http://127.0.0.1:${server.port}/`);
        const external = await vscode.env.asExternalUri(local);
        if (!current()) {
          return;
        }

        const theme = vscode.window.activeColorTheme.kind === vscode.ColorThemeKind.Light || vscode.window.activeColorTheme.kind === vscode.ColorThemeKind.HighContrastLight ? "light" : "dark";
        const base = external.toString(true).replace(/\/?$/, "/");
        const panels = toolWindowsEnabled() ? "&panels=hidden" : "";
        // The designer in VS Code's display language.
        const url = `${base}?open=${encodeURIComponent(file)}&host=vscode&status=host&theme=${theme}${panels}&dialogs=host&lang=${encodeURIComponent(vscode.env.language)}#token=${server.token}`;
        // A new page: the dialogs of the last one are gone.
        this.dialogs.closed(view);
        view.base = base;
        view.token = server.token;
        panel.webview.html = designerPage(url, external.toString(true));
        if (!views.includes(view)) {
          views.unshift(view);
        }

        viewsChanged.fire();
      },
      showStatus: (text, restart) => {
        panel.webview.html = statusPage(text, restart);
      },
      documentChanged: (documentId) => {
        view.documentId = documentId;
        viewsChanged.fire();
      },
      // The documents of the form's own kind of place: "file" locally, "vscode-remote" over Remote SSH, WSL and
      // containers (the extension runs on the remote side, where fsPath is the file's path).
      openDocuments: () =>
        vscode.workspace.textDocuments.filter((d) => d.uri.scheme === document.uri.scheme && d.isDirty).map((d) => ({ path: d.uri.fsPath, text: d.getText(), dirty: true })),
      post: view.post,
      apply: (changed, edits) => follower.change(changed, edits),
      other: async (message) => {
        if (message.type === "toolWindow") {
          // The designer asks for a panel: its tool window. The toolbar's buttons (toggle) also close it when it is on
          // screen.
          if (message.toggle) {
            await toggleToolWindow(message.panel);
          } else {
            await vscode.commands.executeCommand(`winformsNT.${message.panel}.focus`);
          }
        } else if (message.type === "editorDialog") {
          // An editor's dialog in a modal editor of VS Code's.
          await this.dialogs.show(view, message);
        } else if (message.type === "editorDialogClosed") {
          this.dialogs.closed(view, message.editorId);
        } else if (message.type === "saveRequested") {
          // Ctrl+S in the designer: the form's documents are saved, as VS Code's Save would.
          await follower.saveForm();
        } else if (message.type === "openDesigner") {
          // An agent's open_document: the form in this designer, only a file of the project.
          await openProjectDesigner(view.projectDirectory, message.path);
        } else if (message.type === "openFile") {
          // View Code and event handlers: a text editor beside the designer, only for the project's own files.
          await openProjectFile(view.projectDirectory, message.path, message.line, message.column);
        }
      },
      state: this.state,
      log: this.log,
      text: currentText,
      warn: (text) => void vscode.window.showWarningMessage(text),
      // The view is the designer's key: its problems are replaced by each list and leave with it.
      problems: (diagnostics) => this.problems.update(view, file, view.projectDirectory, diagnostics),
      selection: (text) => this.statusBar.selections.set(view, text),
      build: (text, cancellable) => this.buildBar.builds.set(view, text, cancellable),
      // What the page's status line showed and nothing else does (a refused request): VS Code's own notification.
      notice: (severity, message) => void (severity === "error" ? vscode.window.showErrorMessage(plainMessage(message)) : vscode.window.showInformationMessage(plainMessage(message))),
      reloaded: (changed, text) => follower.reloaded(changed, text),
      dirtyParts: () => follower.dirtyParts(),
    });
    panels.set(session, panel);
    const exits = this.servers.onDidExit((exited, exitCode) => session.serverExited(exited, exitCode));
    // A setting the project's server is started with changed: the designer follows the new server.
    const restarts = this.servers.onDidRestart((restarted) => {
      if (restarted === project) {
        void session.restarted();
      }
    });
    // The status bar shows the selection of the designer that is the active editor (a new designer is).
    this.statusBar.selections.activate(view, panel.active);
    panel.onDidChangeViewState(() => {
      this.statusBar.selections.activate(view, panel.active);
      if (panel.active) {
        // The designer the user works in, for the MCP tools.
        view.post(fromHost.active());
        // Back in this designer: a change VS Code refused may be tried again.
        session.activated();
        if (views[0] !== view && views.includes(view)) {
          views.splice(views.indexOf(view), 1);
          views.unshift(view);
          viewsChanged.fire();
        }
      }
    });
    panel.webview.onDidReceiveMessage((message: unknown) => session.message(message));
    panel.onDidDispose(() => {
      session.dispose();
      this.dialogs.closed(view);
      panels.delete(session);
      exits.dispose();
      restarts.dispose();
      follower.dispose();
      this.statusBar.selections.delete(view);
      this.buildBar.builds.set(view, null, false);
      if (views.includes(view)) {
        views.splice(views.indexOf(view), 1);
        viewsChanged.fire();
      }
    });
    await session.start();
  }
}
