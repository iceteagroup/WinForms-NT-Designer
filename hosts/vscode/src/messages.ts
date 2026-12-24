// The messages of the bridge between the web client and this extension (shared/web-client/src/hostbridge.ts): what
// the client's page sends (its ToHost), read here, and what the extension sends it (its FromHost), written here. The
// bridge is not versioned: a type this host does not know, and a known one that is malformed, are ignored. The unit
// suite checks both directions against shared/web-client/test/hostbridge.fixtures.json, which the client's tests and
// the other hosts' read too. This module must not import "vscode".

/** A replacement of the UTF-16 range [start, end) of a file's text. */
export interface TextEditDto {
  start: number;
  end: number;
  newText: string;
}

/** A problem of the document, as the page relays the server's (1-based line and column, when it has them). */
export interface HostDiagnostic {
  severity: "error" | "warning" | "info";
  code: string;
  message: string;
  path?: string;
  line?: number;
  column?: number;
}

/** The client's messages this host handles. */
export type ToHostMessage =
  | { type: "ready"; documentId: number }
  | { type: "sourceChanged"; path: string; edits: TextEditDto[] }
  | { type: "openFile"; path: string; line?: number; column?: number }
  /** An agent's open_document (MCP): the form's file in this designer. */
  | { type: "openDesigner"; path: string }
  | { type: "toolWindow"; panel: "toolbox" | "properties" | "outline"; toggle?: true }
  | { type: "tool"; itemId: string | null }
  | { type: "addTool"; itemId: string }
  /** A toolbox tool window's HTML drag was let go at a point of the screen: the designers hear it (toolDrop). */
  | { type: "toolDrop"; itemId: string; screenX: number; screenY: number }
  /**
   * The document's problems, all of them, after its load and on each change. A form that did not open has no
   * document: its message has the path the page was asked to open, and no ready comes before it.
   */
  | { type: "diagnostics"; documentId?: number; path?: string; diagnostics: HostDiagnostic[] }
  /**
   * The primary selection's name, Location in its parent and Size, for the status bar. A component without bounds
   * has its name and four zeros; nothing selected: a null name.
   */
  | { type: "selectionBounds"; documentId: number; name: string | null; x: number; y: number; width: number; height: number }
  /** Once per page: whole milliseconds from the page's start to the answer of document/open and to the first frame. */
  | { type: "timings"; documentId: number; openMs: number; firstFrameMs: number; protocolVersion?: number; serverVersion?: string }
  /** The page listens from its start (before its document is open): whatever its last page said of a build is over. */
  | { type: "viewReady" }
  /** The page lost its connection and the user asks for the designer again. */
  | { type: "restart" }
  /** Ctrl+S in the designer: VS Code saves the form's documents, and the page hears it (save). */
  | { type: "saveRequested" }
  /**
   * The progress of a build of the project by the server, for the status bar (the page has no status line):
   * the line as it reads now, null when no build runs, and whether the page can cancel it (cancelBuild).
   */
  | { type: "buildProgress"; text: string | null; cancellable: boolean }
  /** Something the page has to say that nothing else shows, for a notification of VS Code's. */
  | { type: "notice"; severity: "error" | "info"; message: string }
  /** An editor's dialog to show in a modal editor (editordialogs.ts), and its content's size in CSS pixels. */
  | { type: "editorDialog"; editorId: number; width: number; height: number; component: string; property: string; resizable: boolean }
  /** That dialog has ended. */
  | { type: "editorDialogClosed"; editorId: number }
  /** The modal editor's page: what the dialog opened over itself needs more room, or no longer does. */
  | { type: "editorDialogRoom"; needed: boolean };

/** A whole number that fits 32 bits, signed: what the bridge's numbers are. */
function isInt(value: unknown): boolean {
  return typeof value === "number" && Number.isInteger(value) && value >= -2147483648 && value <= 2147483647;
}

function isEdit(value: unknown): boolean {
  if (typeof value !== "object" || value === null) {
    return false;
  }

  const edit = value as Record<string, unknown>;
  return isInt(edit["start"]) && isInt(edit["end"]) && typeof edit["newText"] === "string";
}

function isDiagnostic(value: unknown): boolean {
  if (typeof value !== "object" || value === null) {
    return false;
  }

  const d = value as Record<string, unknown>;
  return (
    (d["severity"] === "error" || d["severity"] === "warning" || d["severity"] === "info")
    && typeof d["code"] === "string"
    && typeof d["message"] === "string"
    && (d["path"] === undefined || typeof d["path"] === "string")
    && (d["line"] === undefined || isInt(d["line"]))
    && (d["column"] === undefined || isInt(d["column"]))
  );
}

function isValid(m: Record<string, unknown>): boolean {
  switch (m["type"]) {
    case "ready":
      return isInt(m["documentId"]);
    case "sourceChanged":
      return typeof m["path"] === "string" && Array.isArray(m["edits"]) && m["edits"].every(isEdit);
    case "openFile":
      return typeof m["path"] === "string" && (m["line"] === undefined || isInt(m["line"])) && (m["column"] === undefined || isInt(m["column"]));
    case "openDesigner":
      return typeof m["path"] === "string" && m["path"] !== "";
    case "toolWindow":
      return (m["panel"] === "toolbox" || m["panel"] === "properties" || m["panel"] === "outline") && (m["toggle"] === undefined || m["toggle"] === true);
    case "tool":
      return typeof m["itemId"] === "string" || m["itemId"] === null;
    case "addTool":
      return typeof m["itemId"] === "string";
    case "toolDrop":
      return typeof m["itemId"] === "string" && typeof m["screenX"] === "number" && Number.isFinite(m["screenX"]) && typeof m["screenY"] === "number" && Number.isFinite(m["screenY"]);
    case "diagnostics":
      return (
        (m["documentId"] === undefined ? typeof m["path"] === "string" : isInt(m["documentId"]))
        && (m["path"] === undefined || typeof m["path"] === "string")
        && Array.isArray(m["diagnostics"])
        && m["diagnostics"].every(isDiagnostic)
      );
    case "selectionBounds":
      return isInt(m["documentId"]) && (typeof m["name"] === "string" || m["name"] === null) && isInt(m["x"]) && isInt(m["y"]) && isInt(m["width"]) && isInt(m["height"]);
    case "timings":
      return (
        isInt(m["documentId"]) && isInt(m["openMs"]) && isInt(m["firstFrameMs"])
        && (m["protocolVersion"] === undefined || isInt(m["protocolVersion"]))
        && (m["serverVersion"] === undefined || typeof m["serverVersion"] === "string")
      );
    case "viewReady":
    case "restart":
    case "saveRequested":
      return true;
    case "buildProgress":
      // One line of at most 120 characters (the status bar's), or none.
      return (m["text"] === null || (typeof m["text"] === "string" && m["text"].length <= 120 && !/[\r\n]/.test(m["text"]))) && typeof m["cancellable"] === "boolean";
    case "editorDialog":
      return isInt(m["editorId"]) && isInt(m["width"]) && isInt(m["height"]) && typeof m["component"] === "string" && typeof m["property"] === "string" && typeof m["resizable"] === "boolean";
    case "editorDialogClosed":
      return isInt(m["editorId"]);
    case "editorDialogRoom":
      return typeof m["needed"] === "boolean";
    case "notice":
      return (m["severity"] === "error" || m["severity"] === "info") && typeof m["message"] === "string" && m["message"] !== "" && m["message"].length <= 500;
    default:
      return false;
  }
}

/** A message of the client's page, when it is one this host handles and its members are what they must be; else null. */
export function toHost(data: unknown): ToHostMessage | null {
  return typeof data === "object" && data !== null && !Array.isArray(data) && isValid(data as Record<string, unknown>) ? (data as ToHostMessage) : null;
}

/** What this host sends the client's page. */
export const fromHost = {
  /** A form's file changed outside the designer: its text. */
  reload: (path: string, text: string) => ({ type: "reload" as const, path, text }),
  /** A designer command (a keybinding, the command palette). */
  command: (commandId: string) => ({ type: "command" as const, commandId }),
  /** The form's files were saved. */
  save: () => ({ type: "save" as const }),
  /** This designer is the active editor. */
  active: () => ({ type: "active" as const }),
  /** The user cancelled, in the status bar, the build the page said can be cancelled. */
  cancelBuild: () => ({ type: "cancelBuild" as const }),
  /** The toolbox tool window's choice (null: none). */
  tool: (itemId: string | null) => ({ type: "tool" as const, itemId }),
  /** A toolbox item double-clicked in the tool window. */
  addTool: (itemId: string) => ({ type: "addTool" as const, itemId }),
  /**
   * Where on the screen a drag from the toolbox tool window was let go: VS Code passes no webview's drag to another,
   * so each designer hears it, and the one under that point adds the item there.
   */
  toolDrop: (itemId: string, screenX: number, screenY: number) => ({ type: "toolDrop" as const, itemId, screenX, screenY }),
  /** A build of VS Code began or ended: the server holds its reload until the end. */
  buildState: (building: boolean) => ({ type: "buildState" as const, building }),
  /** An editor's dialog the page gave to show: show it in the page after all, or cancel it (its modal editor was closed). */
  editorDialog: (editorId: number, action: "show" | "cancel") => ({ type: "editorDialog" as const, editorId, action }),
  /** The document is read-only for VS Code, with the reason the page shows, or editable again. */
  readOnly: (readOnly: boolean, reason?: string) => ({ type: "readOnly" as const, readOnly, ...(reason !== undefined ? { reason } : {}) }),
  /** The designer options (the settings gridSize, snapToGrid and modernCode): the ones given, at least one. */
  settings: (settings: { gridSize?: number; snapToGrid?: boolean; modernCode?: boolean }) => ({
    type: "settings" as const,
    ...(settings.gridSize !== undefined ? { gridSize: settings.gridSize } : {}),
    ...(settings.snapToGrid !== undefined ? { snapToGrid: settings.snapToGrid } : {}),
    ...(settings.modernCode !== undefined ? { modernCode: settings.modernCode } : {}),
  }),
};
