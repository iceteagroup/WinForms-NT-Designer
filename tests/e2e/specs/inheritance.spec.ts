// Inherited forms: InheritedForm derives from InheritedBaseForm, whose
// okButton is protected (its Text is "Save" in the derived file) and whose titleLabel is private.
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

async function open(page: Page): Promise<void> {
  const url = new URL(server.url);
  url.search = "?open=InheritedForm.cs";
  await page.goto(url.toString());
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
}

async function glyphs(page: Page): Promise<GlyphJson[]> {
  return JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
}

/** Clicks a control: Select All shows where it is, then a click on the form's empty corner and one on the control. */
async function select(page: Page, id: string): Promise<void> {
  const overlay = page.locator("#overlay");
  // From any selection back to the form (Escape selects the parent), so its empty corner is known.
  for (let i = 0; i < 4 && (await overlay.getAttribute("data-selection")) !== "InheritedForm"; i++) {
    await page.keyboard.press("Escape");
  }

  await expect(overlay).toHaveAttribute("data-selection", "InheritedForm");
  const root = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "InheritedForm")?.rect;
  await page.keyboard.press("Control+a");
  await expect(overlay).toHaveAttribute("data-glyphs", new RegExp(`"id":"${id}:border"`));
  const rect = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === id)!.rect;
  const box = await designBox(page);
  if (root) {
    await page.mouse.click(box.x + root.x + root.width - 6, box.y + root.y + root.height - 6);
    await expect(overlay).toHaveAttribute("data-selection", "InheritedForm");
  }

  await page.mouse.click(box.x + rect.x + rect.width / 2, box.y + rect.y + rect.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", id);
}

/** Selects a component by its node in the outline panel (no Select All, no keyboard timing). */
async function outlineSelect(page: Page, id: string): Promise<void> {
  const outline = page.locator("#outline");
  if (!(await outline.isVisible())) {
    await page.locator("#outline-toggle").click();
  }

  await outline.locator(`.outline-node[data-id="${id}"]`).click();
  await expect(page.locator("#overlay")).toHaveAttribute("data-selection", id);
}

test("a click selects an inherited control; a private one shows its properties read-only, without handles", async ({ page }) => {
  await open(page);
  const grid = page.locator("#properties");

  // A protected control of the base: selected with handles, its derived value editable in the grid.
  await select(page, "okButton");
  await expect(grid).toHaveAttribute("data-components", "okButton");
  await expect(grid.locator('.property[data-name="Text"] input')).toHaveValue("Save");
  expect((await glyphs(page)).some((g) => g.kind === "grabHandle" && g.componentId === "okButton")).toBe(true);

  // A private control of the base: selected in the outline (a Select All before a click can be overtaken by its late
  // selection, the intermittent failure STATUS lists), no handles, its values shown read-only.
  await outlineSelect(page, "titleLabel");
  await expect(grid).toHaveAttribute("data-components", "titleLabel");
  const text = grid.locator('.property[data-name="Text"] .property-value');
  await expect(text).toHaveClass(/read-only/);
  await expect(text).toHaveText("Inherited base");
  await expect(grid.locator('.property[data-name="Text"] input')).toHaveCount(0);
  expect((await glyphs(page)).some((g) => g.kind === "grabHandle" && g.componentId === "titleLabel")).toBe(false);
});
