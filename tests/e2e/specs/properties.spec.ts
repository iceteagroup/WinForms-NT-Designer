// Phase 7.1: the property grid. Editing in the panel changes the source; a second page attached to the document
// (?view=properties&attach=<id>, as an IDE tool window would be) follows the selection made in the first.
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Locator, type Page } from "@playwright/test";
import { designBox } from "./view";
import { copySample, type SampleProject } from "./project";
import { startServer, type RunningServer } from "./server";

interface GlyphJson {
  kind: string;
  componentId: string;
  rect: { x: number; y: number; width: number; height: number };
}

let project: SampleProject;
let server: RunningServer;

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("Corpus");
  // --samples: /debug/editorParts, where a dialog's parts are.
  server = await startServer(["--project", project.projectPath, "--samples"]);
});

// The rows the Layout block takes over (Location, Size, Anchor...) are listed too: Show all on, as a user who turned it
// on has it. The block's own test turns it off.
test.beforeEach(async ({ context }) => {
  await context.addInitScript(() => localStorage.setItem("winformsNT.designer.propertyShowAll", "true"));
});

test.afterAll(async () => {
  await server?.stop();
  project?.dispose();
});

async function openLogin(page: Page, form = "LoginForm"): Promise<void> {
  const url = new URL(server.url);
  url.search = `?open=${form}.cs`;
  await page.goto(url.toString());
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
}

async function glyphs(page: Page): Promise<GlyphJson[]> {
  return JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
}

/** Clicks a control: Select All shows where it is, a click on the root's empty area and on the control selects it. */
async function select(page: Page, id: string, form = "LoginForm"): Promise<void> {
  const overlay = page.locator("#overlay");
  const root = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === form)?.rect;
  await page.keyboard.press("Control+a");
  await expect(overlay).toHaveAttribute("data-selection", new RegExp(id));
  await expect(overlay).toHaveAttribute("data-glyphs", new RegExp(`"id":"${id}:border"`));
  const rect = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === id)!.rect;
  const box = await designBox(page);
  if (root) {
    await page.mouse.click(box.x + root.x + root.width - 6, box.y + root.y + root.height - 6);
    await expect(overlay).toHaveAttribute("data-selection", form);
  }

  await page.mouse.click(box.x + rect.x + rect.width / 2, box.y + rect.y + rect.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", id);
}

/** Clicks a part of the open editor's dialog by its name ("ok", "add"...), wherever its layout puts it (/debug/editorParts). */
async function clickPart(page: Page, name: string): Promise<void> {
  const popup = page.locator("#editor-popup");
  const documentId = await popup.getAttribute("data-document-id");
  const response = await fetch(`http://127.0.0.1:${server.port}/debug/editorParts?document=${documentId}&token=${encodeURIComponent(server.token)}`);
  expect(response.ok).toBe(true);
  const parts = (await response.json()) as { name: string; x: number; y: number; width: number; height: number }[];
  const part = parts.find((p) => p.name === name);
  expect(part, `the editor has a part named ${name}: ${parts.map((p) => p.name).join(", ")}`).toBeTruthy();
  const canvas = (await popup.locator("canvas").boundingBox())!;
  await page.mouse.click(canvas.x + part!.x + part!.width / 2, canvas.y + part!.y + part!.height / 2);
}

async function save(page: Page, form = "LoginForm"): Promise<string> {
  const overlay = page.locator("#overlay");
  const before = await overlay.getAttribute("data-saved");
  await page.keyboard.press("Control+s");
  await expect(overlay).toHaveAttribute("data-saved", /\d+/);
  await expect(overlay).not.toHaveAttribute("data-saved", before ?? "");
  await expect(overlay).toHaveAttribute("data-dirty", "false");
  return readFileSync(join(project.directory, `${form}.Designer.cs`), "utf8");
}

test("the grid shows the selection's properties; editing Text and Anchor changes the source", async ({ page }) => {
  await openLogin(page);
  const grid = page.locator("#properties");
  await expect(grid).toBeVisible();
  await expect(grid).toHaveAttribute("data-components", "LoginForm");

  // The grid's toolbar is icons; the description pane toggles.
  const description = grid.locator(".properties-description");
  await expect(description).toBeVisible();
  await grid.locator('button[data-toggle="description"]').click();
  await expect(description).toBeHidden();
  await grid.locator('button[data-toggle="description"]').click();
  await expect(description).toBeVisible();
  await expect(grid.locator('button[data-order="alphabetical"]')).toHaveAttribute("title", "Alphabetical");

  await select(page, "okButton");
  await expect(grid).toHaveAttribute("data-components", "okButton");
  const text = grid.locator('.property[data-name="Text"] input');
  await expect(text).toHaveValue("Sign in");
  await text.fill("Log in");
  await text.press("Enter");
  await expect(page.locator("#overlay")).toHaveAttribute("data-dirty", "true");
  expect(await save(page)).toContain('this.okButton.Text = "Log in";');

  // Anchor, as in a property grid: its value as text and the anchor drop-down (the page's, layoutpopups.ts). Its top
  // bar turns Top on; a click elsewhere closes the drop-down keeping it.
  await expect(text).toHaveValue("Log in");
  const anchor = grid.locator('.property[data-name="Anchor"]');
  await expect(anchor.locator("input[data-flag]")).toHaveCount(0);
  await expect(anchor.locator("input").first()).toHaveValue("Bottom, Right");
  await anchor.locator('button.property-editor[data-kind="dropDown"]').click();
  const popup = page.locator('.layout-popup[data-property="Anchor"]');
  await expect(popup.locator('button[data-side="Bottom"]')).toHaveAttribute("aria-pressed", "true");
  await popup.locator('button[data-side="Top"]').click();
  await expect(popup.locator('button[data-side="Top"]')).toHaveAttribute("aria-pressed", "true");
  await grid.locator('.property[data-name="Text"] .property-name').click();
  await expect(popup).toHaveCount(0);
  await expect(grid.locator('.property[data-name="Anchor"] input').first()).toHaveValue("Top, Bottom, Right");
  expect(await save(page)).toContain("System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom");

  // The toolbar's button hides and shows the grid.
  await page.locator("#properties-toggle").click();
  await expect(grid).toBeHidden();
  await page.locator("#properties-toggle").click();
  await expect(grid).toBeVisible();
});

test("the grid: a component combo, color swatches with their editor, a double click cycles a value, resizable columns", async ({ page }) => {
  await openLogin(page);
  const grid = page.locator("#properties");
  await expect(grid).toHaveAttribute("data-components", "LoginForm");

  // The combo, under the toolbar, lists the components and shows the selection; choosing one selects it.
  const combo = grid.locator("select.properties-component");
  await expect(combo).toHaveValue("LoginForm");
  const barBox = (await grid.locator(".properties-bar").boundingBox())!;
  expect((await combo.boundingBox())!.y).toBeGreaterThanOrEqual(barBox.y + barBox.height);
  await combo.selectOption("okButton");
  await expect(page.locator("#overlay")).toHaveAttribute("data-selection", "okButton");
  await expect(grid).toHaveAttribute("data-components", "okButton");

  // BackColor: its swatch, and the color editor's button (not a list of color names).
  const backColor = grid.locator('.property[data-name="BackColor"]');
  await expect(backColor.locator("img.property-paint")).toHaveAttribute("src", /^data:image\/png;base64,/);
  await expect(backColor.locator('button.property-editor[data-kind="dropDown"]')).toBeVisible();
  await expect(backColor.locator("select")).toHaveCount(0);

  // A double click on AutoEllipsis's name sets True, and again False.
  const ellipsis = grid.locator('.property[data-name="AutoEllipsis"]');
  await expect(ellipsis.locator("select")).toHaveValue("False");
  await ellipsis.locator(".property-name").dblclick();
  await expect(ellipsis.locator("select")).toHaveValue("True");
  await ellipsis.locator(".property-name").dblclick();
  await expect(ellipsis.locator("select")).toHaveValue("False");

  // The split between names and values is dragged: the names column follows.
  const name = grid.locator('.property[data-name="Text"] .property-name');
  const before = (await name.boundingBox())!.width;
  const splitter = (await grid.locator(".properties-column-splitter").boundingBox())!;
  await page.mouse.move(splitter.x + 2, splitter.y + 40);
  await page.mouse.down();
  await page.mouse.move(splitter.x + 42, splitter.y + 40, { steps: 4 });
  await page.mouse.up();
  await expect.poll(async () => Math.round((await name.boundingBox())!.width - before)).toBeGreaterThan(30);

  // The form's own properties have no Anchor or Dock.
  await combo.selectOption("LoginForm");
  await expect(grid).toHaveAttribute("data-components", "LoginForm");
  await expect(grid.locator('.property[data-name="Anchor"]')).toHaveCount(0);
  await expect(grid.locator('.property[data-name="Dock"]')).toHaveCount(0);
});

test("a grid in a second, attached page follows the selection made in the first", async ({ page, context }) => {
  await openLogin(page);
  const documentId = await page.locator("#frame").getAttribute("data-document-id");
  const url = new URL(server.url);
  url.search = `?view=properties&attach=${documentId}`;
  const panel = await context.newPage();
  await panel.goto(url.toString());
  const grid = panel.locator("#properties");
  await expect(grid).toHaveAttribute("data-components", "LoginForm");
  await expect(panel.locator("#design")).toBeHidden();

  await select(page, "userTextBox");
  await expect(grid).toHaveAttribute("data-components", "userTextBox");

  // An edit in the attached grid changes the document of the first page.
  const text = grid.locator('.property[data-name="Text"] input');
  await text.fill("guest");
  await text.press("Enter");
  await expect(page.locator("#overlay")).toHaveAttribute("data-dirty", "true");
  expect(await save(page)).toContain('this.userTextBox.Text = "guest";');
});

test("an attached grid (a tool window) opens editors; an attached toolbox lists the items", async ({ page, context }) => {
  await openLogin(page);
  await select(page, "okButton");
  const documentId = await page.locator("#frame").getAttribute("data-document-id");
  const url = new URL(server.url);
  url.search = `?view=properties&attach=${documentId}`;
  const panel = await context.newPage();
  await panel.goto(url.toString());
  const grid = panel.locator("#properties");
  await expect(grid).toHaveAttribute("data-components", "okButton");

  // Image's dialog (Select Resource), in the attached page: its frames come there (not to the designer's page); Escape closes it.
  await grid.locator('.property[data-name="Image"] button.property-editor').click();
  const popup = panel.locator("#editor-popup");
  await expect(popup).toHaveAttribute("data-property", "Image");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  await expect(popup.locator("canvas")).toBeFocused();
  await expect(page.locator("#editor-popup")).toBeHidden();
  await panel.keyboard.press("Escape");
  await expect(popup).toBeHidden();

  // The toolbox as a tool window: the document's items, with the toolbox's own toolbar.
  url.search = `?view=toolbox&attach=${documentId}`;
  const toolbox = await context.newPage();
  await toolbox.goto(url.toString());
  await expect(toolbox.locator('#toolbox button[data-item="System.Windows.Forms.Button"]')).toBeVisible();
  await expect(toolbox.locator("#properties")).toBeHidden();
  await expect(toolbox.locator('#toolbox button[data-action="refresh"]')).toBeVisible();
});

test("in an IDE's tool window, a dialog editor shows in the designer's page, centered, with no frame of the page's; its own caption moves it and its own close button cancels it", async ({ page, context }) => {
  await openLogin(page);
  await select(page, "okButton");
  const documentId = await page.locator("#frame").getAttribute("data-document-id");
  const url = new URL(server.url);
  // A tool window in an IDE (the host is named): too narrow for Image's dialog (Select Resource).
  url.search = `?view=properties&attach=${documentId}&host=vscode`;
  const panel = await context.newPage();
  await panel.setViewportSize({ width: 300, height: 600 });
  await panel.goto(url.toString());
  const grid = panel.locator("#properties");
  await expect(grid).toHaveAttribute("data-components", "okButton");

  await grid.locator('.property[data-name="Image"] button.property-editor').click();
  const popup = page.locator("#editor-popup");
  await expect(popup).toHaveAttribute("data-property", "Image");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  await expect(panel.locator("#editor-popup")).toBeHidden();
  // Nothing of the page's around the dialog: the popup is the dialog's canvas, no title bar, no close button, no border.
  await expect(popup).toHaveAttribute("data-shape", "dialog");
  // To assistive technology: a dialog named after the property, as is the canvas that has the keyboard.
  await expect(popup).toHaveAttribute("role", "dialog");
  await expect(popup).toHaveAttribute("aria-label", "Image editor");
  await expect(popup.locator("canvas")).toHaveAttribute("aria-label", "Image editor");
  await expect(page.getByRole("dialog", { name: "Image editor" })).toBeVisible();
  await expect(popup.locator(".editor-title, .editor-close, button")).toHaveCount(0);
  await expect(popup.locator(":scope > *")).toHaveCount(1);
  await expect(popup).toHaveCSS("border-top-width", "0px");
  const canvas = (await popup.locator("canvas").boundingBox())!;
  // Centered in the designer's page.
  const box = (await popup.boundingBox())!;
  expect(box).toEqual(canvas);
  const view = page.viewportSize()!;
  expect(Math.abs(box.x + box.width / 2 - view.width / 2)).toBeLessThan(4);
  expect(Math.abs(box.y + box.height / 2 - view.height / 2)).toBeLessThan(4);

  // The dialog's own caption, as the server tells it: a band at the top that leaves the close button out.
  await expect(popup).toHaveAttribute("data-moves", /\[\{/);
  const moves = JSON.parse((await popup.getAttribute("data-moves"))!) as { x: number; y: number; width: number; height: number }[];
  const caption = moves.reduce((a, b) => (b.width * b.height > a.width * a.height ? b : a));
  expect(caption.y).toBeLessThan(12);
  expect(caption.width).toBeGreaterThan(box.width / 2);
  expect(caption.x + caption.width).toBeLessThan(box.width - 20);

  // The corners outside the dialog's own border are transparent (the page shows through), its middle is not.
  const alpha = await popup.locator("canvas").evaluate((c: HTMLCanvasElement) => {
    const context = c.getContext("2d")!;
    const at = (x: number, y: number) => context.getImageData(x, y, 1, 1).data[3]!;
    return [at(0, 0), at(c.width - 1, 0), at(0, c.height - 1), at(c.width - 1, c.height - 1), at(c.width >> 1, c.height >> 1)];
  });
  expect(alpha).toEqual([0, 0, 0, 0, 255]);

  // Dragged by its own caption; a press in the dialog's client area does not move it.
  await page.mouse.move(box.x + caption.x + 30, box.y + caption.y + 10);
  await page.mouse.down();
  await page.mouse.move(box.x + caption.x - 70, box.y + caption.y + 50, { steps: 5 });
  await page.mouse.up();
  const moved = (await popup.boundingBox())!;
  expect(Math.round(moved.x - box.x)).toBe(-100);
  expect(Math.round(moved.y - box.y)).toBe(40);
  await page.mouse.move(moved.x + 20, moved.y + moved.height - 20);
  await page.mouse.down();
  await page.mouse.move(moved.x + 120, moved.y + moved.height - 80, { steps: 5 });
  await page.mouse.up();
  expect(await popup.boundingBox()).toEqual(moved);
  await expect(popup).toBeVisible();

  // Dragged against the window's edge it stays in the window.
  await page.mouse.move(moved.x + caption.x + 30, moved.y + caption.y + 10);
  await page.mouse.down();
  await page.mouse.move(-500, -500, { steps: 5 });
  await page.mouse.up();
  const kept = (await popup.boundingBox())!;
  expect([kept.x, kept.y]).toEqual([0, 0]);

  // The dialog's own close button (its only one: between the caption and the frame's right edge, which is as far
  // from the dialog's as the caption is from its left) cancels the editor: nothing is written.
  const before = readFileSync(join(project.directory, "LoginForm.Designer.cs"), "utf8");
  await page.mouse.click(kept.x + (caption.x + caption.width + box.width - caption.x) / 2, kept.y + caption.y + caption.height / 2);
  await expect(popup).toBeHidden();
  await expect(grid.locator('.property[data-name="Image"]')).toBeVisible();
  expect(readFileSync(join(project.directory, "LoginForm.Designer.cs"), "utf8")).toBe(before);
  // Nothing of the closed editor is left on the popup.
  await expect(popup).toHaveAttribute("aria-label", "Property editor");
  for (const name of ["data-property", "data-shape", "data-painted-seq", "data-moves", "data-document-id"]) {
    expect(await popup.getAttribute(name)).toBeNull();
  }

  // Escape while the dialog is being dragged closes it, and the release that follows is nobody's.
  await grid.locator('.property[data-name="Image"] button.property-editor').click();
  await expect(popup).toHaveAttribute("data-property", "Image");
  await expect(popup).toHaveAttribute("data-moves", /\[\{/);
  const again = (await popup.boundingBox())!;
  await page.mouse.move(again.x + caption.x + 30, again.y + caption.y + 10);
  await page.mouse.down();
  await page.mouse.move(again.x + caption.x + 90, again.y + caption.y + 60, { steps: 4 });
  expect(Math.round((await popup.boundingBox())!.x - again.x)).toBe(60);
  await page.keyboard.press("Escape");
  await expect(popup).toBeHidden();
  await page.mouse.up();
  await expect(popup).toBeHidden();
  expect(readFileSync(join(project.directory, "LoginForm.Designer.cs"), "utf8")).toBe(before);
});

test("a sizable dialog's own maximize button works: the dialog fills the design area, its caption still moves it, and the button restores it", async ({ page }) => {
  // A custom control's own dialog editor (the corpus's Badge.Note): sizable, with an icon and a maximize button, as
  // the usual collection editor was; winforms-nt's editor dialogs have no maximize button.
  await openLogin(page, "BadgeForm");
  const grid = page.locator("#properties");
  await grid.locator("select.properties-component").selectOption("inboxBadge");
  await expect(grid).toHaveAttribute("data-components", "inboxBadge");
  await grid.locator('.property[data-name="Note"] button.property-editor').click();
  const popup = page.locator("#editor-popup");
  await expect(popup).toHaveAttribute("data-property", "Note");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  await expect(popup).toHaveAttribute("data-moves", /\[\{/);
  type Rect = { x: number; y: number; width: number; height: number };
  const grip = async () => (JSON.parse((await popup.getAttribute("data-moves"))!) as Rect[]).reduce((a, b) => (b.width * b.height > a.width * a.height ? b : a));
  const left = async () => Math.min(...(JSON.parse((await popup.getAttribute("data-moves"))!) as Rect[]).map((r) => r.x));
  const canvas = popup.locator("canvas");
  const normal = (await canvas.boundingBox())!;
  const moves = await popup.getAttribute("data-moves");

  // Its buttons are between the caption and the frame's right edge: minimize, maximize, close; the middle one.
  const middleButton = async (box: Rect) => {
    const caption = await grip();
    return { x: box.x + (caption.x + caption.width + box.width - (await left())) / 2, y: box.y + caption.y + caption.height / 2 };
  };
  const maximize = await middleButton(normal);
  await page.mouse.click(maximize.x, maximize.y);
  await expect(popup).toHaveAttribute("data-size", /^\d+x\d+$/);
  await expect.poll(async () => (await canvas.boundingBox())!.width).toBeGreaterThan(normal.width);
  const filled = (await canvas.boundingBox())!;
  expect(await popup.getAttribute("data-size")).toBe(`${filled.width}x${filled.height}`);
  // The design area's size, and in the window.
  const area = (await page.locator("#surface").boundingBox())!;
  expect([filled.width, filled.height]).toEqual([Math.floor(area.width), Math.floor(area.height)]);
  // Over that area, as a maximized window covers its screen.
  expect([Math.round(filled.x), Math.round(filled.y)]).toEqual([Math.round(area.x), Math.round(area.y)]);
  const view = page.viewportSize()!;
  expect(filled.x).toBeGreaterThanOrEqual(0);
  expect(filled.x + filled.width).toBeLessThanOrEqual(view.width);
  expect(filled.y + filled.height).toBeLessThanOrEqual(view.height);
  // Painted at its new size, one device pixel a pixel, and its caption is told again, wider.
  await expect.poll(async () => canvas.evaluate((c: HTMLCanvasElement) => [c.width, c.height, c.getContext("2d")!.getImageData(c.width >> 1, c.height >> 1, 1, 1).data[3]])).toEqual([filled.width, filled.height, 255]);
  await expect(popup).not.toHaveAttribute("data-moves", moves!);
  expect((await grip()).width).toBeGreaterThan(normal.width / 2 + (filled.width - normal.width) / 2);

  // The same button restores the dialog: its size and its caption as they were.
  const restore = await middleButton(filled);
  await page.mouse.click(restore.x, restore.y);
  await expect(popup).toHaveAttribute("data-size", `${normal.width}x${normal.height}`);
  await expect(popup).toHaveAttribute("data-moves", moves!);
  const restored = (await canvas.boundingBox())!;
  expect(restored).toEqual(normal);
  await page.keyboard.press("Escape");
  await expect(popup).toBeHidden();
});

test("a drop-down editor has no header: the editor alone under its row, with a line around it; Escape closes it", async ({ page }) => {
  // Tall enough for Text's editor to open under its row, not moved up to stay in the window.
  await page.setViewportSize({ width: 1280, height: 1000 });
  await openLogin(page);
  await select(page, "okButton");
  const grid = page.locator("#properties");
  // Server-drawn drop-downs (Anchor and Dock are the page's own, layoutpopups.ts).
  for (const name of ["Text", "Cursor"]) {
    const row = grid.locator(`.property[data-name="${name}"]`);
    // The row selected first: the description under the grid changes for it, and the list with it.
    await row.locator(".property-name").click();
    await row.locator("button.property-editor").click();
    const popup = page.locator("#editor-popup");
    await expect(popup).toHaveAttribute("data-property", name);
    await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
    await expect(popup).toHaveAttribute("data-shape", "dropDown");
    await expect(popup.locator("canvas")).toBeFocused();
    // To assistive technology: a group named after the property, not a dialog.
    await expect(popup).toHaveAttribute("role", "group");
    await expect(popup).toHaveAttribute("aria-label", `${name} editor`);
    await expect(popup.locator("canvas")).toHaveAttribute("aria-label", `${name} editor`);
    await expect(popup.locator(".editor-title, .editor-close, button")).toHaveCount(0);
    await expect(popup.locator(":scope > *")).toHaveCount(1);
    // The popup is its canvas and a line of one pixel around it: nothing above the editor.
    const box = (await popup.boundingBox())!;
    const canvas = (await popup.locator("canvas").boundingBox())!;
    expect([canvas.x - box.x, canvas.y - box.y, box.width - canvas.width, box.height - canvas.height]).toEqual([1, 1, 2, 2]);
    // Right under its row.
    const rowBox = (await row.boundingBox())!;
    expect(Math.abs(box.y - (rowBox.y + rowBox.height)), name).toBeLessThanOrEqual(4);
    // Nothing moves a drop-down: a press and a drag in it leave it where it is.
    expect(await popup.getAttribute("data-moves")).toBeNull();
    if (name === "Text") {
      // On a corner of the text editor (a press on Cursor's list would choose and close).
      await page.mouse.move(canvas.x + 6, canvas.y + 6);
      await page.mouse.down();
      await page.mouse.move(canvas.x + 26, canvas.y + 26, { steps: 4 });
      await page.mouse.up();
      await expect(popup).toBeVisible();
      expect(await popup.boundingBox()).toEqual(box);
      expect(await popup.getAttribute("data-moves")).toBeNull();
      await expect(popup).toHaveAttribute("data-shape", "dropDown");
    }

    await page.keyboard.press("Escape");
    await expect(popup).toBeHidden();
  }
});

/**
 * Opens Text's drop-down editor (a server-drawn one: BackColor's, Anchor's and Dock's are the page's own) from a grid
 * and returns its popup, painted.
 */
async function openDropDown(view: Page): Promise<Locator> {
  await view.locator('#properties .property[data-name="Text"] button.property-editor').click();
  const popup = view.locator("#editor-popup");
  await expect(popup).toHaveAttribute("data-property", "Text");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  await expect(popup).toHaveAttribute("data-shape", "dropDown");
  return popup;
}

/** The popup shows nothing, nothing of an editor is left on it, and the server has ended the editor it showed. */
async function expectClosed(popup: Locator, editorId: string | null): Promise<void> {
  await expect(popup).toBeHidden();
  expect(await popup.getAttribute("data-document-id")).toBeNull();
  await expect.poll(() => server.log()).toContain(`Document ${editorId} closed.`);
}

/** The editors the server opened so far for a property, by its log: every one's id, and the ones not closed yet. */
function editorsOf(component: string, property: string): { all: string[]; open: string[] } {
  const log = server.log();
  const all = [...log.matchAll(new RegExp(`Document (\\d+) opened: editor:${component}\\.${property}\\.`, "g"))].map((m) => m[1]!);
  return { all, open: all.filter((id) => !log.includes(`Document ${id} closed.`)) };
}

test("a drop-down editor in an IDE's tool window closes as in the designer: Escape from anywhere in the view, a press elsewhere, the view losing the focus, another selection", async ({ page, context }) => {
  await openLogin(page);
  await select(page, "okButton");
  const documentId = await page.locator("#frame").getAttribute("data-document-id");
  const url = new URL(server.url);
  url.search = `?view=properties&attach=${documentId}&host=vscode&status=host`;
  const panel = await context.newPage();
  await panel.goto(url.toString());
  const grid = panel.locator("#properties");
  await expect(grid).toHaveAttribute("data-components", "okButton");
  const before = readFileSync(join(project.directory, "LoginForm.Designer.cs"), "utf8");

  // Escape with the keyboard on a value of the grid, not on the editor: the drop-down closes.
  let popup = await openDropDown(panel);
  let editorId = await popup.getAttribute("data-document-id");
  await grid.locator('.property[data-name="Tag"] input').focus();
  await expect(popup).toBeVisible();
  await panel.keyboard.press("Escape");
  await expectClosed(popup, editorId);

  // A press on another row of the view.
  popup = await openDropDown(panel);
  editorId = await popup.getAttribute("data-document-id");
  await grid.locator('.property[data-name="Tag"] .property-name').click();
  await expectClosed(popup, editorId);

  // The row's own button is a toggle: a click on it while its drop-down is open closes it, and opens no other
  // (the press closes it; the click that follows must not ask for it again).
  popup = await openDropDown(panel);
  editorId = await popup.getAttribute("data-document-id");
  const opened = editorsOf("okButton", "Text").all.length;
  await grid.locator('.property[data-name="Text"] button.property-editor').click();
  await expectClosed(popup, editorId);
  await panel.waitForTimeout(400);
  await expect(popup).toBeHidden();
  expect(editorsOf("okButton", "Text").all).toHaveLength(opened);
  expect(editorsOf("okButton", "Text").open).toEqual([]);
  // The next click opens it again; so does the button's key after a press that closed it elsewhere.
  popup = await openDropDown(panel);
  editorId = await popup.getAttribute("data-document-id");
  await grid.locator('.property[data-name="Tag"] .property-name').click();
  await expectClosed(popup, editorId);
  await grid.locator('.property[data-name="Text"] button.property-editor').focus();
  await panel.keyboard.press("Enter");
  await expect(popup).toHaveAttribute("data-property", "Text");
  editorId = await popup.getAttribute("data-document-id");
  await panel.keyboard.press("Escape");
  await expectClosed(popup, editorId);

  // A press in the editor is the editor's: it stays (a corner of the text editor).
  popup = await openDropDown(panel);
  editorId = await popup.getAttribute("data-document-id");
  const canvas = (await popup.locator("canvas").boundingBox())!;
  await panel.mouse.click(canvas.x + 6, canvas.y + 6);
  await expect(popup).toBeVisible();
  await expect(popup).toHaveAttribute("data-document-id", editorId!);

  // A blur that is none (the page tells its own listeners of one to close its menus; the focus is the page's
  // still): the drop-down stays.
  await panel.evaluate(() => window.dispatchEvent(new Event("blur")));
  await panel.waitForTimeout(300);
  await expect(popup).toBeVisible();
  await expect(popup).toHaveAttribute("data-document-id", editorId!);

  // The view loses the focus (a press in the designer's page, another view, another application): here the page
  // is told that it has none, as a browser under test never takes it away (hostbridge.spec.ts does it for real).
  await panel.evaluate(() => {
    document.hasFocus = () => false;
    window.dispatchEvent(new Event("blur"));
  });
  await expectClosed(popup, editorId);
  await panel.evaluate(() => delete (document as { hasFocus?: unknown }).hasFocus);

  // Another component is selected in the designer: the grid shows it, and the drop-down of the last one is gone.
  popup = await openDropDown(panel);
  editorId = await popup.getAttribute("data-document-id");
  await page.locator("#properties select.properties-component").selectOption("userTextBox");
  await expect(grid).toHaveAttribute("data-components", "userTextBox");
  await expectClosed(popup, editorId);

  // None of it wrote a value.
  await expect(page.locator("#overlay")).not.toHaveAttribute("data-dirty", "true");
  expect(readFileSync(join(project.directory, "LoginForm.Designer.cs"), "utf8")).toBe(before);
});

test("a drop-down editor in the designer's page closes for Escape typed elsewhere, a press elsewhere, and a selection made in another view; a dialog stays", async ({ page, context }) => {
  await openLogin(page);
  await select(page, "okButton");
  const grid = page.locator("#properties");
  const documentId = await page.locator("#frame").getAttribute("data-document-id");

  let popup = await openDropDown(page);
  let editorId = await popup.getAttribute("data-document-id");
  await grid.locator('.property[data-name="Tag"] input').focus();
  // What the rest of the page hears of the key: nothing, neither its press nor its release.
  await page.evaluate(() => {
    const heard: string[] = [];
    (window as unknown as { heardEscape: string[] }).heardEscape = heard;
    for (const type of ["keydown", "keyup"] as const) {
      document.body.addEventListener(type, (e) => e.key === "Escape" && heard.push(type));
    }
  });
  await page.keyboard.press("Escape");
  await expectClosed(popup, editorId);
  expect(await page.evaluate(() => (window as unknown as { heardEscape: string[] }).heardEscape)).toEqual([]);
  // The Escape was the drop-down's alone: the selection is what it was.
  await expect(page.locator("#overlay")).toHaveAttribute("data-selection", "okButton");

  popup = await openDropDown(page);
  editorId = await popup.getAttribute("data-document-id");
  await grid.locator('.property[data-name="Tag"] .property-name').click();
  await expectClosed(popup, editorId);

  // The outline as a tool window selects another component: no press in this page, and the drop-down goes.
  popup = await openDropDown(page);
  editorId = await popup.getAttribute("data-document-id");
  const url = new URL(server.url);
  url.search = `?view=outline&attach=${documentId}&host=vscode&status=host`;
  const outline = await context.newPage();
  await outline.goto(url.toString());
  await expect(outline.locator('#outline .outline-node[data-id="userTextBox"]')).toBeVisible();
  await expect(popup).toBeVisible();
  await outline.locator('#outline .outline-node[data-id="userTextBox"] .outline-name').click();
  await expect(grid).toHaveAttribute("data-components", "userTextBox");
  await expectClosed(popup, editorId);

  // A dialog is not a drop-down: a press elsewhere, the window losing the focus and another selection leave it open.
  await grid.locator('.property[data-name="Lines"] button.property-editor').click();
  await expect(popup).toHaveAttribute("data-property", "Lines");
  await expect(popup).toHaveAttribute("data-shape", "dialog");
  await expect(popup).toHaveAttribute("data-moves", /\[\{/);
  await grid.locator('.property[data-name="Tag"] .property-name').click();
  await page.evaluate(() => window.dispatchEvent(new Event("blur")));
  await outline.locator('#outline .outline-node[data-id="okButton"] .outline-name').click();
  await expect(grid).toHaveAttribute("data-components", "okButton");
  await expect(popup).toBeVisible();
  await expect(popup).toHaveAttribute("data-property", "Lines");
  await popup.locator("canvas").focus();
  await page.keyboard.press("Escape");
  await expect(popup).toBeHidden();
});

test("an editor asked for is not shown when the selection left its component before the server answered, nor the first of two asked for; a double click leaves no editor behind", async ({ page, context }) => {
  await openLogin(page);
  await select(page, "okButton");
  const documentId = await page.locator("#frame").getAttribute("data-document-id");
  const url = new URL(server.url);
  url.search = `?view=properties&attach=${documentId}&host=vscode&status=host`;
  const panel = await context.newPage();
  // The view's socket goes through the test, which keeps back the answer to one property/openEditor until told.
  let hold = false;
  let asked: number | null = null;
  let held: { editorId: string; release(): void } | null = null;
  await panel.routeWebSocket(/\/ws/, (socket) => {
    const upstream = socket.connectToServer();
    socket.onMessage((message) => {
      if (hold && typeof message === "string" && message.includes('"property/openEditor"')) {
        asked = (JSON.parse(message) as { id: number }).id;
        hold = false;
      }

      upstream.send(message);
    });
    upstream.onMessage((message) => {
      if (asked !== null && typeof message === "string") {
        const answer = JSON.parse(message) as { id?: number; result?: { editorDocumentId: number } };
        if (answer.id === asked && answer.result) {
          asked = null;
          held = { editorId: String(answer.result.editorDocumentId), release: () => socket.send(message) };
          return;
        }
      }

      socket.send(message);
    });
  });
  await panel.goto(url.toString());
  const grid = panel.locator("#properties");
  const popup = panel.locator("#editor-popup");
  const button = grid.locator('.property[data-name="Text"] button.property-editor');
  const combo = page.locator("#properties select.properties-component");
  await expect(grid).toHaveAttribute("data-components", "okButton");

  // The selection goes to another component while the editor is on its way: it is closed, never shown.
  hold = true;
  await button.click();
  await expect.poll(() => held?.editorId ?? null).not.toBeNull();
  let waiting = held!;
  held = null;
  await combo.selectOption("userTextBox");
  await expect(grid).toHaveAttribute("data-components", "userTextBox");
  waiting.release();
  await expect.poll(() => server.log()).toContain(`Document ${waiting.editorId} closed.`);
  await expect(popup).toBeHidden();
  expect(await popup.getAttribute("data-document-id")).toBeNull();

  // Asked for twice before the first answer: the second waits for the first, which is closed when it comes and
  // never shown; then the second is asked for and shown. The server never has one drop-down open inside another.
  await combo.selectOption("okButton");
  await expect(grid).toHaveAttribute("data-components", "okButton");
  hold = true;
  await button.click();
  await expect.poll(() => held?.editorId ?? null).not.toBeNull();
  waiting = held!;
  held = null;
  const before = editorsOf("okButton", "Text").all.length;
  await button.click();
  await panel.waitForTimeout(300);
  await expect(popup).toBeHidden();
  expect(editorsOf("okButton", "Text").all).toHaveLength(before);
  waiting.release();
  await expect(popup).toHaveAttribute("data-property", "Text");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  const second = await popup.getAttribute("data-document-id");
  expect(second).not.toBe(waiting.editorId);
  const log = server.log();
  expect(log.indexOf(`Document ${waiting.editorId} closed.`)).toBeGreaterThan(-1);
  expect(log.indexOf(`Document ${waiting.editorId} closed.`)).toBeLessThan(log.indexOf(`Document ${second} opened:`));
  expect(editorsOf("okButton", "Text").open).toEqual([second]);
  await panel.keyboard.press("Escape");
  await expectClosed(popup, second);

  // A double click, as it comes: the drop-down ends open or closed (the second press may find it open, and
  // close it), and the server has that editor and no other.
  await button.dblclick();
  await panel.waitForTimeout(800);
  const shown = await popup.getAttribute("data-document-id");
  await expect.poll(() => editorsOf("okButton", "Text").open).toEqual(shown === null ? [] : [shown]);
  expect(await popup.isVisible()).toBe(shown !== null);
});

test("a tool window whose connection closes shows no editor the server no longer has; loaded again it starts with none", async ({ page, context }) => {
  await openLogin(page);
  await select(page, "okButton");
  const documentId = await page.locator("#frame").getAttribute("data-document-id");
  const url = new URL(server.url);
  url.search = `?view=properties&attach=${documentId}&host=vscode&status=host`;
  const panel = await context.newPage();
  // The view's socket goes through the test, which closes it as a server that went away does.
  let close: (() => void) | null = null;
  await panel.routeWebSocket(/\/ws/, (socket) => {
    socket.connectToServer();
    close = () => void socket.close({ code: 1011, reason: "closed by the test" });
  });
  await panel.goto(url.toString());
  await expect(panel.locator("#properties")).toHaveAttribute("data-components", "okButton");
  const popup = await openDropDown(panel);

  // The server does not answer either, so the page stays as it is (one whose server answers attaches again by
  // itself).
  const root = /^http:\/\/127\.0\.0\.1:\d+\/$/;
  await panel.route(root, (route) => (route.request().method() === "HEAD" ? route.abort() : route.continue()));
  close!();
  await expect(panel.locator("body")).toHaveAttribute("data-status", "closed");
  await expect(popup).toBeHidden();
  expect(await popup.getAttribute("data-document-id")).toBeNull();
  await panel.unroute(root);

  // The page loaded again (the host's restart, a restored view): a new session, and no popup of the last one.
  await panel.reload();
  await expect(panel.locator("#properties")).toHaveAttribute("data-components", "okButton");
  await expect(panel.locator("#editor-popup")).toBeHidden();
  expect(await panel.locator("#editor-popup").getAttribute("data-document-id")).toBeNull();
  // And its editors open and close as before.
  const again = await openDropDown(panel);
  await panel.keyboard.press("Escape");
  await expect(again).toBeHidden();
});

test("the grid's keyboard and selection: a category folded with the keyboard keeps the focus; a value's button shows on the selected row; the Events tab selects the row of the focus", async ({ page }) => {
  await openLogin(page);
  await select(page, "okButton");
  const grid = page.locator("#properties");

  // Enter and Space on a category's header fold and unfold it, and the header keeps the focus (the rows are made again).
  const category = grid.locator('.properties-category[data-category="Appearance"]');
  await category.focus();
  await page.keyboard.press("Enter");
  await expect(category).toHaveAttribute("aria-expanded", "false");
  await expect(category).toBeFocused();
  await expect(grid.locator('.property[data-name="BackColor"]')).toHaveCount(0);
  await page.keyboard.press("Space");
  await expect(category).toHaveAttribute("aria-expanded", "true");
  await expect(category).toBeFocused();
  await expect(grid.locator('.property[data-name="BackColor"]')).toHaveCount(1);

  // A value's button (the dots, the chevron) shows on the selected row only, as in Visual Studio's Properties window.
  const font = grid.locator('.property[data-name="Font"]');
  const backColor = grid.locator('.property[data-name="BackColor"]');
  await backColor.locator(".property-name").click();
  await expect(backColor).toHaveClass(/selected/);
  await expect(backColor.locator("button.property-editor")).toHaveCSS("opacity", "1");
  await expect(font.locator("button.property-editor")).toHaveCSS("opacity", "0");
  await font.locator(".property-name").click();
  await expect(font.locator("button.property-editor")).toHaveCSS("opacity", "1");
  await expect(backColor.locator("button.property-editor")).toHaveCSS("opacity", "0");

  // A list that has the keyboard shows it, and its row is the selected one.
  const flatStyle = grid.locator('.property[data-name="FlatStyle"]');
  await flatStyle.locator("select").focus();
  await expect(flatStyle).toHaveClass(/selected/);
  await page.keyboard.press("Tab");
  await page.keyboard.press("Shift+Tab");
  await expect(flatStyle.locator("select")).toBeFocused();
  await expect(flatStyle.locator("select")).toHaveCSS("outline-style", "solid");

  // The Events tab: the row whose list has the focus is the selected one, and the description is its.
  await grid.locator('button[data-tab="events"]').click();
  await expect(grid).toHaveAttribute("data-tab", "events");
  const click = grid.locator('.property.event[data-name="Click"]');
  await click.locator("select").focus();
  await expect(click).toHaveClass(/selected/);
  await expect(grid.locator(".properties-description strong")).toHaveText("Click");
  await grid.locator('button[data-tab="events"]').click();
  await expect(grid).toHaveAttribute("data-tab", "properties");
});

test("a tool window's page takes the IDE's theme and look from its start, before its session; Visual Studio's variant is remembered", async ({ page, context }) => {
  await openLogin(page);
  const documentId = await page.locator("#frame").getAttribute("data-document-id");
  const panel = await context.newPage();
  // Visual Studio's side of the page (WebView2): it answers viewReady at once, with a theme that is not the address's
  // and the colors of a Visual Studio 2022 (none of Shell); told to be silent, it answers nothing.
  interface Hosted {
    chrome: { webview?: unknown };
    asked: number;
    tell(message: unknown): void;
  }
  await panel.addInitScript(() => {
    const host = window as unknown as Hosted;
    const listeners: ((e: { data: unknown }) => void)[] = [];
    host.asked = 0;
    host.tell = (message) => listeners.forEach((l) => l({ data: message }));
    host.chrome = host.chrome ?? {};
    host.chrome.webview = {
      postMessage: (m: { type?: string }) => {
        if (m.type === "viewReady") {
          host.asked++;
          if (localStorage.getItem("test.silentHost") !== "1") {
            host.tell({ type: "theme", theme: "dark", colors: { "Environment.ToolWindowBackground": "#262627", "Environment.ToolWindowText": "#f1f1f1" }, font: { family: "Segoe UI", size: 12 } });
          }
        }
      },
      addEventListener: (_type: string, l: (e: { data: unknown }) => void) => listeners.push(l),
      removeEventListener: (_type: string, l: (e: { data: unknown }) => void) => listeners.splice(listeners.indexOf(l), 1),
    };
  });
  const url = new URL(server.url);
  url.search = `?view=toolbox&attach=${documentId}&host=vs&theme=light`;
  await panel.goto(url.toString());
  const root = panel.locator("html");
  const toolbox = panel.locator("#toolbox");
  await expect(toolbox.locator('button[data-item="System.Windows.Forms.Button"]')).toBeVisible();
  // The theme that came before the session is the one shown, with its colors and font; the page asked once.
  await expect(root).toHaveAttribute("data-theme", "dark");
  await expect(root).toHaveAttribute("data-host-variant", "classic");
  await expect(toolbox).toHaveCSS("background-color", "rgb(38, 38, 39)");
  await expect(toolbox).toHaveCSS("font-size", "12px");
  expect(await panel.evaluate(() => (window as unknown as Hosted).asked)).toBe(1);

  // The next page of this Visual Studio, not answered yet: 2022's look in the address's theme, never 2026's.
  await panel.evaluate(() => localStorage.setItem("test.silentHost", "1"));
  await panel.reload();
  await expect(toolbox.locator('button[data-item="System.Windows.Forms.Button"]')).toBeVisible();
  await expect(root).toHaveAttribute("data-theme", "light");
  await expect(root).toHaveAttribute("data-host-variant", "classic");
  await expect(toolbox).toHaveCSS("background-color", "rgb(245, 245, 245)");

  // A theme change later, from a Visual Studio 2026: followed, and the look is 2026's.
  await panel.evaluate(() => (window as unknown as Hosted).tell({ type: "theme", theme: "dark", colors: { "Shell.SolidBackgroundFillTertiary": "#282828", "Shell.TextFillPrimary": "#ffffff" } }));
  await expect(root).toHaveAttribute("data-theme", "dark");
  await expect(root).toHaveAttribute("data-host-variant", "fluent");
  await expect(toolbox).toHaveCSS("background-color", "rgb(40, 40, 40)");
  await panel.evaluate(() => localStorage.removeItem("test.silentHost"));
});

test("… on a list box's Items opens the string collection editor; OK writes the items", async ({ page }) => {
  await openLogin(page, "ListsForm");
  const grid = page.locator("#properties");
  await select(page, "fruitList", "ListsForm");
  await expect(grid).toHaveAttribute("data-components", "fruitList");
  await grid.locator('.property[data-name="Items"] button.property-editor').click();

  // The editor's dialog, streamed into the popup: its text box has the focus with the four lines.
  const popup = page.locator("#editor-popup");
  await expect(popup).toBeVisible();
  await expect(popup).toHaveAttribute("data-property", "Items");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  await page.keyboard.press("Control+End");
  for (let i = 0; i < 5; i++) {
    await page.keyboard.press("Backspace");
  }

  // OK, found by its name in winforms-nt's dialog.
  await clickPart(page, "ok");
  await expect(popup).toBeHidden();
  await expect(page.locator("#overlay")).toHaveAttribute("data-dirty", "true");
  const source = await save(page, "ListsForm");
  expect(source).toContain('"Cherry"});');
  expect(source).not.toContain('"Date"');
});

test("the toolbar's Visibility hides the controls whose Visible is false; Form theme draws the form with a theme", async ({ page }) => {
  await openLogin(page);
  const overlay = page.locator("#overlay");
  const grid = page.locator("#properties");
  await select(page, "cancelButton");
  const rect = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "cancelButton")!.rect;
  await grid.locator('.property[data-name="Visible"] select').selectOption("False");
  await expect(overlay).toHaveAttribute("data-dirty", "true");

  // Shown by default (the design-time shadow); Visibility hides it: a click there selects the form.
  const visibility = page.locator("#visibility-toggle");
  await expect(visibility).toHaveAttribute("aria-pressed", "true");
  await visibility.click();
  await expect(visibility).toHaveAttribute("aria-pressed", "false");
  const box = await designBox(page);
  await page.mouse.click(box.x + rect.x + rect.width / 2, box.y + rect.y + rect.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "LoginForm");
  await visibility.click();
  await expect(visibility).toHaveAttribute("aria-pressed", "true");
  await page.mouse.click(box.x + rect.x + rect.width / 2, box.y + rect.y + rect.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "cancelButton");

  // Form theme: winforms-nt's themes; a new frame is painted with the chosen one.
  const theme = page.locator("#form-theme-select");
  await expect(theme).toBeEnabled();
  await expect(theme.locator("option")).toContainText(["Default", "windows11-dark"]);
  const frame = page.locator("#frame");
  const before = Number(await frame.getAttribute("data-painted-seq"));
  await theme.selectOption("view.theme:windows11-dark");
  await expect(theme).toHaveAttribute("data-theme", "view.theme:windows11-dark");
  await expect.poll(async () => Number(await frame.getAttribute("data-painted-seq"))).toBeGreaterThan(before);
  await theme.selectOption("view.theme:system");
  await expect(theme).toHaveAttribute("data-theme", "view.theme:system");
});

test("a DataGridView column is added with the Columns editor", async ({ page }) => {
  await openLogin(page, "AboutForm");
  const overlay = page.locator("#overlay");
  const root = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "AboutForm")!.rect;
  const box = await designBox(page);

  // A grid from the toolbox, dragged over the bottom-left of the form.
  await page.locator('#toolbox button[data-item="System.Windows.Forms.DataGridView"]').click();
  await page.mouse.move(box.x + root.x + 20, box.y + root.y + root.height - 90);
  await page.mouse.down();
  await page.mouse.move(box.x + root.x + 220, box.y + root.y + root.height - 10, { steps: 5 });
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-selection", "dataGridView1");

  // "…" on Columns: the column editor's dialog; Add (a text box column), then OK.
  await page.locator('#properties .property[data-name="Columns"] button.property-editor').click();
  const popup = page.locator("#editor-popup");
  await expect(popup).toHaveAttribute("data-property", "Columns");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  await clickPart(page, "add");
  await clickPart(page, "ok");
  await expect(popup).toBeHidden();
  const source = await save(page, "AboutForm");
  expect(source).toContain("this.Column1 = new System.Windows.Forms.DataGridViewTextBoxColumn();");
  expect(source).toContain("this.dataGridView1.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] {");
});

test("… on a button's Image opens Select Resource; a project resource by name is written as Properties.Resources", async ({ page }) => {
  await openLogin(page, "ImageForm");
  await select(page, "plainButton", "ImageForm");
  await page.locator('#properties .property[data-name="Image"] button.property-editor').click();
  const popup = page.locator("#editor-popup");
  await expect(popup).toHaveAttribute("data-property", "Image");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);

  // The dialog's client area is 520 x 392: "logo" is the first name of the project's list (32, 128), OK at (352, 356).
  const canvas = (await popup.locator("canvas").boundingBox())!;
  const left = Math.floor((Math.round(canvas.width) - 520) / 2);
  const top = Math.round(canvas.height) - 392 - left;
  await page.mouse.click(canvas.x + left + 60, canvas.y + top + 136);
  await page.mouse.click(canvas.x + left + 389, canvas.y + top + 369);
  await expect(popup).toBeHidden();
  const source = await save(page, "ImageForm");
  expect(source).toContain("this.plainButton.Image = global::Corpus.Properties.Resources.logo;");
});

test("DataSource and DisplayMember are picked from drop-down trees (data binding DB.2)", async ({ page }) => {
  await openLogin(page, "BindingForm");
  await select(page, "customerComboBox", "BindingForm");
  const popup = page.locator("#editor-popup");

  // DisplayMember: the source's properties: (none), Id, Name, Balance...
  await page.locator('#properties .property[data-name="DisplayMember"] button.property-editor').click();
  await expect(popup).toHaveAttribute("data-property", "DisplayMember");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  await expect(popup.locator("canvas")).toBeFocused(); // keys go to the drop-down once it has the focus
  for (const key of ["Home", "ArrowDown", "ArrowDown", "ArrowDown", "Enter"]) {
    await page.keyboard.press(key);
  }
  await expect(popup).toBeHidden();
  await expect(page.locator('#properties .property[data-name="DisplayMember"] input')).toHaveValue("Balance");

  // DataSource: a project type adds a BindingSource on it.
  await page.locator('#properties .property[data-name="DataSource"] button.property-editor').click();
  await expect(popup).toHaveAttribute("data-property", "DataSource");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  await expect(popup.locator("canvas")).toBeFocused(); // keys go to the drop-down once it has the focus
  // (none), BindingForm List Instances, customerBindingSource, Project Data Sources, Corpus, Customer.
  for (const key of ["Home", "ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown", "Enter"]) {
    await page.keyboard.press(key);
  }
  await expect(popup).toBeHidden();
  const source = await save(page, "BindingForm");
  expect(source).toContain("this.customerComboBox.DisplayMember = \"Balance\";");
  expect(source).toContain("this.customerBindingSource1.DataSource = typeof(Corpus.Customer);");
  expect(source).toContain("this.customerComboBox.DataSource = this.customerBindingSource1;");
});

test("ImageIndex opens a list of the related image list's images; a click on the second writes its index", async ({ page }) => {
  await openLogin(page, "ImageIndexForm");
  const grid = page.locator("#properties");
  await grid.locator("select.properties-component").selectOption("saveButton");
  await expect(grid).toHaveAttribute("data-components", "saveButton");
  const row = grid.locator('.property[data-name="ImageIndex"]');
  await expect(row.locator('button.property-editor[data-kind="dropDown"]')).toBeVisible();

  // The list: the images by index (rows 20 high, the image in a small box), then "(none)".
  const popup = page.locator("#editor-popup");
  await row.locator("button.property-editor").click();
  await expect(popup).toHaveAttribute("data-property", "ImageIndex");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  const canvas = (await popup.locator("canvas").boundingBox())!;

  // As the usual drop-down of a value: under the value cell from its left edge, and at least as wide.
  const column = (await row.locator(".property-value").boundingBox())!;
  expect(canvas.width).toBeGreaterThanOrEqual(Math.floor(column.width));
  const outer = (await popup.boundingBox())!;
  expect(Math.abs(outer.x - Math.min(column.x, page.viewportSize()!.width - 4 - outer.width))).toBeLessThanOrEqual(1);
  const picture = process.env["POPUP_SCREENSHOT"];
  if (picture) {
    await page.screenshot({ path: picture.replace(/\.png$/, "-image-picker.png") });
  }

  await page.mouse.click(canvas.x + 60, canvas.y + 30);
  await expect(popup).toBeHidden();

  // The value is the index, painted as its image.
  await expect(row.locator("img.property-paint")).toHaveAttribute("src", /^data:image\/png;base64,/);
  const source = await save(page, "ImageIndexForm");
  expect(source).toContain("this.saveButton.ImageIndex = 1;");
});

test("(DataBindings) shows a control's bindings, and its picker changes one (data binding DB.3)", async ({ page }) => {
  await openLogin(page, "BindingForm");
  await select(page, "nameTextBox", "BindingForm");
  const grid = page.locator("#properties");
  await expect(grid.locator('.property[data-name="DataBindings"] .property-label')).toHaveText("(DataBindings)");
  await grid.locator('.property[data-name="DataBindings"] .property-expand').click();
  const text = grid.locator('.property[data-name="DataBindings.Text"]');
  await expect(text.locator(".property-value")).toContainText("customerBindingSource - Name");

  // The picker: (none), BindingForm List Instances, customerBindingSource, Id, Name, Balance.
  await text.locator("button.property-editor").click();
  const popup = page.locator("#editor-popup");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  await expect(popup.locator("canvas")).toBeFocused();
  for (const key of ["Home", "ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown", "Enter"]) {
    await page.keyboard.press(key);
  }
  await expect(popup).toBeHidden();
  await expect(grid.locator('.property[data-name="DataBindings.Text"] .property-value')).toContainText("customerBindingSource - Balance");
  const source = await save(page, "BindingForm");
  expect(source).toContain('this.nameTextBox.DataBindings.Add(new System.Windows.Forms.Binding("Text", this.customerBindingSource, "Balance", true));');
});

test("the grid marks localizable, data-bound and changed properties; double-click and the context menu reset", async ({ page }) => {
  await openLogin(page, "BindingForm");
  await select(page, "nameTextBox", "BindingForm");
  const grid = page.locator("#properties");
  const text = grid.locator('.property[data-name="Text"]');
  await expect(text.locator('.property-flag[data-flag="localizable"]')).toBeVisible();
  await expect(text.locator('.property-flag[data-flag="bound"]')).toHaveAttribute("title", /^Data bound to customerBindingSource - (Name|Balance)$/); // an earlier test rebinds it to Balance

  // Size is changed: its reset icon resets it on a double click.
  const size = grid.locator('.property[data-name="Size"]');
  await size.locator('.property-flag[data-flag="reset"]').dblclick();
  await expect(grid.locator('.property[data-name="Size"] .property-flag[data-flag="reset"]')).toHaveCount(0);

  // The context menu: Reset (disabled at the default), Description (checked; it hides the pane).
  await grid.locator('.property[data-name="Size"] .property-name').click({ button: "right" });
  const menu = page.locator(".property-menu");
  await expect(menu.locator('[data-action="reset"]')).toBeDisabled();
  await expect(menu.locator('[data-action="description"]')).toHaveAttribute("aria-checked", "true");
  await menu.locator('[data-action="description"]').click();
  await expect(menu).toHaveCount(0);
  await expect(grid.locator(".properties-description")).toBeHidden();

  await grid.locator('.property[data-name="Location"] .property-name').click({ button: "right" });
  await menu.locator('[data-action="reset"]').click();
  // Location goes back to (0, 0); like Visual Studio, the designer always writes a control's Location.
  await expect(grid.locator('.property[data-name="Location"] input').first()).toHaveValue("0, 0");
  const source = await save(page, "BindingForm");
  expect(source).not.toContain("this.nameTextBox.Size =");
  expect(source).toContain("this.nameTextBox.Location = new System.Drawing.Point(0, 0);");
});

test("the component combo's list has a filter box; the grid shows the selected component's verbs", async ({ page }) => {
  await openLogin(page, "SettingsForm");
  const grid = page.locator("#properties");
  const combo = grid.locator("select.properties-component");
  await combo.focus();
  await page.keyboard.type("tab");
  const list = page.locator(".select-popup");
  await expect(list.locator(".select-search")).toHaveValue("tab");
  await page.keyboard.type("Control1");
  await expect(list.locator(".select-item:not([hidden])")).toHaveCount(1);
  await page.keyboard.press("Enter");
  await expect(page.locator("#overlay")).toHaveAttribute("data-selection", "tabControl1");

  // A tab control's verbs (its smart tag's methods) under the grid: Add Tab adds a page.
  const verbs = grid.locator(".properties-verbs");
  await expect(verbs.getByRole("button", { name: "Add Tab" })).toBeVisible();
  await verbs.getByRole("button", { name: "Add Tab" }).click();
  await expect.poll(async () => (await page.locator("#overlay").getAttribute("data-selection")) ?? "").toMatch(/tabControl1|tabPage/);
});


test("the grid does what the usual does: Commands in the context menu, F4, a double click opening a dialog, drop-downs under the value", async ({ page }) => {
  await openLogin(page, "SettingsForm");
  const grid = page.locator("#properties");
  await grid.locator("select.properties-component").selectOption("tabControl1");
  await expect(page.locator("#overlay")).toHaveAttribute("data-selection", "tabControl1");
  const verbs = grid.locator(".properties-verbs");
  await expect(verbs).toBeVisible();

  // Commands: unchecked, the verbs pane goes; checked again, it comes back.
  await grid.locator('.property[data-name="Dock"] .property-name').click({ button: "right" });
  const menu = page.locator(".property-menu");
  await expect(menu.locator('[data-action="commands"]')).toHaveAttribute("aria-checked", "true");
  await menu.locator('[data-action="commands"]').click();
  await expect(verbs).toBeHidden();
  await grid.locator('.property[data-name="Dock"] .property-name').click({ button: "right" });
  await expect(menu.locator('[data-action="commands"]')).toHaveAttribute("aria-checked", "false");
  await menu.locator('[data-action="commands"]').click();
  await expect(verbs).toBeVisible();

  // F4 in a value opens its drop-down, under the value cell, from its left edge and as wide; Escape closes it.
  await grid.locator("select.properties-component").selectOption("closeButton");
  await expect(page.locator("#overlay")).toHaveAttribute("data-selection", "closeButton");
  const anchor = grid.locator('.property[data-name="Anchor"]');
  await anchor.locator("input").first().focus();
  await page.keyboard.press("F4");
  const popup = page.locator('.layout-popup[data-property="Anchor"]');
  await expect(popup).toBeVisible();
  const cell = (await anchor.locator(".property-value").boundingBox())!;
  const box = (await popup.boundingBox())!;
  // From the cell's left edge; moved left only as far as the window's edge needs (the page keeps a popup 4 px inside).
  // It is wider than the cell: past the window's right edge, it moves left to end 4 px inside it.
  expect(box.x).toBeLessThanOrEqual(cell.x + 2);
  expect(box.x + box.width).toBeLessThanOrEqual(page.viewportSize()!.width - 3);
  expect(box.width).toBeGreaterThanOrEqual(cell.width - 2);
  await expect(popup.locator('button[aria-pressed="true"]').first()).toBeFocused();
  await page.keyboard.press("Escape");
  await expect(popup).toHaveCount(0);

  // A double click on Font's name opens its editor, the font editor (it has no standard values to cycle).
  await grid.locator('.property[data-name="Font"] .property-name .property-label').dblclick();
  await expect(page.locator(".font-editor")).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(page.locator(".font-editor")).toHaveCount(0);

  // The split above the description: dragged up, the description is taller.
  const description = grid.locator(".properties-description");
  const splitter = grid.locator(".properties-pane-splitter");
  const tall = (await description.boundingBox())!.height;
  const split = (await splitter.boundingBox())!;
  await page.mouse.move(split.x + split.width / 2, split.y + split.height / 2);
  await page.mouse.down();
  await page.mouse.move(split.x + split.width / 2, split.y + split.height / 2 - 40, { steps: 4 });
  await page.mouse.up();
  await expect.poll(async () => (await description.boundingBox())!.height).toBeGreaterThan(tall + 30);

  // Several controls selected: a value's editor is offered for all of them (Anchor), an image's is not.
  // Select All also takes the tab pages, which have no Anchor: select two siblings, tabControl1 and a
  // Control+click on closeButton.
  const overlay = page.locator("#overlay");
  await grid.locator("select.properties-component").selectOption("closeButton");
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"closeButton:border"/);
  const close = (JSON.parse((await overlay.getAttribute("data-glyphs")) ?? "[]") as { kind: string; componentId: string; rect: { x: number; y: number; width: number; height: number } }[])
    .find((g) => g.kind === "selectionBorder" && g.componentId === "closeButton")!.rect;
  await grid.locator("select.properties-component").selectOption("tabControl1");
  await expect(overlay).toHaveAttribute("data-selection", "tabControl1");
  const surface = await designBox(page);
  await page.keyboard.down("Control");
  await page.mouse.click(surface.x + close.x + close.width / 2, surface.y + close.y + close.height / 2);
  await page.keyboard.up("Control");
  await expect(overlay).toHaveAttribute("data-selection", /tabControl1.*closeButton|closeButton.*tabControl1/);
  await expect(grid.locator('.property[data-name="Anchor"] button.property-editor')).toBeVisible();

  // The search box: the rows whose name has the text; Escape shows them all again.
  await grid.locator("select.properties-component").selectOption("closeButton");
  const search = grid.locator("input.properties-search");
  await search.fill("color");
  await expect(grid.locator('.property[data-name="BackColor"]')).toBeVisible();
  await expect(grid.locator('.property[data-name="ForeColor"]')).toBeVisible();
  await expect(grid.locator('.property[data-name="Text"]')).toHaveCount(0);
  await search.press("Escape");
  await expect(search).toHaveValue("");
  await expect(grid.locator('.property[data-name="Text"]')).toBeVisible();

  // Property Pages: off for a button, which has none.
  await expect(grid.locator('button[data-action="pages"]')).toBeDisabled();

  // The keyboard, as a property grid: Down from a value's field goes to the next row; + and - open and close an
  // expandable row (Font); a double click on Font's value opens its editor.
  await grid.locator('button[data-order="alphabetical"]').click();
  const rows = grid.locator(".property");
  const textRow = grid.locator('.property[data-name="Text"]');
  await textRow.locator("input").first().focus();
  const before = await rows.evaluateAll((all) => all.findIndex((r) => r.contains(document.activeElement)));
  await page.keyboard.press("ArrowDown");
  expect(await rows.evaluateAll((all) => all.findIndex((r) => r.contains(document.activeElement)))).toBe(before + 1);
  const font = grid.locator('.property[data-name="Font"]');
  await font.locator(".property-name .property-label").click();
  await page.keyboard.press("+");
  await expect(grid.locator('.property[data-name="Font.Size"]')).toBeVisible();
  await page.keyboard.press("-");
  await expect(grid.locator('.property[data-name="Font.Size"]')).toHaveCount(0);
  await font.locator(".property-value").dblclick({ position: { x: 4, y: 4 } });
  await expect(page.locator(".font-editor")).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(page.locator(".font-editor")).toHaveCount(0);
});

test("a Color property opens the designers' color picker: web, system and custom colors written as code, Escape puts back what it had", async ({ page }) => {
  await openLogin(page);
  await select(page, "okButton");
  const grid = page.locator("#properties");
  const row = grid.locator('.property[data-name="BackColor"]');
  await row.locator("button.property-editor").click();
  const picker = page.locator(".cp-popup");
  await expect(picker).toBeVisible();
  await expect(page.locator("#editor-popup")).toBeHidden();
  await expect(picker.locator(".cp-tab")).toHaveText(["Swatches", "Web", "System", "Custom"]);
  // The button's Control opens on the System tab, with it chosen; under the value, in the window.
  await expect(picker).toHaveAttribute("data-tab", "system");
  await expect(picker.locator('.cp-row[aria-selected="true"]')).toHaveAttribute("data-text", "Control");
  const rowBox = (await row.boundingBox())!;
  const box = (await picker.boundingBox())!;
  expect(Math.abs(box.y - (rowBox.y + rowBox.height))).toBeLessThanOrEqual(4);

  // A web color, a system color and a custom one, each written at once; the picker stays open as the grid redraws.
  await picker.locator('.cp-tab[data-tab="web"]').click();
  await picker.locator(".cp-search").fill("tomat");
  await picker.locator('.cp-row[data-text="Tomato"]').click();
  await expect(row.locator("input")).toHaveValue("Tomato");
  await expect(picker).toBeVisible();
  expect(await save(page)).toContain("this.okButton.BackColor = System.Drawing.Color.Tomato;");
  await picker.locator('.cp-tab[data-tab="system"]').click();
  await picker.locator('.cp-row[data-text="Highlight"]').click();
  expect(await save(page)).toContain("this.okButton.BackColor = System.Drawing.SystemColors.Highlight;");
  await picker.locator(".cp-hex-input").fill("80FF8000");
  await picker.locator(".cp-hex-input").press("Enter");
  await expect(row.locator("input")).toHaveValue("128, 255, 128, 0");
  expect(await save(page)).toContain("this.okButton.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(128)))), ((int)(((byte)(255)))), ((int)(((byte)(128)))), ((int)(((byte)(0)))));");

  // Escape puts back what the property had: at its default, it is reset, and the code sets it no more.
  await picker.locator(".cp-hex-input").press("Escape");
  await expect(picker).toBeHidden();
  await expect(row.locator("input")).toHaveValue("Control");
  expect(await save(page)).not.toContain("this.okButton.BackColor");

  // A press outside closes it, keeping the pick; so does another selection.
  await row.locator("button.property-editor").click();
  await picker.locator('.cp-tab[data-tab="web"]').click();
  await picker.locator('.cp-row[data-text="Gold"]').click();
  await grid.locator('.property[data-name="Text"] .property-name').click();
  await expect(picker).toBeHidden();
  expect(await save(page)).toContain("this.okButton.BackColor = System.Drawing.Color.Gold;");
  await row.locator("button.property-editor").click();
  await expect(picker).toBeVisible();
  await page.locator("#properties select.properties-component").selectOption("userTextBox");
  await expect(picker).toBeHidden();
});

test("a sub-property has the editor of its type, as in a property grid", async ({ page }) => {
  await openLogin(page);
  await select(page, "okButton");
  const grid = page.locator("#properties");
  await expect(grid).toHaveAttribute("data-components", "okButton");
  await grid.locator('.property[data-name="FlatAppearance"] .property-expand').click();
  const border = grid.locator('.property[data-name="FlatAppearance.BorderColor"]');
  await border.locator('button.property-editor[data-kind="dropDown"]').click();
  // A Color: the color picker, which sets the sub-property by its path.
  const picker = page.locator(".cp-popup");
  await expect(picker).toBeVisible();
  await picker.locator('.cp-tab[data-tab="web"]').click();
  await picker.locator('.cp-row[data-text="Navy"]').click();
  expect(await save(page)).toContain("this.okButton.FlatAppearance.BorderColor = System.Drawing.Color.Navy;");
  await border.locator('button.property-editor[data-kind="dropDown"]').click();
  await expect(picker).toBeHidden();

  // Set by its text: its own statement.
  const input = border.locator("input").first();
  await input.fill("Red");
  await input.press("Enter");
  expect(await save(page)).toContain("this.okButton.FlatAppearance.BorderColor = System.Drawing.Color.Red;");
});

test("a class built in a loop of its constructor opens as it runs, read-only, the banner saying why", async ({ page }) => {
  await openLogin(page, "LoopForm");
  const banner = page.locator("#readonly-banner");
  await expect(banner).toBeVisible();
  await expect(banner.locator(".readonly-reason")).toContainText("InitializeComponent");
  await expect(page.locator("#properties")).toHaveAttribute("data-components", "LoopForm");
});

test("a form built statement by statement in its constructor is edited in place", async ({ page }) => {
  await openLogin(page, "CodeFirstForm");
  await expect(page.locator("#readonly-banner")).toBeHidden();
  await expect(page.locator("#properties")).toHaveAttribute("data-components", "CodeFirstForm");
});

test("Font opens the font editor the NT designers share; each change is written as the font's code, Escape puts back the font it opened with", async ({ page }) => {
  await openLogin(page, "TimerForm");
  await select(page, "countdownLabel", "TimerForm");
  const grid = page.locator("#properties");
  const font = grid.locator('.property[data-name="Font"]');
  // winforms-nt's stock FontEditor is the font editor (a drop-down here), not the classic Font dialog.
  const button = font.locator("button.property-editor");
  await expect(button).toHaveAttribute("data-web-editor", "font");
  await expect(button).toHaveAttribute("data-kind", "dropDown");
  await button.click();
  const editor = page.locator(".font-editor");
  await expect(editor).toBeVisible();
  await expect(page.locator("#editor-popup")).toBeHidden();
  await expect(editor.locator(".font-summary")).toContainText("Segoe UI · 14.25 pt");
  await expect(editor.locator(".font-unit")).toHaveText("pt");
  // A preview text of several lines keeps them, in a higher box.
  await editor.locator(".font-preview").fill("Made to\nbe read");
  await expect(editor.locator(".font-preview")).toHaveValue("Made to\nbe read");
  await expect(editor.locator(".font-preview-box")).toHaveClass(/font-preview-lines/);
  // The machine's families (the Name part's list), each drawn in its own font.
  const families = await editor.locator(".font-family").evaluateAll((rows) => rows.map((r) => (r as HTMLElement).dataset["family"]!));
  expect(families.length).toBeGreaterThan(1);
  const family = families.find((f) => f !== "Segoe UI")!;
  await editor.locator(".font-search").fill(family);
  await editor.locator(".font-search").press("Enter");
  await editor.locator(".font-size-chip", { hasText: /^12$/ }).click();
  await editor.locator(".font-toggle-bold").click();
  await editor.locator(".font-toggle-italic").click();
  await expect(editor.locator(".font-summary")).toContainText(`${family} · 12 pt · Bold · Italic`);
  // It stays open while the grid redraws; its button closes it.
  await expect(font.locator(".property-value input").first()).toHaveValue(new RegExp(`^${family}, 12pt, style=Bold, Italic$`));
  await font.locator("button.property-editor").click();
  await expect(editor).toHaveCount(0);
  let source = await save(page, "TimerForm");
  expect(source).toContain(`this.countdownLabel.Font = new System.Drawing.Font("${family}", 12F, ((System.Drawing.FontStyle)((System.Drawing.FontStyle.Bold | System.Drawing.FontStyle.Italic))), System.Drawing.GraphicsUnit.Point, ((byte)(0)));`);

  // Escape puts back the font it opened with.
  await font.locator("button.property-editor").click();
  await page.locator(".font-editor .font-toggle-underline").click();
  await page.locator(".font-editor .font-size-chip", { hasText: /^24$/ }).click();
  await page.keyboard.press("Escape");
  await expect(page.locator(".font-editor")).toHaveCount(0);
  await expect(font.locator(".property-value input").first()).toHaveValue(new RegExp(`^${family}, 12pt, style=Bold, Italic$`));
  source = await save(page, "TimerForm");
  expect(source).toContain(`this.countdownLabel.Font = new System.Drawing.Font("${family}", 12F, ((System.Drawing.FontStyle)((System.Drawing.FontStyle.Bold | System.Drawing.FontStyle.Italic))), System.Drawing.GraphicsUnit.Point, ((byte)(0)));`);
});

test("the font editor sets the weight, letter spacing and line height, and unsets them", async ({ page }) => {
  await openLogin(page, "ColorsForm");
  await select(page, "titleLabel", "ColorsForm");
  const row = page.locator('#properties .property[data-name="Font"]');
  await row.locator("button.property-editor").click();
  const editor = page.locator(".font-editor");
  const weight = editor.locator(".font-set-weight");
  const spacing = editor.locator('.font-setting-box[data-setting="letterSpacing"]');
  const line = editor.locator('.font-setting-box[data-setting="lineHeight"]');
  await expect(weight).toHaveValue("0");
  await expect(spacing).toHaveValue("");
  await expect(spacing).toHaveAttribute("placeholder", "Default");
  await expect(line).toHaveValue("");

  // The weight's list is the page's own: choosing in it leaves the editor open.
  await weight.click();
  await page.locator(".select-popup .select-item", { hasText: "600 SemiBold" }).click();
  await editor.getByRole("button", { name: "More letter spacing" }).click();
  await editor.getByRole("button", { name: "More letter spacing" }).click();
  await line.fill("1.5");
  await line.press("Enter");
  await expect(editor.locator(".font-summary")).toHaveText("Segoe UI · 14.25 pt · SemiBold · Spacing 0.5 · Line 1.5");
  await expect(row.locator(".property-value input").first()).toHaveValue("Segoe UI, 14.25pt, weight=600, letterSpacing=0.5, lineHeight=1.5");
  let source = await save(page, "ColorsForm");
  expect(source).toContain('this.titleLabel.Font = new System.Drawing.Font("Segoe UI", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)), false, 600, 0.5F, 1.5F);');

  // A line height that is none is refused; Bold takes the weight over; an empty box is Default again.
  await line.fill("-1");
  await line.press("Enter");
  await expect(line).toHaveValue("1.5");
  await editor.locator(".font-toggle-bold").click();
  await expect(weight).toHaveValue("0");
  await line.fill("");
  await line.press("Enter");
  await spacing.fill("0");
  await spacing.press("Enter");
  await expect(row.locator(".property-value input").first()).toHaveValue("Segoe UI, 14.25pt, style=Bold");
  source = await save(page, "ColorsForm");
  expect(source).toContain('this.titleLabel.Font = new System.Drawing.Font("Segoe UI", 14.25F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));');
});

test("the Layout block edits Location, Size, AutoSize, Dock, Anchor, Margin and Padding in place; Show all lists their rows too", async ({ page }) => {
  await openLogin(page);
  await select(page, "okButton");
  const grid = page.locator("#properties");
  const showAll = grid.locator('button[data-toggle="showAll"]');
  // Show all off (this file turns it on): the block opens the Layout category and its rows are not listed.
  await showAll.click();
  await expect(showAll).toHaveAttribute("aria-pressed", "false");
  const block = grid.locator(".layout-block");
  await expect(block).toBeVisible();
  for (const name of ["Location", "Size", "AutoSize", "Dock", "Anchor", "Margin", "Padding"]) {
    await expect(grid.locator(`.property[data-name="${name}"]`)).toHaveCount(0);
  }

  await expect(grid.locator('.property[data-name="MaximumSize"]')).toHaveCount(1);
  await expect(block.locator('[data-part="Location.X"]')).toHaveValue("164");
  await expect(block.locator('[data-part="Size.Height"]')).toHaveValue("23");
  // Anchor as an earlier test left it: Bottom and Right on, Left off.
  await expect(block.locator(".layout-anchor-value")).toHaveText(/Bottom, Right$/);
  const anchored = (await block.locator(".layout-anchor-value").textContent())!;
  await expect(block.locator('button[data-dock="None"]')).toHaveAttribute("aria-pressed", "true");

  // A number: Enter writes it, Up steps it; the box keeps the focus as the grid redraws.
  const x = block.locator('[data-part="Location.X"]');
  await x.fill("150");
  await x.press("Enter");
  await expect(x).toBeFocused();
  await x.press("ArrowUp");
  await expect(page.locator("#overlay")).toHaveAttribute("data-dirty", "true");
  expect(await save(page)).toContain("this.okButton.Location = new System.Drawing.Point(151, 104);");

  // Margin: one side writes all four while "same on all sides" is on (all equal), one side alone when it is off.
  const left = block.locator('[data-part="Margin.Left"]');
  await left.fill("6");
  await left.press("Enter");
  await expect(block.locator('[data-part="Margin.Bottom"]')).toHaveValue("6");
  expect(await save(page)).toContain("this.okButton.Margin = new System.Windows.Forms.Padding(6);");
  // Tab writes it too, and every side shows it, the one tabbed into as well.
  await block.locator('[data-part="Margin.Top"]').fill("8");
  await block.locator('[data-part="Margin.Top"]').press("Tab");
  for (const side of ["Left", "Top", "Right", "Bottom"]) {
    await expect(block.locator(`[data-part="Margin.${side}"]`)).toHaveValue("8");
  }

  expect(await save(page)).toContain("this.okButton.Margin = new System.Windows.Forms.Padding(8);");
  await block.locator('input[data-name="Padding.linked"]').uncheck();
  const top = block.locator('[data-part="Padding.Top"]');
  await top.fill("4");
  await top.press("Enter");
  await expect(block.locator('[data-part="Padding.Left"]')).toHaveValue("0");
  expect(await save(page)).toContain("this.okButton.Padding = new System.Windows.Forms.Padding(0, 4, 0, 0);");

  // Anchor's bars turn its sides on and off; Dock set, Anchor does not apply and its bars are off.
  await block.locator('.layout-anchor-bar[data-side="Left"]').click();
  await expect(block.locator(".layout-anchor-value")).toHaveText(anchored.replace("Bottom, Right", "Bottom, Left, Right"));
  await block.locator('button[data-dock="Fill"]').click();
  await expect(block.locator('button[data-dock="Fill"]')).toHaveAttribute("aria-pressed", "true");
  await expect(block.locator('.layout-anchor-bar[data-side="Top"]')).toBeDisabled();
  expect(await save(page)).toContain("this.okButton.Dock = System.Windows.Forms.DockStyle.Fill;");
  // Undone, the button is back where it was (Fill had moved and sized it), with Dock None and Anchor in force.
  await page.keyboard.press("Control+z");
  await expect(block.locator('button[data-dock="None"]')).toHaveAttribute("aria-pressed", "true");
  await expect(block.locator('.layout-anchor-bar[data-side="Top"]')).toBeEnabled();
  await expect(block.locator('[data-part="Location.X"]')).toHaveValue("151");
  expect(await save(page)).not.toContain("DockStyle.Fill");

  // Show all: the rows come back under the block, with the values the block wrote.
  await showAll.click();
  await expect(grid.locator('.property[data-name="Location"] input').first()).toHaveValue("151, 104");
  await expect(block).toBeVisible();
  // Searching lists the rows and hides the block; Alphabetical has no block.
  await showAll.click();
  await grid.locator("input.properties-search").fill("Margin");
  await expect(grid.locator('.property[data-name="Margin"]')).toHaveCount(1);
  await expect(block).toHaveCount(0);
  await grid.locator("input.properties-search").fill("");
  await grid.locator('button[data-order="alphabetical"]').click();
  await expect(block).toHaveCount(0);
  await expect(grid.locator('.property[data-name="Dock"]')).toHaveCount(1);
  await grid.locator('button[data-order="categorized"]').click();
  await showAll.click();
});

test("Anchor, Dock and TextAlign open the page's drop-downs: presets, labelled regions and the nine alignments", async ({ page }) => {
  await openLogin(page);
  const grid = page.locator("#properties");
  await grid.locator("select.properties-component").selectOption("okButton");
  await expect(grid).toHaveAttribute("data-components", "okButton");
  const open = async (name: string) => {
    const button = grid.locator(`.property[data-name="${name}"] button.property-editor`);
    await expect(button).toHaveAttribute("data-web-editor", /anchor|dock|alignment/);
    // The row selected first: a row at the end of the list moves as the description under it changes for the row
    // pressed.
    await grid.locator(`.property[data-name="${name}"] .property-name`).click();
    await button.click();
    const popup = page.locator(`.layout-popup[data-property="${name}"]`);
    await expect(popup).toBeVisible();
    return popup;
  };

  // Anchor: a preset sets the sides and the drop-down stays; a press elsewhere closes it.
  let popup = await open("Anchor");
  await popup.locator('.layout-preset[data-value="Top, Left, Right"]').click();
  await expect(popup.locator('.layout-preset[data-value="Top, Left, Right"]')).toHaveAttribute("aria-pressed", "true");
  await expect(popup.locator('button[data-side="Right"]')).toHaveAttribute("aria-pressed", "true");
  await expect(popup.locator('button[data-side="Bottom"]')).toHaveAttribute("aria-pressed", "false");
  await expect(grid.locator('.property[data-name="Anchor"] input').first()).toHaveValue("Top, Left, Right");
  // None turns every side off.
  await popup.locator('.layout-preset[data-value="None"]').click();
  await expect(popup.locator('button[aria-pressed="true"].layout-anchor-bar')).toHaveCount(0);
  await expect(grid.locator('.property[data-name="Anchor"] input').first()).toHaveValue("None");
  await popup.locator('.layout-preset[data-value="Top, Left, Right"]').click();
  await expect(grid.locator('.property[data-name="Anchor"] input').first()).toHaveValue("Top, Left, Right");
  await grid.locator('.property[data-name="Tag"] .property-name').click();
  await expect(popup).toHaveCount(0);

  // Dock: a region picks and closes; Escape closes without a change.
  popup = await open("Dock");
  await expect(popup.locator('button[data-dock="None"]')).toHaveAttribute("aria-pressed", "true");
  await popup.locator('button[data-dock="Bottom"]').click();
  await expect(popup).toHaveCount(0);
  await expect(grid.locator('.property[data-name="Dock"] input, .property[data-name="Dock"] select').first()).toHaveValue("Bottom");
  popup = await open("Dock");
  await page.keyboard.press("Escape");
  await expect(popup).toHaveCount(0);
  await expect(grid.locator('.property[data-name="Dock"] button.property-editor')).toBeFocused();

  // TextAlign: nine cells, the value's pressed; a pick writes it.
  popup = await open("TextAlign");
  await expect(popup.locator(".layout-alignment")).toHaveCount(9);
  await expect(popup.locator('.layout-alignment[data-align="MiddleCenter"]')).toHaveAttribute("aria-pressed", "true");
  await popup.locator('.layout-alignment[data-align="MiddleRight"]').click();
  await expect(popup).toHaveCount(0);
  const source = await save(page);
  expect(source).toContain("this.okButton.TextAlign = System.Drawing.ContentAlignment.MiddleRight;");
  expect(source).toContain("this.okButton.Dock = System.Windows.Forms.DockStyle.Bottom;");
  expect(source).toContain("System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left");
});

test("the description keeps its height from row to row: a row at the end of a scrolled list stays under the press that selects it", async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 720 });
  await openLogin(page);
  const grid = page.locator("#properties");
  await grid.locator("select.properties-component").selectOption("okButton");
  await expect(grid).toHaveAttribute("data-components", "okButton");
  const description = grid.locator(".properties-description");
  // A long description (Anchor's), then the list scrolled to its end.
  await grid.locator('.property[data-name="Anchor"] .property-name').click();
  await expect(description).toContainText("Anchor");
  const height = (await description.boundingBox())!.height;
  const list = grid.locator(".properties-list");
  await list.evaluate((l) => (l.scrollTop = l.scrollHeight));
  // A press straight on Dock's button, with Dock's shorter description: the drop-down opens.
  await grid.locator('.property[data-name="Dock"] button.property-editor').click();
  await expect(page.locator('.layout-popup[data-property="Dock"]')).toBeVisible();
  await expect(description).toContainText("Dock");
  expect((await description.boundingBox())!.height).toBe(height);
  await page.keyboard.press("Escape");
});

test("Margin and Padding open the page's drop-down of their sides: modes on one line, a side writes as its mode says, presets and Reset", async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 1000 });
  await openLogin(page);
  const grid = page.locator("#properties");
  await grid.locator("select.properties-component").selectOption("okButton");
  await expect(grid).toHaveAttribute("data-components", "okButton");
  const open = async (name: string) => {
    const button = grid.locator(`.property[data-name="${name}"] button.property-editor`);
    await expect(button).toHaveAttribute("data-web-editor", "padding");
    await grid.locator(`.property[data-name="${name}"] .property-name`).click();
    await button.click();
    const popup = page.locator(`.layout-popup[data-kind="padding"][data-property="${name}"]`);
    await expect(popup).toBeVisible();
    return popup;
  };
  const side = (popup: Locator, name: string) => popup.locator(`input[data-side="${name}"]`);

  // Margin as an earlier test left it: 8 on every side, so All; each mode's name on one line.
  let popup = await open("Margin");
  await expect(popup.locator('.layout-spacing-mode[data-mode="all"]')).toHaveAttribute("aria-checked", "true");
  for (const mode of await popup.locator(".layout-spacing-mode").all()) {
    expect((await mode.boundingBox())!.height).toBeLessThanOrEqual(26);
  }

  // All: a side writes all four.
  await side(popup, "Left").fill("5");
  await side(popup, "Left").press("Enter");
  await expect(side(popup, "Bottom")).toHaveValue("5");
  // Left/right · top/bottom: a side writes its opposite too.
  await popup.locator('.layout-spacing-mode[data-mode="pairs"]').click();
  await side(popup, "Top").fill("2");
  await side(popup, "Top").press("Enter");
  await expect(side(popup, "Bottom")).toHaveValue("2");
  await expect(side(popup, "Left")).toHaveValue("5");
  await expect(grid.locator('.property[data-name="Margin"] input').first()).toHaveValue("5, 2, 5, 2");
  // Each side: one alone. Escape with nothing typed closes.
  await popup.locator('.layout-spacing-mode[data-mode="each"]').click();
  await side(popup, "Right").fill("7");
  await side(popup, "Right").press("Enter");
  await expect(grid.locator('.property[data-name="Margin"] input').first()).toHaveValue("5, 2, 7, 2");
  await side(popup, "Right").press("Escape");
  await expect(popup).toHaveCount(0);
  expect(await save(page)).toContain("this.okButton.Margin = new System.Windows.Forms.Padding(5, 2, 7, 2);");

  // Opened again, it starts in the mode the value has; a preset sets all four sides.
  popup = await open("Margin");
  await expect(popup.locator('.layout-spacing-mode[data-mode="each"]')).toHaveAttribute("aria-checked", "true");
  await popup.locator('.layout-preset[data-value="12"]').click();
  await expect(popup.locator('.layout-preset[data-value="12"]')).toHaveAttribute("aria-pressed", "true");
  await expect(side(popup, "Top")).toHaveValue("12");
  expect(await save(page)).toContain("this.okButton.Margin = new System.Windows.Forms.Padding(12);");

  // Reset writes the default (the line goes) and closes.
  await popup.locator(".layout-spacing-reset").click();
  await expect(popup).toHaveCount(0);
  expect(await save(page)).not.toContain("this.okButton.Margin =");

  // Padding opens the same drop-down.
  popup = await open("Padding");
  await expect(popup.locator(".layout-spacing-picture")).toHaveAttribute("data-kind", "padding");
  await page.keyboard.press("Escape");
  await expect(popup).toHaveCount(0);
});
