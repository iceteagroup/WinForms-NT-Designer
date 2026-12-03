// The language a Localizable form is shown in (document/languageChanged, protocol 19): a culture name, or none for
// the default language. It is chosen in the property grid (the root's Language row) or in the toolbar's chip, which
// opens the same list; the server loads the form in it and tells the page. While a language is shown, localizable values go to that language's resource file and the
// form's structure cannot change: the toolbar says which language it is, and the toolbox is disabled with the reason
// (the server disables the structural commands). An attached view learns the language when it attaches.

import type { PropertyItem } from "../../protocol-ts/src/protocol.generated";
import type { RpcClient } from "./rpc";
import { currentLanguage, t } from "./i18n";
import { openSelectList } from "./selectpopup";

/** What the Language row calls the default language (the server's text, the same in every language of the page). */
export const defaultLanguage = "(Default)";

/**
 * A culture's name as people read it, in the page's language ("Italian (Italy)" for it-IT), as the usual Language
 * drop-down lists cultures by their display names. The culture's own name comes back when the browser has no name
 * for it; "(Default)" stays as it is. Only what is shown: the value written is the culture's name, unchanged.
 */
export function languageName(culture: string, locale: string = currentLanguage()): string {
  if (culture === defaultLanguage || culture === "") {
    return culture;
  }

  try {
    const name = new Intl.DisplayNames([locale], { type: "language", languageDisplay: "standard", fallback: "none" }).of(culture);
    return name && name !== culture ? name : culture;
  } catch {
    // Not a tag the browser takes (a name only the form's file has).
    return culture;
  }
}

/** Whether a row of the property grid is the root's Language row: its values are culture names. */
export function isLanguageRow(item: Pick<PropertyItem, "name" | "category">): boolean {
  return item.name === "Language" && item.category === "Design";
}

/** The language of a document, and the cultures it has a resource file for (no DOM here: mountLanguageChip shows it). */
export class LanguageState {
  private current: string | null;
  private files: readonly string[] = [];
  private readonly listeners: ((language: string | null) => void)[] = [];

  /** `language` is what document/open or document/attach answered: absent for the default language. */
  constructor(client: RpcClient, documentId: number, language: string | null = null) {
    this.current = language || null;
    client.on("document/languageChanged", (p) => {
      if (p.documentId === documentId) {
        this.files = p.languages;
        this.set(p.language || null);
      }
    });
  }

  /** The culture the document is shown in, or null for the default language. */
  get language(): string | null {
    return this.current;
  }

  /** Whether the default language is shown: the only one the form's structure is edited in. */
  get isDefault(): boolean {
    return this.current === null;
  }

  /** The cultures the form has a resource file for, as the server last said. */
  get languages(): readonly string[] {
    return this.files;
  }

  /** Calls `listener` with the language as it is now, and again each time it changes. */
  onChange(listener: (language: string | null) => void): void {
    this.listeners.push(listener);
    listener(this.current);
  }

  private set(language: string | null): void {
    if (language === this.current) {
      return;
    }

    this.current = language;
    for (const listener of this.listeners) {
      listener(language);
    }
  }
}

/** What the toolbar's chip shows for a language: nothing for the default one. */
export function languageChip(language: string | null): { hidden: boolean; text: string; title: string } {
  return language === null
    ? { hidden: true, text: "", title: "" }
    : {
        hidden: false,
        text: t("Language: {0}", languageName(language)),
        title:
          t("The form is shown in {0}: localizable values go to this language's resource file. Switch Language to (Default) to add, delete, rename or re-parent components.", language) +
          " " +
          t("Click to choose another language."),
      };
}

/**
 * The list the chip opens: the values of the root's Language row as the server lists them now ("(Default)", the
 * cultures that have a file, then the others), each with the name it is shown by. Empty when the root has no such
 * row (the form is not Localizable any more).
 */
export async function languageChoices(client: RpcClient, documentId: number, rootId: string): Promise<{ value: string; label: string }[]> {
  const listed = await client.request("property/list", { documentId, componentIds: [rootId] });
  const row = listed.properties.find(isLanguageRow);
  return (row?.standardValues ?? []).map((value) => ({ value, label: languageName(value) }));
}

/**
 * Opens the Language row's list under the chip (the page's own list, with its filter box); the language chosen is
 * set as the grid sets it (property/set of the root's Language), and the server tells every view.
 * `failed` hears why the server refused.
 */
export async function chooseLanguage(client: RpcClient, documentId: number, rootId: string, chip: HTMLElement, current: string | null, failed: (message: string) => void = () => {}): Promise<void> {
  let choices: { value: string; label: string }[];
  try {
    choices = await languageChoices(client, documentId, rootId);
  } catch (error) {
    failed(error instanceof Error ? error.message : String(error));
    return;
  }

  if (choices.length === 0) {
    return;
  }

  // The list's model: a select that is not in the page (selectpopup.ts draws the list, at the chip).
  const select = document.createElement("select");
  select.setAttribute("aria-label", "Language");
  const shown = current ?? defaultLanguage;
  for (const choice of choices) {
    select.append(new Option(choice.label, choice.value, false, choice.value.toLowerCase() === shown.toLowerCase()));
  }

  select.addEventListener("change", () => {
    client.request("property/set", { documentId, componentIds: [rootId], name: "Language", value: select.value }).catch((error: unknown) => failed(error instanceof Error ? error.message : String(error)));
  });
  openSelectList(select, { searchable: true, anchor: chip });
}

/** Why the toolbox is disabled while a language is shown, or null in the default language. */
export function toolboxReason(language: string | null): string | null {
  return language === null ? null : t("Switch Language to (Default) to add components.");
}

/**
 * Shows the state in `chip` (a button of the toolbar): hidden in the default language, else the language with the
 * reason as its tooltip, and `data-language` on `page`. `changed` runs after each change (the toolbar is fitted again).
 * A click on the chip, or Enter, Space, F4 or Alt+Down on it, runs `choose` (the list of languages, chooseLanguage).
 */
export function mountLanguageChip(state: LanguageState, chip: HTMLElement, page: HTMLElement = document.body, changed: (() => void) | null = null, choose: ((current: string | null) => void) | null = null): void {
  if (choose) {
    chip.setAttribute("aria-haspopup", "listbox");
    chip.addEventListener("click", () => choose(state.language));
    chip.addEventListener("keydown", (event) => {
      if (event.key === "F4" || (event.altKey && event.key === "ArrowDown")) {
        event.preventDefault();
        choose(state.language);
      }
    });
  }

  state.onChange((language) => {
    const shown = languageChip(language);
    chip.hidden = shown.hidden;
    chip.textContent = shown.text;
    chip.title = shown.title;
    if (language === null) {
      delete chip.dataset["language"];
      delete page.dataset["language"];
    } else {
      chip.dataset["language"] = language;
      page.dataset["language"] = language;
    }

    changed?.();
  });
}
