// Phase 7.2: the document outline and events. Selection is shared between the outline and the surface; a drag in the
// tree and the outline's Move Up change the source; a double click (on the surface, or on an event in the grid's
// events tab) creates an event handler in the code-behind and wires it.
import { readFileSync } from "node:fs";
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

test.beforeAll(async () => {
  test.setTimeout(240_000);
  project = copySample("Corpus");
  server = await startServer(["--project", project.projectPath]);
});

test.afterAll(async () => {
  await server?.stop();
  project?.dispose();
});

async function open(page: Page, form: string, query = ""): Promise<void> {
  const url = new URL(server.url);
  url.search = `?open=${form}.cs${query}`;
  await page.goto(url.toString());
  await expect(page.locator("#overlay")).toHaveAttribute("data-ready", "true", { timeout: 180_000 });
}

async function glyphs(page: Page): Promise<GlyphJson[]> {
  return JSON.parse((await page.locator("#overlay").getAttribute("data-glyphs")) ?? "[]") as GlyphJson[];
}

async function save(page: Page, file: string): Promise<string> {
  const overlay = page.locator("#overlay");
  const before = await overlay.getAttribute("data-saved");
  await page.keyboard.press("Control+s");
  await expect(overlay).toHaveAttribute("data-saved", /\d+/);
  await expect(overlay).not.toHaveAttribute("data-saved", before ?? "");
  await expect(overlay).toHaveAttribute("data-dirty", "false");
  return readFileSync(join(project.directory, file), "utf8");
}

test("the outline's keyboard: a click leaves the keys with the tree; the arrows move the selection through the tree and Enter selects", async ({ page }) => {
  await open(page, "GroupsForm");
  const outline = page.locator("#outline");
  const tree = outline.locator(".outline-tree");
  const overlay = page.locator("#overlay");
  await page.locator("#outline-toggle").click();
  await expect(outline).toHaveAttribute("data-tree", "GroupsForm(previewPanel(previewLabel),optionsGroup(largeRadio,mediumRadio,smallRadio))");
  const borderX = async (id: string) => (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === id)?.rect.x;
  const active = () => tree.getAttribute("aria-activedescendant").then((id) => (id ? page.locator(`#${id}`).getAttribute("data-id") : null));

  // A click on a node selects the component and leaves the keyboard with the tree (7c7f342, as Visual Studio's
  // Document Outline): the row of the selection is the active one, framed.
  await outline.locator('.outline-node[data-id="smallRadio"]').click();
  await expect(overlay).toHaveAttribute("data-selection", "smallRadio");
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"smallRadio:border"/);
  await expect(tree).toBeFocused();
  expect(await active()).toBe("smallRadio");
  await expect(outline.locator('.outline-node[data-id="smallRadio"]')).toHaveCSS("outline-style", "solid");

  // The arrows move the active row and select it; the controls stay where they are and the source is unchanged.
  await page.keyboard.press("ArrowUp");
  expect(await active()).toBe("mediumRadio");
  await expect(outline.locator('.outline-node[data-id="mediumRadio"]')).toHaveCSS("outline-style", "solid");
  await expect(overlay).toHaveAttribute("data-selection", "mediumRadio");
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"mediumRadio:border"/);
  const x = (await borderX("mediumRadio"))!;
  // Left goes to the parent, and folds it; Right unfolds it and enters it; Home and End go to the ends.
  await page.keyboard.press("ArrowLeft");
  expect(await active()).toBe("optionsGroup");
  await expect(overlay).toHaveAttribute("data-selection", "optionsGroup");
  await page.keyboard.press("ArrowLeft");
  await expect(outline.locator('.outline-node[data-id="optionsGroup"]')).toHaveAttribute("aria-expanded", "false");
  await expect(outline.locator('.outline-node[data-id="largeRadio"]')).toHaveCount(0);
  expect(await active()).toBe("optionsGroup");
  await page.keyboard.press("ArrowRight");
  await expect(outline.locator('.outline-node[data-id="optionsGroup"]')).toHaveAttribute("aria-expanded", "true");
  await page.keyboard.press("ArrowRight");
  expect(await active()).toBe("largeRadio");
  await page.keyboard.press("Home");
  expect(await active()).toBe("GroupsForm");
  await page.keyboard.press("End");
  expect(await active()).toBe("smallRadio");
  await page.keyboard.press("ArrowUp");
  await page.keyboard.press("ArrowUp");
  expect(await active()).toBe("largeRadio");
  await expect(overlay).toHaveAttribute("data-selection", "largeRadio");
  // Enter selects the active row, on the surface too; the tree keeps the focus, and its selection is the active one.
  await page.keyboard.press("Enter");
  await expect(overlay).toHaveAttribute("data-selection", "largeRadio");
  await expect(outline.locator('.outline-node[data-id="largeRadio"]')).toHaveAttribute("aria-selected", "true");
  await expect(tree).toBeFocused();
  expect(await active()).toBe("largeRadio");
  await expect(outline).toHaveAttribute("data-tree", "GroupsForm(previewPanel(previewLabel),optionsGroup(largeRadio,mediumRadio,smallRadio))");
  await page.locator('.outline-node[data-id="mediumRadio"]').click();
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"mediumRadio:border"/);
  expect(await borderX("mediumRadio")).toBe(x);
});

test("the outline and the surface share the selection; a drag and Move Up change the source", async ({ page }) => {
  await open(page, "GroupsForm");
  const outline = page.locator("#outline");
  await expect(outline).toBeHidden();
  await page.locator("#outline-toggle").click();
  await expect(outline).toHaveAttribute("data-tree", "GroupsForm(previewPanel(previewLabel),optionsGroup(largeRadio,mediumRadio,smallRadio))");

  // A click in the tree selects on the surface.
  const overlay = page.locator("#overlay");
  await outline.locator('.outline-node[data-id="smallRadio"]').click();
  await expect(overlay).toHaveAttribute("data-selection", "smallRadio");

  // A click on the surface selects in the tree.
  const label = (await (async () => {
    await page.keyboard.press("Control+a");
    await expect(overlay).toHaveAttribute("data-selection", /previewPanel/);
    // The glyphs come in their own notification, after the selection: wait for the border read below.
    await expect(overlay).toHaveAttribute("data-glyphs", /"id":"previewPanel:border"/);
    return (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "previewPanel")!.rect;
  })())!;
  // Clicking a member of a multi-selection only makes it primary: select the root in the tree first.
  await outline.locator('.outline-node[data-id="GroupsForm"]').click();
  await expect(overlay).toHaveAttribute("data-selection", "GroupsForm");
  const box = await designBox(page);
  await page.mouse.click(box.x + label.x + label.width - 10, box.y + label.y + label.height - 10);
  await expect(overlay).toHaveAttribute("data-selection", "previewPanel");
  await expect(outline.locator('.outline-node[data-id="previewPanel"]')).toHaveAttribute("aria-selected", "true");

  // Move Up: smallRadio before mediumRadio.
  await outline.locator('.outline-node[data-id="smallRadio"]').click();
  await expect(overlay).toHaveAttribute("data-selection", "smallRadio");
  await outline.locator('[data-command="outline.moveUp"]').click();
  await expect(outline).toHaveAttribute("data-tree", "GroupsForm(previewPanel(previewLabel),optionsGroup(largeRadio,smallRadio,mediumRadio))");

  // A drag into the panel reparents.
  const target = outline.locator('.outline-node[data-id="previewPanel"]');
  const targetBox = (await target.boundingBox())!;
  await outline.locator('.outline-node[data-id="mediumRadio"]').dragTo(target, { targetPosition: { x: targetBox.width / 2, y: targetBox.height / 2 } });
  await expect(outline).toHaveAttribute("data-tree", "GroupsForm(previewPanel(mediumRadio,previewLabel),optionsGroup(largeRadio,smallRadio))");

  // Delete: the selected component goes.
  await outline.locator('.outline-node[data-id="largeRadio"]').click();
  await expect(overlay).toHaveAttribute("data-selection", "largeRadio");
  await outline.locator('[data-command="edit.delete"]').click();
  await expect(outline).toHaveAttribute("data-tree", "GroupsForm(previewPanel(mediumRadio,previewLabel),optionsGroup(smallRadio))");

  const source = await save(page, "GroupsForm.Designer.cs");
  expect(source).toContain("this.previewPanel.Controls.Add(this.mediumRadio);");
  expect(source).not.toContain("this.largeRadio");
});

test("with drags=pointer, a node is dragged by the pointer; Escape ends the drag and moves nothing", async ({ page }) => {
  await open(page, "GroupsForm", "&drags=pointer");
  const outline = page.locator("#outline");
  const node = (id: string) => outline.locator(`.outline-node[data-id="${id}"]`);
  await page.locator("#outline-toggle").click();
  await expect(outline).toHaveAttribute("data-tree", /^GroupsForm\(/);
  const before = (await outline.getAttribute("data-tree"))!;
  const order = (tree: string) => tree.indexOf("smallRadio") < tree.indexOf("previewLabel");
  // The mouse through the protocol: Playwright's own waits for a browser's drag after any dragstart, the page's too.
  const cdp = await page.context().newCDPSession(page);
  const mouse = (type: "mousePressed" | "mouseMoved" | "mouseReleased", x: number, y: number) =>
    cdp.send("Input.dispatchMouseEvent", { type, x, y, button: "left", buttons: type === "mouseReleased" ? 0 : 1, clickCount: 1 });
  let at = { x: 0, y: 0 };
  const drag = async () => {
    const from = (await node("smallRadio").boundingBox())!;
    const to = (await node("previewLabel").boundingBox())!;
    const start = { x: from.x + from.width / 2, y: from.y + from.height / 2 };
    at = { x: to.x + to.width / 2, y: to.y + 2 };
    await mouse("mousePressed", start.x, start.y);
    for (let i = 1; i <= 8; i++) {
      await mouse("mouseMoved", start.x + ((at.x - start.x) * i) / 8, start.y + ((at.y - start.y) * i) / 8);
    }

    await expect(node("previewLabel")).toHaveAttribute("data-drop", /.+/);
  };

  await drag();
  await page.keyboard.press("Escape");
  await expect(outline.locator("[data-drop]")).toHaveCount(0);
  await mouse("mouseReleased", at.x, at.y);
  await node("previewLabel").click();
  await expect(page.locator("#overlay")).toHaveAttribute("data-selection", "previewLabel");
  expect(await outline.getAttribute("data-tree")).toBe(before);

  await drag();
  await mouse("mouseReleased", at.x, at.y);
  await expect.poll(async () => order((await outline.getAttribute("data-tree"))!)).toBe(!order(before));
});

test("a double click creates an event handler, on the surface or in the grid's events tab", async ({ page }) => {
  await open(page, "LoginForm");
  const overlay = page.locator("#overlay");

  // The grid's events tab: a double click on cancelButton's Click. The root starts selected (its border is known
  // before Select All shows the controls').
  await expect(overlay).toHaveAttribute("data-selection", "LoginForm");
  // The glyphs come in their own notification, after the selection: wait for the border read below.
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"LoginForm:border"/);
  const root = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "LoginForm")!.rect;
  await page.keyboard.press("Control+a");
  await expect(overlay).toHaveAttribute("data-selection", /cancelButton/);
  // The glyphs follow the selection in their own notification: wait for both borders.
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"cancelButton:border"/);
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"userTextBox:border"/);
  const rects = await glyphs(page);
  const cancel = rects.find((g) => g.kind === "selectionBorder" && g.componentId === "cancelButton")!.rect;
  const text = rects.find((g) => g.kind === "selectionBorder" && g.componentId === "userTextBox")!.rect;
  const box = await designBox(page);
  // The root's empty area: only the root selected; then a click on the button selects it alone.
  await page.mouse.click(box.x + root.x + 6, box.y + root.y + root.height - 6);
  await expect(overlay).toHaveAttribute("data-selection", "LoginForm");

  await page.mouse.click(box.x + cancel.x + cancel.width / 2, box.y + cancel.y + cancel.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "cancelButton");
  const grid = page.locator("#properties");
  await grid.locator('[data-tab="events"]').click();
  await expect(grid).toHaveAttribute("data-tab", "events");
  await grid.locator('.event[data-name="Click"]').dblclick();
  // The caret lands on the handler's body line, not its signature.
  await expect(page.locator("body")).toHaveAttribute("data-code", "LoginForm.cs:19");
  await expect(grid.locator('.event[data-name="Click"] select')).toHaveValue("cancelButton_Click");

  // A double click on the text box: its default event.
  await page.mouse.click(box.x + text.x + text.width / 2, box.y + text.y + text.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "userTextBox");
  await page.mouse.dblclick(box.x + text.x + text.width / 2, box.y + text.y + text.height / 2);
  // The status names the handler until the next frame's line replaces the text; its data-code stays.
  await expect(page.locator("body")).toHaveAttribute("data-code", "LoginForm.cs:24");

  await save(page, "LoginForm.Designer.cs");
  const code = readFileSync(join(project.directory, "LoginForm.cs"), "utf8");
  expect(code).toContain("private void cancelButton_Click(object sender, EventArgs e)");
  expect(code).toContain("private void userTextBox_TextChanged(object sender, EventArgs e)");
  expect(readFileSync(join(project.directory, "LoginForm.Designer.cs"), "utf8")).toContain("this.cancelButton.Click += new System.EventHandler(this.cancelButton_Click);");
});

test("with Snap to Grid, a drag puts the control on the grid", async ({ page }) => {
  await open(page, "LoginForm");
  const overlay = page.locator("#overlay");
  const snap = page.locator("#snap-toggle");
  await snap.click();
  await expect(snap).toHaveAttribute("aria-pressed", "true");

  // Select the OK button alone (the root first: a click on a member of a multi-selection keeps it).
  const root = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "LoginForm")!.rect;
  await page.keyboard.press("Control+a");
  await expect(overlay).toHaveAttribute("data-selection", /okButton/);
  await expect(overlay).toHaveAttribute("data-glyphs", /"id":"okButton:border"/);
  const ok = (await glyphs(page)).find((g) => g.kind === "selectionBorder" && g.componentId === "okButton")!.rect;
  const box = await designBox(page);
  await page.mouse.click(box.x + root.x + 6, box.y + root.y + root.height - 6);
  await page.mouse.click(box.x + ok.x + ok.width / 2, box.y + ok.y + ok.height / 2);
  await expect(overlay).toHaveAttribute("data-selection", "okButton");

  // A drag by an odd amount: the location lands on multiples of 8.
  const from = { x: box.x + ok.x + ok.width / 2, y: box.y + ok.y + ok.height / 2 };
  await page.mouse.move(from.x, from.y);
  await page.mouse.down();
  for (let i = 1; i <= 10; i++) {
    await page.mouse.move(from.x - i * 3.3, from.y - i * 1.7);
  }

  await page.mouse.up();
  await expect(overlay).toHaveAttribute("data-dirty", "true");
  const source = await save(page, "LoginForm.Designer.cs");
  const [, x, y] = /this\.okButton\.Location = new System\.Drawing\.Point\((\d+), (\d+)\);/.exec(source)!;
  expect(Number(x) % 8).toBe(0);
  expect(Number(y) % 8).toBe(0);
});

test("the outline's eye hides a control on the surface only, and its padlock locks it; both are kept in the .resx", async ({ page }) => {
  await open(page, "GroupsForm");
  const outline = page.locator("#outline");
  await page.locator("#outline-toggle").click();
  await expect(outline).toHaveAttribute("data-tree", /previewPanel/);
  const row = (id: string) => outline.locator(`.outline-node[data-id="${id}"]`);
  // The root has neither; a control has both, off. (smallRadio: the test above deletes largeRadio and saves.)
  await expect(row("GroupsForm").locator(".outline-flag")).toHaveCount(0);
  await expect(row("previewPanel").locator(".outline-eye")).toHaveAttribute("data-state", "off");
  await expect(row("smallRadio").locator(".outline-lock")).toHaveAttribute("data-state", "off");

  await row("previewPanel").locator(".outline-eye").click();
  await expect(row("previewPanel").locator(".outline-eye")).toHaveAttribute("data-state", "own");
  await expect(row("previewLabel").locator(".outline-eye")).toHaveAttribute("data-state", "inherited");
  await expect(row("previewPanel")).toHaveAttribute("data-hidden", "");
  await row("smallRadio").locator(".outline-lock").click();
  await expect(row("smallRadio").locator(".outline-lock")).toHaveAttribute("data-state", "own");
  await page.screenshot({ path: test.info().outputPath("outline-eye-lock.png") });

  // The code is not changed: Visible is not written; the .resx (made for them) has both.
  const resx = await save(page, "GroupsForm.resx");
  expect(resx).toContain('<metadata name="previewPanel.Hidden"');
  expect(resx).toContain('<metadata name="smallRadio.Locked"');
  expect(readFileSync(join(project.directory, "GroupsForm.Designer.cs"), "utf8")).not.toContain("Visible");

  await row("previewPanel").locator(".outline-eye").click();
  await expect(row("previewPanel").locator(".outline-eye")).toHaveAttribute("data-state", "off");
  await expect(row("previewPanel")).not.toHaveAttribute("data-hidden", "");
});
