// a hidden page and a lost connection. A designer whose page is hidden (the IDE minimised, the workstation
// locked, the screen off) keeps its connection and gets no frames; a page whose connection is lost while its server
// lives (the browser closes its sockets when the computer goes to sleep) comes back by itself, without a message.
import { expect, test, type Page } from "@playwright/test";
import { copySample, type SampleProject } from "./project";
import { startServer, type RunningServer } from "./server";

let project: SampleProject;
let server: RunningServer;

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("Corpus");
  // The log says when a page is hidden and shown (debug).
  server = await startServer(["--project", project.projectPath, "--log-level", "debug"]);
});

test.afterAll(async () => {
  await server?.stop();
  project?.dispose();
});

async function openLogin(page: Page): Promise<void> {
  const url = new URL(server.url);
  url.search = "?open=LoginForm.cs";
  await page.goto(url.toString());
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
}

/** The Properties panel alone, attached to the designer's document, as an IDE's tool window shows it. */
async function openView(page: Page, panel: Page, parameters = ""): Promise<void> {
  const documentId = await page.locator("#frame").getAttribute("data-document-id");
  const url = new URL(server.url);
  url.search = `?view=properties&attach=${documentId}${parameters}`;
  await panel.goto(url.toString());
  await expect(panel.locator("#properties")).toHaveAttribute("data-components", "LoginForm");
}

/** Sets the form's Text in a property grid. */
async function setFormText(grid: Page, value: string): Promise<void> {
  const text = grid.locator('#properties .property[data-name="Text"] input');
  await text.fill(value);
  await text.press("Enter");
  await expect(text).toHaveValue(value);
}

const lines = (pattern: RegExp): number => server.log().split("\n").filter((line) => pattern.test(line)).length;

/** How long a page that is shown may leave a write untaken before its connection is given up (the server's deadline). */
const writeDeadlineMs = 30_000;

/**
 * A session must have lived this long for its page to come back by itself (reconnect.ts): a connection lost as it
 * begins is said at once, with the button, as before.
 */
const settledMs = 5500;

/** Whether the page said that its connection is lost, kept across the page's own reload. */
async function watchForLostMessage(page: Page): Promise<void> {
  await page.addInitScript(() => {
    const watch = () => {
      const lost = document.getElementById("connection-lost");
      if (!lost) {
        return;
      }

      const note = () => {
        if (!lost.hidden) {
          sessionStorage.setItem("test.lostShown", "true");
        }
      };
      new MutationObserver(note).observe(lost, { attributes: true, attributeFilter: ["hidden"] });
      note();
    };
    document.addEventListener("DOMContentLoaded", watch);
  });
}

const lostWasShown = (page: Page): Promise<boolean> => page.evaluate(() => sessionStorage.getItem("test.lostShown") === "true");

test("a designer hidden for longer than a write's deadline keeps its connection, gets no frames meanwhile, and shows what changed when it is shown again", async ({ page, context }) => {
  test.setTimeout(300_000);
  await openLogin(page);
  const panel = await context.newPage();
  await openView(page, panel);
  await page.bringToFront();
  const body = page.locator("body");
  const frames = async () => Number((await body.getAttribute("data-frames")) ?? "0");
  const before = await frames();
  expect(before).toBeGreaterThan(0);
  const hiddenBefore = lines(/is hidden: no frames are sent to it/);
  const shownBefore = lines(/is shown again/);

  // Hidden, as the page of a minimised window is: the page says so (the visibility is the test's word, as a headless
  // browser has no window to minimise). Then frozen, as a browser freezes a hidden page: it runs nothing and reads
  // nothing until it is shown.
  const become = (state: "hidden" | "visible") =>
    page.evaluate((to) => {
      Object.defineProperty(document, "visibilityState", { configurable: true, get: () => to });
      Object.defineProperty(document, "hidden", { configurable: true, get: () => to === "hidden" });
      document.dispatchEvent(new Event("visibilitychange"));
    }, state);
  await become("hidden");
  await expect.poll(() => lines(/is hidden: no frames are sent to it/), { timeout: 15_000 }).toBe(hiddenBefore + 1);
  const cdp = await context.newCDPSession(page);
  await cdp.send("Page.setWebLifecycleState", { state: "frozen" });

  // The form changes meanwhile (from the tool window, which is shown), early and late.
  await setFormText(panel, "Changed while hidden");
  await panel.waitForTimeout(writeDeadlineMs + 3000);
  await setFormText(panel, "Changed again while hidden");

  // Shown again: the same session, a frame of the form as it is now, and no word of a lost connection.
  await cdp.send("Page.setWebLifecycleState", { state: "active" });
  await page.bringToFront();
  await become("visible");
  await expect.poll(() => lines(/is shown again/), { timeout: 15_000 }).toBe(shownBefore + 1);
  await expect.poll(frames).toBeGreaterThan(before);
  await expect(body).not.toHaveAttribute("data-status", "closed");
  await expect(body).not.toHaveAttribute("data-reconnecting", "true");
  await expect(page.locator("#connection-lost")).toBeHidden();
  expect(lines(/the connection is aborted/)).toBe(0);
  const grid = page.locator("#properties");
  await expect(grid.locator('.property[data-name="Text"] input')).toHaveValue("Changed again while hidden");

  // And the designer works on: an edit in it is drawn and reaches the tool window.
  const shown = await frames();
  await setFormText(page, "Edited after it was shown");
  await expect.poll(frames).toBeGreaterThan(shown);
  await expect(panel.locator('#properties .property[data-name="Text"] input')).toHaveValue("Edited after it was shown");
  await expect(page.locator("#overlay")).toHaveAttribute("data-dirty", "true");
});

test("a page whose connection is lost while its server lives comes back by itself, without a message", async ({ page }) => {
  await watchForLostMessage(page);
  const sockets: (() => void)[] = [];
  await page.routeWebSocket(/\/ws/, (socket) => {
    socket.connectToServer();
    sockets.push(() => void socket.close({ code: 1011, reason: "closed by the test" }));
  });
  await openLogin(page);
  await page.waitForTimeout(settledMs);
  await page.evaluate(() => ((window as unknown as { firstLoad: boolean }).firstLoad = true));

  // Every socket of the page at once, as when the computer goes to sleep.
  sockets.splice(0).forEach((close) => close());

  // A new page of the same address: the form again, on a new connection.
  await expect.poll(() => page.evaluate(() => (window as unknown as { firstLoad?: boolean }).firstLoad === true).catch(() => true), { timeout: 30_000 }).toBe(false);
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  await expect(page.locator("body")).not.toHaveAttribute("data-status", "closed");
  await expect(page.locator("#connection-lost")).toBeHidden();
  expect(await lostWasShown(page)).toBe(false);
  expect(sockets.length).toBeGreaterThan(0);
  await setFormText(page, "Edited after the connection came back");
  await expect(page.locator("#overlay")).toHaveAttribute("data-dirty", "true");
});

test("while the server does not answer the page waits, says so after a while, and comes back when it answers", async ({ page }) => {
  let close: (() => void) | null = null;
  await page.routeWebSocket(/\/ws/, (socket) => {
    socket.connectToServer();
    close = () => void socket.close({ code: 1011, reason: "closed by the test" });
  });
  await openLogin(page);
  await page.waitForTimeout(settledMs);

  // The server's answers fail, as every request does while the computer falls asleep and in its first moment awake.
  const root = /^http:\/\/127\.0\.0\.1:\d+\/$/;
  await page.route(root, (route) => (route.request().method() === "HEAD" ? route.abort() : route.continue()));
  await page.evaluate(() => ((window as unknown as { firstLoad: boolean }).firstLoad = true));
  close!();
  const body = page.locator("body");
  const lost = page.locator("#connection-lost");
  await expect(body).toHaveAttribute("data-status", "closed");

  // Quiet at first: the design area waits, and nothing is said.
  await expect(body).toHaveAttribute("data-reconnecting", "true");
  await expect(lost).toBeHidden();
  await page.waitForTimeout(1500);
  await expect(lost).toBeHidden();

  // It takes long: the page says so, with its button, and goes on asking.
  await expect(lost).toBeVisible({ timeout: 20_000 });
  await expect(lost.locator("h1")).toHaveText("The connection to the designer server was lost");
  await expect(lost.locator('button[data-action="reload"]')).toHaveText("Reload");
  await expect(body).not.toHaveAttribute("data-reconnecting", "true");

  // The server answers again: the page comes back by itself, nobody presses the button.
  await page.unroute(root);
  await expect.poll(() => page.evaluate(() => (window as unknown as { firstLoad?: boolean }).firstLoad === true).catch(() => true), { timeout: 30_000 }).toBe(false);
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  await expect(page.locator("#connection-lost")).toBeHidden();
});

test("a tool window whose connection alone is lost attaches again by itself; while its document is not there it waits", async ({ page, context }) => {
  await openLogin(page);
  const panel = await context.newPage();
  await watchForLostMessage(panel);
  let close: (() => void) | null = null;
  await panel.routeWebSocket(/\/ws/, (socket) => {
    socket.connectToServer();
    close = () => void socket.close({ code: 1011, reason: "closed by the test" });
  });
  await openView(page, panel, "&host=vscode&status=host");
  await panel.waitForTimeout(settledMs);
  await panel.evaluate(() => ((window as unknown as { firstLoad: boolean }).firstLoad = true));

  close!();
  await expect.poll(() => panel.evaluate(() => (window as unknown as { firstLoad?: boolean }).firstLoad === true).catch(() => true), { timeout: 30_000 }).toBe(false);
  const grid = panel.locator("#properties");
  await expect(grid).toHaveAttribute("data-components", "LoginForm");
  await expect(panel.locator("#connection-lost")).toBeHidden();
  expect(await lostWasShown(panel)).toBe(false);
  // Attached as before: an edit in it reaches the designer.
  await setFormText(panel, "Edited in the window that came back");
  await expect(page.locator('#properties .property[data-name="Text"] input')).toHaveValue("Edited in the window that came back");

  // The designer's document is gone (its page was closed): the window does not load onto nothing. It waits, and
  // says after a while that its designer is to be reloaded.
  await panel.waitForTimeout(settledMs);
  await panel.evaluate(() => ((window as unknown as { firstLoad: boolean }).firstLoad = true));
  await page.close();
  // The server drops the document when it sees the designer's connection close, which takes a moment: the window's
  // first try to attach again (at once) must not find it still there.
  await panel.waitForTimeout(2000);
  close!();
  await expect(panel.locator("body")).toHaveAttribute("data-status", "closed");
  const lost = panel.locator("#connection-lost");
  await expect(lost).toBeVisible({ timeout: 20_000 });
  await expect(lost.locator("button")).toHaveCount(0);
  expect(await panel.evaluate(() => (window as unknown as { firstLoad?: boolean }).firstLoad)).toBe(true);
});
