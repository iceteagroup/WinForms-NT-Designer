import { describe, expect, it } from "vitest";
import type { InputAdornerInfo } from "../../protocol-ts/src/protocol.generated";
import { AdornerPress } from "../src/adorners";
import { commandsFirst } from "../src/hostbridge";
import { TextEntryBox, doubleClickIsDefaultAction, entryBox, entryCommand, entryFontSize, entryKeyAction, minEntryWidth, opensByPress, queuedKey, typedCharacter, typingAdorner, type EntryResult } from "../src/textentry";

const text = (id: string, rect: [number, number, number, number], value: string, activation: ("click" | "clickWhenSelected" | "typing")[], more: Partial<InputAdornerInfo> = {}): InputAdornerInfo => ({
  id,
  componentId: "c",
  kind: "text",
  rect: { x: rect[0], y: rect[1], width: rect[2], height: rect[3] },
  cursor: "text",
  look: "none",
  hasMenu: false,
  text: { value, activation },
  ...more,
});

const caption = text("c:caption", [100, 50, 80, 22], "North", ["clickWhenSelected", "typing"]);
const typeHere = text("c:new", [186, 50, 70, 22], "", ["click"], { look: "placeholder", text: { value: "", activation: ["click"], placeholder: "Type Here" } });
const view = { zoom: 1, scrollX: 0, scrollY: 0 };

/** What the entry uses of an input element, recorded. */
class FakeInput {
  type = "";
  className = "";
  spellcheck = true;
  autocomplete = "";
  value = "";
  selectionStart = 0;
  selectionEnd = 0;
  scrollWidth = 0;
  clientWidth = 0;
  focused = false;
  tabIndex = 0;
  readonly dataset: Record<string, string> = {};
  readonly style: Record<string, string> = {};
  readonly attributes = new Map<string, string>();
  private readonly listeners = new Map<string, ((event: unknown) => void)[]>();

  constructor(
    readonly ownerDocument: FakeDocument,
    private readonly host: FakeHost,
  ) {}

  setAttribute(name: string, value: string): void {
    this.attributes.set(name, value);
  }

  removeAttribute(name: string): void {
    this.attributes.delete(name);
  }

  setRangeText(text: string, start: number, end: number): void {
    this.value = this.value.slice(0, start) + text + this.value.slice(end);
    this.setSelectionRange(start + text.length, start + text.length);
  }

  addEventListener(type: string, listener: (event: unknown) => void): void {
    this.listeners.set(type, [...(this.listeners.get(type) ?? []), listener]);
  }

  removeEventListener(type: string, listener: (event: unknown) => void): void {
    this.listeners.set(type, (this.listeners.get(type) ?? []).filter((l) => l !== listener));
  }

  focus(): void {
    this.focused = true;
  }

  select(): void {
    this.setSelectionRange(0, this.value.length);
  }

  setSelectionRange(start: number, end: number): void {
    this.selectionStart = start;
    this.selectionEnd = end;
  }

  /** As the browser: an element removed while it has the focus loses it. */
  remove(): void {
    this.host.children = this.host.children.filter((c) => c !== this);
    if (this.focused) {
      this.focused = false;
      this.fire("blur");
    }
  }

  fire(type: string, event: object = {}): { prevented: boolean; stopped: boolean } {
    const state = { prevented: false, stopped: false };
    const e = { type, ...event, preventDefault: () => (state.prevented = true), stopPropagation: () => (state.stopped = true) };
    for (const listener of this.listeners.get(type) ?? []) {
      listener(e);
    }

    return state;
  }

  /** The user typed: the value changes and the input says so. */
  type_(value: string): void {
    this.value = value;
    this.fire("input");
  }
}

interface FakeDocument {
  executed: string[];
  /** The page's clipboard: its text, or null when the browser gives none. */
  clipboardText: string | null;
  defaultView: { navigator: { clipboard: { readText(): Promise<string>; writeText(text: string): Promise<void> } | undefined } };
  createElement(tag: string): FakeInput;
  execCommand(command: string): boolean;
}

interface FakeHost {
  ownerDocument: FakeDocument;
  children: FakeInput[];
  append(child: FakeInput): void;
}

function fakeEntry(): { entry: TextEntryBox; host: FakeHost; sent: EntryResult[]; changes: (string | null)[]; input: () => FakeInput } {
  const sent: EntryResult[] = [];
  const changes: (string | null)[] = [];
  const document: FakeDocument = {
    executed: [],
    clipboardText: "",
    defaultView: {
      navigator: {
        get clipboard() {
          return document.clipboardText === null
            ? undefined
            : { readText: () => Promise.resolve(document.clipboardText ?? ""), writeText: (text: string) => Promise.resolve(void (document.clipboardText = text)) };
        },
      },
    },
    createElement: () => new FakeInput(document, host),
    execCommand: (command) => document.executed.push(command) > 0,
  };
  const host: FakeHost = { ownerDocument: document, children: [], append: (child) => void host.children.push(child) };
  const entry = new TextEntryBox(host as unknown as HTMLElement, (result) => sent.push(result), (id) => changes.push(id));
  return { entry, host, sent, changes, input: () => host.children[0]! };
}

describe("entryBox and entryFontSize", () => {
  it("puts the entry over its adorner at the view's zoom and scroll", () => {
    expect(entryBox(caption)).toEqual({ x: 100, y: 50, width: 80, height: 22 });
    expect(entryBox(caption, { zoom: 2, scrollX: 30, scrollY: 10 })).toEqual({ x: 170, y: 90, width: 160, height: 44 });
    expect(entryBox(caption, { zoom: 8, scrollX: 0, scrollY: 0 })).toEqual({ x: 800, y: 400, width: 640, height: 176 });
  });

  it("keeps a usable entry where the adorner is small on screen: at least the minimum wide, a line of text high, around its middle line", () => {
    // 25%: the adorner is 20 by 5.5 pixels.
    expect(entryBox(caption, { zoom: 0.25, scrollX: 0, scrollY: 0 })).toEqual({ x: 25, y: 8, width: minEntryWidth, height: 15 });
    expect(entryBox(text("c:thin", [10, 10, 4, 4], "", ["click"]))).toEqual({ x: 10, y: 3, width: minEntryWidth, height: 18 });
  });

  it("sizes the text with the zoom, readable and inside its box", () => {
    expect(entryFontSize(1)).toBe(12);
    expect(entryFontSize(2)).toBe(24);
    expect(entryFontSize(0.25)).toBe(9);
    expect(entryFontSize(8)).toBe(40);
    // A low box at a large zoom: the text fits it.
    expect(entryFontSize(2, 20)).toBe(16);
    expect(entryFontSize(1, 8)).toBe(9);
  });
});

describe("entryKeyAction", () => {
  it("ends the entry with the key's name", () => {
    expect(entryKeyAction({ key: "Enter" })).toEqual({ kind: "commit", key: "enter" });
    expect(entryKeyAction({ key: "Tab" })).toEqual({ kind: "commit", key: "tab" });
    expect(entryKeyAction({ key: "Tab", shiftKey: true })).toEqual({ kind: "commit", key: "backTab" });
    expect(entryKeyAction({ key: "ArrowUp" })).toEqual({ kind: "commit", key: "up" });
    expect(entryKeyAction({ key: "ArrowDown" })).toEqual({ kind: "commit", key: "down" });
    expect(entryKeyAction({ key: "Escape" })).toEqual({ kind: "cancel" });
  });

  it("leaves every other key to the input: the designer's shortcuts are text keys here", () => {
    for (const key of ["Delete", "Backspace", "ArrowLeft", "ArrowRight", "Home", "End", "a", " ", "F2"]) {
      expect(entryKeyAction({ key })).toBeNull();
    }

    // Ctrl+Z, Ctrl+A, Ctrl+C: the input's own undo, select all and copy. With a modifier, Enter is not the end.
    expect(entryKeyAction({ key: "z", ctrlKey: true })).toBeNull();
    expect(entryKeyAction({ key: "a", metaKey: true })).toBeNull();
    expect(entryKeyAction({ key: "Enter", ctrlKey: true })).toBeNull();
    expect(entryKeyAction({ key: "ArrowDown", altKey: true })).toBeNull();
  });

  it("leaves an input method's keys to it while it composes", () => {
    // Enter takes the candidate, Escape drops it, the arrows choose one: none of them ends the entry.
    expect(entryKeyAction({ key: "Enter", isComposing: true })).toBeNull();
    expect(entryKeyAction({ key: "Escape", isComposing: true })).toBeNull();
    expect(entryKeyAction({ key: "ArrowDown", isComposing: true })).toBeNull();
    // Browsers that do not say isComposing on the key that ends a composition give it the key code 229.
    expect(entryKeyAction({ key: "Enter", keyCode: 229 })).toBeNull();
    expect(entryKeyAction({ key: "Process" })).toBeNull();
    expect(entryKeyAction({ key: "Enter", isComposing: false, keyCode: 13 })).toEqual({ kind: "commit", key: "enter" });
  });
});

describe("what opens an entry", () => {
  it("a click opens one that opens with a click, whatever is selected", () => {
    expect(opensByPress(typeHere, [], false)).toBe(true);
    expect(opensByPress(typeHere, ["other"], false)).toBe(true);
  });

  it("a click opens one that opens when selected only while its component is the selection", () => {
    expect(opensByPress(caption, ["c"], false)).toBe(true);
    expect(opensByPress(caption, [], false)).toBe(false);
    expect(opensByPress(caption, ["other"], false)).toBe(false);
    expect(opensByPress(caption, ["c", "other"], false)).toBe(false);
  });

  it("a double click is the default action over a caption, and the text's over an entry a click always opens", () => {
    expect(doubleClickIsDefaultAction(caption)).toBe(true);
    expect(doubleClickIsDefaultAction(typeHere)).toBe(false);
    expect(doubleClickIsDefaultAction({ ...caption, text: { value: "", activation: [] } })).toBe(false);
    expect(doubleClickIsDefaultAction({ ...caption, text: { value: "", activation: ["click", "clickWhenSelected"] } })).toBe(false);
    expect(doubleClickIsDefaultAction({ ...caption, kind: "click" })).toBe(false);
  });

  it("a click with Ctrl or Shift changes the selection instead, and nothing opens one without an activation", () => {
    expect(opensByPress(caption, ["c"], true)).toBe(false);
    expect(opensByPress(typeHere, [], true)).toBe(false);
    expect(opensByPress(text("c:next", [0, 0, 10, 10], "", []), ["c"], false)).toBe(false);
  });

  it("a character typed opens the entry of the one selected component that opens by typing", () => {
    const adorners = [typeHere, caption, text("d:caption", [0, 0, 10, 10], "", ["typing"], { componentId: "d" })];
    expect(typingAdorner(adorners, ["c"])).toBe(caption);
    expect(typingAdorner(adorners, ["d"])?.id).toBe("d:caption");
    expect(typingAdorner(adorners, ["c", "d"])).toBeNull();
    expect(typingAdorner(adorners, [])).toBeNull();
    expect(typingAdorner([typeHere], ["c"])).toBeNull();
  });

  it("tells a character from the keys that are not text", () => {
    expect(typedCharacter({ key: "a" })).toBe("a");
    expect(typedCharacter({ key: "A", shiftKey: true })).toBe("A");
    expect(typedCharacter({ key: "&" })).toBe("&");
    expect(typedCharacter({ key: "é" })).toBe("é");
    expect(typedCharacter({ key: "😀" })).toBe("😀");
    for (const key of ["Delete", "Enter", "Tab", "ArrowLeft", "F2", "Escape", "Shift", "Dead", " "]) {
      expect(typedCharacter({ key })).toBeNull();
    }

    // A shortcut is not text; AltGr (Ctrl+Alt on Windows) types a character.
    expect(typedCharacter({ key: "z", ctrlKey: true })).toBeNull();
    expect(typedCharacter({ key: "a", altKey: true })).toBeNull();
    expect(typedCharacter({ key: "v", metaKey: true })).toBeNull();
    expect(typedCharacter({ key: "@", ctrlKey: true, altKey: true, getModifierState: (k) => k === "AltGraph" })).toBe("@");
    // An input method took the key: what it types is not known yet.
    expect(typedCharacter({ key: "Process", keyCode: 229 })).toBe("ime");
    expect(typedCharacter({ key: "k", isComposing: true })).toBe("ime");
  });
});

describe("keys typed while the answer to an entry is awaited", () => {
  it("are kept as the characters of the next entry, and as what ends it", () => {
    expect(queuedKey({ key: "t" })).toBe("t");
    expect(queuedKey({ key: " " })).toBe(" ");
    expect(queuedKey({ key: "É", shiftKey: true })).toBe("É");
    expect(queuedKey({ key: "Enter" })).toEqual({ kind: "commit", key: "enter" });
    expect(queuedKey({ key: "Tab", shiftKey: true })).toEqual({ kind: "commit", key: "backTab" });
    expect(queuedKey({ key: "Escape" })).toEqual({ kind: "cancel" });
  });

  it("are dropped when they are neither: the designer's keys do not act on the selection that is about to change", () => {
    for (const key of ["Delete", "Backspace", "ArrowLeft", "F2", "Home", "Shift"]) {
      expect(queuedKey({ key })).toBeNull();
    }

    expect(queuedKey({ key: "z", ctrlKey: true })).toBeNull();
    expect(queuedKey({ key: "a", metaKey: true })).toBeNull();
    expect(queuedKey({ key: "Process", keyCode: 229 })).toBeNull();
  });

  it("the next entry opens with what was typed ahead, the caret after it", () => {
    const { entry, input } = fakeEntry();
    entry.open(typeHere, view, "two");
    expect(input().value).toBe("two");
    expect([input().selectionStart, input().selectionEnd]).toEqual([3, 3]);
  });
});

describe("the input that waits for typing", () => {
  it("has the focus and shows nothing until text comes; then it is the entry, with that text", () => {
    const { entry, host, sent, changes } = fakeEntry();
    entry.arm(caption, view);
    expect(entry.isArmed).toBe(true);
    expect(entry.isOpen).toBe(false);
    const armed = host.children[0]!;
    expect(armed.className).toBe("text-entry-armed");
    expect(armed.focused).toBe(true);
    expect(armed.attributes.get("aria-hidden")).toBe("true");
    expect(changes).toEqual([]);

    // The designer's keys pass through it untouched; a space is not the start of a text.
    expect(armed.fire("keydown", { key: "Delete" })).toEqual({ prevented: false, stopped: false });
    expect(armed.fire("beforeinput", { data: " " }).prevented).toBe(true);
    expect(armed.fire("beforeinput", { data: "W" }).prevented).toBe(false);
    expect(armed.fire("beforeinput", { data: " ", isComposing: true }).prevented).toBe(false);

    // The character arrives as the browser's text input (through an input method or a dead key when there is one).
    armed.value = "ü";
    armed.fire("input", { data: "ü" });
    expect(entry.isArmed).toBe(false);
    expect(entry.isOpen).toBe(true);
    expect(entry.adornerId).toBe("c:caption");
    expect(host.children).toEqual([armed]);
    expect(armed.className).toBe("text-entry");
    expect(armed.attributes.has("aria-hidden")).toBe(false);
    expect(armed.style).toMatchObject({ left: "100px", top: "50px", height: "22px" });
    expect(changes).toEqual(["c:caption"]);
    armed.type_("über");
    armed.fire("keydown", { key: "Enter" });
    expect(sent).toEqual([{ adornerId: "c:caption", text: "über", key: "enter" }]);
  });

  it("becomes the entry when an input method starts composing in it", () => {
    const { entry, host, sent } = fakeEntry();
    entry.arm(caption, view);
    host.children[0]!.fire("compositionstart");
    expect(entry.isOpen).toBe(true);
    expect(host.children[0]!.className).toBe("text-entry");
    // What is composed goes into it; Escape closes it without a request.
    host.children[0]!.fire("keydown", { key: "Escape" });
    expect(sent).toEqual([]);
  });

  it("is gone when it loses the focus or is no longer wanted, and never beside an open entry", () => {
    const { entry, host } = fakeEntry();
    entry.arm(caption, view);
    host.children[0]!.fire("blur");
    expect(entry.isArmed).toBe(false);
    expect(host.children).toEqual([]);
    entry.arm(caption, view);
    entry.arm(caption, { zoom: 2, scrollX: 0, scrollY: 0 });
    expect(host.children).toHaveLength(1);
    entry.disarm();
    expect(host.children).toEqual([]);
    entry.arm(caption, view);
    entry.open(typeHere, view);
    expect(entry.isArmed).toBe(false);
    expect(host.children).toHaveLength(1);
    entry.arm(caption, view);
    expect(entry.isArmed).toBe(false);
  });
});

describe("a press on a text adorner", () => {
  it("opens the entry when the pointer is released over it, and is the surface's once it moved", () => {
    expect(new AdornerPress(caption, { x: 110, y: 60 }).release({ x: 111, y: 60 })).toEqual({ kind: "text", adornerId: "c:caption" });
    const press = new AdornerPress(caption, { x: 110, y: 60 });
    expect(press.leftToSurface).toBe(false);
    press.move({ x: 120, y: 60 }, 1);
    // The marker under its caption is dragged as any control.
    expect(press.leftToSurface).toBe(true);
    expect(press.dragging).toBe(false);
  });
});

describe("TextEntryBox", () => {
  it("opens over the adorner with its text selected, and has the focus", () => {
    const { entry, input, changes } = fakeEntry();
    expect(entry.isOpen).toBe(false);
    entry.open(caption, { zoom: 2, scrollX: 30, scrollY: 10 });
    expect(entry.isOpen).toBe(true);
    expect(entry.adornerId).toBe("c:caption");
    expect(changes).toEqual(["c:caption"]);
    expect(input().value).toBe("North");
    expect([input().selectionStart, input().selectionEnd]).toEqual([0, 5]);
    expect(input().focused).toBe(true);
    expect(input().className).toBe("text-entry");
    expect(input().dataset["adorner"]).toBe("c:caption");
    expect(input().style).toMatchObject({ left: "170px", top: "90px", width: "160px", height: "44px", fontSize: "24px" });
  });

  it("follows the view and its adorner", () => {
    const { entry, input } = fakeEntry();
    entry.open(caption, view);
    expect(input().style).toMatchObject({ left: "100px", top: "50px", width: "80px", height: "22px", fontSize: "12px" });
    entry.place(caption, { zoom: 4, scrollX: 100, scrollY: 0 });
    expect(input().style).toMatchObject({ left: "300px", top: "200px", width: "320px", height: "88px", fontSize: "40px" });
    // The adorner was sent again elsewhere (its control moved).
    entry.place({ ...caption, rect: { x: 10, y: 20, width: 80, height: 22 } }, view);
    expect(input().style).toMatchObject({ left: "10px", top: "20px" });
    // Another adorner's place is not this entry's.
    entry.place(typeHere, view);
    expect(input().style).toMatchObject({ left: "10px", top: "20px" });
  });

  it("grows with a text wider than its box", () => {
    const { entry, input } = fakeEntry();
    entry.open(caption, view);
    input().clientWidth = 72;
    input().scrollWidth = 200;
    input().type_("A much longer text than the marker");
    expect(input().style["width"]).toBe("208px");
    input().scrollWidth = 60;
    input().type_("Short");
    expect(input().style["width"]).toBe("80px");
  });

  it("commits with the key that ended it, once, and closes", () => {
    for (const [key, shiftKey, name] of [["Enter", false, "enter"], ["Tab", false, "tab"], ["Tab", true, "backTab"], ["ArrowUp", false, "up"], ["ArrowDown", false, "down"]] as const) {
      const { entry, input, sent, host, changes } = fakeEntry();
      entry.open(caption, view);
      const field = input();
      field.type_("West");
      const state = field.fire("keydown", { key, shiftKey });
      // The key is the entry's: the page's Tab does not move the focus, the designer's Enter does not run.
      expect(state).toEqual({ prevented: true, stopped: true });
      expect(sent).toEqual([{ adornerId: "c:caption", text: "West", key: name }]);
      expect(entry.isOpen).toBe(false);
      expect(host.children).toEqual([]);
      expect(changes).toEqual(["c:caption", null]);
    }
  });

  it("sends an unchanged text when a key ended it (the key may open the next entry), not when it only lost the focus", () => {
    const keyed = fakeEntry();
    keyed.entry.open(caption, view);
    keyed.input().fire("keydown", { key: "Tab" });
    expect(keyed.sent).toEqual([{ adornerId: "c:caption", text: "North", key: "tab" }]);

    const left = fakeEntry();
    left.entry.open(caption, view);
    left.input().fire("blur");
    expect(left.sent).toEqual([]);
    expect(left.entry.isOpen).toBe(false);
  });

  it("commits without a key when it loses the focus with another text", () => {
    const { entry, input, sent } = fakeEntry();
    entry.open(caption, view);
    input().type_("");
    input().fire("blur");
    expect(sent).toEqual([{ adornerId: "c:caption", text: "", key: "none" }]);
    expect(entry.isOpen).toBe(false);
  });

  it("cancels on Escape: nothing is sent, whatever was typed", () => {
    const { entry, input, sent, host } = fakeEntry();
    entry.open(caption, view);
    input().type_("West");
    expect(input().fire("keydown", { key: "Escape" })).toEqual({ prevented: true, stopped: true });
    expect(sent).toEqual([]);
    expect(entry.isOpen).toBe(false);
    expect(host.children).toEqual([]);
  });

  it("leaves the designer's shortcuts to the input while typing", () => {
    const { entry, input, sent } = fakeEntry();
    entry.open(caption, view);
    for (const event of [{ key: "Delete" }, { key: "Backspace" }, { key: "ArrowLeft" }, { key: "z", ctrlKey: true }, { key: "a", ctrlKey: true }]) {
      // Not prevented: the input deletes a character, moves the caret, undoes its own typing.
      expect(input().fire("keydown", event)).toEqual({ prevented: false, stopped: false });
    }

    expect(entry.isOpen).toBe(true);
    expect(sent).toEqual([]);
  });

  it("does not end on the keys of an input method", () => {
    const { entry, input, sent } = fakeEntry();
    entry.open(typeHere, view);
    expect(input().fire("keydown", { key: "Enter", isComposing: true })).toEqual({ prevented: false, stopped: false });
    expect(input().fire("keydown", { key: "Escape", keyCode: 229 })).toEqual({ prevented: false, stopped: false });
    expect(entry.isOpen).toBe(true);
    input().type_("東京");
    input().fire("keydown", { key: "Enter" });
    expect(sent).toEqual([{ adornerId: "c:new", text: "東京", key: "enter" }]);
  });

  it("starts with the character that opened it, the caret after it", () => {
    const { entry, input, sent } = fakeEntry();
    entry.open(caption, view, "W");
    expect(input().value).toBe("W");
    expect([input().selectionStart, input().selectionEnd]).toEqual([1, 1]);
    input().fire("blur");
    expect(sent).toEqual([{ adornerId: "c:caption", text: "W", key: "none" }]);
  });

  it("opened by an input method's key, it is empty for the composition and keeps the adorner's text until something is typed", () => {
    const untouched = fakeEntry();
    untouched.entry.open(caption, view, "ime");
    expect(untouched.input().value).toBe("");
    // Nothing was composed: the caption is not emptied.
    untouched.input().fire("blur");
    expect(untouched.sent).toEqual([]);

    // A composition that came to nothing (cancelled) leaves it as it was.
    const dropped = fakeEntry();
    dropped.entry.open(caption, view, "ime");
    dropped.input().fire("compositionend", { data: "" });
    dropped.input().fire("input", { data: null });
    dropped.input().fire("blur");
    expect(dropped.sent).toEqual([]);

    const composed = fakeEntry();
    composed.entry.open(caption, view, "ime");
    composed.input().type_("北");
    composed.input().fire("compositionend", { data: "北" });
    composed.input().fire("keydown", { key: "Enter" });
    expect(composed.sent).toEqual([{ adornerId: "c:caption", text: "北", key: "enter" }]);
  });

  it("opening another entry ends the open one as losing the focus does", () => {
    const { entry, input, sent, host } = fakeEntry();
    entry.open(caption, view);
    input().type_("West");
    entry.open(typeHere, view);
    expect(sent).toEqual([{ adornerId: "c:caption", text: "West", key: "none" }]);
    expect(entry.adornerId).toBe("c:new");
    expect(host.children).toHaveLength(1);
    expect(input().value).toBe("");
    expect(input().attributes.get("aria-label")).toBe("Type Here");
  });

  it("cancel closes it without a request, and nothing happens when none is open", () => {
    const { entry, input, sent, changes } = fakeEntry();
    entry.cancel();
    entry.commit("enter");
    expect(changes).toEqual([]);
    entry.open(caption, view);
    input().type_("West");
    entry.cancel();
    expect(sent).toEqual([]);
    expect(entry.isOpen).toBe(false);
  });

  it("does not open for an adorner that is not a text adorner", () => {
    const { entry } = fakeEntry();
    entry.open({ ...caption, kind: "click" }, view);
    expect(entry.isOpen).toBe(false);
  });
});

describe("a command of the host while an entry is open", () => {
  it("maps the keys an IDE sends as commands to what the keys do in the entry", () => {
    expect(entryCommand("edit.defaultAction")).toEqual({ kind: "commit", key: "enter" });
    expect(entryCommand("edit.selectNext")).toEqual({ kind: "commit", key: "tab" });
    expect(entryCommand("edit.selectPrevious")).toEqual({ kind: "commit", key: "backTab" });
    expect(entryCommand("edit.moveUp")).toEqual({ kind: "commit", key: "up" });
    expect(entryCommand("edit.moveDown")).toEqual({ kind: "commit", key: "down" });
    expect(entryCommand("edit.selectParent")).toEqual({ kind: "cancel" });
    expect(entryCommand("edit.delete")).toEqual({ kind: "edit", edit: "forwardDelete" });
    expect(entryCommand("edit.selectAll")).toEqual({ kind: "edit", edit: "selectAll" });
    expect(entryCommand("edit.undo")).toEqual({ kind: "edit", edit: "undo" });
    expect(entryCommand("edit.copy")).toEqual({ kind: "edit", edit: "copy" });
    expect(entryCommand("edit.moveLeft")).toEqual({ kind: "edit", edit: "left" });
    // Never the design's while typing: the nudges and the resizes.
    expect(entryCommand("edit.paste")).toEqual({ kind: "edit", edit: "paste" });
    for (const id of ["edit.nudgeLeft", "edit.sizeWider"]) {
      expect(entryCommand(id)).toEqual({ kind: "edit", edit: "none" });
    }

    expect(entryCommand("format.alignLefts")).toEqual({ kind: "design" });
    expect(entryCommand("view.tabOrder")).toEqual({ kind: "design" });
  });

  it("is not the entry's when none is open", () => {
    expect(fakeEntry().entry.command("edit.delete")).toBe(false);
  });

  it("Delete deletes in the entry, not on the design", () => {
    const { entry, input, sent, host } = fakeEntry();
    entry.open(caption, view);
    expect(entry.command("edit.delete")).toBe(true);
    expect(host.ownerDocument.executed).toEqual(["forwardDelete"]);
    expect(entry.command("edit.nudgeLeft")).toBe(true);
    expect(entry.command("edit.selectAll")).toBe(true);
    expect([input().selectionStart, input().selectionEnd]).toEqual([0, 5]);
    // The caret leaves a selection at its side, then moves by one.
    expect(entry.command("edit.moveRight")).toBe(true);
    expect([input().selectionStart, input().selectionEnd]).toEqual([5, 5]);
    expect(entry.command("edit.moveLeft")).toBe(true);
    expect([input().selectionStart, input().selectionEnd]).toEqual([4, 4]);
    expect(entry.isOpen).toBe(true);
    expect(sent).toEqual([]);
  });

  it("Tab, Enter and Escape sent as commands end the entry as the keys do", () => {
    const tabbed = fakeEntry();
    tabbed.entry.open(caption, view);
    tabbed.input().type_("West");
    expect(tabbed.entry.command("edit.selectNext")).toBe(true);
    expect(tabbed.sent).toEqual([{ adornerId: "c:caption", text: "West", key: "tab" }]);

    const escaped = fakeEntry();
    escaped.entry.open(caption, view);
    escaped.input().type_("West");
    expect(escaped.entry.command("edit.selectParent")).toBe(true);
    expect(escaped.sent).toEqual([]);
    expect(escaped.entry.isOpen).toBe(false);
  });

  it("reaches the entry before the bridge: a command it takes is not passed on, everything else is", () => {
    const { entry } = fakeEntry();
    let fromHost: (data: unknown) => void = () => undefined;
    const posted: unknown[] = [];
    const channel = commandsFirst({ send: (m) => posted.push(m), listen: (receive) => ((fromHost = receive), () => undefined) }, (id) => entry.command(id));
    const passed: unknown[] = [];
    channel.listen((data) => passed.push(data));
    channel.send({ type: "ready", documentId: 2 });
    expect(posted).toEqual([{ type: "ready", documentId: 2 }]);

    // No entry: the design's.
    fromHost({ type: "command", commandId: "edit.delete" });
    entry.open(caption, view);
    fromHost({ type: "command", commandId: "edit.delete" });
    fromHost({ type: "save" });
    fromHost({ type: "command" });
    fromHost("noise");
    expect(passed).toEqual([{ type: "command", commandId: "edit.delete" }, { type: "save" }, { type: "command" }, "noise"]);
    expect(entry.isOpen).toBe(true);
  });

  it("Cut, Copy and Paste sent as commands use the page's clipboard, in the entry", async () => {
    const { entry, input, host, sent } = fakeEntry();
    entry.open(caption, view);
    input().setSelectionRange(0, 2);
    const settle = () => new Promise((resolve) => setTimeout(resolve, 0));
    expect(entry.command("edit.copy")).toBe(true);
    await settle();
    expect(host.ownerDocument.clipboardText).toBe("No");
    expect(input().value).toBe("North");

    expect(entry.command("edit.cut")).toBe(true);
    await settle();
    expect(input().value).toBe("rth");

    // Pasted as one line, where the caret is.
    host.ownerDocument.clipboardText = "Far\r\nNo";
    input().setSelectionRange(0, 0);
    expect(entry.command("edit.paste")).toBe(true);
    await settle();
    expect(input().value).toBe("Far North");
    expect(host.ownerDocument.executed).toEqual([]);
    expect(sent).toEqual([]);

    // A browser without the clipboard: Cut and Copy are its own commands, Paste does nothing.
    host.ownerDocument.clipboardText = null;
    entry.command("edit.copy");
    entry.command("edit.paste");
    await settle();
    expect(host.ownerDocument.executed).toEqual(["copy"]);
    expect(input().value).toBe("Far North");
  });

  it("the host's save, or a toolbox item it adds, ends the entry first; a reload and the other messages do not", () => {
    const { entry, input, sent } = fakeEntry();
    let fromHost: (data: unknown) => void = () => undefined;
    const channel = commandsFirst({ send: () => undefined, listen: (receive) => ((fromHost = receive), () => undefined) }, (id) => entry.command(id), () => entry.commit("none"));
    const order: string[] = [];
    channel.listen((data) => order.push(`${(data as { type: string }).type} after ${sent.length}`));
    entry.open(caption, view);
    input().type_("West");
    fromHost({ type: "theme", theme: "dark" });
    fromHost({ type: "active" });
    expect(entry.isOpen).toBe(true);
    fromHost({ type: "save" });
    expect(sent).toEqual([{ adornerId: "c:caption", text: "West", key: "none" }]);
    entry.open(caption, view);
    input().type_("East");
    fromHost({ type: "addTool", itemId: "x" });
    // The entry's text was sent before the host's message reached the page's own handler.
    expect(order).toEqual(["theme after 0", "active after 0", "save after 1", "addTool after 2"]);
  });

  it("a command of the design ends the entry first, then runs", () => {
    const { entry, input, sent } = fakeEntry();
    entry.open(caption, view);
    input().type_("West");
    expect(entry.command("format.alignLefts")).toBe(false);
    expect(sent).toEqual([{ adornerId: "c:caption", text: "West", key: "none" }]);
    expect(entry.isOpen).toBe(false);
  });
});
