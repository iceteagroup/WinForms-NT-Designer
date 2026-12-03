import { defineConfig, devices } from "@playwright/test";

export default defineConfig({
  testDir: "specs",
  // The first open of a form builds the project (minutes on a slow runner): the helpers wait up to 180 s for it, so a
  // test, not only its file's beforeAll, needs this much.
  timeout: 240_000,
  retries: 0,
  workers: 1,
  reporter: [["list"]],
  use: {
    trace: "off",
    screenshot: "only-on-failure",
  },
  projects: [{ name: "chromium", use: { ...devices["Desktop Chrome"] } }],
});
