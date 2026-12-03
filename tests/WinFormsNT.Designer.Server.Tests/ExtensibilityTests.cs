// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 6.2: a vendor's designers, found through the [Designer] attributes of its controls in a design assembly next to
///  the runtime assembly (samples/ThirdPartyControl), used for selection, snaplines, smart tags and toolbox values; a
///  designer that throws is replaced by the default one, reported with its stack trace, and the session goes on.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class ExtensibilityTests : FormServerTests
{
    private protected override SampleProject CreateSample()
        => SampleProject.Copy("ThirdPartyControl", Path.Combine("App", "App.csproj"), typeof(WinFormsNT.Design.ComponentDesigner).Assembly.Location);

    [Fact]
    public async Task TheVendorsDesigner_IsUsed()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            // The dial's designer: moved, not resized (no handles), with a smart tag.
            JsonElement[] glyphs = await SelectAsync(client, documentId, "dial1");
            Assert.DoesNotContain(glyphs, g => g.GetProperty("kind").GetString() == "grabHandle");
            Assert.Contains(glyphs, g => g.GetProperty("kind").GetString() == "smartTag");

            // Its snapline at the dial's middle (a baseline, so the text of a label beside it can align).
            JsonElement package = await CallAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "dial1" }, pointer = new { x = 0, y = 0 } });
            JsonElement[] lines = [.. package.GetProperty("snapLines").EnumerateArray()];
            double top = lines.First(l => l.GetProperty("componentId").GetString() == "dial1" && l.GetProperty("type").GetString() == "top").GetProperty("offset").GetDouble();
            JsonElement middle = Assert.Single(lines, l => l.GetProperty("componentId").GetString() == "dial1" && l.GetProperty("type").GetString() == "baseline");
            Assert.Equal(top + 32, middle.GetProperty("offset").GetDouble());
            // The priority its designer set travels with the line (API level 2).
            Assert.Equal("low", middle.GetProperty("priority").GetString());
            await CallAsync(client, "drag/cancel", new { sessionId = package.GetProperty("sessionId").GetString() });
        }
    }

    [Fact]
    public async Task TheVendorsSmartTag_ChangesTheSource()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = "dial1" })).GetProperty("items").EnumerateArray()];
            Assert.Equal(["header", "property", "property", "method"], items.Select(i => i.GetProperty("kind").GetString()));

            await CallAsync(client, "action/invoke", new { documentId, componentId = "dial1", actionId = items[1].GetProperty("id").GetString(), value = 75 });
            Assert.Contains("this.dial1.Value = 75;", Text(documentId), StringComparison.Ordinal);

            // Reset to zero, the default: the statement goes.
            await CallAsync(client, "action/invoke", new { documentId, componentId = "dial1", actionId = items[3].GetProperty("id").GetString() });
            Assert.DoesNotContain("this.dial1.Value", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheVendorsDesigner_GivesTheToolboxValues()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "Vendor.Gauges.Dial", bounds = new { x = 120, y = 70, width = 0, height = 0 }, parentId = root });
            Assert.Equal("dial2", added.GetProperty("componentId").GetString());
            Assert.Contains("this.dial2.Value = 50;", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  API level 2: a vendor's designer adds a child
    ///  component to a new component (<c>AddChild</c>). The host names the child and writes it as a component of the
    ///  form, in the add's one undo step; no fallback to the built-in designer, no WFD6001.
    /// </summary>
    [Fact]
    public async Task ADesignerAddingAChild_WritesItAsAComponent()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string before = Text(documentId);
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "Vendor.Gauges.Deck", bounds = new { x = 120, y = 70, width = 0, height = 0 }, parentId = root });
            Assert.Equal("deck1", added.GetProperty("componentId").GetString());
            Assert.False(added.TryGetProperty("showActions", out _));

            // The form has dial1 already: the child is dial2, a field, created and added to the deck, at 50.
            string text = Text(documentId);
            Assert.Contains("            this.deck1 = new Vendor.Gauges.Deck();\n            this.dial2 = new Vendor.Gauges.Dial();\n", text, StringComparison.Ordinal);
            Assert.Contains("this.deck1.Controls.Add(this.dial2);", text, StringComparison.Ordinal);
            Assert.Contains("this.dial2.Name = \"dial2\";", text, StringComparison.Ordinal);
            Assert.Contains("this.dial2.TabIndex = 0;", text, StringComparison.Ordinal);
            Assert.Contains("this.dial2.Value = 50;", text, StringComparison.Ordinal);
            Assert.Contains("private Vendor.Gauges.Dial dial2;", text, StringComparison.Ordinal);
            await AssertGoldenAsync("Add_VendorChild", documentId);

            // The design loaded from that text has the dial in the deck.
            string? parent = await Core.Platform.UiThread.Current.InvokeAsync(() =>
                ((System.Windows.Forms.Control)_server.Documents.Find(documentId)!.File!.Design!.Find("dial2")!).Parent?.Site?.Name);
            Assert.Equal("deck1", parent);
            Assert.DoesNotContain(client.Notifications, n => n.GetProperty("method").GetString() == "diagnostics/update" && n.ToString().Contains("WFD6001", StringComparison.Ordinal));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>
    ///  API level 2: a vendor's designer adds items to a collection of a new component (<c>AddItem</c>): one
    ///  <c>Add</c> statement each, with the component, in the add's one undo step.
    /// </summary>
    [Fact]
    public async Task ADesignerAddingItems_WritesTheirAddStatements()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string before = Text(documentId);
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "Vendor.Gauges.Ruler", bounds = new { x = 120, y = 70, width = 0, height = 0 }, parentId = root });
            Assert.Equal("ruler1", added.GetProperty("componentId").GetString());
            Assert.Contains(
                "            this.ruler1.Marks.Add(0);\n            this.ruler1.Marks.Add(50);\n            this.ruler1.Marks.Add(100);\n",
                Text(documentId),
                StringComparison.Ordinal);
            await AssertGoldenAsync("Add_VendorItems", documentId);

            // The design loaded from that text has the marks.
            int[] marks = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                object ruler = _server.Documents.Find(documentId)!.File!.Design!.Find("ruler1")!;
                return ((System.Collections.IEnumerable)ruler.GetType().GetProperty("Marks")!.GetValue(ruler)!).Cast<int>().ToArray();
            });
            Assert.Equal([0, 50, 100], marks);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    [Fact]
    public async Task AThrowingDesigner_FallsBack_IsReported_AndTheSessionGoesOn()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            // Selecting asks the designer for its handles: it throws; the default designer answers instead.
            JsonElement[] glyphs = await SelectAsync(client, documentId, "fragile1");
            Assert.Equal(8, glyphs.Count(g => g.GetProperty("kind").GetString() == "grabHandle"));

            JsonElement diagnostics = Params(await client.WaitForNotificationAsync("diagnostics/update")).GetProperty("diagnostics");
            JsonElement fault = Assert.Single(diagnostics.EnumerateArray(), d => d.GetProperty("code").GetString() == "WFD6001");
            string message = fault.GetProperty("message").GetString()!;
            Assert.Contains("Vendor.Gauges.Design.FragileDesigner", message, StringComparison.Ordinal);
            Assert.Contains("The fragile designer failed on purpose.", message, StringComparison.Ordinal);
            Assert.Contains("   at ", message, StringComparison.Ordinal);
            Assert.Equal("fragile1", fault.GetProperty("componentId").GetString());

            // The session goes on: other requests and edits work.
            await SelectAsync(client, documentId, "dial1");
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveRight" });
            Assert.Contains("this.dial1.Location = new System.Drawing.Point(13, 12);", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheDesignAssembly_IsDotNetOnly_OneClassPerExtension()
    {
        // Sources: one public class per file, each a designer, an editor, an action list or an adorner.
        string folder = Path.Combine(SampleProject.RepoRoot, "samples", "ThirdPartyControl", "Vendor.Gauges.Design");
        foreach (string file in Directory.EnumerateFiles(folder, "*.cs"))
        {
            string source = File.ReadAllText(file);
            Assert.Single(Regex.Matches(source, @"\bclass\s+\w+"));
            Assert.DoesNotContain("DllImport", source, StringComparison.Ordinal);
            Assert.DoesNotContain("LibraryImport", source, StringComparison.Ordinal);
            Assert.DoesNotContain("unsafe", source, StringComparison.Ordinal);
        }

        // The built assembly: managed code only (IL, no native methods), and only the extension kinds of the API.
        string path = Directory.EnumerateFiles(Path.Combine(_sample.Directory, "App", "bin"), "Vendor.Gauges.Design.dll", SearchOption.AllDirectories).First();
        System.Runtime.Loader.AssemblyLoadContext context = new("design-scan", isCollectible: true);
        try
        {
            context.Resolving += (c, name) => name.Name == "Vendor.Gauges" ? c.LoadFromAssemblyPath(Path.Combine(Path.GetDirectoryName(path)!, "Vendor.Gauges.dll")) : null;
            Assembly assembly = context.LoadFromAssemblyPath(path);
            assembly.GetModules().Single().GetPEKind(out PortableExecutableKinds kind, out _);
            Assert.True(kind.HasFlag(PortableExecutableKinds.ILOnly));
            Type[] kinds = [typeof(WinFormsNT.Design.ComponentDesigner), typeof(WinFormsNT.Design.PropertyEditor), typeof(WinFormsNT.Design.DesignerActionList), typeof(WinFormsNT.Design.Adorner)];
            Type[] types = [.. assembly.GetTypes().Where(t => !t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute)) && t.DeclaringType is null)];
            Assert.Equal(Directory.GetFiles(folder, "*.cs").Length, types.Length);
            Assert.All(types, t => Assert.Contains(kinds, k => k.IsAssignableFrom(t)));
            foreach (Type type in assembly.GetTypes())
            {
                foreach (MethodInfo method in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    Assert.False(method.Attributes.HasFlag(MethodAttributes.PinvokeImpl), $"{type}.{method.Name} is a P/Invoke.");
                    Assert.False(method.GetMethodImplementationFlags().HasFlag(MethodImplAttributes.Native), $"{type}.{method.Name} is native.");
                }
            }
        }
        finally
        {
            context.Unload();
        }
    }

    private async Task<JsonElement> AddVendorAsync(TestClient client, int documentId, string root, string type)
        => await CallAsync(client, "component/add", new { documentId, toolboxItemId = "Vendor.Gauges." + type, bounds = new { x = 120, y = 70, width = 0, height = 0 }, parentId = root });

    /// <summary>A child added with a new component can have children of its own: a rack comes with a deck, the deck with a dial.</summary>
    [Fact]
    public async Task ADesignerAddingAChildOfAChild_WritesBoth()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string before = Text(documentId);
            Assert.Equal("rack1", (await AddVendorAsync(client, documentId, root, "Rack")).GetProperty("componentId").GetString());
            string text = Text(documentId);
            Assert.Contains("            this.rack1 = new Vendor.Gauges.Rack();\n            this.deck1 = new Vendor.Gauges.Deck();\n            this.dial2 = new Vendor.Gauges.Dial();\n", text, StringComparison.Ordinal);
            Assert.Contains("this.rack1.Controls.Add(this.deck1);", text, StringComparison.Ordinal);
            Assert.Contains("this.deck1.Controls.Add(this.dial2);", text, StringComparison.Ordinal);
            Assert.Contains("this.deck1.Location = new System.Drawing.Point(8, 8);", text, StringComparison.Ordinal);
            Assert.Contains("this.dial2.Value = 25;", text, StringComparison.Ordinal);
            string? chain = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                System.Windows.Forms.Control dial = (System.Windows.Forms.Control)_server.Documents.Find(documentId)!.File!.Design!.Find("dial2")!;
                return $"{dial.Parent?.Site?.Name}/{dial.Parent?.Parent?.Site?.Name}";
            });
            Assert.Equal("deck1/rack1", chain);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>
    ///  A child in a collection other than <c>Controls</c>: a component of the form (created, with its values), added
    ///  to the collection by a statement of the new component's section.
    /// </summary>
    [Fact]
    public async Task ADesignerAddingAChildToACollection_WritesTheComponentAndItsAdd()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string before = Text(documentId);
            await AddVendorAsync(client, documentId, root, "Legend");
            string text = Text(documentId);
            Assert.Contains("this.legendEntry1 = new Vendor.Gauges.LegendEntry();", text, StringComparison.Ordinal);
            Assert.Contains("this.legend1.Entries.Add(this.legendEntry1);", text, StringComparison.Ordinal);
            Assert.Contains("this.legendEntry1.Text = \"First\";", text, StringComparison.Ordinal);
            Assert.Contains("private Vendor.Gauges.LegendEntry legendEntry1;", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Controls.Add(this.legendEntry1)", text, StringComparison.Ordinal);
            await AssertGoldenAsync("Add_VendorCollectionChild", documentId);

            string? entry = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                object legend = _server.Documents.Find(documentId)!.File!.Design!.Find("legend1")!;
                object first = ((System.Collections.IEnumerable)legend.GetType().GetProperty("Entries")!.GetValue(legend)!).Cast<object>().Single();
                return $"{((System.ComponentModel.IComponent)first).Site?.Name}:{first.GetType().GetProperty("Text")!.GetValue(first)}";
            });
            Assert.Equal("legendEntry1:First", entry);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>
    ///  R6 of the review: a vendor's designer that asks for a child the designer cannot write has failed as one that
    ///  throws: the control is added with the built-in designer's values, nothing of the failed attempt is
    ///  written, and the names it took are free.
    /// </summary>
    [Fact]
    public async Task ADesignerAskingForAChildThatCannotBeWritten_FallsBack()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            Assert.Equal("stub1", (await AddVendorAsync(client, documentId, root, "Stub")).GetProperty("componentId").GetString());
            string text = Text(documentId);
            Assert.Contains("this.stub1 = new Vendor.Gauges.Stub();", text, StringComparison.Ordinal);
            Assert.Contains("this.stub1.Size = new System.Drawing.Size(80, 24);", text, StringComparison.Ordinal);
            Assert.DoesNotContain("never written", text, StringComparison.Ordinal);
            Assert.DoesNotContain("stringBuilder", text, StringComparison.Ordinal);

            // The session goes on, and the next child is named from the start.
            await AddVendorAsync(client, documentId, root, "Deck");
            Assert.Contains("this.deck1.Controls.Add(this.dial2);", Text(documentId), StringComparison.Ordinal);
        }
    }
}
