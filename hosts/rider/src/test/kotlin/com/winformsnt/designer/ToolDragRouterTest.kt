package com.winformsnt.designer

import org.junit.Assert.assertEquals
import org.junit.Test
import java.awt.Point

/** A drag from the toolbox tool window carried to the designer under the pointer. */
class ToolDragRouterTest {
    private val button = "System.Windows.Forms.Button"
    private fun move() = ClientMessage.ToolDrag(button, "move")
    private fun drop() = ClientMessage.ToolDrag(button, "drop")
    private fun cancel() = ClientMessage.ToolDrag(button, "cancel")
    private fun leave() = Messages.toolDrag(button, "leave")

    @Test
    fun movesOverThePageAndADropThereGoToIt_AtThePointInThePage() {
        val router = ToolDragRouter<String>()
        // Out of the designer (still over the tool window): nothing to tell.
        assertEquals(emptyList<Pair<String, String>>(), router.step(move(), null, null))
        assertEquals(listOf("designer" to Messages.toolDrag(button, "move", 120, 84)), router.step(move(), "designer", Point(120, 84)))
        assertEquals(listOf("designer" to Messages.toolDrag(button, "drop", 130, 90)), router.step(drop(), "designer", Point(130, 90)))
        // The drop ended the drag there: the next one starts afresh.
        assertEquals(emptyList<Pair<String, String>>(), router.step(move(), null, null))
    }

    @Test
    fun aDragThatLeavesThePageOrEndsElsewhereTellsItLeave_Once() {
        val router = ToolDragRouter<String>()
        router.step(move(), "designer", Point(10, 10))
        assertEquals(listOf("designer" to leave()), router.step(move(), null, null))
        assertEquals(emptyList<Pair<String, String>>(), router.step(move(), null, null))
        // Back over it, then released out of it: it hears that it left, and no drop.
        router.step(move(), "designer", Point(10, 10))
        assertEquals(listOf("designer" to leave()), router.step(drop(), null, null))
    }

    @Test
    fun aCancelOverThePageTellsItLeave_NotADrop() {
        val router = ToolDragRouter<String>()
        router.step(move(), "designer", Point(10, 10))
        assertEquals(listOf("designer" to leave()), router.step(cancel(), "designer", Point(10, 10)))
        assertEquals(emptyList<Pair<String, String>>(), router.step(cancel(), "designer", Point(10, 10)))
    }

    @Test
    fun anotherDesignerUnderThePointer_TheFirstLeavesAndTheSecondGetsTheMove() {
        val router = ToolDragRouter<String>()
        router.step(move(), "first", Point(10, 10))
        assertEquals(
            listOf("first" to leave(), "second" to Messages.toolDrag(button, "move", 5, 6)),
            router.step(move(), "second", Point(5, 6)),
        )
    }

    @Test
    fun thePagesMessagesAreTheBridges() {
        assertEquals("{\"type\":\"toolDrag\",\"itemId\":\"$button\",\"phase\":\"move\",\"x\":120,\"y\":84}", Messages.toolDrag(button, "move", 120, 84))
        assertEquals("{\"type\":\"toolDrag\",\"itemId\":\"$button\",\"phase\":\"leave\"}", leave())
        assertEquals(ClientMessage.ToolDrag(button, "drop"), Messages.parse("{\"type\":\"toolDrag\",\"itemId\":\"$button\",\"phase\":\"drop\"}"))
        assertEquals(null, Messages.parse("{\"type\":\"toolDrag\",\"itemId\":\"$button\",\"phase\":\"leave\"}"))
    }
}
