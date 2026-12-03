// Phase 8.4: strips. EditorForm: menuStrip1 (fileMenu), toolStrip1 (newButton, boldButton), statusStrip1.
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test } from "@playwright/test";
import { designBox } from "./view";
import { copySample, type SampleProject } from "./project";
import { startServer, type RunningServer } from "./server";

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

type GlyphJson = { kind: string; componentId: string; rect: { x: number; y: number; width: number; height: number } };

test("a click selects a menu item, and its Text is edited in the grid", async ({ page }) => {
  const url = new URL(server.url);
  url.search = "?open=EditorForm.cs";
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });

  // Select All shows where the menu strip is; a click on its first item selects the item.
  await page.keyboard.press("Control+a");
  await expect(overlay).toHaveAttribute("data-selection", /menuStrip1/);
  // The glyphs come in their own notification, after the selection: wait for the border read below.
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"menuStrip1:border"/);
  const menu = (JSON.parse((await overlay.getAttribute("data-glyphs")) ?? "[]") as GlyphJson[]).find((g) => g.kind === "selectionBorder" && g.componentId === "menuStrip1")!.rect;
  const box = await designBox(page);
  await page.mouse.click(box.x + menu.x + 15, box.y + menu.y + menu.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "fileMenu");

  const text = page.locator('#properties .property[data-name="Text"] input');
  await expect(text).toHaveValue("&File");
  await text.fill("&Document");
  await text.press("Enter");
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  const before = await overlay.getAttribute("data-saved");
  await page.keyboard.press("Control+s");
  await expect(overlay).toHaveAttribute("data-saved", /\d+/);
  await expect(overlay).not.toHaveAttribute("data-saved", before ?? "");
  await expect(overlay).toHaveAttribute("data-dirty", "false");
  expect(readFileSync(join(project.directory, "EditorForm.Designer.cs"), "utf8")).toContain('this.fileMenu.Text = "&Document";');
});

type PopupJson = { surfaceId: number; bounds: { x: number; y: number; width: number; height: number } };

// the drop-downs on the way to a selected item are open while designing, each drawn
// on a canvas of its own over the form (a popup surface); the overlay above them keeps the pointer.
test("a click on File opens its menu over the form; a click on an item of the open menu selects it, and its Text is edited in the grid", async ({ page }) => {
  const url = new URL(server.url);
  url.search = "?open=EditorForm.cs";
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  const glyph = async (id: string) => (JSON.parse((await overlay.getAttribute("data-glyphs")) ?? "[]") as GlyphJson[]).find((g) => g.kind === "selectionBorder" && g.componentId === id)?.rect;
  const popups = async () => JSON.parse((await overlay.getAttribute("data-popups")) ?? "[]") as PopupJson[];
  const canvases = page.locator("#surface canvas.popup-surface");

  // No menu is open; a click on File selects it and opens its menu under it.
  await expect(canvases).toHaveCount(0);
  await page.keyboard.press("Control+a");
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"menuStrip1:border"/);
  const strip = (await glyph("menuStrip1"))!;
  let box = await designBox(page);
  await page.mouse.click(box.x + strip.x + 15, box.y + strip.y + strip.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "fileMenu");
  await expect(overlay).toHaveAttribute("data-popups", /"surfaceId":\d+/);
  const [menu] = await popups();
  expect(await popups()).toHaveLength(1);
  const file = (await glyph("fileMenu"))!;
  expect(Math.abs(menu!.bounds.x - file.x)).toBeLessThanOrEqual(2);
  expect(Math.abs(menu!.bounds.y - (file.y + file.height))).toBeLessThanOrEqual(4);

  // Its canvas lies where the server says, shows the menu's pixels one to one, and does not take the pointer.
  await expect(canvases).toHaveCount(1);
  await expect(canvases).toHaveAttribute("data-surface", String(menu!.surfaceId));
  await expect(canvases).toHaveAttribute("data-painted-seq", /\d+/);
  box = await designBox(page);
  const shown = (await canvases.boundingBox())!;
  expect(Math.abs(shown.x - (box.x + menu!.bounds.x))).toBeLessThanOrEqual(1);
  expect(Math.abs(shown.y - (box.y + menu!.bounds.y))).toBeLessThanOrEqual(1);
  expect(Math.abs(shown.width - menu!.bounds.width)).toBeLessThanOrEqual(1);
  expect(Math.abs(shown.height - menu!.bounds.height)).toBeLessThanOrEqual(1);
  const dpr = await page.evaluate(() => window.devicePixelRatio);
  expect(await canvases.evaluate((c: HTMLCanvasElement) => [c.width, c.height])).toEqual([Math.round(menu!.bounds.width * dpr), Math.round(menu!.bounds.height * dpr)]);
  // Opaque in its middle, see-through at its rounded corner.
  expect(await canvases.evaluate((c: HTMLCanvasElement) => {
    const ctx = c.getContext("2d")!;
    return [ctx.getImageData(Math.floor(c.width / 2), Math.floor(c.height / 2), 1, 1).data[3], ctx.getImageData(0, 0, 1, 1).data[3]];
  })).toEqual([255, 0]);
  await expect(canvases).toHaveCSS("pointer-events", "none");

  // A click on the second item of the open menu selects that item: its border is drawn inside the menu, which stays.
  await page.mouse.click(box.x + menu!.bounds.x + 40, box.y + menu!.bounds.y + 35);
  await expect(overlay).toHaveAttribute("data-selection", "saveMenuItem");
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"saveMenuItem:border"/);
  const save = (await glyph("saveMenuItem"))!;
  expect(save.x).toBeGreaterThanOrEqual(menu!.bounds.x);
  expect(save.y).toBeGreaterThanOrEqual(menu!.bounds.y);
  expect(save.y + save.height).toBeLessThanOrEqual(menu!.bounds.y + menu!.bounds.height);
  expect((await popups()).map((p) => p.surfaceId)).toEqual([menu!.surfaceId]);

  // Zoomed, the menu stays on its item: the canvas follows the view and is rendered again at the zoom.
  await page.keyboard.press("Control+=");
  await expect(overlay).not.toHaveAttribute("data-zoom", "1");
  const zoom = Number(await overlay.getAttribute("data-zoom"));
  await expect(async () => {
    const at = await designBox(page);
    const zoomed = (await canvases.boundingBox())!;
    expect(Math.abs(zoomed.x - (at.x + menu!.bounds.x * zoom))).toBeLessThanOrEqual(1);
    expect(Math.abs(zoomed.y - (at.y + menu!.bounds.y * zoom))).toBeLessThanOrEqual(1);
    expect(Math.abs(zoomed.width - menu!.bounds.width * zoom)).toBeLessThanOrEqual(1);
    expect(await canvases.evaluate((c: HTMLCanvasElement) => c.width)).toBe(Math.round(menu!.bounds.width * zoom * dpr));
  }).toPass({ timeout: 10_000 });
  await page.keyboard.press("Control+0");
  await expect(overlay).toHaveAttribute("data-zoom", "1");

  // The item's Text is edited in the grid: the design is loaded again, and the menu is open again.
  const text = page.locator('#properties .property[data-name="Text"] input');
  await expect(text).toHaveValue("&Save");
  await text.fill("Save &As");
  await text.press("Enter");
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"saveMenuItem:border"/);
  expect(await popups()).toHaveLength(1);
  await expect(canvases).toHaveCount(1);
  await expect(overlay).toHaveAttribute("data-selection", "saveMenuItem");

  // A click on the first item of the menu, then Ctrl+Z: the edit is undone (the menu is still open).
  const [reopened] = await popups();
  box = await designBox(page);
  await page.mouse.click(box.x + reopened!.bounds.x + 40, box.y + reopened!.bounds.y + 13);
  await expect(overlay).toHaveAttribute("data-selection", "openMenuItem");
  await page.keyboard.press("Control+z");
  await expect(overlay).toHaveAttribute("data-dirty", "false");
  await expect(canvases).toHaveCount(1);

  // A click on the form beside the menu selects what is there: the menu closes, and nothing of it is left.
  const [last] = await popups();
  await page.mouse.click(box.x + last!.bounds.x + last!.bounds.width + 60, box.y + last!.bounds.y + last!.bounds.height - 8);
  await expect(overlay).toHaveAttribute("data-selection", "editorTextBox");
  await expect(overlay).toHaveAttribute("data-popups", "[]");
  await expect(canvases).toHaveCount(0);
  await expect(overlay).toHaveAttribute("data-dirty", "false");
});

// At a fractional device pixel ratio a popup's bounds times the ratio is not a whole number of device pixels: its
// canvas is as large as its pixels are, each on one device pixel, and starts on a whole one.
test.describe("at a device pixel ratio of 1.5", () => {
  test.use({ deviceScaleFactor: 1.5 });

  test("an open menu's canvas shows its pixels one to one", async ({ page }) => {
    const url = new URL(server.url);
    url.search = "?open=EditorForm.cs";
    await page.goto(url.toString());
    const overlay = page.locator("#overlay");
    await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
    expect(await page.evaluate(() => window.devicePixelRatio)).toBe(1.5);
    await page.keyboard.press("Control+a");
    await expect(overlay).toHaveAttribute("data-glyphs", /"id":"menuStrip1:border"/);
    const strip = (JSON.parse((await overlay.getAttribute("data-glyphs")) ?? "[]") as GlyphJson[]).find((g) => g.kind === "selectionBorder" && g.componentId === "menuStrip1")!.rect;
    const box = await designBox(page);
    await page.mouse.click(box.x + strip.x + 15, box.y + strip.y + strip.height / 2);
    await expect(overlay).toHaveAttribute("data-selection", "fileMenu");
    const canvas = page.locator("#surface canvas.popup-surface");
    await expect(canvas).toHaveCount(1);
    await expect(canvas).toHaveAttribute("data-painted-seq", /\d+/);
    const [menu] = JSON.parse((await overlay.getAttribute("data-popups")) ?? "[]") as PopupJson[];
    await expect(async () => {
      const shown = await canvas.evaluate((c: HTMLCanvasElement) => {
        const r = c.getBoundingClientRect();
        return { left: r.left, top: r.top, width: r.width, height: r.height, pixelsWide: c.width, pixelsHigh: c.height };
      });
      // Rendered at 1.5 (about the bounds times it), and shown at exactly that many device pixels, from a whole one.
      // Within Chrome's layout unit (1/64 CSS pixel: 128 device pixels are 85.328125 CSS pixels, not 85.333...), far
      // below the half device pixel a misplaced canvas is off by.
      const unit = (1 / 64) * 1.5;
      expect(Math.abs(shown.pixelsWide - menu!.bounds.width * 1.5)).toBeLessThanOrEqual(1);
      expect(Math.abs(shown.width * 1.5 - shown.pixelsWide)).toBeLessThanOrEqual(unit);
      expect(Math.abs(shown.height * 1.5 - shown.pixelsHigh)).toBeLessThanOrEqual(unit);
      expect(Math.abs(shown.left * 1.5 - Math.round(shown.left * 1.5))).toBeLessThanOrEqual(unit);
      expect(Math.abs(shown.top * 1.5 - Math.round(shown.top * 1.5))).toBeLessThanOrEqual(unit);
    }).toPass({ timeout: 10_000 });
  });
});
