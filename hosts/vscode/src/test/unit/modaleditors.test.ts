// The modal editors the editors' dialogs are shown in (modaleditors.ts) on plain Node: npm run test:unit. Which VS
// Code has them, and the size a dialog's gets.
import * as assert from "node:assert";
import { modalEditorsAvailable, modalSize } from "../../modaleditors";

describe("Modal editors", () => {
  it("are there from VS Code 1.110, unless the setting is off or unknown", () => {
    assert.strictEqual(modalEditorsAvailable("1.109.5", "all"), false);
    assert.strictEqual(modalEditorsAvailable("1.110.0", "some"), true);
    assert.strictEqual(modalEditorsAvailable("1.151.1-insider", "all"), true);
    assert.strictEqual(modalEditorsAvailable("2.0.0", "all"), true);
    assert.strictEqual(modalEditorsAvailable("1.151.1", "off"), false);
    assert.strictEqual(modalEditorsAvailable("1.151.1", undefined), false);
  });

  it("hold the dialog, with VS Code's caption and border around it", () => {
    assert.deepStrictEqual(modalSize({ width: 700, height: 500, resizable: false }), { width: 702, height: 535 });
    assert.deepStrictEqual(modalSize({ width: 700, height: 500, resizable: true }), { width: 702, height: 535 });
  });

  it("are no smaller than VS Code's smallest, and give a resizable dialog room for what it opens", () => {
    assert.deepStrictEqual(modalSize({ width: 200, height: 100, resizable: false }), { width: 400, height: 300 });
    assert.deepStrictEqual(modalSize({ width: 200, height: 100, resizable: true }), { width: 602, height: 515 });
  });
});
