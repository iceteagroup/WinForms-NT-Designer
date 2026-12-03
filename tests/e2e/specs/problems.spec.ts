// what the designer shows when a form cannot be loaded as written. A form without InitializeComponent gets the
// error page (why, by file and line, and what to do); a form with a syntax error still opens, with the problems bar
// (the syntax error at its line, and the project's failed build, which the designer works around).
import { readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Page } from "@playwright/test";
import { copySample, type SampleProject } from "./project";
import { startServer, type RunningServer } from "./server";

let project: SampleProject;
let server: RunningServer;

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("Corpus");
  const login = join(project.directory, "LoginForm.Designer.cs");
  writeFileSync(login, readFileSync(login, "utf8").replace("private void InitializeComponent()", "private void InitializeComponents()"));
  const about = join(project.directory, "AboutForm.Designer.cs");
  writeFileSync(about, readFileSync(about, "utf8").replace("this.logoPicture.TabIndex = 0;", "this.logoPicture.TabIndex = 0"));
  server = await startServer(["--project", project.projectPath]);
});

test.afterAll(async () => {
  await server?.stop();
  project?.dispose();
});

async function open(page: Page, file: string): Promise<void> {
  const url = new URL(server.url);
  url.search = `?open=${encodeURIComponent(file)}`;
  await page.goto(url.toString());
}

test("a form that cannot be loaded shows why, by file and line, and how to go on", async ({ page }) => {
  await open(page, "LoginForm.cs");
  const error = page.locator("#load-error");
  await expect(error).toBeVisible({ timeout: 180_000 });
  await expect(error.locator("h1")).toHaveText("LoginForm.cs cannot be shown in the designer");
  await expect(error).toContainText("The designer could not load LoginForm.Designer.cs.");
  // the page says the errors must be resolved first, lists each error in a card, and offers no Ignore and
  // Continue when there is no form to show.
  await expect(error).toContainText("To prevent possible data loss before loading the designer, the following errors must be resolved:");
  await expect(error.locator('button[data-action="continue"]')).toHaveCount(0);
  const reason = error.locator('.error-item[data-code="WFD4005"]');
  await expect(reason).toContainText("The file has no InitializeComponent method.");
  await expect(reason.locator(".place")).toHaveText("LoginForm.Designer.cs");
  await expect(error.locator('button[data-action="retry"]')).toBeVisible();
  await expect(error.locator('button[data-action="rebuild"]')).toBeVisible();
});

test("a syntax error in the form shows the error page in place of the designer; the form is shown on request", async ({ page }) => {
  await open(page, "AboutForm.cs");
  const error = page.locator("#load-error");
  await expect(error).toBeVisible({ timeout: 180_000 });
  // In place of the designer: no side panels, no problems bar over a half-loaded form.
  await expect(page.locator("#toolbox")).toBeHidden();
  await expect(page.locator("#properties")).toBeHidden();
  await expect(page.locator("#problems")).toBeHidden();
  await expect(error.locator("h1")).toHaveText("AboutForm.cs cannot be shown in the designer");

  // The syntax error once (the build and the designer both find it), at its line; and the failed build.
  const text = readFileSync(join(project.directory, "AboutForm.Designer.cs"), "utf8");
  const line = text.slice(0, text.indexOf("this.logoPicture.TabIndex = 0")).split("\n").length;
  const place = error.locator(`.error-instances .place[data-line="${line}"]`, { hasText: "AboutForm.Designer.cs" });
  await expect(place).toHaveCount(1);
  // The lines around it, the line marked.
  await expect(error.locator(`.error-excerpt .here[data-line="${line}"]`)).toContainText("this.logoPicture.TabIndex = 0");
  // The warnings are folded under the errors.
  await expect(error.locator('.error-page-others .problem-list li[data-code="WFD3005"]')).toContainText("The project did not build");
  // Going on says what it costs.
  await expect(error.locator(".error-page-continue")).toContainText("may result in the loss of data");

  // The place is a link: the source, at the line, marked.
  await place.click();
  const code = page.locator("#code-view");
  await expect(code).toBeVisible();
  await expect(page.locator("#code-path")).toHaveText(`AboutForm.Designer.cs:${line}`);
  await expect(page.locator(`#code-text .line.here[data-line="${line}"]`)).toContainText("this.logoPicture.TabIndex = 0");
  await page.locator("#code-close").click();
  await expect(code).toBeHidden();

  // Show the form anyway: the designer, with the problems bar.
  await error.locator('button[data-action="continue"]').click();
  await expect(error).toBeHidden();
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true");
  const bar = page.locator("#problems");
  await expect(bar).toBeVisible();
  await expect(bar).toHaveAttribute("data-severity", "error");
  await bar.locator('button[data-action="dismiss"]').click();
  await expect(bar).toBeHidden();
});
