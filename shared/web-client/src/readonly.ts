// A document its host holds read-only (document/setReadOnly, protocol 19): a debug session runs, or the IDE may not
// edit the file. The server refuses every edit with the reason and sends the glyphs without handles and smart tags;
// the page shows the reason in a banner and turns off what would edit (the grid's editors, the smart-tag panel, the
// toolbox). An attached view (a tool window) learns the state when it attaches, then from the same notification.

import { RpcErrorCodes } from "../../protocol-ts/src/protocol.generated";
import { RpcRequestError, type RpcClient } from "./rpc";
import { t } from "./i18n";

/**
 * For the catch of a request that edits: a document held read-only refuses it (documentReadOnly) and the banner
 * says why, so that is no error of the page; any other failure is thrown on.
 */
export function ignoreReadOnly(error: unknown): void {
  if (!(error instanceof RpcRequestError && error.code === RpcErrorCodes.documentReadOnly)) {
    throw error;
  }
}

/** Whether a document is read-only, and why (no DOM here: mountReadOnlyBanner shows it). */
export class ReadOnlyState {
  private current: string | null = null;
  private readonly listeners: ((reason: string | null) => void)[] = [];

  /** `reason` is what the document's attach answered (document/attach), for a view; a page that opened it starts editable. */
  constructor(client: RpcClient, documentId: number, reason: string | null = null) {
    this.current = reason;
    client.on("document/readOnlyChanged", (p) => {
      if (p.documentId === documentId) {
        this.set(p.readOnly ? (p.reason ?? t("The document is read-only.")) : null);
      }
    });
  }

  /** Why the document cannot be edited now, or null when it can. */
  get reason(): string | null {
    return this.current;
  }

  get isReadOnly(): boolean {
    return this.current !== null;
  }

  /** Calls `listener` with the state as it is now, and again each time it changes (the reason alone too). */
  onChange(listener: (reason: string | null) => void): void {
    this.listeners.push(listener);
    listener(this.current);
  }

  private set(reason: string | null): void {
    if (reason === this.current) {
      return;
    }

    this.current = reason;
    for (const listener of this.listeners) {
      listener(reason);
    }
  }
}

/**
 * Shows the state: a banner with the reason across the top of the page (the first child of `page`), and
 * `data-read-only` on `page` while the document is read-only (the styles dim what cannot be used).
 */
export function mountReadOnlyBanner(state: ReadOnlyState, page: HTMLElement = document.body): HTMLElement {
  const banner = document.createElement("div");
  banner.id = "readonly-banner";
  banner.setAttribute("role", "status");
  banner.hidden = true;
  const label = document.createElement("strong");
  label.textContent = t("Read-only");
  const text = document.createElement("span");
  text.className = "readonly-reason";
  banner.append(label, text);
  page.prepend(banner);
  state.onChange((reason) => {
    banner.hidden = reason === null;
    text.textContent = reason ?? "";
    // The whole reason, when the banner is too narrow for it.
    text.title = reason ?? "";
    if (reason === null) {
      delete page.dataset["readOnly"];
    } else {
      page.dataset["readOnly"] = "";
    }
  });
  return banner;
}
