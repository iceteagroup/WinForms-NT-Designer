// Phase 1 "Done when": the server starts in standalone mode and the web client completes session/initialize.
import { expect, test } from "@playwright/test";
import { startServer, type RunningServer } from "./server";

let server: RunningServer;

test.beforeAll(async () => {
  server = await startServer();
});

test.afterAll(async () => {
  await server?.stop();
});

test("the web client completes session/initialize", async ({ page }) => {
  const consoleErrors: string[] = [];
  page.on("console", (message) => {
    if (message.type() === "error") {
      consoleErrors.push(message.text());
    }
  });

  await page.goto(server.url);

  const status = page.locator("body");
  await expect(status).toHaveAttribute("data-status", "ready");
  await expect(status).toHaveAttribute("data-status-text", /Connected · protocol v\d+ · server \d+\.\d+\.\d+/);
  // The page has no status line: its state is the body's attributes, and nothing of it is shown.
  await expect(page.locator("#status, .statusbar, footer")).toHaveCount(0);
  await expect(page.locator("#connection-lost")).toBeHidden();
  await expect(page.locator("#notice")).toBeHidden();
  await expect(page.locator("#frame")).toBeVisible();
  expect(consoleErrors).toEqual([]);
});

test("a wrong token is refused and explained", async ({ page }) => {
  await page.goto(server.url.replace(/#token=.*/, "#token=not-the-token"));

  const status = page.locator("body");
  await expect(status).toHaveAttribute("data-status", "error");
  await expect(status).toHaveAttribute("data-status-text", /session token/);
  // Said over the page, as nothing of it works: why, and Reload.
  const lost = page.locator("#connection-lost");
  await expect(lost).toBeVisible();
  await expect(lost.locator("h1")).toHaveText("The designer could not connect to its server");
  await expect(lost.locator(".detail")).toContainText("session token");
  await expect(lost.locator('button[data-action="reload"]')).toBeVisible();
});

test("a page without a token says how to open the designer", async ({ page }) => {
  await page.goto(`http://127.0.0.1:${server.port}/`);

  await expect(page.locator("body")).toHaveAttribute("data-status", "error");
  await expect(page.locator("body")).toHaveAttribute("data-status-text", /No session token/);
});

// A page whose server still answers comes back by itself (hiddenpage.spec.ts). This is the server that does
// not: the page says so, and its button is what is left.
test("a connection that closes while the server does not answer is said over the page, and Reload connects again", async ({ page }) => {
  // The page's socket goes through the test, which can close it as a server that went away does.
  let close: (() => void) | null = null;
  await page.routeWebSocket(/\/ws/, (socket) => {
    socket.connectToServer();
    close = () => void socket.close({ code: 1011, reason: "closed by the test" });
  });
  await page.goto(server.url);
  const body = page.locator("body");
  await expect(body).toHaveAttribute("data-status", "ready");
  const lost = page.locator("#connection-lost");
  await expect(lost).toBeHidden();

  const root = /^http:\/\/127\.0\.0\.1:\d+\/$/;
  await page.route(root, (route) => (route.request().method() === "HEAD" ? route.abort() : route.continue()));
  close!();
  await expect(body).toHaveAttribute("data-status", "closed");
  // At once for a session that had only just begun; after the page has asked the server for a while otherwise.
  await expect(lost).toBeVisible({ timeout: 20_000 });
  await expect(lost.locator("h1")).toHaveText("The connection to the designer server was lost");
  await expect(lost.locator(".detail")).toContainText("The connection to the designer server closed");
  const reload = lost.locator('button[data-action="reload"]');
  await expect(reload).toHaveText("Reload");
  await expect(reload).toBeFocused();
  // A modal alert: named and described, and the rest of the page inert under it.
  await expect(lost).toHaveAttribute("role", "alertdialog");
  await expect(lost).toHaveAttribute("aria-modal", "true");
  await expect(lost).toHaveAttribute("aria-labelledby", "connection-lost-title");
  await expect(lost).toHaveAttribute("aria-describedby", "connection-lost-detail");
  expect(await page.locator("#workspace").evaluate((e) => (e as HTMLElement).inert)).toBe(true);

  // Reload asks the server first: while it does not answer, the page stays and says so.
  await reload.click();
  await expect(lost.locator(".detail")).toHaveText("The designer server does not answer. Start it again, then reload.");
  await expect(lost).toBeVisible();
  await page.unroute(root);

  await reload.click();
  await expect(body).toHaveAttribute("data-status", "ready");
  await expect(lost).toBeHidden();
});

test("a protocol version mismatch is a hard error with both versions", async ({ page }) => {
  await page.goto(`http://127.0.0.1:${server.port}/`);

  const response = await page.evaluate(async ({ port, token }) => {
    const socket = new WebSocket(`ws://127.0.0.1:${port}/ws?token=${encodeURIComponent(token)}`);
    await new Promise((resolve, reject) => {
      socket.onopen = resolve;
      socket.onerror = reject;
    });
    const reply = new Promise<string>((resolve) => (socket.onmessage = (event) => resolve(String(event.data))));
    socket.send(JSON.stringify({ jsonrpc: "2.0", id: 1, method: "session/initialize", params: { protocolVersion: 999, dpr: 1, theme: "light", host: "standalone" } }));
    const text = await reply;
    socket.close();
    return JSON.parse(text) as { error: { code: number; message: string } };
  }, { port: server.port, token: server.token });

  expect(response.error.code).toBe(-32001);
  expect(response.error.message).toContain("999");
  expect(response.error.message).toMatch(/speaks version \d+/);
});

test("the session token is not sent to the server outside the WebSocket", async ({ page }) => {
  const requested: string[] = [];
  page.on("request", (request) => requested.push(request.url()));

  await page.goto(server.url);
  await expect(page.locator("body")).toHaveAttribute("data-status", "ready");

  const leaks = requested.filter((url) => url.includes(server.token) && !url.startsWith("ws:"));
  expect(leaks).toEqual([]);
});
