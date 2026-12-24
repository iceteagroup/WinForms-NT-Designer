// What the designer does when VS Code does not take one of its changes. The
// server has already changed its model when the extension is asked to apply document/sourceChanged: when VS Code
// refuses the edit, or it does not apply, the file's text as VS Code has it goes back as a reload, which rolls the
// designer back to it, and the log, a warning and (for a read-only file) the page's banner say so. The decision is
// here, apart from VS Code (bridge.ts asks it): this module must not import "vscode".
import { basename } from "node:path";
import { fromHost } from "./messages";
import { fileKey } from "./paths";

/** What became of a designer change in VS Code. */
export type ApplyResult =
  /** The document has the change. */
  | { readonly applied: true }
  /**
   * It does not: VS Code refused the edit (text: the document's text now), or the file could not be opened (text:
   * null, with the error). <c>readOnly</c>: the file is known to be read-only. <c>superseded</c>: the change was not
   * tried, because a change before it in the queue was not applied (its offsets are in a text that never was).
   */
  | {
      readonly applied: false;
      readonly text: string | null;
      readonly error?: string;
      readonly readOnly?: boolean;
      readonly superseded?: boolean;
      /**
       * Not tried: the file is another file of the form's class (not one of the form's three) and VS Code's
       * document has text the designer did not know of, so the change's offsets are another text's (PartSync).
       */
      readonly unknownText?: boolean;
    };

/**
 * The files a designer changes that are not the form's own three (the other files of the form's class): the
 * extension follows no such document, so the server does not hear what is typed in it. For each, the text the
 * designer and VS Code last agreed on: the document's text after a designer change was applied to it, or the text a
 * reload gave the designer. A designer change is taken only for that text; for a file never seen, only while its
 * document has no unsaved change (the server read the file). Keys are paths as VS Code compares them (lower case).
 */
export class PartSync {
  private readonly synced = new Map<string, string>();

  private static key(path: string): string {
    return fileKey(path);
  }

  /** Whether a designer change may be applied to the document of <c>path</c>, whose text and dirty state are given. */
  accepts(path: string, text: string, dirty: boolean): boolean {
    const known = this.synced.get(PartSync.key(path));
    return known === undefined ? !dirty : known === text;
  }

  /** The designer and the document have this text: a change was applied, or the designer was sent it. */
  agree(path: string, text: string): void {
    this.synced.set(PartSync.key(path), text);
  }

  /** Whether the designer changed, or was sent, this file before. */
  knows(path: string): boolean {
    return this.synced.has(PartSync.key(path));
  }
}

/**
 * What a designer change does to a file of the form that the designer itself creates and removes (the form's .resx,
 * a culture's file: D-050; the .Designer.xaml of a form converted to XAML or back), beyond editing its text. The server says "the file is new" as one
 * insertion into an empty text, and "the file is gone" (the undo of the change that created it) as an edit that
 * leaves no text: neither file is ever empty otherwise, and an empty one on disk would break the build.
 * "create": the file does not exist and the change gives it its whole text. "remove": the change leaves it empty.
 */
export function fileStep(path: string, exists: boolean, edits: readonly { start: number; end: number; newText: string }[], text: string | null): "create" | "remove" | "edit" {
  if (!/(\.resx|\.designer\.xaml)$/i.test(path)) {
    return "edit";
  }

  if (!exists) {
    return edits.length === 1 && edits[0]!.start === 0 && edits[0]!.end === 0 && edits[0]!.newText.length > 0 ? "create" : "edit";
  }

  if (text === null) {
    return "edit";
  }

  let after = text;
  for (const e of edits) {
    if (e.start < 0 || e.end < e.start || e.end > after.length) {
      return "edit";
    }

    after = after.slice(0, e.start) + e.newText + after.slice(e.end);
  }

  return after.length === 0 && text.length > 0 ? "remove" : "edit";
}

/** What follows from a change's result. */
export interface EditOutcome {
  /** A line for the log, or null. */
  readonly log: string | null;
  /** The messages for the designer's page: the reload that rolls it back. */
  readonly post: readonly unknown[];
  /** What the user is told in a warning (once for changes refused in a row, not per change); null: nothing. */
  readonly warn: string | null;
  /**
   * Why the designer is read-only from now on (the banner's text), until the user comes back to it; null: it stays
   * editable. Only for a file that is known to be read-only: another refusal (a change of the document at the same
   * moment) may not repeat, and must not lock the designer.
   */
  readonly refused: string | null;
}

const taken: EditOutcome = { log: null, post: [], warn: null, refused: null };

/** Whether a file's mode (stat) lets nobody write it: the read-only attribute on Windows, no write bit elsewhere. */
export function isReadOnlyMode(mode: number): boolean {
  return (mode & 0o222) === 0;
}

/**
 * The outcome of a designer change to <c>path</c>. Applied: nothing more. Not applied: the file's text goes back to
 * the page (when VS Code has it) and the log names the file, never its text. The user is told in a warning, unless
 * the change was only dropped behind a refused one (that one told). A file that is read-only makes the designer
 * read-only with the reason; coming back to the designer makes it editable, so the next change tries again.
 */
export function editOutcome(path: string, result: ApplyResult): EditOutcome {
  if (result.applied) {
    return taken;
  }

  // A Windows path's name also where the extension runs elsewhere (the tests use Windows paths everywhere).
  const name = basename(path.replace(/\\/g, "/"));
  const back = result.text !== null ? "The designer was set back to the file's text." : "The designer may differ from the file until it is opened again.";
  const post = result.text !== null ? [fromHost.reload(path, result.text)] : [];
  if (result.unknownText) {
    // Another file of the class with text the designer did not know of (typed and not saved, or undone): the
    // designer is sent the text, and the same change made again is computed from it.
    return {
      log: `The designer's change to ${name} was not applied: the file has changes the designer did not know of. ${back}`,
      post,
      warn: `${name} has unsaved changes the designer did not know of; the rename was undone. Rename again.`,
      refused: null,
    };
  }

  if (result.superseded) {
    return { log: `The designer's change to ${name} was not applied: a change before it was not. ${back}`, post, warn: null, refused: null };
  }

  const why = result.error !== undefined ? `: ${result.error}` : result.readOnly ? " (the file is read-only)" : "";
  return {
    log: `VS Code did not apply the designer's change to ${name}${why}. ${back}`,
    post,
    warn: `${name} could not be changed in VS Code: it is read-only, or it changed at the same moment. The designer's last change was undone.`,
    refused: result.readOnly ? `${name} is read-only in VS Code: the designer's last change was undone. Switch to this designer again to edit.` : null,
  };
}

/**
 * The designer's changes, applied one after another, in the order they arrive (all views: two may change the same
 * files): each one's offsets are in the text the previous one left (MCP tools send them in bursts). When one
 * is not applied, the ones already waiting behind it were computed for a text that never was: they are not tried, and
 * each answers with its file's text as it is, so every designer goes back to what VS Code has.
 */
export class ChangeQueue {
  private tail: Promise<void> = Promise.resolve();
  /** Counts the changes that were not applied: a waiting change that sees another number than at its arrival is dropped. */
  private generation = 0;

  /**
   * Queues a change: <c>apply</c> applies it, <c>current</c> gives its file's text now (null: it cannot be read) for a
   * change that is dropped.
   */
  enqueue(apply: () => Promise<ApplyResult>, current: () => Promise<string | null>): Promise<ApplyResult> {
    const arrived = this.generation;
    const result = this.tail.then(async (): Promise<ApplyResult> => {
      if (arrived !== this.generation) {
        return { applied: false, text: await current().catch(() => null), superseded: true };
      }

      let applied: ApplyResult;
      try {
        applied = await apply();
      } catch (error) {
        applied = { applied: false, text: await current().catch(() => null), error: error instanceof Error ? error.message : String(error) };
      }

      if (!applied.applied) {
        this.generation++;
      }

      return applied;
    });
    this.tail = result.then(
      () => undefined,
      () => undefined,
    );
    return result;
  }
}
