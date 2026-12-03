// The servers of one IDE project, one per .csproj: the starts in flight are shared, so two designers of a
// project wait for one server and fail together, and one project's start does not hold another's. Nothing is started
// after dispose. A change of the start options restarts the servers it concerns. No IntelliJ platform: the
// tests drive it with ServerLauncher and the stand-in.
package com.winformsnt.designer

import java.io.File
import java.util.concurrent.CompletableFuture
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.ExecutionException

/**
 * [wanted] gives the options a server is started with now (the settings as they are); [exited] hears of a server that
 * had started and exited without being stopped; [restarting] of a project whose server, running or still starting, was
 * stopped because its start options are no longer the wanted ones (with what changed); [start] starts a server (the
 * launcher, by default). [stopWaitMilliseconds]: how long a project's next start waits for the end of the server
 * stopped before it and of the processes that one had started (a build still running would hold the project's obj
 * folder under the new server).
 */
class ServerPool(
    private val launcher: ServerLauncher,
    private val wanted: () -> StartOptions,
    private val exited: (RunningServer, Int) -> Unit = { _, _ -> },
    private val restarting: (csproj: File, reason: String) -> Unit = { _, _ -> },
    private val log: (String) -> Unit = {},
    private val stopWaitMilliseconds: Long = 10_000,
    private val start: (csproj: File, options: StartOptions, onExit: (RunningServer, Int) -> Unit, created: (Process) -> Unit) -> RunningServer =
        { csproj, options, onExit, created -> launcher.start(options, csproj, onExit, created) },
) {
    /** A project's server or its start in flight, with what it was started with. */
    private class Entry(val csproj: File, val options: StartOptions) {
        val server = CompletableFuture<RunningServer>()

        /** The start's process, once there is one. */
        @Volatile
        var process: Process? = null

        /** Why the server was stopped to start again; null: it was not. */
        @Volatile
        var superseded: String? = null
    }

    /** A project's server, or its start in flight; a failed start and a server that exited are taken out. */
    private val servers = ConcurrentHashMap<String, Entry>()

    /** What a restart stopped, per project: its next start waits for their end. */
    private val ending = ConcurrentHashMap<String, List<ProcessHandle>>()

    @Volatile
    private var disposed = false

    /**
     * The server of a .csproj, started on first use, and again after the last one stopped (blocks until it listens:
     * call off the UI thread). Callers that arrive while it starts wait for the same start and get its failure; when
     * the start was replaced by a restart, that is a [SupersededStart].
     */
    fun get(csproj: File): RunningServer {
        while (true) {
            check(!disposed) { STOPPED }
            val mine = Entry(csproj, wanted())
            val existing = servers.putIfAbsent(csproj.path, mine)
            if (existing != null) {
                if (existing.superseded != null) {
                    // Being restarted: not this one, the next.
                    servers.remove(csproj.path, existing)
                    continue
                }

                val server = try {
                    existing.server.get()
                } catch (e: ExecutionException) {
                    throw e.cause ?: e
                }
                if (server.process.isAlive && existing.superseded == null) return server
                // It exited and its exit has not been told yet, or it was stopped to start again: a new start.
                servers.remove(csproj.path, existing)
                continue
            }

            // The settings may have changed between their reading and the entry's place in the map, where a change
            // would have found it: a start with stale options is not begun. Its waiters start again.
            val now = wanted()
            if (!Options.sameStart(mine.options, now)) {
                val reason = Options.restartReason(mine.options, now)
                mine.superseded = reason
                servers.remove(csproj.path, mine)
                mine.server.completeExceptionally(SupersededStart(reason))
                continue
            }

            try {
                // The server a restart stopped, and its build, are gone before the new one builds. What was stopped
                // stays noted until the wait is over: a start that is replaced meanwhile leaves it to the next one.
                while (true) {
                    val stopped = ending[csproj.path] ?: break
                    if (!ServerLauncher.awaitEnd(stopped, stopWaitMilliseconds)) {
                        log("The designer server for ${csproj.name} that was stopped, or a process it had started, had not ended after ${stopWaitMilliseconds / 1000} seconds: the new server starts all the same.")
                    }

                    mine.superseded?.let { throw SupersededStart(it) }
                    if (ending.remove(csproj.path, stopped)) break
                }

                val server = start(csproj, mine.options, { stopped, code ->
                    servers.remove(csproj.path, mine)
                    exited(stopped, code)
                }) { process ->
                    mine.process = process
                    // Replaced before it had a process: it is stopped now, and the start fails.
                    if (mine.superseded != null) stopForRestart(csproj.path, process)
                }
                if (disposed) {
                    // Started while the pool was disposed (its process was not there yet to be stopped): not left running.
                    launcher.stop(server)
                    error(STOPPED)
                }

                mine.superseded?.let {
                    // It listened just as it was replaced.
                    stopForRestart(csproj.path, server.process)
                    throw SupersededStart(it)
                }

                mine.server.complete(server)
                return server
            } catch (e: Throwable) {
                servers.remove(csproj.path, mine)
                // A start that was stopped to start again did not fail: its waiters start again.
                val failure = if (e is SupersededStart || disposed) e else mine.superseded?.let { SupersededStart(it) } ?: e
                mine.server.completeExceptionally(failure)
                throw failure
            }
        }
    }

    /** What the project's server, or its start in flight, was started with; null without one. */
    fun started(csproj: File): StartOptions? = servers[csproj.path]?.takeIf { it.superseded == null }?.options

    /**
     * The settings changed: each server, running or still starting, whose start options are no longer the wanted
     * ones is stopped with the processes it started, which is said in the log, and [restarting] is told. Nothing is
     * started here: the project's next [get] starts the new server, once the old one has ended. Gives the projects
     * concerned. Does not wait (the kill is asked for, not awaited), so it may be called from any thread.
     */
    @Synchronized
    fun applyOptions(): List<File> {
        if (disposed) return emptyList()
        val wanted = wanted()
        val running = servers.filterValues { it.superseded == null }
        val restarted = mutableListOf<File>()
        for (path in Options.restartPlan(running.mapValues { it.value.options }, wanted)) {
            val entry = running.getValue(path)
            val reason = Options.restartReason(entry.options, wanted)
            log(Options.restartingText(entry.csproj.name, reason))
            // First the mark, then the process: a start that gets its process now sees the mark and stops itself.
            entry.superseded = reason
            entry.process?.let { stopForRestart(path, it) }
            servers.remove(path, entry)
            restarted += entry.csproj
            restarting(entry.csproj, reason)
        }

        return restarted
    }

    /** Stops a process that a restart replaces; the project's next start waits for the end of what was stopped. */
    private fun stopForRestart(path: String, process: Process) {
        val stopped = launcher.stop(process)
        if (stopped.isNotEmpty()) ending.merge(path, stopped) { a, b -> a + b }
    }

    /** Stops every server with the processes it started, also those still starting; later uses are refused. */
    fun dispose() {
        disposed = true
        launcher.stopAll()
        servers.clear()
        ending.clear()
    }

    companion object {
        const val STOPPED = "The designer servers of this project were stopped."
    }
}
