// The text bridge between a designer webview and VS Code's documents (Phase 10). The designer's edits arrive as
// UTF-16 ranges of a file's text and are applied as one WorkspaceEdit each, so VS Code's undo, dirty state and save
// include them; a change of those documents that did not come from the designer goes back to it as a reload. The
// documents are the form's three files, its XAML file (Form1.Designer.xaml) and its culture files (Form1.it.resx).
import { existsSync, statSync } from "node:fs";
import { basename, dirname } from "node:path";
import * as vscode from "vscode";
import { ChangeQueue, fileStep, isReadOnlyMode, PartSync, type ApplyResult } from "./editgate";
import { fromHost, type TextEditDto } from "./messages";
import { designFiles, fileKey, formFiles, isCultureFile } from "./paths";

export { formFiles };
export type { TextEditDto };

/** Applies a designer change to a file's document (opened if needed), as one WorkspaceEdit. */
export async function applySourceChange(path: string, edits: readonly TextEditDto[]): Promise<boolean> {
  return (await applyChange(path, edits)).applied;
}

/**
 * Applies a designer change and says what became of it (editgate.ts decides what follows): applied when VS Code says
 * it took the edit. Otherwise the result has the document's text as VS Code has it, which the designer is set back
 * to; a file that cannot be opened has none.
 */
export async function applyChange(path: string, edits: readonly TextEditDto[], part?: PartSync, followed = false): Promise<ApplyResult> {
  const uri = vscode.Uri.file(path);
  // A file of the form that the designer creates (a form's first .resx, a language's first value, the XAML of a form
  // converted to it): made
  // with its text, as one WorkspaceEdit, so VS Code's undo takes both back.
  if (followed && uri.scheme === "file" && fileStep(path, existsSync(uri.fsPath), edits, null) === "create") {
    try {
      const create = new vscode.WorkspaceEdit();
      create.createFile(uri, { ignoreIfExists: true });
      create.insert(uri, new vscode.Position(0, 0), edits[0]!.newText);
      return (await vscode.workspace.applyEdit(create)) ? { applied: true } : { applied: false, text: null, error: "the file could not be created" };
    } catch (error) {
      return { applied: false, text: null, error: error instanceof Error ? error.message : String(error) };
    }
  }

  let document: vscode.TextDocument;
  try {
    document = await vscode.workspace.openTextDocument(uri);
  } catch (error) {
    return { applied: false, text: null, error: error instanceof Error ? error.message : String(error) };
  }

  // The undo of the change that created it leaves the file no text: it goes, as the designer's own save removes it.
  if (followed && fileStep(path, true, edits, document.getText()) === "remove") {
    try {
      const remove = new vscode.WorkspaceEdit();
      remove.deleteFile(uri, { ignoreIfNotExists: true });
      return (await vscode.workspace.applyEdit(remove)) ? { applied: true } : { applied: false, text: document.getText(), readOnly: isReadOnly(uri) };
    } catch (error) {
      return { applied: false, text: document.getText(), error: error instanceof Error ? error.message : String(error) };
    }
  }

  // Another file of the form's class: only when the document has the text the designer computed from.
  if (part && !part.accepts(document.uri.fsPath, document.getText(), document.isDirty)) {
    return { applied: false, text: document.getText(), unknownText: true };
  }

  try {
    if (await applyTo(document, edits)) {
      part?.agree(document.uri.fsPath, document.getText());
      return { applied: true };
    }

    return { applied: false, text: document.getText(), readOnly: isReadOnly(document.uri) };
  } catch (error) {
    return { applied: false, text: document.getText(), error: error instanceof Error ? error.message : String(error), readOnly: isReadOnly(document.uri) };
  }
}

/**
 * Whether a file that VS Code did not change is read-only as far as the extension can tell: its file system, or the
 * file's mode on disk (the extension runs where the file is). A file VS Code alone holds read-only
 * (files.readonlyInclude) is not seen: its refusals do not make the designer read-only.
 */
function isReadOnly(uri: vscode.Uri): boolean {
  if (vscode.workspace.fs.isWritableFileSystem(uri.scheme) === false) {
    return true;
  }

  try {
    return isReadOnlyMode(statSync(uri.fsPath).mode);
  } catch {
    return false;
  }
}

/** A file's text as VS Code has it, or null when it cannot be opened. */
export async function currentText(path: string): Promise<string | null> {
  try {
    return (await vscode.workspace.openTextDocument(vscode.Uri.file(path))).getText();
  } catch {
    return null;
  }
}

/** Applies the edits to the document as one WorkspaceEdit; false when VS Code refused it. */
function applyTo(document: vscode.TextDocument, edits: readonly TextEditDto[]): Thenable<boolean> {
  const edit = new vscode.WorkspaceEdit();
  // The edits are sequential (each one's offsets are in the text after the previous ones): apply them one at a time.
  let text = document.getText();
  for (const e of edits) {
    text = text.slice(0, e.start) + e.newText + text.slice(e.end);
  }

  if (edits.length === 1) {
    const only = edits[0]!;
    edit.replace(document.uri, new vscode.Range(document.positionAt(only.start), document.positionAt(only.end)), only.newText);
  } else {
    edit.replace(document.uri, new vscode.Range(document.positionAt(0), document.positionAt(document.getText().length)), text);
  }

  return vscode.workspace.applyEdit(edit);
}

/** The designer's changes, applied one after another (all views: two may change the same files). */
const changes = new ChangeQueue();

/** What the designers and VS Code agree on for the files that are not a form's own three (all views). */
const parts = new PartSync();

/**
 * Follows a form's documents for one designer view: changes made by the designer (while <c>applying</c>) are its own;
 * any other change is sent to it as a reload, and a save tells it the files are saved.
 */
export class DocumentFollower implements vscode.Disposable {
  private applying = 0;
  private saving = 0;
  /** The files that are not the form's own that this designer changed (settings, project resources, other parts). */
  private readonly changedParts = new Set<string>();
  private readonly subscriptions: vscode.Disposable[];
  private readonly files: Set<string>;

  constructor(private readonly file: string, private readonly post: (message: unknown) => void) {
    this.files = new Set(designFiles(file).map((f) => fileKey(vscode.Uri.file(f).fsPath)));
    this.subscriptions = [
      vscode.workspace.onDidChangeTextDocument((e) => {
        if (this.applying === 0 && e.contentChanges.length > 0 && this.owns(e.document)) {
          this.post(fromHost.reload(e.document.uri.fsPath, e.document.getText()));
        }
      }),
      vscode.workspace.onDidSaveTextDocument((d) => {
        if (this.owns(d) && this.saving === 0) {
          // VS Code's Save of the designer's tab saves the code file (the editor's document): the form's other files
          // the designer changed go with it, as Visual Studio's Save saves the form. The page hears that the
          // form is saved only once every file of it is.
          void this.saveForm();
        }
      }),
    ];

    // A form file changed on disk while VS Code has no document of it (another tool, git, an edit of the base form
    // in another window): its text goes to the designer as a typed change would. One VS Code has open is
    // reloaded by VS Code itself, which then tells onDidChangeTextDocument.
    for (const formFile of designFiles(file)) {
      const uri = vscode.Uri.file(formFile);
      const watcher = vscode.workspace.createFileSystemWatcher(new vscode.RelativePattern(vscode.Uri.file(dirname(formFile)), basename(formFile)), true, false, true);
      watcher.onDidChange(() => void this.changedOnDisk(uri));
      watcher.onDidCreate(() => void this.changedOnDisk(uri));
      this.subscriptions.push(watcher);
    }
  }

  /** Saves the form's documents that have unsaved changes (Ctrl+S in the designer, or a save of one of them). */
  async saveForm(): Promise<void> {
    this.saving++;
    try {
      // The other files the designer changed go with them (Settings.settings, Resources.resx and their Designer.cs,
      // another part of the class after a rename): the build needs them as the form's files are.
      const dirty = vscode.workspace.textDocuments.filter((d) => d.isDirty && (this.owns(d) || this.changedPart(d)));
      let saved = true;
      for (const document of dirty) {
        saved = (await document.save()) && saved;
      }

      // The page hears that the form is saved only when every file of it was (a failed or cancelled save leaves it dirty).
      if (saved && !vscode.workspace.textDocuments.some((d) => d.isDirty && this.owns(d))) {
        this.post(fromHost.save());
      }
    } finally {
      this.saving--;
    }
  }

  private async changedOnDisk(uri: vscode.Uri): Promise<void> {
    if (this.applying > 0 || vscode.workspace.textDocuments.some((d) => fileKey(d.uri.fsPath) === fileKey(uri.fsPath))) {
      return;
    }

    try {
      const text = new TextDecoder("utf-8").decode(await vscode.workspace.fs.readFile(uri)).replace(/^\uFEFF/, "");
      this.post(fromHost.reload(uri.fsPath, text));
    } catch {
      // Gone again, or not readable: the designer keeps what it has.
    }
  }

  /**
   * Applies a change from the designer without sending it back. Changes are applied one at a time, in the order they
   * arrive: each one's offsets are in the text the previous one left, and a change applied while the previous one is
   * still being applied would land at the wrong place (MCP tools send them in bursts).
   */
  apply(path: string, edits: readonly TextEditDto[]): Promise<boolean> {
    return this.change(path, edits).then((result) => result.applied);
  }

  /** As apply, with what became of the change: a refused one is rolled back in the designer. */
  change(path: string, edits: readonly TextEditDto[]): Promise<ApplyResult> {
    this.applying++;
    // A change that waits behind one that was not applied is not tried: it answers with the file's text.
    const followed = this.follows(vscode.Uri.file(path).fsPath);
    return changes.enqueue(() => applyChange(path, edits, followed ? undefined : parts, followed), () => currentText(path))
      .then((result) => {
        if (result.applied && !followed) {
          this.changedParts.add(fileKey(vscode.Uri.file(path).fsPath));
        }

        return result;
      })
      .finally(() => this.applying--);
  }

  /** The designer was sent a file's text (a reload): for a file that is not the form's own, what both now have. */
  reloaded(path: string, text: string): void {
    const file = vscode.Uri.file(path).fsPath;
    if (!this.follows(file)) {
      parts.agree(file, text);
    }
  }

  /**
   * The documents with unsaved changes of the files a designer changed before that are not the form's own: a page
   * that is ready is sent their text, as it is sent the form's (the server read the files on disk).
   */
  dirtyParts(): { path: string; text: string }[] {
    return vscode.workspace.textDocuments
      .filter((d) => d.isDirty && d.uri.scheme === "file" && !this.owns(d) && parts.knows(d.uri.fsPath))
      .map((d) => ({ path: d.uri.fsPath, text: d.getText() }));
  }

  private changedPart(document: vscode.TextDocument): boolean {
    return document.uri.scheme === "file" && this.changedParts.has(fileKey(document.uri.fsPath));
  }

  private owns(document: vscode.TextDocument): boolean {
    return this.follows(document.uri.fsPath);
  }

  /**
   * The form's three files, its XAML file and its culture files (Form1.it.resx): the designer hears what is typed in them,
   * so its changes of them need no PartSync.
   */
  private follows(fsPath: string): boolean {
    return this.files.has(fileKey(fsPath)) || isCultureFile(this.file, fsPath);
  }

  dispose(): void {
    this.subscriptions.forEach((s) => s.dispose());
  }
}

/**
 * Revert Form (I-17): the form's files that have unsaved changes (its code, .Designer.cs, .Designer.xaml and .resx) take the text on
 * disk again, and are saved clean; the designer hears each as a change typed in it. VS Code's own File: Revert File
 * goes by the designer tab's document, the code file, alone. A file that is no longer on disk is left as it is.
 * Returns the files reverted.
 */
export async function revertForm(file: string): Promise<string[]> {
  const files = new Set(designFiles(file).map((f) => fileKey(vscode.Uri.file(f).fsPath)));
  // Every file takes its disk text first, then they are saved: a save of one saves the form's other unsaved files
  // (DocumentFollower), which must have their disk text by then.
  const reverted: vscode.TextDocument[] = [];
  for (const document of vscode.workspace.textDocuments.filter((d) => d.isDirty && d.uri.scheme === "file" && files.has(fileKey(d.uri.fsPath)))) {
    try {
      const text = new TextDecoder("utf-8").decode(await vscode.workspace.fs.readFile(document.uri)).replace(/^\uFEFF/, "");
      const edit = new vscode.WorkspaceEdit();
      edit.replace(document.uri, new vscode.Range(document.positionAt(0), document.positionAt(document.getText().length)), text);
      if (await vscode.workspace.applyEdit(edit)) {
        reverted.push(document);
      }
    } catch {
      // Gone from disk: its unsaved text is the only copy, and stays.
    }
  }

  for (const document of reverted) {
    if (document.isDirty) {
      await document.save();
    }
  }

  return reverted.map((d) => d.uri.fsPath);
}
