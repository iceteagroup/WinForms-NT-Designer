// What a designer page is told of the IDE's state: its designer options, whether a .NET debug session
// runs (the designers are read-only meanwhile) and whether Rider builds (the server holds its reload until the end).
// A page is sent all of it when it is ready: a page that starts, or starts again after a restart of its server, knows
// nothing of it, and neither does a new server. Between two "ready" only changes are sent. As in Visual Studio
// and VS Code. Pure Kotlin: no IntelliJ platform.
package com.winformsnt.designer

/**
 * A state that is read where it lives (the debugger's sessions, Rider's build host) and told when it changes: [set]
 * says whether the value is another than the one told last, which is when the designers are told.
 */
class Told(private var last: Boolean = false) {
    @Synchronized
    fun set(now: Boolean): Boolean {
        if (now == last) return false
        last = now
        return true
    }
}

object HostState {
    /** Why every designer is read-only while a debug session runs (the wording of the three hosts). */
    const val DEBUGGING = "Read-only while debugging."

    /** The package of Rider's debugger of .NET programs (its DotNetDebugProcess, and what derives from it). */
    const val DOTNET_DEBUGGER = "com.jetbrains.rider.debugger."

    /**
     * Whether a debug process is of a .NET program, which is when the designers are read-only: its class, or a class
     * it derives from, is of Rider's .NET debugger ([classNames]: the class and its superclasses). Rider also debugs
     * JavaScript, C++ and more: a session of another debugger changes nothing in the designed project.
     */
    fun isDotNetDebugProcess(classNames: Sequence<String>): Boolean = classNames.any { it.startsWith(DOTNET_DEBUGGER) }

    /** What the pages are told when the debugger's state changes: read-only with the reason, or editable again. */
    fun readOnlyMessage(debugging: Boolean): String = Messages.readOnly(debugging, DEBUGGING.takeIf { debugging })

    /**
     * The messages a page gets when it is ready, after the form's unsaved documents: the settings, readOnly when the
     * document is read-only for the IDE (a debug session runs), and buildState when a build runs.
     */
    fun readyMessages(options: DesignerOptions, debugging: Boolean, building: Boolean): List<String> = listOfNotNull(
        Messages.settings(options.gridSize, options.snapToGrid, options.modernCode),
        readOnlyMessage(true).takeIf { debugging },
        Messages.buildState(true).takeIf { building },
    )
}
