// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// The drop-downs of Anchor, Dock and the ContentAlignment properties (TextAlign, ImageAlign...) when their editor is
// winforms-nt's own (the server marks them, PropertyItem.webEditor "anchor", "dock", "alignment"), and of the Padding
// properties (Margin, Padding...: "padding", which have no editor of their own): drawn by the page in
// the grid's theme, with labels, presets and bigger targets, in place of the classic pictures the server would draw.
// A pick is the property's text ("Bottom, Right", "Fill", "MiddleCenter"), one property/set and one undo step. Anchor
// stays open as sides are turned on and off; Dock and an alignment close on a pick, as the classic editors do.

import { ANCHOR_SIDES, anchorPicture, anchorSides, anchorText, dockPicture, numberBox, numbersText, readNumbers, separatorOf, showNumber, type AnchorSide } from "./layout";

export type LayoutPopupKind = "anchor" | "dock" | "alignment" | "padding";

/** How the sides of a Padding move together: all four, left with right and top with bottom, or each alone. */
export type SpacingMode = "all" | "pairs" | "each";

/** The modes' names on the drop-down's switch. */
export const SPACING_MODES: readonly (readonly [SpacingMode, string])[] = [
  ["all", "All"],
  ["pairs", "Left/right · top/bottom"],
  ["each", "Each side"],
];

/** The values a Padding's presets set on all four sides. */
export const SPACING_PRESETS: readonly number[] = [0, 3, 6, 8, 12, 16];

/** The mode a value starts in: all sides equal, opposite sides equal, or neither. Values are Left, Top, Right, Bottom. */
export function spacingMode(values: readonly number[] | undefined): SpacingMode {
  if (!values) {
    return "all";
  }

  const [left, top, right, bottom] = values;
  return left === top && top === right && right === bottom ? "all" : left === right && top === bottom ? "pairs" : "each";
}

/** The sides after one is set to a value in a mode. Values and the result are Left, Top, Right, Bottom. */
export function spacingWrite(values: readonly number[], mode: SpacingMode, side: number, value: number): number[] {
  return values.map((v, i) => (mode === "all" || i === side || (mode === "pairs" && i % 2 === side % 2) ? value : v));
}

/** ContentAlignment's values, row by row. */
export const ALIGNMENTS = ["TopLeft", "TopCenter", "TopRight", "MiddleLeft", "MiddleCenter", "MiddleRight", "BottomLeft", "BottomCenter", "BottomRight"] as const;

/** Anchor's presets: a name and the value it sets. */
export const ANCHOR_PRESETS: readonly (readonly [string, string])[] = [
  ["Top left", "Top, Left"],
  ["Top right", "Top, Right"],
  ["Bottom left", "Bottom, Left"],
  ["Bottom right", "Bottom, Right"],
  ["Stretch width", "Top, Left, Right"],
  ["Stretch height", "Top, Bottom, Left"],
  ["All edges", "Top, Bottom, Left, Right"],
  ["None", "None"],
];

let open: { name: string; close: () => void } | undefined;

/** Whether a layout drop-down is open for the property. */
export function isLayoutPopupOpen(name: string): boolean {
  return open?.name === name;
}

/** Closes the layout drop-down, if open. */
export function closeLayoutPopup(): void {
  open?.close();
}

function pressed(button: HTMLButtonElement, on: boolean): void {
  button.setAttribute("aria-pressed", String(on));
}

function anchorContent(value: string, write: (text: string) => void): HTMLElement {
  const content = document.createElement("div");
  content.className = "layout-popup-anchor";
  const bars = new Map<AnchorSide, HTMLButtonElement>();
  const presets: [HTMLButtonElement, string][] = [];
  let sides = anchorSides(value);
  const show = () => {
    for (const side of ANCHOR_SIDES) {
      pressed(bars.get(side)!, sides.has(side));
    }

    const text = anchorText(sides);
    for (const [button, preset] of presets) {
      pressed(button, preset === text);
    }
  };
  const set = (next: Set<AnchorSide>) => {
    sides = next;
    show();
    write(anchorText(sides));
  };
  const picture = anchorPicture((side) => {
    const next = new Set(sides);
    if (next.has(side)) {
      next.delete(side);
    } else {
      next.add(side);
    }

    set(next);
  }, bars, "Control");
  picture.classList.add("large");
  const list = document.createElement("div");
  list.className = "layout-presets";
  list.setAttribute("role", "group");
  list.setAttribute("aria-label", "Presets");
  for (const [name, preset] of ANCHOR_PRESETS) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "layout-preset";
    button.textContent = name;
    button.dataset["value"] = preset;
    button.addEventListener("click", () => set(anchorSides(preset)));
    presets.push([button, preset]);
    list.append(button);
  }

  content.append(picture, list);
  show();
  return content;
}

function dockContent(value: string, pick: (text: string) => void): HTMLElement {
  const content = document.createElement("div");
  content.className = "layout-popup-dock";
  const regions = document.createElement("div");
  regions.className = "layout-dock-regions";
  regions.setAttribute("role", "group");
  regions.setAttribute("aria-label", "Dock");
  const button = (dock: string) => {
    const b = document.createElement("button");
    b.type = "button";
    b.className = "layout-region";
    b.dataset["dock"] = dock;
    b.textContent = dock;
    pressed(b, dock === value);
    b.addEventListener("click", () => pick(dock));
    return b;
  };
  for (const dock of ["Top", "Left", "Fill", "Right", "Bottom"]) {
    regions.append(button(dock));
  }

  const none = button("None");
  none.classList.add("layout-region-none");
  none.prepend(dockPicture("None"));
  content.append(regions, none);
  return content;
}

function alignmentContent(value: string, pick: (text: string) => void): HTMLElement {
  const content = document.createElement("div");
  content.className = "layout-popup-alignment";
  const grid = document.createElement("div");
  grid.className = "layout-alignments";
  grid.setAttribute("role", "group");
  grid.setAttribute("aria-label", "Alignment");
  const sample = document.createElement("div");
  sample.className = "layout-alignment-sample";
  const words = document.createElement("span");
  words.textContent = "Text";
  sample.append(words);
  const place = (alignment: string) => (sample.dataset["align"] = alignment);
  for (const alignment of ALIGNMENTS) {
    const b = document.createElement("button");
    b.type = "button";
    b.className = "layout-alignment";
    b.dataset["align"] = alignment;
    b.title = alignment;
    b.setAttribute("aria-label", alignment);
    pressed(b, alignment === value);
    const lines = document.createElement("span");
    lines.setAttribute("aria-hidden", "true");
    lines.append(document.createElement("i"), document.createElement("i"));
    b.append(lines);
    b.addEventListener("click", () => pick(alignment));
    b.addEventListener("pointerenter", () => place(alignment));
    b.addEventListener("focus", () => place(alignment));
    b.addEventListener("pointerleave", () => place(value));
    grid.append(b);
  }

  place(value);
  content.append(grid, sample);
  return content;
}

/** Padding's sides in its converter's order. */
const SPACING_SIDES = ["Left", "Top", "Right", "Bottom"] as const;

/**
 * Margin, Padding and the other Padding properties: the box picture of the Layout block with a number box on each
 * side, the switch of how the sides move together, presets for all four and Reset. Several values (a selection whose
 * values differ): all four sides are set at once, so only All is offered and the boxes are blank.
 */
function paddingContent(name: string, value: string, write: (text: string) => void, reset?: () => void): HTMLElement {
  const content = document.createElement("div");
  content.className = "layout-popup-padding";
  const separator = separatorOf(value);
  const mixed = readNumbers(value, 4) === undefined;
  let values = readNumbers(value, 4) ?? [0, 0, 0, 0];
  let mode = spacingMode(mixed ? undefined : values);

  const modes = document.createElement("div");
  modes.className = "layout-spacing-modes";
  modes.setAttribute("role", "radiogroup");
  modes.setAttribute("aria-label", "Sides");
  const modeButtons = new Map<SpacingMode, HTMLButtonElement>();
  for (const [id, label] of SPACING_MODES) {
    const b = document.createElement("button");
    b.type = "button";
    b.className = "layout-spacing-mode";
    b.setAttribute("role", "radio");
    b.dataset["mode"] = id;
    b.textContent = label;
    if (mixed && id !== "all") {
      b.disabled = true;
      b.title = "The selection has different values: all sides are set at once.";
    }

    b.addEventListener("click", () => {
      mode = id;
      show();
    });
    modeButtons.set(id, b);
    modes.append(b);
  }

  const body = document.createElement("div");
  body.className = "layout-spacing-body";
  const picture = document.createElement("div");
  picture.className = "layout-spacing-picture";
  picture.dataset["kind"] = name === "Margin" ? "margin" : "padding";
  const inner = document.createElement("span");
  inner.className = "layout-spacing-inner";
  inner.textContent = name === "Margin" ? "Control" : "Content";
  picture.append(inner);
  const boxes = SPACING_SIDES.map((side, i) => {
    const input = numberBox(`${name} ${side}`, `${name}.${side}`, (n) => set(spacingWrite(values, mode, i, n)));
    input.classList.add("layout-spacing-side");
    input.dataset["side"] = side;
    picture.append(input);
    return input;
  });

  const side = document.createElement("div");
  side.className = "layout-spacing-presets";
  const caption = document.createElement("span");
  caption.className = "layout-note";
  caption.textContent = "All sides";
  const presets = document.createElement("div");
  presets.className = "layout-spacing-values";
  presets.setAttribute("role", "group");
  presets.setAttribute("aria-label", "All sides");
  const presetButtons = SPACING_PRESETS.map((n) => {
    const b = document.createElement("button");
    b.type = "button";
    b.className = "layout-preset";
    b.dataset["value"] = String(n);
    b.textContent = String(n);
    b.addEventListener("click", () => set([n, n, n, n]));
    presets.append(b);
    return b;
  });
  side.append(caption, presets);
  if (reset) {
    const r = document.createElement("button");
    r.type = "button";
    r.className = "layout-spacing-reset";
    r.textContent = "Reset";
    r.title = `Reset ${name} to its default`;
    r.addEventListener("click", () => {
      reset();
      closeLayoutPopup();
    });
    side.append(r);
  }

  body.append(picture, side);
  content.append(modes, body);

  let blank = mixed;
  function show(): void {
    for (const [id, b] of modeButtons) {
      b.setAttribute("aria-checked", String(id === mode));
    }

    picture.dataset["mode"] = mode;
    boxes.forEach((box, i) => showNumber(box, blank ? undefined : values[i]));
    const same = !blank && spacingMode(values) === "all";
    presetButtons.forEach((b, i) => pressed(b, same && values[0] === SPACING_PRESETS[i]));
  }

  function set(next: number[]): void {
    values = next;
    blank = false;
    show();
    write(numbersText(values, separator));
  }

  show();
  return content;
}

/**
 * Opens the drop-down of a layout property under its value cell (at a point of the page), showing its value. It stays
 * open while the grid redraws; Escape, a press elsewhere, the row's button again or (Dock, alignment) a pick closes it.
 */
export function openLayoutPopup(kind: LayoutPopupKind, name: string, value: string, at: { x: number; y: number }, minWidth: number, write: (text: string) => void, reset?: () => void): HTMLElement {
  closeLayoutPopup();
  const popup = document.createElement("div");
  popup.className = "layout-popup";
  popup.dataset["kind"] = kind;
  popup.dataset["property"] = name;
  popup.setAttribute("role", "dialog");
  popup.setAttribute("aria-label", name);
  popup.style.minWidth = `${Math.round(minWidth)}px`;
  // Anchor's presets go beside the picture when the drop-down, as wide as the cell, has the room; under it when not.
  if (kind === "anchor") {
    popup.style.maxWidth = `${Math.round(Math.max(minWidth, 236))}px`;
  }

  const pickAndClose = (text: string) => {
    close();
    if (text !== value) {
      write(text);
    }
  };
  popup.append(
    kind === "anchor" ? anchorContent(value, write) : kind === "dock" ? dockContent(value, pickAndClose) : kind === "padding" ? paddingContent(name, value, write, reset) : alignmentContent(value, pickAndClose),
  );
  // Measured at the window's left edge first, so its width is not squeezed by the room left of the row.
  popup.style.left = "0px";
  popup.style.top = `${Math.round(at.y)}px`;
  document.body.append(popup);
  // Kept inside the window: moved left or above the row when it would end past the right or bottom edge.
  const box = popup.getBoundingClientRect();
  popup.style.left = `${Math.round(at.x + box.width > window.innerWidth - 4 ? Math.max(4, window.innerWidth - 4 - box.width) : at.x)}px`;

  if (box.bottom > window.innerHeight - 4) {
    popup.style.top = `${Math.max(4, at.y - box.height - 26)}px`;
  }

  popup.addEventListener("keydown", (e) => {
    if (!e.ctrlKey && !e.metaKey) {
      e.stopPropagation();
    }

    if (e.key === "Escape") {
      e.preventDefault();
      close();
    }
  });
  // Escape in a number box with nothing typed closes the drop-down too (with something typed, the box puts its value back).
  popup.addEventListener(
    "keydown",
    (e) => {
      if (e.key === "Escape" && e.target instanceof HTMLInputElement && e.target.value === (e.target.dataset["shown"] ?? "")) {
        e.preventDefault();
        e.stopPropagation();
        close();
      }
    },
    true,
  );
  const outside = (e: PointerEvent): void => {
    if (e.target instanceof Node && !popup.contains(e.target) && !(e.target instanceof Element && e.target.closest(`.property[data-name="${CSS.escape(name)}"] .property-editor`))) {
      close();
    }
  };
  const close = (): void => {
    document.removeEventListener("pointerdown", outside, true);
    const focused = popup.contains(document.activeElement);
    // What was typed in a number box is written as the drop-down closes (a press elsewhere), as leaving the box does.
    if (focused && document.activeElement instanceof HTMLInputElement) {
      document.activeElement.dispatchEvent(new Event("change"));
    }

    popup.remove();
    if (open?.close === close) {
      open = undefined;
    }

    // The focus goes back to the row's button, as from a closed drop-down.
    if (focused) {
      document.querySelector<HTMLElement>(`.property[data-name="${CSS.escape(name)}"] .property-editor`)?.focus();
    }
  };
  document.addEventListener("pointerdown", outside, true);
  open = { name, close };
  (kind === "padding" ? popup.querySelector<HTMLElement>("input") : (popup.querySelector<HTMLElement>('button[aria-pressed="true"]') ?? popup.querySelector<HTMLElement>("button")))?.focus();
  return popup;
}
