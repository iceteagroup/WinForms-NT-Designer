// Phase 5: selecting on the overlay; Delete, Undo and Redo through the command shortcuts (5.1); dragging, resizing,
// snapping, the rubber band, the keyboard nudge and the drag's frame rate (5.2). Each edit is checked in the source the
// server saves. The tests share one copy of samples/Corpus: LoginForm for 5.1, DataEntryForm for 5.2.
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Page } from "@playwright/test";
import { designBox, viewScroll } from "./view";
import { copySample, repoRoot, type SampleProject } from "./project";
import { startServer, type RunningServer } from "./server";

interface GlyphJson {
  kind: string;
  componentId: string;
  isPrimary: boolean;
  rect: { x: number; y: number; width: number; height: number };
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

async function openForm(page: Page, file: string, query = ""): Promise<void> {
  const url = new URL(server.url);
  url.search = `?open=${encodeURIComponent(file)}${query}`;
  await page.goto(url.toString());
  // The first open waits for the project's first build.
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
}

async function glyphs(page: Page): Promise<GlyphJson[]> {
  return JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
}

async function borderOf(page: Page, id: string): Promise<GlyphJson["rect"]> {
  // The glyphs follow the selection in their own notification: wait for the border.
  await expect(page.locator("#overlay")).toHaveAttribute("data-glyphs", new RegExp(`"id":"${id}:border"`));
  const border = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === id);
  expect(border, `no selection border for ${id}`).toBeDefined();
  return border!.rect;
}

/** Selects All to learn where the controls are, then clicks the root's empty area so only the root is selected. */
async function locateControls(page: Page, ...ids: string[]): Promise<GlyphJson["rect"][]> {
  return locateIn(page, "LoginForm", ...ids);
}

async function locateIn(page: Page, rootId: string, ...ids: string[]): Promise<GlyphJson["rect"][]> {
  const overlay = page.locator("#overlay");
  const root = await borderOf(page, rootId);
  await page.keyboard.press("Control+a");
  await expect(overlay).toHaveAttribute("data-selection", new RegExp(ids[0]!));
  const rects = await Promise.all(ids.map((id) => borderOf(page, id)));

  // Clicking a control of a multi-selection only makes it primary (as in Visual Studio); the root's empty area resets.
  await clickAt(page, root.x + root.width - 6, root.y + root.height - 6);
  await expect(overlay).toHaveAttribute("data-selection", rootId);
  return rects;
}

async function clickAt(page: Page, x: number, y: number): Promise<void> {
  const box = await designBox(page);
  await page.mouse.click(box.x + x, box.y + y);
}

async function clickCenter(page: Page, rect: GlyphJson["rect"], modifiers: ("Control" | "Shift")[] = []): Promise<void> {
  const box = await designBox(page);
  await page.mouse.move(box.x + rect.x + rect.width / 2, box.y + rect.y + rect.height / 2);
  for (const m of modifiers) await page.keyboard.down(m);
  await page.mouse.down();
  await page.mouse.up();
  for (const m of modifiers) await page.keyboard.up(m);
}

/** The overlay's alpha at a design point (zoom 1; drawn glyphs are opaque). */
async function overlayAlpha(page: Page, designX: number, designY: number): Promise<number> {
  const scroll = await viewScroll(page);
  const [x, y] = [designX - scroll.x, designY - scroll.y];
  return page.evaluate(
    ([px, py]) => {
      const canvas = document.getElementById("overlay") as HTMLCanvasElement;
      const dpr = window.devicePixelRatio || 1;
      return canvas.getContext("2d")!.getImageData(Math.floor(px! * dpr), Math.floor(py! * dpr), 1, 1).data[3]!;
    },
    [x, y],
  );
}

test("the root starts selected; clicking selects a control and Ctrl+click adds one", async ({ page }) => {
  await openForm(page, "LoginForm.cs");
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-selection", "LoginForm");

  const [ok, cancel] = await locateControls(page, "okButton", "cancelButton");

  await clickCenter(page, ok!);
  await expect(overlay).toHaveAttribute("data-selection", "okButton");
  await borderOf(page, "okButton"); // the glyphs follow the selection in their own notification
  const handles = (await glyphs(page)).filter((g) => g.kind === "grabHandle");
  expect(handles).toHaveLength(8);
  expect(await overlayAlpha(page, ok!.x + ok!.width, ok!.y + ok!.height)).toBe(255);

  await clickCenter(page, cancel!, ["Control"]);
  await expect(overlay).toHaveAttribute("data-selection", "okButton,cancelButton");
  await expect(overlay).toHaveAttribute("data-primary", "cancelButton");
});

test("the surface takes a click while the panels are still filled; the page is ready once they are in place", async ({ page }) => {
  // The page's start, held where a loaded machine is slow: the answer to toolbox/list (asked after the editor started,
  // before the toolbox and the property grid are shown) waits until the test lets it through.
  let held: number | null = null;
  let answer: (() => void) | null = null;
  let release!: () => void;
  const released = new Promise<void>((resolve) => (release = resolve));
  await page.routeWebSocket(/.*/, (socket) => {
    const upstream = socket.connectToServer();
    socket.onMessage((message) => {
      if (typeof message === "string" && held === null) {
        const request = JSON.parse(message) as { id?: number; method?: string };
        if (request.method === "toolbox/list") {
          held = request.id!;
        }
      }

      upstream.send(message);
    });
    upstream.onMessage((message) => {
      if (typeof message === "string" && held !== null && answer === null && (JSON.parse(message) as { id?: number }).id === held) {
        answer = () => socket.send(message);
        void released.then(answer);
        return;
      }

      socket.send(message);
    });
  });

  const url = new URL(server.url);
  url.search = "?open=LoginForm.cs";
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-selection", "LoginForm", { timeout: 180_000 });
  await expect.poll(() => answer !== null).toBe(true);

  // The form is shown and the editor runs: the message of the open no longer covers the surface, and a click selects.
  await expect(page.locator("#loading")).toHaveCount(0);
  await expect(page.locator("#toolbox")).toBeHidden();
  await expect(overlay).not.toHaveAttribute("data-ready", "true");
  const [ok] = await locateControls(page, "okButton");
  await clickCenter(page, ok!);
  await expect(overlay).toHaveAttribute("data-selection", "okButton");

  // Ready is said when the panels are in place (they move the surface): not before.
  release();
  await expect(overlay).toHaveAttribute("data-ready", "true");
  await expect(page.locator("#toolbox")).toBeVisible();
  await expect(page.locator("#properties")).toBeVisible();
});

test("Delete changes the source; Undo restores it byte for byte", async ({ page }) => {
  const path = join(project.directory, "LoginForm.Designer.cs");
  const original = readFileSync(path, "utf8");
  await openForm(page, "LoginForm.cs");
  const overlay = page.locator("#overlay");
  const [cancel] = await locateControls(page, "cancelButton");
  await clickCenter(page, cancel!);
  await expect(overlay).toHaveAttribute("data-selection", "cancelButton");

  await page.keyboard.press("Delete");
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  await expect(overlay).toHaveAttribute("data-selection", "LoginForm");
  await save(page);
  const golden = readFileSync(join(repoRoot, "tests", "WinFormsNT.Designer.Serialization.Tests", "Golden", "RemoveComponent.Designer.cs"), "utf8");
  expect(readFileSync(path, "utf8")).toBe(golden);

  await page.keyboard.press("Control+z");
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  await save(page);
  expect(readFileSync(path, "utf8")).toBe(original);

  await page.keyboard.press("Control+y");
  await save(page);
  expect(readFileSync(path, "utf8")).toBe(golden);
});

async function save(page: Page): Promise<void> {
  const overlay = page.locator("#overlay");
  const before = await overlay.getAttribute("data-saved");
  await page.keyboard.press("Control+s");
  await expect(overlay).not.toHaveAttribute("data-saved", before ?? "");
  await expect(overlay).toHaveAttribute("data-dirty", "false");
}

/** Drags from one point of the overlay to another in `steps` pointer moves, with Alt held to turn snapping off. */
async function dragOn(page: Page, from: { x: number; y: number }, to: { x: number; y: number }, options: { alt?: boolean; steps?: number } = {}): Promise<void> {
  const box = await designBox(page);
  const overlay = page.locator("#overlay");
  const before = Number((await overlay.getAttribute("data-drags")) ?? "0");
  await page.mouse.move(box.x + from.x, box.y + from.y);
  if (options.alt) await page.keyboard.down("Alt");
  await page.mouse.down();
  await page.mouse.move(box.x + from.x + (to.x - from.x) / 2, box.y + from.y + (to.y - from.y) / 2, { steps: Math.max(1, Math.floor((options.steps ?? 10) / 2)) });
  // Let the drag package arrive, so the release is snapped like the frames before it.
  await page.waitForTimeout(150);
  await page.mouse.move(box.x + to.x, box.y + to.y, { steps: Math.max(1, Math.ceil((options.steps ?? 10) / 2)) });
  await page.mouse.up();
  if (options.alt) await page.keyboard.up("Alt");
  // Finished drags are counted (after drag/commit is sent).
  await expect(overlay).toHaveAttribute("data-drags", String(before + 1));
}

const center = (r: GlyphJson["rect"]) => ({ x: r.x + r.width / 2, y: r.y + r.height / 2 });

test("Ctrl+Z and Ctrl+Y undo and redo the last change", async ({ page }) => {
  const path = join(project.directory, "LoginForm.Designer.cs");
  const original = readFileSync(path, "utf8");
  await openForm(page, "LoginForm.cs");
  const overlay = page.locator("#overlay");
  const [label] = await locateControls(page, "userLabel");
  await clickCenter(page, label!);
  await expect(overlay).toHaveAttribute("data-selection", "userLabel");
  await page.keyboard.press("Delete");
  await expect(overlay).toHaveAttribute("data-selection", "LoginForm");

  await page.keyboard.press("Control+z");
  await expect.poll(async () => (await save(page), readFileSync(path, "utf8"))).toBe(original);

  await overlay.focus();
  await page.keyboard.press("Control+y");
  await expect.poll(async () => (await save(page), readFileSync(path, "utf8"))).not.toContain("this.userLabel = new");
  expect(readFileSync(path, "utf8")).not.toContain("this.userLabel = new");
});

test("a drag moves a control: it snaps to its neighbour's edge, and Alt turns snapping off", async ({ page }) => {
  const path = join(project.directory, "DataEntryForm.Designer.cs");
  await openForm(page, "DataEntryForm.cs");
  const overlay = page.locator("#overlay");
  const [picker] = await locateIn(page, "DataEntryForm", "birthPicker");
  await clickCenter(page, picker!);
  await expect(overlay).toHaveAttribute("data-selection", "birthPicker");

  // 3 pixels right: the left edge snaps back onto phoneMaskedTextBox's (x = 90), so nothing changes.
  const c = center(picker!);
  await dragOn(page, c, { x: c.x + 3, y: c.y });
  await page.waitForTimeout(300);
  expect(await overlay.getAttribute("data-dirty")).not.toBe("true");

  // The same drag with Alt moves it.
  await dragOn(page, c, { x: c.x + 3, y: c.y }, { alt: true });
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  await save(page);
  const text = readFileSync(path, "utf8");
  expect(text).toContain("this.birthPicker.Location = new System.Drawing.Point(93, 41);");
  expect(text).toContain("this.phoneMaskedTextBox.Location = new System.Drawing.Point(90, 12);");
});

test("a grab handle resizes; the arrow keys nudge", async ({ page }) => {
  const path = join(project.directory, "DataEntryForm.Designer.cs");
  await openForm(page, "DataEntryForm.cs");
  const overlay = page.locator("#overlay");
  const [comment] = await locateIn(page, "DataEntryForm", "commentTextBox");
  await clickCenter(page, comment!);
  await expect(overlay).toHaveAttribute("data-selection", "commentTextBox");

  const corner = { x: comment!.x + comment!.width, y: comment!.y + comment!.height };
  await dragOn(page, corner, { x: corner.x + 20, y: corner.y + 10 }, { alt: true });
  await expect(overlay).toHaveAttribute("data-dirty", "true");

  await page.keyboard.press("ArrowRight");
  await page.keyboard.press("Shift+ArrowDown");
  await expect.poll(async () => (await glyphs(page)).find((g) => g.kind === "selectionBorder")?.rect.height).toBe(comment!.height + 11);
  await save(page);
  const text = readFileSync(path, "utf8");
  expect(text).toContain("this.commentTextBox.Size = new System.Drawing.Size(340, 131);");
  expect(text).toContain("this.commentTextBox.Location = new System.Drawing.Point(13, 76);");
});

test("a rubber band from the form's empty area selects the controls it touches", async ({ page }) => {
  await openForm(page, "DataEntryForm.cs");
  const overlay = page.locator("#overlay");
  const [phone, birth] = await locateIn(page, "DataEntryForm", "phoneLabel", "birthLabel");

  const box = await designBox(page);
  await page.mouse.move(box.x + phone!.x - 6, box.y + phone!.y - 4);
  await page.mouse.down();
  await page.mouse.move(box.x + birth!.x + birth!.width + 2, box.y + birth!.y + birth!.height + 2, { steps: 8 });
  await page.mouse.up();

  await expect(overlay).toHaveAttribute("data-selection", "phoneLabel,birthLabel");
});

test("the client holds 60 fps during a drag", async ({ page }) => {
  await openForm(page, "DataEntryForm.cs");
  const overlay = page.locator("#overlay");
  const [comment] = await locateIn(page, "DataEntryForm", "commentTextBox");
  await clickCenter(page, comment!);
  await expect(overlay).toHaveAttribute("data-selection", "commentTextBox");

  // The longest of the browser's own frame intervals with nothing to do (16.7 ms with a 60 Hz browser; the macOS
  // runner's headless browser runs its frames every 50 to 70 ms). A move that arrives just after a frame waits for the
  // next one: at most this long.
  const idleFrame = await page.evaluate(
    () =>
      new Promise<number>((resolve) => {
        const times: number[] = [];
        const tick = (t: number) => {
          times.push(t);
          if (times.length < 61) {
            requestAnimationFrame(tick);
            return;
          }

          resolve(Math.max(...times.slice(1).map((v, i) => v - times[i]!)));
        };
        requestAnimationFrame(tick);
      }),
  );

  // The browser's frames during the drag too: on a loaded runner they get longer than the idle ones measured above,
  // and a move waits for the frame it lands in.
  await page.evaluate(() => {
    const w = window as unknown as { dragFrameTimes: number[]; stopFrameTimes: boolean };
    w.dragFrameTimes = [];
    w.stopFrameTimes = false;
    const tick = (t: number) => {
      w.dragFrameTimes.push(t);
      if (!w.stopFrameTimes) {
        requestAnimationFrame(tick);
      }
    };
    requestAnimationFrame(tick);
  });

  // 120 pointer moves; then back to the start (the commit changes nothing).
  const c = center(comment!);
  const pageBox = await designBox(page);
  await page.mouse.move(pageBox.x + c.x, pageBox.y + c.y);
  await page.mouse.down();
  for (let i = 1; i <= 120; i++) {
    await page.mouse.move(pageBox.x + c.x + (i % 40), pageBox.y + c.y + ((i * 7) % 30));
    await page.waitForTimeout(8);
  }

  await page.mouse.move(pageBox.x + c.x, pageBox.y + c.y);
  await page.mouse.up();
  const dragFrame = await page.evaluate(() => {
    const w = window as unknown as { dragFrameTimes: number[]; stopFrameTimes: boolean };
    w.stopFrameTimes = true;
    const times = w.dragFrameTimes;
    return times.length < 2 ? 0 : Math.max(...times.slice(1).map((v, i) => v - times[i]!));
  });
  const browserFrame = Math.max(idleFrame, dragFrame);
  await expect(overlay).toHaveAttribute("data-drag-frames", /\d+/);
  const frames = Number(await overlay.getAttribute("data-drag-frames"));
  const work = Number(await overlay.getAttribute("data-drag-frame-p95"));
  const latency = Number(await overlay.getAttribute("data-drag-latency-p95"));
  console.log(`Drag: ${frames} frames, work p95 ${work} ms, input-to-frame latency p95 ${latency} ms, longest browser frame ${browserFrame.toFixed(2)} ms (idle ${idleFrame.toFixed(2)}, during the drag ${dragFrame.toFixed(2)})`);
  // Holding 60 fps: each frame's work fits a 60 Hz frame, and no move waits more than one of the browser's
  // frames (plus that frame's work and 2 ms) to be drawn: no backlog, no round trip in the loop. With a 60 Hz browser
  // that is about 19 ms.
  expect(frames).toBeGreaterThan(30);
  expect(work).toBeLessThan(1000 / 60);
  expect(latency).toBeLessThan(Math.max(1000 / 60, browserFrame) + work + 2);
});

test("a toolbox item is placed with a click (default size) or a dragged rectangle", async ({ page }) => {
  const path = join(project.directory, "AboutForm.Designer.cs");
  await openForm(page, "AboutForm.cs");
  const overlay = page.locator("#overlay");
  const root = await borderOf(page, "AboutForm");
  const toolbox = page.locator("#toolbox");
  await expect(toolbox.locator('button[data-item="System.Windows.Forms.Button"]')).toBeVisible();

  // A click below the logo: a button of its default size, selected.
  await toolbox.locator('button[data-item="System.Windows.Forms.Button"]').click();
  await expect(overlay).toHaveAttribute("data-tool", "System.Windows.Forms.Button");
  await clickAt(page, root.x + 20, root.y + root.height - 20);
  await expect(overlay).toHaveAttribute("data-added", "button1");
  await expect(overlay).toHaveAttribute("data-selection", "button1");
  await expect(overlay).toHaveAttribute("data-tool", "");
  // Its top-left corner is where the click was.
  const placed = await borderOf(page, "button1");
  expect(Math.abs(placed.x - (root.x + 20))).toBeLessThanOrEqual(1);
  expect(Math.abs(placed.y - (root.y + root.height - 20))).toBeLessThanOrEqual(1);

  // A rectangle dragged to the right of it: a label of that size.
  await toolbox.locator('button[data-item="System.Windows.Forms.Label"]').click();
  const box = await designBox(page);
  await page.mouse.move(box.x + root.x + 120, box.y + root.y + root.height - 24);
  await page.mouse.down();
  await page.mouse.move(box.x + root.x + 220, box.y + root.y + root.height - 4, { steps: 5 });
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-added", "label1");

  await save(page);
  const text = readFileSync(path, "utf8");
  expect(text).toContain("this.button1 = new System.Windows.Forms.Button();");
  expect(text).toContain("this.button1.Size = new System.Drawing.Size(75, 23);");
  expect(text).toContain('this.button1.Text = "button1";');
  expect(text).toContain("this.label1.Size = new System.Drawing.Size(100, 20);");
});

test("a toolbox item dragged onto the form is placed where it is dropped", async ({ page }) => {
  const path = join(project.directory, "AboutForm.Designer.cs");
  await openForm(page, "AboutForm.cs");
  const overlay = page.locator("#overlay");
  const root = await borderOf(page, "AboutForm");
  const button = page.locator('#toolbox button[data-item="System.Windows.Forms.CheckBox"]');
  await expect(button).toBeVisible();

  // Dragged from the toolbox and dropped near the form's bottom-left corner: a check box at its default size, there.
  await button.dragTo(overlay, { targetPosition: { x: root.x + 30, y: root.y + root.height - 30 } });
  await expect(overlay).toHaveAttribute("data-added", "checkBox1");
  await expect(overlay).toHaveAttribute("data-selection", "checkBox1");
  const placed = await borderOf(page, "checkBox1");
  expect(Math.abs(placed.x - (root.x + 30))).toBeLessThan(12);
  expect(Math.abs(placed.y - (root.y + root.height - 30))).toBeLessThan(12);

  await save(page);
  expect(readFileSync(path, "utf8")).toContain("this.checkBox1 = new System.Windows.Forms.CheckBox();");
});

test("custom snap lines: a click on the ruler adds one, its marker drags it with the controls on it, a click removes it", async ({ page }) => {
  const resx = join(project.directory, "AboutForm.resx");
  await openForm(page, "AboutForm.cs");
  const overlay = page.locator("#overlay");
  const ruler = page.locator("#ruler-top");
  const [logo] = await locateIn(page, "AboutForm", "logoPicture");
  const box = await designBox(page);
  const rulerBox = (await ruler.boundingBox())!;
  // The logo's left edge on the page: a click on the ruler there adds a vertical line on it.
  const edgeX = box.x + logo!.x;
  await page.mouse.click(edgeX, rulerBox.y + rulerBox.height / 2);
  await expect(overlay).toHaveAttribute("data-guides", `v${logo!.x}`);

  // Its marker dragged 30 to the right: the line moves, and the logo (its left edge on the line) with it.
  await page.mouse.move(edgeX, rulerBox.y + rulerBox.height - 2);
  await page.mouse.down();
  await page.mouse.move(edgeX + 30, rulerBox.y + rulerBox.height - 2, { steps: 6 });
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-guides", `v${logo!.x + 30}`);
  await expect.poll(async () => (await locateIn(page, "AboutForm", "logoPicture"))[0]!.x).toBe(logo!.x + 30);

  // A click on the marker removes the line.
  await page.mouse.click(edgeX + 30, rulerBox.y + rulerBox.height - 2);
  await expect(overlay).toHaveAttribute("data-guides", "");
  await save(page);
  expect(readFileSync(resx, "utf8")).not.toContain("$this.SnapLines");
});

test("custom snap lines: a line is dragged on the surface with the controls on it, the cursor changes over it, Escape puts it back", async ({ page }) => {
  await openForm(page, "AboutForm.cs");
  const overlay = page.locator("#overlay");
  const [logo] = await locateIn(page, "AboutForm", "logoPicture");
  const box = await designBox(page);
  const ruler = (await page.locator("#ruler-top").boundingBox())!;
  const x = box.x + logo!.x;
  const inLogo = box.y + logo!.y + logo!.height / 2;
  const below = box.y + logo!.y + logo!.height + 20;
  await page.mouse.click(x, ruler.y + ruler.height / 2);
  await expect(overlay).toHaveAttribute("data-guides", `v${logo!.x}`);

  // Beside the line the cursor is the surface's, over it the one of a line that moves sideways.
  await page.mouse.move(x - 8, below);
  await expect(overlay).toHaveCSS("cursor", "default");
  await page.mouse.move(x, below);
  await expect(overlay).toHaveCSS("cursor", "col-resize");

  // Escape during the drag: the line goes back, nothing moves.
  await page.mouse.down();
  await page.mouse.move(x + 25, below, { steps: 5 });
  await expect(overlay).toHaveAttribute("data-guides", `v${logo!.x + 25}`);
  await page.keyboard.press("Escape");
  await expect(overlay).toHaveAttribute("data-guides", `v${logo!.x}`);
  await page.mouse.up();

  // Dragged: the line, and the logo on it, as one undo step.
  await page.mouse.move(x, below);
  await page.mouse.down();
  await page.mouse.move(x + 30, below, { steps: 6 });
  await expect(overlay).toHaveCSS("cursor", "col-resize");
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-guides", `v${logo!.x + 30}`);
  await expect.poll(async () => (await locateIn(page, "AboutForm", "logoPicture"))[0]!.x).toBe(logo!.x + 30);
  await page.keyboard.press("Control+z");
  await expect(overlay).toHaveAttribute("data-guides", `v${logo!.x}`);
  await expect.poll(async () => (await locateIn(page, "AboutForm", "logoPicture"))[0]!.x).toBe(logo!.x);

  // A click on the line selects what is there; with Ctrl the press is the control's, not the line's.
  await page.mouse.click(x + 1, inLogo);
  await expect(overlay).toHaveAttribute("data-selection", "logoPicture");
  await page.keyboard.down("Control");
  await page.mouse.move(x + 2, inLogo - 12);
  await expect(overlay).not.toHaveCSS("cursor", "col-resize");
  await page.keyboard.up("Control");

  // A horizontal line has the other cursor.
  const left = (await page.locator("#ruler-left").boundingBox())!;
  await page.mouse.click(left.x + left.width / 2, below);
  await expect(overlay).toHaveAttribute("data-guides", /h\d+/);
  await page.mouse.move(box.x + 200, below);
  await expect(overlay).toHaveCSS("cursor", "row-resize");
});

for (const grid of [false, true]) {
  test(`a control dragged near a custom snap line snaps to it, and the line stays drawn during the drag${grid ? ", with Snap to Grid on" : ""}`, async ({ page }) => {
    await openForm(page, "LoginForm.cs");
    const overlay = page.locator("#overlay");
    const [ok] = await locateControls(page, "okButton");
    if (grid) {
      await page.locator("#snap-toggle").click();
      await expect(page.locator("#snap-toggle")).toHaveAttribute("aria-pressed", "true");
    }

    const box = await designBox(page);
    const ruler = (await page.locator("#ruler-left").boundingBox())!;
    // A horizontal line 41 below the button's top (off the 8-pixel grid): a click on the left ruler there.
    await page.mouse.click(ruler.x + ruler.width / 2, box.y + ok!.y + 41);
    await expect(overlay).toHaveAttribute("data-guides", /^h\d+/);
    const line = Number((await overlay.getAttribute("data-guides"))!.slice(1));

    // The button dragged down so that its top comes 3 short of the line: the drag snaps it onto the line.
    const from = center(ok!);
    const to = { x: from.x, y: from.y + (line - ok!.y) - 3 };
    const before = Number((await overlay.getAttribute("data-drags")) ?? "0");
    await page.mouse.move(box.x + from.x, box.y + from.y);
    await page.mouse.down();
    await page.mouse.move(box.x + from.x, box.y + (from.y + to.y) / 2, { steps: 4 });
    await page.waitForTimeout(150);
    await page.mouse.move(box.x + to.x, box.y + to.y, { steps: 4 });
    await expect(overlay).toHaveAttribute("data-met", new RegExp(`guide:h${line}`));
    // The line is still drawn while the drag is in progress (a dash at the left of the area, away from the button).
    await expect.poll(async () => Math.max(...(await Promise.all([0, 1, 2, 3, 4, 5].map((d) => overlayAlpha(page, 2 + d, line)))))).toBeGreaterThan(0);
    await page.mouse.up();
    await expect(overlay).toHaveAttribute("data-drags", String(before + 1));
    // The dropped button stays selected: its border is where it is now, its top on the line.
    await expect.poll(async () => (await borderOf(page, "okButton")).y).toBe(line);
  });
}

test("the keyboard as in Visual Studio: Tab and Shift+Tab walk the controls, Escape selects the parent, Ctrl+arrows go to the next snap line", async ({ page }) => {
  // Other tests of this file change the form (its controls' order and places): the steps are checked relative to it.
  await openForm(page, "LoginForm.cs");
  const overlay = page.locator("#overlay");
  await locateControls(page, "okButton");
  const selection = async () => (await overlay.getAttribute("data-selection")) ?? "";
  await page.keyboard.press("Tab");
  await expect.poll(selection).not.toBe("LoginForm");
  const first = await selection();
  await page.keyboard.press("Tab");
  await expect.poll(selection).not.toBe(first);
  await page.keyboard.press("Shift+Tab");
  await expect.poll(selection).toBe(first);
  await page.keyboard.press("Escape");
  await expect.poll(selection).toBe("LoginForm");

  // Ctrl+Left moves the selected control left, by more than a pixel (to the next snap line).
  const [ok] = await locateControls(page, "okButton");
  const box = await designBox(page);
  await page.mouse.click(box.x + ok!.x + ok!.width / 2, box.y + ok!.y + ok!.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "okButton");
  await page.keyboard.press("Control+ArrowLeft");
  await expect.poll(async () => (await borderOf(page, "okButton")).x).toBeLessThan(ok!.x - 1);
});

test("a keyboard move that ends on snap lines flashes them for a moment; Shift+Escape goes back down (steps 11 and 12)", async ({ page }) => {
  await openForm(page, "LoginForm.cs");
  const overlay = page.locator("#overlay");
  const [ok] = await locateControls(page, "okButton");
  const box = await designBox(page);
  await page.mouse.click(box.x + ok!.x + ok!.width / 2, box.y + ok!.y + ok!.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "okButton");
  await expect(overlay).not.toHaveAttribute("data-flash", /./);

  // Every value data-flash takes is recorded as it changes, with the overlay's pixel on the first line listed (far
  // above the button), read in the same turn: the flash is short, and a poll from here could miss it or see it late.
  await page.evaluate(() => {
    const canvas = document.getElementById("overlay") as HTMLCanvasElement;
    const record: { value: string | null; alpha: number; at: number }[] = [];
    (window as unknown as { flashRecord: typeof record }).flashRecord = record;
    let line = NaN;
    new MutationObserver(() => {
      const value = canvas.getAttribute("data-flash");
      if (value !== null) {
        line = Number(value.split(",")[0]!.replace("guide:", "").slice(1));
      }

      const [scrollX, scrollY] = (canvas.getAttribute("data-scroll") ?? "0,0").split(",").map(Number);
      const zoom = Number(canvas.getAttribute("data-zoom") ?? "1");
      const dpr = window.devicePixelRatio || 1;
      const alpha = canvas.getContext("2d")!.getImageData(Math.floor(Math.round(line * zoom - scrollX!) * dpr), Math.floor((3 - scrollY!) * dpr), 1, 1).data[3]!;
      record.push({ value, alpha, at: performance.now() });
    }).observe(canvas, { attributes: true, attributeFilter: ["data-flash"] });
  });
  const record = () => page.evaluate(() => (window as unknown as { flashRecord: { value: string | null; alpha: number; at: number }[] }).flashRecord);

  // Ctrl+Right: to the next snap line. The flash is shown once and ended once.
  await page.keyboard.press("Control+ArrowRight");
  await expect.poll(async () => (await record()).length, { timeout: 5000 }).toBe(2);
  const [shown, ended] = await record();
  // While shown: the lines met are listed (vertical ones: "v<offset>") and drawn across the area.
  expect(shown!.value).toMatch(/^(guide:)?v\d+(\.\d+)?(,(guide:)?v\d+(\.\d+)?)*$/);
  expect(shown!.alpha).toBeGreaterThan(0);
  // Ended: the attribute is gone and so is the line, about 600 ms later.
  expect(ended!.value).toBeNull();
  expect(ended!.alpha).toBe(0);
  expect(ended!.at - shown!.at).toBeGreaterThan(500);
  expect(ended!.at - shown!.at).toBeLessThan(1500);
  // The moved button is on the first line listed: its left or its right edge (a margin line is beside a neighbour).
  const at = Number(shown!.value!.split(",")[0]!.replace("guide:", "").slice(1));
  const moved = await borderOf(page, "okButton");
  expect(moved.x).toBeGreaterThan(ok!.x);
  expect([moved.x, moved.x + moved.width]).toContain(at);

  // Escape selects the form; Shift+Escape returns to the button it left.
  await page.keyboard.press("Escape");
  await expect(overlay).toHaveAttribute("data-selection", "LoginForm");
  await page.keyboard.press("Shift+Escape");
  await expect(overlay).toHaveAttribute("data-selection", "okButton");

  // A press on the overlay ends a flash that is shown (a gesture starts): the record gets its end, the line is gone.
  await page.keyboard.press("Control+ArrowLeft");
  await page.waitForFunction(() => (window as unknown as { flashRecord: unknown[] }).flashRecord.length >= 3);
  await page.mouse.click(box.x + 3, box.y + 40);
  await expect(overlay).toHaveAttribute("data-selection", "LoginForm");
  const after = await record();
  expect(after).toHaveLength(4);
  expect(after[2]!.value).toMatch(/^(guide:)?v/);
  expect(after[3]!.value).toBeNull();
  expect(after[3]!.alpha).toBe(0);
});

test("a right click on a control selects it and shows Visual Studio's context menu", async ({ page }) => {
  await openForm(page, "LoginForm.cs");
  const overlay = page.locator("#overlay");
  const [ok] = await locateControls(page, "okButton");
  const box = await designBox(page);
  await page.mouse.click(box.x + ok!.x + ok!.width / 2, box.y + ok!.y + ok!.height / 2, { button: "right" });
  await expect(overlay).toHaveAttribute("data-selection", "okButton");
  const menu = page.locator(".context-menu");
  await expect(menu).toHaveAttribute("data-component", "okButton");
  for (const label of ["View Code", "Bring to Front", "Send to Back", "Lock Controls", "Cut", "Copy", "Paste", "Delete", "Properties", "Select 'LoginForm'"]) {
    await expect(menu.getByRole(label === "Lock Controls" ? "menuitemcheckbox" : "menuitem", { name: label })).toBeVisible();
  }

  // Select 'LoginForm': the container around the button.
  await menu.getByRole("menuitem", { name: "Select 'LoginForm'" }).click();
  await expect(overlay).toHaveAttribute("data-selection", "LoginForm");
  await expect(menu).toHaveCount(0);
});

test("the toolbar's buttons show their tooltips, drawn by the page; the page is in the host's language", async ({ page }) => {
  await openForm(page, "LoginForm.cs", "&lang=it-IT");
  await expect(page.locator("#snap-toggle")).toHaveAttribute("title", "Allinea alla griglia");
  await page.locator("#snap-toggle").hover();
  await expect(page.locator(".tooltip")).toHaveText("Allinea alla griglia");
  await page.mouse.move(0, 0);
  await expect(page.locator(".tooltip")).toHaveCount(0);
});

test("a double click on a toolbox item adds it to the form at once", async ({ page }) => {
  await openForm(page, "AboutForm.cs");
  const overlay = page.locator("#overlay");
  await page.locator('#toolbox button[data-item="System.Windows.Forms.Label"]').dblclick();
  await expect(overlay).toHaveAttribute("data-added", /^label\d+$/);
  const name = (await overlay.getAttribute("data-added"))!;
  await expect(overlay).toHaveAttribute("data-selection", name);
  // No tool stays armed.
  await expect(overlay).toHaveAttribute("data-tool", "");
});

test("without the browser's drag and drop (an IDE's browser), a toolbox item dragged with the pointer is placed where it is released", async ({ page }) => {
  await openForm(page, "AboutForm.cs");
  const overlay = page.locator("#overlay");
  const root = await borderOf(page, "AboutForm");
  const button = page.locator('#toolbox button[data-item="System.Windows.Forms.RadioButton"]');
  await expect(button).toBeVisible();
  // Rider's off-screen browser starts no HTML drag: the buttons are made not draggable, so only the pointer events remain.
  await page.evaluate(() => document.querySelectorAll<HTMLElement>("#toolbox button[data-item]").forEach((b) => (b.draggable = false)));

  const from = (await button.boundingBox())!;
  const box = await designBox(page);
  const to = { x: box.x + root.x + 40, y: box.y + root.y + root.height - 40 };
  await page.mouse.move(from.x + from.width / 2, from.y + from.height / 2);
  await page.mouse.down();
  await page.mouse.move(to.x, to.y, { steps: 8 });
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-added", "radioButton1");
  const placed = await borderOf(page, "radioButton1");
  expect(Math.abs(placed.x - (root.x + 40))).toBeLessThan(4);
  expect(Math.abs(placed.y - (root.y + root.height - 40))).toBeLessThan(4);
});

test("a toolbox drag the web view never gives back places nothing at the next click", async ({ page }) => {
  await openForm(page, "AboutForm.cs");
  const overlay = page.locator("#overlay");
  const before = await overlay.getAttribute("data-added");
  // WebKitGTK starts the browser's drag without cancelling the pointer, and an Avalonia window takes the drop.
  await page.evaluate(() => {
    for (const type of ["pointercancel", "dragover", "drop"]) {
      window.addEventListener(type, (e) => e.stopImmediatePropagation(), { capture: true });
    }
  });
  const root = await borderOf(page, "AboutForm");
  const box = await designBox(page);
  const from = (await page.locator('#toolbox button[data-item="System.Windows.Forms.RadioButton"]').boundingBox())!;
  const to = { x: box.x + root.x + 40, y: box.y + root.y + root.height - 40 };
  await page.mouse.move(from.x + from.width / 2, from.y + from.height / 2);
  await page.mouse.down();
  await page.mouse.move(to.x, to.y, { steps: 8 });
  await page.mouse.up();
  await page.mouse.click(to.x, to.y);
  await expect(overlay).toHaveAttribute("data-selection", "AboutForm");
  expect(await overlay.getAttribute("data-added")).toBe(before);
});

test("with drags=pointer, a toolbox item is placed where it is released and the browser starts no drag", async ({ page }) => {
  await openForm(page, "AboutForm.cs", "&drags=pointer");
  const overlay = page.locator("#overlay");
  await page.evaluate(() => window.addEventListener("pointercancel", () => (document.body.dataset["nativeDrag"] = "true"), true));
  const root = await borderOf(page, "AboutForm");
  const box = await designBox(page);
  const from = (await page.locator('#toolbox button[data-item="System.Windows.Forms.CheckBox"]').boundingBox())!;
  const to = { x: box.x + root.x + 40, y: box.y + root.y + root.height - 40 };
  await page.mouse.move(from.x + from.width / 2, from.y + from.height / 2);
  await page.mouse.down();
  await page.mouse.move(to.x, to.y, { steps: 8 });
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-added", /^checkBox\d+$/);
  const placed = await borderOf(page, (await overlay.getAttribute("data-added"))!);
  expect(Math.abs(placed.x - (root.x + 40))).toBeLessThan(4);
  expect(Math.abs(placed.y - (root.y + root.height - 40))).toBeLessThan(4);
  await expect(page.locator("body")).not.toHaveAttribute("data-native-drag", "true");
});

test("Ctrl+C and Ctrl+V paste a copy, renamed and offset from the original", async ({ page }) => {
  const path = join(project.directory, "AboutForm.Designer.cs");
  await openForm(page, "AboutForm.cs");
  const overlay = page.locator("#overlay");
  const [close] = await locateIn(page, "AboutForm", "closeButton");
  await clickCenter(page, close!);
  await expect(overlay).toHaveAttribute("data-selection", "closeButton");

  await page.keyboard.press("Control+c");
  await page.keyboard.press("Control+v");
  // The copy is named after its type: button1, or the next free number where an earlier test of this
  // file left a button1 on the form in the shared server.
  await expect(overlay).toHaveAttribute("data-selection", /^button\d+$/);
  const copy = (await overlay.getAttribute("data-selection"))!;
  await save(page);
  const text = readFileSync(path, "utf8");
  expect(text.match(new RegExp(`this\\.${copy} = new `, "g"))).toHaveLength(1);
  expect(text).toContain(`this.${copy}.Location = new System.Drawing.Point(241, 96);`);
  expect(text).toContain(`this.${copy}.Text = "Close";`);
});

test("a smart tag's property changes the source (Phase 6.2)", async ({ page }) => {
  const path = join(project.directory, "DataEntryForm.Designer.cs");
  await openForm(page, "DataEntryForm.cs");
  const overlay = page.locator("#overlay");
  const [comment] = await locateIn(page, "DataEntryForm", "commentTextBox");
  await clickCenter(page, comment!);
  await expect(overlay).toHaveAttribute("data-selection", "commentTextBox");

  // The smart tag beside the text box's top-right corner (the glyphs follow the selection in their own notification).
  await expect.poll(async () => (await glyphs(page)).some((g) => g.kind === "smartTag" && g.componentId === "commentTextBox")).toBe(true);
  const tag = (await glyphs(page)).find((g) => g.kind === "smartTag" && g.componentId === "commentTextBox");
  expect(tag, "no smart tag for the text box").toBeDefined();
  const box = await designBox(page);
  await page.mouse.click(box.x + tag!.rect.x + 7, box.y + tag!.rect.y + 7);
  const panel = page.locator("#smart-tag");
  await expect(panel).toBeVisible();
  await expect(panel).toHaveAttribute("data-component", "commentTextBox");

  // The text box is multiline already: unticking writes Multiline = false... and ticking again restores the file.
  const checkbox = panel.locator("input[type=checkbox]");
  await expect(checkbox).toBeChecked();
  const before = readFileSync(path, "utf8");
  await checkbox.uncheck();
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  await save(page);
  expect(readFileSync(path, "utf8")).not.toContain("this.commentTextBox.Multiline = true;");
  await expect(panel.locator("input[type=checkbox]")).not.toBeChecked();
  await panel.locator("input[type=checkbox]").check();
  await save(page);
  expect(readFileSync(path, "utf8")).toBe(before);

  await page.keyboard.press("Escape");
  await expect(panel).toBeHidden();
});

test("the toolbox shows icons and filters its items as you type", async ({ page }) => {
  await openForm(page, "AboutForm.cs");
  const toolbox = page.locator("#toolbox");
  await expect(toolbox.locator('button[data-item="System.Windows.Forms.Button"] svg[data-icon="Button"]')).toBeVisible();
  await expect(toolbox.locator('button[data-item="System.Windows.Forms.Timer"] svg[data-icon="Timer"]')).toHaveCount(1);

  const filter = toolbox.locator("input.toolbox-filter");
  await filter.fill("box");
  await expect(toolbox.locator('button[data-item="System.Windows.Forms.ListBox"]')).toBeVisible();
  await expect(toolbox.locator('button[data-item="System.Windows.Forms.Button"]')).toBeHidden();
  // A category with no match is hidden; Escape clears the filter.
  await expect(toolbox.locator('section[data-category="Components"]')).toBeHidden();
  await filter.press("Escape");
  await expect(toolbox.locator('button[data-item="System.Windows.Forms.Button"]')).toBeVisible();
  await expect(toolbox.locator('section[data-category="Components"]')).toBeVisible();
});

test("a paste into another container centers the copy there, with the next tab index", async ({ page }) => {
  const path = join(project.directory, "GroupsForm.Designer.cs");
  await openForm(page, "GroupsForm.cs");
  const overlay = page.locator("#overlay");
  const [group, panel] = await locateIn(page, "GroupsForm", "optionsGroup", "previewPanel");
  // The radio button in the group box, copied; then the panel's empty area: the panel is the paste's target.
  await clickAt(page, group!.x + 32, group!.y + 33);
  await expect(overlay).toHaveAttribute("data-selection", "smallRadio");
  await page.keyboard.press("Control+c");
  await clickAt(page, panel!.x + panel!.width - 20, panel!.y + panel!.height - 20);
  await expect(overlay).toHaveAttribute("data-selection", "previewPanel");

  await page.keyboard.press("Control+v");
  await expect(overlay).toHaveAttribute("data-selection", "radioButton1");
  await save(page);
  const text = readFileSync(path, "utf8");
  expect(text).toContain("this.previewPanel.Controls.Add(this.radioButton1);");
  // The panel's display rectangle is 240 by 204 at (8, 6) (its client area less the padding), and the radio button is
  // about 54 by 19 (it sizes itself to its text, so its live size is the font's): centered within a few pixels.
  const at = /this\.radioButton1\.Location = new System\.Drawing\.Point\((\d+), (\d+)\);/.exec(text);
  expect(at, "the copy's Location").not.toBeNull();
  expect(Math.abs(Number(at![1]) - 101)).toBeLessThanOrEqual(4);
  expect(Math.abs(Number(at![2]) - 98)).toBeLessThanOrEqual(4);
  expect(text).toContain("this.radioButton1.TabIndex = 1;");
  // The original stays where it was.
  expect(text).toContain("this.smallRadio.Location = new System.Drawing.Point(12, 24);");
});

test("a Ctrl-drag copies: the original stays, the copy is selected, one Undo removes it; a Ctrl+click still toggles", async ({ page }) => {
  const path = join(project.directory, "LayoutForm.Designer.cs");
  const original = readFileSync(path, "utf8");
  const count = (text: string) => (text.match(/= new System\.Windows\.Forms\.Button\(\);/g) ?? []).length;
  expect(count(original)).toBe(3);
  await openForm(page, "LayoutForm.cs");
  const overlay = page.locator("#overlay");
  const [first, second] = await locateIn(page, "LayoutForm", "firstButton", "secondButton");
  await clickCenter(page, first!);
  await expect(overlay).toHaveAttribute("data-selection", "firstButton");
  await borderOf(page, "firstButton");

  // A plain drag begun, Ctrl pressed on the way: the overlay shows the copy cursor, and the release copies.
  const box = await designBox(page);
  const from = center(first!);
  const drags = Number((await overlay.getAttribute("data-drags")) ?? "0");
  await page.keyboard.down("Alt");
  await page.mouse.move(box.x + from.x, box.y + from.y);
  await page.mouse.down();
  await page.mouse.move(box.x + from.x + 10, box.y + from.y + 30, { steps: 4 });
  await page.waitForTimeout(150);
  await page.keyboard.down("Control");
  await expect(overlay).toHaveAttribute("data-drag-copy", "true");
  await expect(overlay).toHaveCSS("cursor", "copy");
  await page.mouse.move(box.x + from.x + 20, box.y + from.y + 60, { steps: 4 });
  await page.mouse.up();
  await page.keyboard.up("Control");
  await page.keyboard.up("Alt");
  await expect(overlay).toHaveAttribute("data-drags", String(drags + 1));
  await expect(overlay).toHaveAttribute("data-drag-copies", "1");
  await expect(overlay).not.toHaveAttribute("data-drag-copy", "true");

  // Two of them now: the original where it was, the copy 20 right and 60 down, selected.
  await expect(overlay).toHaveAttribute("data-selection", "button1");
  await save(page);
  let text = readFileSync(path, "utf8");
  expect(count(text)).toBe(4);
  expect(text).toContain("this.firstButton.Location = new System.Drawing.Point(12, 15);");
  expect(text).toContain("this.button1.Location = new System.Drawing.Point(32, 75);");
  expect(text).toContain("this.button1.TabIndex = 3;");

  // One Undo: one again, the file as it was.
  await page.keyboard.press("Control+z");
  await save(page);
  text = readFileSync(path, "utf8");
  expect(text).toBe(original);

  // A Ctrl press on a selected control, dragged: the whole selection is copied (the press alone changes nothing).
  await clickCenter(page, first!);
  await expect(overlay).toHaveAttribute("data-selection", "firstButton");
  await clickCenter(page, second!, ["Control"]);
  await expect(overlay).toHaveAttribute("data-selection", "firstButton,secondButton");
  await borderOf(page, "secondButton");
  const at = center(second!);
  await page.keyboard.down("Control");
  await page.keyboard.down("Alt");
  await page.mouse.move(box.x + at.x, box.y + at.y);
  await page.mouse.down();
  await page.mouse.move(box.x + at.x + 4, box.y + at.y + 20, { steps: 4 });
  await page.waitForTimeout(150);
  await page.mouse.move(box.x + at.x + 8, box.y + at.y + 40, { steps: 4 });
  await page.mouse.up();
  await page.keyboard.up("Alt");
  await page.keyboard.up("Control");
  await expect(overlay).toHaveAttribute("data-drag-copies", "2");
  await expect(overlay).toHaveAttribute("data-selection", /^(button1,button2|button2,button1)$/);
  await save(page);
  text = readFileSync(path, "utf8");
  expect(count(text)).toBe(5);
  expect(text).toContain("this.secondButton.Location = new System.Drawing.Point(100, 41);");
  // Pasted copies are named after their type: which copy is button1 is the paste's order.
  expect(text).toMatch(/this\.button[12]\.Location = new System\.Drawing\.Point\(108, 81\);/);
  expect(text).toMatch(/this\.button[12]\.Location = new System\.Drawing\.Point\(20, 55\);/);
  await page.keyboard.press("Control+z");
  await save(page);
  expect(readFileSync(path, "utf8")).toBe(original);

  // Without a drag, Ctrl+click on a selected control still takes it out of the selection.
  await clickCenter(page, first!);
  await expect(overlay).toHaveAttribute("data-selection", "firstButton");
  await clickCenter(page, second!, ["Control"]);
  await expect(overlay).toHaveAttribute("data-selection", "firstButton,secondButton");
  await borderOf(page, "secondButton");
  await clickCenter(page, second!, ["Control"]);
  await expect(overlay).toHaveAttribute("data-selection", "firstButton");
  expect(await overlay.getAttribute("data-drag-copies")).toBe("2");
});
