// The bridge to an IDE host (Phases 10 and 11): VS Code shows the client in an iframe of its webview,
// Rider in a JCEF browser. The host owns the text: the client relays each document/sourceChanged to it (it applies the
// edits to its document), and the host sends back what changed outside the designer (document/reload), designer
// commands (its keybindings) and saves.
import { RpcRequestError, type RpcClient } from "./rpc";
import { ignoreReadOnly } from "./readonly";
import { isHostTheme, type HostTheme } from "./hosttheme";
import { RpcErrorCodes, type CommandState, type Diagnostic, type DiagnosticSeverity, type SelectionChangedParams, type TextEdit } from "../../protocol-ts/src/protocol.generated";

/** A problem of the document as its host is told (the protocol's Diagnostic without the component). */
export interface HostDiagnostic {
  severity: DiagnosticSeverity;
  code: string;
  message: string;
  path?: string;
  /** 1-based, as the protocol's. */
  line?: number;
  column?: number;
}

/** What the client sends its host. */
export type ToHost =
  | { type: "ready"; documentId: number }
  | { type: "sourceChanged"; documentId: number; path: string; edits: readonly TextEdit[] }
  | { type: "dirtyChanged"; documentId: number; isDirty: boolean }
  | { type: "openFile"; path: string; line?: number; column?: number }
  /** An agent's open_document (the server's designer/openDocument): the host opens the form's file in its designer. */
  | { type: "openDesigner"; path: string }
  /** A toolbox tool window chose an item (null: none): the host passes it to the active designer. */
  | { type: "tool"; itemId: string | null }
  /** The designer's toolbar asks for a panel the host shows as a tool window. */
  | { type: "toolWindow"; panel: "toolbox" | "properties" | "outline"; toggle?: true }
  /** A toolbox tool window's item double-clicked: the host passes it to the active designer, which adds it. */
  | { type: "addTool"; itemId: string }
  /**
   * A toolbox tool window's item dragged with the pointer (Rider, whose browsers pass no drag to each other):
   * each move, the release (<c>drop</c>) and a cancel. The host finds the pointer on the screen and carries the drag
   * to the designer under it (the host's <c>toolDrag</c>).
   */
  | { type: "toolDrag"; itemId: string; phase: "move" | "drop" | "cancel" }
  /**
   * A toolbox tool window's item, dragged with the browser's drag and drop, was let go at a point of the screen (VS
   * Code, which passes no webview's drag to another): the host passes it to its designers (<c>toolDrop</c>).
   */
  | { type: "toolDrop"; itemId: string; screenX: number; screenY: number }
  /** A tool window's page listens for the host's messages (its theme) from now on. */
  | { type: "viewReady" }
  /**
   * Ctrl+S in the designer: the host saves the form's files (the code file, the .Designer.cs, the .resx) as
   * its own Save does, and then says so (<c>save</c>). In a host the server does not write the files: the IDE's
   * documents are what is saved.
   */
  | { type: "saveRequested" }
  /**
   * The document's problems, all of them, after its load and each time they change: the host shows them in its error
   * views. A form that did not open has no document: its message has the <c>path</c> the page was asked to open
   * in place of <c>documentId</c>, and no <c>ready</c> comes before it.
   */
  | { type: "diagnostics"; documentId?: number; path?: string; diagnostics: readonly HostDiagnostic[] }
  /**
   * The primary selection's name and bounds (its Location in its parent, and Size, as whole numbers), for the
   * host's status bar. A primary without bounds (a component of the tray) has its name and four zeros: a host shows
   * the name alone when the width and the height are both 0. <c>name</c> is null, and the numbers 0, when nothing
   * is selected.
   */
  | { type: "selectionBounds"; documentId: number; name: string | null; x: number; y: number; width: number; height: number }
  /**
   * The ids of the document's commands that are enabled now, on each commands/changed: a host whose own
   * commands run the designer's (Visual Studio's Edit menu, Undo and Redo, the Layout toolbar) enables them by it.
   */
  | { type: "commandStates"; documentId: number; enabled: readonly string[] }
  /**
   * Once per page, after its first frame: whole milliseconds from the page's start to the answer of document/open
   * and to the first painted frame, for the host's log; with them what the page's connection is (the protocol's
   * version and the server's), which the page's status line said and nothing shows now.
   */
  | { type: "timings"; documentId: number; openMs: number; firstFrameMs: number; protocolVersion?: number; serverVersion?: string }
  /**
   * The progress of a build of the project by the server, for the host's own status bar or progress (the
   * page has no status line): the line as it reads now ("Building the project… 12 s"), null when no build
   * runs, and whether the host may offer to cancel it (<c>cancelBuild</c>). Sent each time the line changes: once a
   * second while a build runs, and once at the page's start whatever it is (a page loaded again says that the
   * build its last page told of is not its own). One line, of at most 120 characters.
   */
  | { type: "buildProgress"; text: string | null; cancellable: boolean }
  /**
   * Something the page has to say that nothing else shows (a request the server refused), for the host's own
   * notification. Never empty, at most 500 characters.
   */
  | { type: "notice"; severity: "error" | "info"; message: string }
  /** What the page's last notice said is no longer so (the request went through): the host takes its notice away. */
  | { type: "noticeCleared" }
  /**
   * The page lost its connection and the user asks for the designer again: the host starts it again its
   * own way (a new page; a new server when the project's has stopped), as for a server that exited.
   */
  | { type: "restart" }
  /**
   * An editor's dialog opened as a window of the system, with its handle (an HWND on Windows, a whole number
   * of 32 bits): the host makes its own main window the dialog's owner and is blocked until that window is gone, as
   * under a modal dialog of its own. The host finds the end itself (the window no longer exists).
   */
  | { type: "nativeDialog"; handle: number }
  /**
   * That dialog has ended: a host that cannot watch another process's window (macOS, Linux) and blocked its own
   * window while the dialog was open lets it go. Windows' hosts find the end themselves and may ignore it.
   */
  | { type: "nativeDialogClosed"; handle: number }
  /**
   * An editor's dialog for the host to show in a modal editor of its own (the page was asked for with
   * <c>dialogs=host</c>): the host opens a page with <c>view=editor</c> and <c>attach</c> the editor's id, about
   * <c>width</c> by <c>height</c> CSS pixels (a <c>resizable</c> dialog fills more), or answers <c>editorDialog</c> with <c>show</c> when it cannot.
   */
  | { type: "editorDialog"; editorId: number; width: number; height: number; component: string; property: string; resizable: boolean }
  /** That dialog has ended: the host closes its modal editor. */
  | { type: "editorDialogClosed"; editorId: number }
  /** The page of that modal editor: what the dialog opened over itself needs more room, or no longer does. */
  | { type: "editorDialogRoom"; needed: boolean };

/** What the host sends the client. */
export type FromHost =
  | { type: "reload"; path: string; text: string }
  | { type: "command"; commandId: string }
  | { type: "save" }
  /** This designer became the IDE's active editor: the MCP tools act on it when they name no document. */
  | { type: "active" }
  /** The toolbox tool window's choice, for this designer: the item a click or a drag on the surface adds. */
  | { type: "tool"; itemId: string | null }
  /** An item double-clicked in the toolbox tool window: added to the form at once. */
  | { type: "addTool"; itemId: string }
  /**
   * A drag from the toolbox tool window, carried into this designer's page: over it at <c>x</c>, <c>y</c> (CSS
   * pixels from the page's top-left corner) as it moves and where it is released (<c>drop</c>: the item is added
   * there when that is the surface), or <c>leave</c> (no point): it left the page or ended out of it.
   */
  | { type: "toolDrag"; itemId: string; phase: "move" | "drop"; x: number; y: number }
  | { type: "toolDrag"; itemId: string; phase: "leave" }
  /**
   * A drag from the toolbox tool window ended at a point of the screen (VS Code): when that is on this page's
   * surface, the item is added there (the page finds the point with the pointer event it sees there).
   */
  | { type: "toolDrop"; itemId: string; screenX: number; screenY: number }
  /**
   * The IDE's theme, when the page asks (ready, viewReady) and each time it changes: Auto follows it. With it
   * the IDE's look: <c>colors</c> by the host's own names (hosttheme.ts has the names the page reads) and the
   * <c>font</c> of its tool windows (the size in whole CSS pixels); the page's panels take them.
   */
  | { type: "theme"; theme: "light" | "dark"; colors?: Readonly<Record<string, string>>; font?: { family: string; size: number } }
  /** The IDE's build began or ended: the server holds its reload until the end (project/buildState). */
  | { type: "buildState"; building: boolean }
  /** The IDE makes this document read-only (a debug session, a file it may not edit) or editable again (document/setReadOnly). */
  | { type: "readOnly"; readOnly: boolean; reason?: string }
  /** The IDE's designer options, the ones that changed (settings/changed); at least one. */
  | { type: "settings"; gridSize?: number; snapToGrid?: boolean; modernCode?: boolean }
  /** The user cancelled, in the IDE, the build the page said can be cancelled (<c>buildProgress</c>). */
  | { type: "cancelBuild" }
  /**
   * An answer to the page's <c>editorDialog</c>: <c>show</c> it in the page (the host cannot), or <c>cancel</c> it (the
   * user closed the host's modal editor).
   */
  | { type: "editorDialog"; editorId: number; action: "show" | "cancel" };

/** Whether a message from the host is one the client understands. */
export function isFromHost(data: unknown): data is FromHost {
  if (typeof data !== "object" || data === null) {
    return false;
  }

  const m = data as Record<string, unknown>;
  return (m["type"] === "reload" && typeof m["path"] === "string" && typeof m["text"] === "string")
    || (m["type"] === "command" && typeof m["commandId"] === "string")
    || m["type"] === "save"
    || m["type"] === "active"
    || m["type"] === "cancelBuild"
    || (m["type"] === "editorDialog" && Number.isInteger(m["editorId"]) && (m["action"] === "show" || m["action"] === "cancel"))
    || (m["type"] === "tool" && (typeof m["itemId"] === "string" || m["itemId"] === null))
    || (m["type"] === "addTool" && typeof m["itemId"] === "string")
    || (m["type"] === "toolDrag" && typeof m["itemId"] === "string"
      && (m["phase"] === "leave" || ((m["phase"] === "move" || m["phase"] === "drop") && typeof m["x"] === "number" && Number.isFinite(m["x"]) && typeof m["y"] === "number" && Number.isFinite(m["y"]))))
    || (m["type"] === "toolDrop" && typeof m["itemId"] === "string" && typeof m["screenX"] === "number" && Number.isFinite(m["screenX"]) && typeof m["screenY"] === "number" && Number.isFinite(m["screenY"]))
    || (m["type"] === "theme" && (m["theme"] === "light" || m["theme"] === "dark") && isHostTheme(m))
    || (m["type"] === "buildState" && typeof m["building"] === "boolean")
    || (m["type"] === "readOnly" && typeof m["readOnly"] === "boolean" && (m["reason"] === undefined || typeof m["reason"] === "string"))
    || (m["type"] === "settings"
      && (m["gridSize"] !== undefined || m["snapToGrid"] !== undefined || m["modernCode"] !== undefined)
      && (m["gridSize"] === undefined || (typeof m["gridSize"] === "number" && Number.isFinite(m["gridSize"]) && m["gridSize"] > 0))
      && (m["snapToGrid"] === undefined || typeof m["snapToGrid"] === "boolean")
      && (m["modernCode"] === undefined || typeof m["modernCode"] === "boolean"));
}

/** How the client and its host exchange messages. */
export interface HostChannel {
  send(message: ToHost): void;
  /** Listens to the host from now on; the function returned stops it (the listener hears nothing more). */
  listen(receive: (data: unknown) => void): () => void;
}

/**
 * A channel whose "command" messages are offered to <c>takes</c> first: one it takes (true) is not passed on. The
 * page's open text entry takes the host's commands so (a key the IDE turned into a command must not act on the
 * design while the user types: Delete would delete the selected control). <c>before</c> is called ahead of every
 * other message that acts on the document as it is (the host saves, or adds a toolbox item): what the page still
 * holds back (the open entry's text) is committed first.
 */
export function commandsFirst(channel: HostChannel, takes: (commandId: string) => boolean, before: () => void = () => undefined): HostChannel {
  return {
    send: (message) => channel.send(message),
    listen: (receive) =>
      channel.listen((data) => {
        if (isFromHost(data)) {
          if (data.type === "command" && takes(data.commandId)) {
            return;
          }

          if (data.type === "save" || data.type === "addTool") {
            before();
          }
        }

        receive(data);
      }),
  };
}

/**
 * VS Code: the client is in an iframe of the webview; only the parent window is listened to, and what is sent goes
 * to the parent's own origin (the frame's first ancestor, where the browser tells it), not to any page that may
 * have taken the parent's place.
 */
export function parentWindowChannel(self: Window, host: Window): HostChannel {
  const origin = (self as { location?: { ancestorOrigins?: ArrayLike<string> } }).location?.ancestorOrigins?.[0] ?? "*";
  return {
    send: (message) => host.postMessage(message, origin),
    listen: (receive) => {
      const listener = (event: MessageEvent) => {
        if (event.source === host) {
          receive(event.data);
        }
      };
      self.addEventListener("message", listener);
      return () => self.removeEventListener("message", listener);
    },
  };
}

/** What WebView2 (Visual Studio) puts on the window: <c>chrome.webview</c>. */
interface WebView2Window {
  chrome?: {
    webview?: {
      postMessage(message: unknown): void;
      addEventListener(type: "message", listener: (e: { data: unknown }) => void): void;
      removeEventListener?(type: "message", listener: (e: { data: unknown }) => void): void;
    };
  };
}

/** Visual Studio: the client is a WebView2's page; messages go through <c>window.chrome.webview</c>. */
export function webView2Channel(self: Window): HostChannel {
  const webview = (self as unknown as WebView2Window).chrome?.webview;
  return {
    send: (message) => webview?.postMessage(message),
    listen: (receive) => {
      // Stopped, the listener hears nothing more, also where the listener itself cannot be taken off.
      let listening = true;
      const listener = (e: { data: unknown }) => {
        if (listening) {
          receive(e.data);
        }
      };
      webview?.addEventListener("message", listener);
      return () => {
        listening = false;
        webview?.removeEventListener?.("message", listener);
      };
    },
  };
}

/** What a JCEF host (Rider) puts on the window: a function that takes a message as JSON. */
interface JcefWindow {
  winformsNTHost?: { send(json: string): void };
  winformsNTReceive?: (data: unknown) => void;
}

/**
 * Rider: the client is the JCEF browser's page. The host injects <c>window.winformsNTHost.send</c> (a JBCefJSQuery)
 * and calls <c>window.winformsNTReceive(message)</c>; messages sent before the injection are queued.
 */
export function jcefChannel(self: Window): HostChannel {
  const w = self as unknown as JcefWindow;
  const queue: ToHost[] = [];
  const flush = () => {
    while (w.winformsNTHost && queue.length > 0) {
      w.winformsNTHost.send(JSON.stringify(queue.shift()));
    }
  };
  const timer = self.setInterval(() => {
    flush();
    if (w.winformsNTHost) {
      self.clearInterval(timer);
    }
  }, 50);
  return {
    send: (message) => {
      queue.push(message);
      flush();
    },
    // The host calls the one function of the window: a later listener takes an earlier one's place.
    listen: (receive) => {
      w.winformsNTReceive = receive;
      return () => {
        if (w.winformsNTReceive === receive) {
          delete w.winformsNTReceive;
        }
      };
    },
  };
}

/** What the client asks its host to do. */
export interface HostLink {
  /** Opens a file in the host's own editor (View Code, an event handler), at a line (1-based) when given. */
  openFile(path: string, line?: number, column?: number): void;

  /** Shows the host's tool window for a panel (the toolbox, the properties, the outline). */
  showToolWindow(panel: "toolbox" | "properties" | "outline", toggle?: boolean): void;

  /** An editor's dialog opened as a window of the system: the host owns it and is blocked while it is open. */
  nativeDialog(handle: number): void;

  /** That dialog has ended. */
  nativeDialogClosed(handle: number): void;

  /** An editor's dialog for the host to show. */
  editorDialog(dialog: { editorId: number; width: number; height: number; component: string; property: string; resizable: boolean }): void;

  /** That dialog has ended. */
  editorDialogClosed(editorId: number): void;

  /** Ctrl+S in the designer: the host saves the form's files. */
  requestSave(): void;
}

/** What the page knows of its document when it connects to the host. */
export interface HostStart {
  /**
   * The document's problems as the page last heard them (the answer of document/open, or a diagnostics/update since),
   * read when the page connects: the host is told them after <c>ready</c>.
   */
  readonly diagnostics?: readonly Diagnostic[];
  /** Milliseconds from the page's start to the answer of document/open and to the first painted frame, once both are known. */
  timings?: Promise<{ openMs: number; firstFrameMs: number }>;
  /** The page's connection, told with the timings: the protocol's version and the server's. */
  session?: { protocolVersion: number; serverVersion: string };
  /**
   * The document's selection as the page last heard it (selection/changed), read when the page connects: the
   * selection a document opens with is set before the page has a host to tell.
   */
  readonly selection?: SelectionChangedParams | undefined;
  /**
   * The document's command states as the page last heard them (commands/changed), read when the page connects: the
   * first ones come with the selection a document opens with, before the page has a host to tell.
   */
  readonly commands?: readonly CommandState[] | undefined;
}

/** The commands a host's own menus show enabled: the enabled ones' ids. */
function commandStates(documentId: number, states: readonly CommandState[]): ToHost {
  return { type: "commandStates", documentId, enabled: states.filter((s) => s.enabled).map((s) => s.id) };
}

/** The selection for the host's status bar: the primary's name and bounds in whole numbers. */
function selectionBounds(documentId: number, p: SelectionChangedParams): ToHost {
  const bounds = p.primaryBounds;
  return p.primaryId === undefined
    ? { type: "selectionBounds", documentId, name: null, x: 0, y: 0, width: 0, height: 0 }
    : bounds === undefined
      ? { type: "selectionBounds", documentId, name: p.primaryId, x: 0, y: 0, width: 0, height: 0 }
      : { type: "selectionBounds", documentId, name: p.primaryId, x: Math.round(bounds.x), y: Math.round(bounds.y), width: Math.round(bounds.width), height: Math.round(bounds.height) };
}

/** A problem as the host is told: the members a host uses, an absent one left out. */
function hostDiagnostic(d: Diagnostic): HostDiagnostic {
  return {
    severity: d.severity,
    code: d.code,
    message: d.message,
    ...(d.path === undefined ? {} : { path: d.path }),
    ...(d.line === undefined ? {} : { line: d.line }),
    ...(d.column === undefined ? {} : { column: d.column }),
  };
}

/**
 * The client's messages that are not relays of the server's notifications, built in one place: the bridge's fixtures
 * hold each (hostbridge.test.ts).
 */
export const hostMessage = {
  /** Opens a file in the host's own editor, at a line (1-based) when given. */
  // The column only with a line: the error page's place opens at the error itself.
  openFile: (path: string, line?: number, column?: number): ToHost =>
    line === undefined ? { type: "openFile", path } : column === undefined ? { type: "openFile", path, line } : { type: "openFile", path, line, column },
  /** A toolbox tool window's choice (null: none). */
  tool: (itemId: string | null): ToHost => ({ type: "tool", itemId }),
  /** A toolbox tool window's item double-clicked. */
  addTool: (itemId: string): ToHost => ({ type: "addTool", itemId }),
  /** A step of a toolbox tool window's drag, for the host to carry to the designer. */
  toolDrag: (itemId: string, phase: "move" | "drop" | "cancel"): ToHost => ({ type: "toolDrag", itemId, phase }),
  /** Where on the screen a toolbox tool window's drag was let go (VS Code). */
  toolDrop: (itemId: string, screenX: number, screenY: number): ToHost => ({ type: "toolDrop", itemId, screenX, screenY }),
  /** The designer's toolbar asks for a panel the host shows as a tool window. */
  /** toggle (the toolbar's panel buttons): the tool window closes when it is on screen. */
  toolWindow: (panel: "toolbox" | "properties" | "outline", toggle = false): ToHost => (toggle ? { type: "toolWindow", panel, toggle: true } : { type: "toolWindow", panel }),
  /** An editor's native dialog. */
  nativeDialog: (handle: number): ToHost => ({ type: "nativeDialog", handle }),
  /** That dialog has ended. */
  nativeDialogClosed: (handle: number): ToHost => ({ type: "nativeDialogClosed", handle }),
  /** An editor's dialog for the host to show. */
  editorDialog: (dialog: { editorId: number; width: number; height: number; component: string; property: string; resizable: boolean }): ToHost => ({ type: "editorDialog", ...dialog }),
  /** That dialog has ended. */
  editorDialogClosed: (editorId: number): ToHost => ({ type: "editorDialogClosed", editorId }),
  /** The dialog's page needs more room, or no longer does. */
  editorDialogRoom: (needed: boolean): ToHost => ({ type: "editorDialogRoom", needed }),
  /** A tool window's page listens for the host's messages from now on. */
  viewReady: (): ToHost => ({ type: "viewReady" }),
  /** Ctrl+S in the designer: the host saves the form's files. */
  saveRequested: (): ToHost => ({ type: "saveRequested" }),
  /** The page lost its connection and the user asks for the designer again. */
  restart: (): ToHost => ({ type: "restart" }),
  /** The form at <c>path</c> did not open: why, as the server said (the error's diagnostics). */
  openFailed: (path: string, diagnostics: readonly Diagnostic[]): ToHost => ({ type: "diagnostics", path, diagnostics: diagnostics.map(hostDiagnostic) }),
};

/** The look a theme message carries: its colors and font, each when sent. */
function lookOf(message: Extract<FromHost, { type: "theme" }>): HostTheme {
  return { ...(message.colors === undefined ? {} : { colors: message.colors }), ...(message.font === undefined ? {} : { font: message.font }) };
}

/** Connects the open document to its host: relays changes out, runs the host's requests. */
export function connectHost(
  client: RpcClient,
  documentId: number,
  channel: HostChannel,
  onTool?: (itemId: string | null) => void,
  onAddTool?: (itemId: string) => void,
  onDefaultAction?: () => void,
  onTheme?: (theme: "light" | "dark", look: HostTheme) => void,
  start?: HostStart,
  onCancelBuild?: () => void,
  onToolDrag?: (drag: { itemId: string; phase: "move" | "drop" | "leave"; x?: number; y?: number }) => void,
  onToolDrop?: (itemId: string, screenX: number, screenY: number) => void,
  onEditorDialog?: (editorId: number, action: "show" | "cancel") => void,
): HostLink {
  const send = (message: ToHost) => channel.send(message);
  const sendDiagnostics = (diagnostics: readonly Diagnostic[]) => send({ type: "diagnostics", documentId, diagnostics: diagnostics.map(hostDiagnostic) });
  client.on("diagnostics/update", (p) => {
    if (p.documentId === documentId) {
      sendDiagnostics(p.diagnostics);
    }
  });
  client.on("selection/changed", (p) => {
    if (p.documentId === documentId) {
      send(selectionBounds(documentId, p));
    }
  });
  client.on("commands/changed", (p) => {
    if (p.documentId === documentId) {
      send(commandStates(documentId, p.states));
    }
  });
  client.on("document/sourceChanged", (p) => {
    if (p.documentId === documentId) {
      send({ type: "sourceChanged", documentId, path: p.path, edits: p.edits });
    }
  });
  client.on("document/dirtyChanged", (p) => {
    if (p.documentId === documentId) {
      send({ type: "dirtyChanged", documentId, isDirty: p.isDirty });
    }
  });
  client.on("designer/openDocument", (p) => send({ type: "openDesigner", path: p.path }));
  channel.listen((data) => {
    if (!isFromHost(data)) {
      return;
    }

    const message = data;
    switch (message.type) {
      case "reload":
        void client.request("document/reload", { documentId, path: message.path, text: message.text });
        break;
      case "command":
        // The default action runs in the page (it opens the code in the host); the others on the server.
        if (message.commandId === "edit.defaultAction") {
          onDefaultAction?.();
        } else {
          // A command that would edit a document the host holds read-only is refused: the page's banner says why.
          void client.request("command/invoke", { documentId, commandId: message.commandId }).catch(ignoreReadOnly);
        }

        break;
      case "save":
        void client.request("document/save", { documentId });
        break;
      case "tool":
        onTool?.(message.itemId);
        break;
      case "addTool":
        onAddTool?.(message.itemId);
        break;
      case "toolDrop":
        onToolDrop?.(message.itemId, message.screenX, message.screenY);
        break;
      case "toolDrag":
        onToolDrag?.(message.phase === "leave" ? { itemId: message.itemId, phase: "leave" } : { itemId: message.itemId, phase: message.phase, x: message.x, y: message.y });
        break;
      case "active":
        client.notify("document/activate", { documentId });
        break;
      case "theme":
        onTheme?.(message.theme, lookOf(message));
        break;
      case "cancelBuild":
        onCancelBuild?.();
        break;
      case "editorDialog":
        onEditorDialog?.(message.editorId, message.action);
        break;
      case "buildState":
        client.notify("project/buildState", { building: message.building });
        break;
      case "readOnly":
        // A server without read-only documents (wpf-nt-designer's, until it has them) answers notImplemented: the
        // document stays editable, as before. Any other refusal is said in the page's console.
        client
          .request("document/setReadOnly", message.reason === undefined ? { documentId, readOnly: message.readOnly } : { documentId, readOnly: message.readOnly, reason: message.reason })
          .catch((error: unknown) => {
            if (!(error instanceof RpcRequestError && error.code === RpcErrorCodes.notImplemented)) {
              console.error("The host's read-only state was not applied.", error);
            }
          });
        break;
      case "settings":
        client.notify("settings/changed", {
          ...(message.gridSize === undefined ? {} : { gridSize: message.gridSize }),
          ...(message.snapToGrid === undefined ? {} : { snapToGrid: message.snapToGrid }),
          ...(message.modernCode === undefined ? {} : { modernCode: message.modernCode }),
        });
        break;
    }
  });
  send({ type: "ready", documentId });
  if (start?.diagnostics) {
    sendDiagnostics(start.diagnostics);
  }

  // The selection the document has by now (the one it opened with, or a later one): the relay above began after it.
  const selection = start?.selection;
  if (selection && selection.documentId === documentId) {
    send(selectionBounds(documentId, selection));
  }

  // The command states by now, for the same reason: without them the host's menus took every command as enabled
  // until the first change.
  if (start?.commands) {
    send(commandStates(documentId, start.commands));
  }

  // The timings are for a log: a page closed before its first frame sends none.
  start?.timings
    ?.then((t) =>
      send({
        type: "timings",
        documentId,
        openMs: Math.round(t.openMs),
        firstFrameMs: Math.round(t.firstFrameMs),
        ...(start.session === undefined ? {} : { protocolVersion: start.session.protocolVersion, serverVersion: start.session.serverVersion }),
      }),
    )
    .catch(() => undefined);
  return {
    openFile: (path, line, column) => send(hostMessage.openFile(path, line, column)),
    showToolWindow: (panel, toggle) => send(hostMessage.toolWindow(panel, toggle)),
    nativeDialog: (handle) => send(hostMessage.nativeDialog(handle)),
    nativeDialogClosed: (handle) => send(hostMessage.nativeDialogClosed(handle)),
    editorDialog: (dialog) => send(hostMessage.editorDialog(dialog)),
    editorDialogClosed: (editorId) => send(hostMessage.editorDialogClosed(editorId)),
    requestSave: () => send(hostMessage.saveRequested()),
  };
}

/**
 * The IDE's theme changes, for a page shown as its tool window (an attached view, which has no connectHost) and for
 * the designer's page until its document is open (connectHost follows the theme from then on): Auto follows them
 *; and the host's Cancel of a build of the page. The function returned stops the listening. Nothing
 * in a browser.
 */
export function listenForViewTheme(self: Window, host: string, onTheme: (theme: "light" | "dark", look: HostTheme) => void, onCancelBuild?: () => void): () => void {
  const channel = host === "vs" ? webView2Channel(self)
    : host === "rider" ? jcefChannel(self)
      : host === "vscode" && self.parent !== self ? parentWindowChannel(self, self.parent)
        : null;
  return (
    channel?.listen((data) => {
      if (isFromHost(data) && data.type === "theme") {
        onTheme(data.theme, lookOf(data));
      } else if (isFromHost(data) && data.type === "cancelBuild") {
        // A build of the page before its document is open, or of a form that did not open (Rebuild on its page).
        onCancelBuild?.();
      }
    }) ?? (() => undefined)
  );
}

/**
 * The channel of a page shown as an IDE's tool window (an attached view): it only sends (a toolbox's choice, a file to
 * open); null in a browser, where a view has no host.
 */
export function viewChannel(self: Window, host: string): ((message: ToHost) => void) | null {
  if (host === "vscode" && self.parent !== self) {
    const channel = parentWindowChannel(self, self.parent);
    return (message) => channel.send(message);
  }

  if (host === "rider") {
    const channel = jcefChannel(self);
    return (message) => channel.send(message);
  }

  if (host === "vs") {
    const channel = webView2Channel(self);
    return (message) => channel.send(message);
  }

  return null;
}
