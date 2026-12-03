import { afterEach, describe, expect, it } from "vitest";
import { setLanguage } from "../src/i18n";
import { isLanguageRow, languageChip, languageChoices, languageName, LanguageState, toolboxReason } from "../src/language";
import { RpcClient } from "../src/rpc";
import { FakeTransport } from "./fake-transport";

function setup(language: string | null = null) {
  const transport = new FakeTransport();
  const client = new RpcClient(transport);
  const state = new LanguageState(client, 7, language);
  const heard: (string | null)[] = [];
  state.onChange((l) => heard.push(l));
  const tell = (params: unknown) => transport.serverSends({ jsonrpc: "2.0", method: "document/languageChanged", params });
  return { state, heard, tell };
}

describe("LanguageState", () => {
  it("starts in the default language in the page that opened the document, and says so to a listener at once", () => {
    const { state, heard } = setup();
    expect(state.language).toBeNull();
    expect(state.isDefault).toBe(true);
    expect(state.languages).toEqual([]);
    expect(heard).toEqual([null]);
  });

  it("starts with the language document/attach answered, in a view", () => {
    const { state, heard } = setup("it");
    expect(state.language).toBe("it");
    expect(state.isDefault).toBe(false);
    expect(heard).toEqual(["it"]);
  });

  it("follows document/languageChanged of its document: a language, then none for the default one", () => {
    const { state, heard, tell } = setup();
    tell({ documentId: 7, language: "it", languages: ["it"] });
    expect(state.language).toBe("it");
    expect(state.languages).toEqual(["it"]);
    tell({ documentId: 7, language: "fr-CA", languages: ["fr", "it"] });
    tell({ documentId: 7, languages: ["fr", "it"] });
    expect(state.language).toBeNull();
    expect(state.languages).toEqual(["fr", "it"]);
    expect(heard).toEqual([null, "it", "fr-CA", null]);
  });

  it("does not tell its listeners what they know already, but keeps the files said", () => {
    const { state, heard, tell } = setup();
    tell({ documentId: 7, language: "it", languages: ["it"] });
    tell({ documentId: 7, language: "it", languages: ["fr", "it"] });
    expect(state.languages).toEqual(["fr", "it"]);
    expect(heard).toEqual([null, "it"]);
  });

  it("ignores another document's", () => {
    const { state, heard, tell } = setup();
    tell({ documentId: 8, language: "it", languages: ["it"] });
    expect(state.language).toBeNull();
    expect(heard).toEqual([null]);
  });
});

describe("the toolbar's language chip", () => {
  afterEach(() => setLanguage("en"));

  it("is hidden in the default language", () => {
    expect(languageChip(null)).toEqual({ hidden: true, text: "", title: "" });
    expect(toolboxReason(null)).toBeNull();
  });

  it("names the language and says why the structure cannot change", () => {
    const chip = languageChip("it-IT");
    expect(chip.hidden).toBe(false);
    // The display name, as the usual drop-down shows cultures; the reason names the culture as the files do.
    expect(chip.text).toBe("Language: Italian (Italy)");
    expect(chip.title).toContain("it-IT");
    expect(chip.title).toContain("Switch Language to (Default)");
    expect(chip.title).toContain("Click to choose another language.");
    expect(toolboxReason("it-IT")).toBe("Switch Language to (Default) to add components.");
  });

  it("is in the page's language", () => {
    setLanguage("it");
    expect(languageChip("fr").text).toBe("Lingua: francese");
    expect(languageChip("fr").title).toContain("Fare clic per scegliere un'altra lingua.");
    expect(toolboxReason("fr")).toBe("Passare a (Default) in Language per aggiungere componenti.");
  });
});

describe("the names languages are shown by", () => {
  afterEach(() => setLanguage("en"));

  it("are the cultures' display names in the page's language; the value stays the culture's name", () => {
    expect(languageName("it")).toBe("Italian");
    expect(languageName("it-IT")).toBe("Italian (Italy)");
    expect(languageName("en-US")).toBe("English (United States)");
    expect(languageName("zh-Hans")).toBe("Chinese (Simplified)");
    setLanguage("it");
    expect(languageName("fr-CA")).toBe("francese (Canada)");
    expect(languageName("it", "de")).toBe("Italienisch");
  });

  it("leave (Default), and a name the browser does not know, as they are", () => {
    expect(languageName("(Default)")).toBe("(Default)");
    expect(languageName("it-XX")).toBe("it-XX");
    expect(languageName("not a culture")).toBe("not a culture");
    expect(languageName("")).toBe("");
  });

  it("apply to the root's Language row only", () => {
    expect(isLanguageRow({ name: "Language", category: "Design" })).toBe(true);
    expect(isLanguageRow({ name: "Language", category: "Misc" })).toBe(false);
    expect(isLanguageRow({ name: "Localizable", category: "Design" })).toBe(false);
  });
});

describe("the chip's list", () => {
  it("is the Language row's, asked of the server when the chip is clicked: the values unchanged, each with its name", async () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    const asked = languageChoices(client, 7, "LocalizedForm");
    expect(transport.sent.at(-1)).toMatchObject({ method: "property/list", params: { documentId: 7, componentIds: ["LocalizedForm"] } });
    transport.respond({
      properties: [
        { name: "Text", category: "Appearance", standardValues: null },
        { name: "Language", category: "Design", standardValues: ["(Default)", "it", "de-AT", "it-XX"] },
      ],
    });
    expect(await asked).toEqual([
      { value: "(Default)", label: "(Default)" },
      { value: "it", label: "Italian" },
      { value: "de-AT", label: "German (Austria)" },
      { value: "it-XX", label: "it-XX" },
    ]);
  });

  it("is empty for a form that has no Language row", async () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    const asked = languageChoices(client, 7, "LoginForm");
    transport.respond({ properties: [{ name: "Text", category: "Appearance" }] });
    expect(await asked).toEqual([]);
  });
});
