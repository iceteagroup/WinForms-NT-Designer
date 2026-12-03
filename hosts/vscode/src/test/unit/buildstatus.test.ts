// The server's build in the status bar (buildstatus.ts): which designer's line is shown, and whom Cancel is
// sent to. npm run test:unit.
import * as assert from "node:assert";
import { BuildStatus, plainMessage, plainStatus, type BuildLine } from "../../buildstatus";

describe("the build in the status bar", () => {
  it("shows a designer's line while a build runs, and nothing after", () => {
    const shown: (BuildLine | null)[] = [];
    const status = new BuildStatus<string>((line) => shown.push(line));
    assert.strictEqual(status.line, null);
    status.set("a", "Building the project… 0 s", false);
    // The same line again changes nothing.
    status.set("a", "Building the project… 0 s", false);
    status.set("a", "Building the project… 1 s", false);
    status.set("a", null, false);
    status.set("a", null, false);
    assert.deepStrictEqual(shown, [{ text: "Building the project… 0 s", cancellable: false }, { text: "Building the project… 1 s", cancellable: false }, null]);
    assert.deepStrictEqual(status.cancellable, []);
  });

  it("of two designers that hear one build, shows the one that can cancel it; Cancel is for that one", () => {
    const status = new BuildStatus<string>();
    status.set("a", "Building the project… 3 s", false);
    status.set("b", "Building the project… 3 s", true);
    assert.deepStrictEqual(status.line, { text: "Building the project… 3 s", cancellable: true });
    // The other one's next second does not take the place of the one with Cancel.
    status.set("a", "Building the project… 4 s", false);
    assert.deepStrictEqual(status.line, { text: "Building the project… 3 s", cancellable: true });
    assert.deepStrictEqual(status.cancellable, ["b"]);
    // Its page is gone (the designer closed): the other one's line is shown.
    status.set("b", null, false);
    assert.deepStrictEqual(status.line, { text: "Building the project… 4 s", cancellable: false });
    assert.deepStrictEqual(status.cancellable, []);
  });

  it("a page's text is no icon of the status bar and no link of a notification", () => {
    assert.strictEqual(plainStatus("Building the project… 12 s"), "Building the project… 12 s");
    // "$(name)" is an icon in a status bar item's text.
    assert.strictEqual(plainStatus("$(error) Building $(sync~spin)"), "$\u200b(error) Building $\u200b(sync~spin)");
    assert.strictEqual(plainStatus("one\r\ntwo"), "one two");
    // "[text](target)" is a link in a notification, and a target may be a command.
    assert.strictEqual(plainMessage("See [the log](command:workbench.action.terminal.new) and [docs](https://example.com)."), "See [the log]\u200b(command:workbench.action.terminal.new) and [docs]\u200b(https://example.com).");
    assert.strictEqual(plainMessage("Type 'List<string>' was not found (WFD1001)."), "Type 'List<string>' was not found (WFD1001).");
  });

  it("without one that can cancel, shows the line told last", () => {
    const status = new BuildStatus<string>();
    status.set("a", "Building the project… 1 s", false);
    status.set("b", "Loading the build… 2 s", false);
    assert.strictEqual(status.line?.text, "Loading the build… 2 s");
    status.set("a", "Building the project… 2 s", false);
    assert.strictEqual(status.line?.text, "Building the project… 2 s");
  });
});
