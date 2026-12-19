import { afterEach, describe, expect, it } from "vitest";
import { languageOf, setLanguage, t, keyLabel, valueLabel } from "../src/i18n";

describe("i18n", () => {
  afterEach(() => setLanguage("en"));

  it("takes the language of a tag, English for the others", () => {
    expect(languageOf("it-IT")).toBe("it");
    expect(languageOf("de")).toBe("de");
    expect(languageOf("fr_CA")).toBe("fr");
    expect(languageOf("ja-JP")).toBe("en");
    expect(languageOf(null)).toBe("en");
  });

  it("translates by the English text, with arguments", () => {
    setLanguage("it");
    expect(t("Bring to Front")).toBe("Porta in primo piano");
    expect(t("Select '{0}'", "panel1")).toBe("Seleziona 'panel1'");
    setLanguage("de");
    expect(t("Properties")).toBe("Eigenschaften");
  });

  it("translates a collection's number of items, and leaves other values", () => {
    expect(valueLabel("(3 Items)")).toBe("(3 Items)");
    setLanguage("it");
    expect(valueLabel("(0 Items)")).toBe("(0 elementi)");
    expect(valueLabel("(1 Item)")).toBe("(1 elemento)");
    setLanguage("de");
    expect(valueLabel("(12 Items)")).toBe("(12 Elemente)");
    expect(valueLabel("(Collection)")).toBe("(Collection)");
    expect(valueLabel("Items")).toBe("Items");
  });

  it("keeps a text it has no translation for", () => {
    setLanguage("es");
    expect(t("Something new")).toBe("Something new");
  });
});

describe("keyLabel", () => {
  it("writes shortcuts with the Mac's key symbols on macOS, and leaves them elsewhere", () => {
    expect(keyLabel("Undo (Ctrl+Z)", true)).toBe("Undo (\u2318Z)");
    expect(keyLabel("Ctrl+Shift+Z", true)).toBe("\u2318\u21e7Z");
    expect(keyLabel("Rückgängig (STRG+Z)", true)).toBe("Rückgängig (\u2318Z)");
    expect(keyLabel("Alt+F4", true)).toBe("\u2325F4");
    expect(keyLabel("Delete", true)).toBe("Delete");
    expect(keyLabel("Undo (Ctrl+Z)", false)).toBe("Undo (Ctrl+Z)");
  });
});

describe("the error page in every language", () => {
  afterEach(() => setLanguage("en"));

  it("translates its safety text and its help", async () => {
    const { errorHelp } = await import("../src/problems");
    for (const language of ["it", "es", "fr", "de"] as const) {
      setLanguage(language);
      for (const code of ["CS1002", "WFD4004", "WFD4005", "WFD3001", "WFD3004", "", "WFD9999"]) {
        expect(errorHelp(code)).not.toBe((setLanguage("en"), errorHelp(code)));
        setLanguage(language);
      }

      expect(t("The designer opens the form as far as it can read it. Ignoring the errors may result in the loss of data: when the designer saves the form, the code it could not read can be rewritten or removed.")).not.toMatch(/^The designer/);
    }
  });
});
