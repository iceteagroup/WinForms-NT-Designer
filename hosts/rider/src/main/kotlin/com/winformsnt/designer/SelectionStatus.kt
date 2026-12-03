// The selection in the IDE's status bar: what a designer's page said of its
// primary selection (the bridge's selectionBounds), as the status bar's info text while the designer's tab is the
// selected editor. Nothing of the IntelliJ platform is used: DesignerFileEditor gives the status bar, the tests their
// own.
package com.winformsnt.designer

/**
 * One designer's selection in the status bar. The info text is everybody's: the selection replaces what is there,
 * and when there is none to show any more (the tab is left, nothing is selected, the page is gone) the text is
 * cleared only while this designer is still the one that wrote it: the bar's owner is this designer (another designer
 * that shows the same text since owns it) and the text is still the one it set (the IDE wrote none over it). Called
 * on the UI thread.
 */
class SelectionStatus(private val bar: Bar) {
    /** The IDE's status bar, as far as this needs it. */
    interface Bar {
        /** The info text now; null when there is no status bar (the project's window is gone). */
        fun shown(): String?

        /** The designer that set the info text last (what [show] was given), or null. */
        fun owner(): Any?

        /** Sets the info text (empty: none) and who set it (null: nobody's). */
        fun show(text: String, owner: Any?)
    }

    /** The page's selection as a text; null: nothing is selected, or there is no page. */
    private var text: String? = null

    /** Whether the designer's tab is the selected editor. */
    private var selected = false

    /** The text this designer set and has not cleared. */
    private var ours: String? = null

    /** The page told its selection (null: none), or is gone (null). */
    fun selection(text: String?) {
        this.text = text
        update()
    }

    /** The designer's tab was selected, or left. */
    fun selected(selected: Boolean) {
        this.selected = selected
        update()
    }

    private fun update() {
        val shown = bar.shown() ?: return
        val wanted = if (selected) text else null
        if (wanted != null) {
            if (wanted != shown || bar.owner() !== this) bar.show(wanted, this)
        } else if (ours != null && bar.owner() === this && shown == ours) {
            bar.show("", null)
        }

        ours = wanted
    }

    companion object {
        /**
         * The status bar's text for a selection: "okButton  164, 108  75 × 26" (the name, the Location in its
         * parent, the Size). A component without bounds (one of the tray: the bridge gives it no width and no
         * height) is its name alone; null when nothing is selected.
         */
        fun text(selection: ClientMessage.SelectionBounds): String? {
            val name = selection.name ?: return null
            return if (selection.width == 0 && selection.height == 0) name else "$name  ${selection.x}, ${selection.y}  ${selection.width} × ${selection.height}"
        }
    }
}
