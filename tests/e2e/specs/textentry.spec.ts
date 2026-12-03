// Text typed in place, with the vendor's marker of samples/ThirdPartyControl: a click on
// a selected marker, or a character typed, opens an entry over it; "Type Here" beside it adds a marker. The page runs
// the entry (an input over the design) and sends one request when it ends; Escape sends none. While the entry is open
// the keyboard is its own: Delete deletes a character, not the marker.
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Locator, type Page } from "@playwright/test";
import { designBox } from "./view";
import { copySample, type SampleProject } from "./project";
import { startServer, type RunningServer } from "./server";

interface Rect {
  x: number;
  y: number;
  width: number;
  height: number;
}

interface GlyphJson {
  kind: string;
  componentId: string;
  rect: Rect;
}

interface AdornerJson {
  id: string;
  componentId: string;
  kind: string;
  look: string;
  rect: Rect;
  text?: { value: string; placeholder?: string; activation: string[] };
}

let project: SampleProject;
let server: RunningServer;
/** The designer file as the sample has it: every test leaves it so, saved and without changes waiting. */
let pristine: string;
/** The client area's origin on the surface (design units), found while the form is selected. */
let client: { x: number; y: number };

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("ThirdPartyControl", join("App", "App.csproj"));
  pristine = readFileSync(designerFile(), "utf8");
  server = await startServer(["--project", project.projectPath]);
});

// No test hands its changes to the next one: the file is as it was, the document has nothing unsaved, no entry is open.
test.afterEach(async ({ page }) => {
  expect(readFileSync(designerFile(), "utf8")).toBe(pristine);
  await expect(page.locator("#overlay")).not.toHaveAttribute("data-dirty", "true");
  await expect(page.locator("#surface input.text-entry")).toHaveCount(0);
});

test.afterAll(async () => {
  await server?.stop();
  project?.dispose();
});

function designerFile(): string {
  return join(project.directory, "App", "MarkersForm.Designer.cs");
}

async function glyphs(page: Page): Promise<GlyphJson[]> {
  return JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
}

async function adorner(page: Page, id: string): Promise<AdornerJson> {
  const all = JSON.parse((await page.locator("#overlay").getAttribute("data-adorners")) ?? "[]") as AdornerJson[];
  const found = all.find((a) => a.id === id);
  expect(found, `no adorner ${id}`).toBeDefined();
  return found!;
}

const center = (r: Rect): { x: number; y: number } => ({ x: r.x + r.width / 2, y: r.y + r.height / 2 });

/** The form's client size in the sample's designer file. */
const clientSize = { width: 240, height: 140 };

const entryInput = (page: Page): Locator => page.locator("#surface input.text-entry");

/** The client area's origin on the surface: the form's window is wider than it by the same frame left, right and below. */
async function clientOrigin(page: Page): Promise<{ x: number; y: number }> {
  const root = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "MarkersForm")!.rect;
  const frame = (root.width - clientSize.width) / 2;
  return { x: root.x + frame, y: root.y + root.height - frame - clientSize.height };
}

/**
 * Opens the form and selects the first marker alone, by a click on it; returns its bounds on the surface. The page
 * may still be laying out its panels after the form opened (the surface moves): the click is repeated where the
 * surface is then, until it selects the marker. A repeated click on the marker once it is selected opens its entry
 * (that is the feature): such an entry is closed again, so every test starts without one.
 */
async function openWithMarkerSelected(page: Page): Promise<Rect> {
  const url = new URL(server.url);
  url.search = "?open=MarkersForm.cs";
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  await expect(overlay).toHaveAttribute("data-selection", "MarkersForm");
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"MarkersForm:border"/);
  client = await clientOrigin(page);
  // The marker is at (12, 12) of the client area, 80 by 22.
  await expect(async () => {
    const box = await designBox(page);
    if ((await overlay.getAttribute("data-selection")) !== "marker1") {
      await page.mouse.click(box.x + client.x + 12 + 40, box.y + client.y + 12 + 11);
    }

    await expect(overlay).toHaveAttribute("data-selection", "marker1", { timeout: 1500 });
  }).toPass({ timeout: 20_000 });
  // The adorners come with the glyphs, after the selection: wait for the marker's.
  await expect(overlay).toHaveAttribute("data-adorners", /"id":"marker1:caption"/);
  if ((await entryInput(page).count()) > 0) {
    await page.keyboard.press("Escape");
  }

  await expect(entryInput(page)).toHaveCount(0);
  return (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "marker1")!.rect;
}

/** Saves and returns the designer file's text (the save's answer stamps data-saved). */
async function savedText(page: Page): Promise<string> {
  const overlay = page.locator("#overlay");
  const before = (await overlay.getAttribute("data-saved")) ?? "";
  await page.keyboard.press("Control+s");
  await expect(overlay).toHaveAttribute("data-saved", /\d+/);
  await expect(overlay).not.toHaveAttribute("data-saved", before);
  return readFileSync(designerFile(), "utf8");
}

test("a click on the selected marker opens its entry; Delete deletes a character, Enter writes the text, one Ctrl+Z restores the file", async ({ page }) => {
  expect(pristine).toContain('this.marker1.Text = "North";');
  const marker = await openWithMarkerSelected(page);
  const overlay = page.locator("#overlay");
  const box = await designBox(page);
  const caption = await adorner(page, "marker1:caption");
  expect(caption).toMatchObject({ kind: "text", look: "none", componentId: "marker1", rect: marker, text: { value: "North", activation: ["clickWhenSelected", "typing"] } });
  const at = { x: box.x + center(marker).x, y: box.y + center(marker).y };

  // A click on the marker, which is selected: the entry opens over it with its text, selected, and has the keyboard.
  await page.mouse.click(at.x, at.y);
  const input = entryInput(page);
  await expect(input).toBeFocused();
  await expect(input).toHaveValue("North");
  await expect(overlay).toHaveAttribute("data-text-entry", "marker1:caption");
  expect(await input.evaluate((e: HTMLInputElement) => [e.selectionStart, e.selectionEnd])).toEqual([0, 5]);
  const entry = (await input.boundingBox())!;
  expect(Math.abs(entry.x - (box.x + marker.x))).toBeLessThanOrEqual(1);
  expect(Math.abs(entry.y - (box.y + marker.y))).toBeLessThanOrEqual(1);
  expect(Math.abs(entry.width - marker.width)).toBeLessThanOrEqual(1);
  expect(Math.abs(entry.height - marker.height)).toBeLessThanOrEqual(1);

  // The designer's shortcuts are the input's keys now: Delete deletes a character (not the marker), the arrows move
  // the caret (not the marker), Ctrl+A selects the text (not every control), Ctrl+Z undoes the typing (not the design).
  await page.keyboard.press("Home");
  await page.keyboard.press("Delete");
  await expect(input).toHaveValue("orth");
  await page.keyboard.press("ArrowRight");
  await page.keyboard.press("Backspace");
  await expect(input).toHaveValue("rth");
  await page.keyboard.press("Control+z");
  await page.keyboard.press("Control+z");
  await expect(input).toHaveValue("North");
  await page.keyboard.press("Control+a");
  await page.keyboard.type("West");
  await expect(input).toHaveValue("West");
  await expect(overlay).toHaveAttribute("data-selection", "marker1");
  expect((await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "marker1")!.rect).toEqual(marker);
  await expect(overlay).not.toHaveAttribute("data-adorner-requests", /.*/);
  await expect(overlay).not.toHaveAttribute("data-dirty", "true");

  // Enter: one request, the entry closes, the text is written; the marker's entry now starts with it.
  await page.keyboard.press("Enter");
  await expect(input).toHaveCount(0);
  await expect(overlay).not.toHaveAttribute("data-text-entry", /.*/);
  await expect(overlay).toHaveAttribute("data-adorner-requests", "1");
  await expect.poll(async () => (await adorner(page, "marker1:caption")).text?.value).toBe("West");
  expect(await savedText(page)).toContain('this.marker1.Text = "West";');

  // Enter on a selected control is its default action again, and the keys are the designer's: one undo restores the
  // file, byte for byte.
  await page.keyboard.press("Control+z");
  await expect.poll(async () => (await adorner(page, "marker1:caption")).text?.value).toBe("North");
  expect(await savedText(page)).toBe(pristine);
});

test("a character typed opens the entry with it; Escape cancels; Tab writes and opens the next marker's entry", async ({ page }) => {
  await openWithMarkerSelected(page);
  const overlay = page.locator("#overlay");
  const input = entryInput(page);

  // Typed on the selected marker: the entry opens with the character, the caret after it.
  await page.keyboard.press("W");
  await expect(input).toBeFocused();
  await expect(input).toHaveValue("W");
  await page.keyboard.type("est");
  await expect(input).toHaveValue("West");

  // Escape: the entry closes and nothing is sent (the marker stays selected: Escape was the entry's, not the designer's).
  await page.keyboard.press("Escape");
  await expect(input).toHaveCount(0);
  await expect(overlay).toHaveAttribute("data-selection", "marker1");
  await expect(overlay).not.toHaveAttribute("data-adorner-requests", /.*/);
  await expect(overlay).not.toHaveAttribute("data-dirty", "true");
  expect((await adorner(page, "marker1:caption")).text?.value).toBe("North");

  // Typed again and ended with Tab: the text is written, and the designer names the next marker's entry, which opens
  // once that marker's adorners are here, with its text selected.
  await page.keyboard.type("Top");
  await expect(input).toHaveValue("Top");
  await page.keyboard.press("Tab");
  await expect(overlay).toHaveAttribute("data-text-entry", "marker2:caption");
  await expect(overlay).toHaveAttribute("data-selection", "marker2");
  await expect(input).toBeFocused();
  await expect(input).toHaveValue("South");
  await expect(overlay).toHaveAttribute("data-adorner-requests", "1");

  // Shift+Tab goes back, with nothing written for the unchanged text: the first marker's entry has the new text.
  await page.keyboard.press("Shift+Tab");
  await expect(overlay).toHaveAttribute("data-text-entry", "marker1:caption");
  await expect(input).toHaveValue("Top");
  await expect(overlay).toHaveAttribute("data-adorner-requests", "2");
  await page.keyboard.press("Escape");
  await expect(input).toHaveCount(0);
  const saved = await savedText(page);
  expect(saved).toContain('this.marker1.Text = "Top";');
  expect(saved).toContain('this.marker2.Text = "South";');

  // The two entries were one change of the design: one undo.
  await page.keyboard.press("Control+z");
  await expect.poll(async () => (await adorner(page, "marker1:caption")).text?.value).toBe("North");
  expect(await savedText(page)).toBe(pristine);
});

test("Type Here adds a marker and goes on with the next; a press elsewhere ends the entry; the entry follows the zoom; a drag still moves the marker", async ({ page }) => {
  const marker = await openWithMarkerSelected(page);
  const overlay = page.locator("#overlay");
  const input = entryInput(page);
  let box = await designBox(page);

  // The placeholder lies beside the marker; the pointer over it shows a text cursor.
  const typeHere = await adorner(page, "marker1:new");
  expect(typeHere).toMatchObject({ kind: "text", look: "placeholder", rect: { x: marker.x + marker.width + 6, y: marker.y, width: 70, height: marker.height }, text: { value: "", placeholder: "Type Here", activation: ["click"] } });
  await page.mouse.move(box.x + center(typeHere.rect).x, box.y + center(typeHere.rect).y);
  await expect(overlay).toHaveCSS("cursor", "text");

  // A click opens it, empty. Enter with a text: a marker is added under the last one and selected, and its own
  // "Type Here" opens (an adorner that did not exist when the entry began).
  await page.mouse.click(box.x + center(typeHere.rect).x, box.y + center(typeHere.rect).y);
  await expect(input).toBeFocused();
  await expect(input).toHaveValue("");
  await page.keyboard.type("East");
  await page.keyboard.press("Enter");
  await expect(overlay).toHaveAttribute("data-text-entry", "marker3:new");
  await expect(overlay).toHaveAttribute("data-selection", "marker3");
  await expect(input).toBeFocused();
  await expect(input).toHaveValue("");

  // The entry is where its adorner is, also zoomed: it follows the view.
  const next = await adorner(page, "marker3:new");
  expect(next.rect).toEqual({ x: typeHere.rect.x, y: marker.y + 56, width: 70, height: marker.height });
  await page.keyboard.press("Control+=");
  await expect(overlay).not.toHaveAttribute("data-zoom", "1");
  const zoom = Number(await overlay.getAttribute("data-zoom"));
  expect(zoom).toBeGreaterThan(1);
  await expect(async () => {
    const at = await designBox(page);
    const entry = (await input.boundingBox())!;
    expect(Math.abs(entry.x - (at.x + next.rect.x * zoom))).toBeLessThanOrEqual(1);
    expect(Math.abs(entry.y - (at.y + next.rect.y * zoom))).toBeLessThanOrEqual(1);
    expect(Math.abs(entry.width - next.rect.width * zoom)).toBeLessThanOrEqual(1);
    expect(Math.abs(entry.height - next.rect.height * zoom)).toBeLessThanOrEqual(1);
  }).toPass({ timeout: 5000 });
  await expect(input).toBeFocused();
  await page.keyboard.press("Control+0");
  await expect(overlay).toHaveAttribute("data-zoom", "1");

  // Typed, then a press on the form's empty area: the entry ends as when it loses the focus (the marker is added),
  // and the press selects the form.
  await page.keyboard.type("Up");
  box = await designBox(page);
  await page.mouse.click(box.x + client.x + 200, box.y + client.y + 120);
  await expect(input).toHaveCount(0);
  await expect(overlay).toHaveAttribute("data-adorner-requests", "2");
  await expect(overlay).toHaveAttribute("data-selection", "MarkersForm");
  let saved = await savedText(page);
  expect(saved).toContain('this.marker3.Text = "East";');
  expect(saved).toContain('this.marker4.Text = "Up";');

  // One undo per entry.
  await page.keyboard.press("Control+z");
  await expect(overlay).not.toHaveAttribute("data-glyphs", /"id":"marker4:/);
  saved = await savedText(page);
  expect(saved).toContain('this.marker3.Text = "East";');
  expect(saved).not.toContain("marker4");
  await page.keyboard.press("Control+z");
  expect(await savedText(page)).toBe(pristine);

  // A press on the selected marker that moves is a drag of the marker, as on any control: no entry opens.
  box = await designBox(page);
  const from = { x: box.x + center(marker).x, y: box.y + center(marker).y };
  await expect(async () => {
    if ((await overlay.getAttribute("data-selection")) !== "marker1") {
      await page.mouse.click(from.x, from.y);
    }

    await expect(overlay).toHaveAttribute("data-selection", "marker1", { timeout: 1500 });
  }).toPass({ timeout: 20_000 });
  await expect(overlay).toHaveAttribute("data-adorners", /"id":"marker1:caption"/);
  if ((await input.count()) > 0) {
    await page.keyboard.press("Escape");
  }

  const drags = Number((await overlay.getAttribute("data-drags")) ?? "0");
  await page.mouse.move(from.x, from.y);
  await page.mouse.down();
  await page.mouse.move(from.x + 40, from.y + 60, { steps: 6 });
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-drags", String(drags + 1));
  await expect(input).toHaveCount(0);
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  expect(await savedText(page)).not.toContain("this.marker1.Location = new System.Drawing.Point(12, 12);");
  await page.keyboard.press("Control+z");
  await expect.poll(async () => (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "marker1")?.rect).toEqual(marker);
  expect(await savedText(page)).toBe(pristine);
});

/**
 * Holds back what the server sends from each adorner/text request on, for a while: the page is then between an entry
 * that a key ended and its answer, as on a slow connection. Everything is passed on in order.
 */
async function delayTextAnswers(page: Page, ms: number): Promise<void> {
  await page.routeWebSocket(/.*/, (ws) => {
    const toServer = ws.connectToServer();
    let held: (string | Buffer)[] | null = null;
    ws.onMessage((message) => {
      if (typeof message === "string" && message.includes('"adorner/text"') && held === null) {
        held = [];
        setTimeout(() => {
          const release = held ?? [];
          held = null;
          release.forEach((m) => ws.send(m));
        }, ms);
      }

      toServer.send(message);
    });
    toServer.onMessage((message) => {
      if (held !== null) {
        held.push(message);
      } else {
        ws.send(message);
      }
    });
  });
}

test("typed ahead of a slow answer, the keys go to the next entry, not to the selection as it still is", async ({ page }) => {
  await delayTextAnswers(page, 700);
  await openWithMarkerSelected(page);
  const overlay = page.locator("#overlay");
  const input = entryInput(page);
  const box = await designBox(page);
  const typeHere = await adorner(page, "marker1:new");
  await page.mouse.click(box.x + center(typeHere.rect).x, box.y + center(typeHere.rect).y);
  await expect(input).toBeFocused();

  // "one", Enter, and at once "two", Enter, Delete, "three": the first answer is still on its way while the rest is
  // typed. Nothing of it acts on the first marker, which is still the selection (Delete would delete it; Enter would
  // open its code): "two" becomes the second new marker, "three" is in the entry after it.
  await page.keyboard.type("one");
  await page.keyboard.press("Enter");
  await expect(input).toHaveCount(0);
  await page.keyboard.type("two");
  await page.keyboard.press("Enter");
  await page.keyboard.press("Delete");
  await page.keyboard.type("three");
  await expect(overlay).toHaveAttribute("data-text-entry", "marker4:new", { timeout: 15_000 });
  await expect(input).toHaveValue("three");
  await expect(overlay).toHaveAttribute("data-adorner-requests", "2");
  await page.keyboard.press("Escape");
  await expect(input).toHaveCount(0);
  const saved = await savedText(page);
  expect(saved).toContain('this.marker1.Text = "North";');
  expect(saved).toContain('this.marker3.Text = "one";');
  expect(saved).toContain('this.marker4.Text = "two";');
  expect(saved).not.toContain("marker5");
  expect(saved).not.toContain("EventHandler");
  await page.keyboard.press("Control+z");
  await page.keyboard.press("Control+z");
  expect(await savedText(page)).toBe(pristine);
});

test("a press on the surface before a slow answer comes: the entry it names does not open", async ({ page }) => {
  await delayTextAnswers(page, 700);
  await openWithMarkerSelected(page);
  const overlay = page.locator("#overlay");
  const input = entryInput(page);
  const box = await designBox(page);
  const typeHere = await adorner(page, "marker1:new");
  await page.mouse.click(box.x + center(typeHere.rect).x, box.y + center(typeHere.rect).y);
  await expect(input).toBeFocused();
  await page.keyboard.type("East");
  await page.keyboard.press("Enter");
  await expect(input).toHaveCount(0);

  // The user goes on elsewhere at once: a press on the form's empty area. The answer comes later and names the new
  // marker's "Type Here"; it is not opened over what the user is doing now.
  await page.mouse.click(box.x + client.x + 200, box.y + client.y + 120);
  await expect(overlay).toHaveAttribute("data-adorner-requests", "1", { timeout: 15_000 });
  await expect(overlay).toHaveAttribute("data-selection", "MarkersForm");
  await expect(input).toHaveCount(0);
  await expect(overlay).not.toHaveAttribute("data-text-entry", /.*/);
  expect(await savedText(page)).toContain('this.marker3.Text = "East";');
  await page.keyboard.press("Control+z");
  expect(await savedText(page)).toBe(pristine);
});

test("a double click on a marker is its default action, selected or not; Enter and F2 open the caption's entry", async ({ page }) => {
  const marker = await openWithMarkerSelected(page);
  const overlay = page.locator("#overlay");
  const status = page.locator("body");
  const box = await designBox(page);

  // Enter and F2 on the selected marker are for its text (it is typed in place), not for the code.
  for (const key of ["Enter", "F2"]) {
    await page.keyboard.press(key);
    await expect(overlay).toHaveAttribute("data-text-entry", "marker1:caption");
    await expect(entryInput(page)).toHaveValue("North");
    await page.keyboard.press("Escape");
    await expect(entryInput(page)).toHaveCount(0);
  }

  await expect(status).not.toHaveAttribute("data-code", /.*/);

  // The second marker, 28 below the first, is not selected: the first click selects it, and the double click is
  // its default action whether or not its adorners were here in time for the second click. The entry the
  // second click may have opened is closed without a request.
  await page.mouse.dblclick(box.x + marker.x + 40, box.y + marker.y + 28 + 11);
  await expect(overlay).toHaveAttribute("data-selection", "marker2");
  await expect(status).toHaveAttribute("data-code", /^MarkersForm\.cs:\d+$/);
  await expect(entryInput(page)).toHaveCount(0);
  await expect(overlay).not.toHaveAttribute("data-text-entry", /.*/);
  expect(Number((await overlay.getAttribute("data-adorner-requests")) ?? "0")).toBe(0);

  // The handler it created is undone: the designer file is as it was.
  await page.keyboard.press("Control+z");
  await expect(overlay).toHaveAttribute("data-dirty", "false");
});
