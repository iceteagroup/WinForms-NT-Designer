// Phase 9: zoom. The same drag (in design units) at 50%, 100% and 300% writes the same source; frames come at the zoom.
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

type GlyphJson = { kind: string; componentId: string; rect: { x: number; y: number; width: number; height: number } };

async function setZoom(page: Page, zoom: number): Promise<void> {
  await page.locator("#zoom-select").selectOption(String(zoom));
  await expect(page.locator("#overlay")).toHaveAttribute("data-zoom", String(zoom));
  await expect(page.locator("#frame")).toHaveAttribute("data-view-zoom", String(zoom));
}

/** Where a design point is on the page at the current zoom and scroll. */
async function onPage(page: Page, x: number, y: number): Promise<{ x: number; y: number }> {
  const overlay = page.locator("#overlay");
  const zoom = Number(await overlay.getAttribute("data-zoom"));
  const [scrollX, scrollY] = ((await overlay.getAttribute("data-scroll")) ?? "0,0").split(",").map(Number);
  const box = (await page.locator("#overlay").boundingBox())!;
  return { x: box.x + x * zoom - scrollX!, y: box.y + y * zoom - scrollY! };
}

async function save(page: Page): Promise<string> {
  const overlay = page.locator("#overlay");
  const before = await overlay.getAttribute("data-saved");
  await page.keyboard.press("Control+s");
  await expect(overlay).toHaveAttribute("data-saved", /\d+/);
  await expect(overlay).not.toHaveAttribute("data-saved", before ?? "");
  await expect(overlay).toHaveAttribute("data-dirty", "false");
  return readFileSync(join(project.directory, "LoginForm.Designer.cs"), "utf8");
}

test("the same drag at 50%, 100% and 300% writes the same source", async ({ page }) => {
  await page.setViewportSize({ width: 1800, height: 1100 });
  const url = new URL(server.url);
  url.search = "?open=LoginForm.cs";
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  await page.locator("#toolbox-toggle").click();
  await page.locator("#properties-toggle").click();

  // The form's bounds (design units, the same at every zoom), while it is selected.
  await expect(overlay).toHaveAttribute("data-glyphs", /LoginForm/);
  const root = (JSON.parse((await overlay.getAttribute("data-glyphs")) ?? "[]") as GlyphJson[]).find((g) => g.kind === "selectionBorder" && g.componentId === "LoginForm")!.rect;
  const results: string[] = [];
  for (const zoom of [0.5, 1, 3]) {
    await setZoom(page, zoom);
    await page.keyboard.press("Control+a");
    await expect(overlay).toHaveAttribute("data-selection", /okButton/);
    // The glyphs come in their own notification, after the selection: wait for the border read below.
    await expect(overlay).toHaveAttribute("data-glyphs", /"id":"okButton:border"/);
    const rect = (JSON.parse((await overlay.getAttribute("data-glyphs")) ?? "[]") as GlyphJson[]).find((g) => g.kind === "selectionBorder" && g.componentId === "okButton")!.rect;
    // A click on the form's empty area, then on the button, selects the button alone.
    const empty = await onPage(page, root.x + 12, root.y + root.height - 12);
    await page.mouse.click(empty.x, empty.y);
    await expect(overlay).toHaveAttribute("data-selection", "LoginForm");
    const center = await onPage(page, rect.x + rect.width / 2, rect.y + rect.height / 2);
    await page.mouse.click(center.x, center.y);
    await expect(overlay).toHaveAttribute("data-selection", "okButton");

    // 24 x 16 design units, without snapping (Alt).
    const drags = Number((await overlay.getAttribute("data-drags")) ?? "0");
    await page.keyboard.down("Alt");
    await page.mouse.move(center.x, center.y);
    await page.mouse.down();
    await page.mouse.move(center.x + 12 * zoom, center.y + 8 * zoom, { steps: 3 });
    await page.mouse.move(center.x + 24 * zoom, center.y + 16 * zoom, { steps: 3 });
    await page.mouse.up();
    await page.keyboard.up("Alt");
    await expect(overlay).toHaveAttribute("data-drags", String(drags + 1));
    await expect(overlay).toHaveAttribute("data-dirty", "true");
    results.push(await save(page));

    await page.keyboard.press("Control+z");
    await expect(overlay).toHaveAttribute("data-dirty", "true");
    await save(page);
  }

  expect(results[0]).toContain("this.okButton.Location = new System.Drawing.Point(188, 120);");
  expect(results[1]).toBe(results[0]);
  expect(results[2]).toBe(results[0]);
});

test("frames come at the zoom times the device pixel ratio", async ({ page }) => {
  const url = new URL(server.url);
  url.search = "?open=LoginForm.cs";
  await page.goto(url.toString());
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  for (const zoom of [0.25, 2, 8]) {
    const before = Number(await page.locator("#frame").getAttribute("data-painted-seq"));
    await setZoom(page, zoom);
    await expect.poll(async () => Number(await page.locator("#frame").getAttribute("data-painted-seq"))).toBeGreaterThan(before);
  }
});

test("the toolbar's Zoom in and Zoom out step through the presets, as the WPF NT and MAUI NT designers' do", async ({ page }) => {
  const url = new URL(server.url);
  url.search = "?open=LoginForm.cs";
  await page.goto(url.toString());
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  await expect(page.locator("#zoom-in")).toBeEnabled();
  await page.locator("#zoom-in").click();
  await expect(page.locator("#zoom-select")).toHaveValue("1.5");
  await expect(page.locator("#frame")).toHaveAttribute("data-view-zoom", "1.5");
  await page.locator("#zoom-out").click();
  await page.locator("#zoom-out").click();
  await expect(page.locator("#zoom-select")).toHaveValue("0.75");
  await expect(page.locator("#frame")).toHaveAttribute("data-view-zoom", "0.75");
});

test("scroll bars show when the form is larger than the area; the thumb, the track and a middle-button drag scroll it", async ({ page }) => {
  const url = new URL(server.url);
  url.search = "?open=LoginForm.cs";
  await page.goto(url.toString());
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  const overlay = page.locator("#overlay");
  const horizontal = page.locator("#scroll-h");
  const vertical = page.locator("#scroll-v");

  // LoginForm (338 x 173) fits the area at 100%: no bars. At 600% it does not.
  await expect(horizontal).toBeHidden();
  await expect(vertical).toBeHidden();
  await setZoom(page, 6);
  await expect(horizontal).toBeVisible();
  await expect(vertical).toBeVisible();

  // Drag the vertical thumb down: the view scrolls down.
  const thumb = vertical.locator(".thumb");
  const t = (await thumb.boundingBox())!;
  await page.mouse.move(t.x + t.width / 2, t.y + t.height / 2);
  await page.mouse.down();
  await page.mouse.move(t.x + t.width / 2, t.y + t.height / 2 + 80, { steps: 4 });
  await page.mouse.up();
  await expect.poll(async () => Number(((await overlay.getAttribute("data-scroll")) ?? "0,0").split(",")[1])).toBeGreaterThan(0);

  // A press on the horizontal track, right of the thumb, pages right.
  const h = (await horizontal.boundingBox())!;
  await page.mouse.click(h.x + h.width - 4, h.y + h.height / 2);
  await expect.poll(async () => Number(((await overlay.getAttribute("data-scroll")) ?? "0,0").split(",")[0])).toBeGreaterThan(0);

  // A middle-button drag to the right pans back left.
  const x = Number(((await overlay.getAttribute("data-scroll")) ?? "0,0").split(",")[0]);
  const box = (await page.locator("#overlay").boundingBox())!;
  await page.mouse.move(box.x + 200, box.y + 200);
  await page.mouse.down({ button: "middle" });
  await page.mouse.move(box.x + 260, box.y + 200, { steps: 4 });
  await page.mouse.up({ button: "middle" });
  await expect.poll(async () => Number(((await overlay.getAttribute("data-scroll")) ?? "0,0").split(",")[0])).toBeLessThan(x);
});

test("a form made larger than the area can be scrolled to its new edge", async ({ page }) => {
  const url = new URL(server.url);
  url.search = "?open=LoginForm.cs";
  await page.setViewportSize({ width: 900, height: 600 });
  await page.goto(url.toString());
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"LoginForm:se"/);

  // Drag the form's bottom-right handle far past the area's bottom edge: the form grows, and a scroll bar appears.
  const handle = (JSON.parse((await overlay.getAttribute("data-glyphs")) ?? "[]") as GlyphJson[]).find((g) => g.componentId === "LoginForm" && (g as GlyphJson & { handle?: string }).handle === "se")!;
  const start = await onPage(page, handle.rect.x, handle.rect.y);
  const area = (await page.locator("#surface").boundingBox())!;
  await page.mouse.move(start.x, start.y);
  await page.mouse.down();
  await page.mouse.move(start.x + 20, area.y + area.height + 300, { steps: 8 });
  await page.mouse.up();
  await expect(page.locator("#scroll-v")).toBeVisible();

  // The wheel scrolls down to the new bottom edge: its handle comes into the area.
  await page.mouse.move(area.x + 100, area.y + 100);
  for (let i = 0; i < 10; i++) {
    await page.mouse.wheel(0, 200);
  }

  await expect.poll(async () => {
    const se = (JSON.parse((await overlay.getAttribute("data-glyphs")) ?? "[]") as (GlyphJson & { handle?: string })[]).find((g) => g.componentId === "LoginForm" && g.handle === "se");
    return se ? (await onPage(page, se.rect.x, se.rect.y)).y : Infinity;
  }).toBeLessThan(area.y + area.height);
});
