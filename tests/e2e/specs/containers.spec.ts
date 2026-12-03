// Phase 8.1: per-control designers of containers. A click on a tab's header shows its page on the surface.
import { expect, test, type Page } from "@playwright/test";
import { designBox } from "./view";
import { copySample, type SampleProject } from "./project";
import { startServer, type RunningServer } from "./server";

interface GlyphJson {
  label?: string;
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

async function open(page: Page, form: string): Promise<void> {
  const url = new URL(server.url);
  url.search = `?open=${form}.cs`;
  await page.goto(url.toString());
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
}

async function glyphs(page: Page): Promise<GlyphJson[]> {
  return JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
}

test("a click on a tab's header shows its page", async ({ page }) => {
  await open(page, "SettingsForm");
  const overlay = page.locator("#overlay");
  // Select All takes nested controls too: pick the tab control in the grid's list instead.
  await page.locator("#properties select.properties-component").selectOption("tabControl1");
  await expect(overlay).toHaveAttribute("data-selection", "tabControl1");
  // The glyphs come in their own notification, after the selection: wait for the border read below.
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"tabControl1:border"/);
  const tabs = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "tabControl1")!.rect;
  const box = await designBox(page);
  const body = { x: box.x + tabs.x + tabs.width / 2, y: box.y + tabs.y + tabs.height / 2 };

  // The page's body: the first page.
  await page.mouse.click(box.x + tabs.x + 20, box.y + tabs.y + 10);
  await page.mouse.click(body.x, body.y);
  await expect(overlay).toHaveAttribute("data-selection", "generalPage");

  // The second tab's header, then the body: the second page.
  await page.mouse.click(box.x + tabs.x + 95, box.y + tabs.y + 10);
  await page.mouse.click(body.x, body.y);
  await expect(overlay).toHaveAttribute("data-selection", "advancedPage");
  // Showing a page is design-time only: the document is not changed (data-dirty is set at the first change).
  await expect(overlay).not.toHaveAttribute("data-dirty", "true");
});

test("the tab order is set by clicking the controls, and Escape ends it", async ({ page }) => {
  await open(page, "LoginForm");
  const overlay = page.locator("#overlay");
  await page.locator("#taborder-toggle").click();
  await expect(overlay).toHaveAttribute("data-tab-order", "true");
  await expect.poll(async () => (await glyphs(page)).filter((g) => g.kind === "tabOrder").length).toBeGreaterThan(5);

  // Click okButton, cancelButton and userTextBox (inside each control, beside its badge).
  const box = await designBox(page);
  for (const [index, id] of ["okButton", "cancelButton", "userTextBox"].entries()) {
    const badge = (await glyphs(page)).find((g) => g.kind === "tabOrder" && g.componentId === id)!;
    await page.mouse.click(box.x + badge.rect.x + badge.rect.width + 6, box.y + badge.rect.y + 6);
    await expect.poll(async () => (await glyphs(page)).find((g) => g.kind === "tabOrder" && g.componentId === id)?.label).toBe(String(index));
  }

  await page.keyboard.press("Escape");
  await expect(overlay).toHaveAttribute("data-tab-order", "false");
  const before = await overlay.getAttribute("data-saved");
  await page.keyboard.press("Control+s");
  await expect(overlay).toHaveAttribute("data-saved", /\d+/);
  await expect(overlay).not.toHaveAttribute("data-saved", before ?? "");
  const { readFileSync } = await import("node:fs");
  const { join } = await import("node:path");
  const source = readFileSync(join(project.directory, "LoginForm.Designer.cs"), "utf8");
  expect(source).toContain("this.okButton.TabIndex = 0;");
  expect(source).toContain("this.cancelButton.TabIndex = 1;");
  expect(source).toContain("this.userTextBox.TabIndex = 2;");
});
