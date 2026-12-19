// The document outline (Phase 7.2): the root's control tree and the component tray as the server describes them
// (outline/get). Selection is shared with the surface (selection/set, selection/changed); the toolbar runs the outline
// commands of the command protocol; a drag in the tree is one component/move. The client refuses drops the tree's data
// says are invalid (acceptsChildren, a control into itself); the server checks again.

import type { OutlineNode } from "../../protocol-ts/src/protocol.generated";
import { readOutline } from "./outlineread";
import type { RpcClient } from "./rpc";
import { inheritedGlyphMarkup } from "./glyphs";
import { t } from "./i18n";
import { iconElement, toolIconMarkup } from "./icons";
import { ignoreReadOnly } from "./readonly";

export type DropPosition = "before" | "after" | "into";

/** The parent of every node (the root has none), by id. */
export function parents(root: OutlineNode): Map<string, OutlineNode> {
  const map = new Map<string, OutlineNode>();
  const walk = (node: OutlineNode) => {
    for (const child of node.children) {
      map.set(child.id, node);
      walk(child);
    }
  };
  walk(root);
  return map;
}

/** Whether <c>id</c> is <c>ancestor</c> or inside it. */
function within(id: string, ancestor: string, parentOf: Map<string, OutlineNode>): boolean {
  for (let current: string | undefined = id; current !== undefined; current = parentOf.get(current)?.id) {
    if (current === ancestor) {
      return true;
    }
  }

  return false;
}

/** Where a drop puts the dragged controls: the parent and the index among its other children; null when refused. */
export function dropTarget(root: OutlineNode, dragged: readonly string[], targetId: string, position: DropPosition): { parentId: string; index: number } | null {
  const parentOf = parents(root);
  const find = (id: string): OutlineNode | undefined => (id === root.id ? root : parentOf.get(id)?.children.find((c) => c.id === id));
  const target = find(targetId);
  if (!target || dragged.length === 0 || dragged.includes(root.id)) {
    return null;
  }

  const parent = position === "into" ? target : parentOf.get(targetId);
  if (!parent || !parent.acceptsChildren || dragged.some((id) => within(parent.id, id, parentOf)) || (position !== "into" && dragged.includes(targetId))) {
    return null;
  }

  // The index among the parent's children without the dragged ones (the server counts the same way).
  const others = parent.children.filter((c) => !dragged.includes(c.id));
  if (position === "into") {
    return { parentId: parent.id, index: 0 };
  }

  const at = others.findIndex((c) => c.id === targetId);
  return { parentId: parent.id, index: position === "before" ? at : at + 1 };
}

/** The drop position from where the pointer is in a row: the top quarter before, the bottom quarter after, else into (when allowed). */
export function dropPosition(offsetY: number, height: number, acceptsChildren: boolean): DropPosition {
  if (offsetY < height / 4) {
    return "before";
  }

  if (offsetY > (height * 3) / 4 || !acceptsChildren) {
    return offsetY < height / 2 ? "before" : "after";
  }

  return "into";
}

/** A row of the tree as the keyboard moves through it: its depth, and whether it has children shown or folded. */
export interface TreeRow {
  id: string;
  depth: number;
  hasChildren: boolean;
  open: boolean;
}

/**
 * The selection a click on a row makes, as a tree view's: alone, the row; with Ctrl (Cmd), the row added to the
 * selection or taken from it; with Shift, the rows shown from the anchor (the row last clicked without Shift) to it,
 * added to the selection with Ctrl and Shift. <c>rows</c> are the ids of the rows shown, top to bottom.
 */
export function clickSelection(rows: readonly string[], selection: readonly string[], anchor: string | null, id: string, ctrl: boolean, shift: boolean): string[] {
  const from = anchor === null ? -1 : rows.indexOf(anchor);
  const to = rows.indexOf(id);
  if (shift && from >= 0 && to >= 0) {
    const range = rows.slice(Math.min(from, to), Math.max(from, to) + 1);
    return ctrl ? [...selection.filter((s) => !range.includes(s)), ...range] : range;
  }

  if (ctrl) {
    return selection.includes(id) ? selection.filter((s) => s !== id) : [...selection, id];
  }

  return [id];
}

/** What a key does in the tree: moves the active row, folds or unfolds a row, or selects the active one. */
export type TreeKeyAction = { active: string } | { toggle: string } | { select: string };

/**
 * A key in the tree, as Visual Studio's Document Outline and every tree view take it: Up and Down move to the row
 * before and after, Home and End to the first and last; Right unfolds a folded row, and moves to the first child of an
 * open one; Left folds an open row, and moves to the parent of any other; Enter and Space select the active row.
 * Null for a key that is not the tree's, and for one that changes nothing (Up on the first row). <c>rows</c> are the
 * rows shown, top to bottom; without an active row a key that moves goes to the first.
 */
export function treeKey(rows: readonly TreeRow[], active: string | null, key: string): TreeKeyAction | null {
  if (rows.length === 0) {
    return null;
  }

  const at = active === null ? -1 : rows.findIndex((r) => r.id === active);
  const to = (index: number): TreeKeyAction | null => (index === at || index < 0 || index >= rows.length ? null : { active: rows[index]!.id });
  if (at < 0) {
    return ["ArrowDown", "ArrowUp", "ArrowLeft", "ArrowRight", "Home"].includes(key) ? to(0) : key === "End" ? to(rows.length - 1) : null;
  }

  const row = rows[at]!;
  switch (key) {
    case "ArrowDown":
      return to(at + 1);
    case "ArrowUp":
      return to(at - 1);
    case "Home":
      return to(0);
    case "End":
      return to(rows.length - 1);
    case "ArrowRight":
      return row.hasChildren ? (row.open ? to(at + 1) : { toggle: row.id }) : null;
    case "ArrowLeft": {
      if (row.hasChildren && row.open) {
        return { toggle: row.id };
      }

      for (let i = at - 1; i >= 0; i--) {
        if (rows[i]!.depth < row.depth) {
          return to(i);
        }
      }

      return null;
    }
    case "Enter":
    case " ":
      return { select: row.id };
    default:
      return null;
  }
}

const outlineCommands = [
  ["outline.moveUp", "Move Up", "moveup"],
  ["outline.moveDown", "Move Down", "movedown"],
  ["outline.promote", "Promote", "promote"],
  ["outline.demote", "Demote", "demote"],
  // Delete: the selected components (not the root), as the designer's Delete.
  ["edit.delete", "Delete", "remove"],
] as const;

export class OutlinePanel {
  private root: OutlineNode | null = null;
  private tray: readonly OutlineNode[] = [];
  private selection: readonly string[] = [];
  private readonly collapsed = new Set<string>();
  private readonly tree: HTMLElement;
  private dragged: readonly string[] = [];
  /** The ids of the components a base class created, from the last tree. */
  private inherited = new Set<string>();
  /** The ids of the controls inside a control hidden on the surface, from the last tree. */
  private underHidden = new Set<string>();
  /** The rows shown, top to bottom (the tree's and the tray's), as the keyboard moves through them. */
  private shown: TreeRow[] = [];
  /** The row the keyboard is on (aria-activedescendant), or null before the tree was entered. */
  private active: string | null = null;
  /** The row a Shift+click selects from: the one last clicked without Shift. */
  private anchor: string | null = null;

  /** Called for the context menu of a row (a right click, or the menu key on the active row), once its component is selected. */
  onContextMenu: ((x: number, y: number, id: string) => void) | null = null;

  constructor(
    private readonly element: HTMLElement,
    private readonly client: RpcClient,
    private readonly documentId: number,
  ) {
    const bar = document.createElement("div");
    bar.className = "outline-bar";
    for (const [id, label, glyph] of outlineCommands) {
      bar.append(this.button(glyph, label, () => void client.request("command/invoke", { documentId, commandId: id }), id));
    }

    bar.append(
      this.button("expandall", "Expand All", () => {
        this.collapsed.clear();
        this.render();
      }),
      this.button("collapseall", "Collapse All", () => {
        const walk = (node: OutlineNode) => {
          if (node.children.length > 0 && node !== this.root) {
            this.collapsed.add(node.id);
          }

          node.children.forEach(walk);
        };
        if (this.root) {
          walk(this.root);
        }

        this.render();
      }),
    );
    this.tree = document.createElement("div");
    this.tree.className = "outline-tree";
    this.tree.setAttribute("role", "tree");
    // The tree is one stop of the Tab key, and the keyboard moves through its rows (treeKey), selecting the row it
    // moves to, as Visual Studio's Document Outline does; Delete deletes the selection. A click on a node selects the
    // component and leaves the focus in the tree, so the keys after it are the tree's (in a tool window there is no
    // design to take them, and on the page the arrows would move the control instead of the selection).
    this.tree.tabIndex = 0;
    // (For the length of a press the tree is not focusable: the browser gives the focus at the press, and taking it
    // back afterwards would end a drag of the row that begins with the same press.)
    this.tree.addEventListener("pointerdown", () => {
      this.tree.removeAttribute("tabindex");
      const restore = () => {
        this.tree.tabIndex = 0;
        for (const type of ["pointerup", "pointercancel", "dragend"]) {
          window.removeEventListener(type, restore, true);
        }
      };
      for (const type of ["pointerup", "pointercancel", "dragend"]) {
        window.addEventListener(type, restore, true);
      }
    });
    this.tree.addEventListener("focus", () => {
      // Entered with the keyboard: on the selected component, or the first row.
      if (this.active === null || !this.shown.some((r) => r.id === this.active)) {
        this.active = this.shown.find((r) => this.selection.includes(r.id))?.id ?? this.shown[0]?.id ?? null;
      }

      this.markActive();
    });
    this.tree.addEventListener("keydown", (e) => {
      if (e.target !== this.tree || e.ctrlKey || e.metaKey || e.altKey) {
        return;
      }

      // The menu key (and Shift+F10): the context menu of the active row, at the row.
      if ((e.key === "ContextMenu" || (e.key === "F10" && e.shiftKey)) && this.active !== null) {
        e.preventDefault();
        e.stopPropagation();
        const box = this.tree.querySelector<HTMLElement>(`[data-id="${CSS.escape(this.active)}"]`)?.getBoundingClientRect();
        void this.menu(this.active, box ? box.left + 16 : 0, box ? box.bottom : 0);
        return;
      }

      // Delete: the selection, as the designer's Delete (the root stays; refused in a read-only document).
      if (e.key === "Delete" && !e.shiftKey) {
        e.preventDefault();
        e.stopPropagation();
        void this.client.request("command/invoke", { documentId: this.documentId, commandId: "edit.delete" }).catch(ignoreReadOnly);
        return;
      }

      const known = ["ArrowDown", "ArrowUp", "ArrowLeft", "ArrowRight", "Home", "End", "Enter", " "].includes(e.key);
      if (!known) {
        return;
      }

      // The tree's keys are not the page's (they would scroll it) nor the design's.
      e.preventDefault();
      e.stopPropagation();
      const action = treeKey(this.shown, this.active, e.key);
      if (action === null) {
        return;
      }

      if ("active" in action) {
        // The row moved to is the selection (and where a Shift+click selects from).
        this.active = action.active;
        this.anchor = action.active;
        this.markActive();
        void this.client.request("selection/set", { documentId: this.documentId, componentIds: [action.active] });
      } else if ("toggle" in action) {
        if (this.collapsed.has(action.toggle)) {
          this.collapsed.delete(action.toggle);
        } else {
          this.collapsed.add(action.toggle);
        }

        this.render();
      } else {
        void this.client.request("selection/set", { documentId: this.documentId, componentIds: [action.select] });
      }
    });
    element.replaceChildren(bar, this.tree);

    client.on("outline/changed", (p) => {
      if (p.documentId === documentId) {
        void this.refresh();
      }
    });
    client.on("selection/changed", (p) => {
      if (p.documentId === documentId) {
        this.selection = p.componentIds;
        this.render();
      }
    });
    client.on("commands/changed", (p) => {
      if (p.documentId === documentId) {
        for (const state of p.states) {
          const button = bar.querySelector<HTMLButtonElement>(`[data-command="${state.id}"]`);
          if (button) {
            button.disabled = !state.enabled;
          }
        }
      }
    });
  }

  /** Reads the tree again (outline/get). */
  async refresh(selection?: readonly string[]): Promise<void> {
    if (selection) {
      this.selection = selection;
    }

    const outline = await readOutline(this.client, this.documentId);
    this.root = outline.root;
    // The tray also lists the strips (they show in Visual Studio's tray); the outline has them in the tree.
    const inTree = new Set<string>();
    const walk = (n: OutlineNode) => {
      inTree.add(n.id);
      n.children.forEach(walk);
    };
    walk(outline.root);
    this.tray = outline.tray.filter((n) => !inTree.has(n.id));
    this.render();
  }

  private button(icon: string, title: string, run: () => void, command?: string): HTMLButtonElement {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "icon-button";
    button.innerHTML = toolIconMarkup(icon);
    button.title = title;
    button.setAttribute("aria-label", title);
    if (command) {
      button.dataset["command"] = command;
    }

    button.addEventListener("click", run);
    return button;
  }

  /**
   * A row's eye or padlock: hides or shows the control on the design surface, locks or unlocks it
   * (component/setDesignFlags, one undo step; kept in the .resx). <c>state</c> is <c>own</c> when the control is
   * hidden or locked, <c>inherited</c> when a control around it is hidden (the eye shows dimmed; a click hides this
   * one too), <c>off</c> otherwise.
   */
  private flag(node: OutlineNode, which: "isHidden" | "isLocked", state: "own" | "inherited" | "off"): HTMLButtonElement {
    const eye = which === "isHidden";
    const button = document.createElement("button");
    button.type = "button";
    button.className = `outline-flag ${eye ? "outline-eye" : "outline-lock"}`;
    button.dataset["state"] = state;
    button.tabIndex = -1;
    button.setAttribute("aria-pressed", String(state === "own"));
    const label = eye
      ? state === "own" ? t("Show on the design surface") : state === "inherited" ? t("Hidden with its parent") : t("Hide on the design surface")
      : state === "own" ? t("Unlock") : t("Lock");
    button.title = label;
    button.setAttribute("aria-label", label);
    const glyph = document.createElement("span");
    glyph.className = "outline-flag-glyph";
    glyph.dataset["glyph"] = eye ? (state === "off" ? "eye" : "eyeoff") : state === "off" ? "unlock" : "lock";
    glyph.setAttribute("aria-hidden", "true");
    button.append(glyph);
    // The row selects on a click and drags; its toggles do neither.
    button.draggable = false;
    button.addEventListener("pointerdown", (e) => e.stopPropagation());
    button.addEventListener("dragstart", (e) => {
      e.preventDefault();
      e.stopPropagation();
    });
    button.addEventListener("click", (e) => {
      e.stopPropagation();
      void this.client
        .request("component/setDesignFlags", { documentId: this.documentId, componentIds: [node.id], [which]: state !== "own" })
        .catch(ignoreReadOnly);
    });
    return button;
  }

  /** Marks the row the keyboard is on, names it to assistive technology, and brings it into view. */
  /** Selects the component when it is not in the selection, then asks for its context menu. */
  private async menu(id: string, x: number, y: number): Promise<void> {
    this.active = id;
    if (!this.selection.includes(id)) {
      this.anchor = id;
      await this.client.request("selection/set", { documentId: this.documentId, componentIds: [id] }).catch(() => undefined);
    }

    this.onContextMenu?.(x, y, id);
  }

  private markActive(): void {
    this.tree.removeAttribute("aria-activedescendant");
    for (const row of this.tree.querySelectorAll<HTMLElement>(".outline-node")) {
      if (row.dataset["id"] === this.active) {
        row.dataset["active"] = "";
        this.tree.setAttribute("aria-activedescendant", row.id);
        if (document.activeElement === this.tree) {
          row.scrollIntoView?.({ block: "nearest" });
        }
      } else {
        delete row.dataset["active"];
      }
    }
  }

  private render(): void {
    if (!this.root) {
      return;
    }

    const rows: HTMLElement[] = [];
    this.shown = [];
    this.inherited = new Set<string>();
    this.underHidden = new Set<string>();
    const collect = (node: OutlineNode, hidden = false) => {
      if (node.inheritance) {
        this.inherited.add(node.id);
      }

      if (hidden) {
        this.underHidden.add(node.id);
      }

      node.children.forEach((c) => collect(c, hidden || node.isHidden === true));
    };
    collect(this.root);
    this.tray.forEach((n) => collect(n));
    const add = (node: OutlineNode, depth: number, inTray = false) => {
      const row = this.row(node, depth, inTray);
      row.id = `outline-row-${this.shown.length}`;
      row.setAttribute("aria-level", String(depth + 1));
      this.shown.push({ id: node.id, depth, hasChildren: !inTray && node.children.length > 0, open: !this.collapsed.has(node.id) });
      rows.push(row);
    };
    const walk = (node: OutlineNode, depth: number) => {
      add(node, depth);
      if (!this.collapsed.has(node.id)) {
        node.children.forEach((c) => walk(c, depth + 1));
      }
    };
    walk(this.root, 0);
    if (this.tray.length > 0) {
      const header = document.createElement("div");
      header.className = "outline-tray";
      header.textContent = "Components";
      rows.push(header);
      this.tray.forEach((n) => add(n, 1, true));
    }

    // A row that is gone (its parent was folded, the component deleted) is not the keyboard's any more.
    if (this.active !== null && !this.shown.some((r) => r.id === this.active)) {
      this.active = null;
    }

    this.tree.replaceChildren(...rows);
    this.markActive();
    this.element.dataset["tree"] = this.serialize(this.root);
  }

  /** The tree as text (for tests): id(children...). */
  private serialize(node: OutlineNode): string {
    return node.children.length === 0 ? node.id : `${node.id}(${node.children.map((c) => this.serialize(c)).join(",")})`;
  }

  private row(node: OutlineNode, depth: number, inTray = false): HTMLElement {
    const row = document.createElement("div");
    row.className = "outline-node";
    row.dataset["id"] = node.id;
    row.setAttribute("role", "treeitem");
    row.setAttribute("aria-selected", String(this.selection.includes(node.id)));
    // The indent is the host's (styles.css: --p-indent per level).
    row.style.setProperty("--depth", String(depth));
    const toggle = document.createElement("span");
    toggle.className = "outline-toggle twisty";
    if (node.children.length > 0) {
      const open = !this.collapsed.has(node.id);
      row.setAttribute("aria-expanded", String(open));
      toggle.dataset["open"] = String(open);
      toggle.innerHTML = toolIconMarkup("chevron");
      toggle.addEventListener("click", (e) => {
        e.stopPropagation();
        if (this.collapsed.has(node.id)) {
          this.collapsed.delete(node.id);
        } else {
          this.collapsed.add(node.id);
        }

        this.render();
      });
    }

    const type = document.createElement("span");
    type.className = "outline-type";
    type.textContent = node.typeName.split(".").pop() ?? "";
    // The type's icon: tray components are not controls.
    const name = document.createElement("span");
    name.className = "outline-name";
    name.textContent = node.id;
    row.append(toggle, iconElement(node.typeName, !inTray), name, " ", type);
    if (node.inheritance) {
      // Inherited from the base class: the surface's badge and its tooltip; never dragged (the server refuses
      // to move an inherited component to another parent or place).
      row.dataset["inheritance"] = node.inheritance;
      const text = node.inheritance === "inheritedReadOnly" ? t("Inherited control (Private)") : t("Inherited control");
      const mark = document.createElement("span");
      mark.className = "outline-inherited";
      mark.title = text;
      mark.innerHTML = inheritedGlyphMarkup(text);
      row.append(mark);
    }

    // The eye (hidden on the design surface) and the padlock (Locked), at the right, as Visual Studio's Document
    // Outline and the WPF and MAUI designers show them.
    if (node.isHidden !== undefined || node.isLocked !== undefined) {
      if (node.isHidden === true || this.underHidden.has(node.id)) {
        row.dataset["hidden"] = "";
      }

      const flags = document.createElement("span");
      flags.className = "outline-flags";
      if (node.isHidden !== undefined) {
        flags.append(this.flag(node, "isHidden", node.isHidden ? "own" : this.underHidden.has(node.id) ? "inherited" : "off"));
      }

      if (node.isLocked !== undefined) {
        flags.append(this.flag(node, "isLocked", node.isLocked ? "own" : "off"));
      }

      row.append(flags);
    }

    row.addEventListener("click", (e) => {
      // Where the keyboard starts from, when the tree is entered with it later.
      this.active = node.id;
      const ids = clickSelection(this.shown.map((r) => r.id), this.selection, this.anchor, node.id, e.ctrlKey || e.metaKey, e.shiftKey);
      if (!e.shiftKey || this.anchor === null) {
        this.anchor = node.id;
      }

      void this.client.request("selection/set", { documentId: this.documentId, componentIds: ids.length > 0 ? ids : [this.root!.id] });
      // The keys after the click are the tree's: Up and Down move the selection, Delete deletes it.
      this.tree.focus({ preventScroll: true });
    });

    // The context menu of the component, as on the surface: a row outside the selection is selected first.
    row.addEventListener("contextmenu", (e) => {
      e.preventDefault();
      e.stopPropagation();
      void this.menu(node.id, e.clientX, e.clientY);
    });

    if (inTray || node === this.root) {
      return row;
    }

    // Drag and drop: the selection when the node is in it, else the node. An inherited node is not dragged,
    // nor a selection that holds one; it can still take a drop.
    row.draggable = !node.inheritance;
    row.addEventListener("dragstart", (e) => {
      if (node.inheritance || this.selection.some((s) => this.inherited.has(s))) {
        e.preventDefault();
        return;
      }

      this.dragged = this.selection.includes(node.id) ? this.selection.filter((s) => s !== this.root!.id) : [node.id];
      e.dataTransfer?.setData("text/plain", this.dragged.join(","));
    });
    const target = (e: DragEvent) => {
      const box = row.getBoundingClientRect();
      const position = dropPosition(e.clientY - box.top, box.height, node.acceptsChildren);
      return { position, drop: this.root ? dropTarget(this.root, this.dragged, node.id, position) : null };
    };
    row.addEventListener("dragover", (e) => {
      const { position, drop } = target(e);
      row.dataset["drop"] = drop ? position : "refused";
      if (drop) {
        e.preventDefault();
      }
    });
    row.addEventListener("dragleave", () => delete row.dataset["drop"]);
    row.addEventListener("drop", (e) => {
      e.preventDefault();
      delete row.dataset["drop"];
      const { drop } = target(e);
      if (drop) {
        // Refused in a document its host holds read-only: the banner says why.
        void this.client
          .request("component/move", { documentId: this.documentId, componentIds: [...this.dragged], parentId: drop.parentId, index: drop.index })
          .catch(ignoreReadOnly);
      }
    });
    return row;
  }
}
