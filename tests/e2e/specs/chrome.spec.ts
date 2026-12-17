// Phase 5.4 "Done when": the rulers and the selection status show the selection's bounds exactly (at 100% and during
// a drag); the toolbar's items move into the overflow menu as the window narrows. Also the Theme menu.
import { expect, test, type Page } from "@playwright/test";
import { PNG } from "pngjs";
import { designBox } from "./view";
import { copySample, type SampleProject } from "./project";
import { startServer, type RunningServer } from "./server";

interface Rect {
  x: number;
  y: number;
  width: number;
  height: number;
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

async function border(page: Page, id: string): Promise<Rect> {
  // The glyphs follow the selection in their own notification: wait for the border.
  await expect(page.locator("#overlay")).toHaveAttribute("data-glyphs", new RegExp(`"id":"${id}:border"`));
  const glyphs = JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as { kind: string; componentId: string; rect: Rect }[];
  return glyphs.find((g) => g.kind === "selectionBorder" && g.componentId === id)!.rect;
}

/** The selection in the rulers and the status: what a person reads there. */
async function shown(page: Page): Promise<{ top: string | null; left: string | null; status: string | null }> {
  return {
    top: await page.locator("#ruler-top").getAttribute("data-highlight"),
    left: await page.locator("#ruler-left").getAttribute("data-highlight"),
    status: await page.locator("#selection-status").textContent(),
  };
}

test("the rulers and the selection status show the selection's bounds, also during a drag", async ({ page }) => {
  await openForm(page, "LayoutForm.cs");
  const overlay = page.locator("#overlay");

  // The root at open.
  const root = await border(page, "LayoutForm");
  await expect.poll(() => shown(page)).toEqual({ top: `0,${root.width}`, left: `0,${root.height}`, status: `LayoutForm (Form) X 0 Y 0 W ${root.width} H ${root.height}` });

  // A button.
  await page.keyboard.press("Control+a");
  await expect(overlay).toHaveAttribute("data-selection", /secondButton/);
  const second = await border(page, "secondButton");
  const box = await designBox(page);
  await page.mouse.click(box.x + root.width - 6, box.y + root.height - 6);
  await page.mouse.click(box.x + second.x + second.width / 2, box.y + second.y + second.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "secondButton");
  await expect.poll(() => shown(page)).toEqual({
    top: `${second.x},${second.width}`,
    left: `${second.y},${second.height}`,
    status: `secondButton (Button) X ${second.x} Y ${second.y} W ${second.width} H ${second.height}`,
  });

  // During a drag (Alt: no snapping), before the release: where the button is being dragged to.
  await page.mouse.move(box.x + second.x + 10, box.y + second.y + 10);
  await page.keyboard.down("Alt");
  await page.mouse.down();
  await page.mouse.move(box.x + second.x + 20, box.y + second.y + 25, { steps: 5 });
  await page.waitForTimeout(200);
  await page.mouse.move(box.x + second.x + 27, box.y + second.y + 41, { steps: 3 });
  await expect.poll(() => shown(page)).toEqual({
    top: `${second.x + 17},${second.width}`,
    left: `${second.y + 31},${second.height}`,
    status: `secondButton (Button) X ${second.x + 17} Y ${second.y + 31} W ${second.width} H ${second.height}`,
  });
  await page.keyboard.press("Escape");
  await page.mouse.up();
  await page.keyboard.up("Alt");

  // A multi-selection: the count, and the rulers span all of it.
  await page.keyboard.press("Control+a");
  await expect(overlay).toHaveAttribute("data-selection", "firstButton,secondButton,thirdButton");
  const first = await border(page, "firstButton");
  const third = await border(page, "thirdButton");
  await expect.poll(() => shown(page)).toEqual({
    top: `${first.x},${third.x + third.width - first.x}`,
    left: `${first.y},${third.y + third.height - first.y}`,
    status: "3 controls selected",
  });
});

test("toolbar items move into the overflow menu as the window narrows, and back", async ({ page }) => {
  await openForm(page, "LayoutForm.cs");
  const toolbar = page.locator("#toolbar");
  await expect(page.locator("#overflow")).toBeHidden();
  await expect(toolbar).toHaveAttribute("data-overflow", "");

  await page.setViewportSize({ width: 360, height: 600 });
  await expect(page.locator("#overflow")).toBeVisible();
  await expect(toolbar).toHaveAttribute("data-overflow", /selection/);
  await expect(page.locator("#overflow")).toHaveAttribute("aria-expanded", "false");
  await page.locator("#overflow").click();
  await expect(page.locator("#overflow")).toHaveAttribute("aria-expanded", "true");
  await expect(page.locator("#overflow-menu [data-tool=selection]")).toBeVisible();
  // Escape closes the menu, and the button has the focus again.
  await page.keyboard.press("Escape");
  await expect(page.locator("#overflow-menu")).toBeHidden();
  await expect(page.locator("#overflow")).toBeFocused();
  await expect(page.locator("#overflow")).toHaveAttribute("aria-expanded", "false");

  // Narrower: more items go, from the end, in order.
  await page.setViewportSize({ width: 280, height: 600 });
  await expect(toolbar).toHaveAttribute("data-overflow", /^(theme,)?(zoom,)?formtheme,undo,redo,toolbox,outline,properties,taborder,visibility,code,grid,selection$/);
  // In the menu the items are a menu's: a toggle is a checked item (a check mark, no boxed button), a button an item.
  await page.locator("#overflow").click();
  const inMenu = page.locator("#overflow-menu");
  await expect(inMenu.locator("#toolbox-toggle")).toHaveAttribute("role", "menuitemcheckbox");
  await expect(inMenu.locator("#toolbox-toggle")).toHaveAttribute("aria-checked", "true");
  await expect(inMenu.locator("#outline-toggle")).toHaveAttribute("aria-checked", "false");
  await expect(inMenu.locator("#toolbox-toggle")).toHaveCSS("border-top-color", "rgba(0, 0, 0, 0)");
  await inMenu.locator("#outline-toggle").click();
  await expect(inMenu.locator("#outline-toggle")).toHaveAttribute("aria-checked", "true");
  await inMenu.locator("#outline-toggle").click();
  await expect(inMenu.locator("#code-toggle")).toHaveAttribute("role", "menuitemcheckbox");

  await page.setViewportSize({ width: 1280, height: 720 });
  await expect(page.locator("#overflow")).toBeHidden();
  await expect(page.locator("#toolbar-items [data-tool=theme]")).toBeVisible();
  // Back on the bar a toggle is a button again.
  await expect(page.locator("#toolbar-items #toolbox-toggle")).not.toHaveAttribute("role", /.*/);
});

/** Chooses a theme in the toolbar's Theme menu. */
async function chooseTheme(page: Page, choice: "auto" | "light" | "dark"): Promise<void> {
  await page.locator("#theme-button").click();
  await expect(page.locator("#theme-button")).toHaveAttribute("aria-expanded", "true");
  await page.locator(`#theme-menu [data-theme="${choice}"]`).click();
  await expect(page.locator("#theme-menu")).toBeHidden();
  await expect(page.locator(`#theme-menu [data-theme="${choice}"]`)).toHaveAttribute("aria-checked", "true");
}

test("the Theme menu re-themes the chrome and the surface", async ({ page }) => {
  await openForm(page, "LayoutForm.cs");
  await chooseTheme(page, "dark");
  await expect(page.locator("html")).toHaveAttribute("data-theme-applied", "dark");
  await expect(page.locator("html")).toHaveAttribute("data-theme", "dark");
  await expect(page.locator("#surface")).toHaveCSS("background-color", "rgb(37, 37, 38)");

  // The frame canvas around the form: the dark design area.
  await expect
    .poll(() =>
      page.evaluate(() => {
        const canvas = document.getElementById("frame") as HTMLCanvasElement;
        return [...canvas.getContext("2d")!.getImageData(canvas.width - 2, canvas.height - 2, 1, 1).data];
      }),
    )
    .toEqual([37, 37, 38, 255]);

  await chooseTheme(page, "light");
  await expect(page.locator("#surface")).toHaveCSS("background-color", "rgb(240, 240, 240)");
});

test("View Code shows the designer file, and follows the designer's edits", async ({ page }) => {
  await openForm(page, "LayoutForm.cs");
  await page.locator("#code-toggle").click();
  const view = page.locator("#code-view");
  await expect(view).toBeVisible();
  await expect(page.locator("#code-path")).toHaveText("LayoutForm.Designer.cs");
  await expect(page.locator("#code-text")).toContainText("private void InitializeComponent()");
  await expect(page.locator("#code-toggle")).toHaveAttribute("aria-pressed", "true");

  // An edit in the grid (the form's Text) shows in the open code.
  await page.locator("#code-close").click();
  await expect(view).toBeHidden();
  await page.locator("#code-toggle").click();
  const text = page.locator('#properties .property[data-name="Text"] input');
  await text.fill("Laid out");
  await text.press("Enter");
  await expect(page.locator("#code-text")).toContainText('this.Text = "Laid out";');
  await page.keyboard.press("Escape");
});

test("the toolbox's toolbar: icons only, refresh; items tell where they come from; a category folds", async ({ page }) => {
  // A view an earlier version stored with its full names (D-393 took them away): read without them, and written again.
  await page.addInitScript(() => {
    if (localStorage.getItem("winformsNT.designer.toolboxView") === null) {
      localStorage.setItem("winformsNT.designer.toolboxView", '{"fullNames":true,"iconsOnly":false}');
    }
  });
  await openForm(page, "LayoutForm.cs");
  const toolbox = page.locator("#toolbox");
  // One toolbar: the filter, then the view's toggle and Refresh; no toggle for full names.
  await expect(toolbox.locator(".toolbox-bar > .toolbox-filter")).toBeVisible();
  await expect(toolbox.locator('button[data-toggle="fullNames"]')).toHaveCount(0);
  await expect(toolbox.locator(".toolbox-bar button")).toHaveCount(2);
  const button = toolbox.locator('button[data-item="System.Windows.Forms.Button"]');
  await expect(button.locator("span")).toHaveText("Button");
  expect(await page.evaluate(() => localStorage.getItem("winformsNT.designer.toolboxView"))).toBe('{"iconsOnly":false}');
  // The tooltip is Visual Studio's: the name, the version and assembly, the provenance, then the description; the
  // type's full name is in none of its lines.
  await expect(button).toHaveAttribute("title", /^Button\nVersion \d\S* from System\.Windows\.Forms\nWinForms-NT \(package IceTeaGroup\.WinForms-NT \d.+\)\n\n.+$/);
  expect(await button.getAttribute("title")).not.toContain("System.Windows.Forms.Button");

  // A category's header folds it, and unfolds it; a filter shows its matches in a folded category too.
  const common = toolbox.locator('section[data-category="Common Controls"]');
  await common.locator("h2").click();
  await expect(common.locator("h2")).toHaveAttribute("aria-expanded", "false");
  await expect(button).toBeHidden();
  await toolbox.locator(".toolbox-filter").fill("button");
  await expect(button).toBeVisible();
  // While the filter shows the matches, a header folds nothing (the change would show only without the filter).
  await common.locator("h2").click();
  await expect(common.locator("h2")).toHaveAttribute("aria-expanded", "false");
  await expect(button).toBeVisible();
  await toolbox.locator(".toolbox-filter").fill("");
  await expect(button).toBeHidden();
  await common.locator("h2").click();
  await expect(common.locator("h2")).toHaveAttribute("aria-expanded", "true");
  await expect(button).toBeVisible();

  // The designer's own lists (the zoom, the form theme) are drawn as the panels' combo box, not with the browser's arrow.
  await expect(page.locator("#zoom-select")).toHaveCSS("appearance", "none");
  await expect(page.locator("#form-theme-select")).toHaveCSS("appearance", "none");

  await toolbox.locator('button[data-toggle="iconsOnly"]').click();
  await expect(toolbox).toHaveAttribute("data-view", "icons");
  await expect(toolbox.locator('button[data-item="System.Windows.Forms.Button"] span')).toBeHidden();
  await toolbox.locator('button[data-toggle="iconsOnly"]').click();
  await expect(toolbox).toHaveAttribute("data-view", "list");

  // Refresh rebuilds the project and lists the toolbox again.
  await toolbox.locator('button[data-action="refresh"]').click();
  await expect(page.locator("body")).toHaveAttribute("data-status-text", "Toolbox refreshed", { timeout: 120_000 });
  await expect(toolbox.locator('button[data-item="System.Windows.Forms.Button"]')).toBeVisible();
});

test("the side panels are resized by dragging their splitters; a double click restores the width", async ({ page }) => {
  await openForm(page, "LayoutForm.cs");
  await page.locator("#outline-toggle").click();
  for (const [id, sign] of [["toolbox", 1], ["outline", 1], ["properties", -1]] as const) {
    const panel = page.locator(`#${id}`);
    const splitter = page.locator(`.splitter[data-panel="${id}"]`);
    await expect(splitter).toBeVisible();
    const before = (await panel.boundingBox())!.width;
    const handle = (await splitter.boundingBox())!;
    // Toward the design area: the toolbox's and the outline's edge to the right, the properties' to the left.
    await page.mouse.move(handle.x + handle.width / 2, handle.y + handle.height / 2);
    await page.mouse.down();
    await page.mouse.move(handle.x + handle.width / 2 + 60 * sign, handle.y + handle.height / 2, { steps: 4 });
    await page.mouse.up();
    await expect.poll(async () => Math.round((await panel.boundingBox())!.width)).toBe(Math.round(before + 60));
    await splitter.dblclick();
    await expect.poll(async () => Math.round((await panel.boundingBox())!.width)).toBe(Math.round(before));
  }

  // A hidden panel hides its splitter.
  await page.locator("#outline-toggle").click();
  await expect(page.locator('.splitter[data-panel="outline"]')).toBeHidden();
});

/** How many pixels of the zoom slider, as it is drawn, have a color (to within a step of rounding per channel, or `within`). */
async function sliderPixels(page: Page, hex: string, within = 1): Promise<number> {
  const png = PNG.sync.read(await page.locator("#zoom-slider").screenshot({ animations: "disabled", scale: "css" }));
  const want = [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16));
  let count = 0;
  for (let i = 0; i < png.data.length; i += 4) {
    if (want.every((value, channel) => Math.abs(png.data[i + channel]! - value) <= within)) {
      count++;
    }
  }

  return count;
}

test("the zoom slider's thumb shows in every look: Rider's own slider colors in its Dark and Light themes, the accent elsewhere", async ({ page }) => {
  const open = async (parameters: string) => {
    const url = new URL(server.url);
    url.search = `?open=LoginForm.cs${parameters}`;
    await page.goto(url.toString());
    await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
    await expect(page.locator("#zoom-slider")).toBeEnabled();
  };

  // Rider's New UI as the IDE sends it: the focused border has the bar's own color (Dark) or white (Light), which
  // drew a thumb nobody could see when it was taken for the accent.
  const rider = {
    dark: { "ToolWindow.background": "#2b2d30", "Label.foreground": "#dfe1e5", "Component.borderColor": "#4e5157", "Component.focusedBorderColor": "#2b2d30", "Component.focusColor": "#3574f0", "Slider.buttonColor": "#9da0a8", "Slider.buttonBorderColor": "#2b2d30", "Slider.trackColor": "#5a5d63" },
    light: { "ToolWindow.background": "#f7f8fa", "Label.foreground": "#000000", "Component.borderColor": "#c9ccd6", "Component.focusedBorderColor": "#ffffff", "Component.focusColor": "#3574f0", "Slider.buttonColor": "#ffffff", "Slider.buttonBorderColor": "#818594", "Slider.trackColor": "#c9ccd6" },
  } as const;
  for (const kind of ["dark", "light"] as const) {
    await open(`&host=rider&theme=${kind}`);
    const colors = rider[kind];
    await page.evaluate(({ kind, colors }) => (window as unknown as { winformsNTReceive(message: unknown): void }).winformsNTReceive({ type: "theme", theme: kind, colors }), { kind, colors });
    await expect(page.locator("html")).toHaveAttribute("data-host-style", "rider");
    await expect(page.locator("#toolbar")).toHaveCSS("background-color", kind === "dark" ? "rgb(43, 45, 48)" : "rgb(247, 248, 250)");
    // A round thumb of 12 pixels, filled: its inside has the slider's button color; the track has its own.
    expect(await sliderPixels(page, colors["Slider.buttonColor"]), kind).toBeGreaterThan(40);
    expect(await sliderPixels(page, colors["Slider.trackColor"]), kind).toBeGreaterThan(100);
    if (kind === "light") {
      // White on a near-white bar: the gray line around it is what shows (a line of one pixel around a circle, so
      // smoothed: its darkest pixels are near the line's color).
      expect(await sliderPixels(page, colors["Slider.buttonBorderColor"], 16), kind).toBeGreaterThan(6);
    }
  }

  // VS Code (Dark Modern) and the page alone in a browser: the thumb is the accent's, as before.
  await open("&host=vscode&theme=dark");
  await expect(page.locator("html")).toHaveAttribute("data-host-style", "vscode");
  expect(await sliderPixels(page, "#0078d4")).toBeGreaterThan(40);
  await open("");
  const accent = await page.evaluate(() => {
    const probe = document.createElement("span");
    probe.style.color = "var(--p-accent)";
    document.body.append(probe);
    const [r, g, b] = getComputedStyle(probe).color.match(/\d+/g)!.map(Number);
    probe.remove();
    return "#" + [r!, g!, b!].map((v) => v.toString(16).padStart(2, "0")).join("");
  });
  expect(await sliderPixels(page, accent)).toBeGreaterThan(40);
});
