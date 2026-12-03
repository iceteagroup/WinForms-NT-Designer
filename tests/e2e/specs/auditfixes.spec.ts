// The audit's surface fixes that had no test of their own: a band from a container's empty area, the
// Format menu, the outlines of borderless containers and strip items in the outline
//, the smart tag's title and placement, a double click in the toolbox into the selected container
//, the toolbox tooltip during a drag, F7, and the surface for a screen reader.
import { expect, test, type Page } from "@playwright/test";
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
  server = await startServer(["--project", project.projectPath]);
});

test.afterAll(async () => {
  await server?.stop();
  project?.dispose();
});

async function openForm(page: Page, file: string): Promise<void> {
  const url = new URL(server.url);
  url.search = `?open=${encodeURIComponent(file)}`;
  await page.goto(url.toString());
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
}

async function glyphs(page: Page): Promise<GlyphJson[]> {
  return JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
}

async function borderOf(page: Page, id: string): Promise<GlyphJson["rect"]> {
  await expect(page.locator("#overlay")).toHaveAttribute("data-glyphs", new RegExp(`"id":"${id}:border"`));
  return (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === id)!.rect;
}

async function selectInOutline(page: Page, id: string): Promise<void> {
  const outline = page.locator("#outline");
  if (!(await outline.isVisible())) {
    await page.locator("#outline-toggle").click();
  }

  await outline.locator(`.outline-node[data-id="${id}"]`).click();
  await expect(page.locator("#overlay")).toHaveAttribute("data-selection", id);
}

test("a drag on a group's empty area selects its children; Format > Align > Tops lines them up", async ({ page }) => {
  await openForm(page, "GroupsForm.cs");
  const overlay = page.locator("#overlay");
  await selectInOutline(page, "optionsGroup");
  const group = await borderOf(page, "optionsGroup");
  const box = await designBox(page);

  // From the group's empty bottom-right corner up past its three radio buttons (12, 24 to 82, 93 in the group).
  await page.mouse.move(box.x + group.x + group.width - 8, box.y + group.y + group.height - 8);
  await page.mouse.down();
  await page.mouse.move(box.x + group.x + 6, box.y + group.y + 18, { steps: 8 });
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-selection", /^(?=.*smallRadio)(?=.*mediumRadio)(?=.*largeRadio)[\w,]+$/);
  const before = await Promise.all(["smallRadio", "mediumRadio", "largeRadio"].map((id) => borderOf(page, id)));
  expect(new Set(before.map((r) => r.y)).size).toBe(3);

  // The Format menu in the surface's context menu, on a control of the selection.
  const medium = before[1]!;
  await page.mouse.click(box.x + medium.x + medium.width / 2, box.y + medium.y + medium.height / 2, { button: "right" });
  const menu = page.locator(".context-menu").first();
  await menu.getByRole("menuitem", { name: "Align ›" }).hover();
  await page.locator(".context-menu").nth(1).getByRole("menuitem", { name: "Tops" }).click();
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  await expect.poll(async () => new Set((await glyphs(page)).filter((g) => g.kind === "selectionBorder").map((g) => Math.round(g.rect.y))).size).toBe(1);
});

test("a borderless flow panel has its design outline; a strip's items are in the outline", async ({ page }) => {
  await openForm(page, "FlowForm.cs");
  await expect.poll(async () => (await glyphs(page)).some((g) => g.kind === "designBorder" && g.componentId === "flowLayoutPanel1")).toBe(true);

  await openForm(page, "StatusForm.cs");
  await page.locator("#outline-toggle").click();
  const outline = page.locator("#outline");
  await expect(outline.locator('.outline-node[data-id="statusStrip1"]')).toBeVisible();
  await expect(outline.locator('.outline-node[data-id="messageStatus"]')).toBeVisible();
  await expect(outline.locator('.outline-node[data-id="progressStatus"]')).toBeVisible();
});

test("the smart tag panel has Visual Studio's title and stays inside the surface", async ({ page }) => {
  await openForm(page, "ListsForm.cs");
  await selectInOutline(page, "fruitList");
  await expect.poll(async () => (await glyphs(page)).some((g) => g.kind === "smartTag" && g.componentId === "fruitList")).toBe(true);
  const tag = (await glyphs(page)).find((g) => g.kind === "smartTag" && g.componentId === "fruitList")!;
  const box = await designBox(page);
  await page.mouse.click(box.x + tag.rect.x + 7, box.y + tag.rect.y + 7);
  const panel = page.locator("#smart-tag");
  await expect(panel).toBeVisible();
  await expect(panel.locator(".smart-title")).toHaveText("ListBox Tasks");
  const surface = (await page.locator("#surface").boundingBox())!;
  const shown = (await panel.boundingBox())!;
  expect(shown.x).toBeGreaterThanOrEqual(surface.x - 1);
  expect(shown.x + shown.width).toBeLessThanOrEqual(surface.x + surface.width + 1);
});

test("a double click in the toolbox adds the item to the selected container", async ({ page }) => {
  await openForm(page, "GroupsForm.cs");
  const overlay = page.locator("#overlay");
  await selectInOutline(page, "previewPanel");
  const panel = await borderOf(page, "previewPanel");
  await page.locator('#toolbox button[data-item="System.Windows.Forms.CheckBox"]').dblclick();
  await expect(overlay).toHaveAttribute("data-added", "checkBox1");
  const added = await borderOf(page, "checkBox1");
  expect(added.x).toBeGreaterThanOrEqual(panel.x);
  expect(added.y).toBeGreaterThanOrEqual(panel.y);
  expect(added.x + added.width).toBeLessThanOrEqual(panel.x + panel.width);
});

test("a toolbox item's tooltip goes while it is dragged and comes back after", async ({ page }) => {
  await openForm(page, "AboutForm.cs");
  const button = page.locator('#toolbox button[data-item="System.Windows.Forms.Button"]');
  await expect(button).toHaveAttribute("title", /.+/);
  const from = (await button.boundingBox())!;
  await page.mouse.move(from.x + from.width / 2, from.y + from.height / 2);
  await page.mouse.down();
  await expect(button).not.toHaveAttribute("title", /.+/);
  await page.mouse.up();
  await expect(button).toHaveAttribute("title", /.+/);
});

test("F7 shows the form's code", async ({ page }) => {
  await openForm(page, "AboutForm.cs");
  await page.locator("#overlay").click({ position: { x: 2, y: 2 } });
  await page.keyboard.press("F7");
  await expect(page.locator("#code-view")).toBeVisible();
  await expect(page.locator("#code-toggle")).toHaveAttribute("aria-pressed", "true");
});

test("the surface is reached with Tab, named, and says what is selected", async ({ page }) => {
  await openForm(page, "AboutForm.cs");
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("role", "application");
  await expect(overlay).toHaveAttribute("aria-label", "Design surface");
  await expect(overlay).toHaveAttribute("tabindex", "0");
  await overlay.focus();
  await expect(overlay).toBeFocused();
  const status = page.locator("#surface-selection");
  await expect(status).toHaveText("AboutForm selected");
  // The keyboard is the design's while the surface has the focus: Ctrl+A selects the controls, and it is said.
  await page.keyboard.press("Control+a");
  await expect(status).toHaveText(/^\d+ controls selected$/);
});

test("each control is an element of the surface for a screen reader", async ({ page }) => {
  await openForm(page, "AboutForm.cs");
  const overlay = page.locator("#overlay");
  const tree = page.locator("#surface-tree");
  await expect(overlay).toHaveAttribute("aria-owns", "surface-tree");
  await expect(tree).toHaveAttribute("role", "tree");
  await expect(tree).toHaveAttribute("data-items", /^([2-9]|\d{2,})$/);
  // The form is selected first: it is the surface's active descendant, a level-1 item.
  await expect(overlay).toHaveAttribute("aria-activedescendant", "surface-item-AboutForm");
  const form = page.locator("#surface-item-AboutForm");
  await expect(form).toHaveAttribute("role", "treeitem");
  await expect(form).toHaveAttribute("aria-level", "1");
  await expect(form).toHaveAttribute("aria-selected", "true");
  await expect(form).toHaveAttribute("aria-label", "AboutForm, Form");
  // Tab moves the selection to a control: the active descendant follows, named with its type.
  await overlay.focus();
  await page.keyboard.press("Tab");
  await expect(overlay).not.toHaveAttribute("aria-activedescendant", "surface-item-AboutForm");
  const active = await overlay.getAttribute("aria-activedescendant");
  const item = page.locator(`#${active}`);
  await expect(item).toHaveAttribute("aria-selected", "true");
  await expect(item).toHaveAttribute("aria-level", /^[2-9]$/);
  await expect(item).toHaveAttribute("aria-label", /^\w+, \w+/);
  await expect(form).toHaveAttribute("aria-selected", "false");
});
