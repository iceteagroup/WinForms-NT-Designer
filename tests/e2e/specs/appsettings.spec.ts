// The Application Settings dialog of the corpus' SettingsBoundForm: (New...) chosen from a property's list shows the
// New Application Setting dialog over it, once the list has closed; its Cancel closes it and puts the choice back.
import { expect, test, type Locator, type Page } from "@playwright/test";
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

/** Opens the Application Settings dialog of userTextBox from (ApplicationSettings)'s (PropertyBinding) row. */
async function openSettings(page: Page): Promise<Locator> {
  const url = new URL(server.url);
  url.search = "?open=SettingsBoundForm.cs";
  await page.goto(url.toString());
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  const grid = page.locator("#properties");
  await grid.locator("select.properties-component").selectOption("userTextBox");
  await grid.locator('.property[data-name="(ApplicationSettings)"] .property-expand').click();
  await grid.locator('.property[data-name="(ApplicationSettings).(PropertyBinding)"] button.property-editor').click();
  const popup = page.locator("#editor-popup");
  await expect(popup).toHaveAttribute("data-painted-seq", /\d+/);
  return popup;
}

test("(New...) shows its dialog with the list closed, and the dialog's Cancel closes it", async ({ page }) => {
  test.setTimeout(240_000);
  const popup = await openSettings(page);
  const canvases = popup.locator("canvas");
  await expect(canvases).toHaveCount(1);
  const surface = (await canvases.first().boundingBox())!;
  // The dialog's points at 100%: the first property's list (AcceptsReturn), its (New...) item, the new dialog's Cancel.
  const at = (x: number, y: number) => page.mouse.click(surface.x + x, surface.y + y);
  await at(290, 82);
  await expect(canvases).toHaveCount(2);
  await at(240, 120);
  // The New Application Setting dialog alone over the dialog: the list is gone.
  await expect.poll(async () => (await canvases.last().boundingBox())?.height ?? 0).toBeGreaterThan(150);
  await expect(canvases).toHaveCount(2);
  await at(358, 270);
  await expect(canvases).toHaveCount(1);
});
