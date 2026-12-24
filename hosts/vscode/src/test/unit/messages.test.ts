// The bridge's contract: the messages of shared/web-client/test/hostbridge.fixtures.json,
// which the client's tests and the other hosts' read too. This host takes the client's valid messages it handles,
// ignores every other, and writes its own messages as the fixtures have them. npm run test:unit.
import * as assert from "node:assert";
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { fromHost, toHost } from "../../messages";
import { designerPage, panelPage, themeColorIds, themeMessage } from "../../pages";

interface Fixture {
  name: string;
  valid: boolean;
  message: unknown;
}

// out/test/unit -> the repository's shared/ folder.
const fixtures = JSON.parse(readFileSync(join(__dirname, "..", "..", "..", "..", "..", "shared", "web-client", "test", "hostbridge.fixtures.json"), "utf8")) as {
  toHost: Fixture[];
  fromHost: Fixture[];
  themeKeys: { vscode: string[] };
};

const typeOf = (fixture: Fixture): string => (fixture.message as { type: string }).type;

/** The client's messages this host handles. */
const handled = ["ready", "sourceChanged", "openFile", "openDesigner", "toolWindow", "tool", "addTool", "toolDrop", "timings", "diagnostics", "selectionBounds", "buildProgress", "notice", "viewReady", "restart", "editorDialog", "editorDialogClosed", "editorDialogRoom", "saveRequested"];

/**
 * The client's messages this host has no use for: ignored, as a type it does not know. toolDrag: only Rider's toolbox
 * sends it; VS Code's toolbox says where its HTML drag was let go (toolDrop).
 */
const ignored = ["commandStates", "dirtyChanged", "noticeCleared", "nativeDialog", "nativeDialogClosed", "toolDrag"];

/**
 * The messages the extension itself never sends: the theme is the wrapper pages' (pages.ts), read from the webview;
 * toolDrag is Rider's.
 */
const notSent = ["theme", "toolDrag"];

describe("the bridge's fixtures", () => {
  it("toHost takes the valid messages it handles and ignores the others", () => {
    assert.ok(fixtures.toHost.length > 0);
    for (const fixture of fixtures.toHost) {
      const taken = toHost(fixture.message);
      if (fixture.valid && handled.includes(typeOf(fixture))) {
        assert.deepStrictEqual(taken, fixture.message, fixture.name);
      } else {
        assert.strictEqual(taken, null, fixture.name);
      }
    }
  });

  it("every type of the client is handled or ignored on purpose", () => {
    // A message added to the bridge fails here until this host handles it or says it does not.
    const types = [...new Set(fixtures.toHost.filter((f) => f.valid).map(typeOf))].sort();
    assert.deepStrictEqual(types, [...handled, ...ignored].sort());
  });

  it("fromHost writes every valid message as the fixtures have it", () => {
    const valid = fixtures.fromHost.filter((f) => f.valid);
    assert.ok(valid.length > 0);
    for (const fixture of valid) {
      const m = fixture.message as { type: string; path: string; text: string; commandId: string; itemId: string | null; screenX: number; screenY: number; editorId: number; action: "show" | "cancel"; gridSize?: number; snapToGrid?: boolean; modernCode?: boolean; building: boolean; readOnly: boolean; reason?: string };
      if (notSent.includes(m.type)) {
        continue;
      }

      // A message added to the bridge fails here until this host writes it or says it does not.
      const written =
        m.type === "reload" ? fromHost.reload(m.path, m.text)
        : m.type === "command" ? fromHost.command(m.commandId)
        : m.type === "save" ? fromHost.save()
        : m.type === "active" ? fromHost.active()
        : m.type === "cancelBuild" ? fromHost.cancelBuild()
        : m.type === "tool" ? fromHost.tool(m.itemId)
        : m.type === "addTool" ? fromHost.addTool(m.itemId!)
        : m.type === "editorDialog" ? fromHost.editorDialog(m.editorId, m.action)
        : m.type === "toolDrop" ? fromHost.toolDrop(m.itemId!, m.screenX, m.screenY)
        : m.type === "buildState" ? fromHost.buildState(m.building)
        : m.type === "readOnly" ? fromHost.readOnly(m.readOnly, m.reason)
        : m.type === "settings" ? fromHost.settings({ gridSize: m.gridSize, snapToGrid: m.snapToGrid, modernCode: m.modernCode })
        : assert.fail(`This host has no writer for "${m.type}" (${fixture.name}).`);
      assert.deepStrictEqual(written, fixture.message, fixture.name);
    }
  });
});

describe("the wrapper pages' theme", () => {
  /** A webview's variables: the workbench's font and some colors of a theme. */
  const variables: Record<string, string> = {
    "--vscode-font-family": '"Segoe WPC", "Segoe UI", sans-serif',
    "--vscode-font-size": "13px",
    "--vscode-sideBar-background": " #181818",
    "--vscode-list-hoverBackground": "rgba(90, 93, 94, 0.31)",
    "--vscode-list-activeSelectionBackground": "#04395e",
    "--vscode-editor-background": "#1f1f1f",
  };
  const read = (name: string) => variables[name] ?? "";

  it("reads the colors the client's panels read, by the ids the fixtures list", () => {
    assert.deepStrictEqual([...themeColorIds], fixtures.themeKeys.vscode);
  });

  it("is the bridge's theme message: the kind, the colors the theme defines, the workbench's font", () => {
    const message = themeMessage(themeColorIds, read, "vscode-dark some-other");
    assert.deepStrictEqual(message, {
      type: "theme",
      theme: "dark",
      colors: { "editor.background": "#1f1f1f", "list.activeSelectionBackground": "#04395e", "list.hoverBackground": "rgba(90, 93, 94, 0.31)", "sideBar.background": "#181818" },
      font: { family: '"Segoe WPC", "Segoe UI", sans-serif', size: 13 },
    });
    assert.strictEqual(themeMessage(themeColorIds, read, "vscode-light").theme, "light");
    assert.strictEqual(themeMessage(themeColorIds, read, "vscode-high-contrast-light").theme, "light");
    assert.strictEqual(themeMessage(themeColorIds, read, "vscode-high-contrast").theme, "dark");
    // No font variables: the message has none.
    assert.deepStrictEqual(themeMessage(["sideBar.background"], () => "", "vscode-dark"), { type: "theme", theme: "dark", colors: {} });
  });

  it("has the shape of the fixtures' theme with colors and font", () => {
    const fixture = fixtures.fromHost.find((f) => f.name === "theme with the host's colors and font")!.message as { colors: Record<string, string>; font: { family: string; size: number } };
    const asVariables = (name: string) =>
      name === "--vscode-font-family" ? fixture.font.family
      : name === "--vscode-font-size" ? `${fixture.font.size}px`
      : Object.entries(fixture.colors).find(([id]) => "--vscode-" + id.replace(/\./g, "-") === name)?.[1] ?? "";
    assert.deepStrictEqual(themeMessage(Object.keys(fixture.colors), asVariables, "vscode-dark"), fixture);
  });

  it("is sent by the designer's page and by a tool window's, when the client listens and when the theme changes", () => {
    for (const page of [designerPage("http://127.0.0.1:5000/?host=vscode#token=t", "http://127.0.0.1:5000/"), panelPage("http://127.0.0.1:5000/?view=toolbox&attach=1&host=vscode#token=t", "http://127.0.0.1:5000")]) {
      assert.ok(page.includes('event.data.type === "ready" || event.data.type === "viewReady"'), page);
      assert.ok(page.includes("new MutationObserver(postTheme)"), page);
      assert.ok(page.includes('"list.hoverBackground"'), page);
      // To the designer server's own origin, never to any page the frame may show.
      assert.ok(page.includes("const frameOrigin = new URL(frame.src).origin;"), page);
      assert.ok(page.includes("document.body.className), frameOrigin);"), page);
      assert.ok(!page.includes('"*"'), page);
      // The function is written into the page whole: it runs there as it does here.
      const source = /const themeMessage = (function[\s\S]*?\n\});?\n  const themeColorIds/.exec(page);
      assert.ok(source, page);
      const inPage = new Function(`return (${source[1]});`)() as typeof themeMessage;
      assert.deepStrictEqual(inPage(themeColorIds, read, "vscode-light"), themeMessage(themeColorIds, read, "vscode-light"));
    }
  });

  it("presses on the wrapper the keys the client leaves to VS Code, and does not relay them to the extension", () => {
    for (const page of [designerPage("http://127.0.0.1:5000/?host=vscode#token=t", "http://127.0.0.1:5000/"), panelPage("http://127.0.0.1:5000/?view=toolbox&attach=1&host=vscode#token=t", "http://127.0.0.1:5000")]) {
      assert.ok(page.includes('data.type !== "wrapperKey"'), page);
      assert.ok(page.includes("window.dispatchEvent(event);"), page);
      assert.ok(/event\.source === frame\.contentWindow && !?pressKey\(event\.data\)/.test(page), page);
    }
  });
});
