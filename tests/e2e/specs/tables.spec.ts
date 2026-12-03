// A table layout panel's rows and columns on the surface, with the corpus'
// LayoutGridForm: tableLayoutPanel1 fills the form (400 x 250), columns 90 and the rest, rows 30, the rest and 35.
// The lines between the tracks are dragged; a column or a row is inserted or deleted from the menu of its zone along
// the table's top or left edge.
import { readFileSync } from "node:fs";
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
  drag?: { axis: string; min?: number; max?: number };
}

let project: SampleProject;
let server: RunningServer;
/** The designer file as the sample has it: every test leaves it so, saved and without changes waiting. */
let pristine: string;

const designerFile = (): string => join(project.directory, "LayoutGridForm.Designer.cs");

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("Corpus");
  pristine = readFileSync(designerFile(), "utf8");
  server = await startServer(["--project", project.projectPath]);
});

// No test hands its changes to the next one: the file is as it was, and the open document has nothing unsaved.
test.afterEach(async ({ page }) => {
  expect(readFileSync(designerFile(), "utf8")).toBe(pristine);
  await expect(page.locator("#overlay")).not.toHaveAttribute("data-dirty", "true");
});

test.afterAll(async () => {
  await server?.stop();
  project?.dispose();
});

async function glyphs(page: Page): Promise<GlyphJson[]> {
  return JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
}

async function adorners(page: Page): Promise<AdornerJson[]> {
  return JSON.parse((await page.locator("#overlay").getAttribute("data-adorners")) ?? "[]") as AdornerJson[];
}

async function adorner(page: Page, id: string): Promise<AdornerJson> {
  const found = (await adorners(page)).find((a) => a.id === id);
  expect(found, `no adorner ${id}`).toBeDefined();
  return found!;
}

/** The form's client size in the sample's designer file: the table fills it. */
const clientSize = { width: 400, height: 250 };

/**
 * Opens the form and selects the table, by a click on its empty cell (column 0, row 2); returns the table's bounds on
 * the surface. The client area is found from the form's border: its window is wider than its client area by the same
 * frame left, right and below.
 */
async function openWithTableSelected(page: Page): Promise<Rect> {
  const url = new URL(server.url);
  url.search = "?open=LayoutGridForm.cs";
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  await expect(overlay).toHaveAttribute("data-selection", "LayoutGridForm");
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"LayoutGridForm:border"/);
  const root = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "LayoutGridForm")!.rect;
  const frame = (root.width - clientSize.width) / 2;
  const client = { x: root.x + frame, y: root.y + root.height - frame - clientSize.height };
  // The page may still be laying out its panels after the form opened (the surface moves): the click is repeated
  // where the surface is then, until it selects the table.
  await expect(async () => {
    const box = await designBox(page);
    await page.mouse.click(box.x + client.x + 40, box.y + client.y + clientSize.height - 15);
    await expect(overlay).toHaveAttribute("data-selection", "tableLayoutPanel1", { timeout: 1500 });
  }).toPass({ timeout: 20_000 });
  // The adorners come with the glyphs, after the selection: wait for the table's lines.
  await expect(overlay).toHaveAttribute("data-adorners", /"id":"tableLayoutPanel1:column-line:0"/);
  return (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "tableLayoutPanel1")!.rect;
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

const columnStyle = (type: string, size: number): string => `this.tableLayoutPanel1.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.${type}, ${size}F));`;

test("dragging the line between two columns resizes them; the drag is limited; one Ctrl+Z restores the file", async ({ page }) => {
  expect(pristine).toContain(columnStyle("Absolute", 90));
  const table = await openWithTableSelected(page);
  const overlay = page.locator("#overlay");
  const box = await designBox(page);

  // The line between the columns: where the first one (90) ends, as high as the table, limited so both keep 8.
  const line = await adorner(page, "tableLayoutPanel1:column-line:0");
  expect(line).toMatchObject({ kind: "drag", look: "line", componentId: "tableLayoutPanel1", rect: { x: table.x + 90, y: table.y, width: 1, height: 250 }, drag: { axis: "horizontal", min: -82, max: 302 } });
  // Pressed in the empty cell of the last row, so nothing else is under the pointer.
  const from = { x: box.x + line.rect.x, y: box.y + table.y + 235 };
  await page.mouse.move(from.x, from.y);
  await expect(overlay).toHaveCSS("cursor", "ew-resize");

  // Dragged far to the left: stopped at the limit while dragging; then dropped 40 to the right.
  await page.mouse.down();
  await page.mouse.move(from.x - 200, from.y + 5, { steps: 4 });
  await expect(overlay).toHaveAttribute("data-adorner-drag", "-82,0");
  await page.mouse.move(from.x + 40, from.y, { steps: 4 });
  await expect(overlay).toHaveAttribute("data-adorner-drag", "40,0");
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-adorner-requests", "1");
  await expect(overlay).toHaveAttribute("data-dirty", "true");

  // The adorners are sent again: the line is where it was dropped, and the table stays selected.
  await expect.poll(async () => (await adorner(page, "tableLayoutPanel1:column-line:0")).rect.x).toBe(table.x + 130);
  await expect(overlay).toHaveAttribute("data-selection", "tableLayoutPanel1");
  const saved = await savedText(page);
  expect(saved).toContain(columnStyle("Absolute", 130));
  expect(saved).toContain(columnStyle("Percent", 100));

  // One undo: the line is back, and the file as it was, byte for byte.
  await page.keyboard.press("Control+z");
  await expect.poll(async () => (await adorner(page, "tableLayoutPanel1:column-line:0")).rect.x).toBe(table.x + 90);
  expect(await savedText(page)).toBe(pristine);
});

test("a column's zone has its menu: Delete Column says how many controls go, deletes them with it, and one Ctrl+Z restores the file", async ({ page }) => {
  expect(pristine).toContain("this.nameLabel.Text");
  const table = await openWithTableSelected(page);
  const overlay = page.locator("#overlay");
  const box = await designBox(page);

  // The first column's zone: along the table's top edge, as wide as the column.
  const zone = await adorner(page, "tableLayoutPanel1:column:0");
  expect(zone).toMatchObject({ kind: "click", look: "box", componentId: "tableLayoutPanel1", rect: { x: table.x, y: table.y, width: 90, height: 3 } });
  const at = { x: box.x + zone.rect.x + 45, y: box.y + zone.rect.y + 1 };

  // A right click on it: one item named after the column, a separator, then the surface's menu for the table.
  await page.mouse.click(at.x, at.y, { button: "right" });
  const menu = page.locator(".context-menu").first();
  await expect(menu).toBeVisible();
  await expect(menu).toHaveAttribute("data-component", "tableLayoutPanel1");
  expect((await menu.locator(":scope > .menu-item .menu-label").allTextContents())[0]).toBe("Column 1");
  await expect(menu.locator(":scope > *").nth(1)).toHaveClass(/menu-separator/);

  // Its sub-menu: insert, delete (the two labels of the column go with it), the size type, checked, and the dialog
  // of the rows and columns (step 11; tablestyles.spec.ts).
  await menu.getByRole("menuitem", { name: "Column 1" }).hover();
  const sub = page.locator(".context-menu").nth(1);
  await expect(sub).toBeVisible();
  expect(await sub.locator(":scope > .menu-item .menu-label").allTextContents()).toEqual([
    "Insert Column Before",
    "Insert Column After",
    "Delete Column and 2 Controls",
    "Absolute",
    "Percent",
    "AutoSize",
    "Edit Rows and Columns...",
  ]);
  await expect(sub.getByRole("menuitemcheckbox", { name: "Absolute" })).toHaveAttribute("aria-checked", "true");
  await sub.getByRole("menuitem", { name: "Delete Column and 2 Controls" }).click();
  await expect(page.locator(".context-menu")).toHaveCount(0);
  await expect(overlay).toHaveAttribute("data-adorner-requests", "1");
  await expect(overlay).toHaveAttribute("data-dirty", "true");

  // One column is left: no line between columns, and the file has neither the labels nor the first column's style.
  await expect.poll(async () => (await adorners(page)).map((a) => a.id).filter((id) => id.includes(":column"))).toEqual(["tableLayoutPanel1:column:0"]);
  const saved = await savedText(page);
  expect(saved).not.toContain("nameLabel");
  expect(saved).not.toContain("notesLabel");
  expect(saved).not.toContain(columnStyle("Absolute", 90));
  expect(saved).toContain("this.tableLayoutPanel1.ColumnCount = 1;");
  expect(saved).toContain("this.tableLayoutPanel1.Controls.Add(this.nameTextBox, 0, 0);");

  // One undo: the column, its style and its controls are back, byte for byte.
  await page.keyboard.press("Control+z");
  await expect.poll(async () => (await adorners(page)).map((a) => a.id)).toContain("tableLayoutPanel1:column-line:0");
  expect(await savedText(page)).toBe(pristine);
});

test("a zone leaves the first row's controls to the pointer; the keyboard's menu starts on the table's own items and opens a track's sub-menu", async ({ page }) => {
  const table = await openWithTableSelected(page);
  const overlay = page.locator("#overlay");
  const box = await designBox(page);

  // Asked for by the keyboard: every track's item comes first, but the focus is on the table's own first item.
  await page.keyboard.press("Shift+F10");
  const menu = page.locator(".context-menu").first();
  await expect(menu).toBeVisible();
  await expect(menu).toHaveAttribute("data-component", "tableLayoutPanel1");
  const labels = await menu.locator(":scope > .menu-item .menu-label").allTextContents();
  expect(labels.slice(0, 6)).toEqual(["Column 1", "Column 2", "Row 1", "Row 2", "Row 3", "View Code"]);
  await expect(menu.locator(":scope > .menu-item:focus .menu-label")).toHaveText("View Code");

  // Up to the last track's item; the right arrow opens its sub-menu with the focus on its first item, the left arrow
  // closes it and goes back; Enter opens it too.
  await page.keyboard.press("ArrowUp");
  await expect(menu.locator(":scope > .menu-item:focus .menu-label")).toHaveText("Row 3");
  await page.keyboard.press("ArrowRight");
  const sub = page.locator(".context-menu").nth(1);
  await expect(sub).toBeVisible();
  await expect(sub.locator(":scope > .menu-item:focus .menu-label")).toHaveText("Insert Row Before");
  await page.keyboard.press("ArrowDown");
  await expect(sub.locator(":scope > .menu-item:focus .menu-label")).toHaveText("Insert Row After");
  await page.keyboard.press("ArrowLeft");
  await expect(page.locator(".context-menu")).toHaveCount(1);
  await expect(menu.locator(":scope > .menu-item:focus .menu-label")).toHaveText("Row 3");
  await page.keyboard.press("Enter");
  await expect(page.locator(".context-menu")).toHaveCount(2);
  await expect(page.locator(".context-menu").nth(1).locator(":scope > .menu-item:focus .menu-label")).toHaveText("Insert Row Before");
  await page.keyboard.press("Escape");
  await expect(page.locator(".context-menu")).toHaveCount(0);

  // The zones are thinner than the margin a control keeps in its cell: a press 4 units inside the text box of the
  // first row (it begins 3 under the table's edge, in the second column) selects the text box, not the table.
  expect((await adorner(page, "tableLayoutPanel1:column:1")).rect).toEqual({ x: table.x + 90, y: table.y, width: 310, height: 3 });
  await page.mouse.click(box.x + table.x + 93 + 40, box.y + table.y + 3 + 4);
  await expect(overlay).toHaveAttribute("data-selection", "nameTextBox");
  // And in the first column: the label of the second row, beside the rows' zones.
  await page.mouse.click(box.x + table.x + 3 + 4, box.y + table.y + 30 + 8);
  await expect(overlay).toHaveAttribute("data-selection", "notesLabel");
  await expect(overlay).not.toHaveAttribute("data-dirty", "true");
});
