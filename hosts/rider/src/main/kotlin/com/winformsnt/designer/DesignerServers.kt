// The designer servers of a project (Phase 11): one per .csproj, started on first use with --host rider and
// stopped with the project. Starting one is ServerLauncher's (the session token, the first stdout line, the start
// timeout). A server that exits without being stopped is told on the project's message bus. A change of what
// the servers are started with (the settings, Rider's active configuration) restarts the ones it concerns.
package com.winformsnt.designer

import com.intellij.execution.configurations.GeneralCommandLine
import com.intellij.openapi.Disposable
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.components.Service
import com.intellij.openapi.diagnostic.logger
import com.intellij.openapi.project.Project
import com.intellij.util.messages.Topic
import java.io.File

/** Hears of the project's designer servers: one that exited, one that starts again, the settings applied. */
interface DesignerServerListener {
    /**
     * A designer server that had started exited without being stopped (it crashed, or was killed). Called on a
     * background thread.
     */
    fun serverExited(server: RunningServer, exitCode: Int)

    /**
     * The server of a .csproj, running or still starting, was stopped to start again, because what it was started
     * with changed ([reason] says what). Called on a background thread.
     */
    fun serverRestarting(csproj: File, reason: String) = Unit

    /**
     * The plugin's settings were applied, after the servers they concern were told to restart; the designer options
     * before and after. Called on a background thread.
     */
    fun settingsApplied(before: DesignerOptions, after: DesignerOptions) = Unit

    companion object {
        @JvmField
        val TOPIC: Topic<DesignerServerListener> = Topic.create("WinForms NT Designer server exited", DesignerServerListener::class.java)
    }
}

@Service(Service.Level.PROJECT)
class DesignerServers(private val project: Project) : Disposable {
    // The server's log goes to the IDE log; its process is started the IDE's way (the environment a console has).
    private val launcher = ServerLauncher(listOf(ServerLauncher.findDotNet() ?: "dotnet"), { LOG.info(it) }, { DesignerSettings.instance().state.startTimeoutSeconds }) { command, environment ->
        GeneralCommandLine(command).withEnvironment(environment).createProcess()
    }

    /** Rider's active solution configuration, once known (RiderBackend); null in an IDE without one. */
    @Volatile
    private var activeConfiguration: String? = null

    // A setting's problem is said once per value: the settings are read at every start.
    private val configurationProblem = SaidOnce { LOG.warn("WinForms NT Designer: $it") }
    private val logFileProblem = SaidOnce { LOG.warn("WinForms NT Designer: $it") }

    // One start per .csproj, shared by its callers; the projects do not wait for each other (ServerPool).
    private val pool = ServerPool(launcher, ::startOptions, ::exited, ::restarting, { LOG.info("WinForms NT Designer: $it") })

    init {
        ApplicationManager.getApplication().messageBus.connect(this).subscribe(DesignerSettingsListener.TOPIC, object : DesignerSettingsListener {
            override fun settingsChanged(before: DesignerSettings.State, after: DesignerSettings.State) {
                // Told on the UI thread: stopping servers is not for it.
                ApplicationManager.getApplication().executeOnPooledThread {
                    applyOptions()
                    if (!project.isDisposed) {
                        project.messageBus.syncPublisher(DesignerServerListener.TOPIC).settingsApplied(DesignerSettings.designerOptions(before), DesignerSettings.designerOptions(after))
                    }
                }
            }
        })
    }

    /**
     * What a server is started with now: the settings, and for an empty configuration Rider's active one (a
     * name the server would refuse builds Debug; a log file it could not write is not passed; both said in the log).
     */
    fun startOptions(): StartOptions {
        val settings = DesignerSettings.instance()
        val configuration = Options.configuration(settings.state.configuration, activeConfiguration)
        configurationProblem.say(configuration.problem)
        val logFile = Options.logFile(settings.state.logFile)
        logFileProblem.say(logFile.problem)
        return StartOptions(settings.serverDll(), configuration.value, settings.state.mcp, Options.logLevel(settings.state.logLevel), logFile.value)
    }

    /**
     * The server of a .csproj, started on first use, and again after the last one stopped (blocks until it listens:
     * call off the UI thread). A start that a restart replaced fails with [SupersededStart].
     */
    fun get(csproj: File): RunningServer = pool.get(csproj)

    /** The IDE's active configuration is [name] (null: not known): the servers built in another one start again. */
    fun ideConfiguration(name: String?) {
        if (name == activeConfiguration) return
        activeConfiguration = name
        ApplicationManager.getApplication().executeOnPooledThread { applyOptions() }
    }

    /**
     * Restarts the servers whose start options are no longer the wanted ones (not on the UI thread). A server comes
     * back also when no designer asks for it: it may have been started in advance.
     */
    private fun applyOptions() {
        if (project.isDisposed) return
        for (csproj in pool.applyOptions()) {
            ApplicationManager.getApplication().executeOnPooledThread {
                try {
                    pool.get(csproj)
                } catch (e: SupersededStart) {
                    // Replaced again: the next one is on its way.
                } catch (e: Exception) {
                    LOG.info("WinForms NT Designer: the designer server for ${csproj.name} did not start again: ${e.message}")
                }
            }
        }
    }

    /** A server exited without being stopped: the project's designers show it and offer Restart. */
    private fun exited(server: RunningServer, exitCode: Int) {
        if (!project.isDisposed) {
            project.messageBus.syncPublisher(DesignerServerListener.TOPIC).serverExited(server, exitCode)
        }
    }

    /** A server was stopped to start again: the project's designers leave their page and wait for the new one. */
    private fun restarting(csproj: File, reason: String) {
        if (!project.isDisposed) {
            project.messageBus.syncPublisher(DesignerServerListener.TOPIC).serverRestarting(csproj, reason)
        }
    }

    // With the processes they started, and also the servers still starting; nothing is started afterwards.
    override fun dispose() = pool.dispose()

    companion object {
        private val LOG = logger<DesignerServers>()
    }
}
