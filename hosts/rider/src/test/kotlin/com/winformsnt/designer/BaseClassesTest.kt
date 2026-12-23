package com.winformsnt.designer

import com.sun.net.httpserver.HttpServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Test
import java.io.IOException
import java.net.InetAddress
import java.net.InetSocketAddress
import java.util.concurrent.CompletableFuture
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/** The requests for an inherited item's base class, against a stand-in server. No IntelliJ platform. */
class BaseClassesTest {
    private val threads = Executors.newCachedThreadPool()
    private val server = HttpServer.create(InetSocketAddress(InetAddress.getLoopbackAddress(), 0), 0).apply { executor = threads; start() }
    private val requests = mutableListOf<String>()
    private val client = BaseClassClient(server.address.port, "secret")

    @After
    fun stop() {
        server.stop(0)
        threads.shutdownNow()
    }

    private fun answer(path: String, status: Int, vararg lines: String, between: () -> Unit = {}) {
        server.createContext(path) { exchange ->
            requests += "${exchange.requestMethod} ${exchange.requestURI} ${exchange.requestHeaders.getFirst("Authorization")}"
            exchange.sendResponseHeaders(status, 0)
            exchange.responseBody.use { body ->
                lines.forEachIndexed { i, line ->
                    if (i > 0) between()
                    body.write((line + "\n").toByteArray())
                    body.flush()
                }
            }
        }
    }

    @Test
    fun listsTheClasses() {
        answer("/baseClasses", 200, """{"classes":[{"fullName":"App.BaseForm","name":"BaseForm","namespace":"App","origin":"App"}],"notice":"The project does not build."}""")
        assertEquals(BaseClassList(listOf(BaseClass("App.BaseForm", "BaseForm", "App", "App")), "The project does not build."), client.list("form"))
        assertEquals(listOf("GET /baseClasses?kind=form Bearer secret"), requests)
    }

    @Test
    fun tellsThePickersWindowBeforeTheChoice() {
        val shown = CompletableFuture<Long>()
        // The choice is sent only once the window was told: a client that waited for the whole answer would hang here.
        answer("/baseClasses/pick", 200, """{"dialog":4711}""", """{"baseClass":"App.BaseForm"}""") { shown.get(20, TimeUnit.SECONDS) }
        assertEquals(Picked.Chosen("App.BaseForm"), client.pick("form", "Form 2", "dark") { shown.complete(it) })
        assertEquals(4711L, shown.get())
        assertEquals(listOf("POST /baseClasses/pick?kind=form&name=Form+2&theme=dark Bearer secret"), requests)
    }

    @Test
    fun aCancelledPickerChoosesNothing() {
        answer("/baseClasses/pick", 200, """{"dialog":1}""", """{"baseClass":null}""")
        assertEquals(Picked.Cancelled, client.pick("userControl", "UserControl2", "light") {})
    }

    @Test
    fun aServerWithoutWindowsLeavesTheListToTheIde() {
        answer("/baseClasses/pick", 501, "No windows.")
        assertEquals(Picked.NoWindows, client.pick("form", "Form2", "light") {})
    }

    @Test
    fun saysWhyTheServerRefused() {
        answer("/baseClasses/pick", 409, "The picker is open already.")
        assertEquals("The picker is open already.", assertThrows(IOException::class.java) { client.pick("form", "Form2", "light") {} }.message?.trim())
    }

    @Test
    fun aServerThatStopsIsAFailure() {
        answer("/baseClasses/pick", 200, """{"dialog":1}""")
        assertThrows(IOException::class.java) { client.pick("form", "Form2", "light") {} }
    }

    @Test
    fun createsTheItemInTheProjectsLanguage() {
        assertEquals(
            listOf("new", "winforms-nt-inheritedform", "--name", "Form2", "--output", "/app", "--base", "App.BaseForm"),
            InheritedItem.FORM.arguments("Form2", "/app", "App.BaseForm", visualBasic = false),
        )
        assertEquals(listOf("--language", "VB"), InheritedItem.USER_CONTROL.arguments("C", "/app", "App.Base", visualBasic = true).takeLast(2))
    }

    @Test
    fun refusesANameThatIsNoClassOrIsTaken() {
        assertNull(InheritedItem.nameProblem("Form2") { false })
        for (name in listOf("", "2Form", "My Form", "A.B")) assertNotNull(name, InheritedItem.nameProblem(name) { false })
        assertNotNull(InheritedItem.nameProblem("Form1") { it == "Form1.cs" })
        assertNotNull(InheritedItem.nameProblem("Form1") { it == "Form1.vb" })
    }
}
