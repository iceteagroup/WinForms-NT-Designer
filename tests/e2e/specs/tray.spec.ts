// Phase 8.2: the component tray and extender properties. TimerForm: refreshTimer and toolTip1 in the tray; toolTip1
// gives startButton the tooltip "Start the countdown".
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Page } from "@playwright/test";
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

async function open(page: Page): Promise<void> {
  const url = new URL(server.url);
  url.search = "?open=TimerForm.cs";
  await page.goto(url.toString());
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
}

async function save(page: Page): Promise<string> {
  const overlay = page.locator("#overlay");
  const before = await overlay.getAttribute("data-saved");
  await page.keyboard.press("Control+s");
  await expect(overlay).toHaveAttribute("data-saved", /\d+/);
  await expect(overlay).not.toHaveAttribute("data-saved", before ?? "");
  return readFileSync(join(project.directory, "TimerForm.Designer.cs"), "utf8");
}

test("the tray shows the components; a click selects one for the grid, and Delete removes it", async ({ page }) => {
  await open(page);
  const tray = page.locator("#tray");
  await expect(tray).toBeVisible();
  await expect(tray).toHaveAttribute("data-items", "refreshTimer,toolTip1");

  await tray.locator('[data-id="refreshTimer"]').click();
  await expect(page.locator("#overlay")).toHaveAttribute("data-selection", "refreshTimer");
  await expect(tray.locator('[data-id="refreshTimer"]')).toHaveAttribute("aria-selected", "true");
  const grid = page.locator("#properties");
  await expect(grid).toHaveAttribute("data-components", "refreshTimer");
  const interval = grid.locator('.property[data-name="Interval"] input');
  await interval.fill("250");
  await interval.press("Enter");
  await expect(page.locator("#overlay")).toHaveAttribute("data-dirty", "true");
  expect(await save(page)).toContain("this.refreshTimer.Interval = 250;");

  await tray.locator('[data-id="refreshTimer"]').click();
  await page.keyboard.press("Delete");
  await expect(tray).toHaveAttribute("data-items", "toolTip1");
  expect(await save(page)).not.toContain("refreshTimer = new");
});

test("an extender property is edited in the grid: ToolTip on toolTip1", async ({ page }) => {
  await open(page);
  const overlay = page.locator("#overlay");
  type GlyphJson = { kind: string; componentId: string; rect: { x: number; y: number; width: number; height: number } };
  await expect(overlay).toHaveAttribute("data-glyphs", /TimerForm/);
  const root = (JSON.parse((await overlay.getAttribute("data-glyphs")) ?? "[]") as GlyphJson[]).find((g) => g.kind === "selectionBorder" && g.componentId === "TimerForm")!.rect;
  await page.keyboard.press("Control+a");
  await expect(overlay).toHaveAttribute("data-selection", /startButton/);
  // The glyphs come with the next frame, after the selection.
  await expect(overlay).toHaveAttribute("data-glyphs", /startButton/);
  const glyphs = JSON.parse((await overlay.getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
  const rect = glyphs.find((g) => g.kind === "selectionBorder" && g.componentId === "startButton")!.rect;
  const box = await designBox(page);
  // The form's empty area (bottom-left corner of its client area) selects the form alone.
  await page.mouse.click(box.x + root.x + 20, box.y + root.y + root.height - 8);
  await expect(overlay).toHaveAttribute("data-selection", "TimerForm");
  await page.mouse.click(box.x + rect.x + rect.width / 2, box.y + rect.y + rect.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "startButton");

  const tip = page.locator('#properties .property[data-name="ToolTip@toolTip1"]');
  await expect(tip).toContainText("ToolTip on toolTip1");
  await expect(tip.locator("input")).toHaveValue("Start the countdown");
  await tip.locator("input").fill("Begin");
  await tip.locator("input").press("Enter");
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  expect(await save(page)).toContain('this.toolTip1.SetToolTip(this.startButton, "Begin");');
});
