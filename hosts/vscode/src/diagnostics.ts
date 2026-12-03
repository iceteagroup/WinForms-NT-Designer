// The designer's problems as VS Code's Problems view shows them. The page relays
// its document's whole list (the bridge's diagnostics message) after its load and on each change. Only the designer's
// own codes (WFD...) are shown: the compiler's are already in VS Code from its own build. What a list becomes, and
// which problems each file has while several designers are open, is here; provider.ts puts it into a
// DiagnosticCollection. This module must not import "vscode".
import type { HostDiagnostic } from "./messages";
import { fileKey, formFiles, projectFile } from "./paths";

/** A problem of a file, as the Problems view gets it. */
export interface Problem {
  /** The file it is shown on. */
  readonly file: string;
  readonly severity: "error" | "warning" | "info";
  readonly code: string;
  readonly message: string;
  /** 0-based, as VS Code's positions (the protocol's are 1-based). */
  readonly line: number;
  readonly column: number;
}

/** Shown as the problems' source. */
export const problemSource = "WinForms NT Designer";

/** Whether a diagnostic is the designer's own (WFD and digits). */
export function isDesignerCode(code: string): boolean {
  return /^WFD\d+$/.test(code);
}

/**
 * The problems a designer's list gives: the designer's own codes only, each on its file at its line and column. A
 * diagnostic without a file (the project was never built, a winforms-nt version other than the designer's) goes on
 * the form's .Designer.cs, at its start; so does one whose file is outside the project's folder (the only files the
 * page may name, as for openFile), and its message then says where it is ("(in <path>, line N)"). A column counts
 * only with its line. The order is the list's.
 */
export function problems(formFile: string, projectDirectory: string, diagnostics: readonly HostDiagnostic[]): Problem[] {
  const designerFile = formFiles(formFile)[1]!;
  return diagnostics
    .filter((d) => isDesignerCode(d.code))
    .map((d) => {
      const file = d.path !== undefined ? projectFile(projectDirectory, d.path) : null;
      // A line belongs to the file it was given for: on the default file the problem is at the start. A column
      // without a line is a place in no line.
      const line = file !== null && d.line !== undefined && d.line > 0 ? d.line - 1 : null;
      const column = line !== null && d.column !== undefined && d.column > 0 ? d.column - 1 : 0;
      // A file that is not shown: the message keeps where the problem is.
      const where = d.path !== undefined && file === null ? ` (in ${d.path}${d.line !== undefined && d.line > 0 ? `, line ${d.line}` : ""})` : "";
      return { file: file ?? designerFile, severity: d.severity, code: d.code, message: d.message + where, line: line ?? 0, column };
    });
}

export { fileKey } from "./paths";

/**
 * The problems of every open designer, by designer (<c>K</c>). A designer's list replaces its last one; a designer
 * that closes, or whose page is gone (its server exited, a restart), has none. A file's problems are those of all
 * designers that name it, each once (two designers of one form report the same ones).
 */
export class ProblemStore<K> {
  private readonly lists = new Map<K, readonly Problem[]>();

  /** <c>platform</c>: whose file names (with or without case); the tests give both kinds. */
  constructor(private readonly platform: NodeJS.Platform = process.platform) {}

  /** Replaces a designer's problems; returns the files whose problems may have changed (the old ones and the new). */
  set(key: K, list: readonly Problem[]): string[] {
    const before = this.lists.get(key) ?? [];
    if (list.length > 0) {
      this.lists.set(key, list);
    } else {
      this.lists.delete(key);
    }

    return files([...before, ...list], this.platform);
  }

  /** Removes a designer's problems; returns the files that had some. */
  delete(key: K): string[] {
    return this.set(key, []);
  }

  /** The problems of a file, of every designer, each once. */
  of(file: string): Problem[] {
    const key = fileKey(file, this.platform);
    const seen = new Set<string>();
    const result: Problem[] = [];
    for (const list of this.lists.values()) {
      for (const problem of list) {
        const id = JSON.stringify([problem.severity, problem.code, problem.message, problem.line, problem.column]);
        if (fileKey(problem.file, this.platform) === key && !seen.has(id)) {
          seen.add(id);
          result.push(problem);
        }
      }
    }

    return result;
  }

  /** Whether no designer has a problem. */
  get empty(): boolean {
    return this.lists.size === 0;
  }
}

/** The files of the problems, each once (compared by their keys), as first written. */
function files(list: readonly Problem[], platform: NodeJS.Platform): string[] {
  const byKey = new Map<string, string>();
  for (const problem of list) {
    if (!byKey.has(fileKey(problem.file, platform))) {
      byKey.set(fileKey(problem.file, platform), problem.file);
    }
  }

  return [...byKey.values()];
}
