package com.winformsnt.designer

import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.io.File
import java.net.InetAddress
import java.net.Socket
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.TimeUnit

/**
 * ServerLauncher against a stand-in server (StandInServer, run by the tests' JVM in place
 * of dotnet). No IntelliJ platform is involved. The start timeout, the exit callback and stopping a server with the
 * processes it started are step 12's; the start options, the timing lines and the restart of the servers a
 * change of the options concerns are step 15's.
 */
class ServerLauncherTest {
    private lateinit var root: File
    private val log = CopyOnWriteArrayList<String>()
    private val processes = CopyOnWriteArrayList<Process>()

    /** The stand-in's "server dll": only an argument for it, any file that exists. */
    private lateinit var dll: File

    @Before
    fun setUp() {
        root = java.nio.file.Files.createTempDirectory("designer-launcher").toFile()
        dll = File(root, "winforms-nt-designer.dll").apply { writeText("") }
    }

    @After
    fun tearDown() {
        // With the processes of their own (a failed test may have left them).
        processes.forEach { ServerLauncher.killTree(it) }
        processes.forEach { it.waitFor(20, TimeUnit.SECONDS) }
        root.deleteRecursively()
    }

    /**
     * The tests' JVM running StandInServer, with only what it needs on its class path (the tests' own class path, the
     * whole IDE, is longer than a Windows command line may be): the folder or jar of its class and Kotlin's library.
     */
    private fun standIn(): List<String> {
        val java = ProcessHandle.current().info().command().orElseThrow()
        val classPath = listOf(location(StandInServer::class.java), location(Unit::class.java)).distinct().joinToString(File.pathSeparator)
        return listOf(java, "-cp", classPath, StandInServer::class.java.name)
    }

    /** The class path entry a class was loaded from: a jar, or the folder its package's folders are in. */
    private fun location(type: Class<*>): String {
        val resource = type.name.replace('.', '/') + ".class"
        val url = checkNotNull(type.classLoader.getResource(resource)) { "$resource was not found." }
        val text = url.toString()
        return if (url.protocol == "jar") {
            File(java.net.URI(text.substring("jar:".length, text.indexOf("!/")))).path
        } else {
            File(url.toURI()).path.removeSuffix(resource.replace('/', File.separatorChar)).trimEnd(File.separatorChar)
        }
    }

    /** A launcher that starts the stand-in; its processes are stopped after the test. */
    private fun launcher(startTimeoutSeconds: Int = 60) = ServerLauncher(standIn(), { log.add(it) }, { startTimeoutSeconds }) { command, environment ->
        ServerLauncher.startProcess(command, environment).also { processes.add(it) }
    }

    /** A project file whose stand-in server behaves as the mode says (the folder's name). */
    private fun project(mode: String): File {
        val folder = File(root, mode).apply { mkdirs() }
        return File(folder, "App.csproj").apply { writeText("<Project />") }
    }

    /** What the project's one stand-in recorded: the token of its environment, then its arguments. */
    private fun started(csproj: File): List<String> {
        val records = until("the stand-in's record") { csproj.parentFile.listFiles { file -> file.name.matches(Regex("start-\\d+\\.txt")) }?.takeIf { it.isNotEmpty() } }
        assertEquals(1, records.size)
        return records[0].readText().split("\n")
    }

    private fun <T : Any> until(what: String, seconds: Long = 30, value: () -> T?): T {
        val limit = System.nanoTime() + TimeUnit.SECONDS.toNanos(seconds)
        var result = value()
        while (result == null) {
            if (System.nanoTime() > limit) {
                throw AssertionError("Not within $seconds seconds: $what.")
            }

            Thread.sleep(25)
            result = value()
        }

        return result
    }

    @Test
    fun givesThePortOfTheFirstLine() {
        val csproj = project("listen")

        val server = launcher().start(dll, csproj)

        assertEquals(csproj, server.project)
        assertTrue(server.process.isAlive)
        // The port is the one the stand-in listens on.
        Socket(InetAddress.getLoopbackAddress(), server.port).close()
        assertEquals("Debug", server.configuration)
        assertFalse(server.mcp)
        // The server's later stdout and its stderr go to the log.
        until("the stand-in's lines in the log") { true.takeIf { "stand-in stdout line" in log && "stand-in stderr line" in log } }
    }

    @Test
    fun failsWhenTheServerExitsBeforeThePort() {
        val csproj = project("exit-early")

        val failure = runCatching { launcher().start(dll, csproj) }.exceptionOrNull()

        assertTrue("$failure", failure is IllegalStateException)
        assertEquals("The designer server exited (3) before it listened. See the IDE's log (Help > Show Log).", failure!!.message)
        until("the stand-in's stderr line in the log") { true.takeIf { "the stand-in fails before it listens" in log } }
    }

    @Test
    fun failsWhenTheFirstLineHasNoPort() {
        val csproj = project("garbage")

        val failure = runCatching { launcher().start(dll, csproj) }.exceptionOrNull()

        assertTrue("$failure", failure is IllegalArgumentException)
        assertTrue(failure!!.message, failure.message!!.startsWith("The designer server printed no port:"))
        // It is not left running unseen.
        assertTrue(processes.single().waitFor(20, TimeUnit.SECONDS))
    }

    /** The pid of the process the stand-in started, once it has written it. */
    private fun childOf(csproj: File, standIn: Process): Long {
        val record = File(csproj.parentFile, "child-of-${standIn.pid()}.txt")
        return until("the record of the stand-in's own process") { record.takeIf { it.isFile }?.readText()?.toLongOrNull() }
    }

    private fun alive(pid: Long) = ProcessHandle.of(pid).map { it.isAlive }.orElse(false)

    private fun ended(what: String, vararg pids: Long) = until(what) { true.takeIf { pids.none { alive(it) } } }

    @Test
    fun stopsAServerThatDoesNotListenWithinTheTimeout_WithTheProcessItStarted() {
        val csproj = project("hang-child")
        val exits = CopyOnWriteArrayList<Int>()
        val started = System.nanoTime()

        // Less than the least timeout: 5 seconds apply.
        val launcher = launcher(startTimeoutSeconds = 1)
        val result = java.util.concurrent.CompletableFuture<Throwable?>()
        Thread { result.complete(runCatching { launcher.start(dll, csproj) { _, code -> exits.add(code) } }.exceptionOrNull()) }.start()
        val hung = until("the hung stand-in's process") { processes.firstOrNull() }
        val child = childOf(csproj, hung)
        assertTrue(alive(child))

        val failure = result.get(30, TimeUnit.SECONDS)
        val waited = TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - started)
        assertTrue("$failure", failure is IllegalStateException)
        assertEquals("The designer server did not start listening within 5 seconds and was stopped (Settings > Tools > WinForms NT Designer > Server start timeout).", failure!!.message)
        assertTrue("failed after $waited ms", waited in 4900..20_000)
        ended("the hung stand-in and its own process ended", hung.pid(), child)
        // It never started: a failed start is the caller's error, not a server that stopped.
        Thread.sleep(200)
        assertTrue(exits.isEmpty())
    }

    @Test
    fun tellsOnceWhenAStartedServerExits() {
        val csproj = project("crash")
        val exits = CopyOnWriteArrayList<Pair<RunningServer, Int>>()

        val server = launcher().start(dll, csproj) { exited, code -> exits.add(exited to code) }
        assertTrue(server.process.isAlive)
        assertTrue(exits.isEmpty())
        File(csproj.parentFile, "crash.now").writeText("")

        until("the exit was told") { true.takeIf { exits.isNotEmpty() } }
        assertFalse(server.process.isAlive)
        Thread.sleep(200)
        assertEquals(1, exits.size)
        assertTrue(exits[0].first === server)
        assertEquals(7, exits[0].second)
        assertTrue("$log", "The designer server for App.csproj exited unexpectedly (exit code 7)." in log)
    }

    @Test
    fun doesNotTellOfAServerThatExitsBeforeThePort() {
        val exits = CopyOnWriteArrayList<Int>()

        runCatching { launcher().start(dll, project("exit-early")) { _, code -> exits.add(code) } }

        Thread.sleep(300)
        assertTrue(exits.isEmpty())
    }

    @Test
    fun stopEndsAServerWithTheProcessItStarted_AndIsNotToldAsAnExit() {
        val csproj = project("listen-child")
        val exits = CopyOnWriteArrayList<Int>()
        val launcher = launcher()
        val server = launcher.start(dll, csproj) { _, code -> exits.add(code) }
        val child = childOf(csproj, server.process)
        assertTrue(alive(child))

        launcher.stop(server)

        ended("the stand-in and its own process ended", server.process.pid(), child)
        Thread.sleep(300)
        assertTrue(exits.isEmpty())
        assertFalse("$log", log.any { "exited unexpectedly" in it })
    }

    @Test
    fun stopAllEndsTheServersAndAStartStillWaiting() {
        val listening = project("listen")
        val hanging = project("hang-child")
        val exits = CopyOnWriteArrayList<Int>()
        val launcher = launcher()
        val server = launcher.start(dll, listening) { _, code -> exits.add(code) }
        val failure = java.util.concurrent.CompletableFuture<Throwable?>()
        Thread { failure.complete(runCatching { launcher.start(dll, hanging) { _, code -> exits.add(code) } }.exceptionOrNull()) }.start()
        val hung = until("the hung stand-in's process") { processes.firstOrNull { it !== server.process } }
        val child = childOf(hanging, hung)
        assertTrue(alive(child))
        val stopped = System.nanoTime()

        launcher.stopAll()

        // The start that waited ends with the stop, not with its timeout.
        val error = failure.get(20, TimeUnit.SECONDS)
        assertTrue("$error", error is IllegalStateException)
        assertTrue(error!!.message, error.message!!.matches(Regex("The designer server exited \\(.*\\) before it listened\\. See the IDE's log \\(Help > Show Log\\)\\.")))
        assertTrue(TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - stopped) < 20_000)
        ended("every stand-in and the hung one's own process ended", server.process.pid(), hung.pid(), child)
        Thread.sleep(300)
        assertTrue(exits.isEmpty())
    }

    @Test
    fun theStartTimeoutIsAtLeastFiveSecondsAndAtMostAnHour() {
        assertEquals(3600, ServerLauncher.startTimeout(3601))
        assertEquals(3600, ServerLauncher.startTimeout(Int.MAX_VALUE))
        assertEquals(60, ServerLauncher.DEFAULT_START_TIMEOUT_SECONDS)
        assertEquals(60, ServerLauncher.startTimeout(60))
        assertEquals(5, ServerLauncher.startTimeout(5))
        assertEquals(5, ServerLauncher.startTimeout(4))
        assertEquals(5, ServerLauncher.startTimeout(0))
        assertEquals(5, ServerLauncher.startTimeout(-1))
        assertEquals(3600, ServerLauncher.startTimeout(3600))
    }

    @Test
    fun failsWithoutAProcessWhenTheServerIsMissing() {
        val csproj = project("listen")
        val missing = File(root, "missing.dll")

        val failure = runCatching { launcher().start(missing, csproj) }.exceptionOrNull()

        assertTrue("$failure", failure is IllegalArgumentException)
        assertEquals("The designer server was not found at $missing (Settings > Tools > WinForms NT Designer).", failure!!.message)
        assertTrue(processes.isEmpty())
    }

    @Test
    fun passesTheConfigurationAndMcpAsArguments() {
        val launcher = launcher()
        assertEquals(
            listOf(dll.path, "--host", "rider", "--port", "0", "--project", "App.csproj", "--configuration", "Release", "--parent-pid", "42", "--dialogs", "native", "--mcp"),
            launcher.arguments(dll, File("App.csproj"), "Release", mcp = true, parentPid = 42),
        )
        assertEquals(
            listOf(dll.path, "--host", "rider", "--port", "0", "--project", "App.csproj", "--configuration", "Debug", "--parent-pid", "42", "--dialogs", "native"),
            launcher.arguments(dll, File("App.csproj"), "Debug", mcp = false, parentPid = 42),
        )

        // And as the server gets them: after the stand-in's own command line, with this process as the parent.
        val csproj = project("listen")
        val server = launcher.start(dll, csproj, "Release", mcp = true)

        assertEquals("Release", server.configuration)
        assertTrue(server.mcp)
        assertEquals(
            listOf(dll.path, "--host", "rider", "--port", "0", "--project", csproj.path, "--configuration", "Release", "--parent-pid", ProcessHandle.current().pid().toString(), "--dialogs", "native", "--mcp"),
            started(csproj).drop(1),
        )
    }

    @Test
    fun passesTheTokenInTheEnvironmentOnly() {
        val first = project("listen")
        val launcher = launcher()

        val server = launcher.start(dll, first)

        assertTrue(server.token, server.token.matches(Regex("[0-9a-f]{48}")))
        val record = started(first)
        assertEquals(server.token, record[0])
        assertFalse(record.drop(1).any { server.token in it })
        assertEquals("WINFORMS_NT_DESIGNER_TOKEN", ServerLauncher.TOKEN_VARIABLE)

        // Each start has its own token.
        val second = File(root, "other/listen").apply { mkdirs() }.let { folder -> File(folder, "App.csproj").apply { writeText("<Project />") } }
        assertNotEquals(server.token, launcher.start(dll, second).token)
    }

    // ServerPool: one start per project, shared by its callers; nothing started after dispose.

    private fun pool(launcher: ServerLauncher, exits: MutableList<Int> = CopyOnWriteArrayList(), beforeStart: (File) -> Unit = {}) =
        ServerPool(launcher, { StartOptions(dll) }, { _, code -> exits.add(code) }, start = { csproj, options, onExit, created ->
            beforeStart(csproj)
            launcher.start(options, csproj, onExit, created)
        })

    private fun inBackground(action: () -> RunningServer): java.util.concurrent.CompletableFuture<Result<RunningServer>> {
        val result = java.util.concurrent.CompletableFuture<Result<RunningServer>>()
        Thread { result.complete(runCatching(action)) }.start()
        return result
    }

    @Test
    fun pool_twoWaitersOfAHungProjectFailTogetherAfterOneTimeout_AndAnotherProjectStartsMeanwhile() {
        val hanging = project("hang")
        val listening = project("listen")
        // Less than the least timeout: 5 seconds apply.
        val pool = pool(launcher(startTimeoutSeconds = 1))
        val started = System.nanoTime()
        val first = inBackground { pool.get(hanging) }
        until("the hung stand-in's process") { processes.firstOrNull() }
        val second = inBackground { pool.get(hanging) }

        // The other project does not wait for the hung one.
        val server = pool.get(listening)
        assertTrue("the other project waited", TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - started) < 4500)
        assertTrue(server.process.isAlive)
        assertTrue(server === pool.get(listening))

        val failures = listOf(first, second).map { it.get(30, TimeUnit.SECONDS).exceptionOrNull() }
        val waited = TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - started)
        // One timeout for both, and the same failure.
        assertTrue("failed after $waited ms", waited in 4900..9500)
        assertTrue("${failures[0]}", failures[0]!!.message!!.startsWith("The designer server did not start listening within 5 seconds"))
        assertTrue(failures[0] === failures[1])
        // One process for the hung project, one for the other.
        assertEquals(2, processes.size)
        pool.dispose()
    }

    @Test
    fun pool_sharesAServer_AndStartsANewOneAfterItExited() {
        val csproj = project("crash")
        val exits = CopyOnWriteArrayList<Int>()
        val pool = pool(launcher(), exits)

        val first = pool.get(csproj)
        assertTrue(first === pool.get(csproj))
        File(csproj.parentFile, "crash.now").writeText("")
        until("the exit was told") { true.takeIf { exits.isNotEmpty() } }
        assertEquals(listOf(7), exits.toList())
        File(csproj.parentFile, "crash.now").delete()

        val second = pool.get(csproj)
        assertTrue(second !== first)
        assertTrue(second.process.isAlive)
        pool.dispose()
        Thread.sleep(300)
        // Stopped by the pool: not told as an exit.
        assertEquals(listOf(7), exits.toList())
    }

    @Test
    fun pool_aFailedStartIsTriedAgain() {
        val csproj = project("exit-early")
        val pool = pool(launcher())

        assertTrue(runCatching { pool.get(csproj) }.exceptionOrNull()!!.message!!.startsWith("The designer server exited (3)"))
        assertTrue(runCatching { pool.get(csproj) }.exceptionOrNull()!!.message!!.startsWith("The designer server exited (3)"))

        assertEquals(2, processes.size)
    }

    @Test
    fun pool_refusesAfterDispose_AndStopsItsServers() {
        val csproj = project("listen")
        val pool = pool(launcher())
        val server = pool.get(csproj)

        pool.dispose()

        assertTrue(server.process.waitFor(20, TimeUnit.SECONDS))
        val failure = runCatching { pool.get(csproj) }.exceptionOrNull()
        assertTrue("$failure", failure is IllegalStateException)
        assertEquals("The designer servers of this project were stopped.", failure!!.message)
        assertEquals(1, processes.size)
    }

    @Test
    fun pool_aStartThatCompletesAfterDisposeIsStopped() {
        val csproj = project("listen")
        val reached = java.util.concurrent.CountDownLatch(1)
        val go = java.util.concurrent.CountDownLatch(1)
        val exits = CopyOnWriteArrayList<Int>()
        // The start has passed the pool's check and has no process yet when the pool is disposed.
        val pool = pool(launcher(), exits) {
            reached.countDown()
            go.await()
        }
        val first = inBackground { pool.get(csproj) }
        val waiter = inBackground { pool.get(csproj) }
        assertTrue(reached.await(20, TimeUnit.SECONDS))
        // The waiter has had the time to find the start in flight.
        Thread.sleep(500)

        pool.dispose()
        assertTrue(processes.isEmpty())
        go.countDown()

        // The server started and listened; the pool stopped it and the start fails, for its waiter too.
        val failure = first.get(30, TimeUnit.SECONDS).exceptionOrNull()
        assertEquals("The designer servers of this project were stopped.", failure!!.message)
        assertTrue(waiter.get(30, TimeUnit.SECONDS).exceptionOrNull() === failure)
        assertEquals(1, processes.size)
        assertTrue(processes.single().waitFor(20, TimeUnit.SECONDS))
        Thread.sleep(300)
        assertTrue(exits.isEmpty())
    }

    // The start options: the log options on the command line, the timing lines, and the servers a change of
    // the options restarts.

    /** What the stand-in of that process recorded: its arguments. */
    private fun argumentsOf(csproj: File, server: RunningServer): List<String> =
        until("the stand-in's record") { File(csproj.parentFile, "start-${server.process.pid()}.txt").takeIf { it.isFile } }.readText().split("\n").drop(1)

    @Test
    fun passesTheLogOptions_AndLogsTheStartsTimeAndAStoppedServersExit() {
        val csproj = project("listen")
        val logFile = File(root, "designer.log").path
        val options = StartOptions(dll, "Release", mcp = false, logLevel = "debug", logFile = logFile)
        val launcher = launcher()

        val server = launcher.start(options, csproj)

        assertEquals(options, server.options)
        assertEquals("Release", server.configuration)
        assertEquals(
            listOf(dll.path, "--host", "rider", "--port", "0", "--project", csproj.path, "--configuration", "Release", "--parent-pid", ProcessHandle.current().pid().toString(), "--dialogs", "native", "--log-level", "debug", "--log", logFile),
            argumentsOf(csproj, server),
        )
        assertTrue("$log", log.any { it.matches(Regex("The designer server for App\\.csproj started in \\d+ ms \\(port ${server.port}, Release, log level debug\\)\\.")) })

        // A stop gives what it ended, to wait for; the exit of a stopped server is logged with its code.
        val ended = launcher.stop(server.process)
        assertTrue(ended.any { it.pid() == server.process.pid() })
        assertTrue(ServerLauncher.awaitEnd(ended, 20_000))
        until("the stopped server's line in the log") { true.takeIf { log.any { it.matches(Regex("The designer server for App\\.csproj ended after it was stopped \\(exit code -?\\d+\\)\\.")) } } }
        assertEquals(emptyList<ProcessHandle>(), launcher.stop(server.process))
    }

    @Test
    fun awaitEndGivesUpAtItsLimit() {
        val csproj = project("listen")
        val server = launcher().start(dll, csproj)
        val started = System.nanoTime()

        assertFalse(ServerLauncher.awaitEnd(listOf(server.process.toHandle()), 300))

        assertTrue(TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - started) in 250..10_000)
        assertTrue(server.process.isAlive)
    }

    @Test
    fun pool_aChangedOptionRestartsTheServersItConcerns_AfterTheOldOneAndItsProcessEnded() {
        val first = project("listen-child")
        val second = File(root, "other/listen").apply { mkdirs() }.let { folder -> File(folder, "App.csproj").apply { writeText("<Project />") } }
        var wanted = StartOptions(dll)
        val exits = CopyOnWriteArrayList<Int>()
        val restarts = CopyOnWriteArrayList<Pair<File, String>>()
        val launcher = launcher()
        // Whether a process of the watched ones still runs when a start begins.
        val watched = CopyOnWriteArrayList<Long>()
        val aliveAtStart = CopyOnWriteArrayList<Boolean>()
        val pool = ServerPool(launcher, { wanted }, { _, code -> exits.add(code) }, { csproj, reason -> restarts.add(csproj to reason) }, { log.add(it) }, start = { csproj, options, onExit, created ->
            aliveAtStart.add(watched.any { alive(it) })
            launcher.start(options, csproj, onExit, created)
        })
        val old = pool.get(first)
        val child = childOf(first, old.process)
        watched.addAll(listOf(old.process.pid(), child))
        assertEquals(StartOptions(dll), pool.started(first))

        // Nothing changed: nothing restarts.
        assertEquals(emptyList<File>(), pool.applyOptions())
        // A second project's server is started with the new options: the change does not concern it.
        wanted = wanted.copy(configuration = "Release", logLevel = "debug")
        val other = pool.get(second)
        aliveAtStart.clear()

        assertEquals(listOf(first), pool.applyOptions())

        assertEquals(listOf(first to "the configuration is now Release, the log level is now debug"), restarts.toList())
        // Said in the log, with what goes with the server.
        assertTrue("$log", Options.restartingText("App.csproj", "the configuration is now Release, the log level is now debug") in log)
        assertTrue(pool.started(first) == null)
        val new = pool.get(first)
        // The old server and the process it had started (its build) were gone before the new one started.
        assertEquals(listOf(false), aliveAtStart.toList())
        ended("the old stand-in and its own process ended", old.process.pid(), child)
        assertTrue(new !== old)
        assertTrue(new.process.isAlive)
        assertEquals(wanted, new.options)
        assertEquals(listOf("--configuration", "Release"), argumentsOf(first, new).let { it.subList(it.indexOf("--configuration"), it.indexOf("--configuration") + 2) })
        assertEquals(listOf("--log-level", "debug"), argumentsOf(first, new).takeLast(2))
        assertTrue(new === pool.get(first))
        // The other project's server was left alone, and a second apply restarts nothing.
        assertTrue(other.process.isAlive)
        assertTrue(other === pool.get(second))
        assertEquals(emptyList<File>(), pool.applyOptions())
        assertEquals(1, restarts.size)
        // A restart is not an exit: no designer is told that its server stopped.
        Thread.sleep(300)
        assertTrue(exits.isEmpty())
        assertFalse("$log", log.any { "exited unexpectedly" in it })
        pool.dispose()
        assertEquals(emptyList<File>(), pool.applyOptions())
    }

    @Test
    fun pool_aStartInFlightIsReplaced_AndItsWaitersAreToldSo() {
        val csproj = project("hang-child")
        var wanted = StartOptions(dll)
        val restarts = CopyOnWriteArrayList<String>()
        val pool = ServerPool(launcher(), { wanted }, restarting = { _, reason -> restarts.add(reason) })
        val first = inBackground { pool.get(csproj) }
        val hung = until("the hung stand-in's process") { processes.firstOrNull() }
        val child = childOf(csproj, hung)
        val waiter = inBackground { pool.get(csproj) }
        // The waiter has had the time to find the start in flight.
        Thread.sleep(500)
        val changed = System.nanoTime()

        wanted = wanted.copy(mcp = true)
        assertEquals(listOf(csproj), pool.applyOptions())

        // Not a failed start, and not after the start timeout: the start was replaced.
        val failure = first.get(30, TimeUnit.SECONDS).exceptionOrNull()
        assertTrue("$failure", failure is SupersededStart)
        assertEquals("the MCP tools are now on", (failure as SupersededStart).reason)
        assertEquals("The designer server starts again: the MCP tools are now on.", failure.message)
        assertTrue(waiter.get(30, TimeUnit.SECONDS).exceptionOrNull() === failure)
        assertTrue(TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - changed) < 20_000)
        assertEquals(listOf("the MCP tools are now on"), restarts.toList())
        ended("the hung stand-in and its own process ended", hung.pid(), child)
        pool.dispose()
    }

    @Test
    fun pool_aStartReplacedBeforeItHadAProcessIsStoppedWhenItGetsOne() {
        val csproj = project("listen")
        var wanted = StartOptions(dll)
        val reached = java.util.concurrent.CountDownLatch(1)
        val go = java.util.concurrent.CountDownLatch(1)
        val launcher = launcher()
        val starts = java.util.concurrent.atomic.AtomicInteger()
        val pool = ServerPool(launcher, { wanted }, start = { project, options, onExit, created ->
            if (starts.incrementAndGet() == 1) {
                reached.countDown()
                go.await()
            }
            launcher.start(options, project, onExit, created)
        })
        val first = inBackground { pool.get(csproj) }
        assertTrue(reached.await(20, TimeUnit.SECONDS))

        wanted = wanted.copy(logLevel = "trace")
        assertEquals(listOf(csproj), pool.applyOptions())
        assertTrue(processes.isEmpty())
        go.countDown()

        val failure = first.get(30, TimeUnit.SECONDS).exceptionOrNull()
        assertTrue("$failure", failure is SupersededStart)
        assertTrue(processes.single().waitFor(20, TimeUnit.SECONDS))
        // The next use starts the server with the options wanted now.
        val server = pool.get(csproj)
        assertEquals("trace", server.options.logLevel)
        assertTrue(server.process.isAlive)
        pool.dispose()
    }

    @Test
    fun pool_optionsThatChangedBeforeTheStartsEntryWasInPlaceAreNotStartedWith() {
        val csproj = project("listen")
        val reads = java.util.concurrent.atomic.AtomicInteger()
        val stale = StartOptions(dll)
        val wanted = stale.copy(configuration = "Release")
        // The settings change right after the start read them: a change applied then finds no entry to restart.
        val pool = ServerPool(launcher(), { if (reads.incrementAndGet() == 1) stale else wanted })

        val server = pool.get(csproj)

        assertEquals(wanted, server.options)
        assertEquals(1, processes.size)
        assertTrue(server === pool.get(csproj))
        assertEquals(emptyList<File>(), pool.applyOptions())
        pool.dispose()
    }

    @Test
    fun pool_theNewServerStartsAlsoWhenTheOldOnesEndWasNotSeenInTime_WhichIsSaid() {
        val csproj = project("listen")
        var wanted = StartOptions(dll)
        // No time at all to wait for the stopped server's end.
        val pool = ServerPool(launcher(), { wanted }, log = { log.add(it) }, stopWaitMilliseconds = 0)
        val old = pool.get(csproj)

        wanted = wanted.copy(mcp = true)
        assertEquals(listOf(csproj), pool.applyOptions())
        val new = pool.get(csproj)

        assertTrue(new !== old)
        assertTrue(new.mcp)
        assertTrue(new.process.isAlive)
        // Whether the end was seen within no time is the machine's; when it was not, the log says so, and only then.
        val line = "The designer server for App.csproj that was stopped, or a process it had started, had not ended after 0 seconds: the new server starts all the same."
        assertTrue("$log", log.count { it == line } <= 1)
        assertTrue("$log", log.none { "had not ended" in it && it != line })
        ended("the old stand-in ended", old.process.pid())
        pool.dispose()
    }

    @Test
    fun stopAllEndsAServerWhoseProcessIsBeingCreated() {
        val csproj = project("hang")
        val creating = java.util.concurrent.CountDownLatch(1)
        val launcher = ServerLauncher(standIn(), { log.add(it) }, { 60 }) { command, environment ->
            creating.countDown()
            // stopAll is called now; it must wait for this process to be noted, not miss it.
            Thread.sleep(500)
            ServerLauncher.startProcess(command, environment).also { processes.add(it) }
        }
        val start = java.util.concurrent.CompletableFuture<Throwable?>()
        Thread { start.complete(runCatching { launcher.start(dll, csproj) }.exceptionOrNull()) }.start()
        assertTrue(creating.await(20, TimeUnit.SECONDS))

        launcher.stopAll()

        val failure = start.get(20, TimeUnit.SECONDS)
        assertTrue("$failure", failure!!.message!!.startsWith("The designer server exited ("))
        assertTrue(processes.single().waitFor(20, TimeUnit.SECONDS))
    }

    @Test
    fun findsDotNetOutsideThePath() {
        val env = mapOf("PATH" to "/usr/bin:/opt/tools", "HOME" to "/home/u")
        // On the PATH first; else the default folders, as an IDE started from the Dock has no terminal's PATH.
        assertEquals(File("/opt/tools", "dotnet").path, ServerLauncher.findDotNet(env::get, "Linux") { it.path == File("/opt/tools", "dotnet").path || it.path == File("/usr/share/dotnet", "dotnet").path })
        // java.io.File spells the path with the OS's separator, so the test does too (it runs on Windows as well).
        val macDefault = File("/usr/local/share/dotnet", "dotnet").path
        assertEquals(macDefault, ServerLauncher.findDotNet(env::get, "Mac OS X") { it.path == macDefault })
        assertEquals(File("/home/u/.dotnet", "dotnet").path, ServerLauncher.findDotNet(env::get, "Linux") { it.path == File("/home/u/.dotnet", "dotnet").path })
        assertEquals(File("/r", "dotnet").path, ServerLauncher.findDotNet(mapOf("DOTNET_ROOT" to "/r")::get, "Linux") { true })
        assertEquals(null, ServerLauncher.findDotNet(env::get, "Linux") { false })
    }
}
