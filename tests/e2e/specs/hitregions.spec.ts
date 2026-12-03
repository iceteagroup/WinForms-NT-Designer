// Hit regions of the built-in designers, on the corpus' SplitterForm: a split
// container filling the form, a tree in its first panel and a list in Details view in its second. A tree's expand
// buttons are click adorners that write nothing. The splitter and the right edge of each column of the list, in its
// header, are drag adorners: a drop writes SplitterDistance or the column's Width as one undo step. Where things are
// is read from what the server sent (the overlay's data-adorners and data-glyphs), not assumed.
import { readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Page } from "@playwright/test";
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
  look: string;
  rect: Rect;
}

let project: SampleProject;
let server: RunningServer;
/** The designer file as the tests start from it: every test but the last leaves it so, saved and without changes waiting. */
let pristine: string;
/** The last test creates an event handler (the default action), which is not undone. */
const changesTheProject = "a double click";

const designerFile = (): string => join(project.directory, "SplitterForm.Designer.cs");

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("Corpus");
  // The corpus' tree has no nodes: it gets Documents (Letters (Drafts), Reports) and Pictures. The tree and the list fill their
  // panels there; here they keep their size without being docked, so they can be moved.
  const size = "            this.folderTree.Size =";
  const source = readFileSync(designerFile(), "utf8");
  expect(source).toContain(size);
  pristine = source
    .replace(
      size,
      [
        "            this.folderTree.Nodes.AddRange(new System.Windows.Forms.TreeNode[] {",
        '                        new System.Windows.Forms.TreeNode("Documents", new System.Windows.Forms.TreeNode[] {',
        '                                    new System.Windows.Forms.TreeNode("Letters", new System.Windows.Forms.TreeNode[] {',
        '                                                new System.Windows.Forms.TreeNode("Drafts")}),',
        '                                    new System.Windows.Forms.TreeNode("Reports")}),',
        '                        new System.Windows.Forms.TreeNode("Pictures")});',
        size,
      ].join("\n"),
    )
    .replace(/^ *this\.(folderTree|fileList)\.Dock = System\.Windows\.Forms\.DockStyle\.Fill;\r?\n/gm, "");
  expect(pristine).not.toContain("folderTree.Dock");
  expect(pristine).not.toContain("fileList.Dock");
  writeFileSync(designerFile(), pristine);
  server = await startServer(["--project", project.projectPath]);
});

// No test hands its changes to the next one: the file is as it was, and the open document has nothing unsaved.
test.afterEach(async ({ page }, testInfo) => {
  if (!testInfo.title.startsWith(changesTheProject)) {
    expect(readFileSync(designerFile(), "utf8")).toBe(pristine);
    await expect(page.locator("#overlay")).not.toHaveAttribute("data-dirty", "true");
  }
});

test.afterAll(async () => {
  await server?.stop();
  project?.dispose();
});

async function adorners(page: Page): Promise<AdornerJson[]> {
  return JSON.parse((await page.locator("#overlay").getAttribute("data-adorners")) ?? "[]") as AdornerJson[];
}

async function adorner(page: Page, id: string): Promise<AdornerJson> {
  const found = (await adorners(page)).find((a) => a.id === id);
  expect(found, `no adorner ${id}`).toBeDefined();
  return found!;
}

/** The ids of the tree's adorners: one per expand button in view. */
const treeButtons = async (page: Page): Promise<string[]> => (await adorners(page)).map((a) => a.id).filter((id) => id.startsWith("folderTree:")).sort();

async function border(page: Page, id: string): Promise<Rect> {
  await expect(page.locator("#overlay")).toHaveAttribute("data-glyphs", new RegExp(`"id":"${id}:border"`));
  const all = JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
  return all.find((g) => g.kind === "selectionBorder" && g.componentId === id)!.rect;
}

const center = (r: Rect): { x: number; y: number } => ({ x: r.x + r.width / 2, y: r.y + r.height / 2 });

/** Opens the form and waits for the adorners that are always offered. */
async function open(page: Page): Promise<void> {
  const url = new URL(server.url);
  url.search = "?open=SplitterForm.cs";
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  await expect(overlay).toHaveAttribute("data-selection", "SplitterForm");
  await expect(overlay).toHaveAttribute("data-adorners", /"id":"splitContainer1:splitter"/);
}

/**
 * Clicks a design point until it selects `id`: the page may still be laying out its panels after the form opened
 * (the surface moves), so the click is repeated where the surface is then.
 */
async function clickToSelect(page: Page, at: { x: number; y: number }, id: string): Promise<void> {
  await expect(async () => {
    const box = await designBox(page);
    await page.mouse.click(box.x + at.x, box.y + at.y);
    await expect(page.locator("#overlay")).toHaveAttribute("data-selection", id, { timeout: 1500 });
  }).toPass({ timeout: 20_000 });
}

/** Saves and returns the designer file's text (the save's answer stamps data-saved). */
async function savedText(page: Page): Promise<string> {
  const overlay = page.locator("#overlay");
  const before = (await overlay.getAttribute("data-saved")) ?? "";
  await page.keyboard.press("Control+s");
  await expect(overlay).toHaveAttribute("data-saved", /\d+/);
  await expect(overlay).not.toHaveAttribute("data-saved", before);
  return readFileSync(designerFile(), "utf8");
}

/** Presses at a design point, moves by a distance and releases. */
async function dragBy(page: Page, from: { x: number; y: number }, dx: number, dy: number): Promise<void> {
  const box = await designBox(page);
  await page.mouse.move(box.x + from.x, box.y + from.y);
  await page.mouse.down();
  await page.mouse.move(box.x + from.x + dx, box.y + from.y + dy, { steps: 5 });
  await page.mouse.up();
}

const requests = async (page: Page): Promise<number> => Number((await page.locator("#overlay").getAttribute("data-adorner-requests")) ?? "0");

test("a tree node's expand button opens and closes the node; a right click and a double click leave it; a drag from it moves the tree", async ({ page }) => {
  await open(page);
  const overlay = page.locator("#overlay");

  // One button in view: the first node's (it has nodes), left of its label. Nothing is drawn for it.
  expect(await treeButtons(page)).toEqual(["folderTree:node:0"]);
  const button = await adorner(page, "folderTree:node:0");
  expect(button).toMatchObject({ kind: "click", look: "none", componentId: "folderTree" });
  const label = { x: button.rect.x + button.rect.width + 20, y: center(button.rect).y };

  // A click on the label selects the tree and opens nothing.
  await clickToSelect(page, label, "folderTree");
  expect(await treeButtons(page)).toEqual(["folderTree:node:0"]);
  await clickToSelect(page, { x: label.x + 300, y: label.y + 200 }, "fileList");

  // The button: the node opens (the node under it, which has one of its own, shows its button now), and the tree is
  // selected as by any click on it. One request, no change of the document.
  let box = await designBox(page);
  const before = await requests(page);
  await page.mouse.click(box.x + center(button.rect).x, box.y + center(button.rect).y);
  await expect.poll(() => treeButtons(page)).toEqual(["folderTree:node:0", "folderTree:node:0.0"]);
  expect(await requests(page)).toBe(before + 1);
  await expect(overlay).toHaveAttribute("data-selection", "folderTree");
  const inner = await adorner(page, "folderTree:node:0.0");
  expect(inner.rect.x).toBe(button.rect.x + button.rect.width);
  expect(inner.rect.y).toBe(button.rect.y + button.rect.height);

  // A right click on the button opens the tree's menu and sends nothing to the button.
  await page.mouse.click(box.x + center(button.rect).x, box.y + center(button.rect).y, { button: "right" });
  const menu = page.locator(".context-menu").first();
  await expect(menu).toBeVisible();
  await expect(menu).toHaveAttribute("data-component", "folderTree");
  await page.keyboard.press("Escape");
  await expect(page.locator(".context-menu")).toHaveCount(0);
  expect(await requests(page)).toBe(before + 1);
  expect(await treeButtons(page)).toEqual(["folderTree:node:0", "folderTree:node:0.0"]);

  // A double click is two clicks of the button (closed, open again), not the tree's default action: no event
  // handler is created and the status names no code.
  box = await designBox(page);
  await page.mouse.dblclick(box.x + center(button.rect).x, box.y + center(button.rect).y);
  await expect.poll(() => requests(page)).toBe(before + 3);
  await expect.poll(() => treeButtons(page)).toEqual(["folderTree:node:0", "folderTree:node:0.0"]);
  await expect(page.locator("body")).not.toHaveAttribute("data-code", /.*/);
  await expect(overlay).not.toHaveAttribute("data-dirty", "true");

  // A press on the button that moves on is the tree's: the tree is dragged, and the button gets no click.
  const tree = await border(page, "folderTree");
  await dragBy(page, center(button.rect), 24, 16);
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  await expect.poll(async () => (await border(page, "folderTree")).x).toBeGreaterThan(tree.x);
  expect(await requests(page)).toBe(before + 3);
  // Which nodes are open is not part of the design: the change loaded the design again, with its nodes closed.
  await expect.poll(() => treeButtons(page)).toEqual(["folderTree:node:0"]);
  const moved = /this\.folderTree\.Location = new System\.Drawing\.Point\((\d+), (\d+)\);/.exec(await savedText(page));
  expect(moved).not.toBeNull();
  expect(Number(moved![1]) + Number(moved![2])).toBeGreaterThan(0);

  // The button moved with its tree.
  await expect.poll(async () => (await adorner(page, "folderTree:node:0")).rect.x).toBeGreaterThan(button.rect.x);

  await page.keyboard.press("Control+z");
  await expect.poll(async () => (await border(page, "folderTree")).x).toBe(tree.x);
  expect(await savedText(page)).toBe(pristine);
});

test("dragging the splitter writes SplitterDistance within the panels' minimum sizes; a press alone selects; one Ctrl+Z restores the file", async ({ page }) => {
  expect(pristine).toContain("this.splitContainer1.SplitterDistance = 200;");
  await open(page);
  const overlay = page.locator("#overlay");

  // Offered without a selection of its own: 4 wide, the container's whole height, nothing drawn for it.
  const splitter = await adorner(page, "splitContainer1:splitter");
  expect(splitter).toMatchObject({ kind: "drag", look: "none", componentId: "splitContainer1", rect: { width: 4, height: 360 } });

  // A press that does not move is an ordinary click: it selects the split container and sends no adorner request.
  await clickToSelect(page, center(splitter.rect), "splitContainer1");
  const box = await designBox(page);
  const from = { x: box.x + center(splitter.rect).x, y: box.y + center(splitter.rect).y };
  await page.mouse.move(from.x, from.y);
  await expect(overlay).toHaveCSS("cursor", "ew-resize");

  // Dragged far into the first panel: it keeps its minimum size (25 of its 200). Then dropped 60 to the right.
  await page.mouse.down();
  await page.mouse.move(from.x - 400, from.y + 20, { steps: 4 });
  await expect(overlay).toHaveAttribute("data-adorner-drag", "-175,0");
  await page.mouse.move(from.x + 60, from.y + 20, { steps: 4 });
  await expect(overlay).toHaveAttribute("data-adorner-drag", "60,0");
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-adorner-requests", "1");
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  await expect.poll(async () => (await adorner(page, "splitContainer1:splitter")).rect.x).toBe(splitter.rect.x + 60);
  expect(await savedText(page)).toContain("this.splitContainer1.SplitterDistance = 260;");

  // One undo: the splitter is back, and the file as it was, byte for byte.
  await page.keyboard.press("Control+z");
  await expect.poll(async () => (await adorner(page, "splitContainer1:splitter")).rect.x).toBe(splitter.rect.x);
  expect(await savedText(page)).toBe(pristine);
});

test("dragging a column's right edge in the header writes that column's Width; a drag from the list's body beside it moves the list", async ({ page }) => {
  expect(pristine).toContain("this.nameColumn.Width = 240;");
  await open(page);
  const overlay = page.locator("#overlay");
  const edge = await adorner(page, "fileList:column:nameColumn");
  const next = await adorner(page, "fileList:column:sizeColumn");
  expect(edge).toMatchObject({ kind: "drag", look: "none", componentId: "nameColumn", rect: { width: 4 } });
  expect(next.rect.x).toBe(edge.rect.x + 100);
  // The region is the header's part of the edge, not the list's whole height (360).
  expect(edge.rect.height).toBeGreaterThan(10);
  expect(edge.rect.height).toBeLessThan(60);
  const inHeader = center(edge.rect);
  const inBody = { x: inHeader.x, y: edge.rect.y + edge.rect.height + 40 };

  // A press that does not move selects the list, as before.
  await clickToSelect(page, inHeader, "fileList");
  const box = await designBox(page);
  const from = { x: box.x + inHeader.x, y: box.y + inHeader.y };
  await page.mouse.move(from.x, from.y);
  await expect(overlay).toHaveCSS("cursor", "ew-resize");
  await page.mouse.move(box.x + inBody.x, box.y + inBody.y);
  await expect(overlay).not.toHaveCSS("cursor", "ew-resize");
  await page.mouse.move(from.x, from.y);

  // Far to the left the column has no width left (240); dropped 40 to the left it is 200 wide.
  await page.mouse.down();
  await page.mouse.move(from.x - 300, from.y, { steps: 4 });
  await expect(overlay).toHaveAttribute("data-adorner-drag", "-240,0");
  await page.mouse.move(from.x - 40, from.y + 5, { steps: 4 });
  await expect(overlay).toHaveAttribute("data-adorner-drag", "-40,0");
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-adorner-requests", "1");
  await expect.poll(async () => (await adorner(page, "fileList:column:nameColumn")).rect.x).toBe(edge.rect.x - 40);
  // The next column keeps its width: its edge moved with the first one's.
  expect((await adorner(page, "fileList:column:sizeColumn")).rect.x).toBe(next.rect.x - 40);
  const saved = await savedText(page);
  expect(saved).toContain("this.nameColumn.Width = 200;");
  expect(saved).toContain("this.sizeColumn.Width = 100;");

  await page.keyboard.press("Control+z");
  await expect.poll(async () => (await adorner(page, "fileList:column:nameColumn")).rect.x).toBe(edge.rect.x);
  expect(await savedText(page)).toBe(pristine);

  // Below the header, on the same column line, a drag is the list's: it moves, no column changes, no adorner request.
  const list = await border(page, "fileList");
  await dragBy(page, inBody, 24, 16);
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  await expect.poll(async () => (await border(page, "fileList")).y).toBeGreaterThan(list.y);
  await expect(overlay).toHaveAttribute("data-adorner-requests", "1");
  const moved = await savedText(page);
  expect(moved).toContain("this.nameColumn.Width = 240;");
  expect(moved).not.toContain("this.fileList.Location = new System.Drawing.Point(0, 0);");

  await page.keyboard.press("Control+z");
  await expect.poll(async () => (await border(page, "fileList")).y).toBe(list.y);
  expect(await savedText(page)).toBe(pristine);
});

test("a double click in the list's body, under a column's edge, is the list's default action", async ({ page }) => {
  await open(page);
  const edge = await adorner(page, "fileList:column:nameColumn");
  const inBody = { x: center(edge.rect).x, y: edge.rect.y + edge.rect.height + 40 };
  await clickToSelect(page, inBody, "fileList");
  const box = await designBox(page);
  await page.mouse.dblclick(box.x + inBody.x, box.y + inBody.y);
  // The default event's handler is created and the status names where it is in the code.
  await expect(page.locator("body")).toHaveAttribute("data-code", /^SplitterForm\.cs:\d+$/);
  expect(await requests(page)).toBe(0);
});
