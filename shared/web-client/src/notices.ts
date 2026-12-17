// What the page says now that it has no status line. Three places: the page's state for tests and tools
// (data attributes of the body, never shown); a notice, for what nothing else shows (a refused request): a bar over the
// page, in a browser and in an IDE alike (no floating notification; the "notice" message to a host is kept for
// the hosts' sake, but the page no longer sends it); and the message that there is no connection to the designer
// server, over the page, with Reload.
import { t } from "./i18n";
import type { ToHost } from "./hostbridge";

export type StatusState = "connecting" | "ready" | "closed" | "error";

/** A notice's kind: an error stays until it is closed or replaced; an info goes by itself. */
export type NoticeSeverity = "error" | "info";

/** How long an info notice stays in the page (milliseconds). */
export const infoNoticeMs = 6000;

/** The longest notice a host is sent, and the page shows (characters): a longer one is cut, with an ellipsis. */
export const noticeMaxLength = 500;

/** A notice that says what the last one said is dropped for this long (milliseconds): a request refused in a loop. */
export const sameNoticeMs = 5000;

/** A host is sent at most one notice in this long (milliseconds): each is a notification of the IDE's. */
export const hostNoticeMs = 1000;

/** The page's state, for tests and tools: where the page is and the last thing it had to say. Nothing of it is shown. */
export function setStatus(state: StatusState, text: string, page: HTMLElement = document.body): void {
  page.dataset["status"] = state;
  page.dataset["statusText"] = text;
}

/** An error as a text. */
export const errorText = (error: unknown): string => (error instanceof Error ? error.message : String(error));

/** A text cut to a length, with an ellipsis in place of what is left out. */
export function clip(text: string, max: number): string {
  return text.length <= max ? text : `${text.slice(0, max - 1)}…`;
}

/** The notice a host is sent: never longer than {@link noticeMaxLength}. */
export const noticeMessage = (severity: NoticeSeverity, message: string): ToHost => ({ type: "notice", severity, message: clip(message, noticeMaxLength) });

/** What an earlier notice said is no longer so (the request went through): a host takes its notice away. */
export const noticeClearedMessage = (): ToHost => ({ type: "noticeCleared" });

/**
 * Where a notice goes: an error into the page, as a bar over it, in a browser and in an IDE alike (never the
 * IDE's own notification, which floats over the IDE); an info into the page alone in a browser, and nowhere in an IDE
 * (it says what the IDE shows by itself: the file it opened, the toolbox it listed again). Pure: the page's part is
 * {@link Notices}.
 */
export function noticeTarget(severity: NoticeSeverity, hosted: boolean): "host" | "page" | "none" {
  return severity === "error" || !hosted ? "page" : "none";
}

/** The page's notices. */
export class Notices {
  /** Sends a message to the IDE that shows the page's status; null when the page shows it itself. */
  host: ((message: ToHost) => void) | null = null;
  private timer: ReturnType<typeof setTimeout> | undefined;
  private muted = false;
  /** The last notice that was said, and when: the same one is not said again at once. */
  private last: { text: string; at: number } | null = null;
  /** When a host was last sent a notice. */
  private toldHost = -Infinity;
  /** The designer's toolbar, whose top the bar stands on; null when the page has none (a panel alone). */
  anchor: HTMLElement | null = null;
  /** What the error that is shown is about (see {@link error}); null when none is shown, or it has no subject. */
  private subject: string | null = null;

  constructor(
    private readonly element: HTMLElement,
    private readonly page: HTMLElement = document.body,
    private readonly now: () => number = () => Date.now(),
  ) {}

  /**
   * The connection is gone, which the page says over all of it: every request that was waiting, and every one made
   * after, fails for that one reason, and none of them is said again (in an IDE each would be a notification).
   */
  mute(): void {
    this.muted = true;
    this.clear();
  }

  /**
   * Says something: the state for the tests first, then the notice where it belongs. <c>subject</c> names what an
   * error is about, so that {@link ok} can take it away when the same thing later works. Not said: what the last
   * notice said less than {@link sameNoticeMs} ago, and, to a host, a notice less than {@link hostNoticeMs} after
   * the one before (the state for the tests is still set).
   */
  show(severity: NoticeSeverity, message: string, subject: string | null = null): void {
    if (this.muted) {
      return;
    }

    const text = clip(message, noticeMaxLength);
    setStatus(severity === "error" ? "error" : "ready", text, this.page);
    const at = this.now();
    if (this.last !== null && this.last.text === `${severity}:${text}` && at - this.last.at < sameNoticeMs) {
      return;
    }

    const target = noticeTarget(severity, this.host !== null);
    if (target === "host") {
      if (at - this.toldHost < hostNoticeMs) {
        return;
      }

      this.toldHost = at;
      this.host!(noticeMessage(severity, text));
    } else if (target === "page") {
      this.render(severity, text);
    } else {
      return;
    }

    this.last = { text: `${severity}:${text}`, at };
    this.subject = severity === "error" ? subject : null;
  }

  /** An error: <c>subject</c> names what failed (see {@link ok}). */
  error(error: unknown, subject: string | null = null): void {
    this.show("error", errorText(error), subject);
  }

  /** What an error was shown about now works: its notice goes (the page's own, or the host's). */
  ok(subject: string): void {
    if (this.muted || this.subject !== subject) {
      return;
    }

    this.subject = null;
    this.last = null;
    this.clear();
  }

  /** Takes the page's notice away. */
  clear(): void {
    clearTimeout(this.timer);
    this.element.hidden = true;
    this.element.replaceChildren?.();
  }

  /** Stands the bar on the toolbar's top: over the foot of the design area, never over the toolbar or the rulers. */
  place(): void {
    const toolbar = this.anchor;
    if (!toolbar) {
      return;
    }

    const box = toolbar.hidden ? null : toolbar.getBoundingClientRect();
    if (box && box.height > 0) {
      this.element.style.setProperty("--notice-bottom", `${Math.max(0, window.innerHeight - box.top)}px`);
    } else {
      this.element.style.removeProperty("--notice-bottom");
    }
  }

  private render(severity: NoticeSeverity, message: string): void {
    clearTimeout(this.timer);
    const text = document.createElement("span");
    text.className = "notice-text";
    text.textContent = message;
    const close = document.createElement("button");
    close.type = "button";
    close.className = "notice-close";
    close.textContent = "×";
    close.title = t("Close");
    close.setAttribute("aria-label", t("Close"));
    close.addEventListener("click", () => this.clear());
    this.element.replaceChildren(text, close);
    this.element.dataset["severity"] = severity;
    this.element.setAttribute("role", severity === "error" ? "alert" : "status");
    this.element.hidden = false;
    this.place();
    if (severity === "info") {
      this.timer = setTimeout(() => this.clear(), infoNoticeMs);
    }
  }
}

/** What the page's lost-connection message offers. */
export interface ConnectionLostAction {
  /** The button's text; null for a page that can do nothing itself (a tool window's). */
  label: string | null;
  /** What to do, under the reason. */
  help: string;
  /** The button's action: it may take a while (a probe of the server), and may answer with a text to show as the reason. */
  run?: () => void | string | Promise<string | void>;
}

/**
 * How the page comes back from a lost connection. A tool window's page (<c>view</c>) can do nothing itself: it says
 * to reload the designer. A page whose host shows its status asks the host to start the designer again (the bridge's
 * <c>restart</c>: the host's own path), as a reload of the page alone would ask a server that
 * may be gone, with a token that may be another's. Else the page reloads, once the server answers.
 */
export function connectionLostAction(view: boolean, restartInHost: (() => void) | null, probe: () => Promise<boolean>, reload: () => void): ConnectionLostAction {
  if (view) {
    return { label: null, help: t("Reload the designer this window belongs to: the window follows it.") };
  }

  if (restartInHost !== null) {
    return { label: t("Restart the designer"), help: t("The form's unsaved changes are kept in the editor."), run: restartInHost };
  }

  return {
    label: t("Reload"),
    help: t("Reload connects again. If the designer server stopped, start it again first."),
    run: async () => {
      if (await probe()) {
        reload();
        return undefined;
      }

      return t("The designer server does not answer. Start it again, then reload.");
    },
  };
}

/**
 * There is no connection to the designer server: the page says so over all of it (nothing in it works without one):
 * a modal alert, with everything else of the page inert and its open menus and lists closed. In an IDE whose server
 * stopped the host shows its own message with Restart in place of the page; this is what is
 * left when the connection alone is gone, and alone in a browser.
 */
export function showConnectionLost(container: HTMLElement, heading: string, detail: string, action: ConnectionLostAction): void {
  const card = document.createElement("div");
  card.className = "connection-card";
  const title = document.createElement("h1");
  title.id = "connection-lost-title";
  title.textContent = heading;
  const why = document.createElement("p");
  why.className = "detail";
  why.id = "connection-lost-detail";
  why.textContent = clip(detail, noticeMaxLength);
  const help = document.createElement("p");
  help.className = "help";
  help.textContent = action.help;
  card.append(title, why, help);
  let button: HTMLButtonElement | null = null;
  if (action.label !== null) {
    const pressed = document.createElement("button");
    button = pressed;
    pressed.type = "button";
    pressed.className = "primary";
    pressed.dataset["action"] = "reload";
    pressed.textContent = action.label;
    pressed.addEventListener("click", () => {
      pressed.disabled = true;
      void Promise.resolve(action.run?.()).then(
        (said) => {
          pressed.disabled = false;
          if (typeof said === "string") {
            why.textContent = said;
          }
        },
        () => (pressed.disabled = false),
      );
    });
    card.append(pressed);
  }

  container.setAttribute("role", "alertdialog");
  container.setAttribute("aria-modal", "true");
  container.setAttribute("aria-labelledby", title.id);
  container.setAttribute("aria-describedby", why.id);
  container.tabIndex = -1;
  container.replaceChildren(card);
  // Nothing else of the page takes the pointer or the keyboard, or is read; a menu, a list or a tooltip that is
  // still open (the body's children too) goes.
  for (const other of [...(container.parentElement?.children ?? [])]) {
    if (other === container || !(other instanceof HTMLElement) || other.tagName === "SCRIPT") {
      continue;
    }

    if (other.matches(".context-menu, .select-popup, .tooltip")) {
      other.remove();
    } else {
      other.inert = true;
    }
  }

  container.hidden = false;
  (button ?? container).focus();
}
