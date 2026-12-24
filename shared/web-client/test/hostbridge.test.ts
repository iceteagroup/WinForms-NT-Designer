import { readFileSync } from "node:fs";
import { describe, expect, it, vi } from "vitest";
import { isFromHost, type FromHost, type ToHost } from "../src/hostbridge";
import { RpcClient } from "../src/rpc";
import { RpcErrorCodes } from "../../protocol-ts/src/protocol.generated";
import { FakeTransport } from "./fake-transport";

/** One message of the bridge's fixtures: whether its receiver takes it. */
interface Fixture {
  name: string;
  valid: boolean;
  message: unknown;
}

/** The fixtures every side of the bridge reads (this suite and the three hosts'). */
const fixtures = JSON.parse(readFileSync(new URL("./hostbridge.fixtures.json", import.meta.url), "utf8")) as { toHost: Fixture[]; fromHost: Fixture[] };

/** The types of the valid fixtures of one direction. */
const validTypes = (list: readonly Fixture[]): string[] => [...new Set(list.filter((f) => f.valid).map((f) => (f.message as { type: string }).type))].sort();

/** A valid fixture's message, by name. */
const fixture = (name: string): unknown => {
  const found = fixtures.toHost.find((f) => f.name === name && f.valid);
  if (!found) {
    throw new Error(`No valid toHost fixture named "${name}".`);
  }

  return found.message;
};

const isObject = (value: unknown): value is Record<string, unknown> => typeof value === "object" && value !== null && !Array.isArray(value);

/** A whole number that fits 32 bits, signed: what every host reads a number of the bridge as. */
const isInt = (value: unknown): boolean => typeof value === "number" && Number.isInteger(value) && value >= -2147483648 && value <= 2147483647;

const isHostDiagnostic = (value: unknown): boolean =>
  isObject(value)
  && (value["severity"] === "error" || value["severity"] === "warning" || value["severity"] === "info")
  && typeof value["code"] === "string"
  && typeof value["message"] === "string"
  && (value["path"] === undefined || typeof value["path"] === "string")
  && (value["line"] === undefined || isInt(value["line"]))
  && (value["column"] === undefined || isInt(value["column"]));

/**
 * Whether a message is one the client may send its host, with every member of the kind a host may rely on. Only the
 * tests need it (the client's messages are typed): it is the rule the fixtures' `valid` states for `toHost`, and what
 * a host's reader of a message has to agree with.
 */
function isToHost(data: unknown): data is ToHost {
  if (!isObject(data)) {
    return false;
  }

  const m = data;
  switch (m["type"]) {
    case "ready":
      return isInt(m["documentId"]);
    case "sourceChanged":
      return isInt(m["documentId"])
        && typeof m["path"] === "string"
        && Array.isArray(m["edits"])
        && m["edits"].every((e) => isObject(e) && isInt(e["start"]) && isInt(e["end"]) && typeof e["newText"] === "string");
    case "dirtyChanged":
      return isInt(m["documentId"]) && typeof m["isDirty"] === "boolean";
    case "openFile":
      return typeof m["path"] === "string" && (m["line"] === undefined || isInt(m["line"])) && (m["column"] === undefined || isInt(m["column"]));
    case "openDesigner":
      return typeof m["path"] === "string" && m["path"] !== "";
    case "tool":
      return typeof m["itemId"] === "string" || m["itemId"] === null;
    case "toolWindow":
      return (m["panel"] === "toolbox" || m["panel"] === "properties" || m["panel"] === "outline") && (m["toggle"] === undefined || m["toggle"] === true);
    case "addTool":
      return typeof m["itemId"] === "string";
    case "toolDrag":
      return typeof m["itemId"] === "string" && (m["phase"] === "move" || m["phase"] === "drop" || m["phase"] === "cancel");
    case "toolDrop":
      return typeof m["itemId"] === "string" && typeof m["screenX"] === "number" && Number.isFinite(m["screenX"]) && typeof m["screenY"] === "number" && Number.isFinite(m["screenY"]);
    case "viewReady":
    case "saveRequested":
      return true;
    case "diagnostics":
      return (m["documentId"] === undefined ? typeof m["path"] === "string" : isInt(m["documentId"]))
        && (m["path"] === undefined || typeof m["path"] === "string")
        && Array.isArray(m["diagnostics"])
        && m["diagnostics"].every(isHostDiagnostic);
    case "selectionBounds":
      return isInt(m["documentId"]) && (typeof m["name"] === "string" || m["name"] === null) && isInt(m["x"]) && isInt(m["y"]) && isInt(m["width"]) && isInt(m["height"]);
    case "commandStates":
      return isInt(m["documentId"]) && Array.isArray(m["enabled"]) && m["enabled"].every((id) => typeof id === "string");
    case "timings":
      return isInt(m["documentId"]) && isInt(m["openMs"]) && isInt(m["firstFrameMs"])
        && (m["protocolVersion"] === undefined || isInt(m["protocolVersion"]))
        && (m["serverVersion"] === undefined || typeof m["serverVersion"] === "string");
    case "buildProgress":
      // One line of at most 120 characters, or none.
      return (m["text"] === null || (typeof m["text"] === "string" && m["text"].length <= 120 && !/[\r\n]/.test(m["text"]))) && typeof m["cancellable"] === "boolean";
    case "notice":
      return (m["severity"] === "error" || m["severity"] === "info") && typeof m["message"] === "string" && m["message"] !== "" && m["message"].length <= 500;
    case "noticeCleared":
    case "restart":
      return true;
    case "editorDialog":
      return isInt(m["editorId"]) && isInt(m["width"]) && isInt(m["height"]) && typeof m["component"] === "string" && typeof m["property"] === "string" && typeof m["resizable"] === "boolean";
    case "editorDialogClosed":
      return isInt(m["editorId"]);
    case "editorDialogRoom":
      return typeof m["needed"] === "boolean";
    case "nativeDialog":
    case "nativeDialogClosed":
      return isInt(m["handle"]);
    default:
      return false;
  }
}

describe("the bridge's fixtures", () => {
  it("say which messages of the client a host may rely on (isToHost, the tests' own)", () => {
    for (const f of fixtures.toHost) {
      expect(isToHost(f.message), f.name).toBe(f.valid);
    }
  });

  it("isFromHost takes the valid messages of a host and refuses the others", () => {
    for (const fixture of fixtures.fromHost) {
      expect(isFromHost(fixture.message), fixture.name).toBe(fixture.valid);
    }
  });

  it("have a valid message of every type, and of no other", () => {
    // A type added to the union does not compile here until it is listed, and fails until it has a fixture.
    const fromHost: Record<FromHost["type"], true> = { reload: true, command: true, save: true, active: true, tool: true, addTool: true, toolDrag: true, toolDrop: true, theme: true, buildState: true, readOnly: true, settings: true, cancelBuild: true, editorDialog: true };
    const toHostTypes: Record<ToHost["type"], true> = {
      ready: true,
      sourceChanged: true,
      dirtyChanged: true,
      openFile: true,
      openDesigner: true,
      tool: true,
      toolWindow: true,
      addTool: true,
      toolDrag: true,
      toolDrop: true,
      viewReady: true,
      diagnostics: true,
      selectionBounds: true,
      commandStates: true,
      timings: true,
      buildProgress: true,
      notice: true,
      noticeCleared: true,
      restart: true,
      nativeDialog: true,
      nativeDialogClosed: true,
      editorDialog: true,
      editorDialogClosed: true,
      editorDialogRoom: true,
      saveRequested: true,
    };
    expect(validTypes(fixtures.fromHost)).toEqual(Object.keys(fromHost).sort());
    expect(validTypes(fixtures.toHost)).toEqual(Object.keys(toHostTypes).sort());
    const names = [...fixtures.toHost.map((f) => `toHost ${f.name}`), ...fixtures.fromHost.map((f) => `fromHost ${f.name}`)];
    expect(new Set(names).size).toBe(names.length);
  });

  it("are what the client sends its host", async () => {
    const { connectHost, hostMessage } = await import("../src/hostbridge");
    const handlers = new Map<string, (p: unknown) => void>();
    const client = {
      notify: () => undefined,
      on: (method: string, handler: (p: unknown) => void) => {
        handlers.set(method, handler);
        return () => undefined;
      },
      request: () => Promise.resolve(null),
    };
    // Whatever the client sends is a message a host may rely on.
    const all: unknown[] = [];
    const sent: unknown[] = [];
    const channel = {
      send: (m: unknown) => {
        all.push(m);
        sent.push(m);
      },
      listen: () => () => undefined,
    };
    // The messages the page builds itself (a tool window's choice, a file to open, a form that did not open).
    for (const [built, name] of [
      [hostMessage.openFile("/p/Form1.cs"), "openFile"],
      [hostMessage.openFile("/p/Form1.cs", 12), "openFile at a line"],
      [hostMessage.openFile("/p/Form1.cs", 12, 9), "openFile at a line and column"],
      [hostMessage.tool("System.Windows.Forms.Button"), "tool"],
      [hostMessage.tool(null), "tool: none"],
      [hostMessage.addTool("System.Windows.Forms.Button"), "addTool"],
      [hostMessage.toolDrag("System.Windows.Forms.Button", "move"), "toolDrag"],
      [hostMessage.toolDrag("System.Windows.Forms.Button", "drop"), "toolDrag: the drop"],
      [hostMessage.toolDrag("System.Windows.Forms.Button", "cancel"), "toolDrag: cancelled"],
      [hostMessage.toolWindow("outline"), "toolWindow: the outline"],
      [hostMessage.viewReady(), "viewReady"],
      [hostMessage.restart(), "restart"],
    ] as const) {
      expect(built, name).toEqual(fixture(name));
      all.push(built);
    }

    // The progress of a build and a notice, for the host's own status bar and notification.
    const { buildProgressMessage } = await import("../src/buildprogress");
    const { noticeMessage, noticeClearedMessage } = await import("../src/notices");
    for (const [built, name] of [
      [buildProgressMessage({ text: "Building the project… 12 s", cancellable: true }), "buildProgress"],
      [buildProgressMessage({ text: null, cancellable: false }), "buildProgress: none"],
      [noticeMessage("error", "The control cannot be moved there."), "notice"],
      [noticeMessage("info", "Toolbox refreshed"), "notice: an info"],
      [noticeClearedMessage(), "noticeCleared"],
      // What is too long for a host's status bar or notification is cut by the page, never sent.
      [buildProgressMessage({ text: `Building the project…\n${"x".repeat(300)}`, cancellable: false }), "buildProgress: a line cut to its first"],
    ] as const) {
      expect(built, name).toEqual(fixture(name));
      all.push(built);
    }

    const failed = fixture("diagnostics of a form that did not open") as { path: string; diagnostics: object[] };
    const notOpened = hostMessage.openFailed(failed.path, [{ ...failed.diagnostics[0]!, componentId: "gauge1" }] as never);
    expect(notOpened).toEqual(failed);
    all.push(notOpened);
    // The problems of the document's load, as document/open answered them (a component is not the host's business).
    const problems = (fixture("diagnostics") as { diagnostics: object[] }).diagnostics;
    // The page gives the list it heard last, read when it connects (a change may come between the load and then).
    let reads = 0;
    const start = {
      get diagnostics() {
        reads++;
        return [{ ...problems[0]!, componentId: "gauge1" }, ...problems.slice(1)];
      },
      timings: Promise.resolve({ openMs: 412.3, firstFrameMs: 467.6 }),
      session: { protocolVersion: 19, serverVersion: "0.1.300" },
      // The selection the page heard before it had a host (the one the document opened with), read when it connects.
      get selection() {
        reads++;
        return { documentId: 4, componentIds: ["okButton"], primaryId: "okButton", primaryBounds: { x: 164, y: 108, width: 75, height: 26 } };
      },
      // The command states that came with it, read when it connects too.
      get commands() {
        reads++;
        return [{ id: "edit.undo", enabled: true }, { id: "edit.redo", enabled: false }, { id: "edit.copy", enabled: true }, { id: "format.alignLefts", enabled: true, checked: false }];
      },
    };
    expect(reads).toBe(0);
    const link = connectHost(client as never, 4, channel as never, undefined, undefined, undefined, undefined, start as never);
    expect(reads).toBeGreaterThan(2);
    // Ready first, then the load's problems, the selection and the command states as they are by now; the timings
    // once they are known, in whole milliseconds.
    expect(sent.splice(0)).toEqual([fixture("ready"), fixture("diagnostics"), fixture("selectionBounds"), fixture("commandStates")]);
    await start.timings;
    expect(sent.pop()).toEqual(fixture("timings with the connection"));
    handlers.get("diagnostics/update")!({ documentId: 4, diagnostics: [] });
    expect(sent.pop()).toEqual(fixture("diagnostics: none"));
    handlers.get("diagnostics/update")!({ documentId: 5, diagnostics: [] });
    // The primary selection with its bounds; none; a primary without bounds (a tray component) by its name alone.
    // Whole numbers, whatever the layout gave.
    handlers.get("selection/changed")!({ documentId: 4, componentIds: ["cancelButton", "okButton"], primaryId: "okButton", primaryBounds: { x: 164.4, y: 107.5, width: 75.2, height: 25.6 } });
    expect(sent.pop()).toEqual(fixture("selectionBounds"));
    handlers.get("selection/changed")!({ documentId: 4, componentIds: [] });
    expect(sent.pop()).toEqual(fixture("selectionBounds: none"));
    handlers.get("selection/changed")!({ documentId: 4, componentIds: ["timer1"], primaryId: "timer1" });
    expect(sent.pop()).toEqual(fixture("selectionBounds: a component without bounds"));
    handlers.get("selection/changed")!({ documentId: 5, componentIds: [] });
    // The enabled commands, for a host's own menus; another document's are not this page's.
    handlers.get("commands/changed")!({ documentId: 4, states: [{ id: "edit.undo", enabled: true }, { id: "edit.redo", enabled: false }, { id: "edit.copy", enabled: true }, { id: "format.alignLefts", enabled: true, checked: false }] });
    expect(sent.pop()).toEqual(fixture("commandStates"));
    handlers.get("commands/changed")!({ documentId: 5, states: [] });
    const changed = fixture("sourceChanged") as { path: string; edits: unknown[] };
    handlers.get("document/sourceChanged")!({ documentId: 4, path: changed.path, edits: changed.edits });
    expect(sent.pop()).toEqual(changed);
    handlers.get("document/dirtyChanged")!({ documentId: 4, isDirty: true });
    expect(sent.pop()).toEqual(fixture("dirtyChanged"));
    // An agent's open_document: the host opens the form in its designer.
    handlers.get("designer/openDocument")!({ path: "/p/Form1.cs" });
    expect(sent.pop()).toEqual(fixture("openDesigner"));
    link.openFile("/p/Form1.cs");
    expect(sent.pop()).toEqual(fixture("openFile"));
    link.openFile("/p/Form1.cs", 12);
    expect(sent.pop()).toEqual(fixture("openFile at a line"));
    link.openFile("/p/Form1.cs", 12, 9);
    expect(sent.pop()).toEqual(fixture("openFile at a line and column"));
    link.showToolWindow("toolbox");
    expect(sent.pop()).toEqual(fixture("toolWindow: the toolbox"));
    link.showToolWindow("toolbox", true);
    expect(sent.pop()).toEqual(fixture("toolWindow: the toolbox, toggled"));
    expect(sent).toEqual([]);
    expect(all.length).toBeGreaterThan(15);
    for (const message of all) {
      expect(isToHost(message), JSON.stringify(message)).toBe(true);
    }
  });

  it("a page without a selection yet, or with another document's, tells its host none at the start", async () => {
    const { connectHost } = await import("../src/hostbridge");
    const client = { notify: () => undefined, on: () => () => undefined, request: () => Promise.resolve(null) };
    for (const selection of [undefined, { documentId: 5, componentIds: ["okButton"], primaryId: "okButton" }]) {
      const sent: unknown[] = [];
      connectHost(client as never, 4, { send: (m: unknown) => sent.push(m), listen: () => () => undefined } as never, undefined, undefined, undefined, undefined, { selection } as never);
      expect(sent).toEqual([fixture("ready")]);
    }
  });

  it("a page that heard no command states yet tells its host none; states with none enabled are told", async () => {
    const { connectHost } = await import("../src/hostbridge");
    const client = { notify: () => undefined, on: () => () => undefined, request: () => Promise.resolve(null) };
    for (const [commands, expected] of [
      [undefined, [fixture("ready")]],
      [[{ id: "edit.undo", enabled: false }, { id: "format.alignLefts", enabled: false, checked: false }], [fixture("ready"), fixture("commandStates: none enabled")]],
    ] as const) {
      const sent: unknown[] = [];
      connectHost(client as never, 4, { send: (m: unknown) => sent.push(m), listen: () => () => undefined } as never, undefined, undefined, undefined, undefined, { commands } as never);
      expect(sent).toEqual(expected);
    }
  });

  it("a page closed before its first frame sends no timings, without an unhandled error", async () => {
    const { connectHost } = await import("../src/hostbridge");
    const client = { notify: () => undefined, on: () => () => undefined, request: () => Promise.resolve(null) };
    const sent: unknown[] = [];
    const unhandled: unknown[] = [];
    const listener = (reason: unknown) => unhandled.push(reason);
    process.on("unhandledRejection", listener);
    try {
      connectHost(client as never, 4, { send: (m) => sent.push(m), listen: () => () => undefined }, undefined, undefined, undefined, undefined, { timings: Promise.reject(new Error("closed")) });
      await new Promise((resolve) => setTimeout(resolve, 0));
      expect(sent).toEqual([fixture("ready")]);
      expect(unhandled).toEqual([]);
    } finally {
      process.off("unhandledRejection", listener);
    }
  });

  it("are what the client takes from its host", async () => {
    const { connectHost } = await import("../src/hostbridge");
    const calls: unknown[] = [];
    const client = {
      notify: (method: string, params: unknown) => calls.push([method, params]),
      on: () => () => undefined,
      request: (method: string, params: unknown) => {
        calls.push([method, params]);
        return Promise.resolve(null);
      },
    };
    let receive: (data: unknown) => void = () => undefined;
    connectHost(
      client as never,
      4,
      { send: () => undefined, listen: (r) => ((receive = r), () => undefined) },
      (itemId) => calls.push(["tool", itemId]),
      (itemId) => calls.push(["addTool", itemId]),
      undefined,
      (theme) => calls.push(["theme", theme]),
      undefined,
      () => calls.push(["cancelBuild"]),
      (drag) => calls.push(["toolDrag", drag]),
      (itemId, screenX, screenY) => calls.push(["toolDrop", itemId, screenX, screenY]),
      (editorId, action) => calls.push(["editorDialog", editorId, action]),
    );
    // Each valid message does something; an invalid one nothing, and it does not throw.
    for (const fixture of fixtures.fromHost) {
      const before = calls.length;
      receive(fixture.message);
      expect(calls.length - before, fixture.name).toBe(fixture.valid ? 1 : 0);
    }

    const reload = fixtures.fromHost.find((f) => f.name === "reload")!.message as { path: string; text: string };
    expect(calls.slice(0, 4)).toEqual([
      ["document/reload", { documentId: 4, path: reload.path, text: reload.text }],
      ["command/invoke", { documentId: 4, commandId: "edit.undo" }],
      ["document/save", { documentId: 4 }],
      ["document/activate", { documentId: 4 }],
    ]);
    // A drag from the toolbox tool window, carried into this page: a point while it moves and at the drop, none
    // when it leaves.
    expect(calls.filter((c) => (c as unknown[])[0] === "toolDrag")).toEqual([
      ["toolDrag", { itemId: "System.Windows.Forms.Button", phase: "move", x: 120, y: 84 }],
      ["toolDrag", { itemId: "System.Windows.Forms.Button", phase: "drop", x: 130, y: 90 }],
      ["toolDrag", { itemId: "System.Windows.Forms.Button", phase: "leave" }],
    ]);
  });
});

describe("the host's build state, read-only state and settings", () => {
  /** A client on a fake transport, connected to a host; what it sent the server since. */
  async function connected(): Promise<{ transport: FakeTransport; receive: (data: unknown) => void }> {
    const { connectHost } = await import("../src/hostbridge");
    const transport = new FakeTransport();
    let receive: (data: unknown) => void = () => undefined;
    connectHost(new RpcClient(transport), 4, { send: () => undefined, listen: (r) => ((receive = r), () => undefined) });
    return { transport, receive };
  }

  it("become project/buildState, document/setReadOnly and settings/changed", async () => {
    const { transport, receive } = await connected();
    receive({ type: "buildState", building: true });
    receive({ type: "buildState", building: false });
    receive({ type: "readOnly", readOnly: true, reason: "Read-only while debugging." });
    receive({ type: "readOnly", readOnly: false });
    receive({ type: "settings", gridSize: 8, snapToGrid: true });
    receive({ type: "settings", snapToGrid: false });
    receive({ type: "settings", modernCode: false });
    receive({ type: "settings", modernCode: "no" });
    receive({ type: "settings" });
    receive({ type: "settings", gridSize: -1 });
    receive({ type: "buildState" });
    expect(transport.sent).toEqual([
      { jsonrpc: "2.0", method: "project/buildState", params: { building: true } },
      { jsonrpc: "2.0", method: "project/buildState", params: { building: false } },
      { jsonrpc: "2.0", id: 1, method: "document/setReadOnly", params: { documentId: 4, readOnly: true, reason: "Read-only while debugging." } },
      { jsonrpc: "2.0", id: 2, method: "document/setReadOnly", params: { documentId: 4, readOnly: false } },
      { jsonrpc: "2.0", method: "settings/changed", params: { gridSize: 8, snapToGrid: true } },
      { jsonrpc: "2.0", method: "settings/changed", params: { snapToGrid: false } },
      { jsonrpc: "2.0", method: "settings/changed", params: { modernCode: false } },
    ]);
  });

  it("a command of the host that a read-only document refuses is no error of the page", async () => {
    const { transport, receive } = await connected();
    receive({ type: "command", commandId: "edit.delete" });
    expect(transport.sent.at(-1)).toMatchObject({ method: "command/invoke", params: { documentId: 4, commandId: "edit.delete" } });
    // An unhandled rejection would fail the run.
    transport.fail(RpcErrorCodes.documentReadOnly, "Read-only while debugging.");
    await new Promise((resolve) => setTimeout(resolve, 0));
    receive({ type: "save" });
    expect(transport.sent.at(-1)).toMatchObject({ method: "document/save" });
  });

  it("a server without read-only documents is tolerated; another error is said in the console", async () => {
    const said = vi.spyOn(console, "error").mockImplementation(() => undefined);
    try {
      const { transport, receive } = await connected();
      receive({ type: "readOnly", readOnly: true });
      transport.fail(RpcErrorCodes.notImplemented, "document/setReadOnly is not implemented.");
      await new Promise((resolve) => setTimeout(resolve, 0));
      expect(said).not.toHaveBeenCalled();
      // The page goes on.
      receive({ type: "save" });
      expect(transport.sent.at(-1)).toMatchObject({ method: "document/save" });
      transport.respond(null);

      receive({ type: "readOnly", readOnly: true });
      transport.fail(RpcErrorCodes.invalidParams, "Document 4 is not open.");
      await new Promise((resolve) => setTimeout(resolve, 0));
      expect(said).toHaveBeenCalledTimes(1);
      expect(said.mock.calls[0]![1]).toMatchObject({ code: RpcErrorCodes.invalidParams });
    } finally {
      said.mockRestore();
    }
  });
});

describe("isFromHost", () => {
  it("takes the host's messages and nothing else", () => {
    expect(isFromHost({ type: "reload", path: "/p/Form1.Designer.cs", text: "x" })).toBe(true);
    expect(isFromHost({ type: "command", commandId: "edit.undo" })).toBe(true);
    expect(isFromHost({ type: "save" })).toBe(true);
    expect(isFromHost({ type: "active" })).toBe(true);
    expect(isFromHost({ type: "addTool", itemId: "System.Windows.Forms.Button" })).toBe(true);
    expect(isFromHost({ type: "addTool", itemId: null })).toBe(false);
    expect(isFromHost({ type: "tool", itemId: "System.Windows.Forms.Button" })).toBe(true);
    expect(isFromHost({ type: "tool", itemId: null })).toBe(true);
    expect(isFromHost({ type: "tool", itemId: 3 })).toBe(false);
    expect(isFromHost({ type: "reload", path: "/p/Form1.Designer.cs" })).toBe(false);
    expect(isFromHost({ type: "eval", code: "1" })).toBe(false);
    expect(isFromHost({ type: "theme", theme: "light" })).toBe(true);
    expect(isFromHost({ type: "theme", theme: "dark" })).toBe(true);
    expect(isFromHost({ type: "theme", theme: "blue" })).toBe(false);
    expect(isFromHost({ type: "theme" })).toBe(false);
    expect(isFromHost("save")).toBe(false);
    expect(isFromHost(null)).toBe(false);
  });
});

describe("connectHost", () => {
  it("relays the document's source changes and runs the host's requests", async () => {
    const { connectHost } = await import("../src/hostbridge");
    const handlers = new Map<string, (p: unknown) => void>();
    const requests: [string, unknown][] = [];
    const notifications: [string, unknown][] = [];
    const client = {
      notify: (method: string, params: unknown) => notifications.push([method, params]),
      on: (method: string, handler: (p: unknown) => void) => {
        handlers.set(method, handler);
        return () => undefined;
      },
      request: (method: string, params: unknown) => {
        requests.push([method, params]);
        return Promise.resolve(null);
      },
    };
    const sent: unknown[] = [];
    let receive: (data: unknown) => void = () => undefined;
    connectHost(client as never, 4, { send: (m) => sent.push(m), listen: (r) => ((receive = r), () => undefined) });
    expect(sent).toEqual([{ type: "ready", documentId: 4 }]);
    handlers.get("document/sourceChanged")!({ documentId: 4, path: "/p/F.Designer.cs", edits: [{ start: 1, end: 2, newText: "x" }] });
    handlers.get("document/sourceChanged")!({ documentId: 5, path: "/p/G.Designer.cs", edits: [] });
    expect(sent).toHaveLength(2);
    receive({ type: "reload", path: "/p/F.Designer.cs", text: "t" });
    receive({ type: "command", commandId: "edit.undo" });
    receive({ type: "eval", code: "1" });
    expect(requests).toEqual([
      ["document/reload", { documentId: 4, path: "/p/F.Designer.cs", text: "t" }],
      ["command/invoke", { documentId: 4, commandId: "edit.undo" }],
    ]);

    // The designer's toolbar asks for the host's tool window.
    const link = connectHost(client as never, 4, { send: (m) => sent.push(m), listen: () => () => undefined });
    link.showToolWindow("properties");
    expect(sent.at(-1)).toEqual({ type: "toolWindow", panel: "properties" });

    // The IDE made this designer its active editor: the MCP tools act on it.
    receive({ type: "active" });
    expect(notifications).toEqual([["document/activate", { documentId: 4 }]]);
  });

  it("passes the IDE's theme changes to the page", async () => {
    const { connectHost } = await import("../src/hostbridge");
    const client = { notify: () => undefined, on: () => () => undefined, request: () => Promise.resolve(null) };
    let receive: (data: unknown) => void = () => undefined;
    const themes: string[] = [];
    connectHost(client as never, 1, { send: () => undefined, listen: (r) => ((receive = r), () => undefined) }, undefined, undefined, undefined, (t) => themes.push(t));
    receive({ type: "theme", theme: "light" });
    receive({ type: "theme", theme: "sepia" });
    receive({ type: "theme", theme: "dark" });
    expect(themes).toEqual(["light", "dark"]);
  });

  it("passes the IDE's colors and font with its theme", async () => {
    const { connectHost } = await import("../src/hostbridge");
    const client = { notify: () => undefined, on: () => () => undefined, request: () => Promise.resolve(null) };
    let receive: (data: unknown) => void = () => undefined;
    const looks: unknown[] = [];
    connectHost(client as never, 1, { send: () => undefined, listen: (r) => ((receive = r), () => undefined) }, undefined, undefined, undefined, (t, look) => looks.push([t, look]));
    receive({ type: "theme", theme: "dark", colors: { "TreeView.Background": "#1f1f1f" }, font: { family: "Segoe UI", size: 12 } });
    receive({ type: "theme", theme: "light" });
    receive({ type: "theme", theme: "dark", colors: { "TreeView.Background": 3 } });
    expect(looks).toEqual([
      ["dark", { colors: { "TreeView.Background": "#1f1f1f" }, font: { family: "Segoe UI", size: 12 } }],
      ["light", {}],
    ]);
  });
});

describe("listenForViewTheme", () => {
  it("passes a tool window's theme changes from Visual Studio, and nothing in a browser", async () => {
    const { listenForViewTheme } = await import("../src/hostbridge");
    let listener: (e: { data: unknown }) => void = () => undefined;
    const self = { chrome: { webview: { postMessage: () => undefined, addEventListener: (_: string, l: (e: { data: unknown }) => void) => (listener = l) } } };
    const themes: string[] = [];
    const looks: unknown[] = [];
    listenForViewTheme(self as never, "vs", (t, look) => {
      themes.push(t);
      looks.push(look);
    });
    listener({ data: { type: "theme", theme: "light", colors: { "Shell.AccentFillDefault": "#5649b0" } } });
    listener({ data: { type: "save" } });
    expect(themes).toEqual(["light"]);
    expect(looks).toEqual([{ colors: { "Shell.AccentFillDefault": "#5649b0" } }]);

    const browser = { parent: null as unknown };
    browser.parent = browser;
    expect(() => listenForViewTheme(browser as never, "standalone", () => themes.push("x"))).not.toThrow();
    expect(themes).toEqual(["light"]);
  });

  it("is one listener at a time: stopped, it hears nothing more, and the document's connection is the only one", async () => {
    const { connectHost, listenForViewTheme, webView2Channel, parentWindowChannel, jcefChannel } = await import("../src/hostbridge");
    const client = { notify: () => undefined, on: () => () => undefined, request: () => Promise.resolve(null) };
    const theme = { type: "theme", theme: "dark", colors: { "Shell.AccentFillDefault": "#9184ee" } };

    // Visual Studio (WebView2): the page's early listener, then connectHost's; the theme is taken once.
    const listeners = new Set<(e: { data: unknown }) => void>();
    const vs = {
      chrome: {
        webview: {
          postMessage: () => undefined,
          addEventListener: (_: string, l: (e: { data: unknown }) => void) => listeners.add(l),
          removeEventListener: (_: string, l: (e: { data: unknown }) => void) => listeners.delete(l),
        },
      },
    };
    const heard: string[] = [];
    const stop = listenForViewTheme(vs as never, "vs", () => heard.push("early"));
    listeners.forEach((l) => l({ data: theme }));
    expect(heard).toEqual(["early"]);
    stop();
    connectHost(client as never, 1, webView2Channel(vs as never), undefined, undefined, undefined, () => heard.push("connected"));
    expect(listeners.size).toBe(1);
    listeners.forEach((l) => l({ data: theme }));
    expect(heard).toEqual(["early", "connected"]);

    // A WebView2 that cannot take a listener off: the stopped one still hears nothing.
    const kept: ((e: { data: unknown }) => void)[] = [];
    const old = { chrome: { webview: { postMessage: () => undefined, addEventListener: (_: string, l: (e: { data: unknown }) => void) => kept.push(l) } } };
    const quiet: string[] = [];
    listenForViewTheme(old as never, "vs", () => quiet.push("early"))();
    kept.forEach((l) => l({ data: theme }));
    expect(quiet).toEqual([]);

    // VS Code (the parent window): the same.
    const windowListeners = new Set<(e: { source: unknown; data: unknown }) => void>();
    const parent = { postMessage: () => undefined };
    const frame = {
      parent,
      addEventListener: (_: string, l: (e: { source: unknown; data: unknown }) => void) => windowListeners.add(l),
      removeEventListener: (_: string, l: (e: { source: unknown; data: unknown }) => void) => windowListeners.delete(l),
    };
    const inFrame: string[] = [];
    const stopFrame = listenForViewTheme(frame as never, "vscode", () => inFrame.push("early"));
    stopFrame();
    connectHost(client as never, 1, parentWindowChannel(frame as never, parent as never), undefined, undefined, undefined, () => inFrame.push("connected"));
    expect(windowListeners.size).toBe(1);
    windowListeners.forEach((l) => l({ source: parent, data: theme }));
    expect(inFrame).toEqual(["connected"]);

    // Rider (the window's one function): the later listener has the earlier one's place; stopping the earlier one
    // afterwards does not take the later one off.
    const jcef = { setInterval: () => 1, clearInterval: () => undefined, winformsNTHost: { send: () => undefined } } as { winformsNTReceive?: (data: unknown) => void };
    const inJcef: string[] = [];
    const stopJcef = listenForViewTheme(jcef as never, "rider", () => inJcef.push("early"));
    connectHost(client as never, 1, jcefChannel(jcef as never), undefined, undefined, undefined, () => inJcef.push("connected"));
    stopJcef();
    jcef.winformsNTReceive?.(theme);
    expect(inJcef).toEqual(["connected"]);
    // Stopped alone, the window has no listener.
    const alone = { setInterval: () => 1, clearInterval: () => undefined } as { winformsNTReceive?: (data: unknown) => void };
    listenForViewTheme(alone as never, "rider", () => undefined)();
    expect(alone.winformsNTReceive).toBeUndefined();
  });

  it("sends to the parent's own origin where the browser tells it, not to any page", async () => {
    const { parentWindowChannel } = await import("../src/hostbridge");
    const posted: unknown[][] = [];
    const parent = { postMessage: (...args: unknown[]) => posted.push(args) };
    const add = () => undefined;
    parentWindowChannel({ addEventListener: add, removeEventListener: add, location: { ancestorOrigins: ["vscode-webview://abc"] } } as never, parent as never).send({ type: "viewReady" });
    parentWindowChannel({ addEventListener: add, removeEventListener: add } as never, parent as never).send({ type: "viewReady" });
    expect(posted).toEqual([
      [{ type: "viewReady" }, "vscode-webview://abc"],
      [{ type: "viewReady" }, "*"],
    ]);
  });
});

describe("webView2Channel", () => {
  it("sends and receives through window.chrome.webview", async () => {
    const { webView2Channel } = await import("../src/hostbridge");
    const posted: unknown[] = [];
    let listener: ((e: { data: unknown }) => void) | null = null;
    const fake = { chrome: { webview: { postMessage: (m: unknown) => posted.push(m), addEventListener: (_: string, l: (e: { data: unknown }) => void) => (listener = l) } } };
    const channel = webView2Channel(fake as unknown as Window);
    channel.send({ type: "ready", documentId: 2 });
    const received: unknown[] = [];
    channel.listen((data) => received.push(data));
    listener!({ data: { type: "save" } });
    expect(posted).toEqual([{ type: "ready", documentId: 2 }]);
    expect(received).toEqual([{ type: "save" }]);
  });
});
