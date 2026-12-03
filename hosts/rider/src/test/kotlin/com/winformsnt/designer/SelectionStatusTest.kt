package com.winformsnt.designer

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** The selection in the status bar: its text, and when the status bar has it. */
class SelectionStatusTest {
    /** A status bar that keeps its text and counts what was set. */
    private class Bar(var info: String? = "") : SelectionStatus.Bar {
        val set = mutableListOf<String>()

        var owner: Any? = null

        override fun shown(): String? = info

        override fun owner(): Any? = owner

        override fun show(text: String, owner: Any?) {
            set.add(text)
            info = text
            this.owner = owner
        }
    }

    private fun text(json: String) = SelectionStatus.text(Messages.parse(json) as ClientMessage.SelectionBounds)

    @Test
    fun theTextIsTheNameTheLocationAndTheSize() {
        assertEquals("okButton  164, 108  75 × 26", text("""{"type":"selectionBounds","documentId":4,"name":"okButton","x":164,"y":108,"width":75,"height":26}"""))
        // A control scrolled out of its parent has a negative Location; one with a width only is a control.
        assertEquals("line  -8, 0  120 × 0", text("""{"type":"selectionBounds","documentId":4,"name":"line","x":-8,"y":0,"width":120,"height":0}"""))
        // A component without bounds is its name alone; nothing selected is nothing.
        assertEquals("timer1", text("""{"type":"selectionBounds","documentId":4,"name":"timer1","x":0,"y":0,"width":0,"height":0}"""))
        assertNull(text("""{"type":"selectionBounds","documentId":4,"name":null,"x":0,"y":0,"width":0,"height":0}"""))
    }

    @Test
    fun aMalformedMessageIsNotTaken() {
        assertNull(Messages.parse("""{"type":"selectionBounds","documentId":4,"x":164,"y":108,"width":75,"height":26}"""))
        assertNull(Messages.parse("""{"type":"selectionBounds","documentId":4,"name":7,"x":164,"y":108,"width":75,"height":26}"""))
        assertNull(Messages.parse("""{"type":"selectionBounds","documentId":4,"name":"okButton","x":164.5,"y":108,"width":75,"height":26}"""))
        assertNull(Messages.parse("""{"type":"selectionBounds","documentId":4,"name":"okButton","x":164,"y":108,"width":75}"""))
    }

    @Test
    fun theStatusBarHasTheSelectionWhileTheTabIsSelected() {
        val bar = Bar()
        val status = SelectionStatus(bar)

        // Not the selected editor: nothing is shown.
        status.selection("okButton  1, 2  3 × 4")
        assertEquals(emptyList<String>(), bar.set)
        status.selected(true)
        status.selection("okButton  5, 2  3 × 4")
        // The same text again is not set again.
        status.selection("okButton  5, 2  3 × 4")
        assertEquals(listOf("okButton  1, 2  3 × 4", "okButton  5, 2  3 × 4"), bar.set)

        // The tab is left: cleared; selected again: shown again.
        status.selected(false)
        assertEquals("", bar.info)
        status.selected(true)
        assertEquals("okButton  5, 2  3 × 4", bar.info)

        // Nothing selected, or the page gone: cleared.
        status.selection(null)
        assertEquals("", bar.info)
        status.selection(null)
        assertEquals(5, bar.set.size)
    }

    /** Two designers that show the same text: the one that is left does not clear what the other one shows now. */
    @Test
    fun aDesignerClearsOnlyWhatItOwns_NotAnotherDesignersEqualText() {
        val bar = Bar()
        val first = SelectionStatus(bar)
        val second = SelectionStatus(bar)
        first.selection("okButton")
        second.selection("okButton")
        first.selected(true)
        // The other tab is selected before this one hears it was left (the IDE's order): the text is the second's.
        second.selected(true)
        assertEquals(second, bar.owner)
        first.selected(false)
        assertEquals("okButton", bar.info)
        second.selected(false)
        assertEquals("", bar.info)
        assertNull(bar.owner)
    }

    @Test
    fun theStatusBarIsClearedOnlyOfThisDesignersText() {
        val bar = Bar("Build completed")
        val status = SelectionStatus(bar)
        status.selected(true)
        // Nothing of this designer's is there: the IDE's text stays.
        assertEquals("Build completed", bar.info)
        status.selection("okButton")
        assertEquals("okButton", bar.info)

        // The IDE wrote something else meanwhile: leaving the tab does not clear it.
        bar.info = "Indexing..."
        status.selected(false)
        assertEquals("Indexing...", bar.info)
        // Selected again: the selection replaces it.
        status.selected(true)
        assertEquals("okButton", bar.info)

        // Without a status bar (the window is gone) nothing is set.
        bar.info = null
        status.selection("cancelButton")
        status.selected(false)
        assertEquals(listOf("okButton", "okButton"), bar.set)
    }
}
