// Input adorners, with the vendor's dial of samples/ThirdPartyControl: the handle
// on its rim is dragged, the button under it is clicked and has a menu. The page runs the gesture and sends one request
// when it ends; the server runs the designer's callback and writes the change as one undo step.
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Page } from "@playwright/test";
import { designBox, viewScroll } from "./view";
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
/** The designer file as the sample has it: every test leaves it so, saved and without changes waiting. */
let pristine: string;

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("ThirdPartyControl", join("App", "App.csproj"));
  pristine = readFileSync(join(project.directory, "App", "GaugesForm.Designer.cs"), "utf8");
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

const designerFile = (): string => join(project.directory, "App", "GaugesForm.Designer.cs");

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

const center = (r: Rect): { x: number; y: number } => ({ x: r.x + r.width / 2, y: r.y + r.height / 2 });

/** The form's client size in the sample's designer file. */
const clientSize = { width: 200, height: 100 };

/**
 * Opens the form and selects the dial alone, by a click on it; returns the dial's bounds on the surface. The dial is
 * found from the form's border: its window is wider than its client area by the same frame left, right and below.
 * (Not through Select All: selecting the fragile control makes its designer fail, a few times per server at most.)
 */
async function openWithDialSelected(page: Page): Promise<Rect> {
  const url = new URL(server.url);
  url.search = "?open=GaugesForm.cs";
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  await expect(overlay).toHaveAttribute("data-selection", "GaugesForm");
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"GaugesForm:border"/);
  const root = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "GaugesForm")!.rect;
  const frame = (root.width - clientSize.width) / 2;
  const client = { x: root.x + frame, y: root.y + root.height - frame - clientSize.height };
  // The dial is at (12, 12) of the client area, 64 a side. The page may still be laying out its panels after the
  // form opened (the surface moves): the click is repeated where the surface is then, until it selects the dial.
  await expect(async () => {
    const box = await designBox(page);
    await page.mouse.click(box.x + client.x + 12 + 8, box.y + client.y + 12 + 32);
    await expect(overlay).toHaveAttribute("data-selection", "dial1", { timeout: 1500 });
  }).toPass({ timeout: 20_000 });
  // The adorners come with the glyphs, after the selection: wait for the dial's.
  await expect(overlay).toHaveAttribute("data-adorners", /"id":"dial1:rim"/);
  return (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "dial1")!.rect;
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

test("dragging the handle on the dial's rim writes its value; Escape cancels; one Ctrl+Z restores the file", async ({ page }) => {
  expect(pristine).toContain("this.dial1.Value = 25;");
  const dial = await openWithDialSelected(page);
  const overlay = page.locator("#overlay");
  const box = await designBox(page);

  // The handle sits where the value's arc ends: at 25, three o'clock.
  const rim = await adorner(page, "dial1:rim");
  expect(rim).toMatchObject({ kind: "drag", look: "box", componentId: "dial1", rect: { x: dial.x + 55, y: dial.y + 27, width: 10, height: 10 } });
  const from = { x: box.x + center(rim.rect).x, y: box.y + center(rim.rect).y };

  // A press that does not move is an ordinary click on the surface: the dial stays selected. That it sent no
  // adorner request, and that the cancelled drag below sent none, is what the count of one after the real drag says.
  await page.mouse.click(from.x, from.y);
  await expect(overlay).toHaveAttribute("data-selection", "dial1");

  // Dragged and cancelled with Escape: the feedback follows the pointer, and no request is sent on release.
  await page.mouse.move(from.x, from.y);
  await page.mouse.down();
  await page.mouse.move(from.x - 28, from.y + 28, { steps: 4 });
  await expect(overlay).toHaveAttribute("data-adorner-drag", "-28,28");
  await page.keyboard.press("Escape");
  await expect(overlay).not.toHaveAttribute("data-adorner-drag", /.*/);
  await page.mouse.up();

  // Dragged to six o'clock and far beyond the dial: clamped to the adorner's limits (64 each way) while dragging.
  await page.mouse.move(from.x, from.y);
  await page.mouse.down();
  await page.mouse.move(from.x - 120, from.y + 28, { steps: 4 });
  await expect(overlay).toHaveAttribute("data-adorner-drag", "-64,28");
  // Then dropped at six o'clock: half of the dial.
  await page.mouse.move(from.x - 28, from.y + 28, { steps: 4 });
  await expect(overlay).toHaveAttribute("data-adorner-drag", "-28,28");
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-adorner-requests", "1");
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  // The adorners are sent again: the handle is at the new value's place.
  await expect.poll(async () => (await adorner(page, "dial1:rim")).rect).toEqual({ x: dial.x + 27, y: dial.y + 55, width: 10, height: 10 });
  expect(await savedText(page)).toContain("this.dial1.Value = 50;");

  // One undo: the handle is back, and the file as it was, byte for byte.
  await page.keyboard.press("Control+z");
  await expect.poll(async () => (await adorner(page, "dial1:rim")).rect).toEqual(rim.rect);
  expect(await savedText(page)).toBe(pristine);
});

test("the button under the dial is clicked; its menu's items come first in the surface's menu and run", async ({ page }) => {
  const dial = await openWithDialSelected(page);
  const overlay = page.locator("#overlay");
  const box = await designBox(page);

  // The button lies outside the dial, under it: found before the surface is hit-tested.
  const half = await adorner(page, "dial1:half");
  expect(half).toMatchObject({ kind: "click", look: "button", rect: { x: dial.x, y: dial.y + dial.height + 4, width: 40, height: 18 } });
  const at = { x: box.x + center(half.rect).x, y: box.y + center(half.rect).y };
  await page.mouse.move(at.x, at.y);
  await expect(overlay).toHaveCSS("cursor", "pointer");
  // Two quick clicks are two clicks of the button (the second finds 50 already), not the dial's default action: no
  // event handler is created (the two undos at the end would not be enough, and the status would name the code).
  await page.mouse.dblclick(at.x, at.y);
  await expect(overlay).toHaveAttribute("data-adorner-requests", "2");
  await expect(overlay).toHaveAttribute("data-selection", "dial1");
  await expect.poll(async () => (await adorner(page, "dial1:rim")).rect).toEqual({ x: dial.x + 27, y: dial.y + 55, width: 10, height: 10 });

  // A right click on it: its items, a separator, then the surface's menu for the dial.
  await page.mouse.click(at.x, at.y, { button: "right" });
  const menu = page.locator(".context-menu").first();
  await expect(menu).toBeVisible();
  await expect(menu).toHaveAttribute("data-component", "dial1");
  const labels = await menu.locator(":scope > .menu-item .menu-label").allTextContents();
  expect(labels.slice(0, 4)).toEqual(["Empty", "Full", "Select", "View Code"]);
  await expect(menu.locator(":scope > *").nth(2)).toHaveClass(/menu-separator/);
  await expect(menu.locator(":scope > *").nth(4)).toHaveClass(/menu-separator/);

  // Full: the dial is filled (the handle is at the top), as one more undo step.
  await menu.getByRole("menuitem", { name: "Full" }).click();
  await expect(menu).toBeHidden();
  await expect(overlay).toHaveAttribute("data-adorner-requests", "3");
  await expect.poll(async () => (await adorner(page, "dial1:rim")).rect).toEqual({ x: dial.x + 27, y: dial.y - 1, width: 10, height: 10 });

  // The menu shows it checked now.
  await page.mouse.click(at.x, at.y, { button: "right" });
  await expect(page.locator(".context-menu").first().getByRole("menuitemcheckbox", { name: "Full" })).toHaveAttribute("aria-checked", "true");
  await page.keyboard.press("Escape");
  await expect(page.locator(".context-menu")).toHaveCount(0);

  // Asked for by the keyboard, the selected dial's menu starts with the items of the adorners that stand for it.
  await page.keyboard.press("Shift+F10");
  const byKeyboard = page.locator(".context-menu").first();
  await expect(byKeyboard).toBeVisible();
  await expect(byKeyboard).toHaveAttribute("data-component", "dial1");
  expect((await byKeyboard.locator(":scope > .menu-item .menu-label").allTextContents()).slice(0, 4)).toEqual(["Empty", "Full", "Select", "View Code"]);
  await page.keyboard.press("Escape");
  await expect(page.locator(".context-menu")).toHaveCount(0);

  // Two undos, one per interaction: the document is as it was opened.
  await page.keyboard.press("Control+z");
  await expect.poll(async () => (await adorner(page, "dial1:rim")).rect).toEqual({ x: dial.x + 27, y: dial.y + 55, width: 10, height: 10 });
  await page.keyboard.press("Control+z");
  await expect.poll(async () => (await adorner(page, "dial1:rim")).rect).toEqual({ x: dial.x + 55, y: dial.y + 27, width: 10, height: 10 });
  await expect(overlay).toHaveAttribute("data-dirty", "false");
  await expect(page.locator("body")).not.toHaveAttribute("data-code", /.*/);
});

test("while the dial is dragged, its painted adorner is hidden in the glyph layer and its input adorners are not drawn", async ({ page }) => {
  const dial = await openWithDialSelected(page);
  const overlay = page.locator("#overlay");
  const layer = page.locator("#glyph-layer");
  const box = await designBox(page);
  const badge = (await glyphs(page)).find((g) => g.kind === "adorner" && g.componentId === "dial1")!.rect;
  const scroll = await viewScroll(page);
  const alpha = (canvas: string, x: number, y: number): Promise<number> =>
    page.evaluate(
      ([id, px, py]) => {
        const element = document.getElementById(id as string) as HTMLCanvasElement;
        const dpr = window.devicePixelRatio || 1;
        return element.getContext("2d")!.getImageData(Math.floor((px as number) * dpr), Math.floor((py as number) * dpr), 1, 1).data[3]!;
      },
      [canvas, x - scroll.x, y - scroll.y] as const,
    );
  // What is always offered is there whatever is selected: the fragile control's button (its designer has not failed
  // in this server: nothing here selects that control).
  expect((await adorners(page)).map((a) => a.id).sort()).toEqual(["dial1:half", "dial1:rim", "fragile1:break"]);
  await expect(layer).toHaveAttribute("data-layers", /^[1-9]\d*$/);
  await expect.poll(() => alpha("glyph-layer", badge.x + 4, badge.y + 4)).toBeGreaterThan(0x80);
  // The button under the dial is drawn on the overlay.
  const half = (await adorner(page, "dial1:half")).rect;
  await expect.poll(() => alpha("overlay", half.x + 2, half.y + 9)).toBeGreaterThan(0x80);

  // The move shows the dial's outline only.
  await page.mouse.move(box.x + dial.x + 8, box.y + dial.y + dial.height / 2);
  await page.mouse.down();
  await page.mouse.move(box.x + dial.x + 48, box.y + dial.y + dial.height / 2 + 3, { steps: 5 });
  await expect(layer).toHaveAttribute("data-hidden", "1");
  await expect.poll(() => alpha("glyph-layer", badge.x + 4, badge.y + 4)).toBe(0);
  await expect.poll(() => alpha("overlay", half.x + 2, half.y + 9)).toBe(0);

  // Cancelled: both are back where they were.
  await page.keyboard.press("Escape");
  await page.mouse.up();
  await expect(layer).toHaveAttribute("data-hidden", "0");
  await expect.poll(() => alpha("glyph-layer", badge.x + 4, badge.y + 4)).toBeGreaterThan(0x80);
  await expect.poll(() => alpha("overlay", half.x + 2, half.y + 9)).toBeGreaterThan(0x80);
  await expect(overlay).not.toHaveAttribute("data-dirty", "true");
});
