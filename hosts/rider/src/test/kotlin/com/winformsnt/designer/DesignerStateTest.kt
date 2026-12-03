package com.winformsnt.designer

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test

/** what a designer shows when its server stops or does not start, Restart, and late messages. No platform. */
class DesignerStateTest {
    /** which designers follow a restart of their server, and which start again when the settings are applied. */
    @Test
    fun aDesignerFollowsARestartWhileItHasOrAwaitsAServer_AndOnlyAFailedStartIsTriedAgain() {
        val state = DesignerState<Any>()
        val server = Any()
        assertFalse(state.follows)
        assertFalse(state.startFailed)

        // Starting, then shown: it follows its server.
        val first = state.begin("Starting...")
        assertTrue(state.follows)
        assertTrue(state.isCurrent(first))
        assertTrue(state.started(first, server))
        assertTrue(state.shown(first))
        assertTrue(state.follows)
        assertFalse(state.startFailed)

        // Its server stopped: Restart is the user's, also when the settings change.
        assertTrue(state.stopped(server, "stopped"))
        assertFalse(state.follows)
        assertFalse(state.startFailed)
        assertFalse(state.isCurrent(first))

        // A start that failed is tried again when the settings are applied; it has no server to follow.
        val second = state.begin("Starting...")
        assertTrue(state.failed(second, "failed"))
        assertFalse(state.follows)
        assertTrue(state.startFailed)
        val third = state.begin("Starting...")
        assertFalse(state.startFailed)
        assertTrue(state.follows)
        assertFalse(state.isCurrent(second))
        assertTrue(state.isCurrent(third))

        // A file in no project neither follows nor is tried again.
        state.cannotStart("no project")
        assertFalse(state.follows)
        assertFalse(state.startFailed)
        assertFalse(state.isCurrent(third))
    }

    private class Server

    private val starting = "Starting the designer for App.csproj..."

    @Test
    fun startsShowsItsPageAndTakesTheDocument() {
        val state = DesignerState<Server>()
        val server = Server()

        val start = state.begin(starting)
        assertEquals(starting, state.status)
        assertFalse(state.canRestart)
        assertNull(state.server)
        // No page yet: a ready is a late message.
        assertFalse(state.ready(1))

        assertTrue(state.started(start, server))
        assertSame(server, state.server)
        assertTrue(state.shown(start))
        assertNull(state.status)
        assertTrue(state.ready(4))
        assertEquals(4, state.documentId)
    }

    @Test
    fun aStoppedServerIsSaidWithRestart_RestartStartsAgain_AndASecondStop() {
        val state = DesignerState<Server>()
        val one = Server()
        val first = state.begin(starting)
        state.started(first, one)
        state.shown(first)
        state.ready(4)

        // Another designer's server is not this one's.
        assertFalse(state.stopped(Server(), "stopped"))
        assertNull(state.status)

        assertTrue(state.stopped(one, Messages.stoppedText(7)))
        assertEquals(Messages.stoppedText(7), state.status)
        assertTrue(state.canRestart)
        assertNull(state.server)
        assertNull(state.documentId)
        // Told twice, said once; and the page that is gone cannot give a document.
        assertFalse(state.stopped(one, "again"))
        assertFalse(state.ready(9))
        assertNull(state.documentId)

        // Restart.
        val two = Server()
        val second = state.begin(starting)
        assertEquals(starting, state.status)
        assertFalse(state.canRestart)
        assertTrue(state.started(second, two))
        assertTrue(state.shown(second))
        assertNull(state.status)
        assertTrue(state.ready(1))
        assertEquals(1, state.documentId)

        assertFalse(state.stopped(one, "the old one"))
        assertTrue(state.stopped(two, Messages.stoppedText(null)))
        assertEquals(Messages.stoppedText(null), state.status)
        assertTrue(state.canRestart)
        assertNull(state.documentId)
    }

    @Test
    fun aFailedStartIsSaidWithRestart() {
        val state = DesignerState<Server>()

        val start = state.begin(starting)
        assertTrue(state.failed(start, "The designer could not start: no dotnet"))

        assertEquals("The designer could not start: no dotnet", state.status)
        assertTrue(state.canRestart)
        assertNull(state.server)
    }

    @Test
    fun aStartThatWasReplacedLetsGo() {
        val state = DesignerState<Server>()
        val old = state.begin(starting)
        val new = state.begin(starting)

        assertFalse(state.started(old, Server()))
        assertFalse(state.failed(old, "late"))
        assertFalse(state.shown(old))
        assertEquals(starting, state.status)
        assertNull(state.server)

        // A server that stops between its start and its page: the stop stays, the page is not shown.
        val server = Server()
        assertTrue(state.started(new, server))
        assertTrue(state.stopped(server, "stopped"))
        assertFalse(state.shown(new))
        assertEquals("stopped", state.status)
        assertTrue(state.canRestart)
    }

    @Test
    fun aFileInNoProjectHasNoRestart() {
        val state = DesignerState<Server>()

        state.cannotStart("This file is not in a .NET project (no .csproj above it).")

        assertEquals("This file is not in a .NET project (no .csproj above it).", state.status)
        assertFalse(state.canRestart)
    }
}
