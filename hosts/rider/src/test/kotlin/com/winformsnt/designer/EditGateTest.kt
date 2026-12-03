package com.winformsnt.designer

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * what becomes of the designer's changes in the IDE, with an IDE of the tests'
 * own. No IntelliJ platform.
 */
class EditGateTest {
    private val designer = "C:\\app\\Form1.Designer.cs"
    private val code = "C:\\app\\Form1.cs"
    private val resx = "C:\\app\\Form1.resx"

    private class FakeHost(val texts: MutableMap<String, String>) : EditHost {
        override var debugging = false

        /** The files the IDE does not make writable. */
        var readOnly = setOf<String>()

        /** Each question: the files it was for. */
        val asked = mutableListOf<List<String>>()

        /** What happens while the IDE asks (a check-out that changes the file, a change that arrives). */
        var onAsk: () -> Unit = {}

        /** Why the document refuses a change of a file; null: it takes it. */
        var refuse: (String) -> String? = { null }
        val applied = mutableListOf<String>()

        /** Counts the batches the gate began. */
        var begun = 0

        /** The files whose documents have unsaved changes. */
        var unsavedFiles = setOf<String>()

        override fun unsaved(path: String): Boolean = path in unsavedFiles

        override fun begin() {
            begun++
        }

        override fun exists(path: String): Boolean = path in texts

        override fun text(path: String): String? = texts[path]

        override fun ensureWritable(paths: List<String>): List<String> {
            asked.add(paths)
            onAsk()
            return paths.filter { it in readOnly }
        }

        /** The files the IDE cannot create. */
        var uncreatable = setOf<String>()
        val created = mutableListOf<String>()
        val deleted = mutableListOf<String>()

        override fun create(path: String): Boolean {
            if (path in uncreatable) return false
            texts[path] = ""
            created.add(path)
            return true
        }

        override fun delete(path: String): Boolean {
            texts.remove(path)
            deleted.add(path)
            return true
        }

        override fun apply(path: String, edits: List<TextEdit>): String? {
            refuse(path)?.let { return it }
            texts[path] = Messages.apply(texts.getValue(path), edits)
            applied.add(path)
            return null
        }
    }

    private fun change(path: String, start: Int, end: Int, text: String) = ClientMessage.SourceChanged(path, listOf(TextEdit(start, end, text)))

    private fun host() = FakeHost(mutableMapOf(designer to "0123456789", code to "abcdef", resx to "<root/>"))

    @Test
    fun appliesABatchInOrder_AfterOneQuestionForAllItsFiles() {
        val host = host()

        // The second change's offsets are in the text the first one leaves.
        val result = EditGate(host).apply(listOf(change(designer, 0, 1, "ABC"), change(code, 0, 0, "x"), change(designer, 11, 12, "!")))

        assertEquals(EditResult(true), result)
        assertEquals("ABC12345678!", host.texts[designer])
        assertEquals("xabcdef", host.texts[code])
        assertEquals(listOf(listOf(designer, code)), host.asked)
        assertEquals(listOf(designer, code, designer), host.applied)
        assertEquals(EditResult(true), EditGate(host).apply(emptyList()))
        assertEquals(1, host.asked.size)
    }

    private val part = "C:\\app\\Form1.Logic.cs"

    /**
     * another file of the form's class is changed only when its document has the text the designer
     * computed the change from. A rename is the part's edit, then the designer file's: all of it is applied or none.
     */
    @Test
    fun aPartWithUnsavedTextTheDesignerDidNotKnow_RefusesTheWholeRename_UntilTheDesignerWasSentIt() {
        val host = FakeHost(mutableMapOf(designer to "0123456789", code to "abcdef", part to "typed part"))
        val gate = EditGate(host, listOf(code, designer, resx))
        val rename = listOf(change(part, 0, 5, "TYPED"), change(designer, 0, 1, "A"))

        // Never seen, and its document is not saved: the server read the file, not this text.
        host.unsavedFiles = setOf(part)
        val refused = gate.apply(rename)
        assertFalse(refused.applied)
        assertEquals(listOf(part, designer), refused.rollBack)
        assertEquals("Form1.Logic.cs has unsaved changes the designer did not know of; the rename was undone. Rename again.", refused.warn)
        assertTrue(refused.log.single().contains("Form1.Logic.cs has changes the designer did not know of"))
        assertEquals(emptyList<String>(), host.applied)
        assertEquals(emptyList<List<String>>(), host.asked)

        // The designer was sent the part's text (the reload that set it back): the same rename again is applied.
        gate.reloaded(part, "typed part")
        assertEquals(listOf(Messages.fileKey(part)), gate.parts()) // "c:/app/form1.logic.cs" on every OS
        assertEquals(EditResult(true), gate.apply(rename))
        assertEquals("TYPED part", host.texts[part])
        assertEquals("A123456789", host.texts[designer])

        // The next change is for the text the last one left, saved or not...
        assertEquals(EditResult(true), gate.apply(listOf(change(part, 0, 1, "t"))))
        // ...and not for text typed since, or undone in the editor back to the saved text.
        host.texts[part] = "tYPED part, and more"
        assertFalse(gate.apply(listOf(change(part, 0, 1, "T"), change(designer, 0, 1, "B"))).applied)
        host.texts[part] = "typed part"
        host.unsavedFiles = emptySet()
        assertFalse(gate.apply(listOf(change(part, 0, 1, "T"))).applied)
        assertEquals("A123456789", host.texts[designer])

        // A part never seen whose document is saved is taken; the form's own files are never asked this.
        val fresh = EditGate(host, listOf(code, designer, resx))
        assertEquals(EditResult(true), fresh.apply(listOf(change(part, 0, 1, "T"))))
        host.unsavedFiles = setOf(designer, code)
        assertEquals(EditResult(true), fresh.apply(listOf(change(designer, 0, 1, "C"), change(code, 0, 0, "x"))))
        fresh.reloaded(designer, "x")
        assertEquals(listOf(Messages.fileKey(part)), fresh.parts())
    }

    /**
     * a culture file of the form (Form1.it.resx) is the form's own, as its .resx is: the plugin follows its
     * document, so a change of it is taken whatever is unsaved in it, and it is no part to send again on ready.
     */
    @Test
    fun aCultureFile_IsTheFormsOwn_NotAPart() {
        val italian = "C:\\app\\Form1.it.resx"
        val host = FakeHost(mutableMapOf(designer to "0123456789", italian to "<root/>"))
        val gate = EditGate(host, listOf(code, designer, resx))
        host.unsavedFiles = setOf(italian)
        assertEquals(EditResult(true), gate.apply(listOf(change(italian, 0, 0, " "), change(designer, 0, 1, "A"))))
        assertEquals(" <root/>", host.texts[italian])
        gate.reloaded(italian, "typed")
        assertEquals(emptyList<String>(), gate.parts())

        // A file that only shares the form's name is a part still.
        val other = "C:\\app\\Form1.Logic.cs"
        host.texts[other] = "part"
        host.unsavedFiles = setOf(other)
        assertFalse(gate.apply(listOf(change(other, 0, 1, "P"))).applied)
    }

    /**
     * a resource file the designer adds to the form (a language's first value, the form's first .resx) does
     * not exist yet: it is created with the change, which is its whole text; the undo of that change, which leaves
     * it no text, deletes it. Another file that does not exist is refused, as before.
     */
    @Test
    fun aNewResourceFile_IsCreatedWithItsText_AndDeletedWhenItsCreationIsUndone() {
        val italian = "C:\\app\\Form1.it.resx"
        val host = FakeHost(mutableMapOf(designer to "0123456789"))
        val gate = EditGate(host, listOf(code, designer, resx))
        assertEquals(EditResult(true), gate.apply(listOf(change(designer, 0, 1, "A"), change(italian, 0, 0, "<root/>"), change(resx, 0, 0, "<neutral/>"))))
        assertEquals(listOf(italian, resx), host.created)
        assertEquals("<root/>", host.texts[italian])
        assertEquals("<neutral/>", host.texts[resx])
        assertEquals("A123456789", host.texts[designer])

        // An edit of it from now on; the one that empties it deletes it.
        assertEquals(EditResult(true), gate.apply(listOf(change(italian, 1, 5, "it"))))
        assertEquals("<it/>", host.texts[italian])
        assertEquals(EditResult(true), gate.apply(listOf(change(italian, 0, 5, ""))))
        assertEquals(listOf(italian), host.deleted)
        assertFalse(host.exists(italian))

        // Not created: a file that is no resource of the form, a change that is no whole text, a folder that refuses.
        val part = "C:\\app\\Form1.Logic.cs"
        assertFalse(gate.apply(listOf(change(part, 0, 0, "x"))).applied)
        assertFalse(gate.apply(listOf(change(italian, 3, 4, "x"))).applied)
        host.uncreatable = setOf(italian)
        val refused = gate.apply(listOf(change(designer, 0, 1, "B"), change(italian, 0, 0, "<root/>")))
        assertFalse(refused.applied)
        assertTrue(refused.log.single().contains("Form1.it.resx could not be created"))
        assertEquals("A123456789", host.texts[designer])
        assertEquals(listOf(italian, resx), host.created)
    }

    /** The reload that sets the designer back after a refusal is what the gate takes as the part's known text. */
    @Test
    fun theRollbacksReloadOfAPart_IsTheTextTheNextRenameIsTakenFor() {
        val host = FakeHost(mutableMapOf(designer to "0123456789", part to "typed part"))
        host.unsavedFiles = setOf(part)
        val turns = java.util.ArrayDeque<() -> Unit>()
        val posts = mutableListOf<String>()
        val warnings = mutableListOf<String>()
        val gate = EditGate(host, listOf(code, designer, resx))
        val drain = ChangeDrain(gate, host, { turns.addLast(it) }, { posts.add(it) }, {}, { warnings.add(it) })

        drain.add(change(part, 0, 5, "TYPED"))
        drain.add(change(designer, 0, 1, "A"))
        while (turns.isNotEmpty()) turns.removeFirst()()
        assertEquals(listOf(Messages.reload(part, "typed part"), Messages.reload(designer, "0123456789")), posts)
        assertEquals(1, warnings.size)
        assertEquals(emptyList<String>(), host.applied)

        drain.add(change(part, 0, 5, "TYPED"))
        drain.add(change(designer, 0, 1, "A"))
        while (turns.isNotEmpty()) turns.removeFirst()()
        assertEquals(listOf(part, designer), host.applied)
    }

    @Test
    fun whileDebuggingNothingIsAskedOrApplied() {
        val host = host().apply { debugging = true }

        val result = EditGate(host).apply(listOf(change(designer, 0, 1, "A"), change(resx, 0, 0, " ")))

        assertFalse(result.applied)
        assertEquals(listOf(designer, resx), result.rollBack)
        assertEquals(listOf("The IDE did not apply the designer's change to Form1.Designer.cs, Form1.resx: read-only while debugging. The designer is set back to the IDE's text."), result.log)
        assertEquals("Read-only while debugging. The designer's last change was undone.", result.warn)
        assertTrue(host.asked.isEmpty())
        assertTrue(host.applied.isEmpty())
        assertEquals("0123456789", host.texts[designer])
    }

    @Test
    fun aRefusedQuestionAppliesNoFile_AndAsksOnce() {
        val host = host().apply { readOnly = setOf(resx) }

        val result = EditGate(host).apply(listOf(change(designer, 0, 1, "A"), change(code, 0, 0, "x"), change(resx, 0, 0, " ")))

        assertFalse(result.applied)
        // All or nothing: the writable files are not changed either, and all go back to the designer.
        assertTrue(host.applied.isEmpty())
        assertEquals(listOf(designer, code, resx), result.rollBack)
        assertEquals(listOf(listOf(designer, code, resx)), host.asked)
        assertEquals(listOf("The IDE did not apply the designer's change to Form1.Designer.cs, Form1.cs, Form1.resx: Form1.resx is read-only and was not made writable. The designer is set back to the IDE's text."), result.log)
        // Neutral about the cause: read-only, or changed at the same moment.
        assertEquals("Form1.resx could not be changed in Rider: it is read-only, or it changed at the same moment. The designer's last change was undone.", result.warn)

        host.readOnly = setOf(designer, resx)
        val two = EditGate(host).apply(listOf(change(designer, 0, 1, "A"), change(resx, 0, 0, " ")))
        assertEquals("Form1.Designer.cs, Form1.resx could not be changed in Rider: they are read-only, or one changed at the same moment. The designer's last change was undone.", two.warn)
        assertTrue(two.log.single().contains("Form1.Designer.cs, Form1.resx are read-only and were not made writable"))
    }

    @Test
    fun aChangeThatDoesNotFitItsText_OrAFileThatCannotBeOpened_IsRefusedBeforeAnythingIsAsked() {
        val host = host()
        val gate = EditGate(host)

        val late = gate.apply(listOf(change(code, 0, 0, "x"), change(designer, 8, 11, "A")))
        assertFalse(late.applied)
        assertEquals(listOf(code, designer), late.rollBack)
        assertEquals(listOf("The IDE did not apply the designer's change to Form1.cs, Form1.Designer.cs: Form1.Designer.cs changed at the same moment (the change does not fit its text). The designer is set back to the IDE's text."), late.log)
        assertEquals("Form1.Designer.cs could not be changed in Rider: it is read-only, or it changed at the same moment. The designer's last change was undone.", late.warn)

        val missing = gate.apply(listOf(change("C:\\app\\Other.resx", 0, 0, "x"), change(designer, 0, 0, "A")))
        assertFalse(missing.applied)
        assertTrue(missing.log.single().contains("Other.resx could not be opened in the IDE"))

        assertTrue(host.asked.isEmpty())
        assertTrue(host.applied.isEmpty())
        assertEquals("abcdef", host.texts[code])
        // The offsets a change may have: within the text each edit finds.
        assertEquals("AB", EditGate.fit("ab", listOf(TextEdit(0, 1, "A"), TextEdit(1, 2, "B"))))
        assertEquals("abc", EditGate.fit("ab", listOf(TextEdit(2, 2, "c"))))
        assertNull(EditGate.fit("ab", listOf(TextEdit(2, 3, "c"))))
        assertNull(EditGate.fit("ab", listOf(TextEdit(-1, 1, "c"))))
        assertNull(EditGate.fit("ab", listOf(TextEdit(2, 1, "c"))))
    }

    @Test
    fun aFileThatChangedWhileItWasMadeWritableIsNotEdited() {
        val host = host()
        // The check-out got another version of the file.
        host.onAsk = { host.texts[designer] = "another version" }

        val result = EditGate(host).apply(listOf(change(code, 0, 0, "x"), change(designer, 0, 1, "A")))

        assertFalse(result.applied)
        assertTrue(host.applied.isEmpty())
        assertEquals(listOf(code, designer), result.rollBack)
        assertTrue(result.log.single(), result.log.single().contains("Form1.Designer.cs changed while it was made writable"))
        assertEquals("another version", host.texts[designer])
        assertEquals("abcdef", host.texts[code])
    }

    @Test
    fun aChangeTheDocumentRefusesStopsTheBatch_AndTheRestGoesBack() {
        val host = host()
        host.refuse = { path -> "a part of it may not be edited".takeIf { path == designer } }

        val result = EditGate(host).apply(listOf(change(code, 0, 0, "x"), change(designer, 0, 1, "A"), change(resx, 0, 0, " ")))

        assertFalse(result.applied)
        // The change before it stays (designer and IDE are equal for that file); the refused one and the rest go back.
        assertEquals(listOf(code), host.applied)
        assertEquals(listOf(designer, resx), result.rollBack)
        assertEquals(listOf("The IDE did not apply the designer's change to Form1.Designer.cs, Form1.resx: Form1.Designer.cs: a part of it may not be edited. The designer is set back to the IDE's text."), result.log)
        assertEquals("<root/>", host.texts[resx])
    }

    @Test
    fun theFormsOtherFilesAreAskedForToo_SoAReadOnlyOneRefusesTheFirstPartOfAChange() {
        val host = host().apply { readOnly = setOf(resx) }
        // The designer's form: a file that does not exist (here in another case than the page's) is not asked for.
        val gate = EditGate(host, listOf(code, "C:\\app\\form1.designer.cs", resx, "C:\\app\\Missing.resx"))

        // Only the .Designer.cs so far: the .resx the rest of the change needs is read-only.
        val result = gate.apply(listOf(change(designer, 0, 1, "A")))

        assertFalse(result.applied)
        assertTrue(host.applied.isEmpty())
        // One question: the changed file in the page's spelling, once, then the form's other files that exist.
        assertEquals(listOf(listOf(designer, code, resx)), host.asked)
        // Only the changed file goes back: the others were not changed in the designer.
        assertEquals(listOf(designer), result.rollBack)
        assertEquals(listOf("The IDE did not apply the designer's change to Form1.Designer.cs: Form1.resx is read-only and was not made writable. The designer is set back to the IDE's text."), result.log)
        assertEquals("Form1.resx could not be changed in Rider: it is read-only, or it changed at the same moment. The designer's last change was undone.", result.warn)

        host.readOnly = emptySet()
        assertTrue(gate.apply(listOf(change(designer, 0, 1, "A"))).applied)
        assertEquals(listOf(designer, code, resx), host.asked.last())
        assertEquals(2, host.begun)
    }

    // ChangeDrain: the changes in the order they arrive, in later turns of the UI thread.

    private class Drain(val host: FakeHost) {
        val turns = ArrayDeque<() -> Unit>()
        val posts = mutableListOf<String>()
        val log = mutableListOf<String>()
        val warnings = mutableListOf<String>()
        val failures = mutableListOf<Exception>()
        val drain = ChangeDrain(EditGate(host), host, { turns.addLast(it) }, { posts.add(it) }, { log.add(it) }, { warnings.add(it) }, { failures.add(it) })

        fun turn() = turns.removeFirst()()

        fun run() {
            while (turns.isNotEmpty()) turn()
        }
    }

    @Test
    fun theChangesThatWaitTogetherAreOneBatch_AndNothingIsAppliedInsideTheCallbackThatBroughtThem() {
        val d = Drain(host())

        d.drain.add(change(designer, 0, 1, "A"))
        d.drain.add(change(resx, 0, 0, " "))

        // Not yet: one turn of the UI thread is asked for, for both.
        assertTrue(d.host.applied.isEmpty())
        assertEquals(1, d.turns.size)
        d.run()
        assertEquals(listOf(designer, resx), d.host.applied)
        assertEquals(listOf(listOf(designer, resx)), d.host.asked)
        assertTrue(d.posts.isEmpty())
        assertTrue(d.log.isEmpty())
        assertTrue(d.warnings.isEmpty())

        // A change that arrives while a batch is applied is the next batch.
        d.host.onAsk = {
            d.host.onAsk = {}
            d.drain.add(change(code, 0, 0, "x"))
        }
        d.drain.add(change(designer, 0, 1, "B"))
        d.run()
        assertEquals(listOf(designer, resx, designer, code), d.host.applied)
        assertEquals("B123456789", d.host.texts[designer])
        assertEquals("xabcdef", d.host.texts[code])
    }

    @Test
    fun changesBehindARefusedOneAreDroppedNotApplied_AndTheirFilesGoBackToo() {
        val d = Drain(host())
        d.host.readOnly = setOf(designer)
        // The rest of the change arrives while the IDE asks, and one more in the turn after.
        d.host.onAsk = { d.drain.add(change(code, 0, 0, "x")) }

        d.drain.add(change(designer, 0, 1, "A"))
        d.turn()
        assertTrue(d.posts.isEmpty())
        d.drain.add(change(resx, 0, 0, " "))
        d.host.onAsk = {}
        d.host.readOnly = emptySet()
        d.run()

        // Asked once; neither the refused change nor the ones behind it were tried.
        assertEquals(1, d.host.asked.size)
        assertTrue(d.host.applied.isEmpty())
        assertEquals("abcdef", d.host.texts[code])
        // Every file goes back as the IDE has it, in the page's own spelling.
        assertEquals(listOf(Messages.reload(designer, "0123456789"), Messages.reload(code, "abcdef"), Messages.reload(resx, "<root/>")), d.posts)
        assertEquals(
            listOf(
                "The IDE did not apply the designer's change to Form1.Designer.cs: Form1.Designer.cs is read-only and was not made writable. The designer is set back to the IDE's text.",
                "The designer's change to Form1.cs was not applied: a change before it was not.",
                "The designer's change to Form1.resx was not applied: a change before it was not.",
            ),
            d.log,
        )
        assertEquals(listOf("Form1.Designer.cs could not be changed in Rider: it is read-only, or it changed at the same moment. The designer's last change was undone."), d.warnings)

        // After the reload, changes are taken again.
        d.drain.add(change(designer, 0, 1, "A"))
        d.run()
        assertEquals(listOf(designer), d.host.applied)
        assertEquals("A123456789", d.host.texts[designer])
        assertEquals(3, d.posts.size)
    }

    @Test
    fun theUserIsToldOnceForRefusalsInARow_AndAgainAfterAChangeWasApplied() {
        val d = Drain(host())
        d.host.readOnly = setOf(designer)

        repeat(3) {
            d.drain.add(change(designer, 0, 1, "A"))
            d.run()
        }
        assertEquals(1, d.warnings.size)
        assertEquals(3, d.posts.size)
        assertEquals(3, d.log.size)

        d.host.readOnly = emptySet()
        d.drain.add(change(designer, 0, 1, "A"))
        d.run()
        assertEquals(1, d.warnings.size)

        d.host.debugging = true
        d.drain.add(change(designer, 0, 1, "B"))
        d.run()
        assertEquals(listOf("Read-only while debugging. The designer's last change was undone."), d.warnings.drop(1))
        assertEquals(Messages.reload(designer, "A123456789"), d.posts.last())
    }

    @Test
    fun aChangeWhoseHandlingThrowsIsARefusedOne_AndTheDrainGoesOn() {
        val d = Drain(host())
        // The IDE fails in the middle of the batch, after its first change was written.
        d.host.refuse = { path -> if (path == resx) throw IllegalStateException("secret text of the file") else null }
        d.host.onAsk = { d.drain.add(change(code, 1, 1, "y")) }

        d.drain.add(change(designer, 0, 1, "A"))
        d.drain.add(change(resx, 0, 0, " "))
        d.run()

        // Through the reload path of a refusal: every file of the batch, and of the change dropped behind it, goes
        // back as the IDE has it now (the first one with its change, which was written).
        assertEquals(listOf(designer), d.host.applied)
        assertEquals(listOf(Messages.reload(designer, "A123456789"), Messages.reload(resx, "<root/>"), Messages.reload(code, "abcdef")), d.posts)
        // The log names the kind of failure, never its text; what was thrown goes to the log's own channel.
        assertEquals(
            listOf(
                "The IDE did not apply the designer's change to Form1.Designer.cs, Form1.resx: it failed unexpectedly (IllegalStateException). The designer is set back to the IDE's text.",
                "The designer's change to Form1.cs was not applied: a change before it was not.",
            ),
            d.log,
        )
        assertEquals(listOf("Form1.Designer.cs, Form1.resx could not be changed in Rider: they are read-only, or one changed at the same moment. The designer's last change was undone."), d.warnings)
        assertEquals(listOf("secret text of the file"), d.failures.map { it.message })

        // The drain was not left waiting: the next change is taken.
        d.host.refuse = { null }
        d.host.onAsk = {}
        d.drain.add(change(code, 0, 0, "x"))
        d.run()
        assertEquals(listOf(designer, code), d.host.applied)
        assertEquals("xabcdef", d.host.texts[code])
    }

    @Test
    fun aFileThatCannotBeReadIsSaidInTheLog_AndTheDrainGoesOn() {
        val d = Drain(host())

        d.drain.add(change("C:\\app\\Other.resx", 0, 0, "x"))
        d.run()

        assertTrue(d.posts.isEmpty())
        assertEquals("Other.resx could not be read: the designer may differ from the file until it is opened again.", d.log.last())
        assertEquals(1, d.warnings.size)
        d.drain.add(change(designer, 0, 1, "A"))
        d.run()
        assertEquals(listOf(designer), d.host.applied)
    }

    @Test
    fun namesAFileWithoutItsFolders() {
        assertEquals("Form1.cs", EditGate.name("C:\\app\\Form1.cs"))
        assertEquals("Form1.cs", EditGate.name("/home/me/app/Form1.cs"))
        assertEquals("Form1.cs, Form1.resx", EditGate.names(listOf("/p/Form1.cs", "/p/Form1.resx", "/p/Form1.cs")))
    }
}
