// The stand-in for the designer server in ServerLauncherTest: started with the tests' JVM
// in place of dotnet, with the server's arguments. How it behaves is the name of the folder of --project:
//   listen      listens on a free port and prints the server's first line ({"port": n, ...}), then a line on stdout
//               and one on stderr; runs until it is stopped
//   exit-early  writes a line on stderr and exits with code 3 before any port
//   garbage     prints a first line without a port and runs until it is stopped
//   hang        prints nothing and runs until it is stopped (the start timeout)
//   crash       as listen; exits with code 7 once the file crash.now exists in the folder
//   hang-child, listen-child
//               as hang and listen, after starting a process of its own (the server's dotnet build), which writes
//               its pid in child-of-<the stand-in's pid>.txt and runs until it is stopped: stopping the server must
//               stop it too
// Each start writes start-<pid>.txt in that folder (the token of the environment, then one argument per line). It ends
// by itself when the process of --parent-pid is gone, and after ten minutes, so a failed test leaves nothing behind.
package com.winformsnt.designer

import java.io.File
import java.net.InetAddress
import java.net.ServerSocket
import kotlin.system.exitProcess

object StandInServer {
    /** Kept for as long as the process runs. */
    private var listener: ServerSocket? = null

    @JvmStatic
    fun main(args: Array<String>) {
        fun value(name: String): String? = args.indexOf(name).takeIf { it >= 0 && it + 1 < args.size }?.let { args[it + 1] }

        // The stand-in's own process (see hang-child): its record's file, then the tests' process.
        value("--child")?.let { record ->
            val parent = value("--parent-pid")?.toLongOrNull() ?: 0L
            val temporary = File("$record.tmp")
            temporary.writeText(ProcessHandle.current().pid().toString())
            check(temporary.renameTo(File(record))) { "Could not write $record." }
            stay(parent)
        }

        val project = value("--project") ?: run {
            System.err.println("No --project.")
            exitProcess(2)
        }
        val folder = File(project).absoluteFile.parentFile
        val parent = value("--parent-pid")?.toLongOrNull() ?: 0L
        // Written under another name first: a reader never sees half a file.
        val record = File(folder, "start-${ProcessHandle.current().pid()}.txt")
        val temporary = File(folder, record.name + ".tmp")
        temporary.writeText((listOf(System.getenv("WINFORMS_NT_DESIGNER_TOKEN") ?: "") + args).joinToString("\n"))
        check(temporary.renameTo(record)) { "Could not write $record." }

        when (folder.name) {
            "listen" -> {
                listen()
                stay(parent)
            }
            "crash" -> {
                listen()
                stay(parent) { File(folder, "crash.now").exists() }
            }
            "hang" -> stay(parent)
            "hang-child" -> {
                startChild(folder, parent)
                stay(parent)
            }
            "listen-child" -> {
                startChild(folder, parent)
                listen()
                stay(parent)
            }
            "exit-early" -> {
                System.err.println("the stand-in fails before it listens")
                System.err.flush()
                exitProcess(3)
            }
            "garbage" -> {
                println("""{"url":"no port here"}""")
                System.out.flush()
                stay(parent)
            }
            else -> {
                System.err.println("Unknown stand-in mode '${folder.name}'.")
                exitProcess(2)
            }
        }
    }

    private fun listen() {
        val socket = ServerSocket(0, 50, InetAddress.getLoopbackAddress())
        listener = socket
        println("""{"port":${socket.localPort},"url":"http://127.0.0.1:${socket.localPort}/"}""")
        println("stand-in stdout line")
        System.out.flush()
        System.err.println("stand-in stderr line")
        System.err.flush()
    }

    /** A process of the stand-in's own (this class again), which ends by itself as the stand-in does. */
    private fun startChild(folder: File, parent: Long) {
        val java = ProcessHandle.current().info().command().orElseThrow()
        val record = File(folder, "child-of-${ProcessHandle.current().pid()}.txt")
        ProcessBuilder(java, "-cp", System.getProperty("java.class.path"), StandInServer::class.java.name, "--child", record.path, "--parent-pid", parent.toString())
            .redirectOutput(ProcessBuilder.Redirect.DISCARD)
            .redirectError(ProcessBuilder.Redirect.DISCARD)
            .start()
    }

    /** Runs until the parent is gone or ten minutes passed (the tests destroy it before); exits with 7 once [crash]. */
    private fun stay(parent: Long, crash: () -> Boolean = { false }): Nothing {
        val started = System.nanoTime()
        while (System.nanoTime() - started < 10L * 60 * 1_000_000_000) {
            if (crash()) {
                exitProcess(7)
            }

            if (parent > 0 && !ProcessHandle.of(parent).map { it.isAlive }.orElse(false)) {
                exitProcess(98)
            }

            Thread.sleep(50)
        }

        exitProcess(99)
    }
}
