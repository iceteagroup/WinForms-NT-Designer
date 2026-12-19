package com.winformsnt.designer

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** what a page is told of the IDE's state. No IntelliJ platform. */
class HostStateTest {
    @Test
    fun aReadyPageGetsTheSettings_ReadOnlyWhileDebugging_AndTheBuildThatRuns() {
        val options = DesignerOptions(16, true)
        val settings = """{"type":"settings","gridSize":16,"snapToGrid":true,"modernCode":true}"""
        val readOnly = """{"type":"readOnly","readOnly":true,"reason":"Read-only while debugging."}"""
        val building = """{"type":"buildState","building":true}"""

        assertEquals(listOf(settings), HostState.readyMessages(options, debugging = false, building = false))
        assertEquals(listOf(settings, readOnly), HostState.readyMessages(options, debugging = true, building = false))
        assertEquals(listOf(settings, building), HostState.readyMessages(options, debugging = false, building = true))
        assertEquals(listOf(settings, readOnly, building), HostState.readyMessages(options, debugging = true, building = true))
    }

    @Test
    fun theDebuggersChangeIsReadOnlyWithTheReason_ThenEditableAgain() {
        assertEquals("Read-only while debugging.", HostState.DEBUGGING)
        assertEquals("""{"type":"readOnly","readOnly":true,"reason":"Read-only while debugging."}""", HostState.readOnlyMessage(true))
        assertEquals("""{"type":"readOnly","readOnly":false}""", HostState.readOnlyMessage(false))
    }

    @Test
    fun onlyADotNetDebugProcessMakesTheDesignersReadOnly() {
        // Rider's .NET debug process, and one that derives from it (the class, then its superclasses).
        assertTrue(HostState.isDotNetDebugProcess(sequenceOf("com.jetbrains.rider.debugger.DotNetDebugProcess", "com.intellij.xdebugger.XDebugProcess", "java.lang.Object")))
        assertTrue(HostState.isDotNetDebugProcess(sequenceOf("com.jetbrains.rider.plugins.unity.run.UnityDebugProcess", "com.jetbrains.rider.debugger.DotNetDebugProcess", "com.intellij.xdebugger.XDebugProcess", "java.lang.Object")))
        // A script, a browser, a native program: another debugger.
        assertFalse(HostState.isDotNetDebugProcess(sequenceOf("com.intellij.javascript.debugger.JavaScriptDebugProcess", "com.intellij.xdebugger.XDebugProcess", "java.lang.Object")))
        assertFalse(HostState.isDotNetDebugProcess(sequenceOf("com.jetbrains.cidr.execution.debugger.CidrDebugProcess", "com.intellij.xdebugger.XDebugProcess", "java.lang.Object")))
        assertFalse(HostState.isDotNetDebugProcess(emptySequence()))
    }

    @Test
    fun aStateIsToldOnlyWhenItIsAnotherThanTheOneToldLast() {
        val told = Told()
        assertFalse(told.set(false))
        assertTrue(told.set(true))
        // Looked at again (a second session started, one of two ended): nothing to tell.
        assertFalse(told.set(true))
        assertTrue(told.set(false))
        assertFalse(told.set(false))
        assertFalse(Told(true).set(true))
        assertTrue(Told(true).set(false))
    }
}
