// The Rider plugin (Phase 11): a frontend plugin that starts the designer server and shows the web client in a
// JCEF editor tab. It uses only IntelliJ Platform APIs, so it is built against IntelliJ IDEA Community (a smaller
// download than Rider) and runs in Rider, where .cs forms are.
import org.jetbrains.intellij.platform.gradle.TestFrameworkType

plugins {
    id("org.jetbrains.kotlin.jvm") version "2.0.21"
    id("org.jetbrains.intellij.platform") version "2.2.1"
}

group = "com.winformsnt"
// CI gives each build its own version (an IDE may keep an installed plugin of the same version).
version = System.getenv("GITHUB_RUN_NUMBER")?.let { "1.0.$it" } ?: "1.0.0"

repositories {
    mavenCentral()
    intellijPlatform {
        defaultRepositories()
    }
}

dependencies {
    intellijPlatform {
        intellijIdeaCommunity("2024.3")
        testFramework(TestFrameworkType.Platform)
    }
    testImplementation("junit:junit:4.13.2")
}

kotlin {
    jvmToolchain(21)
}

// The IDE's MCP server API (2025.2 and later) as the bridge uses it, declared in src/mcpApi with the same binary
// signatures: compiled against, never packaged (DesignerMcpTools runs only where the IDE's MCP server plugin is).
val mcpApi: SourceSet = sourceSets.create("mcpApi") {
    compileClasspath += configurations.compileClasspath.get()
}
tasks.named<org.jetbrains.kotlin.gradle.tasks.KotlinCompile>("compileKotlin") {
    libraries.from(mcpApi.output)
}

intellijPlatform {
    pluginConfiguration {
        ideaVersion {
            sinceBuild = "243"
            untilBuild = provider { null }
        }
    }
    buildSearchableOptions = false
    // The plugin has no .form files, so nothing needs instrumenting; on Windows with some OpenJDK 21 builds the
    // instrumentCode task looked for a "Packages" folder in the JDK and stopped every build.
    instrumentCode = false
}

// The designer server goes in the plugin's server folder, where the plugin starts it (DesignerSettings.serverFile):
// publish it into hosts/rider/server first (`dotnet publish src/WinFormsNT.Designer.Server -c Release -o
// hosts/rider/server`, as CI does). Without it the plugin needs the server's path in its settings.
tasks.prepareSandbox {
    // The template pack the plugin installs (Templates.kt): put in hosts/rider/templates by
    // `python3 hosts/visualstudio/fetch-templates.py --out hosts/rider/templates` (CI does); without it, none is bundled.
    from(layout.projectDirectory.dir("templates")) {
        include("*.nupkg")
        into("${project.name}/templates")
    }
    from(layout.projectDirectory.dir("server")) {
        into("${project.name}/server")
    }
}

// -PtestJavaVersion=25 runs the tests on a JDK 25 (McpServerApiTest loads the 2026 MCP server classes, which need it;
// a JDK that is not installed is named with -Porg.gradle.java.installations.paths=<its folder>).
providers.gradleProperty("testJavaVersion").orNull?.let { version ->
    tasks.test {
        javaLauncher.set(javaToolchains.launcherFor { languageVersion.set(JavaLanguageVersion.of(version.toInt())) })
    }
}

// The bridge's fixtures (BridgeFixturesTest reads them from shared/): a change of that file runs the tests again.
tasks.test {
    inputs.file(layout.projectDirectory.file("../../shared/web-client/test/hostbridge.fixtures.json"))
}
