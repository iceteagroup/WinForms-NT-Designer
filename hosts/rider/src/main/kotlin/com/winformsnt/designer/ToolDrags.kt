// A drag from the toolbox tool window into the designer's tab. Rider's browsers pass no drag from one to the
// other, so the toolbox's page drags its items with the pointer only and tells the plugin each step (toolDrag); the
// plugin finds the pointer on the screen and gives the step to the designer under it, in that page's coordinates, and
// that page raises it as a drag of its own: it shows where the item would go, and a drop on the form adds the item.
package com.winformsnt.designer

import java.awt.Component
import java.awt.MouseInfo
import java.awt.Point
import javax.swing.SwingUtilities

/**
 * Which page a toolbox drag is over and what it is told, step by step. <c>T</c> is the page (a designer tab). Pure:
 * unit-tested without the IDE.
 */
class ToolDragRouter<T : Any> {
    /** The page the drag was last over, told "move": it is told "leave" when the drag leaves it or ends elsewhere. */
    private var over: T? = null

    /**
     * One step of the drag: the page under the pointer (null: none) and where the pointer is in it (CSS pixels from
     * its top-left corner). Returns the messages to post, to which page, in order.
     */
    fun step(drag: ClientMessage.ToolDrag, page: T?, at: Point?): List<Pair<T, String>> {
        val out = mutableListOf<Pair<T, String>>()
        val target = if (page != null && at != null && drag.phase != "cancel") page else null
        val last = over
        if (last != null && last != target) out += last to Messages.toolDrag(drag.itemId, "leave")
        over = null
        if (target != null && at != null) {
            out += target to Messages.toolDrag(drag.itemId, drag.phase, at.x, at.y)
            // Over the page while it moves; a drop ends the drag there (the page ends it itself).
            if (drag.phase == "move") over = target
        }
        return out
    }

    companion object {
        /**
         * Where the pointer is in <c>component</c> (its own coordinates), or null when it is not over it or the component is
         * not shown. The IDE's coordinates are the page's CSS pixels: the runtime scales for the screen as the browser does,
         * and the designer's browser is not zoomed.
         */
        fun pointerIn(component: Component?): Point? {
            if (component == null || !component.isShowing) return null
            val screen = MouseInfo.getPointerInfo()?.location ?: return null
            val point = Point(screen)
            SwingUtilities.convertPointFromScreen(point, component)
            return point.takeIf { it.x >= 0 && it.y >= 0 && it.x < component.width && it.y < component.height }
        }
    }
}
