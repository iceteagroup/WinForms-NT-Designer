// VS Code's keys from a page in its webview. The page sits in an iframe of another origin inside the webview, where VS
// Code's own listener never hears a key: F1, Ctrl+Shift+P, Ctrl+P, Ctrl+Shift+E did nothing while the focus was in the
// designer or one of its views. A key the page leaves alone goes to the wrapper page around the iframe, which gives it
// to VS Code as if it had been pressed there.

/** The message a page sends its VS Code wrapper for a key it leaves to VS Code. Not a host message: the wrapper takes it. */
export interface WrapperKey {
  type: "wrapperKey";
  key: string;
  code: string;
  keyCode: number;
  ctrlKey: boolean;
  shiftKey: boolean;
  altKey: boolean;
  metaKey: boolean;
  repeat: boolean;
}

/** The parts of a key event the choice looks at. */
export type KeyLike = Pick<KeyboardEvent, "key" | "code" | "ctrlKey" | "shiftKey" | "altKey" | "metaKey" | "defaultPrevented">;

/**
 * Whether a key goes to VS Code: one the page did not take (not prevented) that is a command's, a function key or a
 * combination with Ctrl, Cmd or Alt, but not the clipboard's, undo's or select all's (Ctrl+C, X, V, Z, Y, A), which the
 * page's fields and the design keep, nor a field's editing and moving keys (Ctrl+Left, Ctrl+Backspace...).
 */
export function forwardsToVsCode(e: KeyLike): boolean {
  if (e.defaultPrevented) {
    return false;
  }

  if (/^F([1-9]|1[0-9]|2[0-4])$/.test(e.key)) {
    return true;
  }

  if (!e.ctrlKey && !e.metaKey && !e.altKey) {
    return false;
  }

  const character = e.code.startsWith("Key") ? e.code.slice(3).toLowerCase() : e.code.startsWith("Digit") ? e.code.slice(5) : e.key.length === 1 ? e.key.toLowerCase() : null;
  if (character === null) {
    return false;
  }

  return !((e.ctrlKey || e.metaKey) && !e.altKey && !e.shiftKey && "acvxyz".includes(character));
}

/**
 * Sends the keys the page leaves to VS Code to the wrapper page (<c>parent</c>, at the frame's first ancestor's origin).
 * Whether the page took a key is known once every listener had it: the choice is made after the event.
 */
export function forwardKeysToVsCode(self: Window, parent: Window): void {
  const origin = (self as { location?: { ancestorOrigins?: ArrayLike<string> } }).location?.ancestorOrigins?.[0] ?? "*";
  self.addEventListener("keydown", (e) => {
    self.setTimeout(() => {
      if (forwardsToVsCode(e)) {
        const message: WrapperKey = {
          type: "wrapperKey",
          key: e.key,
          code: e.code,
          keyCode: e.keyCode,
          ctrlKey: e.ctrlKey,
          shiftKey: e.shiftKey,
          altKey: e.altKey,
          metaKey: e.metaKey,
          repeat: e.repeat,
        };
        parent.postMessage(message, origin);
      }
    }, 0);
  });
}
