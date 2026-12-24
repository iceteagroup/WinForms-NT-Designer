// The designer as an editor tab (Phase 11): a JCEF browser on the project's designer server, beside the code
// editor. The IDE keeps the text: the designer's changes are applied to the IDE's documents in a write command (one
// undo step each), and other changes of the form's files are sent back to the designer as reloads. A designer whose
// server stopped, or did not start, says so above the browser and offers Restart (as in Visual Studio).
// A page that is ready is sent the designer options, and again when they change; a designer whose server starts
// again because its start options changed follows it. A page is also told when a .NET debug session makes
// the designers read-only and when Rider builds, and a change the IDE does not take is rolled back.
package com.winformsnt.designer

import com.intellij.openapi.Disposable
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.editor.Document
import com.intellij.openapi.editor.event.DocumentEvent
import com.intellij.openapi.editor.event.DocumentListener
import com.intellij.openapi.fileEditor.FileDocumentManager
import com.intellij.openapi.fileEditor.FileDocumentManagerListener
import com.intellij.openapi.fileEditor.FileEditor
import com.intellij.openapi.fileEditor.FileEditorLocation
import com.intellij.openapi.fileEditor.FileEditorPolicy
import com.intellij.openapi.fileEditor.FileEditorProvider
import com.intellij.openapi.fileEditor.FileEditorState
import com.intellij.openapi.project.DumbAware
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.Disposer
import com.intellij.openapi.util.UserDataHolderBase
import com.intellij.openapi.vfs.LocalFileSystem
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.openapi.fileTypes.PlainTextFileType
import com.intellij.testFramework.LightVirtualFile
import com.intellij.ui.jcef.JBCefApp
import com.intellij.ui.jcef.JBCefBrowser
import com.intellij.ui.jcef.JBCefBrowserBase
import com.intellij.ui.jcef.JBCefJSQuery
import com.intellij.ui.components.JBLabel
import org.cef.browser.CefBrowser
import org.cef.browser.CefFrame
import org.cef.handler.CefLoadHandlerAdapter
import java.awt.BorderLayout
import java.awt.FlowLayout
import java.beans.PropertyChangeListener
import java.net.URLEncoder
import java.nio.charset.StandardCharsets
import javax.swing.JButton
import javax.swing.JComponent
import javax.swing.JPanel

const val EDITOR_TYPE_ID = "winforms-nt-designer"

private val LOG = com.intellij.openapi.diagnostic.Logger.getInstance("WinFormsNT.Designer")

/**
 * A browser for the designer's pages, in a native window: the IDE's default off-screen browser showed no
 * cursor changes (resize handles, splitters), no tooltips and no HTML drag and drop in Rider; a windowed one gets them
 * from the system.
 */
internal fun designerBrowser(): JBCefBrowser = JBCefBrowser.createBuilder().setOffScreenRendering(false).build()

/**
 * The reloads a designer page gets when it is ready: each of the form's files, its culture files included
 *, whose document in the IDE is not saved, since the server read the files on disk. A page that starts, or starts again after its server stopped, so
 * shows the unsaved form.
 */
internal fun unsavedReloads(formPath: String): List<String> = ApplicationManager.getApplication().runReadAction<List<String>> {
    val documents = FileDocumentManager.getInstance()
    (Messages.designFiles(formPath) + Messages.cultureFiles(formPath)).mapNotNull { path ->
        val file = LocalFileSystem.getInstance().findFileByPath(path.replace('\\', '/')) ?: return@mapNotNull null
        val document = documents.getCachedDocument(file)?.takeIf { documents.isDocumentUnsaved(it) } ?: return@mapNotNull null
        Messages.reload(file.path, document.text)
    }
}

/**
 * A designer as a tab of its own ("Form1 · WinForms NT Designer"). Rider may not show this plugin's tab on a
 * form's file (it has its own WinForms designer there), so Open in WinForms NT Designer opens the form in this file
 * instead: a tab that is only the designer. Its name has no ".cs" and no "[Design]", and it is plain text, so no C# or
 * WinForms editor of the IDE takes it (Rider's own designer took "Form1.cs [Design]").
 */
class DesignerVirtualFile(val form: VirtualFile) :
    LightVirtualFile("${form.nameWithoutExtension.removeSuffix(".Designer")} · WinForms NT Designer", PlainTextFileType.INSTANCE, "") {
    init {
        isWritable = false
    }
}

/** What happened to the designer tabs the IDE was asked to open: shown when one does not open. */
object TabDiagnostics {
    @Volatile var asked = 0
    @Volatile var created = 0
    @Volatile var error: Throwable? = null

    fun describe() = "the IDE asked this plugin for the designer $asked time(s), it made $created" + (error?.let { "; error: $it" } ?: "")
}

/** The editor of a {@link DesignerVirtualFile}: the designer alone, no text editor beside it. */
class DesignerTabEditorProvider : FileEditorProvider, DumbAware {
    override fun accept(project: Project, file: VirtualFile): Boolean {
        if (file is DesignerVirtualFile) TabDiagnostics.asked++
        return file is DesignerVirtualFile
    }

    override fun createEditor(project: Project, file: VirtualFile): FileEditor = try {
        DesignerFileEditor(project, file).also { TabDiagnostics.created++ }
    } catch (e: Throwable) {
        TabDiagnostics.error = e
        LOG.warn("WinForms NT Designer: the designer tab of ${file.name} could not be created", e)
        throw e
    }

    override fun getEditorTypeId() = "winforms-nt-designer-tab"

    override fun getPolicy() = FileEditorPolicy.HIDE_DEFAULT_EDITOR
}

class DesignerFileEditorProvider : FileEditorProvider, DumbAware {
    override fun accept(project: Project, file: VirtualFile) = file.isInLocalFileSystem && Messages.isWinFormsNTForm(file.path)

    override fun createEditor(project: Project, file: VirtualFile): FileEditor = DesignerFileEditor(project, file)

    override fun getEditorTypeId() = EDITOR_TYPE_ID

    override fun getPolicy() = FileEditorPolicy.PLACE_AFTER_DEFAULT_EDITOR
}

/** Which designer of a project wrote the status bar's info last (SelectionStatus's owner token). */
private val SELECTION_OWNER = com.intellij.openapi.util.Key.create<Any>("WinFormsNT.Designer.SelectionOwner")

class DesignerFileEditor(private val project: Project, private val file: VirtualFile) : UserDataHolderBase(), FileEditor {
    /** The form's own file (a designer tab of its own stands for it). */
    private val formPath = (file as? DesignerVirtualFile)?.form?.path ?: file.path
    /** Why the designer cannot show (no JCEF, or the browser failed to start): shown in the tab and logged. */
    private var failure: String? = null
    private val browser: JBCefBrowser? = try {
        if (JBCefApp.isSupported()) designerBrowser() else null.also { failure = "The designer needs JCEF (the IDE's embedded browser), which this IDE does not support." }
    } catch (e: LinkageError) {
        // 2026.2 and later: JCEF is the Web Browser (JCEF) plugin, which must be enabled.
        LOG.warn("WinForms NT Designer: JCEF is not available", e)
        failure = "The designer needs the IDE's embedded browser: enable the \"Web Browser (JCEF)\" plugin (Settings > Plugins > Installed), then restart."
        null
    } catch (e: Throwable) {
        LOG.warn("WinForms NT Designer: the embedded browser could not start", e)
        failure = "The designer's embedded browser could not start: $e"
        null
    }
    /** What happened (starting, a failed start, a stopped server), above the browser, with Restart under it. */
    // A text area that is not edited: it wraps a long status over the lines its width needs.
    private val status = com.intellij.ui.components.JBTextArea().apply {
        isEditable = false
        isOpaque = false
        lineWrap = true
        wrapStyleWord = true
        font = com.intellij.util.ui.JBUI.Fonts.label()
        border = com.intellij.util.ui.JBUI.Borders.empty(12, 16)
    }
    /** The row of Restart: hidden as a whole, so that it takes no height without the button. */
    private val restartRow = JPanel(FlowLayout(FlowLayout.LEFT, 12, 0)).apply {
        border = com.intellij.util.ui.JBUI.Borders.emptyBottom(12)
        add(JButton(Messages.RESTART).apply { addActionListener { restart() } })
    }
    private val statusPanel = JPanel(BorderLayout()).apply {
        add(status, BorderLayout.CENTER)
        add(restartRow, BorderLayout.SOUTH)
        isVisible = false
    }
    private val component: JComponent = browser?.let {
        JPanel(BorderLayout()).apply {
            add(statusPanel, BorderLayout.NORTH)
            add(it.component, BorderLayout.CENTER)
        }
    } ?: JBLabel(failure ?: "The designer could not start.")
    /** What the designer shows: starting, its page, a stopped or failed server (DesignerState). */
    private val state = DesignerState<RunningServer>()
    @Volatile
    private var disposed = false
    private val files = Messages.designFiles(formPath).map { Messages.fileKey(it) }.toSet()
    /** The documents the designer hears of: the form's three files, its XAML file and its culture files (F.it.resx). */
    private fun follows(path: String) = Messages.fileKey(path) in files || Messages.isCultureFile(formPath, path)
    /** The IDE's side of the designer's changes, and what becomes of them. */
    private val edits = IdeEditHost(project) { project.getService(DesignerHost::class.java).debugging }
    private val gate = EditGate(edits, Messages.designFiles(formPath))
    private val changes = ChangeDrain(
        gate,
        edits,
        // Write-safe (the default modality: not under a dialog), and not after the project is gone.
        later = { action -> ApplicationManager.getApplication().invokeLater({ action() }, project.disposed) },
        post = { post(it) },
        log = { LOG.info("WinForms NT Designer: $it") },
        warn = { com.intellij.notification.Notification("WinForms NT Designer", "WinForms NT Designer", it, com.intellij.notification.NotificationType.WARNING).notify(project) },
        failure = { LOG.warn("WinForms NT Designer: a change of the designer could not be applied", it) },
    )

    /** The page's primary selection in the IDE's status bar, while this designer's tab is the selected editor. */
    private val selection = SelectionStatus(object : SelectionStatus.Bar {
        private fun bar() = if (project.isDisposed) null else com.intellij.openapi.wm.WindowManager.getInstance().getStatusBar(project)

        override fun shown(): String? = bar()?.let { it.info ?: "" }

        // The designer of the project that set the info last: the status bar does not say who wrote its text.
        override fun owner(): Any? = project.getUserData(SELECTION_OWNER)

        override fun show(text: String, owner: Any?) {
            bar()?.setInfo(text, "WinForms NT Designer")
            project.putUserData(SELECTION_OWNER, owner)
        }
    })

    /**
     * Runs what only draws or tells the page (no document is touched) on the UI thread, also while a dialog is open:
     * the settings are applied from one, and its designers follow at once, not when it closes.
     */
    private fun ui(action: () -> Unit) = ApplicationManager.getApplication().invokeLater({ if (!disposed) action() }, com.intellij.openapi.application.ModalityState.any())

    /** The project's designer server, once started; null again when it stopped. */
    val server: RunningServer? get() = state.server

    /** The designed document's id on the server, once the client is ready (the tool windows attach to it). */
    val documentId: Int? get() = state.documentId

    init {
        try {
            browser?.let { start(it) }
        } catch (e: Throwable) {
            // Shown in the tab, and in the IDE's log (Help > Show Log) with its stack trace.
            LOG.warn("WinForms NT Designer: the designer of $formPath could not start", e)
            browser?.loadHTML("<html><body><p>The designer could not start: ${e.toString().replace("<", "&lt;")}</p><p>Help &gt; Show Log has the details (search for WinForms NT Designer).</p></body></html>")
        }
    }

    private fun start(browser: JBCefBrowser) {
        Disposer.register(this, browser)
        // The client sends with window.winformsNTHost.send(json); the plugin answers with window.winformsNTReceive(message).
        val query = JBCefJSQuery.create(browser as JBCefBrowserBase)
        Disposer.register(this, query)
        query.addHandler { json ->
            when (val message = Messages.parse(json)) {
                // Also from a page whose server has just stopped: it is the user's last change, and the IDE's documents
                // are what the next server gets. Every other message of a page that is gone is dropped.
                // Applied in a later turn of the UI thread, not inside the browser's callback (the IDE may ask about
                // a read-only file), the changes that wait together as one.
                is ClientMessage.SourceChanged -> if (!project.isDisposed) changes.add(message)
                is ClientMessage.OpenFile -> ApplicationManager.getApplication().invokeLater { if (server != null) openFile(message) }
                is ClientMessage.OpenDesigner -> ApplicationManager.getApplication().invokeLater { if (server != null) openDesigner(message) }
                is ClientMessage.ShowToolWindow -> ApplicationManager.getApplication().invokeLater {
                    if (server == null) return@invokeLater
                    val id = mapOf("toolbox" to "WinForms NT Toolbox", "properties" to "WinForms NT Properties", "outline" to "WinForms NT Outline")[message.panel]
                    id?.let { com.intellij.openapi.wm.ToolWindowManager.getInstance(project).getToolWindow(it) }?.let {
                        // The toolbar's panel buttons (toggle) hide a tool window that is on screen.
                        if (message.toggle && it.isVisible) {
                            it.hide()
                        } else {
                            it.isShowStripeButton = true
                            it.activate(null)
                        }
                    }
                }
                // The page asks for the IDE's look before its form is open.
                is ClientMessage.ViewReady -> ApplicationManager.getApplication().invokeLater {
                    if (disposed) return@invokeLater
                    post(ThemeColors.message())
                    // A page from its start: the build line its last page left (a page loaded again while its build
                    // ran) is no page's any more. The new page says its own next.
                    if (!project.isDisposed) BuildProgressTasks.of(project).set(this, null, false)
                }
                // The page lost its connection and the user asks for the designer again: the designer's own
                // start (a new page; a new server when the project's has stopped). Not from a page that is gone.
                is ClientMessage.Restart -> ui {
                    // A page that lost its server lost its dialog with it: Rider's frame takes input again.
                    NativeDialogOwner.releaseAll()
                    if (server != null) {
                        browser.loadHTML("<html><body></body></html>")
                        startServer(browser, "The designer lost its connection: it starts again...")
                        project.getService(DesignerToolWindows::class.java).changed()
                    }
                }
                is ClientMessage.Ready -> {
                    ApplicationManager.getApplication().invokeLater {
                        // Not from a page that is gone: the tool windows would attach to a server that stopped.
                        if (disposed || !state.ready(message.documentId)) return@invokeLater
                        // The page listens from now on: the IDE's theme, with its colors and font.
                        post(ThemeColors.message())
                        // The server read the files on disk: the form's documents edited and not saved go to it (at the
                        // first start, and after a restart).
                        unsavedReloads(formPath).forEach { post(it) }
                        // And the other files of the class the designer changed before, for the same reason.
                        edits.begin()
                        for (part in gate.parts()) {
                            if (edits.unsaved(part)) {
                                edits.text(part)?.let { text ->
                                    post(Messages.reload(part, text))
                                    gate.reloaded(part, text)
                                }
                            }
                        }
                        // And the host's state, on every ready: a new page and a new server know nothing of it.
                        hostMessages().forEach { post(it) }
                        project.getService(DesignerToolWindows::class.java).changed()
                        DesignerToolWindows.showOnce(project)
                    }
                }
                // The primary selection, for the status bar: this designer's own document's only, on the UI thread.
                is ClientMessage.SelectionBounds -> ui {
                    if (state.documentId == message.documentId) selection.selection(SelectionStatus.text(message))
                }
                // Where the server's build is: the page has no status line; the IDE's progress shows it, with
                // Cancel when the page can cancel it. Also before the document is open (the first build).
                is ClientMessage.BuildProgress -> ui {
                    if (server != null || message.text == null) BuildProgressTasks.of(project).set(this, message.text, message.cancellable)
                }
                // What the page has to say that nothing else shows (a refused request): the IDE's notification.
                is ClientMessage.Notice -> ui { if (server != null) notice(message) }
                is ClientMessage.NativeDialog -> ui { NativeDialogOwner.own(message.handle, com.intellij.openapi.wm.WindowManager.getInstance().getFrame(project)) }
                is ClientMessage.NativeDialogClosed -> ui { NativeDialogOwner.closed(message.handle) }
                // Ctrl+S in the designer: the form's documents are saved, as Rider's Save would; the save
                // tells the page (beforeDocumentSaving). Nothing unsaved: the page still hears that the files are saved.
                is ClientMessage.SaveRequested -> ui {
                    if (disposed) return@ui
                    val manager = FileDocumentManager.getInstance()
                    val unsaved = Messages.designFiles(formPath).mapNotNull { path -> LocalFileSystem.getInstance().findFileByPath(path)?.let { manager.getCachedDocument(it) } }
                        .filter { manager.isDocumentUnsaved(it) }
                    if (unsaved.isEmpty()) post(Messages.save()) else unsaved.forEach { manager.saveDocument(it) }
                }
                // Once per page: the file's name only, never its path's folders or its text.
                is ClientMessage.Timings -> LOG.info("WinForms NT Designer: " + Options.timingsText(java.io.File(formPath).name, message.openMs, message.firstFrameMs, message.protocolVersion, message.serverVersion))
                else -> Unit
            }
            null
        }
        browser.jbCefClient.addLoadHandler(object : CefLoadHandlerAdapter() {
            override fun onLoadEnd(cefBrowser: CefBrowser, frame: CefFrame, httpStatusCode: Int) {
                if (frame.isMain) {
                    cefBrowser.executeJavaScript("window.winformsNTHost = { send: function(json) { ${query.inject("json")} } };", cefBrowser.url, 0)
                }
            }
        }, browser.cefBrowser)

        // Other changes of the form's documents (typing, the IDE's undo, VCS) go back to the designer; saves too.
        val listener = object : DocumentListener {
            override fun documentChanged(event: DocumentEvent) {
                val changed = FileDocumentManager.getInstance().getFile(event.document) ?: return
                if (edits.applying == 0 && follows(changed.path)) {
                    post(Messages.reload(changed.path, event.document.text))
                }
            }
        }
        com.intellij.openapi.editor.EditorFactory.getInstance().eventMulticaster.addDocumentListener(listener, this)
        // The IDE's theme changed: the page follows it, and its panels take the new colors.
        ApplicationManager.getApplication().messageBus.connect(this).subscribe(com.intellij.ide.ui.LafManagerListener.TOPIC, com.intellij.ide.ui.LafManagerListener {
            if (!disposed) post(ThemeColors.message())
        })
        // A form file changed on disk that Rider has no document of (another tool, git): its text goes to the
        // designer as a typed change would. One with a document is reloaded by Rider, which the listener above hears.
        project.messageBus.connect(this).subscribe(com.intellij.openapi.vfs.VirtualFileManager.VFS_CHANGES, object : com.intellij.openapi.vfs.newvfs.BulkFileListener {
            override fun after(events: List<com.intellij.openapi.vfs.newvfs.events.VFileEvent>) {
                for (event in events) {
                    val changed = event.file ?: continue
                    if ((event is com.intellij.openapi.vfs.newvfs.events.VFileContentChangeEvent || event is com.intellij.openapi.vfs.newvfs.events.VFileCreateEvent)
                        && !disposed && edits.applying == 0 && follows(changed.path) && FileDocumentManager.getInstance().getCachedDocument(changed) == null
                    ) {
                        val text = runCatching { String(changed.contentsToByteArray(), Charsets.UTF_8).removePrefix("\uFEFF") }.getOrNull() ?: continue
                        post(Messages.reload(changed.path, text))
                    }
                }
            }
        })
        ApplicationManager.getApplication().messageBus.connect(this).subscribe(FileDocumentManagerListener.TOPIC, object : FileDocumentManagerListener {
            override fun beforeDocumentSaving(document: Document) {
                if (FileDocumentManager.getInstance().getFile(document)?.path?.let { follows(it) } == true) {
                    // Told once the save has written the file: the server builds again on a save while the build
                    // is broken, and reads the sources from disk. The write runs in this same UI event, after this call.
                    ApplicationManager.getApplication().invokeLater { if (!disposed) post(Messages.save()) }
                }
            }
        })

        // The project's server exited without being stopped, or starts again with other options, or the
        // settings were applied: told on a background thread.
        project.messageBus.connect(this).subscribe(DesignerServerListener.TOPIC, object : DesignerServerListener {
            override fun serverExited(server: RunningServer, exitCode: Int) {
                ApplicationManager.getApplication().invokeLater { serverStopped(server, exitCode) }
            }

            // (Not named as the listener's own function: that one would be called, again and again.)
            override fun serverRestarting(csproj: java.io.File, reason: String) = ui { followRestart(csproj, reason) }

            override fun settingsApplied(before: DesignerOptions, after: DesignerOptions) = ui {
                // A designer whose last start failed starts again: the change may be what it needed (a server
                // file, a log file). One whose server had run and stopped stays the user's Restart.
                if (state.startFailed) {
                    startServer(browser)
                } else if (state.documentId != null) {
                    Options.settingsChange(before, after)?.let { post(it) }
                }
            }
        })

        // The debugger's and the build's state: told on any thread; a page that is ready hears of it (one
        // that is not gets the state with its ready).
        project.messageBus.connect(this).subscribe(DesignerHostListener.TOPIC, object : DesignerHostListener {
            override fun debuggingChanged(debugging: Boolean) = ui {
                if (state.documentId != null) post(HostState.readOnlyMessage(debugging))
            }

            override fun buildingChanged(building: Boolean) = ui {
                if (state.documentId != null) post(Messages.buildState(building))
            }
        })

        startServer(browser)
    }

    /**
     * What a page is told of the IDE's state when it is ready: the designer options, read-only while a .NET
     * debug session runs, and that Rider builds.
     */
    private fun hostMessages(): List<String> {
        val host = project.getService(DesignerHost::class.java)
        return HostState.readyMessages(DesignerSettings.instance().designerOptions(), host.debugging, host.building)
    }

    /**
     * The project's server was stopped to start again with other options: a designer that has a server, or
     * waits for one, leaves its page and starts on the new server; the form's unsaved changes go to it when its page
     * is ready. One that shows Restart has no server to follow. UI thread.
     */
    private fun followRestart(csproj: java.io.File, reason: String) {
        if (disposed || !state.follows || Messages.findProject(formPath) != csproj) {
            return
        }

        browser?.let {
            it.loadHTML("<html><body></body></html>")
            startServer(it, Options.restartingStatus(csproj.name, reason))
        }
        // The tool windows let go of the document.
        project.getService(DesignerToolWindows::class.java).changed()
    }

    /**
     * Starts the designer: the project's server (a new one when the last one stopped) and its page. [status] is what
     * is said meanwhile, when it is not the first start's text.
     */
    private fun startServer(browser: JBCefBrowser, status: String? = null) {
        val csproj = Messages.findProject(formPath)
        if (csproj == null) {
            state.cannotStart("This file is not in a .NET project (no .csproj or .vbproj above it).")
            render()
            return
        }

        val start = state.begin(status ?: "Starting the designer for ${csproj.name}...")
        render()
        // The last page's selection leaves the status bar with it, and its build's line the IDE's progress.
        ui {
            if (state.documentId == null) {
                selection.selection(null)
                BuildProgressTasks.of(project).set(this, null, false)
            }
        }
        // The server starts off the UI thread (it builds the project the first time).
        ApplicationManager.getApplication().executeOnPooledThread {
            try {
                val server = project.getService(DesignerServers::class.java).get(csproj)
                if (disposed || !state.started(start, server)) {
                    return@executeOnPooledThread
                }

                if (!server.process.isAlive) {
                    // It exited before this designer took it: its exit was told too early to be heard here.
                    val code = runCatching { server.process.exitValue() }.getOrNull()
                    ApplicationManager.getApplication().invokeLater { serverStopped(server, code) }
                    return@executeOnPooledThread
                }

                val open = URLEncoder.encode(formPath, StandardCharsets.UTF_8)
                val theme = if (com.intellij.ui.JBColor.isBright()) "light" else "dark"
                // With the tool windows, the page leaves its toolbox, properties and outline to them.
                val panels = if (DesignerSettings.instance().state.toolWindows) "&panels=hidden" else ""
                browser.loadURL("http://127.0.0.1:${server.port}/?open=$open&host=rider&status=host&theme=$theme$panels#token=${server.token}")
                if (state.shown(start)) {
                    render()
                }
            } catch (e: SupersededStart) {
                // The server was stopped to start again before it listened (the settings changed): nothing failed.
                // When the restart was not heard here first, this start is still the latest: it starts again.
                ApplicationManager.getApplication().invokeLater {
                    if (!disposed && state.isCurrent(start)) startServer(browser, Options.restartingStatus(csproj.name, e.reason))
                }
            } catch (e: Exception) {
                // A failed start (no server file, no dotnet, the start timeout): said above the browser, with Restart.
                LOG.warn("WinForms NT Designer: the designer of $formPath could not start", e)
                if (state.failed(start, Messages.startFailedText(e))) {
                    render()
                }
            }
        }
    }

    /**
     * The project's server exited without being stopped: the page is gone with it; the designer says so and
     * offers Restart. Never automatic: a form whose code ends the server on every load must not loop. The form's
     * changes stay in the IDE's documents and go to the new server when its page is ready. UI thread.
     */
    private fun serverStopped(exited: RunningServer, exitCode: Int?) {
        if (disposed || !state.stopped(exited, Messages.stoppedText(exitCode))) {
            return
        }

        browser?.loadHTML("<html><body></body></html>")
        render()
        // The page's selection leaves the status bar with it, and its build's line the IDE's progress.
        selection.selection(null)
        ui { BuildProgressTasks.of(project).set(this, null, false) }
        // The tool windows let go of the document.
        project.getService(DesignerToolWindows::class.java).changed()
    }

    /** Restart the designer: a new server (the next use of the project starts one) and a new page. */
    private fun restart() {
        if (!disposed && state.canRestart) {
            browser?.let { startServer(it) }
        }
    }

    /** Draws the state's status above the browser, or hides it (from any thread). */
    private fun render() = ui {
        val text = state.status
        status.text = text ?: ""
        restartRow.isVisible = state.canRestart
        statusPanel.isVisible = text != null
        statusPanel.revalidate()
        statusPanel.repaint()
    }

    /** Opens one of the project's files in a code editor (View Code, an event handler), at the line when given. */
    /** An agent's open_document: the form in the designer, only a file of the form's project. */
    fun openDesigner(message: ClientMessage.OpenDesigner) {
        val csproj = Messages.findProject(formPath) ?: return
        val code = message.path.replace(Regex("""\.Designer\.(cs|vb)$""", RegexOption.IGNORE_CASE)) { ".${it.groupValues[1]}" }
        val target = Messages.projectFile(csproj.parentFile, code) ?: return
        val virtual = LocalFileSystem.getInstance().refreshAndFindFileByIoFile(target) ?: return
        OpenDesignerAction.open(project, virtual)
    }

    fun openFile(message: ClientMessage.OpenFile) {
        val csproj = Messages.findProject(formPath) ?: return
        val target = Messages.projectFile(csproj.parentFile, message.path) ?: return
        val virtual = LocalFileSystem.getInstance().refreshAndFindFileByIoFile(target) ?: return
        val line = maxOf(message.line - 1, 0)
        // The caret goes to the column the message names (an error page's place), or else after the line's
        // indentation (RS-F06), where a handler's first statement is typed.
        val column = if (message.column > 0) message.column - 1 else com.intellij.openapi.fileEditor.FileDocumentManager.getInstance().getDocument(virtual)?.let { document ->
            if (line >= document.lineCount) 0 else {
                val text = document.charsSequence.subSequence(document.getLineStartOffset(line), document.getLineEndOffset(line))
                text.indexOfFirst { it != ' ' && it != '\t' }.let { if (it < 0) text.length else it }
            }
        } ?: 0
        com.intellij.openapi.fileEditor.OpenFileDescriptor(project, virtual, line, column).navigate(true)
    }

    /** Sends a message (JSON) to the web client. */
    fun post(json: String) {
        browser?.cefBrowser?.executeJavaScript("window.winformsNTReceive && window.winformsNTReceive($json);", browser.cefBrowser.url, 0)
    }

    override fun getComponent() = component

    /** Where the page is drawn (the browser's component), or null without a browser: a drag is carried to it. */
    val page: JComponent? get() = browser?.component

    override fun getPreferredFocusedComponent(): JComponent = browser?.component ?: component

    override fun getName() = "WinForms NT Designer"

    /**
     * The tab was selected: the designer the user works in, for the MCP tools; the status bar shows its
     * selection.
     */
    override fun selectNotify() {
        post(Messages.active())
        selection.selected(true)
    }

    /** The tab was left: the status bar no longer shows this designer's selection. */
    override fun deselectNotify() = selection.selected(false)

    override fun getFile() = file

    override fun setState(state: FileEditorState) = Unit

    override fun isModified() = false

    override fun isValid() = file.isValid

    override fun addPropertyChangeListener(listener: PropertyChangeListener) = Unit

    override fun removePropertyChangeListener(listener: PropertyChangeListener) = Unit

    override fun getCurrentLocation(): FileEditorLocation? = null

    override fun dispose() {
        disposed = true
        // A designer closed with a native dialog open (macOS, Linux) leaves Rider's frame usable.
        ApplicationManager.getApplication().invokeLater { NativeDialogOwner.releaseAll() }
        // A closed designer's selection leaves the status bar, on the UI thread (where the IDE disposes editors).
        val application = ApplicationManager.getApplication()
        // And its build's line the IDE's progress.
        val gone = {
            selection.selected(false)
            if (!project.isDisposed) BuildProgressTasks.of(project).set(this, null, false)
        }
        if (application.isDispatchThread) {
            gone()
        } else {
            application.invokeLater(gone, com.intellij.openapi.application.ModalityState.any())
        }
    }

    /** A notice of the page, or of a tool window's page of this designer: a notification of the IDE's. */
    fun notice(message: ClientMessage.Notice) {
        if (project.isDisposed) return
        val type = if (message.severity == "error") com.intellij.notification.NotificationType.ERROR else com.intellij.notification.NotificationType.INFORMATION
        // The content is HTML to the IDE: the page's text is text in it.
        com.intellij.notification.Notification("WinForms NT Designer", "WinForms NT Designer", Messages.noticeHtml(message.message), type).notify(project)
    }
}
