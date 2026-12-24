// Smart tags of the common controls: a list box's smart tag offers Edit Items,
// whose "…" opens the component's Items editor, as the property grid does.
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

async function glyphs(page: Page): Promise<GlyphJson[]> {
  return JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
}

test("a list box's smart tag offers Edit Items, whose … opens the Items editor", async ({ page }) => {
  const url = new URL(server.url);
  url.search = "?open=ListsForm.cs";
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });

  // Selected in the outline (no Select All before a click: STATUS, Known issues).
  const outline = page.locator("#outline");
  if (!(await outline.isVisible())) {
    await page.locator("#outline-toggle").click();
  }

  await outline.locator('.outline-node[data-id="fruitList"]').click();
  await expect(overlay).toHaveAttribute("data-selection", "fruitList");

  await expect.poll(async () => (await glyphs(page)).some((g) => g.kind === "smartTag" && g.componentId === "fruitList")).toBe(true);
  const tag = (await glyphs(page)).find((g) => g.kind === "smartTag" && g.componentId === "fruitList")!;
  const box = await designBox(page);
  await page.mouse.click(box.x + tag.rect.x + 7, box.y + tag.rect.y + 7);
  const panel = page.locator("#smart-tag");
  await expect(panel).toBeVisible();
  await expect(panel).toHaveAttribute("data-component", "fruitList");

  const editItems = panel.locator('button.smart-editor[title="Edit Edit Items"]');
  await expect(editItems).toBeVisible();
  await editItems.click();
  const popup = page.locator("#editor-popup");
  await expect(popup).toBeVisible();
  await expect(popup).toHaveAttribute("data-property", "Items");
});

test("a combo box's smart tag shows Data source, whose … opens the DataSource picker; (none) is written", async ({ page }) => {
  const url = new URL(server.url);
  url.search = "?open=BindingForm.cs";
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });

  const outline = page.locator("#outline");
  if (!(await outline.isVisible())) {
    await page.locator("#outline-toggle").click();
  }

  await outline.locator('.outline-node[data-id="customerComboBox"]').click();
  await expect(overlay).toHaveAttribute("data-selection", "customerComboBox");
  await expect.poll(async () => (await glyphs(page)).some((g) => g.kind === "smartTag" && g.componentId === "customerComboBox")).toBe(true);
  const tag = (await glyphs(page)).find((g) => g.kind === "smartTag" && g.componentId === "customerComboBox")!;
  const box = await designBox(page);
  await page.mouse.click(box.x + tag.rect.x + 7, box.y + tag.rect.y + 7);
  const panel = page.locator("#smart-tag");
  await expect(panel).toBeVisible();
  await expect(panel).toHaveAttribute("data-component", "customerComboBox");

  // The item shows the bound source and takes no text; its "…" opens the picker the grid opens.
  const pick = panel.locator('button.smart-editor[title="Edit Data source"]');
  await expect(pick).toBeVisible();
  await expect(pick).toHaveAttribute("data-kind", "dropDown");
  await pick.click();
  const popup = page.locator("#editor-popup");
  await expect(popup).toHaveAttribute("data-property", "DataSource");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  await expect(popup.locator("canvas")).toBeFocused();

  // The tree's first row is "(none)": the data source leaves the source.
  await page.keyboard.press("Home");
  await page.keyboard.press("Enter");
  await expect(popup).toBeHidden();
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  const grid = page.locator('#properties .property[data-name="DataSource"] input');
  await expect(grid).toHaveValue("");
});

test("a control dropped from the toolbox shows its smart tag at once; a property grid has none; a paste shows none", async ({ page }) => {
  const url = new URL(server.url);
  url.search = "?open=LayoutForm.cs";
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  const box = await designBox(page);
  const panel = page.locator("#smart-tag");
  await expect(panel).toBeHidden();

  // A click on the form's empty area with the tab control armed: it is added with two pages, and its panel opens.
  await page.locator('#toolbox button[data-item="System.Windows.Forms.TabControl"]').click();
  await expect(overlay).toHaveAttribute("data-tool", "System.Windows.Forms.TabControl");
  await page.mouse.click(box.x + 40, box.y + 110);
  await expect(overlay).toHaveAttribute("data-added", "tabControl1");
  await expect(panel).toBeVisible();
  await expect(panel).toHaveAttribute("data-component", "tabControl1");
  await expect(panel).toContainText("Add Tab");

  // A property grid has no smart tag: the panel of the tab control closes and none opens.
  await page.locator('#toolbox button[data-item="System.Windows.Forms.PropertyGrid"]').click();
  await page.mouse.click(box.x + 250, box.y + 50);
  await expect(overlay).toHaveAttribute("data-added", "propertyGrid1");
  await expect(overlay).toHaveAttribute("data-selection", "propertyGrid1");
  await expect(panel).toBeHidden();

  // A combo box shows its own; Escape closes it, and its copy, pasted, does not show one.
  await page.locator('#toolbox button[data-item="System.Windows.Forms.ComboBox"]').click();
  await page.mouse.click(box.x + 250, box.y + 90);
  await expect(overlay).toHaveAttribute("data-added", /comboBox/);
  await expect(panel).toBeVisible();
  await expect(panel).toContainText("Edit Items");
  await page.keyboard.press("Escape");
  await expect(panel).toBeHidden();
  const added = await overlay.getAttribute("data-added");
  await page.keyboard.press("Control+c");
  await page.keyboard.press("Control+v");
  await expect(overlay).not.toHaveAttribute("data-selection", added!);
  await expect.poll(async () => (await glyphs(page)).some((g) => g.kind === "smartTag" && g.componentId !== added)).toBe(true);
  await expect(panel).toBeHidden();
});

test("a grid's smart tag lines up its fields and check boxes after the names, with a line between the groups", async ({ page }) => {
  const url = new URL(server.url);
  url.search = "?open=BindingForm.cs";
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });

  const outline = page.locator("#outline");
  if (!(await outline.isVisible())) {
    await page.locator("#outline-toggle").click();
  }

  await outline.locator('.outline-node[data-id="customersGrid"]').click();
  await expect.poll(async () => (await glyphs(page)).some((g) => g.kind === "smartTag" && g.componentId === "customersGrid")).toBe(true);
  const tag = (await glyphs(page)).find((g) => g.kind === "smartTag" && g.componentId === "customersGrid")!;
  const box = await designBox(page);
  await page.mouse.click(box.x + tag.rect.x + 7, box.y + tag.rect.y + 7);
  const panel = page.locator("#smart-tag");
  await expect(panel).toBeVisible();

  // Data source, columns, what is enabled, docking.
  await expect(panel.locator(".smart-separator")).toHaveCount(3);
  const lefts = await panel.locator(".smart-value > :first-child").evaluateAll((all) => all.map((e) => Math.round(e.getBoundingClientRect().left)));
  expect(lefts).toHaveLength(6);
  expect(new Set(lefts).size).toBe(1);
  const names = await panel.locator(".smart-name").evaluateAll((all) => all.map((e) => e.getBoundingClientRect().right));
  expect(Math.max(...names)).toBeLessThan(lefts[0]!);
  // A collection's field shows its text, whatever the room beside the control.
  expect((await panel.locator('.smart-property[data-id="0:Columns"] input').boundingBox())!.width).toBeGreaterThan(150);

  // A name is its check box's label.
  await panel.getByText("Enable column reordering").click();
  await expect(panel.locator('.smart-property[data-id="0:EnableColumnReordering"] input')).toBeChecked();
});
