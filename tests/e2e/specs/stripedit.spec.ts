// Menus and strips edited in place. EditorForm: menuStrip1 (fileMenu),
// toolStrip1 (newButton, boldButton), statusStrip1. A menu is typed from nothing in the "Type Here" entries, an item is
// dragged to another place on its strip, the drop-down button beside "Type Here" lists the kinds of item, an item's
// menu inserts before it, and Insert Standard Items fills a menu strip.
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Locator, type Page } from "@playwright/test";
import { designBox } from "./view";
import { copySample, type SampleProject } from "./project";
import { startServer, type RunningServer } from "./server";

interface Rect {
  x: number;
  y: number;
  width: number;
  height: number;
}

interface GlyphJson {
  kind: string;
  componentId: string;
  rect: Rect;
}

interface AdornerJson {
  id: string;
  componentId: string;
  kind: string;
  rect: Rect;
}

let project: SampleProject;
let server: RunningServer;
/** The designer file as the sample has it: every test leaves it so, saved. */
let pristine: string;

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("Corpus");
  pristine = readFileSync(designerFile(), "utf8");
  server = await startServer(["--project", project.projectPath]);
});

test.afterEach(async ({ page }) => {
  expect(readFileSync(designerFile(), "utf8")).toBe(pristine);
  await expect(page.locator("#surface input.text-entry")).toHaveCount(0);
});

test.afterAll(async () => {
  await server?.stop();
  project?.dispose();
});

function designerFile(): string {
  return join(project.directory, "EditorForm.Designer.cs");
}

const center = (r: Rect): { x: number; y: number } => ({ x: r.x + r.width / 2, y: r.y + r.height / 2 });

const entryInput = (page: Page): Locator => page.locator("#surface input.text-entry");

async function border(page: Page, id: string): Promise<Rect> {
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-glyphs", new RegExp(`"id":"${id}:border"`));
  return (JSON.parse((await overlay.getAttribute("data-glyphs")) ?? "[]") as GlyphJson[]).find((g) => g.kind === "selectionBorder" && g.componentId === id)!.rect;
}

/** An adorner by its id, once it is among those sent. */
async function adorner(page: Page, id: string): Promise<AdornerJson> {
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-adorners", new RegExp(`"id":"${id}"`));
  return (JSON.parse((await overlay.getAttribute("data-adorners")) ?? "[]") as AdornerJson[]).find((a) => a.id === id)!;
}

/** Clicks a design point. */
async function clickAt(page: Page, point: { x: number; y: number }, options: { button?: "left" | "right" } = {}): Promise<void> {
  const box = await designBox(page);
  await page.mouse.click(box.x + point.x, box.y + point.y, options);
}

/** Opens the form and returns the bounds of its three strips (Select All selects them with the text box). */
async function open(page: Page): Promise<{ menu: Rect; tools: Rect }> {
  const url = new URL(server.url);
  url.search = "?open=EditorForm.cs";
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  await page.keyboard.press("Control+a");
  await expect(overlay).toHaveAttribute("data-selection", /menuStrip1/);
  return { menu: await border(page, "menuStrip1"), tools: await border(page, "toolStrip1") };
}

/**
 * Selects the menu strip alone and returns the bounds of its File item: a click on File (after Select All, a click
 * on a strip that is selected with others would keep them all), then a click on the strip beside its items. The
 * page may still be laying out its panels: the first click is repeated where the surface is then, until it selects.
 */
async function selectMenuStrip(page: Page, menu: Rect): Promise<Rect> {
  const overlay = page.locator("#overlay");
  await expect(async () => {
    if ((await overlay.getAttribute("data-selection")) !== "fileMenu") {
      await clickAt(page, { x: menu.x + 15, y: menu.y + menu.height / 2 });
    }

    await expect(overlay).toHaveAttribute("data-selection", "fileMenu", { timeout: 2_000 });
  }).toPass();
  const file = await border(page, "fileMenu");
  await clickAt(page, { x: menu.x + menu.width - 40, y: menu.y + menu.height / 2 });
  await expect(overlay).toHaveAttribute("data-selection", "menuStrip1");
  return file;
}

/** Saves, and waits until the file is written. */
async function save(page: Page): Promise<string> {
  const overlay = page.locator("#overlay");
  const before = await overlay.getAttribute("data-saved");
  await page.keyboard.press("Control+s");
  await expect(overlay).not.toHaveAttribute("data-saved", before ?? "");
  await expect(overlay).toHaveAttribute("data-dirty", "false");
  return readFileSync(designerFile(), "utf8");
}

/** Undoes the given number of steps, saves, and expects the sample's file (the requests are answered in their order). */
async function undoAll(page: Page, steps: number): Promise<void> {
  for (let i = 0; i < steps; i++) {
    await page.keyboard.press("Control+z");
  }

  expect(await save(page)).toBe(pristine);
}

test("a menu is typed from nothing: Type Here, a top-level item, Enter, its first entries", async ({ page }) => {
  const { menu } = await open(page);
  const overlay = page.locator("#overlay");

  // A click on the strip beside its items selects it: its "Type Here" is offered after File.
  const file = await selectMenuStrip(page, menu);
  const typeHere = await adorner(page, "menuStrip1:new");
  expect(typeHere.rect.x).toBe(file.x + file.width + 2);
  expect(typeHere.rect.y).toBe(file.y);

  // A click on it opens the entry; "File" and Enter add the item and open the entry of its own menu, under it.
  await clickAt(page, center(typeHere.rect));
  await expect(overlay).toHaveAttribute("data-text-entry", "menuStrip1:new");
  await expect(entryInput(page)).toBeFocused();
  await page.keyboard.type("File");
  await page.keyboard.press("Enter");
  await expect(overlay).toHaveAttribute("data-text-entry", "menuStrip1:new:fileToolStripMenuItem");
  await expect(overlay).toHaveAttribute("data-selection", "fileToolStripMenuItem");
  const added = await border(page, "fileToolStripMenuItem");
  const sub = await adorner(page, "menuStrip1:new:fileToolStripMenuItem");
  expect(sub.rect.x).toBe(added.x);
  expect(sub.rect.y).toBe(menu.y + menu.height);

  // "New…" and Enter: the first item of that menu; the menu opens with its entry under it, open again.
  await expect(entryInput(page)).toBeFocused();
  await page.keyboard.type("New…");
  await page.keyboard.press("Enter");
  await expect(overlay).toHaveAttribute("data-selection", "newToolStripMenuItem");
  await expect(overlay).toHaveAttribute("data-popups", /"surfaceId":\d+/);
  await expect(overlay).toHaveAttribute("data-text-entry", "menuStrip1:new:fileToolStripMenuItem");
  await expect(entryInput(page)).toBeFocused();
  await page.keyboard.type("-");
  await page.keyboard.press("Enter");
  await expect(overlay).toHaveAttribute("data-selection", "toolStripSeparator1");
  await expect(overlay).toHaveAttribute("data-text-entry", "menuStrip1:new:fileToolStripMenuItem");
  await page.keyboard.type("E&xit");
  await page.keyboard.press("Enter");
  await expect(overlay).toHaveAttribute("data-selection", "exitToolStripMenuItem");
  await expect(overlay).toHaveAttribute("data-text-entry", "menuStrip1:new:fileToolStripMenuItem");

  // Escape ends the typing; nothing more is added.
  await page.keyboard.press("Escape");
  await expect(entryInput(page)).toHaveCount(0);

  const text = await save(page);
  expect(text).toContain("this.fileMenu,\r\n                        this.fileToolStripMenuItem});".replace(/\r\n/g, text.includes("\r\n") ? "\r\n" : "\n"));
  expect(text).toContain('this.fileToolStripMenuItem.Text = "File";');
  expect(text).toContain('this.newToolStripMenuItem.Text = "New…";');
  expect(text).toContain('this.exitToolStripMenuItem.Text = "E&xit";');
  expect(text.replace(/\s+/g, " ")).toContain("this.fileToolStripMenuItem.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { this.newToolStripMenuItem, this.toolStripSeparator1, this.exitToolStripMenuItem});");

  // The caption of the selected item is typed over it: a character starts the entry, Enter writes it.
  await page.keyboard.type("Q");
  await expect(overlay).toHaveAttribute("data-text-entry", "menuStrip1:text:exitToolStripMenuItem");
  await page.keyboard.type("uit");
  await page.keyboard.press("Enter");
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  // After the last item, Enter goes on to the menu's "Type Here".
  await expect(overlay).toHaveAttribute("data-text-entry", "menuStrip1:new:fileToolStripMenuItem");
  await page.keyboard.press("Escape");
  expect(await save(page)).toContain('this.exitToolStripMenuItem.Text = "Quit";');

  // One undo per entry.
  await undoAll(page, 5);
});

/** A mark as the overlay's data-mark has it (design units). */
const mark = (r: Rect): string => `${r.x},${r.y},${r.width},${r.height}`;

// a strip item is dragged as a component over the slots its strip offers; the page draws the bar of the slot
// under the pointer, and the drop puts the item there. The bar
// lies at the edge the item will come to lie at, as in a flow layout panel.
test("an item dragged along its strip shows a bar where it will go, and is dropped there", async ({ page }, testInfo) => {
  const { tools } = await open(page);
  const overlay = page.locator("#overlay");

  await clickAt(page, { x: tools.x + 20, y: tools.y + tools.height / 2 });
  await expect(overlay).toHaveAttribute("data-selection", "newButton");
  const first = await border(page, "newButton");
  await clickAt(page, { x: first.x + first.width + 15, y: first.y + first.height / 2 });
  await expect(overlay).toHaveAttribute("data-selection", "boldButton");
  const second = (await adorner(page, "toolStrip1:text:boldButton")).rect;
  expect(second.x).toBeGreaterThan(first.x);
  // No drag adorner any more: the item itself is dragged.
  expect((await overlay.getAttribute("data-adorners")) ?? "").not.toContain(":move:");

  // Pressed on the selected item (where a click would open its caption) and moved: it is dragged. Over the first
  // button's near half the bar is at that button's near edge; over its far half, at its far edge.
  const box = await designBox(page);
  const from = center(second);
  await expect(overlay).not.toHaveAttribute("data-mark", /./);
  await page.mouse.move(box.x + from.x, box.y + from.y);
  await page.mouse.down();
  await page.mouse.move(box.x + from.x - 10, box.y + from.y, { steps: 3 });
  await page.mouse.move(box.x + first.x + 3, box.y + from.y, { steps: 5 });
  await expect(overlay).toHaveAttribute("data-mark", mark({ x: first.x - 1, y: first.y, width: 2, height: first.height }));
  await page.screenshot({ path: testInfo.outputPath("strip-insertion-mark.png") });
  await page.mouse.move(box.x + first.x + first.width - 3, box.y + from.y, { steps: 3 });
  await expect(overlay).toHaveAttribute("data-mark", mark({ x: first.x + first.width - 1, y: first.y, width: 2, height: first.height }));
  // Beside the strip: no place, no bar.
  await page.mouse.move(box.x + first.x + 3, box.y + from.y + 80, { steps: 3 });
  await expect(overlay).not.toHaveAttribute("data-mark", /./);
  await page.mouse.move(box.x + first.x + 3, box.y + from.y, { steps: 3 });
  await expect(overlay).toHaveAttribute("data-mark", mark({ x: first.x - 1, y: first.y, width: 2, height: first.height }));
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  await expect(overlay).not.toHaveAttribute("data-mark", /./);
  await expect(entryInput(page)).toHaveCount(0);
  await expect(overlay).toHaveAttribute("data-selection", "boldButton");
  await expect(async () => expect((await border(page, "boldButton")).x).toBe(first.x)).toPass();

  let text = await save(page);
  expect(text.replace(/\s+/g, " ")).toContain("this.toolStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { this.boldButton, this.newButton});");

  // A drag begun on an item that is not selected: the press selects it and the drag goes on. New, now the second,
  // is dragged before Bold's middle: the order the file had.
  const bold = await border(page, "boldButton");
  const press = { x: bold.x + bold.width + 15, y: bold.y + bold.height / 2 };
  await page.mouse.move(box.x + press.x, box.y + press.y);
  await page.mouse.down();
  await expect(overlay).toHaveAttribute("data-selection", "newButton");
  await page.mouse.move(box.x + press.x - 10, box.y + press.y, { steps: 3 });
  await page.mouse.move(box.x + bold.x + 3, box.y + press.y, { steps: 5 });
  await expect(overlay).toHaveAttribute("data-mark", mark({ x: bold.x - 1, y: bold.y, width: 2, height: bold.height }));
  await page.mouse.up();
  await expect(async () => expect((await border(page, "newButton")).x).toBe(first.x)).toPass();
  text = await save(page);
  expect(text.replace(/\s+/g, " ")).toContain("this.toolStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { this.newButton, this.boldButton});");
  await undoAll(page, 2);
});

// an item of an open menu is dragged within the menu (the bar lies across the menu) and out onto the strip.
test("an item dragged in an open menu shows the bar across the menu", async ({ page }, testInfo) => {
  const { menu } = await open(page);
  const overlay = page.locator("#overlay");
  await selectMenuStrip(page, menu);
  await clickAt(page, { x: menu.x + 15, y: menu.y + menu.height / 2 });
  await expect(overlay).toHaveAttribute("data-selection", "fileMenu");
  const openItem = (await adorner(page, "menuStrip1:new:fileMenu")).rect;
  // The File menu: Open, Save, a separator, Exit above its "Type Here". Exit is pressed and dragged up over Open.
  const box = await designBox(page);
  const exit = { x: openItem.x + 30, y: openItem.y - 12 };
  await page.mouse.move(box.x + exit.x, box.y + exit.y);
  await page.mouse.down();
  await expect(overlay).toHaveAttribute("data-selection", "exitMenuItem");
  const exitBorder = await border(page, "exitMenuItem");
  await page.mouse.move(box.x + exit.x, box.y + exit.y - 8, { steps: 3 });
  // The menu hangs under the strip: a few units below it is the upper half of Open, its first item.
  await page.mouse.move(box.x + exit.x, box.y + menu.y + menu.height + 7, { steps: 6 });
  await expect(overlay).toHaveAttribute("data-mark", /^\d+,\d+,\d+,2$/);
  const shown = (await overlay.getAttribute("data-mark"))!.split(",").map(Number);
  expect(shown[2]).toBe(exitBorder.width);
  await page.screenshot({ path: testInfo.outputPath("menu-insertion-mark.png") });
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  const text = await save(page);
  expect(text.replace(/\s+/g, " ")).toMatch(/this\.fileMenu\.DropDownItems\.AddRange\(new System\.Windows\.Forms\.ToolStripItem\[\] \{ this\.exitMenuItem, this\.openMenuItem,/);
  await undoAll(page, 1);
});

test("the button beside Type Here lists the kinds of item, and the one chosen is added", async ({ page }) => {
  const { menu } = await open(page);
  const overlay = page.locator("#overlay");

  // The drop-down button beside the strip's "Type Here": a click opens its list, and only that.
  await selectMenuStrip(page, menu);
  const kind = await adorner(page, "menuStrip1:kind");
  await clickAt(page, center(kind.rect));
  const list = page.locator('.context-menu[data-adorner="menu"]');
  await expect(list).toBeVisible();
  expect(await list.locator(":scope > .menu-item .menu-label").allTextContents()).toEqual(["MenuItem", "ComboBox", "TextBox"]);
  await list.getByRole("menuitem", { name: "TextBox" }).click();
  await expect(overlay).toHaveAttribute("data-selection", "toolStripTextBox1");
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  const text = await save(page);
  expect(text.replace(/\s+/g, " ")).toContain("this.menuStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { this.fileMenu, this.toolStripTextBox1});");
  await undoAll(page, 1);
});

test("an item's menu inserts before it, and Insert Standard Items fills the menu strip", async ({ page }) => {
  const { menu } = await open(page);
  const overlay = page.locator("#overlay");

  // A right click on an item that is not selected selects it and shows its own menu first: Insert, with the kinds.
  await clickAt(page, { x: menu.x + 15, y: menu.y + menu.height / 2 }, { button: "right" });
  await expect(overlay).toHaveAttribute("data-selection", "fileMenu");
  const surfaceMenu = page.locator(".context-menu").first();
  await expect(surfaceMenu).toBeVisible();
  expect((await surfaceMenu.locator(":scope > .menu-item .menu-label").allTextContents()).slice(0, 4)).toEqual(["Insert", "Enabled", "Checked", "Edit DropDownItems..."]);
  await surfaceMenu.getByRole("menuitem", { name: "Insert" }).hover();
  await page.locator(".context-menu").last().getByRole("menuitem", { name: "MenuItem" }).click();
  await expect(overlay).toHaveAttribute("data-selection", "toolStripMenuItem1");

  let text = await save(page);
  expect(text.replace(/\s+/g, " ")).toContain("this.menuStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { this.toolStripMenuItem1, this.fileMenu});");
  await undoAll(page, 1);

  // Insert Standard Items, from the strip's menu: the four menus, in one step.
  await clickAt(page, { x: menu.x + menu.width - 40, y: menu.y + menu.height / 2 }, { button: "right" });
  await expect(overlay).toHaveAttribute("data-selection", "menuStrip1");
  await page.locator(".context-menu").first().getByRole("menuitem", { name: "Insert Standard Items" }).click();
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  text = await save(page);
  expect(text.replace(/\s+/g, " ")).toContain("this.menuStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { this.fileMenu, this.fileToolStripMenuItem, this.editToolStripMenuItem, this.toolsToolStripMenuItem, this.helpToolStripMenuItem});");
  expect(text).toContain('this.printPreviewToolStripMenuItem.Text = "Print Pre&view";');
  expect(text).toContain("this.cutToolStripMenuItem.ShortcutKeys = ((System.Windows.Forms.Keys)((System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.X)));");
  // The standard items get their images, in the form's .resx (869799e, I-24).
  expect(text).toContain('this.newToolStripMenuItem.Image = ((System.Drawing.Image)(resources.GetObject("newToolStripMenuItem.Image")));');

  // A click on the new Edit menu opens it over the form.
  await clickAt(page, { x: menu.x + 15, y: menu.y + menu.height / 2 });
  await expect(overlay).toHaveAttribute("data-selection", "fileMenu");
  const file = await border(page, "fileMenu");
  await clickAt(page, { x: file.x + file.width + 55, y: file.y + file.height / 2 });
  await expect(overlay).toHaveAttribute("data-selection", "editToolStripMenuItem");
  await expect(overlay).toHaveAttribute("data-popups", /"surfaceId":\d+/);
  await undoAll(page, 1);
});

/**
 * Holds back what the server sends from each adorner/text request on, for a while: the page is then between an entry
 * that a key ended and its answer, as on a slow connection. Everything is passed on in order.
 */
async function delayTextAnswers(page: Page, ms: number): Promise<void> {
  await page.routeWebSocket(/.*/, (ws) => {
    const toServer = ws.connectToServer();
    let held: (string | Buffer)[] | null = null;
    ws.onMessage((message) => {
      if (typeof message === "string" && message.includes('"adorner/text"') && held === null) {
        held = [];
        setTimeout(() => {
          const release = held ?? [];
          held = null;
          release.forEach((m) => ws.send(m));
        }, ms);
      }

      toServer.send(message);
    });
    toServer.onMessage((message) => {
      if (held !== null) {
        held.push(message);
      } else {
        ws.send(message);
      }
    });
  });
}

// Enter on a caption opens the next item's caption, so captions typed one after the other, without
// waiting for the answers, each go into their own item.
test("captions typed blind, one after the other, with slow answers: no character is lost", async ({ page }) => {
  await delayTextAnswers(page, 600);
  const { menu } = await open(page);
  const overlay = page.locator("#overlay");
  const file = await selectMenuStrip(page, menu);

  // File, then its first item: Open is selected, in the open menu.
  await clickAt(page, center(file));
  await expect(overlay).toHaveAttribute("data-selection", "fileMenu");
  await expect(overlay).toHaveAttribute("data-popups", /"surfaceId":\d+/);
  await page.keyboard.press("ArrowDown");
  await expect(overlay).toHaveAttribute("data-selection", "openMenuItem");
  await adorner(page, "menuStrip1:text:openMenuItem");

  // "Load", Enter, "Store", Enter typed at once: the first answer is still on its way while the second caption is
  // typed. "Store" goes into Save's caption (the entry Enter opened next), not into Open's again.
  await page.keyboard.type("Load");
  await page.keyboard.press("Enter");
  await page.keyboard.type("Store");
  await page.keyboard.press("Enter");
  // The item after Save is a separator: it is selected, and no entry is open.
  await expect(overlay).toHaveAttribute("data-selection", "separator1", { timeout: 15_000 });
  await expect(entryInput(page)).toHaveCount(0);
  await expect(overlay).toHaveAttribute("data-adorner-requests", "2");

  const text = await save(page);
  expect(text).toContain('this.openMenuItem.Text = "Load";');
  expect(text).toContain('this.saveMenuItem.Text = "Store";');
  await undoAll(page, 2);
});

// a double click on a strip item creates its Click handler (the usual most common gesture), whether the
// item was selected or not; Enter and F2 on a selected item open its caption.
test("a double click on a menu item or a button is its default action; Enter and F2 open the caption", async ({ page }) => {
  const { tools } = await open(page);
  const overlay = page.locator("#overlay");
  const status = page.locator("body");

  // The first button is not selected: double click.
  let box = await designBox(page);
  await page.mouse.dblclick(box.x + tools.x + 20, box.y + tools.y + tools.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "newButton");
  await expect(status).toHaveAttribute("data-code", /^EditorForm\.cs:\d+$/);
  await expect(entryInput(page)).toHaveCount(0);
  let text = await save(page);
  expect(text).toContain("this.newButton.Click += new System.EventHandler(this.newButton_Click);");
  await undoAll(page, 1);

  // Selected already: the first click opens its caption's entry, the second lands on that entry. Still the default
  // action; the entry closes and nothing is typed into the caption.
  const first = await border(page, "newButton");
  await clickAt(page, { x: first.x + first.width + 15, y: first.y + first.height / 2 });
  await expect(overlay).toHaveAttribute("data-selection", "boldButton");
  const bold = await border(page, "boldButton");
  await adorner(page, "toolStrip1:text:boldButton");
  box = await designBox(page);
  await page.mouse.dblclick(box.x + center(bold).x, box.y + center(bold).y);
  await expect(status).toHaveAttribute("data-code", /^EditorForm\.cs:\d+$/);
  await expect(entryInput(page)).toHaveCount(0);
  text = await save(page);
  expect(text).toContain("this.boldButton.Click += new System.EventHandler(this.boldButton_Click);");
  expect(text).toContain('this.boldButton.Text = "Bold";');
  await undoAll(page, 1);

  // Enter and F2 on the selected button: its caption's entry, with the text selected.
  await clickAt(page, center(first));
  await expect(overlay).toHaveAttribute("data-selection", "newButton");
  await adorner(page, "toolStrip1:text:newButton");
  for (const key of ["Enter", "F2"]) {
    await page.keyboard.press(key);
    await expect(overlay).toHaveAttribute("data-text-entry", "toolStrip1:text:newButton");
    await expect(entryInput(page)).toHaveValue("New");
    await page.keyboard.press("Escape");
    await expect(entryInput(page)).toHaveCount(0);
  }
});
