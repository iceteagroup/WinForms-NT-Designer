// Forms in the Explorer: a badge on each .cs file the designer opens (one with a .Designer.cs part), with a
// tooltip, on Explorer rows and editor tabs. VS Code gives file icons to the icon theme only, so a decoration marks
// them instead. Setting winformsNT.designer.formBadge turns it off.
import * as vscode from "vscode";
import { isDesignerFile, isSourceFile } from "./paths";
import { isWinFormsNTForm } from "./server";

// A square in a square (U+25A3), the WinForms NT mark; WPF NT marks its views with a diamond (U+25C8). Not "D", which
// is git's "Deleted" letter in the Explorer.
export const formBadge = "\u25A3";
export const formTooltip = "WinForms form: opens in the WinForms NT Designer";

/** Whether the setting is on (the default). */
export function formBadgeEnabled(): boolean {
  return vscode.workspace.getConfiguration("winformsNT.designer").get<boolean>("formBadge") ?? true;
}

/** The decoration of a file: the badge for a form's .cs (not its .Designer.cs), else none. */
export function formDecoration(path: string): { badge: string; tooltip: string } | undefined {
  if (!isSourceFile(path) || isDesignerFile(path) || !isWinFormsNTForm(path)) {
    return undefined;
  }

  return { badge: formBadge, tooltip: formTooltip };
}

export class FormDecorationProvider implements vscode.FileDecorationProvider, vscode.Disposable {
  private readonly changed = new vscode.EventEmitter<vscode.Uri | vscode.Uri[] | undefined>();
  private readonly disposables: vscode.Disposable[] = [this.changed];

  readonly onDidChangeFileDecorations = this.changed.event;

  constructor() {
    // A .Designer.cs that appears or goes changes its form's badge.
    const watcher = vscode.workspace.createFileSystemWatcher("**/*.[Dd]esigner.{cs,vb}");
    const form = (uri: vscode.Uri) => this.changed.fire(vscode.Uri.file(uri.fsPath.replace(/\.designer\.(cs|vb)$/i, ".$1")));
    this.disposables.push(
      watcher,
      watcher.onDidCreate(form),
      watcher.onDidDelete(form),
      vscode.workspace.onDidChangeConfiguration((e) => {
        if (e.affectsConfiguration("winformsNT.designer.formBadge")) {
          this.changed.fire(undefined);
        }
      }),
    );
  }

  provideFileDecoration(uri: vscode.Uri): vscode.FileDecoration | undefined {
    if (uri.scheme !== "file" || !formBadgeEnabled()) {
      return undefined;
    }

    const decoration = formDecoration(uri.fsPath);
    return decoration ? new vscode.FileDecoration(decoration.badge, decoration.tooltip, new vscode.ThemeColor("winformsNT.formBadge")) : undefined;
  }

  dispose(): void {
    for (const d of this.disposables) {
      d.dispose();
    }
  }
}
