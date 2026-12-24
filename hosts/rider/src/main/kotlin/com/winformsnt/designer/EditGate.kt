// What becomes of the designer's changes in the IDE. The server has already
// changed its model when the plugin is asked to apply sourceChanged: when the IDE does not take the change (a debug
// session runs, a file is read-only and stays so, a file cannot be opened or changed meanwhile, the document refuses
// the edit), the text the IDE has goes back as a reload, which rolls the designer back to it, and the log and a
// notice say so. As in Visual Studio and VS Code. The decisions are here, apart from the IDE
// (EditHost is what they ask of it): pure Kotlin, tested with a host of the tests' own.
package com.winformsnt.designer

import java.io.File
import java.util.ArrayDeque

/** What the gate asks of the IDE. Called on the UI thread. */
interface EditHost {
    /** A .NET debug session runs: the designers are read-only. */
    val debugging: Boolean

    /** A batch begins: what the host found for the last one (the files of the paths) is looked up again. */
    fun begin() = Unit

    /** Whether the file exists. */
    fun exists(path: String): Boolean

    /** The file's text as the IDE has it now (its document's); null when the file cannot be opened. */
    fun text(path: String): String?

    /** Whether the file's document has changes that are not saved (its text is not the file's). */
    fun unsaved(path: String): Boolean = false

    /**
     * Asks the IDE to make the files writable, all at once (it may ask the user: to clear a read-only status, to
     * check the files out). Gives the files that stay read-only; none: the edit may go on.
     */
    fun ensureWritable(paths: List<String>): List<String>

    /** Applies a change to the file's document, as one undo step. Null when it is applied; else why it is not. */
    fun apply(path: String, edits: List<TextEdit>): String?

    /** Creates the file, empty (a resource file the designer adds to the form). False when it cannot be created. */
    fun create(path: String): Boolean = false

    /** Deletes the file (the undo of the change that created it). False when it cannot be deleted. */
    fun delete(path: String): Boolean = false
}

/** What became of a batch of changes. */
data class EditResult(
    /** Every change is in the IDE's documents. */
    val applied: Boolean,
    /** The files to send back to the designer (in the page's own spelling), when not all was applied. */
    val rollBack: List<String> = emptyList(),
    /** Lines for the log: file names, never a path's folders or a text. */
    val log: List<String> = emptyList(),
    /** What the user is told; null: nothing. */
    val warn: String? = null,
)

/**
 * Decides what becomes of the changes that wait together, which are taken as one change of the designer (a change of
 * a form may be of its .Designer.cs, its .cs and its .resx): all of them are applied, or none. [formFiles] are the
 * files of the designer's form: the IDE is asked for those that exist with the changed ones, so that the first part
 * of a change is refused when a file its rest would need is read-only (one question, as in Visual Studio).
 */
class EditGate(private val host: EditHost, private val formFiles: List<String> = emptyList()) {
    private val form = formFiles.map { Messages.fileKey(it) }.toSet()

    /**
     * The files the designer changes that are not the form's own (the other files of the form's class), by
     * path (as [Messages.fileKey] compares them): the text the designer and the IDE last agreed on, which is the document's after a designer
     * change was applied to it, or the text a reload gave the designer. The plugin follows no such document, so the
     * server does not hear what is typed in it: a change is taken only for that text, and for a file never seen only
     * while its document has no unsaved change (the server read the file).
     */
    private val synced = HashMap<String, String>()

    /**
     * Whether the path is another file than the form's own (when the form's files are known). A culture file of the
     * form (F.it.resx) is the form's own: the plugin follows its document as it follows the .resx.
     */
    private fun isPart(path: String) = form.isNotEmpty() && Messages.fileKey(path) !in form && !Messages.isCultureFile(formFiles[0], path)

    /** A file of the form that the designer creates and takes away: its .resx, a culture's file, or its XAML file. */
    private fun isResource(path: String) = (path.endsWith(".resx", ignoreCase = true) || path.endsWith(".designer.xaml", ignoreCase = true)) && form.isNotEmpty() && !isPart(path)

    /** Whether a change is the whole text of a resource file of the form that does not exist yet. */
    private fun isNewResource(change: ClientMessage.SourceChanged) =
        isResource(change.path) && !host.exists(change.path) && change.edits.size == 1 && change.edits[0].start == 0 && change.edits[0].end == 0 && change.edits[0].newText.isNotEmpty()

    /** The designer was sent a file's text (a reload): for another file of the class, what both now have. */
    fun reloaded(path: String, text: String) {
        if (isPart(path)) synced[Messages.fileKey(path)] = text
    }

    /** The other files of the class the designer changed, or was sent, before. */
    fun parts(): List<String> = synced.keys.toList()

    fun apply(batch: List<ClientMessage.SourceChanged>): EditResult {
        if (batch.isEmpty()) return EditResult(true)
        host.begin()
        val paths = batch.map { it.path }.distinct()
        // While debugging nothing is asked or applied (the server refuses such edits itself; this is for a change
        // already on its way, and for a server that does not).
        if (host.debugging) {
            return refused(paths, "read-only while debugging", "${HostState.DEBUGGING} The designer's last change was undone.")
        }

        // Every change must fit the text it is for, before anything is asked or written: each change's offsets are
        // in the text the one before it leaves.
        val before = HashMap<String, String>()
        val after = HashMap<String, String>()
        // A resource file of the form that the designer creates (its first .resx, a language's first value: D-050,
        // D-381) is not there yet: the change is its whole text, and the file is made, empty, before it is applied.
        val created = ArrayList<String>()
        for (change in batch) {
            val text = after[change.path] ?: host.text(change.path)?.also { before[change.path] = it }
                ?: "".takeIf { isNewResource(change) }?.also { before[change.path] = it; created.add(change.path) }
                ?: return refused(paths, "${name(change.path)} could not be opened in the IDE", notChanged(listOf(change.path)))
            // Another file of the class: only when the document has the text the designer computed the change from.
            if (change.path !in after && isPart(change.path)) {
                val known = synced[Messages.fileKey(change.path)]
                if (if (known != null) known != text else host.unsaved(change.path)) {
                    return refused(paths, "${name(change.path)} has changes the designer did not know of",
                        "${name(change.path)} has unsaved changes the designer did not know of; the rename was undone. Rename again.")
                }
            }
            after[change.path] = fit(text, change.edits)
                ?: return refused(paths, "${name(change.path)} changed at the same moment (the change does not fit its text)", notChanged(listOf(change.path)))
        }

        // One question for the whole change and for the form's other files (a file the page spells in another case
        // is asked for once).
        val changed = paths.map { Messages.fileKey(it) }.toSet()
        val readOnly = host.ensureWritable(paths + formFiles.filter { Messages.fileKey(it) !in changed && host.exists(it) }.distinctBy { Messages.fileKey(it) })
        if (readOnly.isNotEmpty()) {
            return refused(paths, "${names(readOnly)} ${if (readOnly.size == 1) "is" else "are"} read-only and ${if (readOnly.size == 1) "was" else "were"} not made writable", notChanged(readOnly))
        }

        for (path in created) {
            if (!host.create(path)) return refused(paths, "${name(path)} could not be created", notChanged(listOf(path)))
        }

        // Making a file writable may have changed it (a check-out that gets another version): the change is then of a
        // text the IDE no longer has.
        val moved = paths.filter { host.text(it) != before[it] }
        if (moved.isNotEmpty()) {
            return refused(paths, "${names(moved)} changed while ${if (moved.size == 1) "it was" else "they were"} made writable", notChanged(moved))
        }

        batch.forEachIndexed { index, change ->
            host.apply(change.path, change.edits)?.let { why ->
                // The document refused it: this change and the ones after it are not applied (the ones before are;
                // designer and IDE are equal for each file again once the rest is sent back).
                val rest = batch.drop(index).map { it.path }.distinct()
                return refused(rest, "${name(change.path)}: $why", notChanged(listOf(change.path)))
            }
        }

        // A resource file the change leaves with no text (the undo of the change that created it) goes: an empty
        // .resx on disk would break the build, and the designer's own save removes such a file.
        for ((path, text) in after) {
            if (text.isEmpty() && before[path]?.isNotEmpty() == true && isResource(path) && !host.delete(path)) {
                return EditResult(true, log = listOf("${name(path)} was left empty: it could not be deleted."))
            }
        }

        // The designer and the IDE agree on the other files of the class it changed.
        after.filterKeys(::isPart).forEach { (path, text) -> synced[Messages.fileKey(path)] = text }
        return EditResult(true)
    }

    /**
     * A batch whose handling failed unexpectedly is a batch that was not applied: its files go back to the designer
     * as any refused change's. The log names the kind of failure, never its text.
     */
    fun failed(batch: List<ClientMessage.SourceChanged>, failure: Exception): EditResult {
        val paths = batch.map { it.path }.distinct()
        return refused(paths, "it failed unexpectedly (${failure.javaClass.simpleName})", notChanged(paths))
    }

    /**
     * What is said of changes that came behind a batch that was not applied, and are dropped: they were computed for
     * a text that never was.
     */
    fun dropped(changes: List<ClientMessage.SourceChanged>): List<String> = changes.map { it.path }.distinct().map {
        "The designer's change to ${name(it)} was not applied: a change before it was not."
    }

    private fun refused(paths: List<String>, why: String, warn: String) =
        EditResult(false, paths, listOf("The IDE did not apply the designer's change to ${names(paths)}: $why. The designer is set back to the IDE's text."), warn)

    /** The user's notice: neutral about the cause, which the IDE's own question and the log name. */
    private fun notChanged(paths: List<String>) =
        "${names(paths)} could not be changed in Rider: ${if (paths.size == 1) "it is" else "they are"} read-only, or ${if (paths.size == 1) "it" else "one"} changed at the same moment. The designer's last change was undone."

    companion object {
        /** A file's name, for the log and the notice: never its folders. */
        fun name(path: String): String = File(path.replace('\\', '/')).name

        fun names(paths: List<String>): String = paths.map(::name).distinct().joinToString(", ")

        /** The text after the edits, or null when one does not fit the text it is for. */
        fun fit(text: String, edits: List<TextEdit>): String? {
            var result = text
            for (edit in edits) {
                if (edit.start < 0 || edit.end < edit.start || edit.end > result.length) return null
                result = result.substring(0, edit.start) + edit.newText + result.substring(edit.end)
            }

            return result
        }
    }
}

/**
 * The designer's changes of one designer, taken in the order they arrive and outside the browser's callback that
 * brought them ([later] runs an action in a later turn of the UI thread). The changes that wait together are one
 * batch for the gate. After a batch that was not applied, the changes that came meanwhile, and during one more turn,
 * are dropped without being tried (they are the rest of the same change, or were computed for a text that never
 * was), and then the files go back to the page as reloads ([post]). The user is told once for refusals in a row
 * ([warn]), again after a change was applied. A batch whose handling throws is a refused one ([failure] gets what was
 * thrown, for the log's stack trace).
 */
class ChangeDrain(
    private val gate: EditGate,
    private val host: EditHost,
    private val later: (() -> Unit) -> Unit,
    private val post: (String) -> Unit,
    private val log: (String) -> Unit,
    private val warn: (String) -> Unit,
    private val failure: (Exception) -> Unit = {},
) {
    private val waiting = ArrayDeque<ClientMessage.SourceChanged>()

    /** A drain is on its way or at work: a change that arrives waits for it. */
    private var scheduled = false

    /** The user was told of a refusal and no change was applied since. */
    private var warned = false

    /** A change arrived (from any thread). */
    fun add(change: ClientMessage.SourceChanged) {
        synchronized(waiting) {
            waiting.add(change)
            if (scheduled) return
            scheduled = true
        }

        later(::drain)
    }

    private fun take(): List<ClientMessage.SourceChanged> = synchronized(waiting) { waiting.toList().also { waiting.clear() } }

    /** UI thread. */
    private fun drain() {
        val batch = take()
        val result = try {
            gate.apply(batch)
        } catch (e: Exception) {
            // Not left half-handled: the designer goes back to the IDE's text, through the same path as a refusal.
            failure(e)
            gate.failed(batch, e)
        } catch (e: Throwable) {
            synchronized(waiting) { scheduled = false }
            throw e
        }

        if (result.applied) {
            warned = false
            next()
            return
        }

        result.log.forEach(log)
        // One more turn: the rest of the same change may still be on its way.
        later {
            val dropped = take()
            gate.dropped(dropped).forEach(log)
            host.begin()
            for (path in (result.rollBack + dropped.map { it.path }).distinct()) {
                val text = try {
                    host.text(path)
                } catch (e: Exception) {
                    failure(e)
                    null
                }
                if (text != null) {
                    post(Messages.reload(path, text))
                    gate.reloaded(path, text)
                } else {
                    log("${EditGate.name(path)} could not be read: the designer may differ from the file until it is opened again.")
                }
            }

            result.warn?.takeIf { !warned }?.let {
                warned = true
                warn(it)
            }
            next()
        }
    }

    /** The changes that came meanwhile are the next batch. */
    private fun next() {
        synchronized(waiting) {
            if (waiting.isEmpty()) {
                scheduled = false
                return
            }
        }

        later(::drain)
    }
}
