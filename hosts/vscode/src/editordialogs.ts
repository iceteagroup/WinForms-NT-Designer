// The editors' dialogs in a modal editor of VS Code's, on every platform: VS Code cannot be made to wait for another
// process's window everywhere (not on Wayland, nor on macOS). The designer's page gives a dialog to show
// (editorDialog); a page of its own, attached to the open editor, shows it in the modal editor. Closing that editor, by
// its X or a click outside it, cancels the dialog. Where VS Code has no modal editors, or they are turned off, the
// designer's page shows the dialog itself.
import * as vscode from "vscode";
import { modalEditorsAvailable, modalSize } from "./modaleditors";
import { fromHost, toHost, type ToHostMessage } from "./messages";
import { panelPage } from "./pages";
import { toolWindowUrl } from "./toolwindows";

export const editorDialogViewType = "winformsNT.editorDialog";

const scheme = "winformsnt-dialog";

/** The editor group argument that is VS Code's modal editor (MODAL_GROUP). */
const modalGroup = -4;

type EditorDialogMessage = Extract<ToHostMessage, { type: "editorDialog" }>;

/** The designer whose page gave a dialog. */
export interface DialogOwner {
  post: (message: unknown) => void;
  readonly base: string;
  readonly token: string;
}

interface OpenDialog {
  readonly owner: DialogOwner;
  readonly message: EditorDialogMessage;
  readonly times: number;
  readonly uri: vscode.Uri;
  panel: vscode.WebviewPanel | null;
}

export class EditorDialogs implements vscode.CustomReadonlyEditorProvider, vscode.Disposable {
  /** The dialogs shown or about to be, by their address. */
  private readonly open = new Map<string, OpenDialog>();

  constructor(private readonly log: (line: string) => void) {}

  register(): vscode.Disposable {
    return vscode.window.registerCustomEditorProvider(editorDialogViewType, this, { webviewOptions: { retainContextWhenHidden: true } });
  }

  /** Shows a designer's dialog, or has its page show it. */
  async show(owner: DialogOwner, message: EditorDialogMessage): Promise<void> {
    if (!modalEditorsAvailable(vscode.version, vscode.workspace.getConfiguration("workbench.editor").get<unknown>("useModal"))) {
      owner.post(fromHost.editorDialog(message.editorId, "show"));
      return;
    }

    await this.openDialog(owner, message, 0);
  }

  /** Opens a dialog's modal editor; <c>times</c> tells the editors of one dialog apart. */
  private async openDialog(owner: DialogOwner, message: EditorDialogMessage, times: number): Promise<void> {
    // VS Code shows the folder beside the title: the component.
    const name = (text: string) => text.replace(/[\\/]/g, "_");
    const uri = vscode.Uri.from({ scheme, path: `${name(message.component)}/${name(message.property)}.${scheme}`, query: `${owner.base}#${message.editorId}#${times}` });
    const dialog: OpenDialog = { owner, message, times, uri, panel: null };
    this.open.set(uri.toString(), dialog);
    try {
      await this.openModal(uri, { size: modalSize(message) });
    } catch (error) {
      this.log(`The dialog could not be shown in a modal editor: ${error instanceof Error ? error.message : String(error)}`);
    }

    if (dialog.panel === null && this.open.delete(uri.toString())) {
      owner.post(fromHost.editorDialog(message.editorId, "show"));
    }
  }

  /**
   * A dialog moved to a tab goes on in a new modal editor. Not in the same one moved back: its page then gets no keys.
   * The new page takes the dialog over from the one in the tab, which closes after that.
   */
  private async showAgain(dialog: OpenDialog, tab: vscode.WebviewPanel): Promise<void> {
    await this.openDialog(dialog.owner, dialog.message, dialog.times + 1);
    tab.dispose();
  }

  /** The command behind vscode.openWith, which passes no modal editor's options. */
  private openModal(uri: vscode.Uri, modal: { size?: { width: number; height: number }; maximized?: boolean }): Thenable<unknown> {
    return vscode.commands.executeCommand("_workbench.openWith", uri, editorDialogViewType, [modalGroup, { modal }]);
  }

  /** A dialog has ended (its OK, its Cancel), or its designer has: its modal editor closes. */
  closed(owner: DialogOwner, editorId?: number): void {
    for (const [key, dialog] of [...this.open]) {
      if (dialog.owner === owner && (editorId === undefined || dialog.message.editorId === editorId)) {
        this.open.delete(key);
        dialog.panel?.dispose();
      }
    }
  }

  openCustomDocument(uri: vscode.Uri): vscode.CustomDocument {
    return { uri, dispose: () => undefined };
  }

  resolveCustomEditor(document: vscode.CustomDocument, panel: vscode.WebviewPanel): void {
    const key = document.uri.toString();
    const dialog = this.open.get(key);
    if (!dialog) {
      // Ended before its editor was there.
      panel.dispose();
      return;
    }

    dialog.panel = panel;
    panel.title = dialog.message.property;
    panel.webview.options = { enableScripts: true };
    const kind = vscode.window.activeColorTheme.kind;
    const theme = kind === vscode.ColorThemeKind.Light || kind === vscode.ColorThemeKind.HighContrastLight ? "light" : "dark";
    panel.webview.onDidReceiveMessage((data: unknown) => {
      const message = toHost(data);
      if (message?.type === "editorDialogRoom") {
        // An open modal editor takes no other size: the whole window, and back.
        void this.openModal(dialog.uri, { maximized: message.needed });
      }
    });
    // VS Code's button that moves a modal editor to a tab would let the window be used under the dialog: back it goes.
    const modalColumn = panel.viewColumn;
    panel.onDidChangeViewState(() => {
      if (panel.viewColumn !== undefined && panel.viewColumn !== modalColumn && this.open.delete(key)) {
        void this.showAgain(dialog, panel);
      }
    });
    panel.onDidDispose(() => {
      if (this.open.delete(key)) {
        // Closed by the user (its X, a click outside it): the dialog's Cancel.
        dialog.owner.post(fromHost.editorDialog(dialog.message.editorId, "cancel"));
      }
    });
    panel.webview.html = panelPage(toolWindowUrl(dialog.owner.base, "editor", dialog.message.editorId, theme, dialog.owner.token, vscode.env.language), new URL(dialog.owner.base).origin);
  }

  dispose(): void {
    for (const dialog of [...this.open.values()]) {
      dialog.panel?.dispose();
    }
  }
}
