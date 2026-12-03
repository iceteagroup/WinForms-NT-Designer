// A document its host holds read-only, and the host's designer options. The test is the
// IDE, as in hostbridge.spec.ts: the VS Code extension's wrapper page with the designer in its frame, against a real
// server started for that host. The host says "readOnly" (a debug session began) and the page shows the reason in a
// banner, has no handles and edits nothing until the host releases it; the host says "settings" and the page's
// Snap to Grid and its moves follow.
import { readFileSync } from "node:fs";
import { createServer, type Server } from "node:http";
import type { AddressInfo } from "node:net";
import { join } from "node:path";
import { expect, test, type FrameLocator, type Page } from "@playwright/test";
import { designerPage } from "../../../hosts/vscode/src/pages";
import { copySample, type SampleProject } from "./project";
import { startServer, type RunningServer } from "./server";

interface ToHost {
  type: string;
  path?: string;
  edits?: { start: number; end: number; newText: string }[];
}

interface HostWindow {
  received: ToHost[];
  post(message: unknown): void;
  acquireVsCodeApi(): { postMessage(message: unknown): void };
}

interface ShownGlyph {
  kind: string;
  componentId: string;
}

let wrapper = "";
let project: SampleProject;
let server: RunningServer;
let host: Server;
let hostUrl: string;

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("Corpus");
  server = await startServer(["--project", project.projectPath], undefined, "vscode");
  host = createServer((_, response) => {
    response.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
    response.end(wrapper);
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
const received = (page: Page): Promise<ToHost[]> => page.evaluate(() => (window as unknown as HostWindow).received);
const post = (page: Page, message: unknown): Promise<void> => page.evaluate((m) => (window as unknown as HostWindow).post(m), message);

/** The designer of LoginForm in the host's wrapper page, ready, with the host's text (the file on disk). */
async function openHosted(page: Page): Promise<FrameLocator> {
  await page.addInitScript(() => {
    if (window === window.top) {
      const hostWindow = window as unknown as HostWindow;
      hostWindow.received = [];
      hostWindow.acquireVsCodeApi = () => ({ postMessage: (message) => hostWindow.received.push(message as ToHost) });
      hostWindow.post = (message) => window.dispatchEvent(new MessageEvent("message", { data: message }));
    }
  });
  const origin = `http://127.0.0.1:${server.port}/`;
  wrapper = designerPage(`${origin}?open=${encodeURIComponent(join(project.directory, "LoginForm.cs"))}&host=vscode&theme=light#token=${server.token}`, origin);
  await page.goto(hostUrl);
  const designer = page.frameLocator("#designer");
  await expect(designer.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  await expect.poll(async () => (await received(page)).filter((m) => m.type === "ready").length).toBe(1);
  await post(page, { type: "reload", path: designerFile(), text: readFileSync(designerFile(), "utf8") });
  return designer;
}

/** The host's copy of the designer file: the text on disk with every change the designer sent for it. */
async function hostText(page: Page): Promise<string> {
  let text = readFileSync(designerFile(), "utf8");
  for (const message of await received(page)) {
    if (message.type === "sourceChanged" && message.path!.toLowerCase() === designerFile().toLowerCase()) {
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

/** The kinds of the glyphs the overlay shows for okButton. */
const kinds = async (designer: FrameLocator): Promise<string[]> =>
  (JSON.parse((await designer.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as ShownGlyph[]).filter((g) => g.componentId === "okButton").map((g) => g.kind);

/**
 * Gives the designer's frame the keyboard, out of the property grid (where selectOk left it): the keys that follow
 * are the surface's. A click beside the rulers, not on the surface: a selection request of it would race the next one.
 */
async function leaveGrid(designer: FrameLocator): Promise<void> {
  await designer.locator("#ruler-corner").click();
  await designer.locator("body").evaluate(() => (document.activeElement as HTMLElement | null)?.blur());
}

/** What the page said was wrong: an error in its console or an exception nobody caught. */
function pageErrors(page: Page): string[] {
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));
  page.on("console", (message) => {
    if (message.type() === "error") {
      errors.push(message.text());
    }
  });
  return errors;
}

test("a document the host holds read-only shows why, has no handles and edits nothing; released, it edits again", async ({ page }) => {
  const errors = pageErrors(page);
  const designer = await openHosted(page);
  const banner = designer.locator("#readonly-banner");
  const text = designer.locator('#properties .property[data-name="Text"] input');
  const toolboxItem = designer.locator('#toolbox button[data-item="System.Windows.Forms.Button"]');
  await selectOk(designer);
  await expect(banner).toBeHidden();
  await expect.poll(() => kinds(designer)).toContain("grabHandle");
  await expect(text).toBeEnabled();
  await expect(toolboxItem).toBeEnabled();

  // A debug session began: the host holds its designers read-only.
  await post(page, { type: "readOnly", readOnly: true, reason: "Read-only while debugging" });
  await expect(banner).toBeVisible();
  await expect(banner).toContainText("Read-only while debugging");
  await expect(designer.locator("body")).toHaveAttribute("data-read-only", "");
  await expect.poll(() => kinds(designer)).toEqual(["selectionBorder"]);
  await expect(text).toBeDisabled();
  await expect(text).toHaveValue("Sign in");
  await expect(designer.locator("#undo-button")).toBeDisabled();
  await expect(toolboxItem).toBeDisabled();
  await expect(banner.locator(".readonly-reason")).toHaveAttribute("title", "Read-only while debugging");

  // Nothing edits: the Delete key, the arrows, the host's own Delete command and a toolbox item it adds.
  const before = (await received(page)).filter((m) => m.type === "sourceChanged").length;
  await leaveGrid(designer);
  await page.keyboard.press("Delete");
  await page.keyboard.press("ArrowRight");
  await page.keyboard.press("Control+z");
  // A click on a ruler adds no snap line.
  await designer.locator("#ruler-top").click({ position: { x: 120, y: 8 } });
  await post(page, { type: "command", commandId: "edit.delete" });
  await post(page, { type: "addTool", itemId: "System.Windows.Forms.Button" });
  // The selection still works, and what is selected has no handles either.
  await designer.locator("#properties select.properties-component").selectOption("cancelButton");
  await expect(designer.locator("#overlay")).toHaveAttribute("data-selection", "cancelButton");
  await designer.locator("#properties select.properties-component").selectOption("okButton");
  await expect(designer.locator("#overlay")).toHaveAttribute("data-selection", "okButton");
  await expect.poll(() => kinds(designer)).toEqual(["selectionBorder"]);
  await expect(text).toBeDisabled();
  expect((await received(page)).filter((m) => m.type === "sourceChanged").length).toBe(before);
  expect(await hostText(page)).toContain("this.okButton = new System.Windows.Forms.Button();");

  // The host's own text is still taken (it rolls a refused edit back with it).
  const edited = readFileSync(designerFile(), "utf8").replace('this.okButton.Text = "Sign in";', 'this.okButton.Text = "Enter";');
  await post(page, { type: "reload", path: designerFile(), text: edited });
  await expect(text).toHaveValue("Enter");
  await expect(text).toBeDisabled();
  await expect(banner).toBeVisible();

  // The session ended: the banner goes, the handles are back, and an edit reaches the host.
  await post(page, { type: "readOnly", readOnly: false });
  await expect(banner).toBeHidden();
  await expect(designer.locator("body")).not.toHaveAttribute("data-read-only", "");
  await expect.poll(() => kinds(designer)).toContain("grabHandle");
  await expect(text).toBeEnabled();
  await expect(toolboxItem).toBeEnabled();
  await text.fill("Log in");
  await text.press("Enter");
  await expect.poll(async () => (await received(page)).filter((m) => m.type === "sourceChanged").length).toBeGreaterThan(before);
  expect(errors).toEqual([]);
});

test("the host's designer options: Snap to Grid follows, and an arrow key moves by the grid size", async ({ page }) => {
  const errors = pageErrors(page);
  const designer = await openHosted(page);
  const snap = designer.locator("#snap-toggle");
  await selectOk(designer);
  expect(await hostText(page)).toContain("this.okButton.Location = new System.Drawing.Point(164, 104);");

  await post(page, { type: "settings", gridSize: 16, snapToGrid: true });
  await expect(snap).toHaveAttribute("aria-pressed", "true");
  await leaveGrid(designer);
  await page.keyboard.press("ArrowRight");
  await expect.poll(() => hostText(page)).toContain("this.okButton.Location = new System.Drawing.Point(180, 104);");

  // The option alone: the size stays.
  await post(page, { type: "settings", snapToGrid: false });
  await expect(snap).toHaveAttribute("aria-pressed", "false");
  expect(errors).toEqual([]);
});
