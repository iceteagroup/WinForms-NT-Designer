// The component tray (Phase 8.2): the design's non-visual components (Timer, ToolTip, ImageList...) under the
// surface. A click selects one (Ctrl+click adds or removes it); the selection is the document's, so the property grid,
// Delete and the clipboard work on it as on controls. The list comes from outline/get and follows outline/changed.
import { readOutline } from "./outlineread";
import type { RpcClient } from "./rpc";
import { inheritedGlyphMarkup } from "./glyphs";
import { t } from "./i18n";
import { iconElement } from "./icons";
import type { OutlineNode } from "../../protocol-ts/src/protocol.generated";

/** The selection after a click on a tray item: the item alone, or (with Ctrl) the selection with the item toggled. */
export function trayClick(selection: readonly string[], id: string, additive: boolean): string[] {
  if (!additive) {
    return [id];
  }

  return selection.includes(id) ? selection.filter((s) => s !== id) : [...selection, id];
}

/** The short name of a component's type ("System.Windows.Forms.Timer" is "Timer"). */
export function shortTypeName(typeName: string): string {
  const name = typeName.split(/[.+]/).pop() ?? typeName;
  return name.split("`")[0] ?? name;
}

export class TrayPanel {
  private items: readonly OutlineNode[] = [];
  private selection: readonly string[] = [];

  constructor(
    private readonly element: HTMLElement,
    private readonly client: RpcClient,
    private readonly documentId: number,
    private readonly root: string,
  ) {
    element.setAttribute("role", "listbox");
    element.setAttribute("aria-multiselectable", "true");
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
  }

  async refresh(): Promise<void> {
    this.items = (await readOutline(this.client, this.documentId)).tray;
    this.render();
  }

  private render(): void {
    this.element.hidden = this.items.length === 0;
    this.element.dataset["items"] = this.items.map((i) => i.id).join(",");
    this.element.replaceChildren(
      ...this.items.map((item) => {
        const button = document.createElement("button");
        button.type = "button";
        button.className = "tray-item";
        button.setAttribute("role", "option");
        button.dataset["id"] = item.id;
        button.title = `${item.id} (${item.typeName})`;
        if (item.inheritance) {
          // Inherited from the base class: the badge, and its words in the tooltip.
          const text = item.inheritance === "inheritedReadOnly" ? t("Inherited control (Private)") : t("Inherited control");
          button.title += `\n${text}`;
          button.dataset["inheritance"] = item.inheritance;
        }

        const selected = this.selection.includes(item.id);
        button.setAttribute("aria-selected", String(selected));
        const name = document.createElement("span");
        name.append(iconElement(item.typeName, false), item.id);
        if (item.inheritance) {
          const mark = document.createElement("span");
          mark.className = "tray-inherited";
          mark.innerHTML = inheritedGlyphMarkup(item.inheritance === "inheritedReadOnly" ? t("Inherited control (Private)") : t("Inherited control"));
          name.prepend(mark);
        }

        const type = document.createElement("small");
        type.textContent = shortTypeName(item.typeName);
        button.append(name, type);
        button.addEventListener("click", (e) => {
          const ids = trayClick(this.selection.filter((s) => s !== this.root), item.id, e.ctrlKey || e.metaKey);
          void this.client.request("selection/set", { documentId: this.documentId, componentIds: ids.length > 0 ? ids : [this.root] });
        });
        return button;
      }),
    );
  }
}
