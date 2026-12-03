// The dialogs, tooltips and drop-downs of a streamed dialog, with the corpus' ListGroupsForm:
// produceList's Groups open winforms-nt's collection editor, whose property grid shows a box for a value that is not
// valid (a dialog the editor opens itself), drops lists down and has tooltips.
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Locator, type Page } from "@playwright/test";
import { copySample, type SampleProject } from "./project";
import { startServer, type RunningServer } from "./server";

let project: SampleProject;
let server: RunningServer;
let pristine: string;

const designerFile = (): string => join(project.directory, "ListGroupsForm.Designer.cs");

/** With POPUP_SCREENSHOT set to a .png path: pictures to look at, each with a suffix. */
async function picture(page: Page, suffix: string): Promise<void> {
  const path = process.env["POPUP_SCREENSHOT"];
  if (path) {
    await page.screenshot({ path: path.replace(/\.png$/, `-${suffix}.png`) });
  }
}

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("Corpus");
  pristine = readFileSync(designerFile(), "utf8");
  server = await startServer(["--project", project.projectPath]);
});

test.afterEach(() => {
  expect(readFileSync(designerFile(), "utf8")).toBe(pristine);
});

test.afterAll(async () => {
  await server?.stop();
  project?.dispose();
});

/** Opens the form, selects produceList in the grid and opens the collection editor of its Groups. */
async function openGroups(page: Page): Promise<Locator> {
  const url = new URL(server.url);
  url.search = "?open=ListGroupsForm.cs";
  await page.goto(url.toString());
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  const grid = page.locator("#properties");
  await grid.locator("select.properties-component").selectOption("produceList");
  await expect(grid).toHaveAttribute("data-components", "produceList");
  await grid.locator('.property[data-name="Groups"] button.property-editor').click();
  const popup = page.locator("#editor-popup");
  await expect(popup).toHaveAttribute("data-property", "Groups");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  return popup;
}

/** A point of the collection editor's surface (its canvas, under the popup's title bar) in the page. */
async function onDialog(popup: Locator, x: number, y: number): Promise<{ x: number; y: number }> {
  const canvas = (await popup.locator("canvas").first().boundingBox())!;
  return { x: canvas.x + x, y: canvas.y + y };
}

/**
 * The name of the grid's TitleImageIndex row in the collection editor: its surface is 507 x 373 at 100% since
 * winforms-nt's design-assembly editors, its grid's rows 19 high, names from x 260, values from x 365 (the
 * points winforms-nt's grid answers for each row, read on the server). The row is the last, partly shown: a click on
 * its name brings it into view and selects it, and what is typed then is its value's, as in a property grid.
 */
const titleImageIndex = { x: 300, y: 286 };

/** Selects the TitleImageIndex row of the collection editor's grid. */
async function titleImageIndexRow(page: Page, popup: Locator): Promise<void> {
  const cell = await onDialog(popup, titleImageIndex.x, titleImageIndex.y);
  await page.mouse.click(cell.x, cell.y);
}

interface PopupJson {
  surfaceId: number;
  bounds: { x: number; y: number; width: number; height: number };
  tooltip?: boolean;
}

/** The editor's popups as the server last sent them, once there are <c>count</c>. */
async function popupsOf(popup: Locator, count: number): Promise<PopupJson[]> {
  await expect.poll(async () => (JSON.parse((await popup.getAttribute("data-popups")) ?? "[]") as PopupJson[]).length).toBe(count);
  return JSON.parse((await popup.getAttribute("data-popups")) ?? "[]") as PopupJson[];
}

test("a dialog the editor opens itself is shown over it and takes the input until it closes", async ({ page }) => {
  const popup = await openGroups(page);
  await popupsOf(popup, 0);

  // A value that is no number, typed into the grid's TitleImageIndex row: the grid shows its box, streamed over the
  // collection editor as its popups are.
  await titleImageIndexRow(page, popup);
  await page.keyboard.type("x");
  await page.keyboard.press("Enter");
  const [box] = await popupsOf(popup, 1);
  expect(box!.tooltip).toBeFalsy();
  const canvas = popup.locator(`canvas.popup-surface[data-surface="${box!.surfaceId}"]`);
  await expect(canvas).toHaveAttribute("data-painted-seq", /\d+/);
  await expect(popup.locator("canvas").first()).toBeFocused();
  await picture(page, "owned-dialog");

  // Modal: the collection editor beside the box takes no click while the box is open.
  const beside = await onDialog(popup, 40, 20);
  await page.mouse.click(beside.x, beside.y);
  await popupsOf(popup, 1);
  await expect(popup).toBeVisible();

  // Escape is the box's own (its Cancel): it closes, and the editor under it takes input again.
  await page.keyboard.press("Escape");
  await popupsOf(popup, 0);
  await expect(popup).toBeVisible();
  await expect(popup.locator("canvas").first()).toBeFocused();

  // Again (the row is still the grid's selected one, scrolled into view); then Escape closes the box, and the list
  // editor after it.
  await page.keyboard.type("x");
  await page.keyboard.press("Enter");
  await popupsOf(popup, 1);
  await page.keyboard.press("Escape");
  await popupsOf(popup, 0);
  await page.keyboard.press("Escape");
  await page.keyboard.press("Escape");
  await expect(popup).toBeHidden();
});

/** The value cell of the grid's HeaderAlignment row in the collection editor (as above). */
const headerAlignment = { x: 420, y: 194 };

test("a list of a dialog near the page's lower edge opens upwards", async ({ page }) => {
  const popup = await openGroups(page);
  const cell = await onDialog(popup, headerAlignment.x, headerAlignment.y);
  await page.mouse.click(cell.x, cell.y);

  // With room under the row, the list of the value drops down under it.
  await page.keyboard.press("F4");
  const [below] = await popupsOf(popup, 1);
  expect(below!.bounds.y).toBeGreaterThan(headerAlignment.y);
  await page.keyboard.press("Escape");
  await popupsOf(popup, 0);

  // The page is made so short that it ends just under the row: the list has no room there and opens above the row.
  const viewport = page.viewportSize()!;
  const height = Math.round(cell.y + 22);
  await page.setViewportSize({ width: viewport.width, height });
  await page.evaluate(() => new Promise((done) => requestAnimationFrame(() => done(null))));
  await page.keyboard.press("F4");
  const [above] = await popupsOf(popup, 1);
  expect(above!.bounds.y + above!.bounds.height).toBeLessThan(headerAlignment.y);
  expect(above!.bounds.height).toBe(below!.bounds.height);
  const list = popup.locator(`canvas.popup-surface[data-surface="${above!.surfaceId}"]`);
  await expect(list).toHaveAttribute("data-painted-seq", /\d+/);
  const drawn = (await list.boundingBox())!;
  expect(drawn.y + drawn.height).toBeLessThanOrEqual(height);
  await picture(page, "flipped-list");

  // It is the list as ever: Escape closes it, and the editor after it.
  await page.keyboard.press("Escape");
  await popupsOf(popup, 0);
  await page.setViewportSize(viewport);
  await page.keyboard.press("Escape");
  await expect(popup).toBeHidden();
});

// A vendor's editor (samples/ThirdPartyControl: Planner.Due, 260 x 112): a menu of presets, a date picker and OK with
// a tooltip. Its calendar, its menu's drop-down and its tooltip are shown over it.
test.describe("a vendor's editor with a menu, a date picker and a tooltip", () => {
  let vendor: SampleProject;
  let vendorServer: RunningServer;

  test.beforeAll(async () => {
    test.setTimeout(240_000);
    vendor = copySample("ThirdPartyControl", join("App", "App.csproj"));
    vendorServer = await startServer(["--project", vendor.projectPath]);
  });

  test.afterAll(async () => {
    await vendorServer?.stop();
    vendor?.dispose();
  });

  test("the menu's drop-down, the calendar and the tooltip open over the editor, take input and close", async ({ page }) => {
    const url = new URL(vendorServer.url);
    url.search = "?open=PlannerForm.cs";
    await page.goto(url.toString());
    const overlay = page.locator("#overlay");
    await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
    const grid = page.locator("#properties");
    await grid.locator("select.properties-component").selectOption("planner1");
    await expect(grid).toHaveAttribute("data-components", "planner1");
    await grid.locator('.property[data-name="Due"] button.property-editor').click();
    const popup = page.locator("#editor-popup");
    await expect(popup).toHaveAttribute("data-property", "Due");
    await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
    const painted = (id: number) => expect(popup.locator(`canvas.popup-surface[data-surface="${id}"]`)).toHaveAttribute("data-painted-seq", /\d+/);

    // The menu: Presets drops down under the menu; a click on its second entry (Leap day) runs it and closes it.
    const presets = await onDialog(popup, 30, 12);
    await page.mouse.click(presets.x, presets.y);
    const [menu] = await popupsOf(popup, 1);
    expect(menu!.tooltip).toBeFalsy();
    expect(menu!.bounds.y).toBeGreaterThan(12);
    await painted(menu!.surfaceId);
    await picture(page, "editor-menu");
    const leapDay = await onDialog(popup, menu!.bounds.x + 40, menu!.bounds.y + menu!.bounds.height * 0.72);
    await page.mouse.move(leapDay.x, leapDay.y);
    await page.mouse.click(leapDay.x, leapDay.y);
    await popupsOf(popup, 0);

    // The date picker (at 12, 40; 150 x 23): its button opens the calendar, larger than the editor: under the box,
    // or above it where the page has no room under it, inside the page either way. The keys are the calendar's.
    const button = await onDialog(popup, 153, 51);
    await page.mouse.click(button.x, button.y);
    const [calendar] = await popupsOf(popup, 1);
    expect(calendar!.bounds.height).toBeGreaterThan(112);
    await painted(calendar!.surfaceId);
    const drawn = (await popup.locator(`canvas.popup-surface[data-surface="${calendar!.surfaceId}"]`).boundingBox())!;
    const roomBelow = page.viewportSize()!.height - (await onDialog(popup, 0, 63)).y;
    expect(calendar!.bounds.y).toBe(roomBelow >= calendar!.bounds.height ? 63 : 40 - calendar!.bounds.height);
    expect(drawn.y).toBeGreaterThanOrEqual(0);
    expect(drawn.y + drawn.height).toBeLessThanOrEqual(page.viewportSize()!.height);
    await picture(page, "editor-calendar");
    await page.keyboard.press("ArrowRight");
    await page.keyboard.press("Enter");
    await popupsOf(popup, 0);

    // The pointer rests on OK: its tooltip comes by itself, under the pointer, and takes no pointer.
    const ok = await onDialog(popup, 203, 80);
    await page.mouse.move(ok.x - 3, ok.y);
    await page.mouse.move(ok.x, ok.y);
    const [tip] = await popupsOf(popup, 1);
    expect(tip!.tooltip).toBe(true);
    // At the pointer and 20 under it, as is usual places a tip; where the page ends there, above the pointer and
    // moved left into the page.
    const tipCanvas = popup.locator("canvas.popup-surface.tip");
    await expect(tipCanvas).toHaveAttribute("data-painted-seq", /\d+/);
    const tipBox = (await tipCanvas.boundingBox())!;
    const page_ = page.viewportSize()!;
    const fitsBelow = ok.y + 20 + tip!.bounds.height <= page_.height;
    expect(tip!.bounds.y).toBe(fitsBelow ? 100 : 80 - tip!.bounds.height);
    expect(tip!.bounds.x).toBe(Math.min(203, Math.floor(203 + page_.width - ok.x) - tip!.bounds.width));
    expect(tipBox.x + tipBox.width).toBeLessThanOrEqual(page_.width);
    expect(tipBox.y + tipBox.height).toBeLessThanOrEqual(page_.height);
    expect(await tipCanvas.evaluate((c) => getComputedStyle(c).pointerEvents)).toBe("none");
    // Its pixels are the server's, one to one: nothing of the page's own styles is around them.
    expect(await tipCanvas.evaluate((c: HTMLCanvasElement) => `${c.width}x${c.height} ${getComputedStyle(c).padding} ${getComputedStyle(c).borderTopWidth}`)).toBe(`${tip!.bounds.width}x${tip!.bounds.height} 0px 0px`);
    await picture(page, "editor-tooltip");

    // The pointer leaves the editor: the tip goes at once. Back on OK, a click commits the day the editor has.
    await page.mouse.move(ok.x - 500, ok.y - 200);
    await popupsOf(popup, 0);
    await page.mouse.move(ok.x, ok.y);
    await page.mouse.click(ok.x, ok.y);
    await expect(popup).toBeHidden();
    const before = await overlay.getAttribute("data-saved");
    await page.keyboard.press("Control+s");
    await expect(overlay).toHaveAttribute("data-saved", /\d+/);
    await expect(overlay).not.toHaveAttribute("data-saved", before ?? "");
    expect(readFileSync(join(vendor.directory, "App", "PlannerForm.Designer.cs"), "utf8")).toContain('this.planner1.Due = "2028-03-01";');
  });
});
