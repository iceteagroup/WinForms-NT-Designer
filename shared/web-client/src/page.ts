// Reads the page's startup parameters. The token is in the URL fragment (never sent in HTTP requests or logged by
// servers); the host name is a query parameter set by the IDE adapter.

import type { HostName, ThemeKind } from "../../protocol-ts/src/protocol.generated";

const hosts: readonly HostName[] = ["standalone", "vs", "vscode", "rider"];

export interface PageParameters {
  token: string;
  host: HostName;
  /** A document to open at start (query parameter <c>open</c>), e.g. sample:basic. */
  open: string | null;
  /** A panel shown alone, as a view attached to a document another page opened (<c>view</c> and <c>attach</c>). */
  view: { panel: ViewPanel; documentId: number } | null;
  /** Whether the host shows the editors' dialogs in a modal editor of its own (<c>dialogs=host</c>). */
  hostDialogs: boolean;
  /** Whether the designer page hides its own toolbox, properties and outline (<c>panels=hidden</c>): the host shows them as tool windows. */
  panelsHidden: boolean;
  /** The IDE's theme (light or dark), which Auto follows in a host's webview (VS Code); null elsewhere. */
  hostTheme: Extract<ThemeKind, "light" | "dark"> | null;
  /** The IDE's user-interface language (<c>lang</c>); null: the browser's. */
  language: string | null;
  /**
   * Whether the host shows the page's status itself (<c>status=host</c>): the selection in its status bar,
   * a build's progress, the page's notices, and Restart for a lost connection. A host that does not say so (an
   * older one, which ignores those messages of the bridge) leaves them to the page, which then shows them itself.
   */
  hostStatus: boolean;
  /** Whether the pointer does the page's drags (<c>drags=pointer</c>): the host's web view keeps the browser's own (pointerdrag.ts). */
  pointerDrags: boolean;
}

/**
 * What a page can show alone, attached to a document: a panel (an IDE's tool window), or an editor's dialog (an IDE's
 * modal editor; the document is then the editor's surface).
 */
export type ViewPanel = "properties" | "outline" | "toolbox" | "editor";

export function readPageParameters(href: string): PageParameters {
  const url = new URL(href);
  const fragment = new URLSearchParams(url.hash.startsWith("#") ? url.hash.slice(1) : url.hash);
  const host = url.searchParams.get("host");
  return {
    token: fragment.get("token") ?? "",
    host: hosts.find((h) => h === host) ?? "standalone",
    open: url.searchParams.get("open"),
    view: panelOf(url.searchParams.get("view"), url.searchParams.get("attach")),
    hostDialogs: url.searchParams.get("dialogs") === "host",
    panelsHidden: url.searchParams.get("panels") === "hidden",
    hostTheme: url.searchParams.get("theme") === "light" ? "light" : url.searchParams.get("theme") === "dark" ? "dark" : null,
    language: url.searchParams.get("lang"),
    hostStatus: (hosts.find((h) => h === host) ?? "standalone") !== "standalone" && url.searchParams.get("status") === "host",
    pointerDrags: url.searchParams.get("drags") === "pointer",
  };
}

function panelOf(view: string | null, attach: string | null): PageParameters["view"] {
  return (view === "properties" || view === "outline" || view === "toolbox" || view === "editor") && /^\d+$/.test(attach ?? "") ? { panel: view, documentId: Number(attach) } : null;
}

export function preferredTheme(matches: (query: string) => boolean): ThemeKind {
  if (matches("(forced-colors: active)")) {
    return "highContrast";
  }

  return matches("(prefers-color-scheme: dark)") ? "dark" : "light";
}
