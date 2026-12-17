// The toolbox, properties and outline as VS Code views (tool windows, beside the editors). Each shows the web client's
// panel attached to the active designer's document (?view=...&attach=...); the property grid opens its editors
// there. The toolbox's choice goes to the active designer, which arms its placing tool.
import * as vscode from "vscode";
import { fromHost, toHost } from "./messages";
import { plainMessage } from "./buildstatus";
import { panelPage } from "./pages";
import { onViewsChanged, openProjectFile, views, type DesignerBuildBar } from "./provider";
import { ownNativeDialog } from "./nativedialog";

export type ToolWindowKind = "toolbox" | "properties" | "outline";

export const toolWindowIds: Record<ToolWindowKind, string> = {
  toolbox: "winformsNT.toolbox",
  properties: "winformsNT.properties",
  outline: "winformsNT.outline",
};

/** The address of a tool window's page: the panel attached to a document of the designer server. */
export function toolWindowUrl(base: string, kind: ToolWindowKind, documentId: number, theme: "light" | "dark", token: string, language?: string): string {
  return `${base}?view=${kind}&attach=${documentId}&host=vscode&status=host&theme=${theme}${language ? `&lang=${encodeURIComponent(language)}` : ""}#token=${token}`;
}

/** The tool windows' providers, by kind (one each). */
const providers = new Map<ToolWindowKind, ToolWindowProvider>();

/**
 * The designer toolbar's toolbox, properties and outline buttons: the tool window is hidden when it is on screen (as
 * its Hide command does), and opened otherwise, with the focus left in the designer.
 */
export async function toggleToolWindow(kind: ToolWindowKind): Promise<void> {
  if (providers.get(kind)?.visible) {
    await vscode.commands.executeCommand(`${toolWindowIds[kind]}.removeView`);
  } else {
    await vscode.commands.executeCommand(`${toolWindowIds[kind]}.focus`);
    await vscode.commands.executeCommand("workbench.action.focusActiveEditorGroup");
  }
}

export class ToolWindowProvider implements vscode.WebviewViewProvider {
  private view: vscode.WebviewView | null = null;
  private shown: string | null = null;

  /** The page's own build (the toolbox's Refresh), in the status bar with Cancel: Cancel comes back to the page. */
  private readonly buildKey = { post: (message: unknown) => void this.view?.webview.postMessage(message) };

  constructor(
    private readonly kind: ToolWindowKind,
    private readonly buildBar?: DesignerBuildBar,
  ) {
    providers.set(kind, this);
    onViewsChanged(() => this.render());
  }

  /** Whether the tool window is on screen. */
  get visible(): boolean {
    return this.view?.visible ?? false;
  }

  resolveWebviewView(webviewView: vscode.WebviewView): void {
    this.view = webviewView;
    this.shown = null;
    webviewView.webview.options = { enableScripts: true };
    webviewView.webview.onDidReceiveMessage(async (data: unknown) => {
      const active = views[0];
      const message = toHost(data);
      if (message?.type === "addTool") {
        // A double click in the toolbox: the active designer adds the item.
        active?.post(fromHost.addTool(message.itemId));
      } else if (message?.type === "toolDrop") {
        // A drag from the toolbox let go somewhere on the screen: the designer under that point adds the item.
        for (const view of views) {
          view.post(fromHost.toolDrop(message.itemId, message.screenX, message.screenY));
        }
      } else if (message?.type === "tool") {
        active?.post(fromHost.tool(message.itemId));
      } else if (message?.type === "openFile" && active) {
        await openProjectFile(active.projectDirectory, message.path, message.line, message.column);
      } else if (message?.type === "nativeDialog") {
        // An editor's dialog opened from a tool window as a window of the system: modal over VS Code.
        ownNativeDialog(message.handle, () => undefined);
      } else if (message?.type === "buildProgress") {
        this.buildBar?.builds.set(this.buildKey, message.text, message.cancellable);
      } else if (message?.type === "toolWindow") {
        // The outline's menu asks for the properties: their tool window.
        await (message.toggle ? toggleToolWindow(message.panel) : vscode.commands.executeCommand(`${toolWindowIds[message.panel]}.focus`));
      } else if (message?.type === "notice") {
        // What a tool window's page has to say that nothing else shows: VS Code's own notification.
        void (message.severity === "error" ? vscode.window.showErrorMessage(plainMessage(message.message)) : vscode.window.showInformationMessage(plainMessage(message.message)));
      }
    });
    webviewView.onDidDispose(() => {
      this.view = null;
      this.buildBar?.builds.set(this.buildKey, null, false);
    });
    this.render();
  }

  /** Shows the active designer's document (again only when it changed: the page keeps its state). */
  private render(): void {
    const webview = this.view?.webview;
    if (!webview) {
      return;
    }

    const active = views[0];
    if (!active || active.documentId === null) {
      this.shown = null;
      webview.html = message(`Open a form in the WinForms NT Designer to see its ${this.kind}.`);
      return;
    }

    const theme = vscode.window.activeColorTheme.kind === vscode.ColorThemeKind.Light || vscode.window.activeColorTheme.kind === vscode.ColorThemeKind.HighContrastLight ? "light" : "dark";
    const url = toolWindowUrl(active.base, this.kind, active.documentId, theme, active.token, vscode.env.language);
    if (url === this.shown) {
      return;
    }

    this.shown = url;
    webview.html = panelPage(url, new URL(active.base).origin);
  }
}

function message(text: string): string {
  return `<!doctype html><html><body style="font-family: var(--vscode-font-family); color: var(--vscode-foreground); padding: 8px"><p>${escape(text)}</p></body></html>`;
}

function escape(text: string): string {
  return text.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
}
