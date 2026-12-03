// A page whose connection was lost comes back by itself. The usual reason is not a server that is gone:
// Chromium closes every TCP socket of a browser when the computer goes to sleep (so that nothing hangs on a dead
// socket after it wakes), which ends the WebSocket of each designer page and tool window at once (code 1006) while
// the server lives on. So the page asks the server until it answers (a request made while the computer falls
// asleep, or in the first moment after it wakes, fails too), then starts anew: through its host, which opens a new
// page with the editor's text (the bridge's restart), or by loading again. Only when that takes long does the page
// say that the connection is lost, and it goes on trying behind the message.

/** What a recovery needs of its page. */
export interface Recovery {
  /** Whether the server answers. */
  probe(): Promise<boolean>;
  /**
   * The server answers: start anew. True: the page is being replaced, nothing more to do. False: not yet (the host
   * was asked and has not replaced the page; a tool window's document is not there), so the attempts go on.
   */
  recover(): boolean | Promise<boolean>;
  /** It takes long: say that the connection is lost. Called once; the attempts go on. */
  lost(): void;
  /** Waits (a timer; frozen with the page while the computer sleeps, which is the point). */
  wait(ms: number): Promise<void>;
  /** False once the page is being left: nothing more is tried. */
  going(): boolean;
}

/** When the server is asked: at once, then less and less often; and how long before the page says so. */
export interface RecoverySchedule {
  readonly first: readonly number[];
  readonly then: number;
  readonly patienceMs: number;
}

export const recoverySchedule: RecoverySchedule = { first: [0, 300, 700, 1500, 2500], then: 5000, patienceMs: 5000 };

/** Once the page said that the connection is lost: a recovery that failed is tried again at every so many attempts (about 30 s). */
export const recoverEveryAfterLost = 6;

/** Tries until the page is replaced or left; true when it was replaced. <c>attempts</c>: at most so many (tests). */
export async function recoverConnection(recovery: Recovery, schedule: RecoverySchedule = recoverySchedule, attempts = Number.POSITIVE_INFINITY): Promise<boolean> {
  let waited = 0;
  let said = false;
  let answered = false;
  let sinceSaid = 0;
  for (let attempt = 0; attempt < attempts; attempt++) {
    const delay = schedule.first[attempt] ?? schedule.then;
    if (delay > 0) {
      await recovery.wait(delay);
      waited += delay;
    }

    if (!recovery.going()) {
      return false;
    }

    // Once the message is up, a recovery that keeps failing against a server that answers (a tool window's
    // document that is gone, a host that does not replace the page) is tried again every few attempts only, not at
    // every one; a server that answers again after it did not is tried at once. The button stays meanwhile.
    const answers = await attempted(() => recovery.probe());
    const tries = answers && (!said || !answered || ++sinceSaid % recoverEveryAfterLost === 0);
    answered = answers;
    if (tries && recovery.going() && (await attempted(() => recovery.recover()))) {
      return true;
    }

    if (!said && waited >= schedule.patienceMs && recovery.going()) {
      said = true;
      recovery.lost();
    }
  }

  return false;
}

/** What an attempt answered; false when it failed. */
async function attempted(attempt: () => boolean | Promise<boolean>): Promise<boolean> {
  try {
    return await attempt();
  } catch {
    return false;
  }
}

/** The subset of Storage the budget uses (sessionStorage; a fake in tests). */
export interface BudgetStore {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
}

/** How long a session must have lived for its page to come back by itself. */
export const minSessionMs = 5000;

/** At most this many automatic recoveries of a page within <see cref="budgetWindowMs"/>. */
export const budgetCount = 3;
export const budgetWindowMs = 120_000;

/**
 * Whether a page whose connection closed may come back by itself, and counts it when it may. Not a page whose
 * session had only just begun, and not more than a few times in a row: a connection that is lost again and again
 * (a form that ends it on every load) must not start the designer in a loop; the page then says that the
 * connection is lost, with its button, as it did before. The count is kept for the browser's session (it survives
 * the page's reload and a host's new page on the same server); without a store only the session's age is checked.
 */
export function mayRecover(sessionAgeMs: number, now: number, store: BudgetStore | null, key = "winformsnt.recoveries"): boolean {
  if (sessionAgeMs < minSessionMs) {
    return false;
  }

  if (store === null) {
    return true;
  }

  try {
    const raw: unknown = JSON.parse(store.getItem(key) ?? "[]");
    const recent = (Array.isArray(raw) ? raw : []).filter((at): at is number => typeof at === "number" && at <= now && now - at < budgetWindowMs);
    if (recent.length >= budgetCount) {
      return false;
    }

    store.setItem(key, JSON.stringify([...recent, now]));
    return true;
  } catch {
    // A store that cannot be read or written (a webview without storage): the session's age alone decides.
    return true;
  }
}
