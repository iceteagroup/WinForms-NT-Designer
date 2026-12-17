// the designer during a build. samples/SlowBuild waits in each build, so the status
// bar shows the build's progress; a build the page asked for offers Cancel, and the form can be worked on meanwhile.
import { writeFileSync } from "node:fs";
import { join } from "node:path";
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

/** How long the builds that start from now on wait. */
function setWait(seconds: number): void {
  writeFileSync(join(project.directory, "SlowBuild.local.props"), `<Project>\n  <PropertyGroup>\n    <SlowBuildSeconds>${seconds}</SlowBuildSeconds>\n  </PropertyGroup>\n</Project>\n`);
}

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("SlowBuild");
  setWait(6);
  server = await startServer(["--project", project.projectPath]);
});

test.afterAll(async () => {
  await server?.stop();
  project?.dispose();
});

async function borderOf(page: Page, id: string): Promise<GlyphJson["rect"]> {
  await expect(page.locator("#overlay")).toHaveAttribute("data-glyphs", new RegExp(`"id":"${id}:border"`));
  const glyphs = JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
  return glyphs.find((g) => g.kind === "selectionBorder" && g.componentId === id)!.rect;
}

test("the first build shows its progress, without Cancel; a build of the page can be cancelled, and the form is usable meanwhile", async ({ page }) => {
  const url = new URL(server.url);
  url.search = "?open=SlowForm.cs";
  await page.goto(url.toString());

  // The server's first build: the page waits for it and says where it is. It is not the page's request: no Cancel.
  // The progress is on the designer's toolbar (the page has no status line), and only while a build runs.
  const progress = page.locator("#toolbar #build-progress");
  await expect(page.locator("#status, .statusbar")).toHaveCount(0);
  await expect(progress.locator(".build-text")).toHaveText(/^Building the project… \d+ s/, { timeout: 120_000 });
  await expect(progress.locator(".build-cancel")).toBeHidden();
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  await expect(progress).toBeHidden();

  // Where the controls are (Select All shows every control's border); the root's empty area then resets the selection.
  const root = await borderOf(page, "SlowForm");
  await page.keyboard.press("Control+a");
  await expect(overlay).toHaveAttribute("data-selection", /okButton/);
  const button = await borderOf(page, "okButton");
  const label = await borderOf(page, "waitLabel");
  const origin = await designBox(page);
  await page.mouse.click(origin.x + root.x + root.width - 6, origin.y + root.y + root.height - 6);
  await expect(overlay).toHaveAttribute("data-selection", "SlowForm");

  // The toolbox's Refresh builds the project: the progress line, with Cancel.
  setWait(120);
  await page.locator('#toolbox button[data-action="refresh"]').click();
  await expect(progress.locator(".build-text")).toHaveText(/^Building the project… \d+ s/, { timeout: 60_000 });
  await expect(progress.locator(".build-cancel")).toBeVisible();

  // The form is worked on while the build runs: a click selects a control, and the property grid follows.
  const box = await designBox(page);
  await page.mouse.click(box.x + label.x + label.width / 2, box.y + label.y + label.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "waitLabel");
  await page.mouse.click(box.x + button.x + button.width / 2, box.y + button.y + button.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "okButton");
  await expect(page.locator("#properties")).toHaveAttribute("data-components", "okButton");
  await expect(progress.locator(".build-text")).toHaveText(/^Building the project… \d+ s/);

  // Cancel ends the build long before its wait is over.
  await progress.locator(".build-cancel").click();
  await expect(progress).toBeHidden({ timeout: 30_000 });
  await expect(page.locator("body")).toHaveAttribute("data-status-text", "The build was cancelled");
  // Alone in a browser the page says so itself, in a notice that can be closed.
  const notice = page.locator("#notice");
  await expect(notice).toBeVisible();
  await expect(notice.locator(".notice-text")).toHaveText("The build was cancelled");
  await expect(notice).toHaveAttribute("data-severity", "info");
  // It stands on the toolbar, over the foot of the surface: neither the toolbar nor the rulers are under it, and nothing moved.
  const bar = (await notice.boundingBox())!;
  const corner = (await page.locator("#ruler-corner").boundingBox())!;
  const toolbar = (await page.locator("#toolbar").boundingBox())!;
  expect(Math.abs(bar.y + bar.height - toolbar.y)).toBeLessThan(1);
  expect(bar.y).toBeGreaterThan(corner.y + corner.height);
  expect(await designBox(page)).toEqual(box);
  await page.locator("#ruler-corner").click();
  await notice.locator(".notice-close").click();
  await expect(notice).toBeHidden();

  // And the next build runs to its end.
  setWait(0);
  await page.locator('#toolbox button[data-action="refresh"]').click();
  await expect(page.locator("body")).toHaveAttribute("data-status-text", "Toolbox refreshed", { timeout: 120_000 });
  await expect(progress).toBeHidden();
});
