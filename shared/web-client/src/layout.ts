// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// The Layout block (Phase 7.1, as the WPF and MAUI designers have one): the Layout category of the property grid opens
// with one block that edits Location, Size, AutoSize, Dock, Anchor, Margin and Padding in place. Each change is the
// property's text through its converter ("164, 104", "Bottom, Right", "3, 3, 3, 3"), one property/set and one undo
// step, as the row would set it. The rows it takes over are listed under it only with Show all on (properties.ts).

import type { PropertyItem } from "../../protocol-ts/src/protocol.generated";

/** The properties the block edits, in its order. */
export const LAYOUT_PROPERTIES: readonly string[] = ["Location", "Size", "AutoSize", "Dock", "Anchor", "Margin", "Padding"];

/** AnchorStyles' sides, in the order its converter writes them ("Top, Bottom, Left, Right"). */
export const ANCHOR_SIDES = ["Top", "Bottom", "Left", "Right"] as const;
export type AnchorSide = (typeof ANCHOR_SIDES)[number];

/** DockStyle's values, in the order the block shows them. */
export const DOCK_STYLES = ["None", "Top", "Bottom", "Left", "Right", "Fill"] as const;

/** Padding's sides, in the order its converter writes them. */
const SIDES = ["Left", "Top", "Right", "Bottom"] as const;

/** The separator a converter put between the numbers of a value ("164, 104" or "164; 104"), with its space. */
export function separatorOf(text: string): string {
  const match = /\d\s*([;,])/.exec(text);
  return `${match?.[1] ?? ","} `;
}

/** The whole numbers of a value ("164, 104"), `count` of them (one number is all of them: Padding's All), or undefined. */
export function readNumbers(text: string | undefined, count: number): number[] | undefined {
  if (text === undefined) {
    return undefined;
  }

  const parts = text.split(/[;,]/).map((p) => p.trim());
  const values = parts.map((p) => (/^-?\d+$/.test(p) ? Number(p) : NaN));
  if (values.some((v) => Number.isNaN(v))) {
    return undefined;
  }

  if (values.length === 1 && count > 1) {
    return Array.from({ length: count }, () => values[0]!);
  }

  return values.length === count ? values : undefined;
}

/** The numbers as the converter reads them back, with the separator the value had. */
export function numbersText(values: readonly number[], separator = ", "): string {
  return values.join(separator);
}

/** The sides an Anchor value names ("Bottom, Right"); none for "None". */
export function anchorSides(text: string): Set<AnchorSide> {
  const names = text.split(",").map((s) => s.trim());
  return new Set(ANCHOR_SIDES.filter((side) => names.includes(side)));
}

/** An Anchor value as its converter writes it: the sides in Top, Bottom, Left, Right order, or "None". */
export function anchorText(sides: ReadonlySet<AnchorSide>): string {
  const on = ANCHOR_SIDES.filter((side) => sides.has(side));
  return on.length > 0 ? on.join(", ") : "None";
}

/** A line under the Anchor picture: what the control does when its container resizes. */
export function anchorHint(sides: ReadonlySet<AnchorSide>, docked: boolean): string {
  if (docked) {
    return "Dock is set: Anchor does not apply.";
  }

  const wide = sides.has("Left") && sides.has("Right");
  const tall = sides.has("Top") && sides.has("Bottom");
  return wide && tall ? "Stretches both ways." : wide ? "Stretches with the width." : tall ? "Stretches with the height." : "";
}

/** The picture of a DockStyle on its button: the filled part of a 20 × 16 box (left, top, width, height). */
const DOCK_PICTURE: Readonly<Record<string, readonly [number, number, number, number]>> = {
  None: [6, 4, 6, 6],
  Top: [1, 1, 16, 4],
  Bottom: [1, 9, 16, 4],
  Left: [1, 1, 5, 12],
  Right: [12, 1, 5, 12],
  Fill: [1, 1, 16, 12],
};

/** A dock button's picture. */
export function dockPicture(dock: string): HTMLElement {
  const frame = document.createElement("span");
  frame.className = "layout-dock-picture";
  frame.setAttribute("aria-hidden", "true");
  const fill = document.createElement("span");
  const [left, top, width, height] = DOCK_PICTURE[dock] ?? DOCK_PICTURE["None"]!;
  fill.style.left = `${left}px`;
  fill.style.top = `${top}px`;
  fill.style.width = `${width}px`;
  fill.style.height = `${height}px`;
  frame.append(fill);
  return frame;
}

/** What the block writes through. */
export interface LayoutBlockHost {
  /** Sets a property of the selection to its text (property/set). */
  set(name: string, text: string): void;
}

/** A number box: Enter or leaving it writes it, Up and Down step it (Shift: by ten), Escape puts back the value. */
export function numberBox(label: string, part: string, commit: (value: number) => void): HTMLInputElement {
  const input = document.createElement("input");
  input.type = "text";
  input.inputMode = "numeric";
  input.className = "layout-number";
  input.dataset["part"] = part;
  input.setAttribute("aria-label", label);
  input.title = label;
  input.spellcheck = false;
  const write = () => {
    const text = input.value.trim();
    if (!/^-?\d+$/.test(text)) {
      input.value = input.dataset["shown"] ?? "";
      return;
    }

    if (text !== input.dataset["shown"]) {
      input.dataset["shown"] = text;
      commit(Number(text));
    }
  };
  input.addEventListener("keydown", (e) => {
    // The designer's shortcuts with Ctrl (Save, Undo...) go on, with what was typed written first.
    if (e.ctrlKey || e.metaKey) {
      write();
      return;
    }

    e.stopPropagation();
    if (e.key === "Enter") {
      e.preventDefault();
      write();
    } else if (e.key === "Escape") {
      e.preventDefault();
      input.value = input.dataset["shown"] ?? "";
    } else if (e.key === "ArrowUp" || e.key === "ArrowDown") {
      e.preventDefault();
      const value = Number(/^-?\d+$/.test(input.value.trim()) ? input.value.trim() : input.dataset["shown"] ?? "0");
      input.value = String(value + (e.key === "ArrowUp" ? 1 : -1) * (e.shiftKey ? 10 : 1));
      write();
    }
  });
  input.addEventListener("change", write);
  return input;
}

/** Shows a value in a number box unless something not yet written is being typed in it. */
export function showNumber(input: HTMLInputElement, value: number | undefined): void {
  const text = value === undefined ? "" : String(value);
  // A box with the focus but still showing the last value (one tabbed into) shows the new one too.
  const typing = document.activeElement === input && input.value !== (input.dataset["shown"] ?? "");
  input.dataset["shown"] = text;
  if (!typing && input.value !== text) {
    // Tabbing in selects the text: it stays selected with the new value.
    const selected = document.activeElement === input && input.selectionStart === 0 && input.selectionEnd === input.value.length;
    input.value = text;
    if (selected) {
      input.select();
    }
  }
}

function labelled(text: string): HTMLElement {
  const label = document.createElement("span");
  label.className = "layout-label";
  label.textContent = text;
  return label;
}

function check(text: string, name: string, change: (on: boolean) => void): { label: HTMLLabelElement; box: HTMLInputElement } {
  const label = document.createElement("label");
  label.className = "layout-check";
  const box = document.createElement("input");
  box.type = "checkbox";
  box.dataset["name"] = name;
  box.addEventListener("change", () => change(box.checked));
  box.addEventListener("keydown", (e) => {
    if (!e.ctrlKey && !e.metaKey) {
      e.stopPropagation();
    }
  });
  label.append(box, document.createTextNode(text));
  return { label, box };
}

/**
 * The Layout block of one component. It is made once and kept while the grid redraws (the same element is put back,
 * so a box being typed in keeps its text); <see cref="update"/> shows the component's values.
 */
export class LayoutBlock {
  readonly element: HTMLElement;
  private items = new Map<string, PropertyItem>();
  private readonly rows = new Map<string, HTMLElement[]>();
  private readonly numbers = new Map<string, HTMLInputElement>();
  private readonly docks = new Map<string, HTMLButtonElement>();
  private readonly bars = new Map<AnchorSide, HTMLButtonElement>();
  private readonly anchorBox: HTMLElement;
  private readonly anchorValue: HTMLElement;
  private readonly anchorNote: HTMLElement;
  private readonly autoSize: HTMLInputElement;
  private readonly contentSize: HTMLElement;
  private readonly spacing: HTMLElement;
  private readonly linkBoxes = new Map<string, HTMLInputElement>();
  /** Whether a side of Margin or Padding writes all four: the check under the picture, first on when all are equal. */
  private readonly linked = new Map<string, boolean>();
  private component: string | null = null;

  constructor(private readonly host: LayoutBlockHost) {
    this.element = document.createElement("div");
    this.element.className = "layout-block";
    this.element.setAttribute("role", "group");
    this.element.setAttribute("aria-label", "Layout");

    const pair = (name: string, parts: readonly [string, string], labels: readonly [string, string]) => {
      const fields = document.createElement("div");
      fields.className = "layout-pair";
      parts.forEach((part, i) => {
        const field = document.createElement("label");
        field.className = "layout-field";
        const tag = document.createElement("span");
        tag.textContent = part;
        tag.setAttribute("aria-hidden", "true");
        const input = numberBox(`${name} ${labels[i]}`, `${name}.${labels[i]}`, (value) => this.writePair(name, i, value));
        this.numbers.set(`${name}.${labels[i]}`, input);
        field.append(tag, input);
        fields.append(field);
      });
      return fields;
    };

    const location = [labelled("Location"), pair("Location", ["X", "Y"], ["X", "Y"])];
    const size = [labelled("Size"), pair("Size", ["W", "H"], ["Width", "Height"])];
    const auto = check("AutoSize", "AutoSize", (on) => this.host.set("AutoSize", on ? "True" : "False"));
    this.autoSize = auto.box;
    const autoRow = [document.createElement("span"), auto.label];

    const dockGroup = document.createElement("div");
    dockGroup.className = "layout-docks";
    dockGroup.setAttribute("role", "group");
    dockGroup.setAttribute("aria-label", "Dock");
    for (const dock of DOCK_STYLES) {
      const button = document.createElement("button");
      button.type = "button";
      button.className = "layout-dock";
      button.dataset["dock"] = dock;
      button.title = dock;
      button.setAttribute("aria-label", `Dock ${dock}`);
      button.append(dockPicture(dock));
      button.addEventListener("click", () => this.host.set("Dock", dock));
      this.docks.set(dock, button);
      dockGroup.append(button);
    }

    const dockRow = [labelled("Dock"), dockGroup];

    const anchor = document.createElement("div");
    anchor.className = "layout-anchor-row";
    this.anchorBox = anchorPicture((side) => {
      const sides = anchorSides(this.items.get("Anchor")?.valueText ?? "");
      if (sides.has(side)) {
        sides.delete(side);
      } else {
        sides.add(side);
      }

      this.host.set("Anchor", anchorText(sides));
    }, this.bars);
    const anchorText_ = document.createElement("div");
    anchorText_.className = "layout-anchor-text";
    this.anchorValue = document.createElement("span");
    this.anchorValue.className = "layout-anchor-value";
    this.anchorNote = document.createElement("span");
    this.anchorNote.className = "layout-note";
    anchorText_.append(this.anchorValue, this.anchorNote);
    anchor.append(this.anchorBox, anchorText_);
    const anchorRow = [labelled("Anchor"), anchor];

    this.spacing = document.createElement("div");
    this.spacing.className = "layout-spacing";
    const margin = document.createElement("div");
    margin.className = "layout-margin";
    margin.dataset["name"] = "Margin";
    const marginTag = document.createElement("span");
    marginTag.className = "layout-spacing-tag";
    marginTag.textContent = "Margin";
    const padding = document.createElement("div");
    padding.className = "layout-padding";
    padding.dataset["name"] = "Padding";
    const paddingTag = document.createElement("span");
    paddingTag.className = "layout-spacing-tag";
    paddingTag.textContent = "Padding";
    this.contentSize = document.createElement("span");
    this.contentSize.className = "layout-content";
    padding.append(paddingTag, this.contentSize);
    margin.append(marginTag, padding);
    for (const name of ["Margin", "Padding"]) {
      const box = name === "Margin" ? margin : padding;
      SIDES.forEach((side, i) => {
        const input = numberBox(`${name} ${side}`, `${name}.${side}`, (value) => this.writeSide(name, i, value));
        input.classList.add("layout-side");
        input.dataset["side"] = side;
        this.numbers.set(`${name}.${side}`, input);
        box.append(input);
      });
    }

    const links = document.createElement("div");
    links.className = "layout-links";
    for (const [name, text] of [
      ["Margin", "Same margin on all sides"],
      ["Padding", "Same padding"],
    ] as const) {
      const link = check(text, `${name}.linked`, (on) => this.linked.set(name, on));
      link.label.dataset["for"] = name;
      this.linkBoxes.set(name, link.box);
      links.append(link.label);
    }

    this.spacing.append(margin, links);
    const spacingRow = [labelled("Spacing"), this.spacing];

    this.rows.set("Location", location);
    this.rows.set("Size", size);
    this.rows.set("AutoSize", autoRow);
    this.rows.set("Dock", dockRow);
    this.rows.set("Anchor", anchorRow);
    this.rows.set("Spacing", spacingRow);
    for (const row of [location, size, autoRow, dockRow, anchorRow, spacingRow]) {
      this.element.append(...row);
    }
  }

  /** Whether the block edits the property (the component has it), so its row is not listed without Show all. */
  takes(name: string): boolean {
    return LAYOUT_PROPERTIES.includes(name) && this.items.has(name);
  }

  /** Whether the component has any of the block's properties. */
  get isEmpty(): boolean {
    return this.items.size === 0;
  }

  /** Shows the component's values (its property rows); locked: the document is read-only. */
  update(component: string, items: readonly PropertyItem[], locked: boolean): void {
    if (component !== this.component) {
      this.component = component;
      this.linked.clear();
    }

    this.items = new Map(items.filter((i) => LAYOUT_PROPERTIES.includes(i.name) && !i.isMixed).map((i) => [i.name, i]));
    const has = (name: string) => this.items.has(name);
    const show = (row: string, visible: boolean) => {
      for (const element of this.rows.get(row) ?? []) {
        element.hidden = !visible;
      }
    };
    show("Location", has("Location"));
    show("Size", has("Size"));
    show("AutoSize", has("AutoSize"));
    show("Dock", has("Dock"));
    show("Anchor", has("Anchor"));
    const spacingParts = ["Margin", "Padding"].filter(has);
    show("Spacing", spacingParts.length > 0);
    this.spacing.dataset["parts"] = spacingParts.join(" ");

    const editable = (name: string) => !locked && !(this.items.get(name)?.isReadOnly ?? true);
    for (const name of ["Location", "Size"]) {
      const values = readNumbers(this.items.get(name)?.valueText, 2);
      const [first, second] = name === "Location" ? ["X", "Y"] : ["Width", "Height"];
      for (const [i, part] of [first, second].entries()) {
        const input = this.numbers.get(`${name}.${part}`)!;
        showNumber(input, values?.[i]);
        input.disabled = !editable(name);
      }
    }

    const size = readNumbers(this.items.get("Size")?.valueText, 2);
    this.contentSize.textContent = size ? `${size[0]} × ${size[1]}` : "";

    this.autoSize.checked = this.items.get("AutoSize")?.valueText === "True";
    this.autoSize.disabled = !editable("AutoSize");

    const dock = this.items.get("Dock")?.valueText ?? "None";
    for (const [value, button] of this.docks) {
      button.setAttribute("aria-pressed", String(value === dock));
      button.disabled = !editable("Dock");
    }

    const docked = has("Dock") && dock !== "None";
    const sides = anchorSides(this.items.get("Anchor")?.valueText ?? "");
    for (const [side, button] of this.bars) {
      button.setAttribute("aria-pressed", String(sides.has(side)));
      button.disabled = docked || !editable("Anchor");
    }

    this.anchorBox.classList.toggle("disabled", docked);
    this.anchorValue.textContent = this.items.get("Anchor")?.valueText ?? "";
    this.anchorNote.textContent = anchorHint(sides, docked);

    for (const name of ["Margin", "Padding"]) {
      const values = readNumbers(this.items.get(name)?.valueText, 4);
      SIDES.forEach((side, i) => {
        const input = this.numbers.get(`${name}.${side}`)!;
        showNumber(input, values?.[i]);
        input.disabled = !editable(name);
      });
      if (!this.linked.has(name)) {
        this.linked.set(name, values !== undefined && values.every((v) => v === values[0]));
      }

      const link = this.linkBoxes.get(name)!;
      link.checked = this.linked.get(name)!;
      link.disabled = !editable(name);
      link.parentElement!.hidden = !has(name);
    }
  }

  private writePair(name: string, index: number, value: number): void {
    const item = this.items.get(name);
    const values = readNumbers(item?.valueText, 2);
    if (!item || !values) {
      return;
    }

    values[index] = value;
    this.host.set(name, numbersText(values, separatorOf(item.valueText)));
  }

  private writeSide(name: string, index: number, value: number): void {
    const item = this.items.get(name);
    const values = readNumbers(item?.valueText, 4);
    if (!item || !values) {
      return;
    }

    const next = this.linked.get(name) ? values.map(() => value) : values.map((v, i) => (i === index ? value : v));
    this.host.set(name, numbersText(next, separatorOf(item.valueText)));
  }
}

/**
 * The Anchor picture: a control in the middle and a bar from each side of it to its container's edge; a bar is a
 * button that turns that side on and off (aria-pressed). The block's is small, the drop-down's bigger (CSS).
 */
export function anchorPicture(toggle: (side: AnchorSide) => void, bars: Map<AnchorSide, HTMLButtonElement>, caption = ""): HTMLElement {
  const box = document.createElement("div");
  box.className = "layout-anchor";
  box.setAttribute("role", "group");
  box.setAttribute("aria-label", "Anchor");
  const control = document.createElement("span");
  control.className = "layout-anchor-control";
  control.textContent = caption;
  box.append(control);
  for (const side of ANCHOR_SIDES) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "layout-anchor-bar";
    button.dataset["side"] = side;
    button.title = side;
    button.setAttribute("aria-label", `Anchor ${side}`);
    const bar = document.createElement("span");
    bar.setAttribute("aria-hidden", "true");
    button.append(bar);
    button.addEventListener("click", () => toggle(side));
    bars.set(side, button);
    box.append(button);
  }

  return box;
}
