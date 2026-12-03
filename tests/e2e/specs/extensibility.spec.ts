// Phase 6.3: a vendor's property editor and adorner (samples/ThirdPartyControl). The editor is a winforms-nt control
// streamed into a popup and the only surface that takes input; the adorner is painted by the server in the glyph layer.
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Page } from "@playwright/test";
import { designBox, viewScroll } from "./view";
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
  project = copySample("ThirdPartyControl", join("App", "App.csproj"));
  server = await startServer(["--project", project.projectPath]);
});

test.afterAll(async () => {
  await server?.stop();
  project?.dispose();
});

async function openGauges(page: Page): Promise<void> {
  const url = new URL(server.url);
  url.search = "?open=GaugesForm.cs";
  await page.goto(url.toString());
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
}

async function glyphs(page: Page): Promise<GlyphJson[]> {
  return JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
}

async function selectDial(page: Page): Promise<GlyphJson[]> {
  const overlay = page.locator("#overlay");
  // The root starts selected: its border; Select All gives the controls'.
  await expect(overlay).toHaveAttribute("data-selection", "GaugesForm");
  // The glyphs come in their own notification, after the selection: wait for the border read below.
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"GaugesForm:border"/);
  const root = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "GaugesForm")!.rect;
  await page.keyboard.press("Control+a");
  await expect(overlay).toHaveAttribute("data-selection", /dial1/);
  // The glyphs come in their own notification, after the selection: wait for the border read below.
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"dial1:border"/);
  const dial = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "dial1")!.rect;
  const box = await designBox(page);
  await page.mouse.click(box.x + root.x + root.width - 6, box.y + root.y + root.height - 6);
  await expect(overlay).toHaveAttribute("data-selection", "GaugesForm");
  await page.mouse.click(box.x + dial.x + 8, box.y + dial.y + dial.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "dial1");
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"dial1:smartTag"/);
  return glyphs(page);
}

test("the dial's adorner is painted in the glyph layer", async ({ page }) => {
  await openGauges(page);
  const all = await selectDial(page);
  const badge = all.find((g) => g.kind === "adorner" && g.componentId === "dial1");
  expect(badge, "no adorner glyph for the dial").toBeDefined();
  const layer = page.locator("#glyph-layer");
  // A layer arrived (the attribute is absent before the first), and the badge is painted, also after the surface's
  // canvases were resized (the property panel narrows the surface).
  await expect(layer).toHaveAttribute("data-layers", /^[1-9]\d*$/);
  // The layer's CSS pixels: the badge's design point less the view's scroll.
  const scroll = await viewScroll(page);
  await expect
    .poll(() =>
      page.evaluate(
        ([x, y]) => {
          const canvas = document.getElementById("glyph-layer") as HTMLCanvasElement;
          const dpr = window.devicePixelRatio || 1;
          return canvas.getContext("2d")!.getImageData(Math.floor(x! * dpr), Math.floor(y! * dpr), 1, 1).data[3]!;
        },
        [badge!.rect.x + 4 - scroll.x, badge!.rect.y + 4 - scroll.y],
      ),
    )
    .toBeGreaterThan(0x80);

  // Resizing the window resizes the canvases: the layer is painted again.
  await page.setViewportSize({ width: 1100, height: 700 });
  await expect
    .poll(() =>
      page.evaluate(
        ([x, y]) => {
          const canvas = document.getElementById("glyph-layer") as HTMLCanvasElement;
          const dpr = window.devicePixelRatio || 1;
          return canvas.getContext("2d")!.getImageData(Math.floor(x! * dpr), Math.floor(y! * dpr), 1, 1).data[3]!;
        },
        [badge!.rect.x + 4 - scroll.x, badge!.rect.y + 4 - scroll.y],
      ),
    )
    .toBeGreaterThan(0x80);
});

test("the smart tag's … opens the vendor's editor; a click in it changes the source", async ({ page }) => {
  const path = join(project.directory, "App", "GaugesForm.Designer.cs");
  await openGauges(page);
  const all = await selectDial(page);
  const tag = all.find((g) => g.kind === "smartTag" && g.componentId === "dial1")!;
  const overlay = page.locator("#overlay");
  const box = await designBox(page);
  await page.mouse.click(box.x + tag.rect.x + 7, box.y + tag.rect.y + 7);
  const panel = page.locator("#smart-tag");
  await expect(panel).toBeVisible();

  await panel.locator("button.smart-editor").click();
  const popup = page.locator("#editor-popup");
  await expect(popup).toBeVisible();
  await expect(popup).toHaveAttribute("data-property", "Accent");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);

  // The second swatch (Crimson), at (53, 19) in the editor.
  const editor = (await popup.locator("canvas").boundingBox())!;
  await page.mouse.click(editor.x + 53, editor.y + 19);
  await expect(popup).toBeHidden();
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  // Saved: the save's answer stamps data-saved (absent before the first save) and the document is clean.
  const before = await overlay.getAttribute("data-saved");
  await page.keyboard.press("Control+s");
  await expect(overlay).toHaveAttribute("data-saved", /\d+/);
  await expect(overlay).not.toHaveAttribute("data-saved", before ?? "");
  await expect(overlay).toHaveAttribute("data-dirty", "false");
  expect(readFileSync(path, "utf8")).toContain("this.dial1.Accent = System.Drawing.Color.Crimson;");
});
