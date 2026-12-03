package com.winformsnt.designer

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** The designer server's build in the IDE's progress: which designer's line is shown, whom Cancel is sent to, and the bridge's messages of it. */
class BuildStatusTest {
    @Test
    fun showsADesignersLineWhileABuildRunsAndNothingAfter() {
        val shown = mutableListOf<BuildLine?>()
        val status = BuildStatus<String> { shown.add(it) }
        assertNull(status.line)
        status.set("a", "Building the project… 0 s", false)
        // The same line again changes nothing.
        status.set("a", "Building the project… 0 s", false)
        status.set("a", "Building the project… 1 s", false)
        status.set("a", null, false)
        status.set("a", null, false)
        assertEquals(listOf(BuildLine("Building the project… 0 s", false), BuildLine("Building the project… 1 s", false), null), shown)
        assertEquals(emptyList<String>(), status.cancellable)
    }

    @Test
    fun ofTwoDesignersThatHearOneBuildShowsTheOneThatCanCancelIt() {
        val status = BuildStatus<String>()
        status.set("a", "Building the project… 3 s", false)
        status.set("b", "Building the project… 3 s", true)
        assertEquals(BuildLine("Building the project… 3 s", true), status.line)
        // The other one's next second does not take the place of the one with Cancel.
        status.set("a", "Building the project… 4 s", false)
        assertEquals(BuildLine("Building the project… 3 s", true), status.line)
        assertEquals(listOf("b"), status.cancellable)
        // Its page is gone: the other one's line is shown.
        status.set("b", null, false)
        assertEquals(BuildLine("Building the project… 4 s", false), status.line)
        assertEquals(emptyList<String>(), status.cancellable)
    }

    @Test
    fun withoutOneThatCanCancelShowsTheLineToldLast() {
        val status = BuildStatus<String>()
        status.set("a", "Building the project… 1 s", false)
        status.set("b", "Loading the build… 2 s", false)
        assertEquals("Loading the build… 2 s", status.line?.text)
        status.set("a", "Building the project… 2 s", false)
        assertEquals("Building the project… 2 s", status.line?.text)
    }

    @Test
    fun theBridgesMessagesAreReadAndWritten() {
        assertEquals(ClientMessage.BuildProgress("Building the project… 12 s", true), Messages.parse("""{"type":"buildProgress","text":"Building the project… 12 s","cancellable":true}"""))
        assertEquals(ClientMessage.BuildProgress(null, false), Messages.parse("""{"type":"buildProgress","text":null,"cancellable":false}"""))
        assertNull(Messages.parse("""{"type":"buildProgress","text":12,"cancellable":false}"""))
        assertNull(Messages.parse("""{"type":"buildProgress","cancellable":false}"""))
        assertNull(Messages.parse("""{"type":"buildProgress","text":null,"cancellable":"no"}"""))
        assertEquals(ClientMessage.Notice("error", "No."), Messages.parse("""{"type":"notice","severity":"error","message":"No."}"""))
        assertNull(Messages.parse("""{"type":"notice","severity":"error","message":""}"""))
        assertNull(Messages.parse("""{"type":"notice","severity":"fatal","message":"No."}"""))
        assertEquals("""{"type":"cancelBuild"}""", Messages.cancelBuild())
        // Over-long, or of two lines: not the page's (it cuts what it sends), not taken.
        assertNull(Messages.parse("""{"type":"buildProgress","text":"${"x".repeat(121)}","cancellable":false}"""))
        assertEquals(ClientMessage.BuildProgress("x".repeat(120), false), Messages.parse("""{"type":"buildProgress","text":"${"x".repeat(120)}","cancellable":false}"""))
        assertNull(Messages.parse("""{"type":"buildProgress","text":"one\ntwo","cancellable":false}"""))
        assertNull(Messages.parse("""{"type":"notice","severity":"error","message":"${"y".repeat(501)}"}"""))
        assertEquals(ClientMessage.Restart, Messages.parse("""{"type":"restart"}"""))
    }

    @Test
    fun aNoticesTextIsTextInTheNotificationsHtml() {
        // A type's name is not a tag, and nothing of a notice is a link.
        assertEquals("Type &#39;List&lt;string&gt;&#39; was not found.", Messages.noticeHtml("Type 'List<string>' was not found."))
        assertEquals("See &lt;a href=&quot;https://example.com&quot;&gt;the log&lt;/a&gt; &amp; more", Messages.noticeHtml("See <a href=\"https://example.com\">the log</a> & more"))
        assertEquals("one<br>two", Messages.noticeHtml("one\r\ntwo"))
    }
}
