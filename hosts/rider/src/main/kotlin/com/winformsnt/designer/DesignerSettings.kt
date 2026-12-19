package com.winformsnt.designer

import com.intellij.ide.plugins.PluginManagerCore
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.components.PersistentStateComponent
import com.intellij.openapi.components.State
import com.intellij.openapi.components.Storage
import com.intellij.openapi.extensions.PluginId
import com.intellij.openapi.options.Configurable
import com.intellij.openapi.options.ConfigurationException
import com.intellij.openapi.ui.ComboBox
import com.intellij.ui.JBIntSpinner
import com.intellij.ui.components.JBCheckBox
import com.intellij.ui.components.JBTextField
import com.intellij.util.messages.Topic
import com.intellij.util.ui.FormBuilder
import java.io.File
import javax.swing.JComponent

/** Hears of a change of the plugin's settings, when the settings page is applied. */
interface DesignerSettingsListener {
    /** Called on the thread that applied them (the UI thread, from the settings page; any, for a file): nothing slow here. */
    fun settingsChanged(before: DesignerSettings.State, after: DesignerSettings.State)

    companion object {
        @JvmField
        val TOPIC: Topic<DesignerSettingsListener> = Topic.create("WinForms NT Designer settings changed", DesignerSettingsListener::class.java)
    }
}

/**
 * The plugin's settings. What a server is started with (the server's dll, empty: the one in the plugin's server
 * folder; the configuration, empty: the IDE's active one; MCP; the log level and file) restarts the servers it
 * concerns when it changes, and the designer options (grid size, snap to grid) go to the open designers.
 */
@State(name = "WinFormsNTDesigner", storages = [Storage("winforms-nt-designer.xml")])
class DesignerSettings : PersistentStateComponent<DesignerSettings.State> {
    data class State(
        var serverPath: String = "",
        var toolWindows: Boolean = true,
        var mcp: Boolean = false,
        var replaceIdeDesigner: Boolean = true,
        /** Empty: automatic (Rider's active configuration; Debug where the IDE has none). */
        var configuration: String = "",
        var startTimeoutSeconds: Int = ServerLauncher.DEFAULT_START_TIMEOUT_SECONDS,
        var logLevel: String = Options.DEFAULT_LOG_LEVEL,
        var logFile: String = "",
        var gridSize: Int = Options.DEFAULT_GRID_SIZE,
        var snapToGrid: Boolean = false,
        var modernCode: Boolean = true,
    )

    private var state = State()

    override fun getState(): State = state

    /**
     * The settings as stored (at startup, and when the settings file changed under the IDE: a settings sync, an
     * import): a change is told as the page's is, so the servers started with other options start again.
     */
    override fun loadState(state: State) = update(state)

    /** Takes the settings and, when one differs, tells the listeners: the change applies at once. */
    fun update(next: State) {
        val before = state
        if (before == next) return
        state = next.copy()
        ApplicationManager.getApplication().messageBus.syncPublisher(DesignerSettingsListener.TOPIC).settingsChanged(before, state)
    }

    fun serverDll(): File {
        if (state.serverPath.isNotBlank()) return File(state.serverPath)
        val plugin = PluginManagerCore.getPlugin(PluginId.getId("com.winformsnt.designer"))
        return File(plugin?.pluginPath?.toFile(), "server/winforms-nt-designer.dll")
    }

    /** The designer options every page is sent. */
    fun designerOptions(): DesignerOptions = designerOptions(state)

    companion object {
        fun instance(): DesignerSettings = ApplicationManager.getApplication().getService(DesignerSettings::class.java)

        fun designerOptions(state: State): DesignerOptions = Options.designerOptions(state.gridSize, state.snapToGrid, state.modernCode)
    }
}

class DesignerSettingsConfigurable : Configurable {
    internal val path = JBTextField()
    internal val configuration = JBTextField()
    // As in Visual Studio: how long a server may take to start listening, at least five seconds.
    internal val startTimeout = JBIntSpinner(ServerLauncher.DEFAULT_START_TIMEOUT_SECONDS, ServerLauncher.LEAST_START_TIMEOUT_SECONDS, ServerLauncher.MOST_START_TIMEOUT_SECONDS)
    internal val logLevel = ComboBox(Options.LOG_LEVELS.toTypedArray())
    internal val logFile = JBTextField()
    internal val gridSize = JBIntSpinner(Options.DEFAULT_GRID_SIZE, Options.LEAST_GRID_SIZE, Options.MOST_GRID_SIZE)
    internal val snapToGrid = JBCheckBox("Snap to grid (off: snap lines guide a drag)")
    internal val modernCode = JBCheckBox("Write modern C# (new(), method group event handlers, collection expressions)")
    internal val toolWindows = JBCheckBox("Show the toolbox, properties and outline as tool windows")
    internal val mcp = JBCheckBox("Serve the MCP tools for Copilot (Tools > WinForms NT Designer > Copy MCP Configuration)")
    internal val replace = JBCheckBox("Use this designer instead of Rider's own WinForms designer (its Designer tab and Open Designer; after a restart)")

    override fun getDisplayName() = "WinForms NT Designer"

    override fun createComponent(): JComponent = FormBuilder.createFormBuilder()
        .addLabeledComponent("Server dll (empty: the plugin's own):", path)
        .addLabeledComponent("Build configuration (empty: Rider's active one):", configuration)
        .addTooltip("The configuration the designer builds and loads. Empty follows Rider's active solution configuration (Debug where the IDE has none).")
        .addComponent(mcp)
        .addLabeledComponent("Log level of the designer servers:", logLevel)
        .addTooltip("Trace and debug log more than the other levels may (the default is information).")
        .addLabeledComponent("Log file of the designer servers (empty: none):", logFile)
        .addTooltip("A full path in a folder that exists; every project's server appends to it. The servers' output is also in the IDE's log (Help > Show Log).")
        .addTooltip("A change of the server dll, the configuration, MCP or the log restarts the designer servers it concerns at once: a server is stopped with the build it runs, and the forms' unsaved changes stay in the IDE.")
        .addLabeledComponent("Server start timeout (seconds):", startTimeout)
        .addTooltip("How long a designer server may take to start listening (it builds the project afterwards); a server that does not answer in time is stopped and the designer offers to restart it.")
        .addLabeledComponent("Grid size (pixels):", gridSize)
        .addComponent(snapToGrid)
        .addComponent(modernCode)
        .addTooltip("The code the designer adds or rewrites in a .Designer.cs file, where the project's LangVersion has it; off: Visual Studio's classic style. Either style is read, and lines the designer does not touch stay as written.")
        .addComponent(toolWindows)
        .addComponent(replace)
        .panel

    /** The settings as the page has them. */
    private fun edited(): DesignerSettings.State = DesignerSettings.instance().state.copy(
        serverPath = path.text,
        toolWindows = toolWindows.isSelected,
        mcp = mcp.isSelected,
        replaceIdeDesigner = replace.isSelected,
        configuration = configuration.text.trim(),
        // The spinner keeps it within its bounds; the launcher bounds what a settings file holds.
        startTimeoutSeconds = startTimeout.number,
        logLevel = Options.logLevel(logLevel.selectedItem as? String),
        logFile = logFile.text.trim(),
        gridSize = gridSize.number,
        snapToGrid = snapToGrid.isSelected,
        modernCode = modernCode.isSelected,
    )

    /** The settings as the page shows them (a settings file may hold values out of their bounds). */
    private fun shown(): DesignerSettings.State = DesignerSettings.instance().state.let {
        it.copy(
            configuration = it.configuration.trim(),
            startTimeoutSeconds = ServerLauncher.startTimeout(it.startTimeoutSeconds),
            logLevel = Options.logLevel(it.logLevel),
            logFile = it.logFile.trim(),
            gridSize = Options.designerOptions(it.gridSize, it.snapToGrid).gridSize,
        )
    }

    override fun isModified() = edited() != shown()

    /** Applies at once: the listeners restart the servers concerned and tell the open designers. */
    override fun apply() {
        val next = edited()
        // a configuration name the server accepts; a log file it can write. Said here, not at the next start.
        if (next.configuration.isNotEmpty() && !Options.isConfigurationName(next.configuration)) {
            throw ConfigurationException("'${next.configuration}' is not a configuration name (letters, digits, '.', '_' and '-'). Leave it empty for Rider's active configuration.")
        }

        Options.logFile(logFile.text).problem?.let { throw ConfigurationException(it) }
        DesignerSettings.instance().update(next)
    }

    override fun reset() {
        val state = shown()
        path.text = state.serverPath
        toolWindows.isSelected = state.toolWindows
        mcp.isSelected = state.mcp
        replace.isSelected = state.replaceIdeDesigner
        configuration.text = state.configuration
        startTimeout.number = state.startTimeoutSeconds
        logLevel.selectedItem = state.logLevel
        logFile.text = state.logFile
        gridSize.number = state.gridSize
        snapToGrid.isSelected = state.snapToGrid
        modernCode.isSelected = state.modernCode
    }
}
