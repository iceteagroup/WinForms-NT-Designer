// Drop slots and the insertion mark, with the corpus' FlowForm
// (flowLayoutPanel1 docked at the bottom, right to left: firstButton, secondButton, thirdButton from the right) and
// LayoutGridForm (tableLayoutPanel1 fills the form; the cell in column 0, row 2 is free). A control dragged over a
// layout panel shows where it will go (the overlay's data-mark: x,y,width,height in design units) and goes there.
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Page } from "@playwright/test";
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

let project: SampleProject;
let server: RunningServer;
const pristine = new Map<string, string>();

const designerFile = (form: string): string => join(project.directory, `${form}.Designer.cs`);

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("Corpus");
  for (const form of ["FlowForm", "LayoutGridForm"]) {
    pristine.set(form, readFileSync(designerFile(form), "utf8"));
  }

  server = await startServer(["--project", project.projectPath]);
});

// No test hands its changes to the next one: the files are as they were, and the open document has nothing unsaved.
test.afterEach(async ({ page }) => {
  for (const [form, text] of pristine) {
    expect(readFileSync(designerFile(form), "utf8")).toBe(text);
  }

  await expect(page.locator("#overlay")).not.toHaveAttribute("data-dirty", "true");
});

test.afterAll(async () => {
  await server?.stop();
  project?.dispose();
});

async function glyphs(page: Page): Promise<GlyphJson[]> {
  return JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
}

/**
 * Opens a form and returns where its client area is on the surface, from the form's border: its window is wider than
 * its client area by the same frame left, right and below.
 */
async function open(page: Page, form: string, clientSize: { width: number; height: number }): Promise<{ x: number; y: number }> {
  const url = new URL(server.url);
  url.search = `?open=${form}.cs`;
  await page.goto(url.toString());
  const overlay = page.locator("#overlay");
  await expect(overlay).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
  await expect(overlay).toHaveAttribute("data-selection", form);
  await expect(overlay).toHaveAttribute("data-glyphs", new RegExp(`"id":"${form}:border"`));
  const root = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === form)!.rect;
  const frame = (root.width - clientSize.width) / 2;
  return { x: root.x + frame, y: root.y + root.height - frame - clientSize.height };
}

/** Selects a control by a click at a design point inside it (repeated while the page still lays out) and returns its bounds. */
async function select(page: Page, id: string, at: { x: number; y: number }): Promise<Rect> {
  const overlay = page.locator("#overlay");
  await expect(async () => {
    const box = await designBox(page);
    await page.mouse.click(box.x + at.x, box.y + at.y);
    await expect(overlay).toHaveAttribute("data-selection", id, { timeout: 1500 });
  }).toPass({ timeout: 20_000 });
  await expect(overlay).toHaveAttribute("data-glyphs", new RegExp(`"id":"${id}:border"`));
  return (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === id)!.rect;
}

/** Saves and returns the designer file's text (the save's answer stamps data-saved). */
async function savedText(page: Page, form: string): Promise<string> {
  const overlay = page.locator("#overlay");
  const before = (await overlay.getAttribute("data-saved")) ?? "";
  await page.keyboard.press("Control+s");
  await expect(overlay).toHaveAttribute("data-saved", /\d+/);
  await expect(overlay).not.toHaveAttribute("data-saved", before);
  return readFileSync(designerFile(form), "utf8");
}

const mark = (r: Rect): string => `${r.x},${r.y},${r.width},${r.height}`;

/** The Controls.Add statements of the flow, in the file's order. */
const flowOrder = (text: string): string[] => [...text.matchAll(/this\.flowLayoutPanel1\.Controls\.Add\(this\.(\w+)\);/g)].map((m) => m[1]!);

/** The three buttons of FlowForm, each selected once to learn its bounds; the third stays selected. */
async function openFlow(page: Page): Promise<{ first: Rect; second: Rect; third: Rect }> {
  // The form's client area is 300 x 192; the flow is its last 41 rows, the buttons 9 below its top.
  const client = await open(page, "FlowForm", { width: 300, height: 192 });
  const y = client.y + 151 + 9 + 11;
  const first = await select(page, "firstButton", { x: client.x + 213 + 37, y });
  const second = await select(page, "secondButton", { x: client.x + 132 + 37, y });
  const third = await select(page, "thirdButton", { x: client.x + 51 + 37, y });
  expect(first).toMatchObject({ width: 75, height: 23 });
  return { first, second, third };
}

test("a control dragged over a flow panel shows a bar where it will go, and is dropped there; one Ctrl+Z restores the file", async ({ page }) => {
  expect(flowOrder(pristine.get("FlowForm")!)).toEqual(["firstButton", "secondButton", "thirdButton"]);
  const { first, second, third } = await openFlow(page);
  const overlay = page.locator("#overlay");
  const box = await designBox(page);
  const y = first.y + 11;

  // No mark before a drag; pressed on the third button and dragged to the right half of the first one: the bar is
  // at the first button's right, where the right-to-left flow begins.
  await expect(overlay).not.toHaveAttribute("data-mark", /./);
  await page.mouse.move(box.x + third.x + 37, box.y + y);
  await page.mouse.down();
  await page.mouse.move(box.x + first.x + first.width - 10, box.y + y, { steps: 8 });
  await expect(overlay).toHaveAttribute("data-mark", mark({ x: first.x + first.width + 2, y: first.y, width: 2, height: 23 }));

  // Over the left half of the first button: between the first and the second. Then back.
  await page.mouse.move(box.x + first.x + 10, box.y + y, { steps: 4 });
  await expect(overlay).toHaveAttribute("data-mark", mark({ x: second.x + second.width + 2, y: second.y, width: 2, height: 23 }));
  // Outside the panel (on the form): no slot, no mark.
  await page.mouse.move(box.x + first.x + 10, box.y + first.y - 60, { steps: 4 });
  await expect(overlay).not.toHaveAttribute("data-mark", /./);
  await page.mouse.move(box.x + first.x + first.width - 10, box.y + y, { steps: 4 });
  await expect(overlay).toHaveAttribute("data-mark", mark({ x: first.x + first.width + 2, y: first.y, width: 2, height: 23 }));

  const drags = Number((await overlay.getAttribute("data-drags")) ?? "0");
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-drags", String(drags + 1));
  await expect(overlay).not.toHaveAttribute("data-mark", /./);
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  expect(flowOrder(await savedText(page, "FlowForm"))).toEqual(["thirdButton", "firstButton", "secondButton"]);

  await page.keyboard.press("Control+z");
  expect(await savedText(page, "FlowForm")).toBe(pristine.get("FlowForm"));
});

test("a Ctrl-drag into a flow panel puts the copy where the bar is; the original stays", async ({ page }) => {
  const { first, second, third } = await openFlow(page);
  const overlay = page.locator("#overlay");
  const box = await designBox(page);
  const y = first.y + 11;

  await page.mouse.move(box.x + third.x + 37, box.y + y);
  await page.mouse.down();
  await page.mouse.move(box.x + first.x + 10, box.y + y, { steps: 8 });
  await expect(overlay).toHaveAttribute("data-mark", mark({ x: second.x + second.width + 2, y: second.y, width: 2, height: 23 }));
  await page.keyboard.down("Control");
  await expect(overlay).toHaveAttribute("data-drag-copy", "true");
  await page.mouse.up();
  await page.keyboard.up("Control");
  await expect(overlay).toHaveAttribute("data-selection", "button1");
  await expect(overlay).not.toHaveAttribute("data-mark", /./);
  expect(flowOrder(await savedText(page, "FlowForm"))).toEqual(["firstButton", "button1", "secondButton", "thirdButton"]);

  await page.keyboard.press("Control+z");
  expect(await savedText(page, "FlowForm")).toBe(pristine.get("FlowForm"));
});

test("a toolbox item dragged over a flow panel shows the bar, and is added there", async ({ page }) => {
  const { first, second } = await openFlow(page);
  const overlay = page.locator("#overlay");
  const box = await designBox(page);
  const y = first.y + 11;

  const item = (await page.locator('#toolbox button[data-item="System.Windows.Forms.Button"]').boundingBox())!;
  await page.mouse.move(item.x + item.width / 2, item.y + item.height / 2);
  await page.mouse.down();
  await page.mouse.move(box.x + first.x + 10, box.y + y, { steps: 10 });
  await page.mouse.move(box.x + first.x + 12, box.y + y, { steps: 2 });
  await expect(overlay).toHaveAttribute("data-mark", mark({ x: second.x + second.width + 2, y: second.y, width: 2, height: 23 }));
  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-added", "button1");
  await expect(overlay).not.toHaveAttribute("data-mark", /./);
  expect(flowOrder(await savedText(page, "FlowForm"))).toEqual(["firstButton", "button1", "secondButton", "thirdButton"]);

  await page.keyboard.press("Control+z");
  expect(await savedText(page, "FlowForm")).toBe(pristine.get("FlowForm"));
});

test("a control dragged over a table shows the cell it will take, and takes it", async ({ page }) => {
  expect(pristine.get("LayoutGridForm")).toContain("this.tableLayoutPanel1.Controls.Add(this.saveButton, 1, 2);");
  // The table fills the client area (400 x 250): columns 90 and the rest, rows 30, the rest and 35.
  const client = await open(page, "LayoutGridForm", { width: 400, height: 250 });
  const overlay = page.locator("#overlay");
  // The save button is anchored to the right of its cell: at (322, 220), 75 x 23.
  const save = await select(page, "saveButton", { x: client.x + 322 + 37, y: client.y + 220 + 11 });
  const box = await designBox(page);

  await page.mouse.move(box.x + save.x + 10, box.y + save.y + 10);
  await page.mouse.down();
  // Over the free cell of the last row: its box.
  await page.mouse.move(box.x + client.x + 40, box.y + client.y + 250 - 15, { steps: 8 });
  await expect(overlay).toHaveAttribute("data-mark", mark({ x: client.x, y: client.y + 215, width: 90, height: 35 }));
  // Over the first cell (taken by the name label): a control of the table may swap with it.
  await page.mouse.move(box.x + client.x + 40, box.y + client.y + 15, { steps: 6 });
  await expect(overlay).toHaveAttribute("data-mark", mark({ x: client.x, y: client.y, width: 90, height: 30 }));
  await page.mouse.move(box.x + client.x + 40, box.y + client.y + 250 - 15, { steps: 6 });
  await expect(overlay).toHaveAttribute("data-mark", mark({ x: client.x, y: client.y + 215, width: 90, height: 35 }));
  await page.mouse.up();
  await expect(overlay).not.toHaveAttribute("data-mark", /./);
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  expect(await savedText(page, "LayoutGridForm")).toContain("this.tableLayoutPanel1.Controls.Add(this.saveButton, 0, 2);");

  await page.keyboard.press("Control+z");
  expect(await savedText(page, "LayoutGridForm")).toBe(pristine.get("LayoutGridForm"));
});

test("two controls dragged together over a flow panel show no mark: only one dragged alone gets a place", async ({ page }) => {
  const { first, second, third } = await openFlow(page);
  const overlay = page.locator("#overlay");
  const box = await designBox(page);
  const y = first.y + 11;

  // The third button is selected; Shift+click adds the second. Pressed on the second, both are dragged.
  await page.keyboard.down("Shift");
  await page.mouse.click(box.x + second.x + 37, box.y + y);
  await page.keyboard.up("Shift");
  await expect(overlay).toHaveAttribute("data-selection", /^(thirdButton,secondButton|secondButton,thirdButton)$/);
  await page.mouse.move(box.x + second.x + 37, box.y + y);
  await page.mouse.down();
  await page.mouse.move(box.x + first.x + 10, box.y + y, { steps: 8 });
  // The drag shows (its frames record the lines met), without a mark.
  await expect(overlay).toHaveAttribute("data-met", /.*/);
  await page.mouse.move(box.x + first.x + 14, box.y + y, { steps: 2 });
  await expect(overlay).not.toHaveAttribute("data-mark", /./);
  await page.keyboard.press("Escape");
  await page.mouse.up();
  expect(third.width).toBe(75);
});
