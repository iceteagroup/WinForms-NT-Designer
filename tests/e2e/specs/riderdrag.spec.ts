// Rider's toolbox tool window and its designer tab are two browsers, and JCEF passes no drag from one to the other
//. The toolbox's page (host=rider) drags its items with the pointer only and tells the plugin each step
// (toolDrag); the plugin finds the pointer on the screen and carries the step to the designer's page under it
// (toolDrag with a point of that page). Here the test plays the plugin between the two pages, with a stand-in for the
// JBCefJSQuery each page sends through. The messages are those of shared/web-client/test/hostbridge.fixtures.json.
import { expect, test, type Page } from "@playwright/test";
import { designBox } from "./view";
import { copySample, type SampleProject } from "./project";
import { startServer, type RunningServer } from "./server";

interface GlyphJson {
  kind: string;
  componentId: string;
  rect: { x: number; y: number; width: number; height: number };
}

interface Sent {
  type: string;
  itemId?: string | null;
  phase?: string;
}

let project: SampleProject;
let server: RunningServer;

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("Corpus");
  server = await startServer(["--project", project.projectPath]);
});

test.afterAll(async () => {
  await server?.stop();
  project?.dispose();
});

/** The plugin's side of a page: what the page sends is kept (window.sent), as JBCefJSQuery would get it. */
async function asRiderPage(page: Page): Promise<void> {
  await page.addInitScript(() => {
    const w = window as unknown as { sent: unknown[]; winformsNTHost: { send(json: string): void } };
    w.sent = [];
    w.winformsNTHost = { send: (json) => w.sent.push(JSON.parse(json)) };
  });
}

async function sent(page: Page): Promise<Sent[]> {
  return page.evaluate(() => (window as unknown as { sent: Sent[] }).sent);
}

/** What the plugin posts to a page (window.winformsNTReceive). */
async function post(page: Page, message: unknown): Promise<void> {
  await page.evaluate((m) => (window as unknown as { winformsNTReceive(message: unknown): void }).winformsNTReceive(m), message);
}

async function borderOf(page: Page, id: string): Promise<GlyphJson["rect"]> {
  await expect(page.locator("#overlay")).toHaveAttribute("data-glyphs", new RegExp(`"id":"${id}:border"`));
  const glyphs = JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
  return glyphs.find((g) => g.kind === "selectionBorder" && g.componentId === id)!.rect;
}

test("Rider: a toolbox item dragged from the tool window is carried by the plugin to the designer and placed where it is released", async ({ page, context }) => {
  await asRiderPage(page);
  const url = new URL(server.url);
  url.search = `?open=AboutForm.cs&host=rider`;
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  const root = await borderOf(page, "AboutForm");
  const documentId = await page.locator("#frame").getAttribute("data-document-id");

  // The toolbox tool window: Rider's (host=rider), a page of its own.
  const toolbox = await context.newPage();
  await asRiderPage(toolbox);
  url.search = `?view=toolbox&attach=${documentId}&host=rider`;
  await toolbox.goto(url.toString());
  const button = toolbox.locator('#toolbox button[data-item="System.Windows.Forms.RadioButton"]');
  await expect(button).toBeVisible();
  // No HTML drag (it would not reach the designer): the pointer's.
  await expect(button).toHaveJSProperty("draggable", false);

  // A press, a move past the threshold and out of the window, a release: each step goes to the plugin.
  const from = (await button.boundingBox())!;
  await toolbox.mouse.move(from.x + from.width / 2, from.y + from.height / 2);
  await toolbox.mouse.down();
  await toolbox.mouse.move(from.x + from.width / 2 + 40, from.y + from.height / 2 + 10, { steps: 4 });
  await toolbox.mouse.move(2000, 400, { steps: 2 });
  await toolbox.mouse.up();
  const steps = (await sent(toolbox)).filter((m) => m.type === "toolDrag");
  expect(steps.length).toBeGreaterThan(2);
  expect(steps.every((m) => m.itemId === "System.Windows.Forms.RadioButton")).toBe(true);
  expect(steps.slice(0, -1).every((m) => m.phase === "move")).toBe(true);
  expect(steps.at(-1)!.phase).toBe("drop");
  // The item is armed in the designer too, and the click after the release does not toggle it back.
  const tools = (await sent(toolbox)).filter((m) => m.type === "tool");
  expect(tools).toEqual([{ type: "tool", itemId: "System.Windows.Forms.RadioButton" }]);
  await expect(button).toHaveAttribute("aria-pressed", "true");

  // The plugin carries the drag into the designer's page: over the form, the mark of where it would go...
  const box = await designBox(page);
  const at = { x: Math.round(box.x + root.x + 40), y: Math.round(box.y + root.y + root.height - 40) };
  await post(page, { type: "toolDrag", itemId: "System.Windows.Forms.RadioButton", phase: "move", x: at.x, y: at.y });
  // ...and the release there adds the item at that point.
  await post(page, { type: "toolDrag", itemId: "System.Windows.Forms.RadioButton", phase: "drop", x: at.x, y: at.y });
  await expect(overlay).toHaveAttribute("data-added", "radioButton1");
  const placed = await borderOf(page, "radioButton1");
  expect(Math.abs(placed.x - (root.x + 40))).toBeLessThan(4);
  expect(Math.abs(placed.y - (root.y + root.height - 40))).toBeLessThan(4);
  // The placing disarms the tool.
  await expect(overlay).toHaveAttribute("data-tool", "");

  // A drag that leaves the page or ends out of it adds nothing.
  await post(page, { type: "toolDrag", itemId: "System.Windows.Forms.Label", phase: "move", x: at.x + 60, y: at.y - 20 });
  await post(page, { type: "toolDrag", itemId: "System.Windows.Forms.Label", phase: "leave" });
  await page.waitForTimeout(500);
  await expect(overlay).toHaveAttribute("data-added", "radioButton1");
});
