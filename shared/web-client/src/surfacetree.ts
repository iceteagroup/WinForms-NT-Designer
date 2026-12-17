// The design surface as elements for a screen reader: the surface is drawn on canvases, so a hidden tree
// lists the form's controls as the outline has them, and the surface's active descendant is the selected one. A screen
// reader then names the control the keyboard or a click selects ("okButton, Button, 2 of 5, level 2"), as UI Automation
// names the controls as is usual.

import type { OutlineNode } from "../../protocol-ts/src/protocol.generated";

/** One control of the surface tree. */
export interface SurfaceTreeItem {
  id: string;
  /** What is read: the name and the short type name. */
  label: string;
  /** The short type name. */
  typeName: string;
  level: number;
  posInSet: number;
  setSize: number;
  parentId: string | null;
}

/** The short name of a type (`System.Windows.Forms.Button` gives `Button`, a generic's arity dropped). */
export function shortTypeName(typeName: string): string {
  const name = typeName.slice(typeName.lastIndexOf(".") + 1);
  const tick = name.indexOf("`");
  return tick >= 0 ? name.slice(0, tick) : name;
}

/**
 * The items of the tree, depth first, as the outline lists them (the root is level 1), then the tray's components. A
 * strip the outline lists in the tree and in the tray too is an item once, in the tree.
 */
export function surfaceTreeItems(root: OutlineNode, tray: readonly OutlineNode[] = []): SurfaceTreeItem[] {
  const items: SurfaceTreeItem[] = [];
  const inTree = new Set<string>();
  const collect = (node: OutlineNode) => {
    inTree.add(node.id);
    node.children.forEach(collect);
  };
  collect(root);
  tray = tray.filter((component) => !inTree.has(component.id));
  const visit = (node: OutlineNode, level: number, posInSet: number, setSize: number, parentId: string | null) => {
    const inherited = node.inheritance ? ", inherited" : "";
    items.push({ id: node.id, label: `${node.id}, ${shortTypeName(node.typeName)}${inherited}`, typeName: shortTypeName(node.typeName), level, posInSet, setSize, parentId });
    node.children.forEach((child, i) => visit(child, level + 1, i + 1, node.children.length, node.id));
  };
  const top = 1 + tray.length;
  visit(root, 1, 1, top, null);
  tray.forEach((component, i) => {
    const inherited = component.inheritance ? ", inherited" : "";
    items.push({ id: component.id, label: `${component.id}, ${shortTypeName(component.typeName)}, component tray${inherited}`, typeName: shortTypeName(component.typeName), level: 1, posInSet: i + 2, setSize: top, parentId: null });
  });
  return items;
}

/** The element id of a control's item (ids are component names, which are valid in an id after a prefix). */
export function surfaceItemId(id: string): string {
  return `surface-item-${id}`;
}

/** The control the surface points at: the primary selection, else the first selected, when the tree lists it. */
export function activeItem(ids: readonly string[], primaryId: string | null, listed: ReadonlySet<string>): string | null {
  const active = primaryId !== null && ids.includes(primaryId) ? primaryId : ids[0];
  return active !== undefined && listed.has(active) ? active : null;
}

/**
 * The hidden tree beside the overlay: <c>overlay</c> owns it (aria-owns) and points at the primary selection
 * (aria-activedescendant); the items are aria-selected with the selection.
 */
export class SurfaceTree {
  private items: SurfaceTreeItem[] = [];
  private selected: readonly string[] = [];
  private primaryId: string | null = null;

  constructor(
    private readonly overlay: HTMLElement,
    private readonly tree: HTMLElement,
  ) {
    tree.setAttribute("role", "tree");
    tree.setAttribute("aria-multiselectable", "true");
    overlay.setAttribute("aria-owns", tree.id);
  }

  /** The controls, after the outline changed. */
  setOutline(root: OutlineNode | null, tray: readonly OutlineNode[] = []): void {
    this.items = root ? surfaceTreeItems(root, tray) : [];
    const rows = this.items.map((item) => {
      const row = this.tree.ownerDocument.createElement("div");
      row.id = surfaceItemId(item.id);
      row.setAttribute("role", "treeitem");
      row.setAttribute("aria-label", item.label);
      row.setAttribute("aria-level", String(item.level));
      row.setAttribute("aria-posinset", String(item.posInSet));
      row.setAttribute("aria-setsize", String(item.setSize));
      row.dataset["id"] = item.id;
      return row;
    });
    this.tree.replaceChildren(...rows);
    this.tree.dataset["items"] = String(rows.length);
    this.select(this.selected);
  }

  /** A control's short type name, when the tree lists it. */
  typeOf(id: string): string | undefined {
    return this.items.find((item) => item.id === id)?.typeName;
  }

  /** The selection: the primary one (else the first) is the active descendant. */
  select(ids: readonly string[], primaryId: string | null = this.primaryId): void {
    this.selected = ids;
    this.primaryId = primaryId;
    const chosen = new Set(ids);
    for (const row of Array.from(this.tree.children) as HTMLElement[]) {
      row.setAttribute("aria-selected", chosen.has(row.dataset["id"] ?? "") ? "true" : "false");
    }

    const active = activeItem(ids, primaryId, new Set(this.items.map((i) => i.id)));
    const primary = active !== null ? surfaceItemId(active) : null;
    if (primary) {
      this.overlay.setAttribute("aria-activedescendant", primary);
    } else {
      this.overlay.removeAttribute("aria-activedescendant");
    }
  }
}
