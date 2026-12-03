// The IDE's state the designers follow: whether a .NET debug session runs (the
// designers are read-only meanwhile) and whether Rider builds (the servers hold their reload until the build's end).
// One per IDE project, which in Rider is the solution: a session or a build of any of its projects counts for all its
// designers. Also here: the IDE's side of applying a designer change (IdeEditHost, what EditGate asks).
package com.winformsnt.designer

import com.intellij.openapi.Disposable
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.command.WriteCommandAction
import com.intellij.openapi.components.Service
import com.intellij.openapi.editor.Document
import com.intellij.openapi.editor.ReadOnlyFragmentModificationException
import com.intellij.openapi.editor.ReadOnlyModificationException
import com.intellij.openapi.fileEditor.FileDocumentManager
import com.intellij.openapi.project.Project
import com.intellij.openapi.vfs.LocalFileSystem
import com.intellij.openapi.vfs.ReadonlyStatusHandler
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.util.messages.Topic
import com.intellij.xdebugger.XDebugProcess
import com.intellij.xdebugger.XDebuggerManager
import com.intellij.xdebugger.XDebuggerManagerListener

/** Hears of a change of the IDE's state the designers follow. Called on the thread that changed it: any thread. */
interface DesignerHostListener {
    /** The first .NET debug session started, or the last one ended. */
    fun debuggingChanged(debugging: Boolean) = Unit

    /** Rider's build began or ended. */
    fun buildingChanged(building: Boolean) = Unit

    companion object {
        @JvmField
        val TOPIC: Topic<DesignerHostListener> = Topic.create("WinForms NT Designer host state", DesignerHostListener::class.java)
    }
}

@Service(Service.Level.PROJECT)
class DesignerHost(private val project: Project) : Disposable {
    /** What the designers were told last of the debugger. */
    private val toldDebugging = Told()
    private val toldBuilding = Told()

    /**
     * A .NET debug session runs. Read from the debugger's sessions as they are now, not counted from its events: a
     * session whose end was never told (or told before its start) cannot leave the designers read-only for good.
     */
    val debugging: Boolean get() = debugging(null)

    /** Rider builds (told by RiderBackend; never in an IDE whose builds the plugin cannot see). */
    @Volatile
    var building = false
        private set

    init {
        // The debugger's events only say when to look again; they may come on any thread.
        project.messageBus.connect(this).subscribe(XDebuggerManager.TOPIC, object : XDebuggerManagerListener {
            override fun processStarted(debugProcess: XDebugProcess) = look(null)

            // The process that stopped may still be among the sessions while its end is told.
            override fun processStopped(debugProcess: XDebugProcess) = look(debugProcess)
        })
        // The sessions that run already (the service is made with the first designer, or with the project).
        toldDebugging.set(debugging)
    }

    /** Whether a .NET session runs, [ended] apart. Read-only for .NET sessions only: Rider also debugs scripts and browsers. */
    private fun debugging(ended: XDebugProcess?): Boolean {
        if (project.isDisposed) return false
        return XDebuggerManager.getInstance(project).debugSessions.any { session ->
            val process = session.debugProcess
            !session.isStopped && process !== ended && HostState.isDotNetDebugProcess(generateSequence<Class<*>>(process.javaClass) { it.superclass }.map { it.name })
        }
    }

    private fun look(ended: XDebugProcess?) {
        val now = debugging(ended)
        if (toldDebugging.set(now)) publish { it.debuggingChanged(now) }
    }

    /** Rider's build began or ended. */
    fun building(now: Boolean) {
        building = now
        if (toldBuilding.set(now)) publish { it.buildingChanged(now) }
    }

    private fun publish(tell: (DesignerHostListener) -> Unit) {
        if (!project.isDisposed) tell(project.messageBus.syncPublisher(DesignerHostListener.TOPIC))
    }

    override fun dispose() = Unit
}

/**
 * The IDE's side of a designer change (EditGate asks, on the UI thread): the files' documents, the IDE's question for
 * read-only files (ReadonlyStatusHandler: clearing the read-only status, or the version control's check-out), and
 * the write command, one undo step per change.
 */
internal class IdeEditHost(private val project: Project, private val debuggingNow: () -> Boolean) : EditHost {
    /** Above zero while a change is written: the documents' changes then are the designer's own. */
    var applying = 0
        private set

    /** The files of the batch's paths, each looked up (and refreshed) once per batch. */
    private val files = HashMap<String, VirtualFile?>()

    override val debugging: Boolean get() = debuggingNow()

    override fun begin() = files.clear()

    private fun file(path: String): VirtualFile? =
        files.getOrPut(path) { LocalFileSystem.getInstance().refreshAndFindFileByPath(path.replace('\\', '/')) }?.takeIf { it.isValid }

    override fun exists(path: String): Boolean = file(path) != null

    private fun document(path: String): Document? {
        // Found (and refreshed) outside the read action.
        val file = file(path) ?: return null
        return ApplicationManager.getApplication().runReadAction<Document?> { FileDocumentManager.getInstance().getDocument(file) }
    }

    override fun text(path: String): String? = document(path)?.let { document -> ApplicationManager.getApplication().runReadAction<String> { document.text } }

    override fun unsaved(path: String): Boolean = document(path)?.let { FileDocumentManager.getInstance().isDocumentUnsaved(it) } ?: false

    override fun ensureWritable(paths: List<String>): List<String> {
        val files = paths.mapNotNull { path -> file(path)?.let { path to it } }
        if (files.isEmpty()) return emptyList()
        val status = ReadonlyStatusHandler.getInstance(project).ensureFilesWritable(files.map { it.second })
        if (!status.hasReadonlyFiles()) return emptyList()
        val readOnly = status.readonlyFiles.toSet()
        return files.filter { it.second in readOnly }.map { it.first }.ifEmpty { paths }
    }

    override fun create(path: String): Boolean {
        val target = java.io.File(path)
        val folder = target.parentFile?.let { LocalFileSystem.getInstance().refreshAndFindFileByPath(it.path.replace('\\', '/')) } ?: return false
        return try {
            applying++
            val made = WriteCommandAction.writeCommandAction(project).withName("Designer Change").compute<VirtualFile, java.io.IOException> { folder.createChildData(this, target.name) }
            files[path] = made
            true
        } catch (e: java.io.IOException) {
            false
        } finally {
            applying--
        }
    }

    override fun delete(path: String): Boolean {
        val file = file(path) ?: return true
        return try {
            applying++
            WriteCommandAction.writeCommandAction(project).withName("Designer Change").run<java.io.IOException> { file.delete(this) }
            files[path] = null
            true
        } catch (e: java.io.IOException) {
            false
        } finally {
            applying--
        }
    }

    override fun apply(path: String, edits: List<TextEdit>): String? {
        val document = document(path) ?: return "it could not be opened in the IDE"
        if (!document.isWritable) return "its document is read-only"
        var failure: String? = null
        applying++
        try {
            WriteCommandAction.runWriteCommandAction(project, "Designer Change", null, {
                try {
                    for (edit in edits) {
                        document.replaceString(edit.start, edit.end, edit.newText)
                    }
                } catch (e: ReadOnlyModificationException) {
                    failure = "its document is read-only"
                } catch (e: ReadOnlyFragmentModificationException) {
                    failure = "a part of it may not be edited"
                } catch (e: IndexOutOfBoundsException) {
                    failure = "the change does not fit its text"
                }
            })
        } finally {
            applying--
        }

        return failure
    }
}
