// The selection in VS Code's status bar: what the active designer's page said of
// its primary selection (the bridge's selectionBounds), as one text. The text and which designer's is shown are
// decided here, apart from VS Code (provider.ts owns the StatusBarItem): this module must not import "vscode".

/** The bridge's selectionBounds, as this host reads it. */
export interface SelectionBounds {
  name: string | null;
  x: number;
  y: number;
  width: number;
  height: number;
}

/**
 * The status bar's text for a selection: "okButton  164, 108  75 × 26" (the name, the Location in its parent, the
 * Size). A component without bounds (one of the tray: the bridge gives it no width and no height) is its name alone;
 * null when nothing is selected.
 */
export function selectionText(selection: SelectionBounds): string | null {
  if (selection.name === null) {
    return null;
  }

  return selection.width === 0 && selection.height === 0
    ? selection.name
    : `${selection.name}  ${selection.x}, ${selection.y}  ${selection.width} × ${selection.height}`;
}

/**
 * Each open designer's selection text and which designer is the active editor: <c>text</c> is what the status bar
 * shows, null when it shows nothing (no designer is active, or the active one has nothing selected or no page).
 * <c>K</c> is the designer's key.
 */
export class SelectionStatus<K> {
  private readonly texts = new Map<K, string>();
  private current: K | null = null;

  /** <c>changed</c> runs after each call that changed the text to show. */
  constructor(private readonly changed: (text: string | null) => void = () => undefined) {}

  /** What the status bar shows now. */
  get text(): string | null {
    return this.current === null ? null : (this.texts.get(this.current) ?? null);
  }

  /** A designer's page told its selection (null: none, or the page is gone). */
  set(designer: K, text: string | null): void {
    this.update(() => {
      if (text === null) {
        this.texts.delete(designer);
      } else {
        this.texts.set(designer, text);
      }
    });
  }

  /** A designer became the active editor, or stopped being it (another editor, or none, is active). */
  activate(designer: K, active: boolean): void {
    this.update(() => {
      if (active) {
        this.current = designer;
      } else if (this.current === designer) {
        this.current = null;
      }
    });
  }

  /** A designer was closed. */
  delete(designer: K): void {
    this.update(() => {
      this.texts.delete(designer);
      if (this.current === designer) {
        this.current = null;
      }
    });
  }

  private update(change: () => void): void {
    const before = this.text;
    change();
    if (this.text !== before) {
      this.changed(this.text);
    }
  }
}
