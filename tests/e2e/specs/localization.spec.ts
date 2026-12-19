// Localization by language: the root's Language row in the grid shows a Localizable
// form in a culture; the toolbar says which, the toolbox is greyed with the reason and the structural commands are
// disabled; a text typed then goes to that language's file, and (Default) shows the neutral text again.
import { existsSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Page } from "@playwright/test";
import { copySample, type SampleProject } from "./project";
import { startServer, type RunningServer } from "./server";

let project: SampleProject;
let server: RunningServer;

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("Corpus");
  server = await startServer(["--project", project.projectPath]);
});

// The rows the Layout block takes over (Location, Size, Anchor...) are listed too: Show all on, as a user who turned it
// on has it. The block's own test turns it off.
test.beforeEach(async ({ context }) => {
  await context.addInitScript(() => localStorage.setItem("winformsNT.designer.propertyShowAll", "true"));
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
  await expect(page.locator("#properties")).toHaveAttribute("data-components", form);
}

/** Selects a component with the grid's combo and waits for the server's selection (not for a time). */
async function select(page: Page, id: string): Promise<void> {
  const grid = page.locator("#properties");
  await grid.locator("select.properties-component").selectOption(id);
  await expect(page.locator("#overlay")).toHaveAttribute("data-selection", id);
  await expect(grid).toHaveAttribute("data-components", id);
}

/** Chooses a language in the root's Language row; the page hears document/languageChanged. */
async function chooseLanguage(page: Page, language: string): Promise<void> {
  await select(page, "LocalizedForm");
  const row = page.locator('#properties .property[data-name="Language"] select');
  await row.selectOption(language);
  if (language === "(Default)") {
    await expect(page.locator("body")).not.toHaveAttribute("data-language", /.+/);
  } else {
    await expect(page.locator("body")).toHaveAttribute("data-language", language);
  }
}

const file = (name: string) => join(project.directory, name);

test("Italian in the grid: the texts change, a new text goes to the Italian file, (Default) shows the neutral text again", async ({ page }) => {
  await open(page, "LocalizedForm");
  const grid = page.locator("#properties");
  const overlay = page.locator("#overlay");
  const chip = page.locator("#language-chip");
  const toolboxItem = page.locator('#toolbox button[data-item="System.Windows.Forms.Button"]');
  const text = grid.locator('.property[data-name="Text"] input');
  const neutral = readFileSync(file("LocalizedForm.resx"), "utf8");
  const designer = readFileSync(file("LocalizedForm.Designer.cs"), "utf8");

  // The default language: no chip, the toolbox works, the row says (Default) and offers Italian first.
  await expect(chip).toBeHidden();
  await expect(toolboxItem).toBeEnabled();
  const row = grid.locator('.property[data-name="Language"] select');
  await expect(row).toHaveValue("(Default)");
  expect(await row.locator("option").evaluateAll((options) => options.slice(0, 2).map((o) => (o as HTMLOptionElement).value))).toEqual(["(Default)", "it"]);
  await select(page, "helloButton");
  await expect(text).toHaveValue("Hello");
  await expect(grid.locator('.property[data-name="Language"]')).toHaveCount(0);

  // Italian: the chip names it, the button's text is the Italian file's.
  await chooseLanguage(page, "it");
  await expect(chip).toBeVisible();
  await expect(chip).toHaveText("Language: Italian");
  await expect(chip).toHaveAttribute("data-language", "it");
  await expect(chip).toHaveAttribute("title", /Switch Language to \(Default\)/);
  await expect(overlay).not.toHaveAttribute("data-dirty", "true");
  await select(page, "helloButton");
  await expect(text).toHaveValue("Salve");
  await expect(grid.locator('.property[data-name="Size"] input').first()).toHaveValue("90, 23");

  // The toolbox is greyed, with the reason; nothing is armed by a click.
  await expect(toolboxItem).toBeDisabled();
  await expect(toolboxItem).toHaveAttribute("title", "Switch Language to (Default) to add components.");
  await expect(page.locator("#toolbox .toolbox-note")).toHaveText("Switch Language to (Default) to add components.");
  await expect(page.locator("#toolbox")).toHaveAttribute("data-disabled", "");

  // The structural commands are disabled: Delete does nothing (the button stays selected and the file unchanged).
  await page.locator("#ruler-corner").click();
  await page.locator("body").evaluate(() => (document.activeElement as HTMLElement | null)?.blur());
  await page.keyboard.press("Delete");
  await select(page, "LocalizedForm");
  await select(page, "helloButton");
  await expect(text).toHaveValue("Salve");
  await expect(overlay).not.toHaveAttribute("data-dirty", "true");

  // A new text, typed in Italian.
  await text.fill("Ciao");
  await text.press("Enter");
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  await expect(text).toHaveValue("Ciao");

  // (Default): the neutral text is back, the chip goes and the toolbox works again.
  await chooseLanguage(page, "(Default)");
  await expect(chip).toBeHidden();
  await expect(toolboxItem).toBeEnabled();
  await expect(toolboxItem).not.toHaveAttribute("title", "Switch Language to (Default) to add components.");
  await expect(page.locator("#toolbox .toolbox-note")).toHaveCount(0);
  await select(page, "helloButton");
  await expect(text).toHaveValue("Hello");

  // Saved: only the Italian file changed.
  const before = await overlay.getAttribute("data-saved");
  await page.locator("#ruler-corner").click();
  await page.locator("body").evaluate(() => (document.activeElement as HTMLElement | null)?.blur());
  await page.keyboard.press("Control+s");
  await expect(overlay).toHaveAttribute("data-saved", /\d+/);
  await expect(overlay).not.toHaveAttribute("data-saved", before ?? "");
  await expect(overlay).toHaveAttribute("data-dirty", "false");
  expect(readFileSync(file("LocalizedForm.it.resx"), "utf8")).toContain("<value>Ciao</value>");
  expect(readFileSync(file("LocalizedForm.resx"), "utf8")).toBe(neutral);
  expect(readFileSync(file("LocalizedForm.Designer.cs"), "utf8")).toBe(designer);

  // Italian again: the text typed is there.
  await chooseLanguage(page, "it");
  await select(page, "helloButton");
  await expect(text).toHaveValue("Ciao");
});

test("a tool window's toolbox follows the language; a form that is not Localizable has no Language row", async ({ page, context }) => {
  await open(page, "LocalizedForm");
  const documentId = await page.locator("#frame").getAttribute("data-document-id");
  const view = await context.newPage();
  const url = new URL(server.url);
  url.search = `?view=toolbox&attach=${documentId}`;
  await view.goto(url.toString());
  const item = view.locator('#toolbox button[data-item="System.Windows.Forms.Button"]');
  await expect(item).toBeEnabled();

  await chooseLanguage(page, "it");
  await expect(item).toBeDisabled();
  await expect(view.locator("#toolbox .toolbox-note")).toHaveText("Switch Language to (Default) to add components.");

  // A view that attaches while Italian is shown starts disabled.
  const late = await context.newPage();
  await late.goto(url.toString());
  await expect(late.locator('#toolbox button[data-item="System.Windows.Forms.Button"]')).toBeDisabled();
  await late.close();

  await chooseLanguage(page, "(Default)");
  await expect(item).toBeEnabled();
  await view.close();

  // No file was created by looking.
  expect(existsSync(file("LocalizedForm.fr.resx"))).toBe(false);

  await open(page, "LoginForm");
  await expect(page.locator('#properties .property[data-name="Language"]')).toHaveCount(0);
  await expect(page.locator("#language-chip")).toBeHidden();
});

test("the grid lists cultures by their display names, and the toolbar's chip opens the same list and chooses", async ({ page }) => {
  await open(page, "LocalizedForm");
  const grid = page.locator("#properties");
  const chip = page.locator("#language-chip");
  const list = page.locator(".select-popup");
  const row = grid.locator('.property[data-name="Language"] select');
  const text = grid.locator('.property[data-name="Text"] input');

  // The row: display names, as the usual drop-down; the values are the culture names the files have.
  expect(await row.locator("option").evaluateAll((options) => options.slice(0, 2).map((o) => [(o as HTMLOptionElement).value, (o as HTMLOptionElement).text]))).toEqual([
    ["(Default)", "(Default)"],
    ["it", "Italian"],
  ]);
  await expect(row.locator('option[value="it-IT"]')).toHaveText("Italian (Italy)");
  const values = await row.locator("option").evaluateAll((options) => options.map((o) => (o as HTMLOptionElement).value));

  // The chip, shown in Italian: a click opens the row's list under it, the shown language marked.
  await chooseLanguage(page, "it");
  await expect(chip).toHaveText("Language: Italian");
  await chip.click();
  await expect(list).toBeVisible();
  await expect(chip).toHaveAttribute("aria-expanded", "true");
  expect(await list.locator(".select-item").evaluateAll((items) => items.map((i) => (i as HTMLElement).dataset["value"]))).toEqual(values);
  await expect(list.locator('.select-item[aria-selected="true"]')).toHaveText("Italian");

  // Escape closes it and changes nothing; a second click on the chip closes it too.
  await page.keyboard.press("Escape");
  await expect(list).toHaveCount(0);
  await expect(page.locator("body")).toHaveAttribute("data-language", "it");
  await chip.click();
  await expect(list).toBeVisible();
  await chip.click();
  await expect(list).toHaveCount(0);

  // French (France), found by typing: the form is shown in it (no French file: the neutral texts), the grid follows.
  await chip.click();
  await list.locator("input").fill("french (fra");
  await page.keyboard.press("Enter");
  await expect(page.locator("body")).toHaveAttribute("data-language", "fr-FR");
  await expect(chip).toHaveText("Language: French (France)");
  await expect(list).toHaveCount(0);
  await select(page, "helloButton");
  await expect(text).toHaveValue("Hello");
  await select(page, "LocalizedForm");
  await expect(row).toHaveValue("fr-FR");

  // (Default) from the chip: the chip goes, the toolbox works, the row says (Default).
  await chip.click();
  await list.locator('.select-item[data-value="(Default)"]').click();
  await expect(page.locator("body")).not.toHaveAttribute("data-language", /.+/);
  await expect(chip).toBeHidden();
  await expect(page.locator('#toolbox button[data-item="System.Windows.Forms.Button"]')).toBeEnabled();
  await expect(row).toHaveValue("(Default)");
  await expect(page.locator("#overlay")).not.toHaveAttribute("data-dirty", "true");
});
