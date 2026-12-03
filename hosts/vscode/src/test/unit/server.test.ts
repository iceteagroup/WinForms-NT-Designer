// ServerManager against the stand-in server, on plain Node: npm run test:unit. The
// stand-in (standin.ts) is started with Node in place of dotnet. The start timeout, the exit event and stopping a
// server with the processes it started are step 11's.
import * as assert from "node:assert";
import { existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { connect } from "node:net";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import type { Logging } from "../../options";
import { EventEmitter } from "node:events";
import { ended, ServerManager, startTimeoutSeconds, SupersededStart, tokenVariable, type RunningServer } from "../../server";

interface Start {
  pid: number;
  token: string;
  args: string[];
}

const standIn = join(__dirname, "standin.js");

async function until(condition: () => boolean, what: string, seconds = 20): Promise<void> {
  const started = Date.now();
  while (!condition()) {
    assert.ok(Date.now() - started < seconds * 1000, `Not within ${seconds} seconds: ${what}.`);
    await new Promise((resolve) => setTimeout(resolve, 25));
  }
}

function exited(server: RunningServer): boolean {
  return server.process.exitCode !== null || server.process.signalCode !== null;
}

/** Whether a process exists. */
function alive(pid: number): boolean {
  try {
    process.kill(pid, 0);
    return true;
  } catch (error) {
    return (error as NodeJS.ErrnoException).code === "EPERM";
  }
}

function connects(port: number): Promise<void> {
  return new Promise((resolve, reject) => {
    const socket = connect(port, "127.0.0.1", () => {
      socket.destroy();
      resolve();
    });
    socket.on("error", reject);
  });
}

describe("ServerManager", function () {
  this.timeout(60_000);
  let root: string;
  let log: string[];
  const managers: ServerManager[] = [];

  beforeEach(() => {
    root = mkdtempSync(join(tmpdir(), "winforms-nt-vscode-unit-"));
    log = [];
  });

  afterEach(async () => {
    for (const manager of managers.splice(0)) {
      const running = manager.running();
      await manager.dispose();
      await until(() => running.every(exited), "the stand-ins ended");
    }

    rmSync(root, { recursive: true, force: true, maxRetries: 40, retryDelay: 100 });
  });

  /** A project file whose stand-in server behaves as the mode says (the folder's name). */
  function project(mode: string): string {
    mkdirSync(join(root, mode), { recursive: true });
    const file = join(root, mode, "App.csproj");
    writeFileSync(file, "<Project />");
    return file;
  }

  function manager(mcp = false, configuration = "Debug", dll = standIn, startTimeout = 60): ServerManager {
    const created = new ServerManager(() => dll, (line) => log.push(line), () => mcp, () => configuration, process.execPath, () => startTimeout);
    managers.push(created);
    return created;
  }

  /** The starts the project's stand-ins recorded. */
  function starts(projectFile: string): Start[] {
    return readdirSync(dirname(projectFile))
      .filter((name) => /^start-\d+\.json$/.test(name))
      .map((name) => JSON.parse(readFileSync(join(dirname(projectFile), name), "utf8")) as Start);
  }

  it("is given the built stand-in", () => {
    assert.ok(existsSync(standIn), `${standIn} is missing (npm run compile).`);
  });

  it("starts a project's server: the port, the token in the environment only, the arguments", async () => {
    const file = project("listen");
    const servers = manager(true, "Release");
    let changes = 0;
    servers.onDidChange(() => changes++);

    const server = await servers.get(file);

    assert.strictEqual(server.project, file);
    assert.strictEqual(server.configuration, "Release");
    assert.strictEqual(server.mcp, true);
    assert.match(server.token, /^[0-9a-f]{48}$/);
    // The port is the one the stand-in listens on.
    await connects(server.port);
    assert.deepStrictEqual(servers.running(), [server]);
    assert.strictEqual(changes, 1);

    await until(() => starts(file).length === 1, "the stand-in's record");
    const start = starts(file)[0]!;
    assert.strictEqual(start.pid, server.process.pid);
    assert.strictEqual(start.token, server.token);
    assert.ok(!start.args.some((a) => a.includes(server.token)), "the token is not on the command line");
    assert.deepStrictEqual(start.args, ["--host", "vscode", "--port", "0", "--project", file, "--configuration", "Release", "--parent-pid", String(process.pid), "--mcp"]);
    assert.strictEqual(tokenVariable, "WINFORMS_NT_DESIGNER_TOKEN");
    // The server's later stdout and its stderr go to the log.
    await until(() => log.includes("stand-in stdout line") && log.includes("stand-in stderr line"), "the stand-in's lines in the log");
    // The start's time is logged: from the process's start to the port line.
    const started = log.filter((line) => line.startsWith("The designer server for App.csproj started in "));
    assert.strictEqual(started.length, 1);
    assert.match(started[0]!, new RegExp(`^The designer server for App\\.csproj started in \\d+ ms \\(port ${server.port}, Release\\)\\.$`));
    assert.deepStrictEqual(server.options, { dll: standIn, configuration: "Release", mcp: true, logLevel: "information", logFile: null });
  });

  it("passes the log level and the log file when they are set", async () => {
    const file = project("listen");
    const logFile = join(root, "designer log.txt");
    const servers = new ServerManager(() => standIn, (line) => log.push(line), undefined, undefined, process.execPath, undefined, () => ({ logLevel: "debug", logFile }));
    managers.push(servers);

    const server = await servers.get(file);

    await until(() => starts(file).length === 1, "the stand-in's record");
    assert.deepStrictEqual(starts(file)[0]!.args.slice(6), ["--configuration", "Debug", "--parent-pid", String(process.pid), "--log-level", "debug", "--log", logFile]);
    assert.deepStrictEqual(server.options, { dll: standIn, configuration: "Debug", mcp: false, logLevel: "debug", logFile });
    assert.ok(log.some((line) => /^The designer server for App\.csproj started in \d+ ms \(port \d+, Debug, log level debug\)\.$/.test(line)), log.join("\n"));
  });

  /** A manager whose settings the test changes. */
  function changing(): { servers: ServerManager; settings: { configuration: string; mcp: boolean; logging: Logging; startTimeout: number } } {
    const settings = { configuration: "Debug", mcp: false, logging: { logLevel: "information", logFile: null } as Logging, startTimeout: 60 };
    const servers = new ServerManager(() => standIn, (line) => log.push(line), () => settings.mcp, () => settings.configuration, process.execPath, () => settings.startTimeout, () => settings.logging);
    managers.push(servers);
    return { servers, settings };
  }

  it("restart stops the server with the process it started and starts a new one with the settings as they are", async () => {
    const file = project("listen-child");
    const { servers, settings } = changing();
    const exits: unknown[] = [];
    servers.onDidExit((server) => exits.push(server));
    const restarts: string[] = [];
    const first = await servers.get(file);
    const child = await childOf(file, first.process.pid!);
    let changes = 0;
    servers.onDidChange(() => changes++);
    // The designers are told once the new start is the project's: their next use is the new server.
    let next: Promise<RunningServer> | null = null;
    servers.onDidRestart((restarted) => {
      restarts.push(restarted);
      next = servers.get(restarted);
    });

    settings.configuration = "Release";
    const restarted = servers.restart(file);

    assert.deepStrictEqual(restarts, [file]);
    assert.strictEqual(next, restarted);
    assert.strictEqual(servers.get(file), restarted);
    // The old one is no longer among the running ones (the MCP list), at once.
    assert.deepStrictEqual(servers.running(), []);
    assert.strictEqual(changes, 1);
    assert.deepStrictEqual(servers.starts(), [{ project: file, options: { dll: standIn, configuration: "Release", mcp: false, logLevel: "information", logFile: null } }]);
    const second = await restarted;

    assert.notStrictEqual(second.process.pid, first.process.pid);
    assert.notStrictEqual(second.token, first.token);
    assert.strictEqual(second.configuration, "Release");
    assert.deepStrictEqual(servers.running(), [second]);
    // The new one was started after the old one had ended, with the process it had started.
    assert.ok(exited(first), "the old server ended before the new one started");
    await until(() => !alive(child), "the old server's own process ended");
    await connects(second.port);
    await until(() => starts(file).length === 2, "the second stand-in's record");
    assert.deepStrictEqual(starts(file).find((s) => s.pid === second.process.pid)!.args.slice(6, 8), ["--configuration", "Release"]);
    // A restart is not a server that stopped unexpectedly.
    assert.deepStrictEqual(exits, []);
    assert.ok(!log.some((line) => line.includes("exited unexpectedly")), log.join("\n"));
    assert.ok(log.includes("Restarting the designer server for App.csproj (its settings changed)."), log.join("\n"));
    assert.ok(log.some((line) => /^The designer server for App\.csproj was stopped( \(exit code \d+\))?\.$/.test(line)), log.join("\n"));
  });

  it("applyOptions restarts the servers whose start options changed, and no other", async () => {
    const one = project("listen");
    const two = project("crash");
    const { servers, settings } = changing();
    const restarts: string[] = [];
    servers.onDidRestart((restarted) => restarts.push(restarted));
    const first = await servers.get(one);
    const other = await servers.get(two);

    // Nothing changed; the start timeout concerns no running server.
    settings.startTimeout = 30;
    assert.deepStrictEqual(servers.applyOptions(), []);
    assert.deepStrictEqual(restarts, []);

    // The second project's server is started again with the new log level; then both servers are as wanted.
    settings.logging = { logLevel: "trace", logFile: null };
    await servers.restart(two);
    assert.deepStrictEqual(restarts.splice(0), [two]);
    assert.ok(exited(other));
    assert.deepStrictEqual(servers.applyOptions(), [one]);
    assert.deepStrictEqual(restarts, [one]);
    const second = await servers.get(one);
    assert.notStrictEqual(second, first);
    assert.strictEqual(second.options.logLevel, "trace");
    assert.deepStrictEqual(servers.applyOptions(), []);
    assert.strictEqual(servers.running().length, 2);

    // Each option that is part of a start.
    settings.mcp = true;
    assert.deepStrictEqual(servers.applyOptions().sort(), [one, two].sort());
    await Promise.all([servers.get(one), servers.get(two)]);
    settings.logging = { logLevel: "trace", logFile: join(root, "log.txt") };
    assert.deepStrictEqual(servers.applyOptions().sort(), [one, two].sort());
    const last = await Promise.all([servers.get(one), servers.get(two)]);
    assert.ok(last.every((s) => s.mcp && s.options.logFile === join(root, "log.txt")));
    assert.strictEqual(servers.running().length, 2);
  });

  it("restart during a start, and again before the new one has started: one server in the end, none left behind", async () => {
    const file = project("hang-child");
    const { servers } = changing();
    const exits: unknown[] = [];
    servers.onDidExit((server) => exits.push(server));
    const first = servers.get(file);
    first.catch(() => undefined);
    await until(() => starts(file).length === 1, "the stand-in's record");
    const hung = starts(file)[0]!.pid;
    const child = await childOf(file, hung);

    const second = servers.restart(file);
    second.catch(() => undefined);
    // Again at once: the second start has no process yet, and never gets one.
    const third = servers.restart(file);
    third.catch(() => undefined);

    assert.strictEqual(servers.get(file), third);
    // Both were replaced: nobody's error, and not logged as a server that did not start.
    await assert.rejects(first, SupersededStart);
    await assert.rejects(second, SupersededStart);
    await until(() => !alive(hung) && !alive(child), "the first stand-in and its own process ended");
    await until(() => starts(file).length === 2, "the third start's record");
    // The entry is still the third start's, whatever became of the two before it.
    assert.strictEqual(servers.get(file), third);
    assert.deepStrictEqual(servers.running(), []);
    assert.deepStrictEqual(exits, []);

    await servers.dispose();
    await assert.rejects(third);
    await until(() => starts(file).every((s) => !alive(s.pid)), "every stand-in ended");
    assert.strictEqual(starts(file).length, 2);
    assert.ok(!log.some((line) => line.includes("did not start")), log.join("\n"));
  });

  it("applyOptions does not log a start that a later change replaced", async () => {
    const file = project("hang");
    const { servers, settings } = changing();
    const first = servers.get(file);
    first.catch(() => undefined);
    await until(() => starts(file).length === 1, "the stand-in's record");

    settings.configuration = "Release";
    assert.deepStrictEqual(servers.applyOptions(), [file]);
    settings.configuration = "Debug";
    assert.deepStrictEqual(servers.applyOptions(), [file]);
    await assert.rejects(first, SupersededStart);
    await until(() => starts(file).length === 2, "the last start's record");
    await new Promise((resolve) => setTimeout(resolve, 100));

    assert.ok(!log.some((line) => line.includes("did not start")), log.join("\n"));
    assert.strictEqual(log.filter((line) => line.startsWith("Restarting the designer server for App.csproj")).length, 2);
  });

  it("the wait for a replaced server's end has a cap, and lets go of the process then", async () => {
    const child = Object.assign(new EventEmitter(), { exitCode: null as number | null, signalCode: null as NodeJS.Signals | null });

    // It exits: the wait ends then.
    let done = false;
    const exits = ended(child, 30).then(() => (done = true));
    await new Promise((resolve) => setTimeout(resolve, 30));
    assert.strictEqual(done, false);
    assert.strictEqual(child.listenerCount("exit"), 1);
    child.emit("exit", 0, null);
    await exits;
    assert.strictEqual(child.listenerCount("exit"), 0);

    // It never does: the wait ends at the cap, and no listener stays on the process.
    const started = Date.now();
    await ended(child, 0.1);
    assert.ok(Date.now() - started >= 90 && Date.now() - started < 5000);
    assert.strictEqual(child.listenerCount("exit"), 0);

    // Already gone: at once.
    child.exitCode = 1;
    await ended(child, 30);
    assert.strictEqual(child.listenerCount("exit"), 0);
  });

  it("restart without a server is a start, and after dispose it is refused", async () => {
    const file = project("listen");
    const { servers } = changing();
    const restarts: string[] = [];
    servers.onDidRestart((restarted) => restarts.push(restarted));

    const server = await servers.restart(file);

    assert.deepStrictEqual(servers.running(), [server]);
    assert.deepStrictEqual(restarts, []);
    await servers.dispose();
    await assert.rejects(servers.restart(file), /^Error: The designer servers were stopped/);
    assert.deepStrictEqual(servers.applyOptions(), []);
  });

  it("starts without --mcp and in Debug by default", async () => {
    const file = project("listen");
    const created = new ServerManager(() => standIn, (line) => log.push(line), undefined, undefined, process.execPath);
    managers.push(created);

    const server = await created.get(file);

    assert.strictEqual(server.mcp, false);
    assert.strictEqual(server.configuration, "Debug");
    await until(() => starts(file).length === 1, "the stand-in's record");
    assert.deepStrictEqual(starts(file)[0]!.args.slice(6), ["--configuration", "Debug", "--parent-pid", String(process.pid)]);
  });

  it("shares one start between two callers", async () => {
    const file = project("listen");
    const servers = manager();

    const first = servers.get(file);
    const second = servers.get(file);
    assert.strictEqual(first, second);
    const server = await first;

    assert.strictEqual(await servers.get(file), server);
    await until(() => starts(file).length === 1, "the stand-in's record");
    assert.strictEqual(servers.running().length, 1);
  });

  it("rejects when the server exits before the port, and frees the entry", async () => {
    const file = project("exit-early");
    const servers = manager();
    let changes = 0;
    servers.onDidChange(() => changes++);

    const exits: unknown[] = [];
    servers.onDidExit((server, code) => exits.push([server, code]));

    await assert.rejects(servers.get(file), /The designer server exited \(3\) before it listened\./);

    assert.deepStrictEqual(servers.running(), []);
    assert.strictEqual(changes, 0);
    // It never started: a failed start is the caller's error, not a server that stopped.
    assert.deepStrictEqual(exits, []);
    await until(() => log.includes("the stand-in fails before it listens"), "the stand-in's stderr line in the log");
    // The entry is free: the next use is a new start.
    await assert.rejects(servers.get(file), /exited \(3\)/);
    assert.strictEqual(starts(file).length, 2);
  });

  it("rejects when the server's file is missing, without a process", async () => {
    const file = project("listen");
    const missing = join(root, "missing.dll");

    await assert.rejects(manager(false, "Debug", missing).get(file), /The designer server was not found at .*missing\.dll/);

    assert.deepStrictEqual(starts(file), []);
  });

  it("forgets a server that exits later, and starts a new one on the next use", async () => {
    const file = project("crash");
    const servers = manager();
    let changes = 0;
    servers.onDidChange(() => changes++);
    const exits: [RunningServer, number | null][] = [];
    servers.onDidExit((server, code) => exits.push([server, code]));
    const first = await servers.get(file);
    assert.strictEqual(changes, 1);
    assert.deepStrictEqual(exits, []);

    writeFileSync(join(dirname(file), "crash.now"), "");
    await until(() => exited(first), "the stand-in's exit");
    await until(() => servers.running().length === 0, "the server left the running ones");

    assert.strictEqual(first.process.exitCode, 7);
    assert.strictEqual(changes, 2);
    // The project's designers are told once, with the server and its exit code, and the log says it.
    assert.strictEqual(exits.length, 1);
    assert.strictEqual(exits[0]![0], first);
    assert.strictEqual(exits[0]![1], 7);
    assert.ok(log.includes("The designer server for App.csproj exited unexpectedly (exit code 7)."), log.join("\n"));
    rmSync(join(dirname(file), "crash.now"));
    const second = await servers.get(file);
    assert.notStrictEqual(second, first);
    assert.notStrictEqual(second.process.pid, first.process.pid);
    assert.notStrictEqual(second.token, first.token);
    assert.deepStrictEqual(servers.running(), [second]);
  });

  it("dispose stops the servers", async () => {
    const one = project("listen");
    const two = project("crash");
    const servers = manager();
    const exits: unknown[] = [];
    servers.onDidExit((server) => exits.push(server));
    const running = [await servers.get(one), await servers.get(two)];
    assert.strictEqual(servers.running().length, 2);

    await servers.dispose();

    assert.deepStrictEqual(servers.running(), []);
    await until(() => running.every(exited), "both stand-ins ended");
    await assert.rejects(connects(running[0]!.port));
    // Stopped by the host: not reported as a server that stopped unexpectedly.
    assert.deepStrictEqual(exits, []);
    assert.ok(!log.some((line) => line.includes("exited unexpectedly")), log.join("\n"));
  });

  /** The pid of the process the project's stand-in started, once it has written it. */
  async function childOf(projectFile: string, standInPid: number): Promise<number> {
    const record = join(dirname(projectFile), `child-of-${standInPid}.json`);
    await until(() => existsSync(record), "the record of the stand-in's own process");
    return (JSON.parse(readFileSync(record, "utf8")) as { pid: number }).pid;
  }

  it("stops a server that does not listen within the start timeout, with the process it started", async () => {
    const file = project("hang-child");
    // Less than the least timeout: 5 seconds apply.
    const servers = manager(false, "Debug", standIn, 1);
    let changes = 0;
    servers.onDidChange(() => changes++);
    const exits: unknown[] = [];
    servers.onDidExit((server) => exits.push(server));
    const started = Date.now();
    const first = servers.get(file);
    first.catch(() => undefined);
    await until(() => starts(file).length === 1, "the stand-in's record");
    const hung = starts(file)[0]!.pid;
    const child = await childOf(file, hung);

    await assert.rejects(first, /^Error: The designer server did not start listening within 5 seconds and was stopped \(setting winformsNT\.designer\.startTimeout\)\.$/);

    const waited = Date.now() - started;
    assert.ok(waited >= 4900 && waited < 15_000, `rejected after ${waited} ms`);
    // The entry is free at once: Restart starts a new server while the hung one is still going.
    const second = servers.get(file);
    second.catch(() => undefined);
    assert.notStrictEqual(second, first);
    await until(() => !alive(hung) && !alive(child), "the hung stand-in and its own process ended");
    // The exit of the server that was stopped does not take the new start's entry.
    assert.strictEqual(servers.get(file), second);
    assert.deepStrictEqual(servers.running(), []);
    assert.strictEqual(changes, 0);
    assert.deepStrictEqual(exits, []);

    await servers.dispose();
    await assert.rejects(second);
  });

  it("dispose stops a server that is still starting, and refuses later uses", async () => {
    const file = project("hang-child");
    // The default timeout: the start ends with dispose, not with it.
    const servers = manager();
    const exits: unknown[] = [];
    servers.onDidExit((server) => exits.push(server));
    const start = servers.get(file);
    start.catch(() => undefined);
    await until(() => starts(file).length === 1, "the stand-in's record");
    const starting = starts(file)[0]!.pid;
    const startingChild = await childOf(file, starting);
    const disposed = Date.now();

    await servers.dispose();

    await assert.rejects(start, /^Error: The designer server exited \(.*\) before it listened\. See the WinForms NT Designer output channel\.$/);
    assert.ok(Date.now() - disposed < 10_000, "the start ended with dispose");
    await until(() => !alive(starting) && !alive(startingChild), "the starting stand-in and its own process ended");
    assert.deepStrictEqual(exits, []);
    // Nothing is started after dispose.
    await assert.rejects(servers.get(file), /^Error: The designer servers were stopped/);
    await assert.rejects(servers.get(project("listen")), /^Error: The designer servers were stopped/);
    assert.strictEqual(starts(file).length, 1);
    assert.deepStrictEqual(servers.running(), []);
  });

  it("says that dotnet is missing when the program is not found", async () => {
    const file = project("listen");
    const servers = new ServerManager(() => standIn, (line) => log.push(line), undefined, undefined, "winforms-nt-no-such-program");
    managers.push(servers);

    await assert.rejects(servers.get(file), /^Error: winforms-nt-no-such-program was not found \(DOTNET_ROOT, the PATH, the default installation folders\)\. The designer needs the \.NET 10 SDK: install it from https:\/\/dot\.net and restart VS Code\.$/);

    assert.deepStrictEqual(starts(file), []);
    assert.deepStrictEqual(servers.running(), []);
  });

  it("stops a server whose first line is not the server's", async () => {
    const file = project("not-json");
    const servers = manager();

    await assert.rejects(servers.get(file), SyntaxError);

    await until(() => starts(file).length === 1, "the stand-in's record");
    const pid = starts(file)[0]!.pid;
    await until(() => !alive(pid), "the stand-in ended");
    assert.deepStrictEqual(servers.running(), []);
  });

  it("dispose stops a server with the process it started", async () => {
    const file = project("listen-child");
    const servers = manager();
    const server = await servers.get(file);
    const child = await childOf(file, server.process.pid!);
    assert.ok(alive(child));

    await servers.dispose();

    await until(() => exited(server) && !alive(child), "the stand-in and its own process ended");
  });

  it("startTimeoutSeconds reads the setting: 60 by default, at least 5, at most an hour", () => {
    assert.strictEqual(startTimeoutSeconds(3600), 3600);
    assert.strictEqual(startTimeoutSeconds(3601), 3600);
    assert.strictEqual(startTimeoutSeconds(1e12), 3600);
    assert.strictEqual(startTimeoutSeconds(Number.POSITIVE_INFINITY), 60);
    assert.strictEqual(startTimeoutSeconds(undefined), 60);
    assert.strictEqual(startTimeoutSeconds("30"), 60);
    assert.strictEqual(startTimeoutSeconds(Number.NaN), 60);
    assert.strictEqual(startTimeoutSeconds(120), 120);
    assert.strictEqual(startTimeoutSeconds(5), 5);
    assert.strictEqual(startTimeoutSeconds(4.9), 5);
    assert.strictEqual(startTimeoutSeconds(0), 5);
    assert.strictEqual(startTimeoutSeconds(-1), 5);
  });
});
