// The smart-tag panel (Phase 6.2): a component's action lists as the server describes them (action/list), shown with
// plain controls; every change is one action/invoke, a transaction on the server. No designer code runs here.

import type { ActionItem } from "../../protocol-ts/src/protocol.generated";
import type { RpcClient } from "./rpc";
import type { Box } from "./glyphs";
import type { EditorPopup } from "./propertyeditor";
import { t, valueLabel } from "./i18n";

export class SmartTagPanel {
  private component: string | null = null;

  /** What the server answered when the last item failed (a value it cannot read, an editor it refuses); shown in the panel. */
  private error: string | null = null;

  constructor(
    private readonly element: HTMLElement,
    private readonly client: RpcClient,
    private readonly documentId: number,
    private readonly editors: EditorPopup | null = null,
  ) {
    if (editors) {
      editors.onClosed = () => void this.refresh();
    }
  }

  /** Counts the openings and the closings: an opening that waited for its items shows them only if it is still the last. */
  private opens = 0;

  get isOpen(): boolean {
    return !this.element.hidden;
  }

  private locked = false;

  /** The host holds the document read-only (readonly.ts): the panel closes and does not open (every item of it edits). */
  set readOnly(value: boolean) {
    this.locked = value;
    if (value && this.isOpen) {
      this.close();
    }
  }

  /** Opens the panel of <c>componentId</c> beside its smart-tag glyph (CSS pixels on the surface). */
  async open(componentId: string, at: Box): Promise<void> {
    if (this.locked) {
      return;
    }

    const opening = ++this.opens;
    this.component = componentId;
    this.error = null;
    this.element.style.left = `${at.x + at.width + 4}px`;
    this.element.style.top = `${at.y}px`;
    this.element.dataset["component"] = componentId;
    await this.refresh();
    // Closed, or opened for another component, while the items were on their way: this opening is over; read-only since
    // the items were asked for: it stays closed.
    if (opening === this.opens) {
      this.element.hidden = this.locked;
      this.keepInside(at);
    }
  }

  /**
   * Keeps the open panel inside its surface: when it would pass the right edge it opens to the left of the
   * glyph, and when it would pass the bottom it moves up; never past the top-left corner.
   */
  private keepInside(at: Box): void {
    const area = this.element.offsetParent as HTMLElement | null;
    if (this.element.hidden || !area) {
      return;
    }

    const width = this.element.offsetWidth;
    const height = this.element.offsetHeight;
    const right = area.scrollLeft + area.clientWidth;
    const bottom = area.scrollTop + area.clientHeight;
    let left = at.x + at.width + 4;
    if (left + width > right) {
      left = Math.max(area.scrollLeft, Math.min(at.x - width - 4, right - width));
    }

    const top = Math.max(area.scrollTop, Math.min(at.y, bottom - height));
    this.element.style.left = `${left}px`;
    this.element.style.top = `${top}px`;
  }

  close(): void {
    this.opens++;
    void this.editors?.cancel();
    this.element.hidden = true;
    this.component = null;
  }

  /** The component the panel is open (or opening) for, or null. */
  get componentId(): string | null {
    return this.component;
  }

  private async refresh(): Promise<void> {
    const componentId = this.component;
    if (componentId === null) {
      return;
    }

    const { items, title } = await this.client.request("action/list", { documentId: this.documentId, componentId });
    const rows = items.map((item) => this.render(componentId, item));
    if (title) {
      // The panel's title, as Visual Studio's ("Button Tasks").
      const heading = document.createElement("div");
      heading.className = "smart-title";
      heading.textContent = t("{0} Tasks", title.replace(/ Tasks$/, ""));
      rows.unshift(heading);
    }

    this.element.replaceChildren(...rows);
    if (this.error !== null) {
      const row = document.createElement("div");
      row.className = "smart-error";
      row.setAttribute("role", "alert");
      row.textContent = this.error;
      this.element.append(row);
    }
  }

  /** A request of the panel, with its failure shown in the panel (no unhandled rejection); the items are read again. */
  private run(request: Promise<unknown>): void {
    void request
      .then(
        () => {
          this.error = null;
        },
        (e: unknown) => {
          this.error = e instanceof Error ? e.message : String(e);
        },
      )
      .then(() => this.refresh())
      .catch(() => undefined);
  }

  private render(componentId: string, item: ActionItem): HTMLElement {
    const row = document.createElement("div");
    row.className = `smart-${item.kind}`;
    row.dataset["id"] = item.id;
    if (item.description) {
      row.title = item.description;
    }

    const invoke = (value?: unknown) =>
      this.run(
        this.client.request(
          "action/invoke",
          value === undefined ? { documentId: this.documentId, componentId, actionId: item.id } : { documentId: this.documentId, componentId, actionId: item.id, value },
        ),
      );

    switch (item.kind) {
      case "header":
      case "text":
        row.textContent = item.displayName;
        break;
      case "method": {
        const link = document.createElement("button");
        link.type = "button";
        link.textContent = item.displayName;
        link.addEventListener("click", () => invoke());
        row.append(link);
        break;
      }
      case "property": {
        const property = item.property!;
        // The name in the panel's first column and the field (with its "…") in the second, so the fields line up as in
        // Visual Studio's panel; a check box keeps its name beside it, across both columns.
        const label = document.createElement("label");
        const name = document.createElement("span");
        name.className = "smart-name";
        name.textContent = item.displayName;
        const field = document.createElement("span");
        field.className = "smart-value";
        if (typeof property.value === "boolean") {
          label.className = "smart-check";
          const box = document.createElement("input");
          box.type = "checkbox";
          box.checked = property.value;
          box.disabled = property.isReadOnly;
          box.addEventListener("change", () => invoke(box.checked));
          label.append(box, name);
        } else if (property.standardValues) {
          const select = document.createElement("select");
          select.disabled = property.isReadOnly;
          for (const value of property.standardValues) {
            select.append(new Option(value, value, false, value === property.valueText));
          }

          select.addEventListener("change", () => invoke(select.value));
          field.append(select);
        } else {
          const input = document.createElement("input");
          // A read-only value (a collection's "(3 Items)") is shown translated; an editable one as it is written.
          input.value = property.isReadOnly ? valueLabel(property.valueText) : property.valueText;
          input.readOnly = property.isReadOnly;
          input.addEventListener("keydown", (e) => {
            if (e.key === "Enter") {
              invoke(input.value);
            }

            e.stopPropagation();
          });
          field.append(input);
        }

        if (!label.className) {
          label.append(name, field);
        }

        // A vendor's editor for the property (a streamed surface in a popup, property/openEditor). A read-only item keeps
        // it, as in the grid: a collection the property cannot replace (Edit Items, Edit Columns) is changed in place.
        // Its kind goes with it, as from the grid: a tool window shows a dialog in the designer's page.
        if (property.editor !== "none" && this.editors) {
          const editors = this.editors;
          const more = document.createElement("button");
          more.type = "button";
          more.className = "smart-editor";
          more.textContent = "…";
          more.dataset["kind"] = property.editor;
          more.title = `Edit ${item.displayName}`;
          more.addEventListener("click", () => {
            const button = more.getBoundingClientRect();
            this.run(editors.open(componentId, property.name, { x: button.left, y: button.bottom + 2 }, property.editor));
          });
          (label.className ? label : field).append(more);
        }

        row.append(label);
        break;
      }
    }

    return row;
  }
}
