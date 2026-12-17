// The pages of the designer's webview (the extension's own wrapper, not shared/): the web client in an iframe with the
// relay between it and the extension, and the page that says the designer is not running, with Restart. This
// module must not import "vscode": the unit suite reads the pages on plain Node.

/** The button of a stopped or failed designer, as in Visual Studio. */
export const restartLabel = "Restart the designer";

/** What a designer shows when its project's server exited without being stopped. */
export function stoppedText(exitCode: number | null): string {
  return `The designer server stopped unexpectedly${exitCode !== null ? ` (exit code ${exitCode})` : ""}. The form's unsaved changes are kept; the WinForms NT Designer output channel may say why.`;
}

/** What a designer shows when it could not start. */
export function startFailedText(error: unknown): string {
  return `The designer could not start: ${error instanceof Error ? error.message : String(error)}`;
}

/**
 * VS Code's colors the client's panels read, by their ids: the bridge's fixtures (themeKeys.vscode) hold the
 * same list. A webview has each as a CSS variable (--vscode-list-hoverBackground for list.hoverBackground); the
 * client's page is in an iframe of another origin, where they do not reach, so the wrapper reads them and sends them.
 */
export const themeColorIds: readonly string[] = [
  "contrastActiveBorder",
  "contrastBorder",
  "descriptionForeground",
  "disabledForeground",
  "dropdown.background",
  "dropdown.border",
  "dropdown.foreground",
  "editor.background",
  "editorHoverWidget.background",
  "editorHoverWidget.border",
  "editorHoverWidget.foreground",
  "editorWidget.background",
  "editorWidget.border",
  "editorWidget.foreground",
  "focusBorder",
  "foreground",
  "icon.foreground",
  "input.background",
  "input.border",
  "input.foreground",
  "input.placeholderForeground",
  "inputOption.activeBackground",
  "inputOption.activeBorder",
  "list.activeSelectionBackground",
  "list.activeSelectionForeground",
  "list.dropBackground",
  "list.focusOutline",
  "list.hoverBackground",
  "list.hoverForeground",
  "list.inactiveSelectionBackground",
  "list.inactiveSelectionForeground",
  "menu.background",
  "menu.border",
  "menu.foreground",
  "menu.selectionBackground",
  "menu.selectionForeground",
  "panel.border",
  "scrollbarSlider.activeBackground",
  "scrollbarSlider.background",
  "scrollbarSlider.hoverBackground",
  "sideBar.background",
  "sideBar.border",
  "sideBar.foreground",
  "sideBarSectionHeader.background",
  "sideBarSectionHeader.border",
  "sideBarSectionHeader.foreground",
  "textLink.foreground",
  "toolbar.hoverBackground",
  "tree.tableColumnsBorder",
];

/** The theme message of the bridge, as this host's wrapper pages send it. */
export interface ThemeMessage {
  type: "theme";
  theme: "light" | "dark";
  colors: Record<string, string>;
  font?: { family: string; size: number };
}

/**
 * The theme of a webview as the bridge's message: light or dark from the body's classes (vscode-light, also the light
 * high contrast), each color of <c>ids</c> the theme defines (<c>read</c> gives a CSS variable's value, empty for
 * none), and the workbench's font. It runs in the wrapper pages (its source is written into them), so it uses nothing
 * but its arguments.
 */
export function themeMessage(ids: readonly string[], read: (variable: string) => string, bodyClasses: string): ThemeMessage {
  const colors: Record<string, string> = {};
  for (const id of ids) {
    const value = read("--vscode-" + id.replace(/\./g, "-")).trim();
    if (value !== "") {
      colors[id] = value;
    }
  }

  const classes = bodyClasses.split(/\s+/);
  const message: ThemeMessage = { type: "theme", theme: classes.includes("vscode-light") || classes.includes("vscode-high-contrast-light") ? "light" : "dark", colors };
  const family = read("--vscode-font-family").trim();
  const size = Math.round(parseFloat(read("--vscode-font-size")));
  if (family !== "" && size > 0) {
    message.font = { family, size };
  }

  return message;
}

/**
 * The wrapper's script that sends the frame VS Code's theme: when the client's page says it listens (ready,
 * viewReady) and each time the theme changes (VS Code rewrites the document's style and the body's classes).
 */
function themeScript(): string {
  return `
  const themeMessage = ${themeMessage.toString()};
  const themeColorIds = ${JSON.stringify(themeColorIds)};
  const postTheme = () => {
    // VS Code gives a webview's body its theme's class; without one this is no webview, and there is no theme to tell.
    if (!/(^| )vscode-(light|dark|high-contrast)/.test(document.body.className)) {
      return;
    }

    const style = getComputedStyle(document.documentElement);
    frame.contentWindow.postMessage(themeMessage(themeColorIds, (name) => style.getPropertyValue(name), document.body.className), frameOrigin);
  };
  window.addEventListener("message", (event) => {
    if (event.source === frame.contentWindow && event.data && (event.data.type === "ready" || event.data.type === "viewReady")) {
      postTheme();
    }
  });
  new MutationObserver(postTheme).observe(document.documentElement, { attributes: true, attributeFilter: ["style", "class"] });
  new MutationObserver(postTheme).observe(document.body, { attributes: true, attributeFilter: ["class"] });`;
}

/**
 * The wrapper's script that gives VS Code the keys the client's page leaves to it (F1, Ctrl+Shift+P...): VS Code
 * listens for keys on this page, not in the frame of another origin inside it. pressKey takes the page's wrapperKey
 * message (shared/web-client/src/hostkeys.ts) and presses the key on this page; false for any other message.
 */
function keyScript(): string {
  return `
  function pressKey(data) {
    if (!data || data.type !== "wrapperKey" || typeof data.key !== "string" || typeof data.code !== "string") {
      return false;
    }

    const event = new KeyboardEvent("keydown", {
      key: data.key, code: data.code, ctrlKey: !!data.ctrlKey, shiftKey: !!data.shiftKey, altKey: !!data.altKey,
      metaKey: !!data.metaKey, repeat: !!data.repeat, bubbles: true, cancelable: true,
    });
    // VS Code reads the key code, which a new KeyboardEvent cannot be given.
    Object.defineProperty(event, "keyCode", { get: () => (typeof data.keyCode === "number" ? data.keyCode : 0) });
    Object.defineProperty(event, "which", { get: () => (typeof data.keyCode === "number" ? data.keyCode : 0) });
    window.dispatchEvent(event);
    return true;
  }`;
}

/** The client in an iframe, and the relay between it and the extension. */
export function designerPage(url: string, origin: string): string {
  return `<!doctype html>
<html>
<head>
<meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; frame-src ${escape(origin)}; script-src 'unsafe-inline'; style-src 'unsafe-inline'">
<style>html, body, iframe { margin: 0; padding: 0; border: 0; width: 100%; height: 100%; overflow: hidden; }</style>
</head>
<body>
<iframe id="designer" src="${escape(url)}" allow="clipboard-read; clipboard-write"></iframe>
<script>
  const vscode = acquireVsCodeApi();
  const frame = document.getElementById("designer");
  // What the extension and this page send goes to the designer server's page only, whatever the frame shows by then.
  const frameOrigin = new URL(frame.src).origin;
  window.addEventListener("message", (event) => {
    if (event.source === frame.contentWindow && pressKey(event.data)) {
      return;
    }

    if (event.source === frame.contentWindow) {
      vscode.postMessage(event.data);
    } else if (event.source !== window) {
      frame.contentWindow.postMessage(event.data, frameOrigin);
    }
  });${keyScript()}${themeScript()}
</script>
</body>
</html>`;
}

/** A tool window's page: the client's panel in an iframe, and the relay of its messages to the extension. */
export function panelPage(url: string, origin: string): string {
  return `<!doctype html>
<html>
<head>
<meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; frame-src ${escape(origin)}; script-src 'unsafe-inline'; style-src 'unsafe-inline'">
<style>html, body, iframe { margin: 0; padding: 0; border: 0; width: 100%; height: 100%; overflow: hidden; }</style>
</head>
<body>
<iframe id="panel" src="${escape(url)}"></iframe>
<script>
  const vscode = acquireVsCodeApi();
  const frame = document.getElementById("panel");
  const frameOrigin = new URL(frame.src).origin;
  window.addEventListener("message", (event) => {
    if (event.source === frame.contentWindow && !pressKey(event.data)) {
      vscode.postMessage(event.data);
    }
  });${keyScript()}${themeScript()}
</script>
</body>
</html>`;
}

/**
 * A status in place of the designer (starting, a failed start, a stopped server), in the theme's colors; with
 * <c>restart</c> the Restart button under it, which posts { type: "restart" } to the extension. The page has no
 * iframe: nothing of the old server stays.
 */
export function statusPage(text: string, restart: boolean): string {
  const button = restart
    ? `
<button id="restart">${escape(restartLabel)}</button>
<script>
  const vscode = acquireVsCodeApi();
  const button = document.getElementById("restart");
  button.addEventListener("click", () => {
    button.disabled = true;
    vscode.postMessage({ type: "restart" });
  });
</script>`
    : "";
  return `<!doctype html>
<html>
<head>
<meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'">
<style>
  body { font-family: var(--vscode-font-family); font-size: var(--vscode-font-size); color: var(--vscode-foreground); padding: 16px; }
  p { margin: 0 0 16px 0; white-space: pre-wrap; }
  button { font: inherit; color: var(--vscode-button-foreground); background: var(--vscode-button-background); border: 1px solid var(--vscode-button-border, transparent); padding: 4px 12px; cursor: pointer; }
  button:hover { background: var(--vscode-button-hoverBackground); }
  button:disabled { opacity: 0.5; cursor: default; }
</style>
</head>
<body>
<p id="status">${escape(text)}</p>${button}
</body>
</html>`;
}

export function escape(text: string): string {
  return text.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
}
