import { describe, expect, it } from "vitest";
import { forwardsToVsCode, type KeyLike } from "../src/hostkeys";

const key = (k: string, code: string, mods: Partial<KeyLike> = {}): KeyLike => ({ key: k, code, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false, defaultPrevented: false, ...mods });

describe("forwardsToVsCode", () => {
  it("gives VS Code its commands' keys the page left alone", () => {
    expect(forwardsToVsCode(key("F1", "F1"))).toBe(true);
    expect(forwardsToVsCode(key("P", "KeyP", { ctrlKey: true, shiftKey: true }))).toBe(true);
    expect(forwardsToVsCode(key("p", "KeyP", { ctrlKey: true }))).toBe(true);
    expect(forwardsToVsCode(key("E", "KeyE", { ctrlKey: true, shiftKey: true }))).toBe(true);
    expect(forwardsToVsCode(key("`", "Backquote", { ctrlKey: true }))).toBe(true);
  });

  it("keeps what the page took, plain keys, the clipboard's and the fields' keys", () => {
    expect(forwardsToVsCode(key("F7", "F7", { defaultPrevented: true }))).toBe(false);
    expect(forwardsToVsCode(key("s", "KeyS", { ctrlKey: true, defaultPrevented: true }))).toBe(false);
    expect(forwardsToVsCode(key("a", "KeyA"))).toBe(false);
    expect(forwardsToVsCode(key("Delete", "Delete"))).toBe(false);
    for (const letter of ["a", "c", "v", "x", "y", "z"]) {
      expect(forwardsToVsCode(key(letter, `Key${letter.toUpperCase()}`, { ctrlKey: true }))).toBe(false);
    }
    expect(forwardsToVsCode(key("ArrowLeft", "ArrowLeft", { ctrlKey: true }))).toBe(false);
    expect(forwardsToVsCode(key("Backspace", "Backspace", { ctrlKey: true }))).toBe(false);
  });
});
