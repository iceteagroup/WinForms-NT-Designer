// What the editors' dialogs in a modal editor (editordialogs.ts) need to know of VS Code. This module must not import
// "vscode": the unit suite reads it on plain Node.

/** VS Code's first version with modal editors. */
const firstVersion: readonly [number, number] = [1, 110];

/** VS Code's caption above a modal editor's content, and the line around the editor, in CSS pixels. */
const caption = 33;
const border = 1;

/** The smallest modal editor VS Code shows. */
const smallest = { width: 400, height: 300 };

/** Whether this VS Code shows modal editors: its version has them, and its setting workbench.editor.useModal is not off. */
export function modalEditorsAvailable(version: string, useModal: unknown): boolean {
  const [major = 0, minor = 0] = version.split(".").map((part) => Number.parseInt(part, 10));
  return (major > firstVersion[0] || (major === firstVersion[0] && minor >= firstVersion[1])) && typeof useModal === "string" && useModal !== "off";
}

/**
 * The least room a dialog its user may resize gets: it fills it, and what it opens over itself (the colors of its
 * property grid, the Font dialog) mostly fits, as nothing can be drawn outside a modal editor.
 */
const roomy = { width: 600, height: 480 };

/** The size of the modal editor whose content is a dialog of this size. */
export function modalSize(dialog: { width: number; height: number; resizable: boolean }): { width: number; height: number } {
  const least = dialog.resizable ? roomy : { width: 0, height: 0 };
  return {
    width: Math.max(smallest.width, Math.max(least.width, dialog.width) + 2 * border),
    height: Math.max(smallest.height, Math.max(least.height, dialog.height) + caption + 2 * border),
  };
}
