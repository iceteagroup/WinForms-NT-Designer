// The plugin's options as the designer servers and pages get them: what a server
// is started with (its file, the configuration, MCP, the log level and file), which running servers a change of the
// settings restarts, and the designer options every page is sent. As in Visual Studio and VS Code.
// Pure Kotlin: no IntelliJ platform, so the tests drive it directly.
package com.winformsnt.designer

import java.io.File

/** What a designer server is started with: a server started with other values than the wanted ones is restarted. */
data class StartOptions(
    /** The server's winforms-nt-designer.dll. */
    val dll: File,
    /** The configuration it builds the project in. */
    val configuration: String = "Debug",
    /** Started with --mcp. */
    val mcp: Boolean = false,
    /** One of [Options.LOG_LEVELS]. */
    val logLevel: String = Options.DEFAULT_LOG_LEVEL,
    /** The file the server also writes its log to (--log); null: none. */
    val logFile: String? = null,
)

/** The designer options a page is sent (the bridge's settings message; settings/changed on the server). */
data class DesignerOptions(
    /** The grid's cell, in pixels: the step of a snapped move, resize and nudge. */
    val gridSize: Int = Options.DEFAULT_GRID_SIZE,
    val snapToGrid: Boolean = false,
    /** Write modern C#: target-typed new(), method group event handlers and collection expressions in .Designer.cs files. */
    val modernCode: Boolean = true,
)

/** A setting as it is used, and what is wrong with the value it was given (null: nothing). */
data class Checked<T>(val value: T, val problem: String? = null)

/** Says a setting's problem once per value: again only after it changed (the settings are read at every start). */
class SaidOnce(private val log: (String) -> Unit) {
    private var last: String? = null

    @Synchronized
    fun say(problem: String?) {
        if (problem != last) {
            last = problem
            problem?.let(log)
        }
    }
}

/** A start that a restart replaced (the settings changed while it ran): its waiters start again, nothing failed. */
class SupersededStart(val reason: String) : IllegalStateException("The designer server starts again: $reason.")

object Options {
    /** The server's log levels (--log-level). */
    val LOG_LEVELS = listOf("trace", "debug", "information", "warning", "error", "none")

    /** The server's own default: not passed. */
    const val DEFAULT_LOG_LEVEL = "information"

    /** The server's own defaults (the grid's cell; snap to grid is off: snap lines guide a drag). */
    const val DEFAULT_GRID_SIZE = 8
    const val LEAST_GRID_SIZE = 2
    const val MOST_GRID_SIZE = 200

    private val CONFIGURATION_NAME = Regex("[A-Za-z0-9][A-Za-z0-9._-]*")

    /** Whether the server accepts a configuration name. */
    fun isConfigurationName(name: String): Boolean = CONFIGURATION_NAME.matches(name)

    /** The log level setting: one of the server's levels (in any case), else the default. */
    fun logLevel(value: String?): String = value?.trim()?.lowercase()?.takeIf { it in LOG_LEVELS } ?: DEFAULT_LOG_LEVEL

    /**
     * The configuration a server builds: the setting when it names one; when it is empty ("automatic"), the IDE's
     * active configuration ([ide]: Rider's, null where it is not known); else Debug. A name the server would refuse
     * ("Debug Fast") builds Debug, with why.
     */
    fun configuration(setting: String?, ide: String?): Checked<String> {
        val name = setting?.trim().orEmpty()
        if (name.isNotEmpty()) {
            return if (isConfigurationName(name)) Checked(name) else Checked("Debug", "The build configuration '$name' of the settings is not a configuration name (letters, digits, '.', '_' and '-'): the designer builds Debug.")
        }

        val active = ide?.trim().orEmpty()
        return when {
            active.isEmpty() -> Checked("Debug")
            isConfigurationName(active) -> Checked(active)
            else -> Checked("Debug", "The IDE's active configuration '$active' is not a name the designer server takes (letters, digits, '.', '_' and '-'): the designer builds Debug.")
        }
    }

    /**
     * The log file setting: the path to pass as --log, or why it is not passed. Empty is no file. A path must be
     * absolute (the servers run in the IDE's folder, which is nobody's choice; on Windows with its drive or its share),
     * on one line, without a quote or a control character (as in Visual Studio and VS Code: such a path cannot be put
     * on a command line), and in a folder that exists (a server whose log file cannot be created does not start).
     * Every project's server appends to the one file (the server opens it shared).
     */
    fun logFile(value: String?, windows: Boolean = File.separatorChar == '\\', folderExists: (String) -> Boolean = { File(it).isDirectory }): Checked<String?> {
        val text = value.orEmpty()
        val path = text.trim()
        if (path.isEmpty()) return Checked(null)
        // The text as it is: a line break at its end is not trimmed away.
        if (text.any { it == '"' || it.code < 0x20 || it.code == 0x7f }) {
            return Checked(null, "The log file of the settings has a quote or a control character: the designer servers write no log file.")
        }

        val absolute = if (windows) Regex("^([A-Za-z]:[\\\\/]|[\\\\/]{2}[^\\\\/]+[\\\\/]+[^\\\\/]+)").containsMatchIn(path) else path.startsWith("/")
        if (!absolute) {
            return Checked(null, "The log file '$path' of the settings is not an absolute path: the designer servers write no log file.")
        }

        val end = if (windows) path.lastIndexOfAny(charArrayOf('/', '\\')) else path.lastIndexOf('/')
        val name = path.substring(end + 1)
        // "C:\" and "/" stay as they are; any other folder is named without its last separator.
        val folder = path.substring(0, end).let { if (it.isEmpty() || (windows && it.matches(Regex("[A-Za-z]:")))) path.substring(0, end + 1) else it }
        if (name.isEmpty() || !folderExists(folder)) {
            return Checked(null, "The log file '$path' of the settings: ${if (name.isEmpty()) "it names no file" else "its folder does not exist"}. The designer servers write no log file.")
        }

        return Checked(path)
    }

    /**
     * The server's command line after the program: the dll and its options. The session token is never among them. The
     * server runs on this machine, started by the IDE: editor dialogs open as windows of the system.
     */
    fun arguments(options: StartOptions, csproj: File, parentPid: Long): List<String> =
        listOf(options.dll.path, "--host", "rider", "--port", "0", "--project", csproj.path, "--configuration", options.configuration, "--parent-pid", parentPid.toString(), "--dialogs", "native") +
            (if (options.mcp) listOf("--mcp") else emptyList()) +
            (if (options.logLevel != DEFAULT_LOG_LEVEL) listOf("--log-level", options.logLevel) else emptyList()) +
            (options.logFile?.let { listOf("--log", it) } ?: emptyList())

    /** Whether two starts are the same server: every option equal (configuration names compare without case). */
    fun sameStart(a: StartOptions, b: StartOptions): Boolean =
        a.dll == b.dll && a.configuration.equals(b.configuration, ignoreCase = true) && a.mcp == b.mcp && a.logLevel == b.logLevel && a.logFile == b.logFile

    /**
     * The projects whose server is restarted when the settings change: those running, or still starting, with other
     * options than the wanted ones. A change that concerns no server (the start timeout, which only a later start
     * reads; the designer options, which the pages are sent) restarts none.
     */
    fun restartPlan(servers: Map<String, StartOptions>, wanted: StartOptions): List<String> =
        servers.filterValues { !sameStart(it, wanted) }.keys.toList()

    /** What differs between a server's start options and the wanted ones, for the log and the designer. */
    fun restartReason(started: StartOptions, wanted: StartOptions): String = listOfNotNull(
        "the configuration is now ${wanted.configuration}".takeIf { !started.configuration.equals(wanted.configuration, ignoreCase = true) },
        "the MCP tools are now ${if (wanted.mcp) "on" else "off"}".takeIf { started.mcp != wanted.mcp },
        "the log level is now ${wanted.logLevel}".takeIf { started.logLevel != wanted.logLevel },
        (if (wanted.logFile == null) "the log file is now off" else "the log file changed").takeIf { started.logFile != wanted.logFile },
        "the server's file changed".takeIf { started.dll != wanted.dll },
    ).joinToString(", ").ifEmpty { "its settings changed" }

    /** The grid size, snap to grid and modern C# as the pages get them: a grid size is a whole number from 2 to 200. */
    fun designerOptions(gridSize: Int, snapToGrid: Boolean, modernCode: Boolean = true): DesignerOptions =
        DesignerOptions(gridSize.coerceIn(LEAST_GRID_SIZE, MOST_GRID_SIZE), snapToGrid, modernCode)

    /**
     * The settings message of a change of the designer options: the members that changed only; null when none did.
     */
    fun settingsChange(before: DesignerOptions, after: DesignerOptions): String? =
        Messages.settings(after.gridSize.takeIf { it != before.gridSize }, after.snapToGrid.takeIf { it != before.snapToGrid }, after.modernCode.takeIf { it != before.modernCode })

    /** A server's start, for the log: from the process's start to its port line. */
    fun startedText(projectName: String, milliseconds: Long, port: Int, options: StartOptions): String =
        "The designer server for $projectName started in $milliseconds ms (port $port, ${options.configuration}${if (options.logLevel != DEFAULT_LOG_LEVEL) ", log level ${options.logLevel}" else ""})."

    /** A server stopped to be started again: said, with what goes with it (a build it runs is stopped too). */
    fun restartingText(projectName: String, reason: String): String =
        "Restarting the designer server for $projectName: $reason. It is stopped with the processes it started (a build it runs is stopped too); the form's unsaved changes stay in the IDE."

    /** The exit of a server the plugin stopped (an expected one). */
    fun stoppedText(projectName: String, exitCode: Int): String = "The designer server for $projectName ended after it was stopped (exit code $exitCode)."

    /** What a designer shows while its server starts again after a change of the settings. */
    fun restartingStatus(projectName: String, reason: String): String = "Starting the designer for $projectName again: $reason..."

    /** A page's timings (the bridge's timings message), for the log: no path, only the form's file name. */
    fun timingsText(fileName: String, openMs: Int, firstFrameMs: Int, protocolVersion: Int? = null, serverVersion: String? = null): String =
        "$fileName: opened in $openMs ms, first frame after $firstFrameMs ms." +
            // With the page's connection, when the page says it (its status line did): a version's characters only.
            if (protocolVersion != null && serverVersion != null) {
                " Connected: protocol v$protocolVersion, server ${serverVersion.take(40).map { if (it.isLetterOrDigit() || it in ".+-_") it else '?' }.joinToString("")}."
            } else {
                ""
            }
}
