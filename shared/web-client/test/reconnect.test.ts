import { describe, expect, it } from "vitest";
import { budgetCount, budgetWindowMs, mayRecover, minSessionMs, recoverConnection, type BudgetStore, type Recovery, type RecoverySchedule } from "../src/reconnect";

const schedule: RecoverySchedule = { first: [0, 300, 700], then: 5000, patienceMs: 1000 };

/** A page whose server answers as the test says; what happened is recorded in order. */
function page(answers: readonly (boolean | "throws")[], recovers: readonly boolean[] = [true]): Recovery & { log: string[] } {
  const log: string[] = [];
  let probes = 0;
  let recoveries = 0;
  return {
    log,
    probe: () => {
      const answer = answers[Math.min(probes++, answers.length - 1)];
      log.push(`probe:${String(answer)}`);
      return answer === "throws" ? Promise.reject(new Error("net::ERR_NETWORK_IO_SUSPENDED")) : Promise.resolve(answer ?? false);
    },
    recover: () => {
      log.push("recover");
      return recovers[Math.min(recoveries++, recovers.length - 1)] ?? true;
    },
    lost: () => log.push("lost"),
    wait: (ms) => {
      log.push(`wait:${ms}`);
      return Promise.resolve();
    },
    going: () => true,
  };
}

describe("a page that lost its connection comes back by itself", () => {
  it("starts anew at once when the server answers, and says nothing", async () => {
    const p = page([true]);
    expect(await recoverConnection(p, schedule)).toBe(true);
    expect(p.log).toEqual(["probe:true", "recover"]);
  });

  it("asks again while the server does not answer (the computer is falling asleep, or has just woken)", async () => {
    const p = page(["throws", false, true]);
    expect(await recoverConnection(p, schedule)).toBe(true);
    expect(p.log).toEqual(["probe:throws", "wait:300", "probe:false", "wait:700", "probe:true", "recover"]);
  });

  it("says that the connection is lost when it takes long, once, and goes on trying behind the message", async () => {
    const p = page([false, false, false, false, false, true]);
    expect(await recoverConnection(p, schedule)).toBe(true);
    expect(p.log).toEqual(["probe:false", "wait:300", "probe:false", "wait:700", "probe:false", "lost", "wait:5000", "probe:false", "wait:5000", "probe:false", "wait:5000", "probe:true", "recover"]);
    expect(p.log.filter((entry) => entry === "lost")).toHaveLength(1);
  });

  it("goes on when starting anew did not replace the page (a host that did not take the restart; a tool window whose document is not there)", async () => {
    const p = page([true], [false, false, false, true]);
    expect(await recoverConnection(p, schedule)).toBe(true);
    expect(p.log.filter((entry) => entry === "recover")).toHaveLength(4);
    // And the page says so meanwhile.
    expect(p.log).toContain("lost");
  });

  it("stops when the page is being left", async () => {
    const p = page([false]);
    let going = true;
    p.going = () => going;
    p.wait = (ms) => {
      p.log.push(`wait:${ms}`);
      going = false;
      return Promise.resolve();
    };
    expect(await recoverConnection(p, schedule)).toBe(false);
    expect(p.log).toEqual(["probe:false", "wait:300"]);
  });

  it("does not start anew for an answer that comes when the page is being left", async () => {
    const p = page([true]);
    let going = true;
    p.going = () => going;
    const probe = p.probe;
    p.probe = () => {
      going = false;
      return probe();
    };
    expect(await recoverConnection(p, schedule, 3)).toBe(false);
    expect(p.log).not.toContain("recover");
  });

  it("once it said so, a recovery that keeps failing is tried every few attempts, and at once when the server comes back", async () => {
    // The server answers for 20 probes, then not once, then again; a recovery works only after it came back.
    const p = page([...Array<boolean>(20).fill(true), false, true]);
    let back = false;
    p.recover = () => {
      p.log.push("recover");
      back ||= p.log.includes("probe:false");
      return back;
    };
    expect(await recoverConnection(p, schedule)).toBe(true);
    const after = p.log.slice(p.log.indexOf("lost") + 1);
    const probes = after.filter((entry) => entry.startsWith("probe"));
    const recoveries = after.filter((entry) => entry === "recover");
    expect(probes.length).toBeGreaterThan(12);
    // About one recovery in six probes while it fails, and one at once for the server that answers again.
    expect(recoveries.length).toBeLessThanOrEqual(Math.ceil(probes.length / 6) + 1);
    expect(p.log.slice(-3)).toEqual(["wait:5000", "probe:true", "recover"]);
    expect(p.log.at(-4)).toBe("probe:false");
  });

  it("a recovery that throws is one that did not work", async () => {
    const p = page([true]);
    let calls = 0;
    p.recover = () => {
      if (calls++ === 0) {
        throw new Error("no session");
      }

      return true;
    };
    expect(await recoverConnection(p, schedule)).toBe(true);
    expect(calls).toBe(2);
  });
});

/** A store in memory. */
function memory(): BudgetStore & { values: Map<string, string> } {
  const values = new Map<string, string>();
  return { values, getItem: (key) => values.get(key) ?? null, setItem: (key, value) => void values.set(key, value) };
}

describe("when a page may come back by itself", () => {
  it("not a session that had only just begun", () => {
    const store = memory();
    expect(mayRecover(minSessionMs - 1, 1000, store)).toBe(false);
    expect(store.values.size).toBe(0);
    expect(mayRecover(minSessionMs, 1000, store)).toBe(true);
  });

  it("not again and again: a few times in a while, then the page says so", () => {
    const store = memory();
    for (let i = 0; i < budgetCount; i++) {
      expect(mayRecover(60_000, 10_000 + i * 1000, store)).toBe(true);
    }

    expect(mayRecover(60_000, 20_000, store)).toBe(false);
    // Later it may again.
    expect(mayRecover(60_000, 10_000 + budgetCount * 1000 + budgetWindowMs, store)).toBe(true);
  });

  it("without a store, or with one that fails or holds something else, the session's age decides", () => {
    expect(mayRecover(60_000, 1000, null)).toBe(true);
    expect(mayRecover(1, 1000, null)).toBe(false);
    const broken: BudgetStore = {
      getItem: () => {
        throw new Error("denied");
      },
      setItem: () => undefined,
    };
    expect(mayRecover(60_000, 1000, broken)).toBe(true);
    const other = memory();
    other.values.set("winformsnt.recoveries", '{"not":"a list"}');
    expect(mayRecover(60_000, 1000, other)).toBe(true);
    other.values.set("winformsnt.recoveries", "not json");
    expect(mayRecover(60_000, 1000, other)).toBe(true);
  });
});
