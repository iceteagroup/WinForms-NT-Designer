// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;
using System.ComponentModel.Design.Serialization;
using System.Text.Json;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The design-time services a designer finds with GetService, as Visual Studio's host gives them: the component change
///  service tells of every change made to the live design (a property set, a rename, a deletion, a component the
///  designer host creates), the designer host raises LoadComplete and Activated once the design's designers exist and
///  Deactivated when the design is reloaded, and the names, references, extender and event binding services answer.
///  An event a designer wires through the event binding service is written with its change, with a stub.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class DesignServicesTests : FormServerTests
{
    private protected override SampleProject CreateSample()
    {
        SampleProject sample = SampleProject.Copy("ThirdPartyControl", Path.Combine("App", "App.csproj"), typeof(WinFormsNT.Design.ComponentDesigner).Assembly.Location);

        // The dial's smart tag gets Wire: it wires the dial's Click to a new handler through the event binding service.
        string actions = Path.Combine(sample.Directory, "Vendor.Gauges.Design", "DialActions.cs");
        string source = File.ReadAllText(actions);
        const string Reset = "        public void Reset() => SetProperty(nameof(Dial.Value), 0);";
        const string ResetItem = "            new DesignerActionMethodItem(nameof(Reset), \"Reset to zero\"),";
        Assert.Contains(Reset, source, StringComparison.Ordinal);
        File.WriteAllText(actions, source
            .Replace(Reset, Reset + """


                    public void Copy()
                    {
                        var serializer = (System.ComponentModel.Design.Serialization.IDesignerSerializationService)GetService(typeof(System.ComponentModel.Design.Serialization.IDesignerSerializationService))!;
                        serializer.Deserialize(serializer.Serialize(new[] { Component }));
                    }

                    public void Remove()
                    {
                        var commands = (System.ComponentModel.Design.IMenuCommandService)GetService(typeof(System.ComponentModel.Design.IMenuCommandService))!;
                        var selection = (System.ComponentModel.Design.ISelectionService)GetService(typeof(System.ComponentModel.Design.ISelectionService))!;
                        selection.SetSelectedComponents(new[] { Component });
                        if (!commands.GlobalInvoke(System.ComponentModel.Design.StandardCommands.Delete))
                        {
                            throw new System.InvalidOperationException("Delete was not run.");
                        }
                    }

                    public void Wire()
                    {
                        var events = (System.ComponentModel.Design.IEventBindingService)GetService(typeof(System.ComponentModel.Design.IEventBindingService))!;
                        System.ComponentModel.EventDescriptor click = System.ComponentModel.TypeDescriptor.GetEvents(Component)["Click"]!;
                        events.GetEventProperty(click).SetValue(Component, events.CreateUniqueMethodName(Component, click));
                    }
            """, StringComparison.Ordinal)
            .Replace(ResetItem, ResetItem + "\n            new DesignerActionMethodItem(nameof(Wire), \"Wire\"),\n            new DesignerActionMethodItem(nameof(Copy), \"Copy\"),\n            new DesignerActionMethodItem(nameof(Remove), \"Remove\"),", StringComparison.Ordinal));
        // The dial's designer listens for components added to the design: one named "watched…" gets its Text set,
        // through the component change service, as Visual Studio's designers do on ComponentAdded.
        string designer = Path.Combine(sample.Directory, "Vendor.Gauges.Design", "DialDesigner.cs");
        source = File.ReadAllText(designer);
        const string Rules = "        public override SelectionRules SelectionRules => SelectionRules.Moveable;";
        Assert.Contains(Rules, source, StringComparison.Ordinal);
        File.WriteAllText(designer, source.Replace(Rules, Rules + """


                    public override void Initialize(System.ComponentModel.IComponent component)
                    {
                        base.Initialize(component);
                        if (GetService(typeof(IComponentChangeService)) is IComponentChangeService changes)
                        {
                            changes.ComponentAdded += (_, e) =>
                            {
                                if (e.Component is System.Windows.Forms.CheckBox added && e.Component != Component)
                                {
                                    SetProperty(added, "Text", "Seen by " + Component.Site!.Name + " as " + added.Site!.Name);
                                }
                            };
                        }
                    }
            """, StringComparison.Ordinal));
        return sample;
    }

    private async Task<List<JsonElement>> NotifiedAsync(TestClient client, string method, object parameters)
    {
        client.Notifications.Clear();
        await CallAsync(client, method, parameters);
        return [.. client.Notifications];
    }

    private Task<List<JsonElement>> SelectedAsync(TestClient client, int documentId, params string[] ids) => NotifiedAsync(client, "selection/set", new { documentId, componentIds = ids });

    private LoadedDesign Design(int documentId) => FileOf(documentId).Design!;

    private DesignerFile FileOf(int documentId) => _server.Documents.Find(documentId)!.File!;

    private static Task<T> Ui<T>(Func<T> call) => Core.Platform.UiThread.Current.InvokeAsync(call);

    private static T Service<T>(LoadedDesign design, string component)
        where T : class => (T)design.Find(component)!.Site!.GetService(typeof(T))!;

    [Fact]
    public async Task TheChangeService_TellsOfEveryChange_AndTheHost_OfItsLoadAndReload()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            await SelectedAsync(client, documentId, root);
            List<string> told = [];
            LoadedDesign design = Design(documentId);

            // Loaded: every designer exists, so the host is no longer loading; a reload deactivates it.
            Assert.False(await Ui(() =>
            {
                IDesignerHost host = Service<IDesignerHost>(design, "dial1");
                IComponentChangeService changes = Service<IComponentChangeService>(design, "dial1");
                changes.ComponentChanging += (_, e) => told.Add($"changing {((IComponent)e.Component!).Site!.Name}.{e.Member?.Name}");
                changes.ComponentChanged += (_, e) => told.Add($"changed {((IComponent)e.Component!).Site!.Name}.{e.Member?.Name}");
                host.Deactivated += (_, _) => told.Add("deactivated");
                return host.Loading;
            }));

            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "dial1" }, name = "Value", value = 9 });
            Assert.Contains("this.dial1.Value = 9;", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("changing dial1.Value", told);
            Assert.Contains("changed dial1.Value", told);
            Assert.Equal("deactivated", told[^1]);

            // A rename, on the design loaded after the change.
            told.Clear();
            design = Design(documentId);
            Assert.NotNull(await Ui(() =>
            {
                IComponentChangeService changes = Service<IComponentChangeService>(design, "dial1");
                changes.ComponentRename += (_, e) => told.Add($"rename {e.OldName} {e.NewName}");
                return changes;
            }));
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "dial1" }, name = "Name", value = "dial9" });
            Assert.Equal(["rename dial1 dial9"], told);

            // A deletion.
            told.Clear();
            await SelectedAsync(client, documentId, root);
            design = Design(documentId);
            Assert.False(await Ui(() =>
            {
                IComponentChangeService changes = Service<IComponentChangeService>(design, "dial9");
                changes.ComponentRemoving += (_, e) => told.Add($"removing {e.Component!.Site!.Name}");
                changes.ComponentRemoved += (_, e) => told.Add($"removed {e.Component!.Site!.Name}");
                return Service<IDesignerHost>(design, "dial9").Loading;
            }));
            await CallAsync(client, "component/delete", new { documentId, componentIds = new[] { "dial9" } });
            Assert.Equal(["removing dial9", "removed dial9"], told);
        }
    }

    [Fact]
    public async Task TheDesignerHost_TellsOfTheComponentsItCreates()
    {
        (TestClient client, int documentId, _) = await OpenAsync("DeckForm");
        await using (client)
        {
            await SelectedAsync(client, documentId, "deck1");
            List<string> told = [];
            LoadedDesign design = Design(documentId);
            await Ui(() =>
            {
                IComponentChangeService changes = Service<IComponentChangeService>(design, "deck1");
                changes.ComponentAdding += (_, e) => told.Add($"adding {e.Component!.GetType().Name}");
                changes.ComponentAdded += (_, e) => told.Add($"added {e.Component!.Site!.Name}");
                return changes;
            });

            await CallAsync(client, "adorner/click", new { documentId, adornerId = "deck1:add" });
            Assert.Equal(["adding Dial", "added dial2"], told);
        }
    }

    [Fact]
    public async Task AComponentAddedFromTheToolboxOrPasted_IsTold_AndWhatListenersChangeIsInTheSameUndoStep()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            await SelectedAsync(client, documentId, root);
            string original = Text(documentId);

            // From the toolbox: the dial's designer sets the new check box's text, written with the drop.
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.CheckBox", bounds = new { x = 10, y = 10, width = 0, height = 0 }, parentId = root });
            Assert.Contains("this.checkBox1.Text = \"Seen by dial1 as checkBox1\";", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // Pasted: each copy is told too.
            await CallAsync(client, "redo", new { documentId });
            string added = Text(documentId);
            await SelectedAsync(client, documentId, "checkBox1");
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "checkBox1" } });
            await CallAsync(client, "clipboard/paste", new { documentId, parentId = root });
            Assert.Contains("this.checkBox2.Text = \"Seen by dial1 as checkBox2\";", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(added, Text(documentId));
        }
    }

    [Fact]
    public async Task TheNamesReferencesAndExtenderServices_Answer()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            await SelectedAsync(client, documentId, root);
            LoadedDesign design = Design(documentId);
            await Ui(() =>
            {
                INameCreationService names = Service<INameCreationService>(design, "dial1");
                string name = names.CreateName(design.Container, design.Find("dial1")!.GetType());
                Assert.StartsWith("dial", name, StringComparison.Ordinal);
                Assert.NotEqual("dial1", name);
                Assert.True(names.IsValidName(name));
                Assert.False(names.IsValidName("dial1"));
                Assert.False(names.IsValidName("1dial"));
                Assert.Throws<ArgumentException>(() => names.ValidateName("dial1"));

                IReferenceService references = Service<IReferenceService>(design, "dial1");
                Assert.Same(design.Find("dial1"), references.GetReference("dial1"));
                Assert.Same(design.Root, references.GetReference(root));
                Assert.Equal("dial1", references.GetName(design.Find("dial1")!));
                Assert.Contains(design.Find("dial1"), references.GetReferences(typeof(System.Windows.Forms.Control)));

                // A provider a designer adds extends the designed components for TypeDescriptor.
                IExtenderProviderService extenders = Service<IExtenderProviderService>(design, "dial1");
                Hint hint = new();
                extenders.AddExtenderProvider(hint);
                Assert.NotNull(TypeDescriptor.GetProperties(design.Find("dial1")!)["Hint"]);
                extenders.RemoveExtenderProvider(hint);
                Assert.Null(TypeDescriptor.GetProperties(design.Find("dial1")!)["Hint"]);

                // The event binding service: an event as a property, with no handler yet; set only inside a change.
                IEventBindingService events = Service<IEventBindingService>(design, "dial1");
                EventDescriptor click = TypeDescriptor.GetEvents(design.Find("dial1")!)["Click"]!;
                PropertyDescriptor property = events.GetEventProperty(click);
                Assert.Same(click, events.GetEvent(property));
                Assert.Null(property.GetValue(design.Find("dial1")));
                Assert.Equal("dial1_Click", events.CreateUniqueMethodName(design.Find("dial1")!, click));
                Assert.Throws<InvalidOperationException>(() => property.SetValue(design.Find("dial1"), "dial1_Click"));
                Assert.False(events.ShowCode());
                return true;
            });
        }
    }

    [Fact]
    public async Task AnEventADesignerWires_IsWrittenWithItsChange_WithAStub()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string original = Text(documentId);
            string? code = FileOf(documentId).CodeText;
            string actionId = (await CallAsync(client, "action/list", new { documentId, componentId = "dial1" })).GetProperty("items").EnumerateArray()
                .Single(i => i.GetProperty("displayName").GetString() == "Wire").GetProperty("id").GetString()!;
            await CallAsync(client, "action/invoke", new { documentId, componentId = "dial1", actionId });
            Assert.Contains("this.dial1.Click += new System.EventHandler(this.dial1_Click);", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("void dial1_Click(", FileOf(documentId).CodeText, StringComparison.Ordinal);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.Equal(code, FileOf(documentId).CodeText);
        }
    }

    private async Task InvokeAsync(TestClient client, int documentId, string name)
    {
        string actionId = (await CallAsync(client, "action/list", new { documentId, componentId = "dial1" })).GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("displayName").GetString() == name).GetProperty("id").GetString()!;
        await CallAsync(client, "action/invoke", new { documentId, componentId = "dial1", actionId });
    }

    [Fact]
    public async Task AStandardCommandADesignerInvokes_RunsTheDesignersOwn_AndSerializationCopiesAsPasteDoes()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            await SelectedAsync(client, documentId, root);
            string original = Text(documentId);

            // Serialize and deserialize: a copy of the dial is pasted once the callback has ended.
            await InvokeAsync(client, documentId, "Copy");
            Assert.Contains("this.dial2 = new Vendor.Gauges.Dial();", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // StandardCommands.Delete through the menu command service: the designer's Delete, on the selection.
            await InvokeAsync(client, documentId, "Remove");
            Assert.DoesNotContain("this.dial1 = new", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    [Fact]
    public async Task TheMenuCommandAndSmartTagServices_Answer()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            await SelectedAsync(client, documentId, "dial1");
            LoadedDesign design = Design(documentId);
            await Ui(() =>
            {
                IMenuCommandService commands = Service<IMenuCommandService>(design, "dial1");
                int invoked = 0;
                CommandID id = new(Guid.NewGuid(), 1);
                MenuCommand command = new((_, _) => invoked++, id);
                commands.AddCommand(command);
                Assert.Same(command, commands.FindCommand(id));
                Assert.True(commands.GlobalInvoke(id));
                Assert.Equal(1, invoked);
                Assert.Throws<InvalidOperationException>(() => commands.AddCommand(new MenuCommand((_, _) => { }, id)));
                commands.RemoveCommand(command);
                Assert.Null(commands.FindCommand(id));
                Assert.False(commands.GlobalInvoke(id));

                DesignerVerb verb = new("Spin", (_, _) => { });
                commands.AddVerb(verb);
                Assert.Contains(verb, commands.Verbs.Cast<DesignerVerb>());

                // Lists added to a component's smart tag follow its designer's.
                WinFormsNT.Design.DesignerActionService actions = Service<WinFormsNT.Design.DesignerActionService>(design, "dial1");
                IComponent dial = design.Find("dial1")!;
                int before = actions.GetComponentActions(dial).Count;
                Extra extra = new(dial);
                actions.Add(dial, extra);
                Assert.True(actions.Contains(dial));
                Assert.Same(extra, actions.GetComponentActions(dial)[^1]);
                Assert.Equal(before + 1, actions.GetComponentActions(dial).Count);
                Assert.NotNull(Service<WinFormsNT.Design.DesignerActionUIService>(design, "dial1"));
                return true;
            });

            JsonElement items = (await CallAsync(client, "action/list", new { documentId, componentId = "dial1" })).GetProperty("items");
            Assert.Contains(items.EnumerateArray(), i => i.GetProperty("displayName").GetString() == "Extra");
        }
    }

    private sealed class Extra(IComponent component) : WinFormsNT.Design.DesignerActionList(component)
    {
        public override IReadOnlyList<WinFormsNT.Design.DesignerActionItem> GetItems() => [new WinFormsNT.Design.DesignerActionTextItem("Extra")];
    }

    [ProvideProperty("Hint", typeof(System.Windows.Forms.Control))]
    private sealed class Hint : IExtenderProvider
    {
        public bool CanExtend(object extendee) => extendee is System.Windows.Forms.Control;

        public string GetHint(System.Windows.Forms.Control control) => "";

        public void SetHint(System.Windows.Forms.Control control, string value)
        {
        }
    }
}
