// The Column and Row Styles dialog of a table layout panel, with the
// corpus' LayoutGridForm: tableLayoutPanel1 fills the form (400 x 250), columns 90 and the rest, rows 30, the rest
// and 35. The smart tag's Edit Rows and Columns opens it on the columns, a row's menu on the rows; OK writes what
// the dialog did as one undo step, Cancel writes nothing. The dialog's client area is 612 x 383.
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
  rect: Rect;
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

/** The form's client size in the sample's designer file: the table fills it. */
const clientSize = { width: 400, height: 250 };

/** Opens the form and selects the table by a click on its empty cell (column 0, row 2). */
async function openWithTableSelected(page: Page): Promise<void> {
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
  // The page may still be laying out its panels after the form opened: the click is repeated until it selects.
  await expect(async () => {
    const box = await designBox(page);
    await page.mouse.click(box.x + client.x + 40, box.y + client.y + clientSize.height - 15);
    await expect(overlay).toHaveAttribute("data-selection", "tableLayoutPanel1", { timeout: 1500 });
  }).toPass({ timeout: 20_000 });
  await expect(overlay).toHaveAttribute("data-adorners", /"id":"tableLayoutPanel1:column-line:0"/);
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

/**
 * The open dialog: waits until it is painted and returns a click at a point of its 612 x 383 client area (the
 * streamed surface is the dialog's window, with its frame and title bar).
 */
async function dialog(popup: Locator, property: string): Promise<(x: number, y: number) => Promise<void>> {
  await expect(popup).toBeVisible();
  await expect(popup).toHaveAttribute("data-component", "tableLayoutPanel1");
  await expect(popup).toHaveAttribute("data-property", property);
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  const canvas = (await popup.locator("canvas:not(.popup-surface)").boundingBox())!;
  const left = Math.floor((Math.round(canvas.width) - 612) / 2);
  const top = Math.round(canvas.height) - 383 - left;
  return (x, y) => popup.page().mouse.click(canvas.x + left + x, canvas.y + top + y);
}

// Points of the dialog's client area (TableStylesDialog.cs).
const showBox = { x: 190, y: 23 };
const percentRadio = { x: 355, y: 73 };
const deleteButton = { x: 130, y: 327 };
const okButton = { x: 481, y: 359 };
const cancelButton = { x: 562, y: 359 };

const style = (kind: "Column" | "Row", type: string, size: string): string =>
  `this.tableLayoutPanel1.${kind}Styles.Add(new System.Windows.Forms.${kind}Style(System.Windows.Forms.SizeType.${type}, ${size}F));`;

test("the smart tag's Edit Rows and Columns opens the dialog on the columns; Percent and OK are written, and one Ctrl+Z restores the file", async ({ page }) => {
  expect(pristine).toContain(style("Column", "Absolute", "90"));
  await openWithTableSelected(page);
  const overlay = page.locator("#overlay");

  // The smart tag: Edit Rows and Columns is the editor of the table's ColumnStyles.
  await expect.poll(async () => (await glyphs(page)).some((g) => g.kind === "smartTag" && g.componentId === "tableLayoutPanel1")).toBe(true);
  const tag = (await glyphs(page)).find((g) => g.kind === "smartTag" && g.componentId === "tableLayoutPanel1")!;
  const box = await designBox(page);
  await page.mouse.click(box.x + tag.rect.x + 7, box.y + tag.rect.y + 7);
  const panel = page.locator("#smart-tag");
  await expect(panel).toBeVisible();
  await expect(panel).toHaveAttribute("data-component", "tableLayoutPanel1");
  const edit = panel.locator('button.smart-editor[title="Edit Edit Rows and Columns"]');
  await expect(edit).toBeVisible();
  await edit.click();

  // The first column is selected: Percent gives it the share its box shows (50) beside the other's 100, and OK
  // leaves the two sharing 100.
  const popup = page.locator("#editor-popup");
  const click = await dialog(popup, "ColumnStyles");
  // With TABLE_STYLES_SCREENSHOT set to a .png path, the page with the dialog is saved there (to look at).
  const picture = process.env["TABLE_STYLES_SCREENSHOT"];
  if (picture) {
    await page.screenshot({ path: picture });
  }

  await click(percentRadio.x, percentRadio.y);
  await expect(overlay).not.toHaveAttribute("data-dirty", "true"); // nothing is written while the dialog is open
  await click(okButton.x, okButton.y);
  await expect(popup).toBeHidden();
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  const saved = await savedText(page);
  expect(saved).toContain(style("Column", "Percent", "33.33333"));
  expect(saved).toContain(style("Column", "Percent", "66.66667"));
  expect(saved).not.toContain(style("Column", "Absolute", "90"));

  // One undo takes the dialog's changes back, byte for byte.
  await page.keyboard.press("Control+z");
  await expect.poll(async () => await savedText(page)).toBe(pristine);
});

test("a row's menu opens the dialog on the rows: Cancel changes nothing; Delete and OK delete the row with its controls in one undo step", async ({ page }) => {
  expect(pristine).toContain("this.nameLabel.Text");
  await openWithTableSelected(page);
  const overlay = page.locator("#overlay");
  const popup = page.locator("#editor-popup");

  // The first row's zone, along the table's left edge: its menu ends with Edit Rows and Columns...
  const open = async (): Promise<(x: number, y: number) => Promise<void>> => {
    await expect(overlay).toHaveAttribute("data-adorners", /"id":"tableLayoutPanel1:row:0"/);
    const zone = (await adorners(page)).find((a) => a.id === "tableLayoutPanel1:row:0")!;
    const box = await designBox(page);
    await page.mouse.click(box.x + zone.rect.x + 1, box.y + zone.rect.y + zone.rect.height / 2, { button: "right" });
    const menu = page.locator(".context-menu").first();
    await expect(menu).toBeVisible();
    await menu.getByRole("menuitem", { name: "Row 1" }).hover();
    const sub = page.locator(".context-menu").nth(1);
    await expect(sub).toBeVisible();
    expect((await sub.locator(":scope > .menu-item .menu-label").allTextContents()).at(-1)).toBe("Edit Rows and Columns...");
    await sub.getByRole("menuitem", { name: "Edit Rows and Columns..." }).click();
    await expect(page.locator(".context-menu")).toHaveCount(0);
    return dialog(popup, "RowStyles");
  };

  // Delete, then Cancel: nothing changes.
  let click = await open();
  await click(deleteButton.x, deleteButton.y);
  await click(cancelButton.x, cancelButton.y);
  await expect(popup).toBeHidden();
  await expect(overlay).not.toHaveAttribute("data-dirty", "true");
  expect(await savedText(page)).toBe(pristine);

  // Delete, then OK: the first row (selected when the dialog opens) goes with its label and its text box.
  click = await open();
  await click(deleteButton.x, deleteButton.y);
  await click(okButton.x, okButton.y);
  await expect(popup).toBeHidden();
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  await expect.poll(async () => (await adorners(page)).map((a) => a.id).filter((id) => id.includes(":row:"))).toEqual(["tableLayoutPanel1:row:0", "tableLayoutPanel1:row:1"]);
  const saved = await savedText(page);
  expect(saved).not.toContain("nameLabel");
  expect(saved).not.toContain("nameTextBox");
  expect(saved).not.toContain(style("Row", "Absolute", "30"));
  expect(saved).toContain("this.tableLayoutPanel1.RowCount = 2;");
  expect(saved).toContain("this.tableLayoutPanel1.Controls.Add(this.notesLabel, 0, 0);");

  await page.keyboard.press("Control+z");
  await expect.poll(async () => await savedText(page)).toBe(pristine);
});

interface PopupJson {
  surfaceId: number;
  bounds: Rect;
}

/** The colors of a canvas at points of it (CSS pixels from its corner), as "r,g,b,a". */
async function pixels(canvas: Locator, points: { x: number; y: number }[]): Promise<string[]> {
  return canvas.evaluate((c, at) => {
    const element = c as HTMLCanvasElement;
    const scale = element.width / element.getBoundingClientRect().width;
    const context = element.getContext("2d")!;
    return at.map((p) => Array.from(context.getImageData(Math.round(p.x * scale), Math.round(p.y * scale), 1, 1).data).join(","));
  }, points);
}

/**
 * What is written along a line of pixels, whatever its colors: for each pixel whether it is not the background (the
 * color most of them have). The Show box draws its entry dark on light, or light on dark while it has the focus.
 */
function written(colors: string[]): string {
  const counts = new Map<string, number>();
  for (const c of colors) {
    counts.set(c, (counts.get(c) ?? 0) + 1);
  }

  const background = [...counts.entries()].sort((a, b) => b[1] - a[1])[0]![0];
  return colors.map((c) => (c === background ? "." : "#")).join("");
}

test("the Show box drops its list down over the dialog: an entry chosen shows that axis, Escape and a press elsewhere close the list, and nothing is written", async ({ page }) => {
  await openWithTableSelected(page);
  const overlay = page.locator("#overlay");
  const popup = page.locator("#editor-popup");

  // The grid's Columns row would do as well; the smart tag's Edit Rows and Columns opens the dialog on the columns.
  await expect.poll(async () => (await glyphs(page)).some((g) => g.kind === "smartTag" && g.componentId === "tableLayoutPanel1")).toBe(true);
  const tag = (await glyphs(page)).find((g) => g.kind === "smartTag" && g.componentId === "tableLayoutPanel1")!;
  const box = await designBox(page);
  await page.mouse.click(box.x + tag.rect.x + 7, box.y + tag.rect.y + 7);
  await page.locator('#smart-tag button.smart-editor[title="Edit Edit Rows and Columns"]').click();
  const click = await dialog(popup, "ColumnStyles");
  const editor = popup.locator("canvas:not(.popup-surface)");
  const list = popup.locator("canvas.popup-surface");
  const surface = (await editor.boundingBox())!;
  const left = Math.floor((Math.round(surface.width) - 612) / 2);
  const top = Math.round(surface.height) - 383 - left;
  await expect(list).toHaveCount(0);

  /** Opens the list by a click on the box and returns it as the server announced it, once it is painted. */
  const drop = async (): Promise<PopupJson> => {
    await click(showBox.x, showBox.y);
    await expect(list).toHaveCount(1);
    await expect(list).toHaveAttribute("data-painted-seq", /\d+/);
    const announced = JSON.parse((await popup.getAttribute("data-popups")) ?? "[]") as PopupJson[];
    expect(announced).toHaveLength(1);
    expect(await list.getAttribute("data-surface")).toBe(String(announced[0]!.surfaceId));
    return announced[0]!;
  };

  // The list: under the box (54, 12, 275 x 23 in the client area), as wide, two entries high; drawn where the server
  // says, over the dialog, and painted (its entries' text is dark on a light list).
  const shown = await drop();
  expect(shown.bounds).toMatchObject({ x: left + 54, y: top + 12 + 23, width: 275 });
  expect(shown.bounds.height).toBeGreaterThan(24);
  expect(shown.bounds.height).toBeLessThan(60);
  const at = (await list.boundingBox())!;
  expect(Math.abs(at.x - (surface.x + shown.bounds.x))).toBeLessThanOrEqual(0.5);
  expect(Math.abs(at.y - (surface.y + shown.bounds.y))).toBeLessThanOrEqual(0.5);
  expect([Math.round(at.width), Math.round(at.height)]).toEqual([shown.bounds.width, shown.bounds.height]);
  const row = (shown.bounds.height - 2) / 2;
  const scan = Array.from({ length: 60 }, (_, i) => ({ x: 14 + i, y: 1 + row * 1.5 }));
  const colors = await pixels(list, scan);
  expect(colors.every((c) => c.endsWith(",255"))).toBe(true);
  expect(new Set(colors).size).toBeGreaterThan(1); // "Rows" is written there
  // With POPUP_SCREENSHOT set to a .png path, the page with the open list is saved there (to look at).
  const picture = process.env["POPUP_SCREENSHOT"];
  if (picture) {
    await page.mouse.move(at.x + 40, at.y + 1 + row * 1.5);
    await page.waitForTimeout(300);
    await page.screenshot({ path: picture });
    await popup.screenshot({ path: picture.replace(/\.png$/, "-dialog.png") });
  }

  // The second entry, Rows: the list closes and the dialog shows the rows (three: Delete then leaves two tracks, and
  // the track list is painted again). Read from the dialog's pixels: the box's text changed.
  const boxText = Array.from({ length: 50 }, (_, i) => ({ x: left + 54 + 6 + i, y: top + 12 + 11 }));
  const columnsText = written(await pixels(editor, boxText));
  expect(columnsText).toContain("#");
  await page.mouse.click(at.x + 40, at.y + 1 + row * 1.5);
  await expect(list).toHaveCount(0);
  await expect(popup).toHaveAttribute("data-popups", "[]");
  await expect(popup).toBeVisible();
  await expect.poll(async () => written(await pixels(editor, boxText))).not.toBe(columnsText);
  const rowsText = written(await pixels(editor, boxText));
  expect(rowsText).toContain("#");
  if (picture) {
    await popup.screenshot({ path: picture.replace(/\.png$/, "-rows.png") });
  }

  // Escape closes the open list only: the dialog stays, and still shows the rows.
  await drop();
  await page.keyboard.press("Escape");
  await expect(list).toHaveCount(0);
  await expect(popup).toBeVisible();
  expect(written(await pixels(editor, boxText))).toBe(rowsText);

  // Escape pressed right after the click, before the page has heard of the list: it waits for the click's answer,
  // and closes the list, not the dialog.
  await click(showBox.x, showBox.y);
  await page.keyboard.press("Escape");
  await page.waitForTimeout(400);
  await expect(popup).toBeVisible();
  await expect(list).toHaveCount(0);
  await expect(popup).toHaveAttribute("data-popups", "[]");
  expect(written(await pixels(editor, boxText))).toBe(rowsText);

  // The keys choose in the open list: Up and Enter take Columns.
  await drop();
  await page.keyboard.press("ArrowUp");
  await page.keyboard.press("Enter");
  await expect(list).toHaveCount(0);
  await expect(popup).toBeVisible();
  await expect.poll(async () => written(await pixels(editor, boxText))).toBe(columnsText);

  // A press elsewhere closes it: on the dialog (not a click on what is there: Delete keeps its two columns), on
  // the dialog's own caption (which the page takes, to move the dialog), and elsewhere in the page.
  await drop();
  await click(deleteButton.x, deleteButton.y);
  await expect(list).toHaveCount(0);
  await drop();
  await expect(popup).toHaveAttribute("data-moves", /\[\{/);
  const caption = (JSON.parse((await popup.getAttribute("data-moves"))!) as { x: number; y: number; width: number; height: number }[]).reduce((a, b) => (b.width * b.height > a.width * a.height ? b : a));
  const dialogBox = (await popup.boundingBox())!;
  await page.mouse.click(dialogBox.x + caption.x + caption.width / 2, dialogBox.y + caption.y + caption.height / 2);
  await expect(list).toHaveCount(0);
  await expect(popup).toBeVisible();
  await drop();
  await page.locator("#ruler-corner").click();
  await expect(list).toHaveCount(0);
  await expect(popup).toBeVisible();
  expect(written(await pixels(editor, boxText))).toBe(columnsText);

  // OK after all that has nothing to write: the Delete press only closed a list.
  await click(okButton.x, okButton.y);
  await expect(popup).toBeHidden();
  await expect(overlay).not.toHaveAttribute("data-dirty", "true");
  expect(await savedText(page)).toBe(pristine);
});

test.describe("on a dense screen", () => {
  test.use({ deviceScaleFactor: 1.5 });

  test("the Show box's list is drawn one device pixel a pixel, at its place under the box", async ({ page }) => {
    await openWithTableSelected(page);
    const popup = page.locator("#editor-popup");
    await expect.poll(async () => (await glyphs(page)).some((g) => g.kind === "smartTag" && g.componentId === "tableLayoutPanel1")).toBe(true);
    const tag = (await glyphs(page)).find((g) => g.kind === "smartTag" && g.componentId === "tableLayoutPanel1")!;
    const box = await designBox(page);
    await page.mouse.click(box.x + tag.rect.x + 7, box.y + tag.rect.y + 7);
    await page.locator('#smart-tag button.smart-editor[title="Edit Edit Rows and Columns"]').click();
    const click = await dialog(popup, "ColumnStyles");
    const editor = popup.locator("canvas:not(.popup-surface)");
    const list = popup.locator("canvas.popup-surface");
    await click(showBox.x, showBox.y);
    await expect(list).toHaveCount(1);
    await expect(list).toHaveAttribute("data-painted-seq", /\d+/);
    const shown = (JSON.parse((await popup.getAttribute("data-popups")) ?? "[]") as PopupJson[])[0]!;

    // Its pixels are of the screen's scale from its first frame, shown one device pixel each, with its corner on a
    // whole device pixel of the window, where the server put it under the box.
    const size = await list.evaluate((c) => ({ width: (c as HTMLCanvasElement).width, height: (c as HTMLCanvasElement).height }));
    expect(size).toEqual({ width: Math.ceil(shown.bounds.width * 1.5), height: Math.ceil(shown.bounds.height * 1.5) });
    const at = (await list.boundingBox())!;
    const surface = (await editor.boundingBox())!;
    expect(at.width * 1.5).toBeCloseTo(size.width, 1);
    expect(at.height * 1.5).toBeCloseTo(size.height, 1);
    expect(at.x * 1.5).toBeCloseTo(Math.round(at.x * 1.5), 1);
    expect(at.y * 1.5).toBeCloseTo(Math.round(at.y * 1.5), 1);
    expect(Math.abs(at.x - (surface.x + shown.bounds.x))).toBeLessThanOrEqual(0.5);
    expect(Math.abs(at.y - (surface.y + shown.bounds.y))).toBeLessThanOrEqual(0.5);
    const picture = process.env["POPUP_SCREENSHOT"];
    if (picture) {
      await popup.screenshot({ path: picture.replace(/\.png$/, "-150.png") });
    }

    // Rows, by a click at its place at this scale; then Cancel: nothing was written.
    const row = (shown.bounds.height - 2) / 2;
    await page.mouse.click(at.x + 40, at.y + 1 + row * 1.5);
    await expect(list).toHaveCount(0);
    await expect(popup).toBeVisible();
    await click(cancelButton.x, cancelButton.y);
    await expect(popup).toBeHidden();
    expect(await savedText(page)).toBe(pristine);
  });
});
