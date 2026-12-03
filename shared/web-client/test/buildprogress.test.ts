import { afterEach, describe, expect, it } from "vitest";
import { BuildProgress, isCancelled, progressText, type BuildLine, type BuildProgressClock } from "../src/buildprogress";
import { setLanguage } from "../src/i18n";
import { RpcClient, RpcRequestError } from "../src/rpc";
import { FakeTransport } from "./fake-transport";

/** A clock the test moves, and the timers the line started. */
class FakeClock implements BuildProgressClock {
  time = 0;
  readonly ticks = new Set<() => void>();

  now(): number {
    return this.time;
  }

  every(_ms: number, tick: () => void): () => void {
    this.ticks.add(tick);
    return () => this.ticks.delete(tick);
  }

  /** A second passes. */
  second(): void {
    this.time += 1000;
    this.ticks.forEach((tick) => tick());
  }
}

function setup() {
  const transport = new FakeTransport();
  const client = new RpcClient(transport);
  const clock = new FakeClock();
  const progress = new BuildProgress(client, clock);
  const lines: BuildLine[] = [];
  progress.onChange = (line) => lines.push(line);
  const report = (params: unknown) => transport.serverSends({ jsonrpc: "2.0", method: "project/buildProgress", params });
  return { transport, client, clock, progress, lines, report };
}

describe("progressText", () => {
  afterEach(() => setLanguage("en"));

  it("says the phase and the whole seconds of the build", () => {
    expect(progressText({ phase: "evaluating", elapsedMs: 0 }, 0)).toBe("Preparing the build… 0 s");
    expect(progressText({ phase: "building", elapsedMs: 0 }, 12_900)).toBe("Building the project… 12 s");
    expect(progressText({ phase: "building", elapsedMs: 0, project: "Controls" }, 3000)).toBe("Building the project… 3 s (Controls is built)");
    expect(progressText({ phase: "loading", elapsedMs: 0 }, 61_000)).toBe("Loading the build… 61 s");
  });

  it("is nothing once the build is over", () => {
    expect(progressText({ phase: "done", elapsedMs: 5000, succeeded: true }, 5000)).toBeNull();
    expect(progressText({ phase: "cancelled", elapsedMs: 5000 }, 5000)).toBeNull();
  });

  it("is in the designer's language", () => {
    setLanguage("de");
    expect(progressText({ phase: "building", elapsedMs: 0 }, 2000)).toBe("Projekt wird erstellt… 2 s");
  });
});

describe("BuildProgress", () => {
  it("shows the server's reports and counts the seconds between them", () => {
    const { clock, progress, lines, report } = setup();
    expect(progress.line).toEqual({ text: null, cancellable: false });

    report({ phase: "evaluating", elapsedMs: 200 });
    report({ phase: "building", elapsedMs: 1500 });
    clock.second();
    clock.second();
    report({ phase: "building", elapsedMs: 3600, project: "Lib" });
    clock.second();
    report({ phase: "loading", elapsedMs: 5000 });

    expect(lines.map((l) => l.text)).toEqual([
      "Preparing the build… 0 s",
      "Building the project… 1 s",
      "Building the project… 2 s",
      "Building the project… 3 s",
      "Building the project… 3 s (Lib is built)",
      "Building the project… 4 s (Lib is built)",
      "Loading the build… 5 s",
    ]);
    expect(clock.ticks.size).toBe(1);
  });

  it("hides the line and stops its timer when the build is done or cancelled", () => {
    const { clock, progress, report } = setup();

    report({ phase: "building", elapsedMs: 0 });
    report({ phase: "done", elapsedMs: 900, succeeded: true });
    expect(progress.line.text).toBeNull();
    expect(clock.ticks.size).toBe(0);

    report({ phase: "building", elapsedMs: 0 });
    report({ phase: "cancelled", elapsedMs: 400 });
    expect(progress.line.text).toBeNull();
    expect(clock.ticks.size).toBe(0);
  });

  it("offers no Cancel beside another's build that the page's build waits behind", async () => {
    const { transport, clock, progress, report } = setup();

    // Another session's build has run for five seconds when this page asks for one.
    clock.time = 20_000;
    report({ phase: "building", elapsedMs: 5000 });
    const build = progress.build();
    expect(progress.line).toEqual({ text: "Building the project… 5 s", cancellable: false });
    clock.second();
    report({ phase: "loading", elapsedMs: 6000 });
    report({ phase: "done", elapsedMs: 6100, succeeded: true });

    // Then the page's own build begins: its line has Cancel.
    clock.time += 200;
    report({ phase: "evaluating", elapsedMs: 0 });
    expect(progress.line).toEqual({ text: "Preparing the build… 0 s", cancellable: true });
    report({ phase: "done", elapsedMs: 10, succeeded: true });
    transport.respond({ succeeded: true, generation: 3, durationMs: 10, diagnostics: [] });
    await build;
  });

  it("the line goes, and its timer stops, when the connection closes during a build", () => {
    const { transport, client, clock, progress, lines, report } = setup();
    client.onClose = () => progress.reset();
    void progress.build().catch(() => undefined);
    report({ phase: "building", elapsedMs: 0 });
    expect(progress.line.text).not.toBeNull();

    transport.serverCloses(1006, "gone");

    expect(progress.line).toEqual({ text: null, cancellable: false });
    expect(lines.at(-1)).toEqual({ text: null, cancellable: false });
    expect(clock.ticks.size).toBe(0);
  });

  it("offers Cancel only for a build this page asked for, until its load begins", async () => {
    const { transport, clock, progress, report } = setup();

    // Another page's build, or the server's first one: nothing to cancel here.
    report({ phase: "building", elapsedMs: 0 });
    expect(progress.line.cancellable).toBe(false);
    report({ phase: "done", elapsedMs: 10, succeeded: true });

    const build = progress.build();
    expect(transport.sent).toEqual([{ jsonrpc: "2.0", id: 1, method: "project/build" }]);
    expect(progress.line).toEqual({ text: null, cancellable: false });
    report({ phase: "evaluating", elapsedMs: 0 });
    expect(progress.line.cancellable).toBe(true);
    clock.time += 100;
    report({ phase: "building", elapsedMs: 100 });
    expect(progress.line.cancellable).toBe(true);
    clock.time += 100;
    report({ phase: "loading", elapsedMs: 200 });
    expect(progress.line.cancellable).toBe(false);

    report({ phase: "done", elapsedMs: 300, succeeded: true });
    transport.respond({ succeeded: true, generation: 2, durationMs: 300, diagnostics: [] });
    await expect(build).resolves.toMatchObject({ succeeded: true, generation: 2 });
    expect(progress.line).toEqual({ text: null, cancellable: false });
  });

  it("Cancel sends request/cancel for the page's build, once, and the build rejects as cancelled", async () => {
    const { transport, progress, report } = setup();
    const build = progress.build();
    report({ phase: "building", elapsedMs: 0 });

    progress.cancelOwn();
    progress.cancelOwn();

    expect(transport.sent).toEqual([
      { jsonrpc: "2.0", id: 1, method: "project/build" },
      { jsonrpc: "2.0", method: "request/cancel", params: { id: 1 } },
    ]);
    expect(progress.line).toEqual({ text: "Building the project… 0 s", cancellable: false });

    report({ phase: "cancelled", elapsedMs: 50 });
    transport.serverSends({ jsonrpc: "2.0", id: 1, error: { code: -32006, message: "project/build was cancelled." } });
    const error = await build.catch((e: unknown) => e);
    expect(error).toBeInstanceOf(RpcRequestError);
    expect(isCancelled(error)).toBe(true);
    expect(isCancelled(new Error("other"))).toBe(false);

    // The next build can be cancelled again.
    void progress.build().catch(() => undefined);
    report({ phase: "building", elapsedMs: 0 });
    expect(progress.line.cancellable).toBe(true);
  });

  it("Cancel without a build of this page sends nothing", () => {
    const { transport, progress, report } = setup();
    report({ phase: "building", elapsedMs: 0 });

    progress.cancelOwn();

    expect(transport.sent).toEqual([]);
  });
});

describe("the progress line in an IDE", () => {
  it("is sent to the host each time it changes, and not when it says the same", async () => {
    const { relayBuildProgress } = await import("../src/buildprogress");
    let line = { text: null as string | null, cancellable: false };
    const progress = { onChange: null as ((l: typeof line) => void) | null, get line() { return line; } };
    const sent: unknown[] = [];
    relayBuildProgress(progress as never, (m) => sent.push(m));
    // The first line is told whatever it says: the host may still show the line of the page that was here before
    // (a page loaded again while its build ran), and no other page will end it.
    expect(sent.splice(0)).toEqual([{ type: "buildProgress", text: null, cancellable: false }]);
    const change = (next: typeof line) => {
      line = next;
      progress.onChange!(next);
    };
    change({ text: "Building the project… 0 s", cancellable: true });
    change({ text: "Building the project… 0 s", cancellable: true });
    change({ text: "Building the project… 1 s", cancellable: true });
    change({ text: "Loading the build… 2 s", cancellable: false });
    change({ text: null, cancellable: false });
    change({ text: null, cancellable: false });
    expect(sent).toEqual([
      { type: "buildProgress", text: "Building the project… 0 s", cancellable: true },
      { type: "buildProgress", text: "Building the project… 1 s", cancellable: true },
      { type: "buildProgress", text: "Loading the build… 2 s", cancellable: false },
      { type: "buildProgress", text: null, cancellable: false },
    ]);
  });

  it("is one line of at most 120 characters for a host", async () => {
    const { hostLine, hostLineMaxLength } = await import("../src/buildprogress");
    expect(hostLine("Building the project… 12 s")).toBe("Building the project… 12 s");
    expect(hostLine("Building the project…\r\nand more")).toBe("Building the project…");
    const cut = hostLine("x".repeat(300));
    expect(cut.length).toBe(hostLineMaxLength);
    expect(cut.endsWith("…")).toBe(true);
  });
});
