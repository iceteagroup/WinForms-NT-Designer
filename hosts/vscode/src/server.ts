// The designer servers (Phase 10): one per project, started on first use with --host vscode and stopped with the
// extension. The session token is ours (passed in the environment); the port comes from the server's first stdout line.
// A start has a timeout, and a server that exits without being stopped is reported (as in Visual Studio).
// A server is started with the options of options.ts and restarted when they change.
import { spawn, type ChildProcess } from "node:child_process";
import { randomBytes } from "node:crypto";
import { existsSync, readdirSync, readFileSync, statSync } from "node:fs";
import { basename, dirname, join, parse } from "node:path";
import { createInterface } from "node:readline";
import { defaultLogging, restartPlan, startArguments, startedText, type Logging, type StartOptions } from "./options";
import { designerFileOf, isSourceFile, sourceExtension } from "./paths";

export const tokenVariable = "WINFORMS_NT_DESIGNER_TOKEN";

export interface RunningServer {
  readonly project: string;
  readonly port: number;
  readonly token: string;
  readonly process: ChildProcess;
  /** Started with --mcp (winformsNT.designer.mcp was on). */
  readonly mcp: boolean;
  /** The configuration it builds the project in (winformsNT.designer.configuration when it started). */
  readonly configuration: string;
  /** Everything it was started with: a change of the settings restarts a server whose options are no longer wanted. */
  readonly options: StartOptions;
}

/** The nearest .csproj or .vbproj at or above the file's folder, or null. */
export function findProject(file: string): string | null {
  for (let folder = dirname(file); ; folder = dirname(folder)) {
    const files = readdirSync(folder);
    const project = files.find((f) => f.toLowerCase().endsWith(".csproj")) ?? files.find((f) => f.toLowerCase().endsWith(".vbproj"));
    if (project) {
      return join(folder, project);
    }

    if (folder === parse(folder).root) {
      return null;
    }
  }
}

/**
 * Whether a C# file is a class the designer opens: its .Designer.cs part exists (in any spelling); else it
 * declares InitializeComponent (a part named otherwise, a form kept in one file), or a class whose base type is a form,
 * a user control or a control as the source names it (a class its constructor builds). The server decides; this only
 * says which files are offered.
 */
export function isDesignable(file: string): boolean {
  if (!isSourceFile(file)) {
    return false;
  }

  const designer = designerFileOf(file);
  if (existsSync(designer) || besideInAnyCase(designer)) {
    return true;
  }

  try {
    const text = readFileSync(file, "utf8");
    // A VB form is designed from its InitializeComponent, in its .Designer.vb or another part.
    return sourceExtension(file) === ".vb" ? /\bSub\s+InitializeComponent\s*\(\s*\)/i.test(text) : designableText(text);
  } catch {
    return false;
  }
}

const projectKinds = new Map<string, { stamp: number; winFormsNT: boolean }>();

/**
 * Whether a project is a winforms-nt project: it references winforms-nt (a package or project named
 * WinFormsNT, the ReferencesWinFormsNT switch, or the restored assets name it) and is not a stock Windows Forms
 * project (UseWindowsForms). Read again when the project or its assets change.
 */
export function isWinFormsNTProject(project: string): boolean {
  const assets = join(dirname(project), "obj", "project.assets.json");
  const stampOf = (f: string) => {
    try {
      return statSync(f).mtimeMs;
    } catch {
      return 0;
    }
  };
  const stamp = Math.max(stampOf(project), stampOf(assets));
  const cached = projectKinds.get(project);
  if (cached && cached.stamp === stamp) {
    return cached.winFormsNT;
  }

  let winFormsNT = false;
  try {
    const text = readFileSync(project, "utf8");
    if (!/<UseWindowsForms>\s*true\s*<\/UseWindowsForms>/i.test(text)) {
      winFormsNT = /Include="[^"]*(WinFormsNT(\.csproj)?|IceTeaGroup\.WinForms-NT)"/i.test(text) || /<ReferencesWinFormsNT>\s*true\s*<\/ReferencesWinFormsNT>/i.test(text) || /Sdk="[^"]*WinForms-?NT/i.test(text)
        || (existsSync(assets) && /"(winformsnt|iceteagroup\.winforms-nt)\//.test(readFileSync(assets, "utf8").toLowerCase()));
    }
  } catch {
    winFormsNT = false;
  }

  projectKinds.set(project, { stamp, winFormsNT });
  return winFormsNT;
}

/** Whether a C# file is a designable class of a winforms-nt project: what the extension offers to design. */
export function isWinFormsNTForm(file: string): boolean {
  if (!isDesignable(file)) {
    return false;
  }

  const project = findProject(file);
  return project !== null && isWinFormsNTProject(project);
}

/** Whether the folder has the file under another spelling (Form1.designer.cs on a file system that minds the case). */
function besideInAnyCase(file: string): boolean {
  try {
    const name = basename(file).toLowerCase();
    return readdirSync(dirname(file)).some((f) => f.toLowerCase() === name);
  } catch {
    return false;
  }
}

/**
 * The dotnet executable the servers run on, as Visual Studio finds it: DOTNET_ROOT's, then the first
 * on the PATH, then the default installation folders (an IDE started from the Dock, a desktop menu or a shortcut may
 * lack the PATH a terminal has): %ProgramFiles%\dotnet; /usr/local/share/dotnet and Homebrew's on macOS;
 * /usr/share/dotnet, /usr/lib/dotnet, /snap/dotnet/current on Linux; ~/.dotnet (dotnet-install's) everywhere. Null when
 * there is none.
 */
export function findDotNet(env: NodeJS.ProcessEnv = process.env, platform: NodeJS.Platform = process.platform, exists: (file: string) => boolean = existsSync): string | null {
  const windows = platform === "win32";
  const home = env.HOME ?? env.USERPROFILE;
  const folders = [
    env.DOTNET_ROOT,
    ...(env.PATH ?? env.Path ?? "").split(windows ? ";" : ":"),
    ...(windows ? [env.ProgramFiles ? join(env.ProgramFiles, "dotnet") : undefined]
      : platform === "darwin" ? ["/usr/local/share/dotnet", "/opt/homebrew/share/dotnet", "/opt/homebrew/opt/dotnet/libexec"]
      : ["/usr/share/dotnet", "/usr/lib/dotnet", "/usr/lib64/dotnet", "/snap/dotnet/current"]),
    home ? join(home, ".dotnet") : undefined,
  ];
  for (const folder of folders) {
    const trimmed = folder?.trim().replace(/^"|"$/g, "");
    if (trimmed) {
      const candidate = join(trimmed, windows ? "dotnet.exe" : "dotnet");
      if (exists(candidate)) {
        return candidate;
      }
    }
  }

  return null;
}

/** Whether a C# source declares InitializeComponent, or a class deriving from a ...Form, ...UserControl or ...Control. */
export function designableText(text: string): boolean {
  if (/\bvoid\s+InitializeComponent\s*\(\s*\)/.test(text)) {
    return true;
  }

  const base = /\bclass\s+\w+(?:\s*<[^>]*>)?\s*:\s*(?:global::)?([\w.]+)/.exec(text)?.[1]?.split(".").pop() ?? "";
  return base.endsWith("Form") || base.endsWith("UserControl") || base.endsWith("Control");
}

/** Reads the server's first stdout line ({"port": n, "url": "..."}). */
export function parseListening(line: string): number {
  const port = (JSON.parse(line) as { port?: unknown }).port;
  if (typeof port !== "number" || !Number.isInteger(port) || port <= 0) {
    throw new Error(`The designer server printed no port: ${line}`);
  }

  return port;
}

/**
 * The setting winformsNT.designer.startTimeout as seconds: 60 when it is not a number, at least 5 and at most an hour
 * (a timer of more than 2^31 - 1 milliseconds would fire at once).
 */
export function startTimeoutSeconds(value: unknown): number {
  return typeof value === "number" && Number.isFinite(value) ? Math.min(3600, Math.max(5, value)) : 60;
}

/**
 * Stops a process with the processes it started (a server's `dotnet build` would otherwise keep the project's obj
 * folder locked): taskkill /T on Windows, the process group elsewhere (the servers are started detached there, so each
 * leads its own group).
 */
export function killTree(child: ChildProcess): void {
  const pid = child.pid;
  if (pid === undefined || child.exitCode !== null || child.signalCode !== null) {
    return;
  }

  if (process.platform === "win32") {
    const taskkill = spawn("taskkill", ["/T", "/F", "/PID", String(pid)], { stdio: "ignore", windowsHide: true });
    // taskkill gets five seconds, as in Visual Studio; then, or when it fails, the process alone is ended.
    const alone = (): void => {
      clearTimeout(waited);
      if (child.exitCode === null && child.signalCode === null) {
        child.kill();
      }
    };
    const waited = setTimeout(alone, 5000);
    waited.unref();
    taskkill.on("error", alone);
    taskkill.on("exit", alone);
    return;
  }

  try {
    process.kill(-pid, "SIGKILL");
  } catch {
    child.kill("SIGKILL");
  }
}

/** One start of a project's server: its process, and what became of it. */
interface Start {
  readonly project: string;
  /** What it is started with, read when the start is asked for. */
  readonly options: StartOptions;
  promise: Promise<RunningServer>;
  child: ChildProcess | null;
  /** Set once it listens. */
  server: RunningServer | null;
  /** The manager stopped it (dispose, restart): its exit is expected. */
  stopped: boolean;
  /** Stopped by a restart: another start is the project's, and this one fails as superseded. */
  replaced: boolean;
  /** The end of the server it replaces (restart), which its process waits for; null for a first start. */
  before: Promise<void> | null;
}

/**
 * What a start that a restart replaced fails with: nobody's error (the new start is the project's), so it is not
 * shown or logged as a server that did not start.
 */
export class SupersededStart extends Error {
  constructor() {
    super("The designer server was restarted before it had started.");
    this.name = "SupersededStart";
  }
}

/** How long a restart waits for the server it replaces to end (taskkill has five seconds, then the process alone is ended). */
const replacedExitSeconds = 10;

/**
 * Resolves when the process has exited, and after <c>seconds</c> when it has not by then (the wait then lets go of
 * the process: no listener stays, and the timer never keeps Node running).
 */
export function ended(
  child: { readonly exitCode: number | null; readonly signalCode: NodeJS.Signals | null; once(event: "exit", listener: () => void): unknown; removeListener(event: "exit", listener: () => void): unknown },
  seconds: number,
): Promise<void> {
  return new Promise<void>((resolve) => {
    if (child.exitCode !== null || child.signalCode !== null) {
      resolve();
      return;
    }

    const exited = (): void => {
      clearTimeout(waited);
      resolve();
    };
    const waited = setTimeout(() => {
      child.removeListener("exit", exited);
      resolve();
    }, seconds * 1000);
    waited.unref();
    child.once("exit", exited);
  });
}

export class ServerManager {
  private readonly servers = new Map<string, Start>();
  private readonly started = new Map<string, RunningServer>();
  /** Every start whose process has not exited, also the ones that failed and were replaced. */
  private readonly processes = new Set<Start>();
  private readonly listeners = new Set<() => void>();
  private readonly exitListeners = new Set<(server: RunningServer, exitCode: number | null) => void>();
  private readonly restartListeners = new Set<(project: string) => void>();

  constructor(
    private readonly serverDll: () => string,
    private readonly log: (line: string) => void,
    private readonly mcp: () => boolean = () => false,
    private readonly configuration: () => string = () => "Debug",
    /** The program the servers are started with (the unit tests start a stand-in with Node in its place). */
    private readonly command: string = findDotNet() ?? "dotnet",
    /** The setting winformsNT.designer.startTimeout as it is, read at each start (startTimeoutSeconds reads it). */
    private readonly startTimeout: () => unknown = () => 60,
    /** The log level and file of a start (the settings logLevel and logFile, already checked: options.ts). */
    private readonly logging: () => Logging = () => defaultLogging,
    /** Whether the servers run on the user's desktop: editor dialogs as windows of the system. */
    private readonly nativeDialogs: () => boolean = () => false,
  ) {}

  /** dispose was called: nothing is started any more. */
  private disposed = false;

  /** The servers that listen now. */
  running(): RunningServer[] {
    return [...this.started.values()];
  }

  /** Called when a server starts or stops (the MCP provider's list changes). */
  onDidChange(listener: () => void): { dispose(): void } {
    this.listeners.add(listener);
    return { dispose: () => this.listeners.delete(listener) };
  }

  /**
   * Called when a server that had started exits without being stopped (it crashed, or was killed), with its exit code
   * when it has one: the project's designers show it and offer Restart; the next use of the project starts a new server.
   */
  onDidExit(listener: (server: RunningServer, exitCode: number | null) => void): { dispose(): void } {
    this.exitListeners.add(listener);
    return { dispose: () => this.exitListeners.delete(listener) };
  }

  /**
   * Called when a project's server was stopped to be started again (restart), once the new start is the project's:
   * the project's designers leave the old server's page and wait for the new one.
   */
  onDidRestart(listener: (project: string) => void): { dispose(): void } {
    this.restartListeners.add(listener);
    return { dispose: () => this.restartListeners.delete(listener) };
  }

  /** What a server started now is started with: the settings as they are. */
  wanted(): StartOptions {
    return { dll: this.serverDll(), configuration: this.configuration(), mcp: this.mcp(), ...this.logging() };
  }

  /** The start options of each project's server, running or still starting. */
  starts(): { project: string; options: StartOptions }[] {
    return [...this.servers.values()].map((start) => ({ project: start.project, options: start.options }));
  }

  private changed(): void {
    for (const listener of this.listeners) {
      listener();
    }
  }

  /** The server of a project, started on first use. */
  get(project: string): Promise<RunningServer> {
    if (this.disposed) {
      return Promise.reject(new Error("The designer servers were stopped (the extension is being deactivated)."));
    }

    let start = this.servers.get(project);
    if (!start) {
      start = this.create(project, null);
    }

    return start.promise;
  }

  /**
   * A new start of the project's server, which takes the project's entry. A first start is launched at once (its
   * process exists when get returns); a restart's once <c>before</c>, the end of the server it replaces, is over.
   */
  private create(project: string, before: Promise<void> | null): Start {
    const created: Start = { project, options: this.wanted(), promise: undefined!, child: null, server: null, stopped: false, replaced: false, before };
    created.promise = before === null ? this.launch(created) : before.then(() => this.launch(created));
    this.servers.set(project, created);
    created.promise.catch(() => this.forget(created));
    return created;
  }

  /**
   * Stops the project's server, running or still starting, with the processes it started, and starts a new one with
   * the settings as they are now, once the old one has ended (it may hold the project's obj folder). Its exit is
   * expected: onDidExit is not raised, onDidRestart is. The form's unsaved changes are in VS Code's documents and go
   * to the new server when a page is ready. Without a server of the project this is get.
   */
  restart(project: string): Promise<RunningServer> {
    const old = this.servers.get(project);
    if (this.disposed || !old) {
      return this.get(project);
    }

    old.stopped = true;
    old.replaced = true;
    this.servers.delete(project);
    if (old.server && this.started.get(project) === old.server) {
      this.started.delete(project);
      this.changed();
    }

    this.log(`Restarting the designer server for ${basename(project)} (its settings changed).`);
    const child = old.child;
    // A start that had not launched yet (a restart of a restart) never does; the new one waits for what it waited for.
    const before = child && this.processes.has(old) ? ended(child, replacedExitSeconds) : (old.before ?? Promise.resolve());
    if (child) {
      killTree(child);
    }

    const created = this.create(project, before);
    for (const listener of [...this.restartListeners]) {
      listener(project);
    }

    return created.promise;
  }

  /**
   * Restarts every server whose start options are no longer the wanted ones (the settings changed); returns their
   * projects. Servers the change does not concern keep running.
   */
  applyOptions(): string[] {
    if (this.disposed) {
      return [];
    }

    const projects = restartPlan(this.starts(), this.wanted());
    for (const project of projects) {
      this.restart(project).catch((error: unknown) => {
        // Replaced by a later restart: that one's result is the project's.
        if (!(error instanceof SupersededStart)) {
          this.log(`The designer server of ${basename(project)} did not start again: ${String(error)}`);
        }
      });
    }

    return projects;
  }

  /** Frees a start's entries, unless a later start of the project has taken them. */
  private forget(start: Start): void {
    if (this.servers.get(start.project) === start) {
      this.servers.delete(start.project);
    }

    if (start.server && this.started.get(start.project) === start.server) {
      this.started.delete(start.project);
      this.changed();
    }
  }

  private launch(start: Start): Promise<RunningServer> {
    const project = start.project;
    if (this.disposed) {
      return Promise.reject(new Error("The designer servers were stopped (the extension is being deactivated)."));
    }

    if (start.stopped) {
      // Restarted again before its process was started.
      return Promise.reject(new SupersededStart());
    }

    const { dll, mcp, configuration } = start.options;
    if (!existsSync(dll)) {
      return Promise.reject(new Error(`The designer server was not found at ${dll} (setting winformsNT.designer.serverPath).`));
    }

    const token = randomBytes(24).toString("hex");
    const spawned = performance.now();
    const child = spawn(this.command, startArguments(start.options, project, process.pid, this.nativeDialogs()), {
      env: { ...process.env, [tokenVariable]: token },
      stdio: ["ignore", "pipe", "pipe"],
      // Its own process group where there are groups: killTree stops the group. (On Windows it would get a console.)
      detached: process.platform !== "win32",
    });
    start.child = child;
    this.processes.add(start);
    // The server's log goes to the output channel (it never logs file contents at default levels).
    createInterface({ input: child.stderr! }).on("line", (line) => this.log(line));
    return new Promise<RunningServer>((resolve, reject) => {
      let settled = false;
      // The server prints its port as soon as it listens, before it builds the project; one that does not within the
      // timeout is stopped.
      const seconds = startTimeoutSeconds(this.startTimeout());
      const timer = setTimeout(
        () => fail(new Error(`The designer server did not start listening within ${seconds} seconds and was stopped (setting winformsNT.designer.startTimeout).`)),
        seconds * 1000,
      );
      // A server that did not start as expected is not used: it is stopped, with the processes it started, rather
      // than left running unseen.
      const fail = (error: unknown): void => {
        if (!settled) {
          settled = true;
          clearTimeout(timer);
          killTree(child);
          reject(error);
        }
      };
      const lines = createInterface({ input: child.stdout! });
      let first = true;
      lines.on("line", (line) => {
        if (!first) {
          this.log(line);
          return;
        }

        first = false;
        if (settled) {
          return;
        }

        try {
          const server = { project, port: parseListening(line), token, process: child, mcp, configuration, options: start.options };
          settled = true;
          clearTimeout(timer);
          if (start.stopped) {
            // Restarted while it started: it is being stopped, and is nobody's server.
            reject(new SupersededStart());
            return;
          }

          start.server = server;
          this.started.set(project, server);
          // The start's time, for the log (the process's start to the port line; the project is built afterwards).
          this.log(startedText(basename(project), performance.now() - spawned, server.port, start.options));
          this.changed();
          resolve(server);
        } catch (error) {
          fail(error);
        }
      });
      child.on("error", (error: NodeJS.ErrnoException) => {
        if (child.pid === undefined) {
          // It never started: there is no exit to wait for.
          this.processes.delete(start);
        }

        fail(
          error.code === "ENOENT"
            ? new Error(`${this.command} was not found (DOTNET_ROOT, the PATH, the default installation folders). The designer needs the .NET 10 SDK: install it from https://dot.net and restart VS Code.`)
            : error,
        );
      });
      child.on("exit", (code) => {
        clearTimeout(timer);
        this.processes.delete(start);
        this.forget(start);
        if (!settled) {
          settled = true;
          reject(start.replaced ? new SupersededStart() : new Error(`The designer server exited (${code ?? "?"}) before it listened. See the WinForms NT Designer output channel.`));
        } else if (start.server && !start.stopped) {
          // Started, then gone without dispose: the designers of the project are told.
          this.log(`The designer server for ${basename(project)} exited unexpectedly${code !== null ? ` (exit code ${code})` : ""}.`);
          for (const listener of [...this.exitListeners]) {
            listener(start.server, code);
          }
        } else if (start.server && !this.disposed) {
          // Stopped to be restarted: its end, with the code, for the log.
          this.log(`The designer server for ${basename(project)} was stopped${code !== null ? ` (exit code ${code})` : ""}.`);
        }
      });
    });
  }

  /** Stops every server with the processes it started, also those still starting; later uses are refused. */
  async dispose(): Promise<void> {
    this.disposed = true;
    for (const start of this.processes) {
      start.stopped = true;
      if (start.child) {
        killTree(start.child);
      }
    }

    this.servers.clear();
    this.started.clear();
  }
}
