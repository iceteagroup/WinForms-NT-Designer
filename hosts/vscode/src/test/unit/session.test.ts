// DesignerSession (session.ts) with a host of the tests' own, on plain Node: npm run test:unit. What a designer
// shows when its server stops or does not start, Restart, and what a ready page is sent.
import * as assert from "node:assert";
import { join } from "node:path";
import type { ApplyResult } from "../../editgate";
import type { HostState } from "../../hoststate";
import { stoppedText } from "../../pages";
import type { OpenDocument } from "../../paths";
import type { HostDiagnostic, ToHostMessage } from "../../messages";
import { DesignerSession, type SessionHost } from "../../session";

interface Server {
  readonly name: string;
}

/** A host that records what the session asks of it; the next server is <c>next</c> (an Error: the start fails). */
class Host implements SessionHost<Server> {
  readonly file = join("p", "F.cs");
  readonly projectName = "App.csproj";
  readonly events: string[] = [];
  readonly posted: unknown[] = [];
  readonly applied: string[] = [];
  readonly others: ToHostMessage[] = [];
  readonly logged: string[] = [];
  documents: OpenDocument[] = [];
  hostState: HostState = { settings: { gridSize: 8, snapToGrid: false, modernCode: true }, debugging: false, building: false };
  /** What VS Code makes of the next changes. */
  result: ApplyResult = { applied: true };
  next: Server | Error | Promise<Server> = { name: "one" };
  /** Runs while the page is prepared (asExternalUri in VS Code). */
  preparing: () => void = () => undefined;

  server(): Promise<Server> {
    this.events.push("server");
    return this.next instanceof Error ? Promise.reject(this.next) : Promise.resolve(this.next);
  }

  async showDesigner(server: Server, current: () => boolean): Promise<void> {
    await Promise.resolve();
    this.preparing();
    if (current()) {
      this.events.push(`designer ${server.name}`);
    }
  }

  showStatus(text: string, restart: boolean): void {
    this.events.push(`status${restart ? " (Restart)" : ""}: ${text}`);
  }

  documentChanged(documentId: number | null): void {
    this.events.push(`document ${documentId}`);
  }

  openDocuments(): readonly OpenDocument[] {
    return this.documents;
  }

  post(message: unknown): void {
    this.posted.push(message);
  }

  async apply(path: string): Promise<ApplyResult> {
    this.applied.push(path);
    return this.result;
  }

  async other(message: ToHostMessage): Promise<void> {
    this.others.push(message);
  }

  state(): HostState {
    return this.hostState;
  }

  log(line: string): void {
    this.logged.push(line);
  }

  /** The text VS Code has of any file. */
  currentText: string | null = "the text VS Code has now";
  readonly warned: string[] = [];

  async text(): Promise<string | null> {
    return this.currentText;
  }

  warn(text: string): void {
    this.warned.push(text);
  }

  /** What the Problems view was given, in order (null: cleared). */
  readonly problemLists: (readonly HostDiagnostic[] | null)[] = [];

  problems(diagnostics: readonly HostDiagnostic[] | null): void {
    this.problemLists.push(diagnostics);
  }

  /** The reloads the host was told of (the designer and VS Code agree on the file's text). */
  readonly reloads: string[] = [];
  parts: { path: string; text: string }[] = [];

  reloaded(path: string, text: string): void {
    this.reloads.push(`${path}: ${text}`);
  }

  dirtyParts(): readonly { path: string; text: string }[] {
    return this.parts;
  }

  /** What the status bar was given, in order (null: nothing to show). */
  readonly selections: (string | null)[] = [];

  selection(text: string | null): void {
    this.selections.push(text);
  }

  /** What the status bar was given of the server's build, in order (null: no build), and the notices shown. */
  readonly builds: (string | null)[] = [];
  readonly notices: string[] = [];

  build(text: string | null, cancellable: boolean): void {
    this.builds.push(text === null ? null : `${text}${cancellable ? " [Cancel]" : ""}`);
  }

  notice(severity: "error" | "info", message: string): void {
    this.notices.push(`${severity}: ${message}`);
  }

  /** The events since the last call. */
  take(): string[] {
    return this.events.splice(0);
  }
}

describe("DesignerSession", () => {
  const starting = "status: Starting the designer for App.csproj...";
  const settings = { type: "settings", gridSize: 8, snapToGrid: false, modernCode: true };

  it("starts: the status, the server, the page; ready gives the document", async () => {
    const host = new Host();
    const session = new DesignerSession(host);

    await session.start();

    assert.deepStrictEqual(host.take(), [starting, "server", "designer one"]);
    assert.strictEqual(session.server, host.next);
    assert.strictEqual(session.documentId, null);
    assert.strictEqual(session.canRestart, false);

    await session.message({ type: "ready", documentId: 4 });

    assert.deepStrictEqual(host.take(), ["document 4"]);
    assert.strictEqual(session.documentId, 4);
    // A ready page is sent the designer options.
    assert.deepStrictEqual(host.posted, [settings]);
  });

  it("a stopped server: the status with Restart, the document let go; Restart starts again; a second stop", async () => {
    const host = new Host();
    const session = new DesignerSession(host);
    const one = host.next as Server;
    await session.start();
    await session.message({ type: "ready", documentId: 4 });
    host.take();
    host.posted.length = 0;

    // Another project's server is not this designer's.
    session.serverExited({ name: "other" }, 1);
    assert.deepStrictEqual(host.take(), []);

    session.serverExited(one, 7);

    assert.deepStrictEqual(host.take(), ["document null", `status (Restart): ${stoppedText(7)}`]);
    assert.strictEqual(session.server, null);
    assert.strictEqual(session.documentId, null);
    assert.strictEqual(session.canRestart, true);
    // Told twice, shown once.
    session.serverExited(one, 7);
    assert.deepStrictEqual(host.take(), []);

    // Restart: a new server and page; the unsaved documents of the form go to it when it is ready.
    const two = { name: "two" };
    host.next = two;
    host.hostState = { settings: { gridSize: 16, snapToGrid: true, modernCode: true }, debugging: false, building: false };
    host.documents = [
      { path: join("p", "F.Designer.cs"), text: "unsaved", dirty: true },
      { path: join("p", "G.cs"), text: "another form", dirty: true },
    ];
    await session.message({ type: "restart" });

    assert.deepStrictEqual(host.take(), [starting, "server", "designer two"]);
    assert.strictEqual(session.server, two);
    assert.strictEqual(session.canRestart, false);
    await session.message({ type: "ready", documentId: 1 });
    assert.deepStrictEqual(host.take(), ["document 1"]);
    // The unsaved text first, then VS Code's state: again on every ready, here with the options as they are now.
    assert.deepStrictEqual(host.posted, [{ type: "reload", path: join("p", "F.Designer.cs"), text: "unsaved" }, { type: "settings", gridSize: 16, snapToGrid: true, modernCode: true }]);

    // The second server stops too: the same again, with no exit code.
    session.serverExited(one, 7);
    assert.deepStrictEqual(host.take(), []);
    session.serverExited(two, null);
    assert.deepStrictEqual(host.take(), ["document null", `status (Restart): ${stoppedText(null)}`]);
    assert.strictEqual(session.canRestart, true);
  });

  it("a failed start: what failed, with Restart, which tries again", async () => {
    const host = new Host();
    host.next = new Error("dotnet was not found");
    const session = new DesignerSession(host);

    await session.start();

    assert.deepStrictEqual(host.take(), [starting, "server", "status (Restart): The designer could not start: dotnet was not found"]);
    assert.strictEqual(session.server, null);
    assert.strictEqual(session.canRestart, true);

    host.next = { name: "one" };
    await session.message({ type: "restart" });

    assert.deepStrictEqual(host.take(), [starting, "server", "designer one"]);
    assert.strictEqual(session.canRestart, false);
  });

  it("applied settings start a designer whose last start failed, never one whose server had stopped", async () => {
    const host = new Host();
    host.next = new Error("The designer server was not found at C:\\serv (setting winformsNT.designer.serverPath).");
    const session = new DesignerSession(host);
    await session.start();
    host.take();
    assert.strictEqual(session.startFailed, true);

    // The setting is still wrong: tried once per change, and failed again (no loop: nothing retries by itself).
    await session.settingsApplied();
    assert.deepStrictEqual(host.take(), [starting, "server", "status (Restart): The designer could not start: The designer server was not found at C:\\serv (setting winformsNT.designer.serverPath)."]);
    assert.strictEqual(session.startFailed, true);

    // The setting is right now: the designer comes back without the user's Restart.
    const one = { name: "one" };
    host.next = one;
    await session.settingsApplied();
    assert.deepStrictEqual(host.take(), [starting, "server", "designer one"]);
    assert.strictEqual(session.startFailed, false);
    assert.strictEqual(session.canRestart, false);

    // A designer that runs is left alone.
    await session.settingsApplied();
    assert.deepStrictEqual(host.take(), []);

    // A server that had run and stopped: Restart is the user's, whatever the settings do.
    session.serverExited(one, 7);
    host.take();
    assert.strictEqual(session.canRestart, true);
    assert.strictEqual(session.startFailed, false);
    await session.settingsApplied();
    assert.deepStrictEqual(host.take(), []);

    // The user's Restart that fails is a failed start again.
    host.next = new Error("dotnet was not found");
    await session.message({ type: "restart" });
    assert.strictEqual(session.startFailed, true);
    session.dispose();
    host.take();
    await session.settingsApplied();
    assert.deepStrictEqual(host.take(), []);
  });

  it("restart is taken from the status page with Restart, and from the page that is shown (it lost its connection)", async () => {
    const host = new Host();
    const session = new DesignerSession(host);
    await session.start();
    host.take();

    // The client's page lost its connection and asks for the designer again: the host's own start, a new page.
    await session.message({ type: "restart" });
    assert.deepStrictEqual(host.take().slice(0, 2), [starting, "server"]);

    // A closed designer takes none.
    session.dispose();
    host.take();
    await session.message({ type: "restart" });
    assert.deepStrictEqual(host.take(), []);
  });

  it("a server that stops while its page is prepared: the stop is shown, not the page", async () => {
    const host = new Host();
    const session = new DesignerSession(host);
    const one = host.next as Server;
    host.preparing = () => session.serverExited(one, 3);

    await session.start();

    assert.deepStrictEqual(host.take(), [starting, "server", `status (Restart): ${stoppedText(3)}`]);
    assert.strictEqual(session.server, null);
    assert.strictEqual(session.canRestart, true);
  });

  it("messages of a page that is gone: a change is still applied, the others are dropped", async () => {
    const host = new Host();
    const session = new DesignerSession(host);
    const one = host.next as Server;
    await session.start();
    await session.message({ type: "ready", documentId: 4 });
    await session.message({ type: "openFile", path: "F.cs", line: 3 });
    assert.strictEqual(host.others.length, 1);
    session.serverExited(one, 7);
    host.take();

    // The user's last change, sent as the server stopped: VS Code's documents are what the next server gets.
    await session.message({ type: "sourceChanged", path: join("p", "F.Designer.cs"), edits: [{ start: 0, end: 0, newText: "x" }] });
    await session.message({ type: "ready", documentId: 9 });
    await session.message({ type: "openFile", path: "F.cs" });
    await session.message({ type: "toolWindow", panel: "toolbox" });

    assert.deepStrictEqual(host.applied, [join("p", "F.Designer.cs")]);
    assert.strictEqual(session.documentId, null);
    assert.strictEqual(host.others.length, 1);
    assert.deepStrictEqual(host.take(), []);
  });

  it("a restarted server (its settings changed): the designer starts again on the new one, unless it shows Restart", async () => {
    const host = new Host();
    const session = new DesignerSession(host);
    const one = host.next as Server;
    await session.start();
    await session.message({ type: "ready", documentId: 4 });
    host.take();
    host.posted.length = 0;

    // Shown: the page is left (the tool windows let go) and a new one is started on the new server.
    const two = { name: "two" };
    host.next = two;
    await session.restarted();

    assert.deepStrictEqual(host.take(), ["document null", starting, "server", "designer two"]);
    assert.strictEqual(session.server, two);
    await session.message({ type: "ready", documentId: 1 });
    assert.deepStrictEqual(host.take(), ["document 1"]);
    assert.deepStrictEqual(host.posted, [settings]);
    // The old server's end is not this designer's any more.
    session.serverExited(one, 1);
    assert.deepStrictEqual(host.take(), []);

    // Still starting: the start on the server that was stopped lets go, also when it fails late.
    let fail: (error: Error) => void = () => undefined;
    host.next = new Promise<Server>((_, reject) => (fail = reject));
    const first = session.start();
    host.take();
    const three = { name: "three" };
    host.next = three;
    await session.restarted();
    fail(new Error("The designer server exited (1) before it listened."));
    await first;
    assert.deepStrictEqual(host.take(), [starting, "server", "designer three"]);
    assert.strictEqual(session.canRestart, false);

    // Showing Restart: it has no server to follow, and the user's Restart starts one with the new settings.
    session.serverExited(three, 7);
    host.take();
    await session.restarted();
    assert.deepStrictEqual(host.take(), []);
    assert.strictEqual(session.canRestart, true);
  });

  it("a ready page is told VS Code's state: read-only while debugging, a build that runs", async () => {
    const host = new Host();
    host.hostState = { settings: { gridSize: 8, snapToGrid: false, modernCode: true }, debugging: true, building: true };
    const session = new DesignerSession(host);
    await session.start();
    // Before the page is shown and ready nothing is posted: ready sends it all.
    session.debuggingChanged();
    assert.deepStrictEqual(host.posted, []);

    await session.message({ type: "ready", documentId: 4 });

    assert.deepStrictEqual(host.posted.splice(0), [settings, { type: "readOnly", readOnly: true, reason: "Read-only while debugging." }, { type: "buildState", building: true }]);

    // The debug session ends, another starts: the page is told each change.
    host.hostState = { ...host.hostState, debugging: false };
    session.debuggingChanged();
    host.hostState = { ...host.hostState, debugging: true };
    session.debuggingChanged();
    assert.deepStrictEqual(host.posted.splice(0), [{ type: "readOnly", readOnly: false }, { type: "readOnly", readOnly: true, reason: "Read-only while debugging." }]);

    // A page that is gone is told nothing.
    session.serverExited(session.server!, 1);
    session.debuggingChanged();
    assert.deepStrictEqual(host.posted, []);
  });

  it("a change VS Code refuses: the designer is set back to VS Code's text, and the user is told once", async () => {
    const host = new Host();
    const session = new DesignerSession(host);
    await session.start();
    await session.message({ type: "ready", documentId: 4 });
    host.posted.length = 0;
    const file = join("p", "F.Designer.cs");
    const change = { type: "sourceChanged", documentId: 4, path: file, edits: [{ start: 0, end: 0, newText: "x" }] };
    const warn = "F.Designer.cs could not be changed in VS Code: it is read-only, or it changed at the same moment. The designer's last change was undone.";
    const reload = { type: "reload", path: file, text: "the text VS Code has" };

    // Applied: nothing more.
    await session.message(change);
    session.activated();
    assert.deepStrictEqual(host.posted, []);
    assert.deepStrictEqual(host.logged, []);
    assert.deepStrictEqual(host.warned, []);

    // Refused, and the file is not known to be read-only: rolled back and told; the designer stays editable.
    host.result = { applied: false, text: "the text VS Code has" };
    await session.message(change);
    assert.deepStrictEqual(host.posted.splice(0), [reload]);
    assert.deepStrictEqual(host.logged.splice(0), ["VS Code did not apply the designer's change to F.Designer.cs. The designer was set back to the file's text."]);
    assert.deepStrictEqual(host.warned.splice(0), [warn]);

    // The next change is tried; refused again, it is rolled back and logged, and the user is not told per change.
    await session.message(change);
    assert.strictEqual(host.applied.length, 3);
    assert.deepStrictEqual(host.posted.splice(0), [reload]);
    assert.strictEqual(host.logged.splice(0).length, 1);
    assert.deepStrictEqual(host.warned, []);

    // One that applies ends the row: the next refusal is told again. So does coming back to the designer.
    host.result = { applied: true };
    await session.message(change);
    host.result = { applied: false, text: "the text VS Code has" };
    await session.message(change);
    assert.deepStrictEqual(host.warned.splice(0), [warn]);
    await session.message(change);
    session.activated();
    await session.message(change);
    assert.deepStrictEqual(host.warned.splice(0), [warn]);
    // Never read-only for it: activation had nothing to clear.
    assert.ok(host.posted.splice(0).every((m) => (m as { type: string }).type === "reload"));

    // Dropped behind a refused change of the queue: rolled back and logged, not told.
    session.activated();
    host.result = { applied: false, text: "the text VS Code has", superseded: true };
    await session.message(change);
    assert.deepStrictEqual(host.posted.splice(0), [reload]);
    assert.deepStrictEqual(host.logged.splice(-1), ["The designer's change to F.Designer.cs was not applied: a change before it was not. The designer was set back to the file's text."]);
    assert.deepStrictEqual(host.warned, []);

    // A file VS Code cannot open: no text to go back to; logged and told.
    host.logged.length = 0;
    host.result = { applied: false, text: null, error: "cannot open F.Designer.cs" };
    await session.message(change);
    assert.deepStrictEqual(host.posted, []);
    assert.deepStrictEqual(host.logged.splice(0), ["VS Code did not apply the designer's change to F.Designer.cs: cannot open F.Designer.cs. The designer may differ from the file until it is opened again."]);
    assert.deepStrictEqual(host.warned.splice(0), [warn]);
  });

  it("a change refused for a read-only file: the designer is read-only until the user comes back to it, and tries nothing meanwhile", async () => {
    const host = new Host();
    const session = new DesignerSession(host);
    await session.start();
    await session.message({ type: "ready", documentId: 4 });
    host.posted.length = 0;
    const file = join("p", "F.Designer.cs");
    const change = { type: "sourceChanged", documentId: 4, path: file, edits: [{ start: 0, end: 0, newText: "x" }] };
    const reason = "F.Designer.cs is read-only in VS Code: the designer's last change was undone. Switch to this designer again to edit.";
    const readOnly = { type: "readOnly", readOnly: true, reason };

    host.result = { applied: false, text: "the text VS Code has", readOnly: true };
    await session.message(change);

    assert.deepStrictEqual(host.posted.splice(0), [{ type: "reload", path: file, text: "the text VS Code has" }, readOnly]);
    assert.deepStrictEqual(host.logged.splice(0), ["VS Code did not apply the designer's change to F.Designer.cs (the file is read-only). The designer was set back to the file's text."]);
    assert.strictEqual(host.warned.splice(0).length, 1);

    // Two more changes of the page arrive (a server without read-only documents, a burst already on its way): they
    // were computed for a text that never was, so neither is tried; each is answered with VS Code's text.
    host.result = { applied: true };
    const other = join("p", "F.cs");
    await Promise.all([session.message(change), session.message({ ...change, path: other })]);
    assert.deepStrictEqual(host.applied, [file]);
    assert.deepStrictEqual(host.posted.splice(0), [
      { type: "reload", path: file, text: "the text VS Code has now" },
      { type: "reload", path: other, text: "the text VS Code has now" },
    ]);
    assert.deepStrictEqual(host.logged, []);
    assert.deepStrictEqual(host.warned, []);
    // A file that cannot be read has no text to send.
    host.currentText = null;
    await session.message(change);
    assert.deepStrictEqual(host.posted, []);
    host.currentText = "the text VS Code has now";

    // A debug session meanwhile: its reason while it runs, the refusal's again after it.
    host.hostState = { ...host.hostState, debugging: true };
    session.debuggingChanged();
    host.hostState = { ...host.hostState, debugging: false };
    session.debuggingChanged();
    assert.deepStrictEqual(host.posted.splice(0), [{ type: "readOnly", readOnly: true, reason: "Read-only while debugging." }, readOnly]);

    // Back in the designer: editable, once; the next change is tried, and applies.
    session.activated();
    session.activated();
    assert.deepStrictEqual(host.posted.splice(0), [{ type: "readOnly", readOnly: false }]);
    await session.message(change);
    assert.deepStrictEqual(host.applied, [file, file]);
    assert.deepStrictEqual(host.posted, []);

    // Refused again, then activated while a debug session runs: still read-only, for the debugger.
    host.result = { applied: false, text: "t", readOnly: true };
    await session.message(change);
    host.posted.length = 0;
    host.hostState = { ...host.hostState, debugging: true };
    session.activated();
    assert.deepStrictEqual(host.posted.splice(0), [{ type: "readOnly", readOnly: true, reason: "Read-only while debugging." }]);
    host.hostState = { ...host.hostState, debugging: false };

    // A refusal, then a restart: the new page starts editable, and a ready one is not told a refusal.
    await session.message(change);
    host.posted.length = 0;
    session.serverExited(session.server!, 1);
    await session.message({ type: "restart" });
    await session.message({ type: "ready", documentId: 5 });
    assert.deepStrictEqual(host.posted.splice(0), [settings]);

    // A refused change of a page that is gone is logged; nothing is posted or told and the next page is editable.
    session.serverExited(session.server!, 1);
    host.logged.length = 0;
    host.warned.length = 0;
    await session.message(change);
    assert.strictEqual(host.logged.length, 1);
    assert.deepStrictEqual(host.posted, []);
    assert.deepStrictEqual(host.warned, []);
    await session.message({ type: "restart" });
    await session.message({ type: "ready", documentId: 6 });
    assert.deepStrictEqual(host.posted.splice(0), [settings]);
  });

  it("the page's problems go to the Problems view, and leave it with the page", async () => {
    const host = new Host();
    const session = new DesignerSession(host);
    const one = host.next as Server;
    const error: HostDiagnostic = { severity: "error", code: "WFD1001", message: "The type \"Gauge\" was not found.", path: join("p", "F.Designer.cs"), line: 31, column: 13 };
    await session.start();
    // A start has nothing to show yet.
    assert.deepStrictEqual(host.problemLists.splice(0), [null]);

    // A form that did not open: its problems come with its path, without ready.
    await session.message({ type: "diagnostics", path: join("p", "F.cs"), diagnostics: [error] });
    assert.deepStrictEqual(host.problemLists.splice(0), [[error]]);
    assert.strictEqual(session.documentId, null);

    // A form that opened: after ready, and again on each change (the whole list each time, also an empty one).
    await session.message({ type: "ready", documentId: 4 });
    await session.message({ type: "diagnostics", documentId: 4, diagnostics: [error, { severity: "info", code: "WFD3005", message: "The project was never built." }] });
    await session.message({ type: "diagnostics", documentId: 4, diagnostics: [] });
    assert.strictEqual(host.problemLists.length, 2);
    assert.strictEqual(host.problemLists[0]!.length, 2);
    assert.deepStrictEqual(host.problemLists.splice(0)[1], []);
    // A list for another document, or for a file that is not the form's, is not this designer's: what is shown stays.
    await session.message({ type: "diagnostics", documentId: 5, diagnostics: [error] });
    await session.message({ type: "diagnostics", path: join("p", "G.cs"), diagnostics: [error] });
    await session.message({ type: "diagnostics", path: join("q", "F.cs"), diagnostics: [error] });
    // The form's own files, however the page names them (in another case only where the file system has none).
    await session.message({ type: "diagnostics", path: join("p", process.platform === "linux" ? "F.Designer.cs" : "f.designer.CS"), diagnostics: [] });
    assert.deepStrictEqual(host.problemLists.splice(0), [[]]);
    // A malformed list is ignored: what is shown stays.
    await session.message({ type: "diagnostics", documentId: 4, diagnostics: [{ severity: "fatal", code: "WFD1001", message: "x" }] });
    await session.message({ type: "diagnostics", diagnostics: [] });
    assert.deepStrictEqual(host.problemLists, []);
    assert.deepStrictEqual(host.others, []);

    // The server stops: the page's problems go; a late list of the page that is gone is dropped.
    await session.message({ type: "diagnostics", documentId: 4, diagnostics: [error] });
    session.serverExited(one, 7);
    await session.message({ type: "diagnostics", documentId: 4, diagnostics: [error] });
    assert.deepStrictEqual(host.problemLists.splice(0), [[error], null]);

    // Restart, then the designer is closed: cleared at each, and once at the close.
    await session.message({ type: "restart" });
    // Before the new page is ready no document is its own.
    await session.message({ type: "diagnostics", documentId: 1, diagnostics: [error] });
    await session.message({ type: "ready", documentId: 1 });
    await session.message({ type: "diagnostics", documentId: 4, diagnostics: [error] });
    await session.message({ type: "diagnostics", documentId: 1, diagnostics: [error] });
    session.dispose();
    session.dispose();
    await session.message({ type: "diagnostics", documentId: 1, diagnostics: [error] });
    assert.deepStrictEqual(host.problemLists, [null, [error], null]);
  });

  it("the page's timings go to the log, with the file's name only", async () => {
    const host = new Host();
    const session = new DesignerSession(host);
    await session.start();
    await session.message({ type: "ready", documentId: 4 });

    await session.message({ type: "timings", documentId: 4, openMs: 412, firstFrameMs: 468 });
    // A malformed one is ignored.
    await session.message({ type: "timings", documentId: 4, openMs: 412.5, firstFrameMs: 468 });

    assert.deepStrictEqual(host.logged, ["F.cs: opened in 412 ms, first frame after 468 ms."]);
    assert.deepStrictEqual(host.others, []);
  });

  it("another file of the class with text the designer did not know of: set back, told, and sent again on ready", async () => {
    const host = new Host();
    const session = new DesignerSession(host);
    await session.start();
    await session.message({ type: "ready", documentId: 4 });
    host.posted.length = 0;
    const part = join("p", "F.Logic.cs");

    // The part's document has unsaved typing: the change is not applied, the page gets the document's text.
    host.result = { applied: false, text: "typed, not saved", unknownText: true };
    await session.message({ type: "sourceChanged", path: part, edits: [{ start: 0, end: 0, newText: "x" }] });
    assert.deepStrictEqual(host.posted, [{ type: "reload", path: part, text: "typed, not saved" }]);
    assert.deepStrictEqual(host.reloads, [`${part}: typed, not saved`]);
    assert.deepStrictEqual(host.warned, ["F.Logic.cs has unsaved changes the designer did not know of; the rename was undone. Rename again."]);
    assert.ok(host.logged.some((l) => l.includes("F.Logic.cs") && !l.includes("typed")));
    // The designer is not read-only for it: the same rename made again is computed from the text it was sent.
    assert.ok(!host.posted.some((m) => (m as { type: string }).type === "readOnly"));

    // The rest of the change (the designer file's edit) was dropped behind it: set back too.
    host.result = { applied: false, text: "the designer file", superseded: true };
    await session.message({ type: "sourceChanged", path: join("p", "F.Designer.cs"), edits: [] });
    assert.deepStrictEqual(host.posted.at(-1), { type: "reload", path: join("p", "F.Designer.cs"), text: "the designer file" });

    // A page that is ready again (a new server) is sent the parts with unsaved changes, after the form's own.
    host.posted.length = 0;
    host.reloads.length = 0;
    host.parts = [{ path: part, text: "typed again" }];
    await session.message({ type: "ready", documentId: 5 });
    assert.deepStrictEqual(host.posted[0], { type: "reload", path: part, text: "typed again" });
    assert.deepStrictEqual(host.reloads, [`${part}: typed again`]);
  });

  it("the page's build progress goes to the status bar, before its document is open too, and leaves with the page; a notice is shown", async () => {
    const host = new Host();
    const session = new DesignerSession(host);
    await session.start();
    host.builds.length = 0;
    // The first build is what the open waits for: no ready yet.
    await session.message({ type: "buildProgress", text: "Building the project… 3 s", cancellable: false });
    await session.message({ type: "ready", documentId: 4 });
    await session.message({ type: "buildProgress", text: "Building the project… 0 s", cancellable: true });
    await session.message({ type: "buildProgress", text: null, cancellable: false });
    // Malformed ones are dropped.
    await session.message({ type: "buildProgress", text: 3, cancellable: false });
    await session.message({ type: "buildProgress", text: "Building the project… 0 s" });
    // Over-long and of two lines: not the page's (it cuts its line), dropped.
    await session.message({ type: "buildProgress", text: "x".repeat(121), cancellable: false });
    await session.message({ type: "buildProgress", text: "Building\nmore", cancellable: false });
    assert.deepStrictEqual(host.builds, ["Building the project… 3 s", "Building the project… 0 s [Cancel]", null]);

    // A page loaded again while its build ran (its last line still stands): the new page's start ends the line.
    await session.message({ type: "buildProgress", text: "Building the project… 5 s", cancellable: true });
    await session.message({ type: "viewReady" });
    assert.strictEqual(host.builds.at(-1), null);
    host.builds.length = 3;

    await session.message({ type: "notice", severity: "error", message: "The control cannot be moved there." });
    await session.message({ type: "notice", severity: "info", message: "Toolbox refreshed" });
    await session.message({ type: "notice", severity: "error", message: "" });
    await session.message({ type: "notice", severity: "fatal", message: "No." });
    await session.message({ type: "notice", severity: "error", message: "y".repeat(501) });
    assert.deepStrictEqual(host.notices, ["error: The control cannot be moved there.", "info: Toolbox refreshed"]);

    // The page goes with its designer: its line leaves the status bar.
    await session.message({ type: "buildProgress", text: "Building the project… 1 s", cancellable: true });
    session.dispose();
    assert.strictEqual(host.builds.at(-1), null);
    // A late message of the page that is gone is dropped.
    await session.message({ type: "buildProgress", text: "Building the project… 2 s", cancellable: true });
    await session.message({ type: "notice", severity: "error", message: "Late." });
    assert.strictEqual(host.builds.at(-1), null);
    assert.strictEqual(host.notices.length, 2);
  });

  it("the page's selection goes to the status bar, and leaves it with the page", async () => {
    const host = new Host();
    const session = new DesignerSession(host);
    await session.start();
    const one = session.server!;
    await session.message({ type: "ready", documentId: 4 });
    host.selections.length = 0;

    await session.message({ type: "selectionBounds", documentId: 4, name: "okButton", x: 164, y: 108, width: 75, height: 26 });
    await session.message({ type: "selectionBounds", documentId: 4, name: "timer1", x: 0, y: 0, width: 0, height: 0 });
    await session.message({ type: "selectionBounds", documentId: 4, name: null, x: 0, y: 0, width: 0, height: 0 });
    // Another document's, and a malformed one, are not this designer's to show.
    await session.message({ type: "selectionBounds", documentId: 5, name: "okButton", x: 1, y: 2, width: 3, height: 4 });
    await session.message({ type: "selectionBounds", documentId: 4, name: "okButton", x: 164.5, y: 108, width: 75, height: 26 });
    assert.deepStrictEqual(host.selections, ["okButton  164, 108  75 \u00d7 26", "timer1", null]);
    assert.deepStrictEqual(host.others, []);

    // The server stops: the page's selection goes; a late one of the page that is gone is dropped.
    await session.message({ type: "selectionBounds", documentId: 4, name: "okButton", x: 164, y: 108, width: 75, height: 26 });
    host.selections.length = 0;
    session.serverExited(one, 1);
    await session.message({ type: "selectionBounds", documentId: 4, name: "okButton", x: 164, y: 108, width: 75, height: 26 });
    assert.deepStrictEqual(host.selections, [null]);

    host.selections.length = 0;
    session.dispose();
    assert.deepStrictEqual(host.selections, [null]);
  });

  it("a closed designer does nothing more", async () => {
    const host = new Host();
    const session = new DesignerSession(host);
    let resolve: (server: Server) => void = () => undefined;
    host.next = new Promise<Server>((r) => (resolve = r));
    const one = { name: "one" };
    const start = session.start();
    host.take();

    // Closed while its server starts: no page.
    session.dispose();
    resolve(one);
    await start;
    session.serverExited(one, 7);
    await session.message({ type: "restart" });
    await session.message({ type: "sourceChanged", path: "x", edits: [] });
    await session.start();
    await session.restarted();
    session.debuggingChanged();
    session.activated();

    assert.deepStrictEqual(host.take(), []);
    assert.deepStrictEqual(host.applied, []);
  });
});
