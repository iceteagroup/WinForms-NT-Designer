import * as assert from "node:assert";
import { isNotInstalled, missingPython3Text, nativeDialogArguments, nativeDialogX11Arguments } from "../../nativedialog";

describe("native editor dialogs", () => {
  it("start the script with the dialog's handle and VS Code's main process", () => {
    assert.deepStrictEqual(nativeDialogArguments("C:\ext\resources\native-dialog.ps1", 3672986, 4242), [
      "-NoProfile",
      "-NonInteractive",
      "-ExecutionPolicy",
      "Bypass",
      "-File",
      "C:\ext\resources\native-dialog.ps1",
      "-Dialog",
      "3672986",
      "-HostPid",
      "4242",
    ]);
  });

  it("on Linux, start the X11 script with the dialog's window (its owner is the active window)", () => {
    assert.deepStrictEqual(nativeDialogX11Arguments("/ext/resources/native-dialog-x11.py", 79691783), ["/ext/resources/native-dialog-x11.py", "79691783"]);
  });

  it("on Linux, a missing python3 is told as a requirement, with what to install", () => {
    assert.ok(isNotInstalled(Object.assign(new Error("spawn python3 ENOENT"), { code: "ENOENT" })));
    assert.ok(!isNotInstalled(Object.assign(new Error("spawn python3 EACCES"), { code: "EACCES" })));
    assert.match(missingPython3Text, /needs python3 on Linux/);
    assert.match(missingPython3Text, /apt install python3/);
  });
});
