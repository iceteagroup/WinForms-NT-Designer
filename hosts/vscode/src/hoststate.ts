// What a designer page is told of VS Code's state: its designer options, whether a debug session runs
// (the designers are read-only meanwhile) and whether a build task runs (the server holds its reload until the end).
// A page is sent all of it when it is ready: a page that starts, or starts again after a restart of its server, knows
// nothing of it, and neither does a new server. Between two "ready" only changes are sent. This module must not
// import "vscode".
import { fromHost } from "./messages";
import type { DesignerSettings } from "./options";

/** VS Code's state as the designers need it, read when a page is ready. */
export interface HostState {
  /** The designer options (the settings gridSize, snapToGrid and modernCode). */
  readonly settings: DesignerSettings;
  /** A debug session runs. */
  readonly debugging: boolean;
  /** A build task runs. */
  readonly building: boolean;
}

/** Why every designer is read-only while a debug session runs. */
export const debuggingReason = "Read-only while debugging.";

/**
 * What a page is told of its document being read-only: while a debug session runs, for that; else when VS Code
 * refused the designer's last change, with what was refused (editgate.ts); else that it is editable.
 */
export function readOnlyMessage(debugging: boolean, refused: string | null): ReturnType<typeof fromHost.readOnly> {
  return debugging ? fromHost.readOnly(true, debuggingReason) : refused !== null ? fromHost.readOnly(true, refused) : fromHost.readOnly(false);
}

/**
 * The messages a page gets when it is ready, after the form's unsaved documents: the settings, readOnly when the
 * document is read-only for VS Code, and buildState when a build runs.
 */
export function readyMessages(state: HostState, refused: string | null = null): unknown[] {
  return [
    fromHost.settings(state.settings),
    ...(state.debugging || refused !== null ? [readOnlyMessage(state.debugging, refused)] : []),
    ...(state.building ? [fromHost.buildState(true)] : []),
  ];
}

/**
 * The things of one kind that run now (debug sessions, build tasks): add and delete say whether the state they stand
 * for changed (none to some, some to none), which is when the designers are told. With a cap, one that has not ended
 * after that long is dropped as if it had (a task whose end VS Code never tells must not hold the state for good);
 * <c>expired</c> is called when that changes the state.
 */
export class Running<T> {
  private readonly items = new Map<T, ReturnType<typeof setTimeout> | null>();

  constructor(
    private readonly capMilliseconds: number | null = null,
    private readonly expired: () => void = () => undefined,
  ) {}

  /** Whether any runs. */
  get any(): boolean {
    return this.items.size > 0;
  }

  /** One started; true when it is the first (told twice, it counts once, from its first start). */
  add(item: T): boolean {
    const first = this.items.size === 0;
    if (!this.items.has(item)) {
      let timer: ReturnType<typeof setTimeout> | null = null;
      if (this.capMilliseconds !== null) {
        timer = setTimeout(() => {
          if (this.delete(item)) {
            this.expired();
          }
        }, this.capMilliseconds);
        timer.unref();
      }

      this.items.set(item, timer);
    }

    return first;
  }

  /** One ended; true when it was the last. One that was never added (or was dropped at the cap) changes nothing. */
  delete(item: T): boolean {
    const timer = this.items.get(item);
    if (timer === undefined) {
      return false;
    }

    if (timer !== null) {
      clearTimeout(timer);
    }

    this.items.delete(item);
    return this.items.size === 0;
  }

  /** Forgets all of them without telling (the extension is deactivated). */
  dispose(): void {
    for (const item of [...this.items.keys()]) {
      this.delete(item);
    }
  }
}

/**
 * How long a build task may run before the designers stop waiting for its end: the server's own limit for a build
 * state that is never ended (ProjectBuilder.BuildTimeout).
 */
export const buildCapMilliseconds = 10 * 60 * 1000;

/** The debugger types of .NET programs: the C# extensions' (coreclr, clr, dotnet) and Mono's. */
export const dotNetDebugTypes: readonly string[] = ["coreclr", "clr", "dotnet", "mono"];

/** A debug session, as much as says what it debugs. */
export interface DebugSessionShape {
  readonly type: string;
  readonly parentSession?: DebugSessionShape | undefined;
}

/**
 * Whether a debug session is of a .NET program, which is when the designers are read-only: its type, or the type of
 * a session it is a child of (a child session of a .NET session is one too, whatever it calls itself). A session of
 * another debugger (a script, a browser) changes nothing in the designed project.
 */
export function isDotNetDebugSession(session: DebugSessionShape): boolean {
  for (let s: DebugSessionShape | undefined = session, depth = 0; s !== undefined && depth < 32; s = s.parentSession, depth++) {
    if (dotNetDebugTypes.includes(s.type.toLowerCase())) {
      return true;
    }
  }

  return false;
}

/** A task of VS Code, as much as says whether it is a build with an end. */
export interface TaskInfo {
  /** The id of its group ("build", "test", ...), when it has one. */
  readonly group?: string | undefined;
  /** A task that keeps running (a watcher): its end is not a build's. */
  readonly background: boolean;
  /** The type of its definition ("dotnet", "process", "shell", ...). */
  readonly type: string;
  /** The definition's task, of a "dotnet" task ("build", "clean", "watch"). */
  readonly task?: unknown;
  /** A process task: its program and arguments. */
  readonly program?: string | undefined;
  readonly args?: readonly string[] | undefined;
  /** A shell task: its command line (a command given with its arguments apart is joined). */
  readonly commandLine?: string | undefined;
}

/** A vscode.Task, as much of it as taskInfo reads (the tests give tasks.json shapes). */
export interface TaskShape {
  readonly group?: { readonly id: string } | undefined;
  readonly isBackground: boolean;
  readonly definition: { readonly type: string; readonly [name: string]: unknown };
  /** A ProcessExecution (process, args), a ShellExecution (commandLine, or command and args) or a CustomExecution. */
  readonly execution?: unknown;
}

/** A task as isBuildTask reads it. */
export function taskInfo(task: TaskShape): TaskInfo {
  const text = (value: unknown): string => (typeof value === "string" ? value : typeof value === "object" && value !== null && typeof (value as { value?: unknown }).value === "string" ? (value as { value: string }).value : "");
  const execution = (typeof task.execution === "object" && task.execution !== null ? task.execution : {}) as { process?: unknown; args?: unknown; commandLine?: unknown; command?: unknown };
  const args = Array.isArray(execution.args) ? execution.args.map(text) : [];
  const base = { group: task.group?.id, background: task.isBackground, type: task.definition.type, task: task.definition["task"] };
  if (typeof execution.process === "string") {
    return { ...base, program: execution.process, args };
  }

  if (typeof execution.commandLine === "string") {
    return { ...base, commandLine: execution.commandLine };
  }

  // A shell command with its arguments apart: one line. A command that is the program's path with a space in it is
  // quoted, so that it stays one word; any other is the shell's text as it is ("cd src && dotnet build").
  const command = text(execution.command);
  const program = /\s/.test(command) && (isDotNet(command) || isMsBuild(command)) ? `"${command}"` : command;
  return command.length > 0 ? { ...base, commandLine: [program, ...args].join(" ") } : base;
}

const isDotNet = (program: string): boolean => /(^|[\\/])dotnet(\.exe)?$/i.test(program);
const isMsBuild = (program: string): boolean => /(^|[\\/])msbuild(\.exe)?$/i.test(program);
const isDotNetBuild = (argument: string | undefined): boolean => /^(build|msbuild|publish|pack)$/i.test(argument ?? "");

/**
 * Whether a task is a build of the project's outputs: a task of the build group, the C# extensions' "dotnet" build
 * task, or a process or shell task that runs msbuild, or dotnet build, msbuild, publish or pack (the "build" task
 * those extensions write into tasks.json has no group). A shell line is read command by command ("cd src && dotnet
 * build"). Never a background task; dotnet run, watch and test are no builds with an end the designer waits for.
 */
export function isBuildTask(task: TaskInfo): boolean {
  if (task.background) {
    return false;
  }

  if (task.group === "build") {
    return true;
  }

  if (task.type === "dotnet") {
    return typeof task.task === "string" && /^(re)?build\b/i.test(task.task.trim());
  }

  if (task.program !== undefined) {
    const program = task.program.trim();
    return isMsBuild(program) || (isDotNet(program) && isDotNetBuild(task.args?.[0]));
  }

  // The shell's commands, each with its program (quoted when it has spaces) and first argument.
  return (task.commandLine ?? "").split(/&&|\|\||[;|&\r\n]/).some((command) => {
    const words = /^\s*(?:"([^"]*)"|'([^']*)'|(\S+))(?:\s+(\S+))?/.exec(command);
    const program = words?.[1] ?? words?.[2] ?? words?.[3] ?? "";
    return isMsBuild(program) || (isDotNet(program) && isDotNetBuild(words?.[4]));
  });
}
