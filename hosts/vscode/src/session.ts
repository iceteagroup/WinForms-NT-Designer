// One designer's life in its panel: starting, shown, stopped or failed with Restart. The editor provider gives
// it the panel and VS Code (SessionHost); this module must not import "vscode", so the unit suite drives it on plain
// Node with a host of its own.
import { basename } from "node:path";
import { editOutcome, type ApplyResult } from "./editgate";
import { readOnlyMessage, readyMessages, type HostState } from "./hoststate";
import { fromHost, toHost, type HostDiagnostic, type TextEditDto, type ToHostMessage } from "./messages";
import { timingsText } from "./options";
import { startFailedText, stoppedText } from "./pages";
import { selectionText } from "./selectionstatus";
import { isFormFile, unsavedReloads, type OpenDocument } from "./paths";

/** What a session needs of its panel and of VS Code; <c>S</c> is the server (the tests use their own). */
export interface SessionHost<S> {
  /** The form's file. */
  readonly file: string;
  /** The project file's name, for the status. */
  readonly projectName: string;
  /** The project's server, started when there is none (after a stop: a new one). */
  server(): Promise<S>;
  /** Shows the client's page on the server, unless <c>current</c> turns false while it prepares it. */
  showDesigner(server: S, current: () => boolean): Promise<void>;
  /** Shows a status in place of the page, with the Restart button when <c>restart</c>. */
  showStatus(text: string, restart: boolean): void;
  /** The page's document on its server changed (null: there is no page): the tool windows follow. */
  documentChanged(documentId: number | null): void;
  /** The documents VS Code has open, with their text. */
  openDocuments(): readonly OpenDocument[];
  /** Sends a message to the client's page. */
  post(message: unknown): void;
  /** Applies a designer change to VS Code's document, and says what became of it. */
  apply(path: string, edits: readonly TextEditDto[]): Promise<ApplyResult>;
  /** A message of the live page that is not the session's (a tool window, a file to open). */
  other(message: ToHostMessage): Promise<void>;
  /** VS Code's state, which a ready page is sent (hoststate.ts). */
  state(): HostState;
  /** Writes a line to the extension's log (the output channel). */
  log(line: string): void;
  /** A file's text as VS Code has it (null: it cannot be opened), for a change that is not applied. */
  text(path: string): Promise<string | null>;
  /** Tells the user in a warning (a designer change VS Code did not take). */
  warn(text: string): void;
  /** The page's problems, all of them, for the Problems view; null: the page is gone, and its problems with it. */
  problems(diagnostics: readonly HostDiagnostic[] | null): void;
  /** The page was sent a file's text (a reload): the designer and VS Code have the same text of it. */
  reloaded(path: string, text: string): void;
  /** The other files of the form's class a designer changed before, whose documents have unsaved changes, with their text. */
  dirtyParts(): readonly { path: string; text: string }[];
  /** The page's primary selection as the status bar's text; null: nothing is selected, or the page is gone. */
  selection(text: string | null): void;
  /** The page's line of the server's build, for the status bar; a null text: no build runs, or the page is gone. */
  build(text: string | null, cancellable: boolean): void;
  /** Something the page has to say that nothing else shows: a notification of VS Code's. */
  notice(severity: "error" | "info", message: string): void;
}

export class DesignerSession<S> {
  /** The server the page is on; null while it starts and when it stopped. */
  private current: S | null = null;
  private document: number | null = null;
  /** The latest start: an earlier one still waiting lets go. */
  private starts = 0;
  /** The page shows Restart (the only state that takes it). */
  private restartable = false;
  /** Restart is shown because the last start failed (not because a server that ran has stopped). */
  private failed = false;
  private disposed = false;
  /** VS Code refused the page's last change: why the designer is read-only until it is activated again. */
  private refused: string | null = null;
  /** The user was told that a change was not applied; not again until one applies or the designer is come back to. */
  private warned = false;

  constructor(private readonly host: SessionHost<S>) {}

  /** The server the page is on, or null. */
  get server(): S | null {
    return this.current;
  }

  /** The designed document's id on the server, once the client is ready; null before, and when the page is gone. */
  get documentId(): number | null {
    return this.document;
  }

  /** Whether the panel shows Restart. */
  get canRestart(): boolean {
    return this.restartable;
  }

  /** The page is gone: the tool windows let go of its document. */
  private letGo(): void {
    this.current = null;
    // Its problems go with it (also those of a form that did not open, which has no document), and its selection.
    this.host.problems(null);
    this.host.selection(null);
    this.host.build(null, false);
    if (this.document !== null) {
      this.document = null;
      this.host.documentChanged(null);
    }
  }

  /** Starts the designer: the project's server (a new one when the last one stopped) and a new page. */
  async start(): Promise<void> {
    if (this.disposed) {
      return;
    }

    const mine = ++this.starts;
    const current = (): boolean => !this.disposed && mine === this.starts;
    this.restartable = false;
    this.failed = false;
    // A new page starts editable: its first change finds out again.
    this.refused = null;
    this.warned = false;
    this.letGo();
    this.host.showStatus(`Starting the designer for ${this.host.projectName}...`, false);
    try {
      const started = await this.host.server();
      if (!current()) {
        return;
      }

      this.current = started;
      // Closed, or the server stopped meanwhile (its status says so): no page.
      await this.host.showDesigner(started, current);
    } catch (error) {
      if (!current()) {
        return;
      }

      // A failed start (no server file, no dotnet, the start timeout): said in the panel, with Restart.
      this.current = null;
      this.restartable = true;
      this.failed = true;
      this.host.showStatus(startFailedText(error), true);
    }
  }

  /**
   * A server exited without being stopped: if it is this page's, the page is gone with it; the designer says
   * so and offers Restart. Never automatic: a form whose code ends the server on every load must not loop. The form's
   * changes stay in VS Code's documents and go to the new server when its page is ready.
   */
  serverExited(exited: S, exitCode: number | null): void {
    if (this.disposed || this.current !== exited) {
      return;
    }

    this.starts++;
    this.letGo();
    this.restartable = true;
    this.host.showStatus(stoppedText(exitCode), true);
  }

  /**
   * The project's server was stopped to be started again (a setting it is started with changed): the designer
   * leaves its page and waits for the new server, as at its first start. A designer that shows Restart has no server
   * to follow: it stays as it is, and its Restart starts a server with the new settings.
   */
  async restarted(): Promise<void> {
    if (!this.disposed && !this.restartable) {
      await this.start();
    }
  }

  /**
   * The settings the servers are started with were applied: a designer whose last start failed tries again,
   * since a setting is the usual reason (a server path or a log file that was still being typed) and nothing else
   * would bring it back. A designer whose server had run and then stopped does not: D-190's rule stands (a form that
   * ends its server on every load must not loop), and a start that fails again stays failed until the next change.
   */
  async settingsApplied(): Promise<void> {
    if (!this.disposed && this.failed) {
      await this.start();
    }
  }

  /**
   * A setting the page is shown with changed (toolWindows: the page's own panels or the tool windows): a designer
   * that runs shows a new page, on the same server; the form's changes go to it from VS Code's documents.
   */
  async pageSettingsChanged(): Promise<void> {
    if (!this.disposed && this.current !== null && !this.restartable) {
      await this.start();
    }
  }

  /** Whether Restart is shown because the last start failed. */
  get startFailed(): boolean {
    return this.failed;
  }

  /**
   * A debug session started or the last one ended (the host's state says which): the page is told that its document
   * is read-only, or what it is without the debugger.
   */
  debuggingChanged(): void {
    // A page that is not ready yet is told when it is.
    if (!this.disposed && this.document !== null) {
      this.host.post(readOnlyMessage(this.host.state().debugging, this.refused));
    }
  }

  /**
   * The user came back to this designer (its tab, or VS Code's window): a designer that is read-only because VS Code
   * refused a change is editable again, so the next change tries again; the file may be writable by now.
   */
  activated(): void {
    this.warned = false;
    if (!this.disposed && this.refused !== null) {
      this.refused = null;
      if (this.document !== null) {
        this.host.post(readOnlyMessage(this.host.state().debugging, null));
      }
    }
  }

  /**
   * A message of the panel's page, as it arrives: the client's (relayed by the wrapper; taken when toHost of
   * messages.ts takes it) or the status page's Restart.
   */
  async message(message: unknown): Promise<void> {
    if (this.disposed) {
      return;
    }

    if (typeof message === "object" && message !== null && (message as { type?: unknown }).type === "restart") {
      // The Restart button of the status page, while that page is shown; and the client's page that lost its
      // connection, while it is the page shown. Not while the designer starts: one start at a time.
      if (this.restartable || this.current !== null) {
        await this.start();
      }

      return;
    }

    // The client's messages: one this host does not know, or a malformed one, is ignored.
    const client = toHost(message);
    if (client === null) {
      return;
    }

    if (client.type === "sourceChanged") {
      // Also from a page whose server has just stopped: it is the user's last change, and VS Code's documents are
      // what the next server gets (as in Rider).
      const page = this.starts;
      if (this.refused !== null && this.current !== null) {
        // Read-only for a refused change, and the page changed something all the same (a server without read-only
        // documents, a change already on its way): not tried; the page goes back to VS Code's text.
        const text = await this.host.text(client.path);
        if (text !== null && !this.disposed && page === this.starts) {
          this.host.post(fromHost.reload(client.path, text));
          this.host.reloaded(client.path, text);
        }

        return;
      }

      const result = await this.host.apply(client.path, client.edits);
      const outcome = editOutcome(client.path, result);
      if (outcome.log !== null) {
        this.host.log(outcome.log);
      }

      if (result.applied) {
        this.warned = false;
        return;
      }

      // Not applied by VS Code: the designer goes back to the text VS Code has. A page that is gone (or was replaced
      // meanwhile) needs nothing: the next one reads VS Code's documents.
      if (this.disposed || this.current === null || page !== this.starts) {
        return;
      }

      for (const message of outcome.post) {
        this.host.post(message);
      }

      // The reload that set the designer back: both have the file's text now.
      if (outcome.post.length > 0 && result.text !== null) {
        this.host.reloaded(client.path, result.text);
      }

      // Told once for changes refused in a row, not per change.
      if (outcome.warn !== null && !this.warned) {
        this.warned = true;
        this.host.warn(outcome.warn);
      }

      // A read-only file: the designer is read-only too, and says why, until the user comes back to it.
      if (outcome.refused !== null) {
        this.refused = outcome.refused;
        this.host.post(readOnlyMessage(this.host.state().debugging, this.refused));
      }
    } else if (this.current === null) {
      // No page of the client is shown: any other late message of the one that was is dropped.
    } else if (client.type === "ready") {
      this.document = client.documentId;
      this.host.documentChanged(this.document);
      // The server read the files on disk: the form's documents edited and not saved go to it (at the first start,
      // and after a restart).
      for (const reload of unsavedReloads(this.host.file, this.host.openDocuments())) {
        this.host.post(reload);
      }

      // And the other files of the class the designer changed before: a new server read them on disk.
      for (const part of this.host.dirtyParts()) {
        this.host.post(fromHost.reload(part.path, part.text));
        this.host.reloaded(part.path, part.text);
      }

      // VS Code's state, again on every ready: the page and its server know nothing of it.
      for (const message of readyMessages(this.host.state(), this.refused)) {
        this.host.post(message);
      }
    } else if (client.type === "diagnostics") {
      // The page's whole list, also of a form that did not open (no ready came before): it replaces the last one.
      // Only for this designer's own document, or (a form that did not open) one of its own files: a list for
      // another document or file is not this designer's to show.
      const own =
        client.documentId !== undefined
          ? this.document !== null && client.documentId === this.document
          : client.path !== undefined && isFormFile(this.host.file, client.path);
      if (own) {
        this.host.problems(client.diagnostics);
      }
    } else if (client.type === "selectionBounds") {
      // The primary selection, for the status bar: this designer's own document's only.
      if (this.document !== null && client.documentId === this.document) {
        this.host.selection(selectionText(client));
      }
    } else if (client.type === "viewReady") {
      // A page from its start: the line its last page left in the status bar (a page loaded again while its build
      // ran) is no page's any more. The new page says its own next.
      this.host.build(null, false);
    } else if (client.type === "buildProgress") {
      // Where the server's build is, for the status bar: the page says it from its start, before its
      // document is open (the first build is what the open waits for).
      this.host.build(client.text, client.cancellable);
    } else if (client.type === "notice") {
      this.host.notice(client.severity, client.message);
    } else if (client.type === "timings") {
      // The page's open and first frame, for the log (the file's name only).
      this.host.log(timingsText(basename(this.host.file), client.openMs, client.firstFrameMs, client.protocolVersion, client.serverVersion));
    } else {
      await this.host.other(client);
    }
  }

  dispose(): void {
    if (!this.disposed) {
      this.disposed = true;
      // A closed designer's problems leave the Problems view, and its selection the status bar.
      this.host.problems(null);
      this.host.selection(null);
      this.host.build(null, false);
    }
  }
}
