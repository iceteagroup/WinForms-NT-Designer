// Starting a designer server (Phase 11): the process handling of DesignerServers,
// without the IntelliJ platform, so the tests start a stand-in in place of dotnet. The session token is ours (passed in
// the environment); the port is on the first stdout line. A start has a timeout, a server that exits without being
// stopped is reported, and a server is stopped with the processes it started (as in Visual Studio).
package com.winformsnt.designer

import java.io.File
import java.io.IOException
import java.security.SecureRandom
import java.util.concurrent.CompletableFuture
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.ExecutionException
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException

/** A running designer server, with what it was started with ([mcp]: with --mcp, the setting was on). */
data class RunningServer(val project: File, val port: Int, val token: String, val process: Process, val options: StartOptions) {
    val mcp: Boolean get() = options.mcp
    val configuration: String get() = options.configuration
}

/**
 * Starts designer servers with [command] (the server's arguments are added to it). [log] gets the server's stderr and
 * its stdout after the first line (it never logs file contents at default levels). [startTimeoutSeconds] is how long a
 * server may take to print its port, read at each start (the setting as it is: [startTimeout] bounds it).
 * [createProcess] starts the process of a command line with the given variables added to the environment: the IDE
 * passes its own way of starting processes, the default is a plain [ProcessBuilder].
 */
class ServerLauncher(
    private val command: List<String> = listOf("dotnet"),
    private val log: (String) -> Unit = {},
    private val startTimeoutSeconds: () -> Int = { DEFAULT_START_TIMEOUT_SECONDS },
    private val createProcess: (command: List<String>, environment: Map<String, String>) -> Process = ::startProcess,
) {
    /** The processes started here that may still run, also those still starting. */
    private val processes = ConcurrentHashMap.newKeySet<Process>()

    /** The processes stopped here: their exit is expected. */
    private val stopped = ConcurrentHashMap.newKeySet<Process>()

    /** The server's arguments: the token is never one of them. */
    fun arguments(dll: File, csproj: File, configuration: String, mcp: Boolean, parentPid: Long = ProcessHandle.current().pid()): List<String> =
        Options.arguments(StartOptions(dll, configuration, mcp), csproj, parentPid)

    /** A server of the configuration, with or without MCP, and the server's own log options. */
    fun start(dll: File, csproj: File, configuration: String = "Debug", mcp: Boolean = false, onExit: (RunningServer, Int) -> Unit = { _, _ -> }): RunningServer =
        start(StartOptions(dll, configuration, mcp), csproj, onExit)

    /**
     * Starts the server of a .csproj and waits for its first line (blocks until it listens: call off the UI thread).
     * A server that does not print its port within the timeout, or prints something else, is stopped and the start
     * fails. [onExit] is called (on another thread) when the server, having started, exits without [stop] or
     * [stopAll]: it crashed or was killed; it gets the server and its exit code. [created] gets the process as soon as
     * there is one (a caller that may stop the start before it listens). The log gets the start's time, from the
     * process's start to its port line, and the exit code of a server that was stopped.
     */
    fun start(options: StartOptions, csproj: File, onExit: (RunningServer, Int) -> Unit = { _, _ -> }, created: (Process) -> Unit = {}): RunningServer {
        val dll = options.dll
        require(dll.isFile) { "The designer server was not found at $dll (Settings > Tools > WinForms NT Designer)." }
        val token = ByteArray(24).also { SecureRandom().nextBytes(it) }.joinToString("") { "%02x".format(it) }
        val began = System.nanoTime()
        // Created and noted under the lock stopAll takes: a process is either among those it stops, or made after it.
        val process = synchronized(processes) {
            processes.removeIf { !it.isAlive }
            createProcess(command + Options.arguments(options, csproj, ProcessHandle.current().pid()), mapOf(TOKEN_VARIABLE to token)).also { processes.add(it) }
        }
        try {
            created(process)
            Thread { process.errorStream.bufferedReader().forEachLine { log(it) } }.apply { isDaemon = true }.start()
            val stdout = process.inputStream.bufferedReader()
            // The server prints its port as soon as it listens, before it builds the project; one that does not within
            // the timeout is stopped, which also ends the read.
            val timeout = startTimeout(startTimeoutSeconds())
            val read = CompletableFuture<String?>()
            Thread {
                try {
                    read.complete(stdout.readLine())
                } catch (e: IOException) {
                    // The stream was closed under the read: the process was stopped.
                    read.complete(null)
                }
            }.apply { isDaemon = true }.start()
            val first = try {
                read.get(timeout.toLong(), TimeUnit.SECONDS)
            } catch (e: TimeoutException) {
                error("The designer server did not start listening within $timeout seconds and was stopped (Settings > Tools > WinForms NT Designer > Server start timeout).")
            } catch (e: ExecutionException) {
                throw e.cause ?: e
            }
            if (first == null) {
                process.waitFor(5, TimeUnit.SECONDS)
                error("The designer server exited (${if (process.isAlive) "?" else process.exitValue().toString()}) before it listened. See the IDE's log (Help > Show Log).")
            }

            val server = RunningServer(csproj, Messages.port(first), token, process, options)
            log(Options.startedText(csproj.name, TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - began), server.port, options))
            Thread { stdout.forEachLine { log(it) } }.apply { isDaemon = true }.start()
            process.onExit().thenAccept { exited ->
                processes.remove(process)
                // Started, then gone without stop: the designers of the project are told.
                val code = exited.exitValue()
                if (!stopped.remove(process)) {
                    log("The designer server for ${csproj.name} exited unexpectedly (exit code $code).")
                    onExit(server, code)
                } else {
                    log(Options.stoppedText(csproj.name, code))
                }
            }
            return server
        } catch (e: Throwable) {
            // A server that did not start as expected is not used: it is stopped, with the processes it started, rather
            // than left running unseen.
            killTree(process)
            processes.remove(process)
            stopped.remove(process)
            throw e
        }
    }

    /** Stops a server with the processes it started; its exit is not reported. */
    fun stop(server: RunningServer) {
        stop(server.process)
    }

    /** Stops every server started here, also those still starting (their starts fail). */
    fun stopAll() = synchronized(processes) { processes.toList() }.forEach { stop(it) }

    /**
     * Stops a process started here (a server, or a start that has not listened yet, which then fails) with the
     * processes it started. Gives what was ended, so that a caller can wait until all of it is gone.
     */
    fun stop(process: Process): List<ProcessHandle> {
        if (!process.isAlive) return emptyList()
        stopped.add(process)
        return killTree(process)
    }

    companion object {
        /**
         * The dotnet executable the servers run on, as Visual Studio and VS Code find it: DOTNET_ROOT's, then
         * the first on the PATH, then the default installation folders (Rider started from the Dock or a desktop menu
         * may lack the PATH a terminal has); null when there is none.
         */
        fun findDotNet(
            env: (String) -> String? = System::getenv,
            os: String = System.getProperty("os.name").orEmpty(),
            exists: (java.io.File) -> Boolean = { it.isFile },
        ): String? {
            val windows = os.startsWith("Windows", ignoreCase = true)
            val mac = os.startsWith("Mac", ignoreCase = true)
            val home = env("HOME") ?: env("USERPROFILE")
            val folders = listOf(env("DOTNET_ROOT")) + (env("PATH") ?: env("Path") ?: "").split(if (windows) ';' else ':') +
                when {
                    windows -> listOf(env("ProgramFiles")?.let { java.io.File(it, "dotnet").path })
                    mac -> listOf("/usr/local/share/dotnet", "/opt/homebrew/share/dotnet", "/opt/homebrew/opt/dotnet/libexec")
                    else -> listOf("/usr/share/dotnet", "/usr/lib/dotnet", "/usr/lib64/dotnet", "/snap/dotnet/current")
                } + listOf(home?.let { java.io.File(it, ".dotnet").path })
            for (folder in folders) {
                val trimmed = folder?.trim()?.trim('"')
                if (trimmed.isNullOrEmpty()) continue
                val candidate = java.io.File(trimmed, if (windows) "dotnet.exe" else "dotnet")
                if (exists(candidate)) return candidate.path
            }
            return null
        }

        const val TOKEN_VARIABLE = "WINFORMS_NT_DESIGNER_TOKEN"
        const val DEFAULT_START_TIMEOUT_SECONDS = 60
        const val LEAST_START_TIMEOUT_SECONDS = 5
        const val MOST_START_TIMEOUT_SECONDS = 3600

        /** The start timeout that applies for a setting's value: at least five seconds, at most an hour. */
        fun startTimeout(seconds: Int): Int = seconds.coerceIn(LEAST_START_TIMEOUT_SECONDS, MOST_START_TIMEOUT_SECONDS)

        /** A process of the command line, with the variables added to this process's environment. */
        fun startProcess(command: List<String>, environment: Map<String, String>): Process =
            ProcessBuilder(command).apply { environment().putAll(environment) }.start()

        /**
         * Ends a process and the processes it started (a server's `dotnet build` would otherwise keep the project's obj
         * folder locked). The descendants are listed first: they cannot be found once their parent is gone.
         */
        fun killTree(process: Process): List<ProcessHandle> {
            val handles = try {
                process.toHandle().descendants().toList() + process.toHandle()
            } catch (e: UnsupportedOperationException) {
                // A process the IDE wrapped: it alone is ended.
                emptyList()
            }
            process.destroyForcibly()
            handles.forEach { it.destroyForcibly() }
            return handles
        }

        /** Waits until the processes have ended, for [milliseconds] in all at most; false when one still runs. */
        fun awaitEnd(handles: List<ProcessHandle>, milliseconds: Long): Boolean {
            val limit = System.nanoTime() + TimeUnit.MILLISECONDS.toNanos(milliseconds)
            for (handle in handles) {
                try {
                    handle.onExit().get(maxOf(0, limit - System.nanoTime()), TimeUnit.NANOSECONDS)
                } catch (e: TimeoutException) {
                    return false
                } catch (e: ExecutionException) {
                    // Its end could not be watched: not waited for.
                }
            }

            return true
        }
    }
}
