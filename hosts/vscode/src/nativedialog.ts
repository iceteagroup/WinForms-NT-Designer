// Editor dialogs as windows of the system made modal over VS Code. The extension host (Node) has no
// Win32 of its own: on Windows it starts resources/native-dialog.ps1, which owns the dialog by VS Code's window and
// keeps that window disabled until the dialog is gone. On Linux it needs python3 (a requirement there):
// without it the dialog is shown unowned and the user is told once what to install.

import { spawn } from "node:child_process";
import { join } from "node:path";

let extensionPath = "";
let missingNotice: ((text: string) => void) | undefined;
let noticeGiven = false;

/** Where the missing requirement is said (a warning of VS Code's; set when the extension activates). */
export function setMissingRequirementNotice(notice: (text: string) => void): void {
  missingNotice = notice;
  noticeGiven = false;
}

/** What the user is told when python3, a requirement on Linux, is not found. */
export const missingPython3Text =
  "WinForms NT Designer needs python3 on Linux to keep its editor dialogs above VS Code's window. Install python3 " +
  "(for example `sudo apt install python3` or `sudo dnf install python3`); until then the dialogs open as separate windows.";

/** Whether a failed start of the helper means its program is not installed. */
export function isNotInstalled(error: NodeJS.ErrnoException): boolean {
  return error.code === "ENOENT";
}

/** The extension's folder, where the script is (set when the extension activates). */
export function setExtensionPath(path: string): void {
  extensionPath = path;
}

/** The script's command line: the dialog's handle and VS Code's main process (whose windows they are). */
export function nativeDialogArguments(script: string, handle: number, hostPid: number): string[] {
  return ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-Dialog", String(handle), "-HostPid", String(hostPid)];
}

/** The Linux script's command line (X11, XWayland): the dialog's X window; its owner is the active window. */
export function nativeDialogX11Arguments(script: string, handle: number): string[] {
  return [script, String(handle)];
}

/**
 * Owns an editor's native dialog by VS Code's window: on Windows modal until it is gone (VS Code disabled); on Linux
 * under X11 or XWayland transient for VS Code's window (kept above it and moved with it; VS Code has no API to block
 * its own window). On macOS the server keeps the dialog above other windows: nothing to do here.
 */
export function ownNativeDialog(handle: number, log: (line: string) => void): void {
  if (process.platform === "linux") {
    if (!process.env["DISPLAY"]) {
      log("A native editor dialog is not owned by VS Code's window: no X display (a Wayland-only session).");
      return;
    }

    const script = join(extensionPath, "resources", "native-dialog-x11.py");
    const child = spawn("python3", nativeDialogX11Arguments(script, handle), { stdio: "ignore" });
    child.on("error", (error: NodeJS.ErrnoException) => {
      log(`A native editor dialog could not be made transient for VS Code's window (python3: ${error.message}).`);
      if (isNotInstalled(error) && !noticeGiven) {
        noticeGiven = true;
        missingNotice?.(missingPython3Text);
      }
    });
    child.on("exit", (code) => {
      if (code !== 0) {
        log("A native editor dialog could not be made transient for VS Code's window (no X11, or no active window).");
      }
    });
    return;
  }

  if (process.platform !== "win32") {
    return;
  }

  // VS Code's main process: its windows are its own (the extension host is a child of it).
  const hostPid = Number(process.env["VSCODE_PID"] ?? 0) || 0;
  const script = join(extensionPath, "resources", "native-dialog.ps1");
  const child = spawn("powershell.exe", nativeDialogArguments(script, handle, hostPid), { windowsHide: true, stdio: "ignore", detached: false });
  child.on("error", (error) => log(`A native editor dialog could not be made modal: ${error.message}`));
}
