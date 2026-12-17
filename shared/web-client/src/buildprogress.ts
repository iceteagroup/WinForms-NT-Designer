// The progress of a build of the project by the server (project/buildProgress): a line in the IDE's status bar
// or progress when the page has a host, on the designer's toolbar alone in a browser,
// "Building the project… 12 s", with Cancel while the build is this page's own request. The designer stays usable
// meanwhile: project/build is answered out of order, and the page's other requests are answered during it.

import { RpcErrorCodes, type ProjectBuildProgressParams, type ProjectBuildResult } from "../../protocol-ts/src/protocol.generated";
import type { ToHost } from "./hostbridge";
import { t } from "./i18n";
import { RpcRequestError, type RpcClient } from "./rpc";

/** The line for a progress report, `elapsedMs` into the build; null when the build is over. */
export function progressText(progress: ProjectBuildProgressParams, elapsedMs: number): string | null {
  const seconds = String(Math.max(0, Math.floor(elapsedMs / 1000)));
  switch (progress.phase) {
    case "evaluating":
      return t("Preparing the build… {0} s", seconds);
    case "building":
      // The server names the project MSBuild last reported as built, not the one it works on now.
      return progress.project ? t("Building the project… {0} s ({1} is built)", seconds, progress.project) : t("Building the project… {0} s", seconds);
    case "loading":
      return t("Loading the build… {0} s", seconds);
    default:
      return null;
  }
}

/** Whether a request failed because it was cancelled (request/cancel). */
export function isCancelled(error: unknown): boolean {
  return error instanceof RpcRequestError && error.code === RpcErrorCodes.requestCancelled;
}

/** What the progress line needs from the page (the browser's clock and timer; fakes in tests). */
export interface BuildProgressClock {
  now(): number;
  every(ms: number, tick: () => void): () => void;
}

const browserClock: BuildProgressClock = {
  now: () => performance.now(),
  every: (ms, tick) => {
    const timer = setInterval(tick, ms);
    return () => clearInterval(timer);
  },
};

/** What is shown of a build: the text, null when none runs, and whether Cancel is offered. */
export interface BuildLine {
  text: string | null;
  cancellable: boolean;
}

/** The state of the progress line (no DOM here: mountBuildProgress shows it). */
export class BuildProgress {
  private latest: { progress: ProjectBuildProgressParams; at: number } | null = null;
  private stop: (() => void) | null = null;
  private cancelling = false;

  /** This page's own project/build requests that are pending, and when each was sent: what Cancel cancels. */
  private readonly own = new Map<AbortController, number>();

  /** Called when the line changes (a report, a second passed, a build of this page began or ended). */
  onChange: ((line: BuildLine) => void) | null = null;

  constructor(
    private readonly client: RpcClient,
    private readonly clock: BuildProgressClock = browserClock,
  ) {
    client.on("project/buildProgress", (progress) => this.show(progress));
  }

  /** The line as it is now. */
  get line(): BuildLine {
    const latest = this.latest;
    const text = latest ? progressText(latest.progress, latest.progress.elapsedMs + (this.clock.now() - latest.at)) : null;

    // Only a build this page asked for can be cancelled, once, and only until its load begins.
    return { text, cancellable: text !== null && this.ownIsShown() && !this.cancelling && latest?.progress.phase !== "loading" };
  }

  /**
   * Whether the build the line shows is one this page asked for: it began (the report's time, less the build's own
   * elapsed time) after the page sent a request for it. A build that began before is another's, which the page's
   * request waits behind: Cancel beside it would look as if it stopped that build.
   */
  private ownIsShown(): boolean {
    const latest = this.latest;
    if (!latest || this.own.size === 0) {
      return false;
    }

    const began = latest.at - latest.progress.elapsedMs;
    return began >= Math.min(...this.own.values());
  }

  /** The connection closed: no report will end the build shown, so the line goes and its timer stops. */
  reset(): void {
    this.latest = null;
    this.stop?.();
    this.stop = null;
    this.changed();
  }

  /**
   * Builds the project (project/build). The line offers Cancel while the request is pending; cancelled, the promise
   * rejects with the error requestCancelled (see isCancelled).
   */
  async build(): Promise<ProjectBuildResult> {
    const controller = new AbortController();
    this.own.set(controller, this.clock.now());
    this.changed();
    try {
      return await this.client.request("project/build", controller.signal);
    } finally {
      this.own.delete(controller);
      if (this.own.size === 0) {
        this.cancelling = false;
      }

      this.changed();
    }
  }

  /** Cancels this page's pending builds (the Cancel button). */
  cancelOwn(): void {
    if (this.own.size === 0) {
      return;
    }

    this.cancelling = true;
    for (const controller of this.own.keys()) {
      controller.abort();
    }

    this.changed();
  }

  private show(progress: ProjectBuildProgressParams): void {
    if (progress.phase === "done" || progress.phase === "cancelled") {
      this.latest = null;
      this.stop?.();
      this.stop = null;
    } else {
      this.latest = { progress, at: this.clock.now() };
      this.stop ??= this.clock.every(1000, () => this.changed());
    }

    this.changed();
  }

  private changed(): void {
    this.onChange?.(this.line);
  }
}

/** The line as the page's host is sent it: its own status bar or progress shows it, with a way to cancel. */
export const buildProgressMessage = (line: BuildLine): ToHost => ({ type: "buildProgress", text: line.text === null ? null : hostLine(line.text), cancellable: line.cancellable });

/** The longest line a host is sent (characters). */
export const hostLineMaxLength = 120;

/** A line as a host's status bar takes it: its first line, cut to {@link hostLineMaxLength} with an ellipsis. */
export function hostLine(text: string): string {
  const first = text.split(/\r?\n/, 1)[0] ?? "";
  return first.length <= hostLineMaxLength ? first : `${first.slice(0, hostLineMaxLength - 1)}…`;
}

/**
 * Tells the page's host the progress line, each time it changes (once a second while a build runs): the IDE shows it
 * in its own status bar or progress, and sends <c>cancelBuild</c> for {@link BuildProgress.cancelOwn}. A line that
 * says what the last one said is not sent again; the first one is sent whatever it says: the host may still show
 * the line of the page that was here before (a page loaded again while its build ran), which no page will end.
 * With <c>ownOnly</c> (a tool window's page) only the page's own builds are told, and no line while none runs.
 */
export function relayBuildProgress(progress: BuildProgress, send: (message: ToHost) => void, ownOnly = false): void {
  let last = "";
  const tell = (line: BuildLine) => {
    // A tool window's page tells only its own builds (the designer's page tells the others).
    const message = buildProgressMessage(ownOnly && !line.cancellable ? { text: null, cancellable: false } : line);
    const text = JSON.stringify(message);
    if (text !== last) {
      last = text;
      send(message);
    }
  };
  progress.onChange = tell;
  tell(progress.line);
}

/**
 * Shows the progress line on the designer's toolbar, alone in a browser (in an IDE: {@link relayBuildProgress}): a
 * small spinner, the text and, when the build can be cancelled, Cancel. It is put before <c>before</c> (the
 * toolbar's overflow button) and takes room only while a build runs; <c>onLayout</c> is called when it comes or goes
 * (the toolbar's items are fitted again).
 */
export function mountBuildProgress(progress: BuildProgress, before: HTMLElement, onLayout: () => void = () => undefined): void {
  const element = document.createElement("span");
  element.id = "build-progress";
  element.hidden = true;
  const spinner = document.createElement("span");
  spinner.className = "build-spinner";
  spinner.setAttribute("aria-hidden", "true");
  const text = document.createElement("span");
  text.className = "build-text";
  text.setAttribute("role", "status");
  const cancel = document.createElement("button");
  cancel.type = "button";
  cancel.className = "build-cancel";
  cancel.textContent = t("Cancel");
  cancel.title = t("Cancel the build");
  cancel.addEventListener("click", () => progress.cancelOwn());
  element.append(spinner, text, cancel);
  before.before(element);
  const render = (line: BuildLine) => {
    const wasHidden = element.hidden;
    const wasOffered = !cancel.hidden;
    element.hidden = line.text === null;
    text.textContent = line.text ?? "";
    cancel.hidden = !line.cancellable;
    if (wasHidden !== element.hidden || wasOffered !== !cancel.hidden) {
      onLayout();
    }
  };
  progress.onChange = render;
  render(progress.line);
}
