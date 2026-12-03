// What went wrong loading a form: the error page that replaces the designer when a form cannot be loaded, and
// the problems bar over the surface when it loads with problems (statements not applied, syntax errors, a failed
// build). Each problem names its file and line; a click opens the file there in the IDE.
import type { Diagnostic } from "../../protocol-ts/src/protocol.generated";
import { t } from "./i18n";

/** Opens a file at a line in the host (the IDE); null where there is none (a browser). */
export type OpenFile = ((path: string, line?: number, column?: number) => void) | null;

/** A source file shown in the page, with line numbers, the given line marked and scrolled into view. */
export function renderSource(pre: HTMLElement, text: string, line?: number): void {
  pre.replaceChildren();
  const lines = text.replace(/\r\n?/g, "\n").split("\n");
  const width = String(lines.length).length;
  let marked: HTMLElement | null = null;
  lines.forEach((content, i) => {
    const row = document.createElement("span");
    row.className = "line";
    row.dataset["line"] = String(i + 1);
    const number = document.createElement("span");
    number.className = "ln";
    number.textContent = String(i + 1).padStart(width, " ");
    row.append(number, document.createTextNode(`${content}\n`));
    if (i + 1 === line) {
      row.classList.add("here");
      marked = row;
    }

    pre.append(row);
  });
  (marked as HTMLElement | null)?.scrollIntoView({ block: "center" });
}

/** "2 errors, 1 warning": the counts of a list of problems, errors first; "" for none. */
export function problemsSummary(diagnostics: readonly Diagnostic[]): string {
  const unique = uniqueProblems(diagnostics);
  const count = (severity: Diagnostic["severity"]) => unique.filter((d) => d.severity === severity).length;
  const parts: string[] = [];
  for (const [severity, one, many] of [["error", "error", "errors"], ["warning", "warning", "warnings"], ["info", "message", "messages"]] as const) {
    const n = count(severity);
    if (n > 0) {
      parts.push(`${n} ${n === 1 ? one : many}`);
    }
  }

  return parts.join(", ");
}

/** "LoginForm.Designer.cs:42": a problem's place, the file's name only; "" when it has none. */
export function problemPlace(diagnostic: Diagnostic): string {
  if (!diagnostic.path) {
    return "";
  }

  const name = diagnostic.path.replace(/\\/g, "/").split("/").pop()!;
  return diagnostic.line ? `${name}:${diagnostic.line}` : name;
}

/** The problems once each (the same code, place and message reported twice is one problem). */
export function uniqueProblems(diagnostics: readonly Diagnostic[]): Diagnostic[] {
  const seen = new Set<string>();
  return diagnostics.filter((d) => {
    const key = `${d.severity}|${d.code}|${d.path ?? ""}|${d.line ?? ""}|${d.message}`;
    if (seen.has(key)) {
      return false;
    }

    seen.add(key);
    return true;
  });
}

/** The problems once each, errors first (then warnings, then messages), each group in its order. */
export function sortedProblems(diagnostics: readonly Diagnostic[]): Diagnostic[] {
  const rank = { error: 0, warning: 1, info: 2 } as const;
  return uniqueProblems(diagnostics).sort((a, b) => rank[a.severity] - rank[b.severity]);
}

/**
 * The errors in the form's own files (its .Designer.cs, .cs and .resx): the designer shows the error page for them,
 * in place of a form that may be shown wrong. Errors elsewhere (another file of a project that does not build) and
 * warnings stay in the problems bar.
 */
export function formErrors(diagnostics: readonly Diagnostic[], formPath: string): Diagnostic[] {
  const base = formPath.replace(/\\/g, "/").split("/").pop()!.replace(/(\.designer)?\.cs$/i, "").toLowerCase();
  const own = new Set([`${base}.designer.cs`, `${base}.cs`, `${base}.resx`]);
  return uniqueProblems(diagnostics).filter((d) => d.severity === "error" && d.path && own.has(d.path.replace(/\\/g, "/").split("/").pop()!.toLowerCase()));
}

/** The diagnostics an RPC error carries in its data (a form that could not be loaded), or []. */
export function errorDiagnostics(error: unknown): Diagnostic[] {
  const data = (error as { data?: unknown } | null)?.data as { diagnostics?: unknown } | undefined;
  return Array.isArray(data?.diagnostics) ? (data.diagnostics as Diagnostic[]) : [];
}

const severityIcon: Record<Diagnostic["severity"], string> = {
  error: '<svg viewBox="0 0 16 16" aria-hidden="true"><circle cx="8" cy="8" r="6.5" fill="none" stroke="currentColor" stroke-width="1.5"/><path d="M5.5 5.5l5 5m0-5l-5 5" stroke="currentColor" stroke-width="1.5"/></svg>',
  warning: '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M8 1.8L14.6 13.8H1.4z" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linejoin="round"/><path d="M8 6v3.6" stroke="currentColor" stroke-width="1.5"/><circle cx="8" cy="11.6" r=".9" fill="currentColor"/></svg>',
  info: '<svg viewBox="0 0 16 16" aria-hidden="true"><circle cx="8" cy="8" r="6.5" fill="none" stroke="currentColor" stroke-width="1.5"/><path d="M8 7v4.5" stroke="currentColor" stroke-width="1.5"/><circle cx="8" cy="4.8" r=".9" fill="currentColor"/></svg>',
};

/** A list of problems: severity, message and place (a button that opens the file at the line, in an IDE). */
export function problemList(diagnostics: readonly Diagnostic[], open: OpenFile): HTMLUListElement {
  const list = document.createElement("ul");
  list.className = "problem-list";
  for (const d of sortedProblems(diagnostics)) {
    const item = document.createElement("li");
    item.dataset["severity"] = d.severity;
    item.dataset["code"] = d.code;
    const icon = document.createElement("span");
    icon.className = "severity";
    icon.innerHTML = severityIcon[d.severity];
    icon.title = d.severity;
    const message = document.createElement("span");
    message.className = "message";
    message.textContent = d.message;
    item.append(icon, message);
    const place = problemPlace(d);
    if (place) {
      if (open && d.path) {
        const link = document.createElement("button");
        link.type = "button";
        link.className = "place";
        link.textContent = place;
        link.title = `Open ${d.path}${d.line ? ` at line ${d.line}` : ""}`;
        const path = d.path;
        const line = d.line ?? undefined;
        const column = d.column ?? undefined;
        link.addEventListener("click", () => open(path, line, column));
        item.append(link);
      } else {
        const text = document.createElement("span");
        text.className = "place";
        text.textContent = place;
        text.title = d.path ?? "";
        item.append(text);
      }
    }

    item.append(Object.assign(document.createElement("span"), { className: "code", textContent: d.code }));
    list.append(item);
  }

  return list;
}

export interface LoadErrorPage {
  /** The document that could not be opened ("LoginForm.cs"). */
  path: string;
  message: string;
  diagnostics: readonly Diagnostic[];
  open: OpenFile;
  /** Tries again (the page is opened again). */
  onRetry: () => void;
  /** Rebuilds the project, then tries again; absent without a project. */
  onRebuild?: () => Promise<void>;
  /** Shows the form despite the errors (Visual Studio's "Ignore and Continue"); absent when there is no form. */
  onContinue?: () => void;
  /** Reads a file of the project, for the lines around an error; absent (or failing) shows none. */
  readSource?: (path: string) => Promise<string>;
}

/** One error of the error page and the places it was reported at (Visual Studio's "Instances of this error"). */
export interface ErrorGroup {
  code: string;
  message: string;
  instances: Diagnostic[];
}

/**
 * The errors of the error page: the errors of a list of problems, or the failure's own message when the list
 * has none, each once with the places it was reported at, in the order they first come.
 */
export function errorGroups(diagnostics: readonly Diagnostic[], message: string): ErrorGroup[] {
  const groups = new Map<string, ErrorGroup>();
  for (const d of uniqueProblems(diagnostics)) {
    if (d.severity !== "error") {
      continue;
    }

    const key = `${d.code}|${d.message}`;
    const group = groups.get(key) ?? { code: d.code, message: d.message, instances: [] };
    group.instances.push(d);
    groups.set(key, group);
  }

  return groups.size > 0 ? [...groups.values()] : [{ code: "", message, instances: [] }];
}

/** "line 42, column 5" of a problem, as the WPF NT designer's page writes it too; "" without a line. */
export function lineColumn(diagnostic: Diagnostic): string {
  if (!diagnostic.line) {
    return "";
  }

  return diagnostic.column ? t("line {0}, column {1}", String(diagnostic.line), String(diagnostic.column)) : t("line {0}", String(diagnostic.line));
}

/** What the page says under an error (Visual Studio's "Help with this error"), by the error's code. */
export function errorHelp(code: string): string {
  if (/^CS\d+$/.test(code)) {
    return t("The C# compiler reports this error: the project does not build. Fix the code at the place above and save; the designer builds the project again and reloads the form.");
  }

  switch (code) {
    case "WFD4004":
      return t("InitializeComponent does not parse as C#. The designer cannot tell which statements around the error belong to the form, so it may show the form without them, and write the form again without them when it saves.");
    case "WFD4005":
      return t("The designer could not create the form from InitializeComponent: a statement in it failed, or a control's own code threw while the designer created it. The place above is the code that failed.");
    case "WFD3001":
    case "WFD3003":
      return t("The project did not build, or its output could not be loaded: the designer needs the project's build for its own controls and types. Fix the build errors, then rebuild the project.");
    case "WFD3004":
      return t("The form's type is no longer in the project's build, or creating it failed after a rebuild. The designer keeps the form as it was last loaded.");
    case "":
      return t("The designer could not open the document. If the message above names a file that does not exist or cannot be read, check the path; otherwise the designer's output log may say more.");
    default:
      return t("The designer reads InitializeComponent as written and never runs the form's own code. Fix the code at the place above, save, then try again.");
  }
}

/** The text "Copy details" puts on the clipboard: the document, the failure, and every problem with its place. */
export function errorDetails(page: Pick<LoadErrorPage, "path" | "message" | "diagnostics">): string {
  const lines = [`${page.path}`, page.message];
  for (const d of sortedProblems(page.diagnostics)) {
    const at = d.path ? ` (${d.path}${d.line ? `:${d.line}${d.column ? `:${d.column}` : ""}` : ""})` : "";
    lines.push(`${d.severity} ${d.code}: ${d.message}${at}`);
  }

  return lines.join("\n");
}

function pageButton(label: string, action: string, onClick: (button: HTMLButtonElement) => void, className = ""): HTMLButtonElement {
  const button = document.createElement("button");
  button.type = "button";
  button.dataset["action"] = action;
  button.textContent = label;
  if (className) {
    button.className = className;
  }

  button.addEventListener("click", () => onClick(button));
  return button;
}

/** The lines around a line of a text (two before, two after), numbered from 1; [] when the line is not in it. */
export function excerpt(text: string, line: number, around = 2): { line: number; text: string }[] {
  const lines = text.replace(/\r\n?/g, "\n").split("\n");
  if (line < 1 || line > lines.length) {
    return [];
  }

  const first = Math.max(1, line - around);
  const last = Math.min(lines.length, line + around);
  return lines.slice(first - 1, last).map((content, i) => ({ line: first + i, text: content }));
}

/** Fills an element with the lines around an error's line, the line marked, its column underlined from there. */
function renderExcerpt(pre: HTMLElement, text: string, line: number, column?: number): boolean {
  const rows = excerpt(text, line);
  if (rows.length === 0) {
    return false;
  }

  // The common indentation goes: the excerpt shows the code, not how deep it sits in the file.
  const indent = Math.min(...rows.filter((r) => r.text.trim()).map((r) => r.text.length - r.text.trimStart().length));
  const cut = Number.isFinite(indent) ? indent : 0;
  const width = String(rows[rows.length - 1]!.line).length;
  pre.replaceChildren();
  for (const row of rows) {
    const element = document.createElement("span");
    element.className = "excerpt-line";
    element.dataset["line"] = String(row.line);
    const number = document.createElement("span");
    number.className = "ln";
    number.textContent = String(row.line).padStart(width, " ");
    const code = row.text.slice(Math.min(cut, row.text.length - row.text.trimStart().length));
    element.append(number);
    if (row.line === line) {
      element.classList.add("here");
      const at = column ? Math.max(0, Math.min(code.length, column - 1 - cut)) : -1;
      if (at >= 0) {
        // The text from the column to the end of its word; past the end of the line (a missing ";"), a space.
        const mark = document.createElement("span");
        mark.className = "mark";
        const end = code.slice(at).search(/[\s;,)]|$/);
        mark.textContent = at < code.length ? code.slice(at, at + Math.max(1, end)) : "\u00a0";
        element.append(code.slice(0, at), mark, `${code.slice(at + (at < code.length ? mark.textContent.length : 0))}\n`);
      } else {
        element.append(`${code}\n`);
      }
    } else {
      element.append(`${code}\n`);
    }

    pre.append(element);
  }

  return true;
}

const warningIcon = '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M8 1.8L14.6 13.8H1.4z" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linejoin="round"/><path d="M8 6v3.6" stroke="currentColor" stroke-width="1.5"/><circle cx="8" cy="11.6" r=".9" fill="currentColor"/></svg>';

/**
 * The error page: over the whole design area, in place of a form that cannot be shown, or that could be
 * shown wrong. Visual Studio's page, made clearer: what failed and what to do first (Try again, Rebuild, Copy details),
 * then each error once, with the places it was reported at (a click opens the file at the line), the lines of code
 * around it, and help on it; then the warnings and messages, folded; and last, apart, Ignore and Continue, which says
 * that data may be lost.
 */
export function showLoadError(container: HTMLElement, page: LoadErrorPage): void {
  container.replaceChildren();
  container.classList.add("error-page");
  const name = page.path.replace(/\\/g, "/").split("/").pop() ?? page.path;
  const groups = errorGroups(page.diagnostics, page.message);
  // One per card: an error reported at several places is one error with its instances.
  const errorCount = groups.length;
  const column = document.createElement("div");
  column.className = "error-page-column";

  // What failed, and what to do.
  const header = document.createElement("header");
  header.className = "error-page-header";
  const icon = document.createElement("span");
  icon.className = "error-page-icon";
  icon.innerHTML = severityIcon.error;
  const heading = document.createElement("h1");
  heading.textContent = t("{0} cannot be shown in the designer", name);
  heading.title = page.path;
  const lead = document.createElement("p");
  lead.className = "error-page-lead";
  lead.textContent = t("To prevent possible data loss before loading the designer, the following errors must be resolved:");
  const reason = document.createElement("p");
  reason.className = "error-page-reason";
  reason.textContent = page.message;
  const titles = document.createElement("div");
  titles.className = "error-page-titles";
  titles.append(heading, lead, reason);
  header.append(icon, titles);

  const actions = document.createElement("div");
  actions.className = "actions";
  const retry = pageButton(t("Try again"), "retry", () => page.onRetry(), "primary");
  actions.append(retry);
  if (page.onRebuild) {
    actions.append(pageButton(t("Rebuild project and try again"), "rebuild", (rebuild) => {
      rebuild.disabled = true;
      retry.disabled = true;
      rebuild.textContent = t("Building…");
      void page.onRebuild!().finally(() => page.onRetry());
    }));
  }

  actions.append(pageButton(t("Copy details"), "copy", (copy) => {
    void navigator.clipboard?.writeText(errorDetails(page)).then(
      () => (copy.textContent = t("Copied")),
      () => undefined,
    );
  }));
  const why = document.createElement("p");
  why.className = "error-page-why";
  why.hidden = true;
  why.textContent = t("The designer shows a form by reading its InitializeComponent method; it does not run the form's own code. When it cannot read all of it, the form it would show is not the form you wrote, and saving from that form could remove the code it did not read. This page keeps the designer closed until the errors are fixed, unless you choose to go on.");
  const whyToggle = pageButton(t("Why am I seeing this page?"), "why", (button) => {
    why.hidden = !why.hidden;
    button.setAttribute("aria-expanded", String(!why.hidden));
  }, "link");
  whyToggle.setAttribute("aria-expanded", "false");
  actions.append(whyToggle);
  column.append(header, actions, why);

  // The errors.
  const count = document.createElement("h2");
  count.className = "error-page-count";
  count.textContent = errorCount === 1 ? t("1 error") : t("{0} errors", String(errorCount));
  const list = document.createElement("ol");
  list.className = "error-list";
  groups.forEach((group) => {
    const item = document.createElement("li");
    item.className = "error-item";
    item.dataset["severity"] = "error";
    item.dataset["code"] = group.code;
    const head = document.createElement("div");
    head.className = "error-item-head";
    const mark = document.createElement("span");
    mark.className = "severity";
    mark.innerHTML = severityIcon.error;
    const message = document.createElement("h3");
    message.className = "message";
    message.textContent = group.message;
    head.append(mark, message);
    if (group.code) {
      head.append(Object.assign(document.createElement("span"), { className: "code", textContent: group.code }));
    }

    item.append(head);
    const placed = group.instances.filter((d) => d.path);
    if (placed.length > 0) {
      const instances = document.createElement("ul");
      instances.className = "error-instances";
      instances.setAttribute("aria-label", t("Instances of this error ({0})", String(placed.length)));
      for (const d of placed) {
        const row = document.createElement("li");
        const path = d.path!;
        const line = d.line ?? undefined;
        const where = path.replace(/\\/g, "/").split("/").pop()!;
        const at = lineColumn(d);
        let place: HTMLElement;
        if (page.open) {
          place = pageButton(where, "open", () => page.open!(path, line, d.column ?? undefined), "place");
          place.title = `Open ${path}${line ? ` at line ${line}` : ""}`;
        } else {
          place = Object.assign(document.createElement("span"), { className: "place", textContent: where, title: path });
        }

        // "LoginForm.Designer.cs, line 42, column 5": one link, as on the WPF NT designer's page.
        place.textContent = at ? `${where}, ${at}` : where;
        place.dataset["line"] = String(d.line ?? "");
        row.append(place);

        if (line && page.readSource) {
          // The code around the error, once the file is read; nothing when it cannot be.
          const pre = document.createElement("pre");
          pre.className = "error-excerpt";
          pre.hidden = true;
          row.append(pre);
          void page.readSource(path).then(
            (text) => (pre.hidden = !renderExcerpt(pre, text, line, d.column ?? undefined)),
            () => undefined,
          );
        }

        instances.append(row);
      }

      item.append(instances);
    }

    const help = document.createElement("p");
    help.className = "error-help";
    help.textContent = errorHelp(group.code);
    item.append(help);
    list.append(item);
  });
  column.append(count, list);

  // The warnings and messages, folded.
  const others = sortedProblems(page.diagnostics).filter((d) => d.severity !== "error");
  if (others.length > 0) {
    const fold = document.createElement("details");
    fold.className = "error-page-others";
    const summary = document.createElement("summary");
    summary.textContent = t("Warnings and messages ({0})", String(others.length));
    fold.append(summary, problemList(others, page.open));
    column.append(fold);
  }

  // Going on anyway, apart from the rest: what it costs, then the button.
  if (page.onContinue) {
    const risk = document.createElement("section");
    risk.className = "error-page-continue";
    const riskIcon = document.createElement("span");
    riskIcon.className = "error-page-continue-icon";
    riskIcon.innerHTML = warningIcon;
    const text = document.createElement("div");
    const title = document.createElement("h2");
    title.textContent = t("Continue without fixing the errors");
    const body = document.createElement("p");
    body.textContent = t("The designer opens the form as far as it can read it. Ignoring the errors may result in the loss of data: when the designer saves the form, the code it could not read can be rewritten or removed.");
    text.append(title, body);
    risk.append(riskIcon, text, pageButton(t("Ignore and Continue"), "continue", () => page.onContinue!(), "risky"));
    column.append(risk);
  }

  container.append(column);
  container.scrollTop = 0;
  container.hidden = false;
}

/** The problems bar over the surface: a summary that expands into the list; dismissed until the problems change. */
export class ProblemsBar {
  private diagnostics: readonly Diagnostic[] = [];
  private expanded = false;
  private dismissed = "";

  constructor(
    private readonly element: HTMLElement,
    private readonly open: OpenFile,
  ) {}

  /** Shows the form's problems now (an empty list hides the bar). */
  update(diagnostics: readonly Diagnostic[]): void {
    this.diagnostics = diagnostics;
    this.render();
  }

  private key(): string {
    return this.diagnostics.map((d) => `${d.code}|${d.path}|${d.line}|${d.message}`).join("\n");
  }

  private render(): void {
    const bar = this.element;
    if (this.diagnostics.length === 0 || this.key() === this.dismissed) {
      bar.hidden = true;
      bar.replaceChildren();
      return;
    }

    const worst = this.diagnostics.some((d) => d.severity === "error") ? "error" : this.diagnostics.some((d) => d.severity === "warning") ? "warning" : "info";
    bar.dataset["severity"] = worst;
    bar.dataset["count"] = String(this.diagnostics.length);
    const head = document.createElement("div");
    head.className = "head";
    const icon = document.createElement("span");
    icon.className = "severity";
    icon.innerHTML = severityIcon[worst];
    const text = document.createElement("span");
    text.className = "summary";
    const first = sortedProblems(this.diagnostics)[0]!;
    text.textContent = `This form loaded with ${problemsSummary(this.diagnostics)}${this.expanded ? "" : `: ${first.message}`}`;
    const toggle = document.createElement("button");
    toggle.type = "button";
    toggle.dataset["action"] = "toggle";
    toggle.textContent = this.expanded ? "Hide" : "Show all";
    toggle.setAttribute("aria-expanded", String(this.expanded));
    toggle.addEventListener("click", () => {
      this.expanded = !this.expanded;
      this.render();
    });
    const close = document.createElement("button");
    close.type = "button";
    close.className = "close";
    close.dataset["action"] = "dismiss";
    close.title = "Dismiss (the bar comes back when the problems change)";
    close.setAttribute("aria-label", "Dismiss");
    close.textContent = "×";
    close.addEventListener("click", () => {
      this.dismissed = this.key();
      this.render();
    });
    head.append(icon, text, toggle, close);
    bar.replaceChildren(head);
    if (this.expanded) {
      bar.append(problemList(this.diagnostics, this.open));
    }

    bar.hidden = false;
  }
}
