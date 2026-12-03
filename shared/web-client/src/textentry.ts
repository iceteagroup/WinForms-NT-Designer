// Text typed in place (protocol version 19, a text adorner of "glyphs/update"): one input element placed over the
// adorner's box at the view's zoom. The entry ends with a key (Enter, Tab, Shift+Tab, the up and down arrows), which
// is sent with the text in "adorner/text", or by losing the focus (no key); Escape ends it without a request. While it
// is open the keyboard is the input's: the designer's shortcuts do not run. This module knows what a text adorner is,
// not what its text stands for.

import type { InputAdornerInfo, InputAdornerKey } from "../../protocol-ts/src/protocol.generated";
import { adornerBox } from "./adorners";
import { identityView, type Box, type View } from "./glyphs";
import { t } from "./i18n";

/** The entry is at least this wide (CSS pixels), whatever its adorner's width and the zoom: a text can be typed in it. */
export const minEntryWidth = 64;

/** The entry's text is this high at 100% (CSS pixels): the size of a control's text in the frame. */
const baseFontSize = 12;

/** The size of the entry's text in CSS pixels: it follows the zoom as the frame's texts do, stays readable, and fits its box. */
export function entryFontSize(zoom: number, boxHeight: number = Infinity): number {
  return Math.max(9, Math.min(Math.round(baseFontSize * zoom), 40, Math.floor(boxHeight) - 4));
}

/**
 * Where the entry is put, in the overlay's CSS pixels: over its adorner at the view's zoom and scroll, widened to the
 * minimum and heightened to hold a line of its text (a thin adorner at a small zoom keeps a usable entry). The box
 * grows to the right and around the adorner's middle line.
 */
export function entryBox(adorner: InputAdornerInfo, view: View = identityView): Box {
  const box = adornerBox(adorner, view);
  const height = Math.max(box.height, entryFontSize(view.zoom) + 6);
  return { x: Math.round(box.x), y: Math.round(box.y - (height - box.height) / 2), width: Math.round(Math.max(box.width, minEntryWidth)), height: Math.round(height) };
}

/** What of a key event the entry looks at. */
export interface KeyLike {
  key: string;
  shiftKey?: boolean;
  ctrlKey?: boolean;
  altKey?: boolean;
  metaKey?: boolean;
  /** An input method is composing: the key is its own (Enter takes the candidate, Escape drops it). */
  isComposing?: boolean;
  /** 229 while an input method handles the key, also in browsers that do not set isComposing on it. */
  keyCode?: number;
  getModifierState?: (key: string) => boolean;
}

export type EntryKeyAction = { kind: "commit"; key: InputAdornerKey } | { kind: "cancel" } | null;

function composing(event: KeyLike): boolean {
  return event.isComposing === true || event.keyCode === 229 || event.key === "Process";
}

/**
 * What a key pressed in the entry does: Enter, Tab, Shift+Tab and the up and down arrows end it with their name,
 * Escape cancels it; every other key is the input's own (null), and so is every key of an input method while it
 * composes. With Ctrl, Alt or the command key a key is never the entry's end.
 */
export function entryKeyAction(event: KeyLike): EntryKeyAction {
  if (composing(event) || event.ctrlKey || event.altKey || event.metaKey) {
    return null;
  }

  switch (event.key) {
    case "Enter":
      return { kind: "commit", key: "enter" };
    case "Tab":
      return { kind: "commit", key: event.shiftKey ? "backTab" : "tab" };
    case "ArrowUp":
      return { kind: "commit", key: "up" };
    case "ArrowDown":
      return { kind: "commit", key: "down" };
    case "Escape":
      return { kind: "cancel" };
    default:
      return null;
  }
}

/**
 * Whether a press on a text adorner opens its entry: a plain press (Ctrl and Shift change the selection instead) on
 * one that opens with a click, or with a click while its component is the selection.
 */
export function opensByPress(adorner: InputAdornerInfo, selection: readonly string[], toggle: boolean): boolean {
  const activation = adorner.text?.activation ?? [];
  return !toggle && (activation.includes("click") || (activation.includes("clickWhenSelected") && selection.length === 1 && selection[0] === adorner.componentId));
}

/**
 * What a key pressed on the design starts an entry with: the character typed (one that shows: not a space, not with
 * Ctrl, Alt or the command key unless they are AltGr's), "ime" when an input method takes the key (its text is not
 * known yet: the entry opens empty for it), or null for every other key.
 */
export function typedCharacter(event: KeyLike): string | "ime" | null {
  if (composing(event)) {
    return "ime";
  }

  const altGr = event.getModifierState?.("AltGraph") === true;
  if (event.metaKey || ((event.ctrlKey || event.altKey) && !altGr)) {
    return null;
  }

  return [...event.key].length === 1 && event.key.trim() !== "" ? event.key : null;
}

/** A key pressed while the answer to an entry is awaited: a character for the next entry, or what ends that entry. */
export type QueuedKey = string | NonNullable<EntryKeyAction>;

/**
 * What a key pressed while the answer to an entry is awaited is kept as: the keys that end an entry (they end the
 * next one, once it is open), a character (a space too: it is text by then), or null for a key that is dropped.
 */
export function queuedKey(event: KeyLike): QueuedKey | null {
  const action = entryKeyAction(event);
  if (action !== null) {
    return action;
  }

  const altGr = event.getModifierState?.("AltGraph") === true;
  if (composing(event) || event.metaKey || ((event.ctrlKey || event.altKey) && !altGr)) {
    return null;
  }

  return [...event.key].length === 1 ? event.key : null;
}

/**
 * Whether a double click over a text adorner is the component's default action, not the text's: the adorner opens by
 * a click only while its component is selected (a caption over the component itself). The second click of a double
 * click is then not "a click on the selected component". An adorner that a click always opens (a "Type Here" beside
 * the component) keeps its double click for the text; one without an activation takes no part.
 */
export function doubleClickIsDefaultAction(adorner: InputAdornerInfo): boolean {
  const activation = adorner.text?.activation ?? [];
  return adorner.kind === "text" && activation.includes("clickWhenSelected") && !activation.includes("click");
}

/** The text adorner a character typed opens: one that opens by typing and stands for the one selected component. */
export function typingAdorner(adorners: readonly InputAdornerInfo[], selection: readonly string[]): InputAdornerInfo | null {
  return selection.length !== 1 ? null : (adorners.find((a) => a.kind === "text" && a.componentId === selection[0] && a.text?.activation.includes("typing")) ?? null);
}

/** What a command the host sends (a key or a menu item the IDE took before the page saw it) does while an entry is open. */
export type EntryCommand =
  | { kind: "commit"; key: InputAdornerKey }
  | { kind: "cancel" }
  /** Done in the input (the name of a document.execCommand, or a caret move). */
  | { kind: "edit"; edit: "forwardDelete" | "selectAll" | "undo" | "redo" | "cut" | "copy" | "paste" | "left" | "right" | "none" }
  /** Not the entry's: the entry ends as when it loses the focus, then the command runs on the design. */
  | { kind: "design" };

/**
 * The same keys, when the host sent them as commands of the designer (Visual Studio sends an editor's arrows, Tab,
 * Escape, Enter and Delete so): they act on the entry, as the keys do, never on the selected components.
 */
export function entryCommand(commandId: string): EntryCommand {
  switch (commandId) {
    case "edit.defaultAction":
      return { kind: "commit", key: "enter" };
    case "edit.selectNext":
      return { kind: "commit", key: "tab" };
    case "edit.selectPrevious":
      return { kind: "commit", key: "backTab" };
    case "edit.moveUp":
      return { kind: "commit", key: "up" };
    case "edit.moveDown":
      return { kind: "commit", key: "down" };
    case "edit.selectParent":
      return { kind: "cancel" };
    case "edit.delete":
      return { kind: "edit", edit: "forwardDelete" };
    case "edit.selectAll":
      return { kind: "edit", edit: "selectAll" };
    case "edit.undo":
    case "edit.redo":
    case "edit.cut":
    case "edit.copy":
    case "edit.paste":
      return { kind: "edit", edit: commandId.slice(5) as "undo" | "redo" | "cut" | "copy" | "paste" };
    case "edit.moveLeft":
      return { kind: "edit", edit: "left" };
    case "edit.moveRight":
      return { kind: "edit", edit: "right" };
    default:
      // The other keys Visual Studio sends as commands (Shift and Ctrl with the arrows: resize and nudge) select
      // and move by words in a text; the input has no command for them, and the design must not get them.
      // Everything else (the Format menu, the tab order) is the design's.
      return /^edit\.(size|nudge)/.test(commandId) ? { kind: "edit", edit: "none" } : { kind: "design" };
  }
}

/** A text entry that ended with a request to send. */
export interface EntryResult {
  adornerId: string;
  text: string;
  key: InputAdornerKey;
}

/**
 * The one text entry of a design surface: an input element over the open adorner, inside <c>host</c> (the element
 * the overlay fills; positions are the overlay's CSS pixels). <c>onCommit</c> gets an entry that ended with something
 * to send; <c>onChange</c> is called whenever the entry opens or closes.
 */
export class TextEntryBox {
  private input: HTMLInputElement | null = null;
  private adorner: InputAdornerInfo | null = null;
  /** Nothing was typed since the entry opened empty for an input method: its text is still the adorner's. */
  private pristine = false;
  private baseWidth = 0;
  /**
   * The armed input: while a text adorner that opens by typing is offered, an input that shows nothing holds the
   * focus, so that the first key is text input of the browser's own (an input method composes it, a dead key
   * combines with the next one). What it receives makes it the entry.
   */
  private armed: { input: HTMLInputElement; adorner: InputAdornerInfo; view: View; dispose: () => void } | null = null;

  constructor(
    private readonly host: HTMLElement,
    private readonly onCommit: (result: EntryResult) => void,
    private readonly onChange: (adornerId: string | null) => void = () => undefined,
  ) {}

  get isOpen(): boolean {
    return this.input !== null;
  }

  /** The id of the adorner whose entry is open, or null. */
  get adornerId(): string | null {
    return this.adorner?.id ?? null;
  }

  /** Whether an input waits, unseen, for the first character typed (arm). */
  get isArmed(): boolean {
    return this.armed !== null;
  }

  /**
   * Waits for typing on <c>adorner</c> (one that opens by typing, whose component is the selection): an input
   * that shows nothing takes the focus. Text typed or composed into it opens the entry with that text; every other
   * key is the designer's, as when nothing has the focus. Not while an entry is open.
   */
  arm(adorner: InputAdornerInfo, view: View): void {
    if (this.input) {
      return;
    }

    if (this.armed) {
      this.armed.adorner = adorner;
      this.armed.view = view;
      return;
    }

    const input = this.host.ownerDocument.createElement("input");
    input.type = "text";
    input.className = "text-entry-armed";
    input.tabIndex = -1;
    input.autocomplete = "off";
    input.spellcheck = false;
    input.setAttribute("aria-hidden", "true");
    // A space is not the start of a text (as a key on the design, it opens nothing).
    const beforeInput = (e: Event): void => {
      const data = (e as InputEvent).data;
      if (!(e as InputEvent).isComposing && typeof data === "string" && data.trim() === "") {
        e.preventDefault();
      }
    };
    const promote = (): void => this.promote();
    const blur = (): void => this.disarm();
    input.addEventListener("beforeinput", beforeInput);
    input.addEventListener("input", promote);
    input.addEventListener("compositionstart", promote);
    input.addEventListener("blur", blur);
    this.armed = {
      input,
      adorner,
      view,
      dispose: () => {
        input.removeEventListener("beforeinput", beforeInput);
        input.removeEventListener("input", promote);
        input.removeEventListener("compositionstart", promote);
        input.removeEventListener("blur", blur);
      },
    };
    this.host.append(input);
    input.focus({ preventScroll: true });
  }

  /** Stops waiting for typing (the adorner is no longer offered, or something else has the focus). */
  disarm(): void {
    const armed = this.armed;
    if (armed) {
      this.armed = null;
      armed.dispose();
      armed.input.remove();
    }
  }

  /** The armed input received text (or an input method began composing in it): it is the entry now, with that text. */
  private promote(): void {
    const armed = this.armed;
    if (!armed) {
      return;
    }

    this.armed = null;
    armed.dispose();
    armed.input.removeAttribute("aria-hidden");
    this.pristine = false;
    this.adopt(armed.input, armed.adorner, armed.view);
  }

  /** The text in the entry (for tests and tools), or null. */
  get text(): string | null {
    return this.input?.value ?? null;
  }

  /**
   * Opens the entry of a text adorner (an open one is committed first, as when it loses the focus). <c>typed</c>: the
   * text that opened it (a character, or what was typed ahead), which replaces the text (the caret follows it); "ime": an input method's key opened it,
   * so it starts empty, and stays the adorner's text unless something is typed. Otherwise it starts with the
   * adorner's text, all selected.
   */
  open(adorner: InputAdornerInfo, view: View, typed?: string | "ime"): void {
    if (adorner.kind !== "text") {
      return;
    }

    this.commit("none");
    this.disarm();
    const input = this.host.ownerDocument.createElement("input");
    input.type = "text";
    input.spellcheck = false;
    input.autocomplete = "off";
    input.value = typed === undefined ? (adorner.text?.value ?? "") : typed === "ime" ? "" : typed;
    this.pristine = typed === "ime";
    this.host.append(input);
    this.adopt(input, adorner, view);
    input.focus({ preventScroll: true });
    if (typed === undefined) {
      input.select();
    } else {
      input.setSelectionRange(input.value.length, input.value.length);
    }
  }

  /** Makes an input that is in the page the open entry of <c>adorner</c>. */
  private adopt(input: HTMLInputElement, adorner: InputAdornerInfo, view: View): void {
    input.className = "text-entry";
    input.setAttribute("aria-label", adorner.toolTip ?? adorner.text?.placeholder ?? t("Text"));
    input.dataset["adorner"] = adorner.id;
    this.input = input;
    this.adorner = adorner;
    input.addEventListener("keydown", this.onKeyDown);
    input.addEventListener("input", this.onInput);
    input.addEventListener("compositionend", this.onInput);
    input.addEventListener("blur", this.onBlur);
    // A press in the entry is the input's (the caret, a selection), not the overlay's under it.
    input.addEventListener("pointerdown", (e) => e.stopPropagation());
    input.addEventListener("dblclick", (e) => e.stopPropagation());
    input.addEventListener("contextmenu", (e) => e.stopPropagation());
    this.place(adorner, view);
    this.onChange(adorner.id);
  }

  /** Puts the open entry over its adorner again: the view changed (zoom, scroll), or the adorner was sent again. */
  place(adorner: InputAdornerInfo, view: View): void {
    const input = this.input;
    if (!input || this.adorner?.id !== adorner.id) {
      return;
    }

    this.adorner = adorner;
    const box = entryBox(adorner, view);
    this.baseWidth = box.width;
    input.style.left = `${box.x}px`;
    input.style.top = `${box.y}px`;
    input.style.height = `${box.height}px`;
    input.style.fontSize = `${entryFontSize(view.zoom, box.height)}px`;
    this.fit();
  }

  /** The entry is as wide as its box, and wider while its text is. */
  private fit(): void {
    const input = this.input;
    if (input) {
      input.style.width = `${this.baseWidth}px`;
      if (input.scrollWidth > input.clientWidth) {
        input.style.width = `${input.scrollWidth + 8}px`;
      }
    }
  }

  /**
   * Ends the entry with its text and <c>key</c> ("none": it lost the focus). An entry that lost the focus with the
   * text it began with has nothing to send; with a key it is sent all the same (the key may open the next entry).
   */
  commit(key: InputAdornerKey): void {
    const input = this.input;
    const adorner = this.adorner;
    if (!input || !adorner) {
      return;
    }

    const original = adorner.text?.value ?? "";
    const text = this.pristine ? original : input.value;
    this.close();
    if (key !== "none" || text !== original) {
      this.onCommit({ adornerId: adorner.id, text, key });
    }
  }

  /** Ends the entry without a request (Escape, or its adorner is gone). */
  cancel(): void {
    this.close();
  }

  private close(): void {
    const input = this.input;
    if (!input) {
      return;
    }

    // Removing a focused element makes it lose the focus: the entry is closed before, so that this is not a commit.
    this.input = null;
    this.adorner = null;
    input.removeEventListener("blur", this.onBlur);
    input.remove();
    this.onChange(null);
  }

  /**
   * A command the host sent while the entry is open (entryCommand). True: the entry took it. False: the entry
   * ended as when it loses the focus, and the command is the design's.
   */
  command(commandId: string): boolean {
    const input = this.input;
    if (!input) {
      return false;
    }

    const command = entryCommand(commandId);
    switch (command.kind) {
      case "commit":
        this.commit(command.key);
        return true;
      case "cancel":
        this.cancel();
        return true;
      case "design":
        this.commit("none");
        return false;
      case "edit": {
        const [start, end] = [input.selectionStart ?? input.value.length, input.selectionEnd ?? input.value.length];
        if (command.edit === "left" || command.edit === "right") {
          const at = start !== end ? (command.edit === "left" ? start : end) : Math.max(0, Math.min(input.value.length, start + (command.edit === "left" ? -1 : 1)));
          input.setSelectionRange(at, at);
        } else if (command.edit === "selectAll") {
          input.select();
        } else if (command.edit === "cut" || command.edit === "copy" || command.edit === "paste") {
          void this.clipboard(input, command.edit);
        } else if (command.edit !== "none") {
          input.focus({ preventScroll: true });
          input.ownerDocument.execCommand(command.edit);
        }

        return true;
      }
    }
  }

  private readonly onKeyDown = (event: KeyboardEvent): void => {
    const action = entryKeyAction(event);
    if (action === null) {
      return;
    }

    event.preventDefault();
    event.stopPropagation();
    if (action.kind === "cancel") {
      this.cancel();
    } else {
      this.commit(action.key);
    }
  };

  /**
   * Cut, Copy and Paste the host sent as commands (its Edit menu, or the keys it took): through the page's clipboard
   * where the browser gives it (it may ask, or refuse: a page that is not focused, a host that does not allow it);
   * Cut and Copy then fall back to the browser's own command. A Paste that cannot read the clipboard does nothing:
   * the key pressed in the entry itself (not taken by the host) always pastes, as in every field.
   */
  private async clipboard(input: HTMLInputElement, edit: "cut" | "copy" | "paste"): Promise<void> {
    const clipboard = input.ownerDocument.defaultView?.navigator.clipboard;
    const [start, end] = [input.selectionStart ?? input.value.length, input.selectionEnd ?? input.value.length];
    try {
      if (edit === "paste") {
        // One line: an entry's text has no line breaks.
        const text = clipboard ? (await clipboard.readText()).replace(/[\r\n]+/g, " ") : "";
        if (text.length > 0 && this.input === input) {
          input.setRangeText(text, start, end, "end");
          this.pristine = false;
          this.fit();
        }

        return;
      }

      if (!clipboard) {
        throw new Error("No clipboard.");
      }

      await clipboard.writeText(input.value.slice(start, end));
      if (edit === "cut" && start !== end && this.input === input) {
        input.setRangeText("", start, end, "end");
        this.pristine = false;
        this.fit();
      }
    } catch {
      if (edit !== "paste" && this.input === input) {
        input.focus({ preventScroll: true });
        input.ownerDocument.execCommand(edit);
      }
    }
  }

  /** Something was typed or composed: the text is the entry's own from now on (not while nothing came of it). */
  private readonly onInput = (event: Event): void => {
    const data = (event as InputEvent).data;
    if (typeof data === "string" ? data.length > 0 : event.type === "input" && (this.input?.value.length ?? 0) > 0) {
      this.pristine = false;
    }

    this.fit();
  };

  private readonly onBlur = (): void => this.commit("none");
}
