// The selection in the status bar (selectionstatus.ts): the text of a selection, and which designer's is
// shown. npm run test:unit.
import * as assert from "node:assert";
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { SelectionStatus, selectionText, type SelectionBounds } from "../../selectionstatus";

interface Fixture {
  name: string;
  valid: boolean;
  message: SelectionBounds & { type: string };
}

// out/test/unit -> the repository's shared/ folder.
const fixtures = JSON.parse(readFileSync(join(__dirname, "..", "..", "..", "..", "..", "shared", "web-client", "test", "hostbridge.fixtures.json"), "utf8")) as { toHost: Fixture[] };

const fixture = (name: string): SelectionBounds => fixtures.toHost.find((f) => f.name === name)!.message;

describe("the selection in the status bar", () => {
  it("is the name, the Location and the Size; the name alone without bounds; nothing when none is selected", () => {
    // The bridge's own messages (the fixtures every host reads).
    assert.strictEqual(selectionText(fixture("selectionBounds")), "okButton  164, 108  75 × 26");
    assert.strictEqual(selectionText(fixture("selectionBounds: a component without bounds")), "timer1");
    assert.strictEqual(selectionText(fixture("selectionBounds: none")), null);
    // A control scrolled out of its parent has a negative Location; one with a width only is a control.
    assert.strictEqual(selectionText({ name: "line", x: -8, y: 0, width: 120, height: 0 }), "line  -8, 0  120 × 0");
  });

  it("shows the active designer's text, and nothing while no designer is active", () => {
    const shown: (string | null)[] = [];
    const status = new SelectionStatus<string>((text) => shown.push(text));
    assert.strictEqual(status.text, null);

    // A designer that is not the active editor shows nothing.
    status.set("a", "okButton  1, 2  3 × 4");
    assert.deepStrictEqual(shown, []);
    status.activate("a", true);
    status.set("a", "okButton  5, 2  3 × 4");
    // The same text again changes nothing.
    status.set("a", "okButton  5, 2  3 × 4");
    assert.deepStrictEqual(shown.splice(0), ["okButton  1, 2  3 × 4", "okButton  5, 2  3 × 4"]);

    // Another designer becomes active (VS Code tells the new one first or the old one first): its text, or none.
    status.set("b", "timer1");
    status.activate("b", true);
    status.activate("a", false);
    assert.deepStrictEqual(shown.splice(0), ["timer1"]);
    status.activate("a", true);
    status.activate("b", false);
    assert.deepStrictEqual(shown.splice(0), ["okButton  5, 2  3 × 4"]);

    // A text editor becomes active: nothing; back in the designer: its text again.
    status.activate("a", false);
    assert.deepStrictEqual(shown.splice(0), [null]);
    status.activate("a", true);
    assert.deepStrictEqual(shown.splice(0), ["okButton  5, 2  3 × 4"]);

    // Nothing selected, then the page gone, then the designer closed.
    status.set("a", null);
    status.set("a", "cancelButton");
    status.delete("a");
    status.delete("a");
    assert.deepStrictEqual(shown.splice(0), [null, "cancelButton", null]);
    assert.strictEqual(status.text, null);
    // The other designer's text was kept while it was not active.
    status.activate("b", true);
    assert.deepStrictEqual(shown, ["timer1"]);
  });
});
