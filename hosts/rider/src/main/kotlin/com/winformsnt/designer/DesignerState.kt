// What one designer shows: starting, its page, or a stopped or failed server with Restart. DesignerFileEditor
// keeps one and draws it; nothing of the IntelliJ platform is used, so the tests drive it directly. S is the server
// (the tests use their own).
package com.winformsnt.designer

class DesignerState<S : Any> {
    /** The latest start: an earlier one still waiting for its server lets go. */
    private var starts = 0

    /** The server the page is on; null while it starts and when it stopped. */
    @Volatile
    var server: S? = null
        private set

    /** The designed document's id on the server, once the client is ready; null before, and when the page is gone. */
    @Volatile
    var documentId: Int? = null
        private set

    /** What is said above the browser, or null when the page alone is shown. */
    @Volatile
    var status: String? = null
        private set

    /** Whether Restart is offered under the status. */
    @Volatile
    var canRestart = false
        private set

    /** A start is on its way: it waits for its server, or its page was not asked for yet. */
    @Volatile
    private var starting = false

    /**
     * The last start failed (no server file, the start timeout): a change of the settings may be what it needed, so
     * the designer starts again when they are applied. Not so after a server that had run stopped: that
     * stays the user's Restart.
     */
    @Volatile
    var startFailed = false
        private set

    /**
     * Whether the designer follows a restart of its project's server (the settings changed): it has a server or
     * waits for one. One that shows Restart, or cannot start, has no server to follow.
     */
    val follows: Boolean get() = starting || server != null

    /** Whether the start is still the latest one. */
    @Synchronized
    fun isCurrent(start: Int): Boolean = start == starts

    /** A start begins: nothing of the last page stays. Gives the start's number, which the later steps name. */
    @Synchronized
    fun begin(status: String): Int {
        server = null
        documentId = null
        this.status = status
        canRestart = false
        starting = true
        startFailed = false
        return ++starts
    }

    /** A status that stays, without Restart (the file is in no project). */
    @Synchronized
    fun cannotStart(status: String) {
        starts++
        server = null
        documentId = null
        this.status = status
        canRestart = false
        starting = false
        startFailed = false
    }

    /** The start's server listens. False when the start was replaced meanwhile: it lets go. */
    @Synchronized
    fun started(start: Int, server: S): Boolean {
        if (start != starts) return false
        this.server = server
        return true
    }

    /** The start's page was asked for: the status goes. False when the start was replaced, or its server stopped. */
    @Synchronized
    fun shown(start: Int): Boolean {
        if (start != starts) return false
        status = null
        starting = false
        return true
    }

    /** The start failed: said with Restart. False when the start was replaced meanwhile. */
    @Synchronized
    fun failed(start: Int, status: String): Boolean {
        if (start != starts) return false
        server = null
        documentId = null
        this.status = status
        canRestart = true
        starting = false
        startFailed = true
        return true
    }

    /**
     * A server exited without being stopped: when it is this designer's, the page is gone with it, which is said with
     * Restart, and a start that still waits lets go. False for another designer's server, and the second time.
     */
    @Synchronized
    fun stopped(exited: S, status: String): Boolean {
        if (server !== exited) return false
        starts++
        server = null
        documentId = null
        this.status = status
        canRestart = true
        starting = false
        startFailed = false
        return true
    }

    /** The client's page is ready with its document. False when there is no page any more (a late message). */
    @Synchronized
    fun ready(documentId: Int): Boolean {
        if (server == null) return false
        this.documentId = documentId
        return true
    }
}
