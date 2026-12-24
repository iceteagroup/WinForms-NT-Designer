// Messages: the adapter's helpers that need no Visual Studio (which files the designer opens, their project, the
// client's messages, the server's first line, the pages' URLs, mcp.json).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    public sealed class MessagesTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "winforms-nt-vs-messages-" + Guid.NewGuid().ToString("N"));

        public MessagesTests() => Directory.CreateDirectory(_root);

        public void Dispose()
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        private string Write(string relative, string text = "")
        {
            string path = Path.Combine(_root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }

        /// <summary>A project with a form (Form1.cs, Form1.Designer.cs); returns the form's .cs.</summary>
        private string Form(string folder, string project = "<Project><ItemGroup><PackageReference Include=\"WinFormsNT\" /></ItemGroup></Project>")
        {
            Write(Path.Combine(folder, folder + ".csproj"), project);
            Write(Path.Combine(folder, "Form1.Designer.cs"), "partial class Form1 { }");
            return Write(Path.Combine(folder, "Form1.cs"), "public partial class Form1 : System.Windows.Forms.Form { }");
        }

        [Fact]
        public void DesignerFile_CodeFile_AndFormFiles_NameAFormsFiles()
        {
            Assert.Equal(@"C:\p\F.Designer.cs", Messages.DesignerFile(@"C:\p\F.cs"));
            Assert.Equal(@"C:\p\F.Designer.cs", Messages.DesignerFile(@"C:\p\F.Designer.cs"));
            Assert.Equal(@"C:\p\F.designer.CS", Messages.DesignerFile(@"C:\p\F.designer.CS"));
            Assert.Equal(@"C:\p\F.cs", Messages.CodeFile(@"C:\p\F.Designer.cs"));
            Assert.Equal(@"C:\p\F.cs", Messages.CodeFile(@"C:\p\F.DESIGNER.CS"));
            Assert.Equal(@"C:\p\F.cs", Messages.CodeFile(@"C:\p\F.cs"));
            string[] files = { @"C:\p\F.cs", @"C:\p\F.Designer.cs", @"C:\p\F.resx" };
            Assert.Equal(files, Messages.FormFiles(@"C:\p\F.cs"));
            Assert.Equal(files, Messages.FormFiles(@"C:\p\F.Designer.cs"));
        }

        [Fact]
        public void OutlineCaption_IsTheBuiltInDesignersTitle_WithTheFormsName()
        {
            // the Document Outline window's whole title, as another designer gives it.
            Assert.Equal("Document Outline - SalesForm", Messages.OutlineCaption(@"C:\p\SalesForm.cs"));
            Assert.Equal("Document Outline - SalesForm", Messages.OutlineCaption(@"C:\p\SalesForm.Designer.cs"));
            Assert.Equal("Document Outline - MainForm", Messages.OutlineCaption(@"C:\p\MainForm.vb"));
        }

        [Fact]
        public void IsCultureFile_TellsAFormsCultureFiles_ByTheirNamesShape()
        {
            Assert.True(Messages.IsCultureFile(@"C:\p\F.Designer.cs", @"C:\p\F.it.resx"));
            Assert.True(Messages.IsCultureFile(@"C:\p\F.cs", @"c:\P\f.PT-br.RESX"));
            Assert.True(Messages.IsCultureFile(@"C:\p\F.cs", @"C:\p\F.zh-Hans-CN.resx"));
            // The neutral file, another form's, another folder's, and names that have no culture's shape.
            Assert.False(Messages.IsCultureFile(@"C:\p\F.cs", @"C:\p\F.resx"));
            Assert.False(Messages.IsCultureFile(@"C:\p\F.cs", @"C:\p\G.it.resx"));
            Assert.False(Messages.IsCultureFile(@"C:\p\F.cs", @"C:\q\F.it.resx"));
            Assert.False(Messages.IsCultureFile(@"C:\p\F.cs", @"C:\p\F.backup.resx"));
            Assert.False(Messages.IsCultureFile(@"C:\p\F.cs", @"C:\p\F.i.resx"));
            Assert.False(Messages.IsCultureFile(@"C:\p\F.cs", @"C:\p\F.it.txt"));
            Assert.False(Messages.IsCultureFile(@"C:\p\F.cs", @"C:\p\F.it.de.resx"));
            Assert.False(Messages.IsCultureFile(@"C:\p\F.cs", @"C:\p\F..resx"));

            // Followed as the form's own: its three files and its culture files, not another file of its class.
            Assert.True(Messages.IsFollowed(@"C:\p\F.cs", @"C:\p\F.resx"));
            Assert.True(Messages.IsFollowed(@"C:\p\F.cs", @"C:\p\F.it.resx"));
            Assert.True(Messages.IsFollowed(@"C:\p\F.cs", @"C:\p\f.designer.cs"));
            Assert.False(Messages.IsFollowed(@"C:\p\F.cs", @"C:\p\F.Keys.cs"));
            Assert.True(Messages.IsFollowed(@"C:\p\F.cs", @"C:\p\F.Designer.xaml"));
            Assert.True(Messages.RemovesFile(@"C:\p\F.Designer.xaml", ""));
        }

        [Fact]
        public void RemovesFile_IsAResourceFileLeftWithNoText()
        {
            Assert.True(Messages.RemovesFile(@"C:\p\F.it.resx", ""));
            Assert.True(Messages.RemovesFile(@"C:\p\F.RESX", ""));
            Assert.False(Messages.RemovesFile(@"C:\p\F.it.resx", "<root/>"));
            Assert.False(Messages.RemovesFile(@"C:\p\F.cs", ""));
        }

        [Fact]
        public void CultureFiles_AreTheOnesOnDisk()
        {
            string form = Form("App");
            Assert.Empty(Messages.CultureFiles(form));
            string italian = Write(@"App\Form1.it.resx");
            string brazilian = Write(@"App\Form1.pt-BR.resx");
            Write(@"App\Form1.resx");
            Write(@"App\Form1.backup.resx");
            Write(@"App\Form2.it.resx");
            Assert.Equal(new[] { italian, brazilian }, Messages.CultureFiles(form));
            Assert.Equal(new[] { italian, brazilian }, Messages.CultureFiles(Messages.DesignerFile(form)));
        }

        [Fact]
        public void IsDesignable_IsACsFileWhoseDesignerFileExists()
        {
            string form = Form("App");
            string plain = Write(@"App\Program.cs");
            string text = Write(@"App\Notes.txt");
            Write(@"App\Notes.Designer.cs");

            Assert.True(Messages.IsDesignable(form));
            Assert.True(Messages.IsDesignable(Messages.DesignerFile(form)));
            Assert.True(Messages.IsDesignable(form.ToUpperInvariant().Replace(".CS", ".cs")));
            Assert.False(Messages.IsDesignable(plain));
            Assert.False(Messages.IsDesignable(text));
            Assert.False(Messages.IsDesignable(""));
            Assert.False(Messages.IsDesignable(null!));
        }

        /// <summary>a part named otherwise, a form kept in one file, a class its constructor builds, a control.</summary>
        [Fact]
        public void IsDesignable_IsAlsoAClassWithoutADesignerFile()
        {
            Assert.True(Messages.IsDesignable(Write(@"D\Parts.Layout.cs", "partial class Parts { private void InitializeComponent() { } }")));
            Assert.True(Messages.IsDesignable(Write(@"D\OneFile.cs", "class OneFile : Form { void InitializeComponent ( ) { } }")));
            Assert.True(Messages.IsDesignable(Write(@"D\CodeFirst.cs", "public class CodeFirst : System.Windows.Forms.Form { public CodeFirst() { Controls.Add(new Button()); } }")));
            Assert.True(Messages.IsDesignable(Write(@"D\Rating.cs", "public class Rating : Control { }")));
            Assert.True(Messages.IsDesignable(Write(@"D\Panel1.cs", "public class Panel1 : UserControl { }")));
            Assert.False(Messages.IsDesignable(Write(@"D\Model.cs", "public class Model : INotifyPropertyChanged { }")));
            Assert.False(Messages.IsDesignable(Write(@"D\Helpers.cs", "static class Helpers { static void Initialize() { } }")));
        }

        /// <summary>a form's parts found as the server finds them beside each other.</summary>
        [Fact]
        public void FormFiles_FindsThePartsAsTheServerDoes()
        {
            string main = Write(@"P\Parts.cs", "public partial class Parts : Form { }");
            string layout = Write(@"P\Parts.Layout.cs", "partial class Parts { private void InitializeComponent() { } }");
            string[] expected = { main, layout, Path.Combine(_root, @"P\Parts.resx") };
            Assert.Equal(expected, Messages.FormFiles(main));
            Assert.Equal(expected, Messages.FormFiles(layout));
            Assert.True(Messages.IsCultureFile(layout, Path.Combine(_root, @"P\Parts.de.resx")));
            Assert.False(Messages.IsCultureFile(layout, Path.Combine(_root, @"P\Parts.Layout.de.resx")));

            string one = Write(@"P\One.cs", "class One : Form { void InitializeComponent() { } }");
            Assert.Equal(new[] { one, one, Path.Combine(_root, @"P\One.resx") }, Messages.FormFiles(one));

            string lower = Write(@"P\Lower.cs", "partial class Lower : Form { }");
            string lowerDesigner = Write(@"P\Lower.designer.cs", "partial class Lower { }");
            Assert.Equal(new[] { lower, lowerDesigner }, Messages.FormFiles(lower).Take(2));
            Assert.Equal(new[] { lower, lowerDesigner }, Messages.FormFiles(lowerDesigner).Take(2));
        }

        [Fact]
        public void Kind_IsReadFromTheBaseClass()
        {
            Assert.Equal(DesignKind.Form, Messages.Kind(Form("App")));
            // From the .Designer.cs path too: the .cs is read first.
            Assert.Equal(DesignKind.Form, Messages.Kind(Messages.DesignerFile(Form("App"))));

            Write(@"K\Gauge.Designer.cs", "partial class Gauge { }");
            Assert.Equal(DesignKind.UserControl, Messages.Kind(Write(@"K\Gauge.cs", "namespace K { public partial class Gauge : global::System.Windows.Forms.UserControl { } }")));
            Assert.Equal(DesignKind.Form, Messages.Kind(Write(@"K\Derived.cs", "partial class Derived : BaseForm { }")));
            Assert.Equal(DesignKind.Form, Messages.Kind(Write(@"K\Generic.cs", "partial class Generic<T> : Form where T : class { }")));
            Assert.Equal(DesignKind.Component, Messages.Kind(Write(@"K\Timer1.cs", "partial class Timer1 : System.ComponentModel.Component { }")));
            // No base class in the .cs: the .Designer.cs is read.
            Write(@"K\Split.Designer.cs", "partial class Split : UserControl { }");
            Assert.Equal(DesignKind.UserControl, Messages.Kind(Write(@"K\Split.cs", "partial class Split { }")));
            // Nothing to read: a component.
            Assert.Equal(DesignKind.Component, Messages.Kind(Path.Combine(_root, "K", "Missing.cs")));
        }

        /// <summary>a VB form's .vb, .Designer.vb and .resx; its base type from Inherits; its .vbproj.</summary>
        [Fact]
        public void VisualBasicForms_AreFoundAsCSharpForms()
        {
            Assert.Equal(@"C:\p\F.Designer.vb", Messages.DesignerFile(@"C:\p\F.vb"));
            Assert.Equal(@"C:\p\F.vb", Messages.CodeFile(@"C:\p\F.Designer.vb"));
            Assert.Equal(@"C:\p\F.vb", Messages.CodeFile(@"C:\p\F.DESIGNER.VB"));
            Assert.True(Messages.IsDesignerPart(@"C:\p\F.designer.vb"));
            Assert.False(Messages.IsDesignerPart(@"C:\p\F.vb"));

            Write(@"Vb\Vb.vbproj", "<Project><ItemGroup><PackageReference Include=\"WinFormsNT\" /></ItemGroup></Project>");
            string designer = Write(@"Vb\Form1.Designer.vb", "Partial Class Form1\r\n    Inherits System.Windows.Forms.Form\r\n    Private Sub InitializeComponent()\r\n    End Sub\r\nEnd Class");
            string code = Write(@"Vb\Form1.vb", "Public Class Form1\r\nEnd Class");
            string control = Write(@"Vb\Card.Designer.vb", "Partial Class Card\r\n    Inherits Global.System.Windows.Forms.UserControl\r\nEnd Class");
            Write(@"Vb\Card.vb", "Public Class Card\r\nEnd Class");
            Assert.Equal(new[] { code, designer, Path.Combine(_root, "Vb", "Form1.resx") }, Messages.FormFiles(code));
            Assert.Equal(new[] { code, designer, Path.Combine(_root, "Vb", "Form1.resx") }, Messages.FormFiles(designer));
            Assert.True(Messages.IsDesignable(code));
            Assert.True(Messages.IsWinFormsNTForm(code));
            Assert.Equal(DesignKind.Form, Messages.Kind(code));
            Assert.Equal(DesignKind.UserControl, Messages.Kind(control));
            Assert.False(Messages.IsDesignable(Write(@"Vb\Module1.vb", "Module Module1\r\nEnd Module")));
            Assert.Equal(Path.Combine(_root, "Vb", "Vb.vbproj"), Messages.FindProject(code));
            Assert.Equal(new[] { Path.Combine(_root, "Vb", "Vb.vbproj") }, Messages.ProjectsWithForms(_root, 5));

            // A part named otherwise declares InitializeComponent in VB's spelling.
            string main = Write(@"Vb\Parts.vb", "Public Class Parts\r\nEnd Class");
            string layout = Write(@"Vb\Parts.Layout.vb", "Partial Class Parts\r\n    private sub initializeComponent()\r\n    End Sub\r\nEnd Class");
            Assert.Equal(new[] { main, layout }, Messages.FormFiles(main).Take(2));
        }

        [Fact]
        public void FindProject_IsTheNearestProjectAbove()
        {
            string form = Form("App");
            string nested = Write(@"App\Forms\Dialogs\Dialog.cs");

            Assert.Equal(Path.Combine(_root, "App", "App.csproj"), Messages.FindProject(form));
            Assert.Equal(Path.Combine(_root, "App", "App.csproj"), Messages.FindProject(nested));
            // A folder with no project above it (the temporary folder has none).
            Assert.Null(Messages.FindProject(Write(@"Loose\File.cs")));
        }

        [Fact]
        public void IsWinFormsNTProject_NeedsTheWinFormsNTPackage_AndRefusesStockWinForms()
        {
            string package = Write(@"A\A.csproj", "<Project><ItemGroup><PackageReference Include=\"WinFormsNT\" Version=\"1.0.0\" /></ItemGroup></Project>");
            string reference = Write(@"B\B.csproj", "<Project><ItemGroup><ProjectReference Include=\"..\\..\\src\\WinFormsNT.csproj\" /></ItemGroup></Project>");
            string stock = Write(@"C\C.csproj", "<Project><PropertyGroup><UseWindowsForms> True </UseWindowsForms></PropertyGroup><ItemGroup><PackageReference Include=\"WinFormsNT\" /></ItemGroup></Project>");
            string none = Write(@"D\D.csproj", "<Project />");
            // Referenced through Directory.Build.props or central versions: only the restored assets name the package.
            string restored = Write(@"E\E.csproj", "<Project />");
            Write(@"E\obj\project.assets.json", "{ \"libraries\": { \"WinFormsNT/1.0.0\": { } } }");
            string missing = Path.Combine(_root, "F", "F.csproj");
            Directory.CreateDirectory(Path.GetDirectoryName(missing)!);

            Assert.True(Messages.IsWinFormsNTProject(package));
            Assert.True(Messages.IsWinFormsNTProject(reference));
            Assert.False(Messages.IsWinFormsNTProject(stock));
            Assert.False(Messages.IsWinFormsNTProject(none));
            Assert.True(Messages.IsWinFormsNTProject(restored));
            Assert.False(Messages.IsWinFormsNTProject(missing));
        }

        [Fact]
        public void IsWinFormsNTProject_IsReadAgainWhenTheProjectChanges()
        {
            string project = Write(@"A\A.csproj", "<Project />");
            File.SetLastWriteTimeUtc(project, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            Assert.False(Messages.IsWinFormsNTProject(project));

            // The answer is kept while the file's time is the same...
            File.WriteAllText(project, "<Project><ItemGroup><PackageReference Include=\"WinFormsNT\" /></ItemGroup></Project>");
            File.SetLastWriteTimeUtc(project, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            Assert.False(Messages.IsWinFormsNTProject(project));

            // ...and read again when it changed.
            File.SetLastWriteTimeUtc(project, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
            Assert.True(Messages.IsWinFormsNTProject(project));
        }

        [Fact]
        public void IsWinFormsNTForm_IsADesignableFormOfAWinFormsNTProject()
        {
            string form = Form("App");
            string stock = Form("Stock", "<Project><PropertyGroup><UseWindowsForms>true</UseWindowsForms></PropertyGroup></Project>");
            // A .Designer.cs without its .cs (a settings or resources file) is not a form.
            Write(@"App\Resources.Designer.cs");

            Assert.True(Messages.IsWinFormsNTForm(form));
            Assert.True(Messages.IsWinFormsNTForm(Messages.DesignerFile(form)));
            Assert.False(Messages.IsWinFormsNTForm(stock));
            Assert.False(Messages.IsWinFormsNTForm(Path.Combine(_root, "App", "Resources.Designer.cs")));
            Assert.False(Messages.IsWinFormsNTForm(Write(@"App\Program.cs")));
        }

        [Theory]
        [InlineData("Release|AnyCPU", "Release")]
        [InlineData("Debug", "Debug")]
        [InlineData(" Release-x64_1.0 |x64", "Release-x64_1.0")]
        [InlineData("Debug Fast|AnyCPU", null)]
        [InlineData("-bl|AnyCPU", null)]
        [InlineData("..|AnyCPU", null)]
        [InlineData("Debug;Release", null)]
        [InlineData("Debug\nRelease", null)]
        [InlineData("|AnyCPU", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void ConfigurationName_IsTheConfigurationPart_WhenTheServerAcceptsIt(string? canonicalName, string? expected)
            => Assert.Equal(expected, Messages.ConfigurationName(canonicalName));

        [Theory]
        [InlineData("{\"port\":5123,\"url\":\"http://127.0.0.1:5123/\"}", 5123)]
        [InlineData("{ \"port\": 80 }", 80)]
        [InlineData("{\"url\":\"x\"}", 0)]
        [InlineData("{\"port\":\"5123\"}", 0)]
        [InlineData("{\"port\":51.5}", 0)]
        [InlineData("[5123]", 0)]
        [InlineData("5123", 0)]
        [InlineData("info: listening", 0)]
        [InlineData("", 0)]
        public void Port_IsReadFromTheServersFirstLine(string line, int expected)
            => Assert.Equal(expected, Messages.Port(line));

        [Fact]
        public void EditorUrl_AndToolWindowUrl_CarryTheTokenInTheFragment()
        {
            CultureInfo before = Thread.CurrentThread.CurrentUICulture;
            try
            {
                Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
                Assert.Equal("de-DE", Messages.Language);
                Assert.Equal(
                    "http://127.0.0.1:5000/?open=C%3A%5Cmy%20app%5CF%231.cs&host=vs&status=host&theme=dark&lang=de-DE#token=t0k",
                    Messages.EditorUrl(5000, @"C:\my app\F#1.cs", "dark", panelsHidden: false, "t0k"));
                Assert.Equal(
                    "http://127.0.0.1:5000/?open=F.cs&host=vs&status=host&theme=light&panels=hidden&lang=de-DE#token=t0k",
                    Messages.EditorUrl(5000, "F.cs", "light", panelsHidden: true, "t0k"));
                Assert.Equal(
                    "http://127.0.0.1:5000/?view=properties&attach=7&host=vs&status=host&theme=dark&lang=de-DE#token=t0k",
                    Messages.ToolWindowUrl(5000, "properties", 7, "dark", "t0k"));
            }
            finally
            {
                Thread.CurrentThread.CurrentUICulture = before;
            }
        }

        [Fact]
        public void Parse_AcceptsAnObjectWithAType()
        {
            JObject? message = Messages.Parse("{\"type\":\"ready\",\"documentId\":4}");
            Assert.NotNull(message);
            Assert.Equal("ready", (string?)message!["type"]);
            Assert.Equal(4, (int?)message["documentId"]);

            Assert.Null(Messages.Parse("{\"documentId\":4}"));
            Assert.Null(Messages.Parse("{\"type\":{\"a\":1}}"));
            Assert.Null(Messages.Parse("[1,2]"));
            Assert.Null(Messages.Parse("not json"));
            Assert.Null(Messages.Parse(""));
        }

        [Fact]
        public void Edits_AndApply_ApplyASourceChangeInOrder()
        {
            JObject message = Messages.Parse("{\"type\":\"sourceChanged\",\"documentId\":1,\"path\":\"F.Designer.cs\",\"edits\":[{\"start\":1,\"end\":3,\"newText\":\"-XYZ-\"},{\"start\":4,\"end\":5,\"newText\":\"\"},7,{}]}")!;

            IReadOnlyList<TextEdit> edits = Messages.Edits(message);

            // What is not an object is skipped; missing fields are 0 and "".
            Assert.Equal(3, edits.Count);
            Assert.Equal((1, 3, "-XYZ-"), (edits[0].Start, edits[0].End, edits[0].NewText));
            Assert.Equal((4, 5, ""), (edits[1].Start, edits[1].End, edits[1].NewText));
            Assert.Equal((0, 0, ""), (edits[2].Start, edits[2].End, edits[2].NewText));
            // Each edit's offsets are in the text the previous one left.
            Assert.Equal("a-XY-d", Messages.Apply("abcd", edits));
            Assert.Equal("abcd", Messages.Apply("abcd", Array.Empty<TextEdit>()));
            Assert.Empty(Messages.Edits(Messages.Parse("{\"type\":\"sourceChanged\"}")!));
            Assert.Empty(Messages.Edits(Messages.Parse("{\"type\":\"sourceChanged\",\"edits\":3}")!));
        }

        [Fact]
        public void TheHostsMessages_AreWrittenAsTheClientReadsThem()
        {
            Assert.Equal("{\"type\":\"reload\",\"path\":\"C:\\\\p\\\\F.cs\",\"text\":\"x\\n\\\"y\\\"\"}", Messages.Reload(@"C:\p\F.cs", "x\n\"y\""));
            Assert.Equal("{\"type\":\"save\"}", Messages.Save());
            Assert.Equal("{\"type\":\"active\"}", Messages.Active());
            Assert.Equal("{\"type\":\"theme\",\"theme\":\"dark\"}", Messages.Theme("dark"));
            Assert.Equal("{\"type\":\"tool\",\"itemId\":\"System.Windows.Forms.Button\"}", Messages.Tool("System.Windows.Forms.Button"));
            Assert.Equal("{\"type\":\"tool\",\"itemId\":null}", Messages.Tool(null));
            Assert.Equal("{\"type\":\"addTool\",\"itemId\":\"System.Windows.Forms.Button\"}", Messages.AddTool("System.Windows.Forms.Button"));
        }

        private static RunningServer Server(string project, int port, string token, bool mcp)
            => new RunningServer(project, port, token, Process.GetCurrentProcess(), mcp);

        [Fact]
        public void McpConfig_ListsTheRunningServers_AndKeepsTheUsersOwn()
        {
            Assert.Equal("winforms-nt-designer-my.app", Messages.McpName(@"C:\work\My.App\My.App.csproj"));
            string existing = "{ \"inputs\": [ 1 ], \"servers\": { \"github\": { \"type\": \"http\", \"url\": \"https://example.test/mcp\" },"
                + " \"winforms-nt-designer-old\": { \"type\": \"http\", \"url\": \"http://127.0.0.1:1/mcp\" },"
                + " \"WinForms-NT-Designer-Other\": { \"type\": \"http\" } } }";

            string? written = Messages.McpConfig(existing, new[]
            {
                Server(@"C:\work\App\App.csproj", 5123, "abc", mcp: true),
                Server(@"C:\work\NoMcp\NoMcp.csproj", 5124, "def", mcp: false),
            });

            Assert.NotNull(written);
            JObject config = JObject.Parse(written!);
            JObject servers = (JObject)config["servers"]!;
            // The user's server and other settings stay; ours are replaced by the running ones that serve MCP.
            Assert.Equal(new[] { "github", "winforms-nt-designer-app" }, servers.Properties().Select(p => p.Name));
            Assert.Equal("https://example.test/mcp", (string?)servers["github"]!["url"]);
            Assert.True(JToken.DeepEquals(new JArray(1), config["inputs"]));
            JObject ours = (JObject)servers["winforms-nt-designer-app"]!;
            Assert.Equal("http", (string?)ours["type"]);
            Assert.Equal("http://127.0.0.1:5123/mcp", (string?)ours["url"]);
            Assert.Equal("Bearer abc", (string?)ours["headers"]!["Authorization"]);
        }

        [Fact]
        public void McpConfig_IsNullWhenNothingChanges_AndLeavesAFileThatIsNotJsonAlone()
        {
            RunningServer[] running = { Server(@"C:\work\App\App.csproj", 5123, "abc", mcp: true) };

            // No file yet: it is written, also with no server (an empty list).
            string? first = Messages.McpConfig(null, running);
            Assert.NotNull(first);
            Assert.Equal("{\"servers\":{}}", JObject.Parse(Messages.McpConfig("  ", Array.Empty<RunningServer>())!).ToString(Newtonsoft.Json.Formatting.None));

            // The same servers again: nothing to write.
            Assert.Null(Messages.McpConfig(first, running));
            // Another port (the server restarted): written.
            Assert.Contains(":5200/mcp", Messages.McpConfig(first, new[] { Server(@"C:\work\App\App.csproj", 5200, "abc", mcp: true) }));
            // The servers stopped: ours are removed.
            Assert.Equal("{\"servers\":{}}", JObject.Parse(Messages.McpConfig(first, Array.Empty<RunningServer>())!).ToString(Newtonsoft.Json.Formatting.None));
            // The user's file is not JSON: left alone.
            Assert.Null(Messages.McpConfig("{ not json", running));
        }

        [Fact]
        public void ProjectsWithForms_FindsTheProjectsOfForms_UpToTheLimit()
        {
            Form("App");
            Form("Lib");
            Form("Third");
            // A project without forms, a .Designer.cs without its .cs, and forms in folders that are skipped.
            Write(@"Plain\Plain.csproj", "<Project />");
            Write(@"Plain\Helper.cs");
            Write(@"Plain\Resources.Designer.cs");
            Write(@"App\obj\Ignored.Designer.cs");
            Write(@"App\obj\Ignored.cs");
            Write(@"node_modules\Pkg\Pkg.csproj", "<Project />");
            Write(@"node_modules\Pkg\Form9.Designer.cs");
            Write(@"node_modules\Pkg\Form9.cs");
            // A stock WinForms project's forms, and a WPF project's, get no server.
            Form("StockApp", "<Project><PropertyGroup><UseWindowsForms>true</UseWindowsForms></PropertyGroup></Project>");
            Form("Wpf", "<Project><PropertyGroup><UseWPF>true</UseWPF></PropertyGroup></Project>");
            // A second form of a project names it once.
            Write(@"App\Forms\Form2.Designer.cs");
            Write(@"App\Forms\Form2.cs");

            string[] all = { Path.Combine(_root, "App", "App.csproj"), Path.Combine(_root, "Lib", "Lib.csproj"), Path.Combine(_root, "Third", "Third.csproj") };
            Assert.Equal(all, Messages.ProjectsWithForms(_root, limit: 10).OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
            Assert.Equal(2, Messages.ProjectsWithForms(_root, limit: 2).Count);
            Assert.Empty(Messages.ProjectsWithForms(_root, limit: 0));
            // Deeper than the depth: not found.
            Assert.Empty(Messages.ProjectsWithForms(_root, limit: 10, depth: 0));
            Assert.Empty(Messages.ProjectsWithForms(Path.Combine(_root, "missing"), limit: 10));
        }
    }
}
