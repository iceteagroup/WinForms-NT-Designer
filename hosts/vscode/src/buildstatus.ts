// The server's build in VS Code's status bar: the designer's page has no status line, and says where a build
// of the project is through the bridge's buildProgress ("Building the project… 12 s", and whether the page can
// cancel it). Every designer of a project hears the same build, so one line is shown: a designer's that can be
// cancelled first, else the one told last. No vscode here: the tests read it.

/**
 * A text for a status bar item: "$(name)" would be drawn as an icon there, so the "$(" of a text that is not the
 * extension's own is broken (a zero-width space), and it is one line.
 */
export function plainStatus(text: string): string {
  return text.replace(/[\r\n]+/g, " ").replace(/\$\(/g, "$\u200b(");
}

/**
 * A text for a notification: VS Code makes "[text](target)" a link there, and a target may be a command. A text
 * that is not the extension's own keeps its words and loses the link: the "](" is broken (a zero-width space).
 */
export function plainMessage(text: string): string {
  return text.replace(/\]\(/g, "]\u200b(");
}

/** A designer's progress line. */
export interface BuildLine {
  text: string;
  cancellable: boolean;
}

/**
 * Each open designer's progress line and the one the status bar shows. <c>K</c> is the designer's key;
 * <c>changed</c> runs after each call that changed what is shown (null: no build runs).
 */
export class BuildStatus<K> {
  /** In the order told: a Map keeps a key's first place, so a line told again is taken out first. */
  private readonly lines = new Map<K, BuildLine>();

  constructor(private readonly changed: (line: BuildLine | null) => void = () => undefined) {}

  /** What the status bar shows now. */
  get line(): BuildLine | null {
    let shown: BuildLine | null = null;
    for (const line of this.lines.values()) {
      if (shown === null || line.cancellable || !shown.cancellable) {
        shown = line;
      }
    }

    return shown;
  }

  /** The designers whose page can cancel its build: the ones Cancel is sent to. */
  get cancellable(): K[] {
    return [...this.lines].filter(([, line]) => line.cancellable).map(([designer]) => designer);
  }

  /** A designer's page told its line (a null text: no build runs, or the page is gone). */
  set(designer: K, text: string | null, cancellable: boolean): void {
    const before = this.line;
    this.lines.delete(designer);
    if (text !== null) {
      this.lines.set(designer, { text, cancellable });
    }

    const after = this.line;
    if (before?.text !== after?.text || before?.cancellable !== after?.cancellable) {
      this.changed(after);
    }
  }
}
