// The simulated IDE: the VS Code extension's own wrapper page (designerPage of
// hosts/vscode/src/pages.ts: the designer in an iframe with host=vscode, and the relay between it and the extension)
// is served on an origin of the tests' own, with a stand-in for acquireVsCodeApi that keeps what the page posts. The
// test plays the extension against a real server started the way an extension starts it (--host vscode, the token in
// the environment). The host owns the text: it applies the designer's changes to its own copy, the server never
// writes the files, and what the host sends (reload, save, command, theme, a toolbox item) reaches the designer
// through the wrapper's relay. The messages are those of shared/web-client/test/hostbridge.fixtures.json.
import { readFileSync } from "node:fs";
import { createServer, type Server } from "node:http";
import type { AddressInfo } from "node:net";
import { join } from "node:path";
import { expect, test, type FrameLocator, type Page } from "@playwright/test";
import { designerPage, panelPage } from "../../../hosts/vscode/src/pages";
import { copySample, type SampleProject } from "./project";
import { startServer, type RunningServer } from "./server";

interface Edit {
  start: number;
  end: number;
  newText: string;
}

interface ToHost {
  type: string;
  documentId?: number;
  path?: string;
  edits?: Edit[];
  isDirty?: boolean;
  line?: number;
  panel?: string;
  diagnostics?: { severity: string; code: string; message: string }[];
  name?: string | null;
  x?: number;
  y?: number;
  width?: number;
  height?: number;
  openMs?: number;
  firstFrameMs?: number;
  text?: string | null;
  cancellable?: boolean;
}

/** What the tests' stand-in for VS Code puts on the wrapper page. */
interface HostWindow {
  received: ToHost[];
  post(message: unknown): void;
  acquireVsCodeApi(): { postMessage(message: unknown): void };
}

/** The wrapper page the host serves: the extension's, for the designer the test opens. */
let wrapper = "";

/** The wrapper page of a tool window (the extension's panelPage), served at /panel. */
let panelWrapper = "";

/**
 * VS Code's workbench, as far as the focus goes: the designer's webview and a tool window's side by side, each the
 * extension's own wrapper page in a frame, so a press in one takes the focus from the other as it does in the IDE.
 */
const workbench = `<!doctype html><html><head><meta charset="utf-8">
<style>html, body { margin: 0; height: 100%; overflow: hidden; } iframe { border: 0; height: 100%; float: left; } #editor { width: 72%; } #view { width: 28%; }</style>
</head><body><iframe id="editor" src="/"></iframe><iframe id="view"></iframe></body></html>`;

let project: SampleProject;
let server: RunningServer;
let host: Server;
let hostUrl: string;

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("Corpus");
  server = await startServer(["--project", project.projectPath], undefined, "vscode");
  // Another origin than the server's, as a webview's wrapper page is.
  host = createServer((request, response) => {
    response.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
    response.end(request.url === "/workbench" ? workbench : request.url?.startsWith("/panel") ? panelWrapper : wrapper);
  });
  await new Promise<void>((resolve) => host.listen(0, "127.0.0.1", resolve));
  hostUrl = `http://127.0.0.1:${(host.address() as AddressInfo).port}/`;
});

test.afterAll(async () => {
  await new Promise<void>((resolve) => (host ? host.close(() => resolve()) : resolve()));
  await server?.stop();
  project?.dispose();
});

const designerFile = () => join(project.directory, "LoginForm.Designer.cs");

/** What the designer sent its host so far (what the wrapper page posted to the extension). */
const received = (page: Page): Promise<ToHost[]> => page.evaluate(() => (window as unknown as HostWindow).received);

/** Sends the designer a message, as the extension does (webview.postMessage): the wrapper page relays it. */
const post = (page: Page, message: unknown): Promise<void> => page.evaluate((m) => (window as unknown as HostWindow).post(m), message);

/** Shows the extension's wrapper page with the designer of a file of the project in its frame. */
async function showHosted(page: Page, file: string, parameters = ""): Promise<FrameLocator> {
  // VS Code's side of the webview, before the page's own script runs: what the page posts is kept, and what the
  // extension posts arrives as a message that is neither the frame's nor the page's own.
  await page.addInitScript(() => {
    if (window === window.top) {
      const host = window as unknown as HostWindow;
      host.received = [];
      host.acquireVsCodeApi = () => ({ postMessage: (message) => host.received.push(message as ToHost) });
      host.post = (message) => window.dispatchEvent(new MessageEvent("message", { data: message }));
    }
  });
  const origin = `http://127.0.0.1:${server.port}/`;
  wrapper = designerPage(`${origin}?open=${encodeURIComponent(join(project.directory, file))}&host=vscode&theme=light${parameters}#token=${server.token}`, origin);
  await page.goto(hostUrl);
  return page.frameLocator("#designer");
}

/**
 * The designer of LoginForm in the wrapper page; it has said it is ready, and the host has sent it the text of the
 * designer file as it is on disk (as an IDE sends its own text), so a test starts from the file whatever a test
 * before it left in the server.
 */
async function openHosted(page: Page, parameters = ""): Promise<FrameLocator> {
  const designer = await showHosted(page, "LoginForm.cs", parameters);
  await expect(designer.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  await expect.poll(async () => (await received(page)).filter((m) => m.type === "ready").length).toBe(1);
  await post(page, { type: "reload", path: designerFile(), text: readFileSync(designerFile(), "utf8") });
  return designer;
}

/** Nothing of a kind arrives: read for a short while, as a late message would come within it. */
async function expectNone(page: Page, type: string): Promise<void> {
  for (let i = 0; i < 5; i++) {
    expect((await received(page)).filter((m) => m.type === type)).toEqual([]);
    await page.waitForTimeout(100);
  }
}

/** The host's copy of a file: the text on disk with every change the designer sent for it, in order. */
async function hostText(page: Page, file: string): Promise<string> {
  let text = readFileSync(file, "utf8");
  for (const message of await received(page)) {
    if (message.type === "sourceChanged" && message.path!.toLowerCase() === file.toLowerCase()) {
      for (const edit of message.edits!) {
        text = text.slice(0, edit.start) + edit.newText + text.slice(edit.end);
      }
    }
  }

  return text;
}

async function selectOk(designer: FrameLocator): Promise<void> {
  const grid = designer.locator("#properties");
  await expect(grid).toHaveAttribute("data-components", "LoginForm");
  await grid.locator("select.properties-component").selectOption("okButton");
  await expect(designer.locator("#overlay")).toHaveAttribute("data-selection", "okButton");
  await expect(grid).toHaveAttribute("data-components", "okButton");
}

test("the host is told the designer is ready, gets each change as edits of its text, and its commands and save reach the designer", async ({ page }) => {
  const designer = await openHosted(page);
  const overlay = designer.locator("#overlay");
  const ready = (await received(page)).find((m) => m.type === "ready")!;
  expect(typeof ready.documentId).toBe("number");
  // In an IDE the page says so (its status bar is the IDE's).
  await expect(designer.locator("body")).toHaveAttribute("data-host", "vscode");

  // A property edit: the host gets the change of the designer file, not the server the file.
  const onDisk = readFileSync(designerFile(), "utf8");
  expect(onDisk).toContain('this.okButton.Text = "Sign in";');
  await selectOk(designer);
  const text = designer.locator('#properties .property[data-name="Text"] input');
  await expect(text).toHaveValue("Sign in");
  await text.fill("Log in");
  await text.press("Enter");
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  await expect.poll(async () => await hostText(page, designerFile())).toContain('this.okButton.Text = "Log in";');
  const changed = (await received(page)).find((m) => m.type === "sourceChanged")!;
  expect(changed.documentId).toBe(ready.documentId);
  expect(changed.edits!.length).toBeGreaterThan(0);
  await expect.poll(async () => (await received(page)).filter((m) => m.type === "dirtyChanged").at(-1)).toEqual({ type: "dirtyChanged", documentId: ready.documentId, isDirty: true });
  expect(readFileSync(designerFile(), "utf8")).toBe(onDisk);

  // A message the client does not know is ignored.
  await post(page, { type: "eval", code: "document.title = 'x'" });

  // The host's Undo and Redo (its keybindings) run in the designer; each comes back as a change of the text.
  await post(page, { type: "command", commandId: "edit.undo" });
  await expect(text).toHaveValue("Sign in");
  await expect.poll(async () => await hostText(page, designerFile())).toBe(onDisk);
  await post(page, { type: "command", commandId: "edit.redo" });
  await expect(text).toHaveValue("Log in");
  await expect.poll(async () => await hostText(page, designerFile())).toContain('this.okButton.Text = "Log in";');

  // The host saved its documents: the designer is clean, and the server still wrote nothing.
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  await post(page, { type: "save" });
  await expect(overlay).toHaveAttribute("data-dirty", "false");
  await expect.poll(async () => (await received(page)).filter((m) => m.type === "dirtyChanged").at(-1)?.isDirty).toBe(false);
  expect(readFileSync(designerFile(), "utf8")).toBe(onDisk);
  await expect(designer.locator("title")).not.toHaveText("x");
});

test("a reload from the host changes the surface; the theme follows the host; a toolbox item of the host is added", async ({ page }) => {
  const designer = await openHosted(page);
  const overlay = designer.locator("#overlay");
  await selectOk(designer);
  const text = designer.locator('#properties .property[data-name="Text"] input');
  await expect(text).toHaveValue("Sign in");
  const border = async () => (JSON.parse((await overlay.getAttribute("data-glyphs")) ?? "[]") as { kind: string; componentId: string; rect: { width: number } }[]).find((g) => g.kind === "selectionBorder" && g.componentId === "okButton")?.rect.width;
  const width = (await border())!;

  // The file was edited in the IDE's text editor: the host sends its text.
  const edited = readFileSync(designerFile(), "utf8")
    .replace('this.okButton.Text = "Sign in";', 'this.okButton.Text = "Enter";')
    .replace(/(this\.okButton\.Size = new System\.Drawing\.Size\()\d+/, "$1140");
  expect(edited).toContain("this.okButton.Size = new System.Drawing.Size(140");
  await post(page, { type: "reload", path: designerFile(), text: edited });
  await expect(text).toHaveValue("Enter");
  await expect.poll(border).not.toBe(width);
  // The text is the host's own: nothing comes back for it.
  await expectNone(page, "sourceChanged");

  // The IDE's theme changed.
  await expect(designer.locator("html")).toHaveAttribute("data-theme", "light");
  await post(page, { type: "theme", theme: "dark" });
  await expect(designer.locator("html")).toHaveAttribute("data-theme", "dark");
  // With its theme the IDE sends its colors, by its own names, and its font: the panels take them.
  await expect(designer.locator("html")).toHaveAttribute("data-host-style", "vscode");
  await post(page, {
    type: "theme",
    theme: "dark",
    colors: { "sideBar.background": "#101112", "foreground": "#eeeeee", "list.activeSelectionBackground": "#123456", "list.inactiveSelectionBackground": "rgba(18, 52, 86, 0.5)", "notAColor": "url(x)" },
    font: { family: "Consolas", size: 14 },
  });
  for (const panel of ["#toolbox", "#properties"]) {
    await expect(designer.locator(panel)).toHaveCSS("background-color", "rgb(16, 17, 18)");
    await expect(designer.locator(panel)).toHaveCSS("color", "rgb(238, 238, 238)");
    await expect(designer.locator(panel)).toHaveCSS("font-size", "14px");
    await expect(designer.locator(panel)).toHaveCSS("font-family", "Consolas, system-ui, sans-serif");
  }

  // The chosen toolbox item is the list's selection, in the IDE's color.
  const armed = designer.locator('#toolbox button[data-item="System.Windows.Forms.Label"]');
  await armed.click();
  await expect(armed).toHaveCSS("background-color", "rgb(18, 52, 86)");
  await armed.click();
  // A theme without colors (an older host): the host's default look of that kind.
  await post(page, { type: "theme", theme: "dark" });
  await expect(designer.locator("#toolbox")).toHaveCSS("background-color", "rgb(24, 24, 24)");
  await post(page, { type: "theme", theme: "blue" });
  await post(page, { type: "theme", theme: "light" });
  await expect(designer.locator("html")).toHaveAttribute("data-theme", "light");
  await expect(designer.locator("#toolbox")).toHaveCSS("background-color", "rgb(248, 248, 248)");

  // The wrapper page itself tells the frame VS Code's theme, read from the webview's variables, when they change.
  await page.evaluate(() => {
    document.documentElement.style.setProperty("--vscode-sideBar-background", "#0a0b0c");
    document.documentElement.style.setProperty("--vscode-font-family", '"Segoe WPC", "Segoe UI", sans-serif');
    document.documentElement.style.setProperty("--vscode-font-size", "13px");
    document.body.className = "vscode-dark";
  });
  await expect(designer.locator("html")).toHaveAttribute("data-theme", "dark");
  await expect(designer.locator("#toolbox")).toHaveCSS("background-color", "rgb(10, 11, 12)");
  await expect(designer.locator("#toolbox")).toHaveCSS("font-size", "13px");
  await page.evaluate(() => {
    document.documentElement.style.setProperty("--vscode-sideBar-background", "#fafbfc");
    document.body.className = "vscode-light";
  });
  await expect(designer.locator("html")).toHaveAttribute("data-theme", "light");
  await expect(designer.locator("#toolbox")).toHaveCSS("background-color", "rgb(250, 251, 252)");

  // An item double-clicked in the IDE's toolbox tool window: the designer adds it, to the host's text.
  await post(page, { type: "addTool", itemId: "System.Windows.Forms.Button" });
  await expect.poll(async () => (await received(page)).filter((m) => m.type === "sourceChanged").length).toBeGreaterThan(0);
  // The host's text is the reloaded one with the designer's change (its edits are ranges of that text).
  let hosted = edited;
  for (const message of (await received(page)).filter((m) => m.type === "sourceChanged" && m.path!.toLowerCase() === designerFile().toLowerCase())) {
    for (const edit of message.edits!) {
      hosted = hosted.slice(0, edit.start) + edit.newText + hosted.slice(edit.end);
    }
  }

  expect(hosted).toContain("this.button1 = new System.Windows.Forms.Button();");
  expect(hosted).toContain('this.okButton.Text = "Enter";');
});

test("the designer asks its host for a file and, with the panels as tool windows, for a tool window", async ({ page }) => {
  const designer = await openHosted(page, "&panels=hidden");
  // The IDE shows the toolbox, the properties and the outline: the page's own are hidden.
  await expect(designer.locator("#properties")).toBeHidden();
  await designer.locator("#properties-toggle").click();
  await expect.poll(async () => (await received(page)).filter((m) => m.type === "toolWindow")).toEqual([{ type: "toolWindow", panel: "properties", toggle: true }]);
  await expect(designer.locator("#properties")).toBeHidden();

  // View Code: the IDE opens the designer file in its own editor.
  await designer.locator("#code-toggle").click();
  await expect.poll(async () => (await received(page)).filter((m) => m.type === "openFile").length).toBe(1);
  const open = (await received(page)).find((m) => m.type === "openFile")!;
  expect(open.path!.toLowerCase()).toBe(designerFile().toLowerCase());
  await expect(designer.locator("#code-view")).toBeHidden();
});

test("the host is told the problems, the selection and the timings; its build state, read-only state and settings are taken (step 5)", async ({ page }) => {
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));
  page.on("console", (message) => {
    if (message.type() === "error") {
      errors.push(message.text());
    }
  });
  const designer = await openHosted(page);
  const overlay = designer.locator("#overlay");
  const ready = (await received(page)).find((m) => m.type === "ready")!;

  // After ready: the problems of the load (a list, empty for this form), then the timings, once.
  await expect.poll(async () => (await received(page)).filter((m) => m.type === "timings").length).toBe(1);
  const messages = await received(page);
  const types = messages.map((m) => m.type);
  expect(types.indexOf("diagnostics")).toBe(types.indexOf("ready") + 1);
  expect(messages.find((m) => m.type === "diagnostics")).toEqual({ type: "diagnostics", documentId: ready.documentId, diagnostics: [] });
  const timings = messages.find((m) => m.type === "timings")!;
  expect(timings.documentId).toBe(ready.documentId);
  expect(Number.isInteger(timings.openMs) && timings.openMs! > 0).toBe(true);
  expect(Number.isInteger(timings.firstFrameMs) && timings.firstFrameMs! >= timings.openMs!).toBe(true);

  // The selection the document opened with (the form) is told right after the problems, with its bounds (step 21):
  // it was set before the page had a host.
  expect(types.indexOf("selectionBounds")).toBe(types.indexOf("ready") + 2);
  const first = messages.find((m) => m.type === "selectionBounds")!;
  expect(first).toMatchObject({ documentId: ready.documentId, name: "LoginForm", x: 0, y: 0 });
  expect(first.width! >= 332 && first.height! >= 139).toBe(true);

  // A selection change is told: the primary's name, its Location in its parent and its Size.
  await selectOk(designer);
  const last = async () => (await received(page)).filter((m) => m.type === "selectionBounds").at(-1)!;
  await expect.poll(last).toEqual({ type: "selectionBounds", documentId: ready.documentId, name: "okButton", x: 164, y: 104, width: 75, height: 23 });

  // A move is told too: the host's Move Right command moves the button by a pixel.
  await post(page, { type: "command", commandId: "edit.moveRight" });
  await expect.poll(last).toEqual({ type: "selectionBounds", documentId: ready.documentId, name: "okButton", x: 165, y: 104, width: 75, height: 23 });

  // A reload whose text does not parse: the host is told the problem, and that it is gone after the next one.
  const good = readFileSync(designerFile(), "utf8");
  await post(page, { type: "reload", path: designerFile(), text: good.replace("this.okButton.Text = \"Sign in\";", "this.okButton.Text = ;") });
  await expect.poll(async () => (await received(page)).filter((m) => m.type === "diagnostics").at(-1)?.diagnostics?.length ?? 0).toBeGreaterThan(0);
  const problem = (await received(page)).filter((m) => m.type === "diagnostics").at(-1)!.diagnostics![0]!;
  expect(typeof problem.code).toBe("string");
  expect(typeof problem.message).toBe("string");
  expect(["error", "warning", "info"]).toContain(problem.severity);
  await post(page, { type: "reload", path: designerFile(), text: good });
  await expect.poll(async () => (await received(page)).filter((m) => m.type === "diagnostics").at(-1)?.diagnostics?.length).toBe(0);

  // The host's build state, read-only state and options: taken without an error (what the page then shows of a
  // read-only document and of the options is readonly.spec.ts).
  await post(page, { type: "buildState", building: true });
  await post(page, { type: "buildState", building: false });
  await post(page, { type: "readOnly", readOnly: true, reason: "Read-only while debugging." });
  await post(page, { type: "readOnly", readOnly: false });
  await post(page, { type: "settings", gridSize: 8, snapToGrid: true });
  await post(page, { type: "settings", snapToGrid: false });
  // The designer goes on: a command after them runs.
  await post(page, { type: "command", commandId: "edit.selectAll" });
  await expect(overlay).toHaveAttribute("data-selection", /userLabel/);
  await expect(designer.locator("body")).not.toHaveAttribute("data-status", "error");
  expect(errors).toEqual([]);
});

test("the host's Enter (a command, as Visual Studio sends it) opens a strip's entry typed in place; on another control it is the default action", async ({ page }) => {
  // Visual Studio sends Enter to its editor as a command, not as a key.
  const designer = await showHosted(page, "EditorForm.cs");
  const overlay = designer.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  const grid = designer.locator("#properties");
  const entry = designer.locator("#surface input.text-entry");
  const handlers = async () => (await received(page)).filter((m) => m.type === "sourceChanged").flatMap((m) => m.edits ?? []).map((e) => e.newText).join("");

  // A tool strip, whose new items are typed in place (its "Type Here" opens by typing): the command opens that
  // entry instead of writing the strip's handler; the host's Escape (a command too) closes it, and nothing is written.
  await grid.locator("select.properties-component").selectOption("toolStrip1");
  await expect(overlay).toHaveAttribute("data-selection", "toolStrip1");
  await expect(overlay).toHaveAttribute("data-adorners", /"id":"toolStrip1:new"/);
  await post(page, { type: "command", commandId: "edit.defaultAction" });
  await expect(overlay).toHaveAttribute("data-text-entry", "toolStrip1:new");
  await expect(entry).toHaveValue("");
  await post(page, { type: "command", commandId: "edit.selectParent" });
  await expect(entry).toHaveCount(0);
  expect(await handlers()).not.toContain("toolStrip1_ItemClicked");

  // A text box has no caption typed in place: the command is its default action, its handler written.
  await grid.locator("select.properties-component").selectOption("editorTextBox");
  await expect(overlay).toHaveAttribute("data-selection", "editorTextBox");
  await post(page, { type: "command", commandId: "edit.defaultAction" });
  await expect.poll(handlers).toContain("editorTextBox_TextChanged");
  await expect(entry).toHaveCount(0);
});

test("a form that does not open: the host is told why with the form's path, and no ready", async ({ page }) => {
  const designer = await showHosted(page, "NoSuchForm.cs");
  await expect(designer.locator("body")).toHaveAttribute("data-load-error", "open", { timeout: 180_000 });
  await expect.poll(async () => (await received(page)).filter((m) => m.type === "diagnostics").length).toBe(1);
  const told = (await received(page)).find((m) => m.type === "diagnostics")!;
  expect(told.documentId).toBeUndefined();
  expect(told.path).toBe(join(project.directory, "NoSuchForm.cs"));
  expect(Array.isArray(told.diagnostics)).toBe(true);
  await expectNone(page, "ready");
});

// the page has no status line. In an IDE the selection's label is the IDE's status bar's (selectionBounds),
// a build's progress goes to the host (buildProgress), which can cancel it (cancelBuild), and nothing of it is drawn
// in the page.
test("a hosted page shows no status of its own: a build's progress goes to the host, which can cancel it", async ({ page }) => {
  // The host says that it shows the page's status itself (status=host), as the three IDEs' hosts do.
  const designer = await openHosted(page, "&status=host");
  await expect(designer.locator("#status, .statusbar, footer")).toHaveCount(0);
  // The toolbar's own selection label is for a browser: the host has the selection's name and bounds.
  await expect(designer.locator("#selection-status")).toBeHidden();
  // The designer has the IDE's theme, and no choice of its own.
  await expect(designer.locator('#toolbar [data-tool="theme"]')).toBeHidden();
  await expect.poll(async () => (await received(page)).some((m) => m.type === "selectionBounds")).toBe(true);
  // No build runs now, which the page said at its start whatever its last page had said (a page loaded again). The
  // first build of the project, which the open waited for when this designer was the first, was told too: without
  // Cancel (it was not the page's request), and that it ended.
  const lines = async () => (await received(page)).filter((m) => m.type === "buildProgress");
  const first = await lines();
  expect(first.length).toBeGreaterThan(0);
  expect(first.every((m) => m.cancellable === false)).toBe(true);
  expect(first.at(-1)!.text).toBeNull();
  // Before its document was open: the line is the page's, not the document's.
  const types = (await received(page)).map((m) => m.type);
  expect(types.indexOf("buildProgress")).toBeLessThan(types.indexOf("ready"));
  // With the timings, what the status line said of the connection.
  await expect.poll(async () => (await received(page)).find((m) => m.type === "timings")).toMatchObject({ protocolVersion: expect.any(Number), serverVersion: expect.stringMatching(/^\d+\.\d+\.\d+/) });

  // The toolbox's Refresh builds the project: the host is told the line, with Cancel, as it is the page's own build.
  await designer.locator('#toolbox button[data-action="refresh"]').click();
  await expect.poll(async () => (await lines()).some((m) => typeof m.text === "string" && m.cancellable === true), { timeout: 120_000 }).toBe(true);
  expect((await lines()).find((m) => m.text !== null)!.text).toMatch(/… \d+ s$/);
  // Nothing of it in the page.
  await expect(designer.locator("#build-progress")).toHaveCount(0);

  // The host's Cancel: the build ends (cancelled, or done if it was quicker), and the host is told there is none.
  await post(page, { type: "cancelBuild" });
  await expect.poll(async () => (await lines()).at(-1), { timeout: 120_000 }).toEqual({ type: "buildProgress", text: null, cancellable: false });
  // (What the page said last is not read here: the frame that follows a build says the form's size after it.)
  // What an IDE shows by itself is not said in the page, nor sent as a notice.
  await expect(designer.locator("#notice")).toBeHidden();
  await expectNone(page, "notice");
  await expect(designer.locator("#connection-lost")).toBeHidden();
});

// A host that does not say it shows the page's status (an older one, which ignores those messages): the page shows
// it itself, as alone in a browser, and sends the host nothing of it.
test("a host that does not show the page's status leaves it to the page: the selection's label, a build's progress", async ({ page }) => {
  const designer = await openHosted(page);
  await expect(designer.locator("#selection-status")).toBeVisible();
  await expect(designer.locator("#selection-status")).toHaveText(/LoginForm/);
  await expectNone(page, "buildProgress");
  await designer.locator('#toolbox button[data-action="refresh"]').click();
  await expect(designer.locator("body")).toHaveAttribute("data-status-text", /Toolbox refreshed|frame/, { timeout: 120_000 });
  await expectNone(page, "buildProgress");
  await expectNone(page, "notice");
  // The theme is the IDE's all the same.
  await expect(designer.locator('#toolbar [data-tool="theme"]')).toBeHidden();
});

// a hosted page that loses its connection does not reload itself (the server may be gone, the token another's):
// it asks its host, which starts the designer again its own way. By itself when the server answers (the test
// after this one); here it does not, and the page's button is what asks.
test("a hosted page that loses its connection while the server does not answer offers to restart the designer through its host", async ({ page }) => {
  let close: (() => void) | null = null;
  await page.routeWebSocket(/\/ws/, (socket) => {
    socket.connectToServer();
    close = () => void socket.close({ code: 1011, reason: "closed by the test" });
  });
  const designer = await openHosted(page, "&status=host");
  // A menu is open when the connection goes.
  await designer.locator("#zoom-select").click();
  await expect(designer.locator(".select-popup")).toBeVisible();

  await page.route(/^http:\/\/127\.0\.0\.1:\d+\/$/, (route) => (route.request().method() === "HEAD" ? route.abort() : route.continue()));
  close!();
  const lost = designer.locator("#connection-lost");
  // At once for a session that had only just begun; after the page has asked the server for a while otherwise.
  await expect(lost).toBeVisible({ timeout: 20_000 });
  await expect(lost).toHaveAttribute("role", "alertdialog");
  await expect(lost).toHaveAttribute("aria-modal", "true");
  await expect(lost.locator("h1")).toHaveText("The connection to the designer server was lost");
  // Alone over the page: the list is closed, and nothing else takes the pointer or the keyboard.
  await expect(designer.locator(".select-popup")).toHaveCount(0);
  expect(await designer.locator("#workspace").evaluate((e) => (e as HTMLElement).inert)).toBe(true);
  const restart = lost.locator('button[data-action="reload"]');
  await expect(restart).toHaveText("Restart the designer");
  await expect(restart).toBeFocused();
  await expectNone(page, "restart");
  await restart.click();
  await expect.poll(async () => (await received(page)).filter((m) => m.type === "restart").length).toBe(1);
  // The failed requests of the lost connection were not notices.
  await expectNone(page, "notice");
});

// what a computer that went to sleep leaves behind. The browser closed every socket (the designer's and each
// tool window's, code 1006) and the server lives on. The designer's page asks its host to start it again, by itself;
// the tool window says nothing and is given its designer's new document by the host, as after any restart.
test("in the workbench, a designer and its tool window whose connections are lost come back without a message: the designer asks its host, the tool window follows", async ({ page }) => {
  // Each wrapper page (a webview) has VS Code's side, which keeps what the page posts.
  await page.addInitScript((hostOrigin) => {
    if (window !== window.top && location.origin === hostOrigin) {
      const host = window as unknown as HostWindow;
      host.received = [];
      host.acquireVsCodeApi = () => ({ postMessage: (message) => host.received.push(message as ToHost) });
    }
  }, new URL(hostUrl).origin);
  // Both ends of each socket, as a browser that closes its sockets leaves the server's closed too.
  const sockets: (() => void)[] = [];
  await page.routeWebSocket(/\/ws/, (socket) => {
    const upstream = socket.connectToServer();
    sockets.push(() => {
      void upstream.close();
      void socket.close({ code: 1011, reason: "closed by the test" });
    });
  });
  await page.setViewportSize({ width: 1500, height: 800 });
  const origin = `http://127.0.0.1:${server.port}/`;
  wrapper = designerPage(`${origin}?open=${encodeURIComponent(join(project.directory, "LoginForm.cs"))}&host=vscode&status=host&theme=light#token=${server.token}`, origin);
  await page.goto(`${hostUrl}workbench`);
  const designer = page.frameLocator("#editor").frameLocator("#designer");
  await expect(designer.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  const firstDocument = await designer.locator("#frame").getAttribute("data-document-id");
  const showView = async (documentId: string | null) => {
    panelWrapper = panelPage(`${origin}?view=properties&attach=${documentId}&host=vscode&status=host&theme=light#token=${server.token}`, origin);
    await page.locator("#view").evaluate((frame: HTMLIFrameElement) => (frame.src = `/panel?${Date.now()}`));
  };
  await showView(firstDocument);
  const panel = page.frameLocator("#view").frameLocator("#panel");
  const grid = panel.locator("#properties");
  await expect(grid).toHaveAttribute("data-components", "LoginForm");
  /** What the designer's webview posted to the extension. */
  const fromDesigner = async (): Promise<ToHost[]> => {
    const frame = page.frames().find((f) => f.parentFrame() === page.mainFrame() && !f.url().includes("/panel"));
    return frame ? frame.evaluate(() => (window as unknown as HostWindow).received) : [];
  };
  expect((await fromDesigner()).filter((m) => m.type === "restart")).toEqual([]);

  // Both sessions have lived a while (one that had only just begun says so at once, with its button).
  await page.waitForTimeout(5500);
  expect(sockets.length).toBe(2);
  // The designer's first, and the tool window's once the server has closed the designer's document (in a sleep
  // the pages run again only long after the server has).
  const closed = () => server.log().split("\n").filter((line) => line.includes(`Document ${firstDocument} closed`)).length;
  expect(closed()).toBe(0);
  sockets[0]!();
  await expect.poll(closed, { timeout: 15_000 }).toBe(1);
  sockets[1]!();
  sockets.length = 0;

  // The designer asks its host, unasked; neither page says that the connection is lost.
  await expect.poll(async () => (await fromDesigner()).filter((m) => m.type === "restart").length, { timeout: 15_000 }).toBe(1);
  await expect(designer.locator("#connection-lost")).toBeHidden();
  await expect(panel.locator("#connection-lost")).toBeHidden();
  await expect(panel.locator("body")).toHaveAttribute("data-status", "closed");

  // The host starts the designer again: a new page on the server that lives, with a new document; then the tool
  // window is shown that document (toolWindowUrl), as the extension does when the designer is ready.
  await page.locator("#editor").evaluate((frame: HTMLIFrameElement) => (frame.src = `/?${Date.now()}`));
  await expect(designer.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  const secondDocument = await designer.locator("#frame").getAttribute("data-document-id");
  expect(secondDocument).not.toBe(firstDocument);
  // Until then the tool window waited, quietly: its document was gone, and it did not load onto nothing.
  await expect(panel.locator("#connection-lost")).toBeHidden();
  await showView(secondDocument);
  await expect(grid).toHaveAttribute("data-components", "LoginForm");
  await expect(panel.locator("body")).not.toHaveAttribute("data-status", "closed");

  // Both work on: a selection in the designer reaches the tool window, an edit in the tool window the designer.
  await selectOk(designer);
  await expect(grid).toHaveAttribute("data-components", "okButton");
  const text = grid.locator('.property[data-name="Text"] input');
  await text.fill("After the sleep");
  await text.press("Enter");
  await expect(designer.locator('#properties .property[data-name="Text"] input')).toHaveValue("After the sleep");
});

test("in the workbench, a drop-down open in the Properties tool window closes when the designer's webview is pressed, and for Escape in the tool window", async ({ page }) => {
  // Each wrapper page (a webview) has VS Code's side: here they are frames of the workbench, on the host's origin.
  await page.addInitScript((hostOrigin) => {
    if (window !== window.top && location.origin === hostOrigin) {
      (window as unknown as HostWindow).acquireVsCodeApi = () => ({ postMessage: () => undefined });
    }
  }, new URL(hostUrl).origin);
  await page.setViewportSize({ width: 1500, height: 800 });
  const origin = `http://127.0.0.1:${server.port}/`;
  wrapper = designerPage(`${origin}?open=${encodeURIComponent(join(project.directory, "LoginForm.cs"))}&host=vscode&status=host&theme=light#token=${server.token}`, origin);
  await page.goto(`${hostUrl}workbench`);
  const designer = page.frameLocator("#editor").frameLocator("#designer");
  await expect(designer.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  await selectOk(designer);

  // The Properties view, as the extension shows it for the active designer's document (toolWindowUrl).
  const documentId = await designer.locator("#frame").getAttribute("data-document-id");
  panelWrapper = panelPage(`${origin}?view=properties&attach=${documentId}&host=vscode&status=host&theme=light#token=${server.token}`, origin);
  await page.locator("#view").evaluate((frame: HTMLIFrameElement) => (frame.src = "/panel"));
  const panel = page.frameLocator("#view").frameLocator("#panel");
  const grid = panel.locator("#properties");
  await expect(grid).toHaveAttribute("data-components", "okButton");

  const popup = panel.locator("#editor-popup");
  const open = async () => {
    // A server-drawn drop-down (Anchor's is the page's own).
    await grid.locator('.property[data-name="Text"] button.property-editor').click();
    await expect(popup).toHaveAttribute("data-property", "Text");
    await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
    await expect(popup).toHaveAttribute("data-shape", "dropDown");
  };

  // A press in the designer's webview: the tool window loses the focus, and its drop-down closes.
  await open();
  await designer.locator("#toolbar").click({ position: { x: 4, y: 4 } });
  await expect(popup).toBeHidden();
  expect(await popup.getAttribute("data-document-id")).toBeNull();

  // Escape with the keyboard on a row of the tool window's grid.
  await open();
  await grid.locator('.property[data-name="Tag"] input').focus();
  await expect(popup).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(popup).toBeHidden();

  // The designer selects the form (no press, no change of the focus): the tool window's grid follows, without its drop-down.
  await open();
  await designer.locator("#properties select.properties-component").evaluate((select: HTMLSelectElement) => {
    select.value = "LoginForm";
    select.dispatchEvent(new Event("change", { bubbles: true }));
  });
  await expect(grid).toHaveAttribute("data-components", "LoginForm");
  await expect(popup).toBeHidden();
});
