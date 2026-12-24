// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Protocol.JsonRpc;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 5.3 on the server: the toolbox, adding components, the clipboard and the layout commands, each checked against
///  a golden file of the whole designer file (Golden/; UPDATE_GOLDEN=1 rewrites them for review).
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class ToolboxTests : FormServerTests
{
    /// <summary>The selection last sent (an edit first re-sends the kept selection after its reload, then the new one).</summary>
    private static IEnumerable<string?> LastSelection(TestClient client)
        => Params(client.Notifications.Last(n => n.GetProperty("method").GetString() == "selection/changed")).GetProperty("componentIds").EnumerateArray().Select(e => e.GetString());

    private async Task<JsonElement> CommandAsync(TestClient client, int documentId, string commandId)
        => await CallAsync(client, "command/invoke", new { documentId, commandId });

    [Fact]
    public async Task TheToolbox_ListsWindowsFormsAndTheProjectsControls()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement result = await CallAsync(client, "toolbox/list", new { documentId });
            Dictionary<string, string[]> categories = result.GetProperty("categories").EnumerateArray().ToDictionary(
                c => c.GetProperty("name").GetString()!,
                c => c.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()!).ToArray());

            // winforms-nt's, found in its assemblies: the classic controls in the category of their kind, the Modern ones
            // in "Modern" once the package says [Category("Modern")] (after 1.0.0-preview.7), by kind before.
            bool modern = typeof(System.Windows.Forms.KpiPanel).GetCustomAttributes(typeof(System.ComponentModel.CategoryAttribute), true) is [System.ComponentModel.CategoryAttribute { Category: "Modern" }];
            Assert.Contains("System.Windows.Forms.Button", categories["Common Controls"]);
            Assert.Contains("System.Windows.Forms.KpiPanel", categories[modern ? "Modern" : "Common Controls"]);
            Assert.Contains("System.Windows.Forms.ChartView", categories[modern ? "Modern" : "Common Controls"]);
            Assert.Contains("System.Windows.Forms.KanbanBoard", categories[modern ? "Modern" : "Data"]);
            Assert.Contains("System.Windows.Forms.TableLayoutPanel", categories["Containers"]);
            Assert.Contains("System.Windows.Forms.SplitContainer", categories["Containers"]);
            Assert.Contains("System.Windows.Forms.ContextMenuStrip", categories["Menus & Toolbars"]);
            Assert.Contains("System.Windows.Forms.DataGridView", categories["Data"]);
            Assert.Contains("System.Windows.Forms.BindingNavigator", categories["Data"]);

            Assert.Contains("System.Windows.Forms.Timer", categories["Components"]);
            Assert.Contains("System.Windows.Forms.OpenFileDialog", categories["Dialogs"]);
            Assert.Contains("System.Windows.Forms.PrintPreviewDialog", categories["Printing"]);
            string[] winFormsNT = [.. categories.Keys.TakeWhile(k => k != "Corpus Components")];
            Assert.Equal(winFormsNT.Order(StringComparer.Ordinal), winFormsNT);

            // Not offered: the obsolete controls, the roots of documents.
            string[] all = [.. categories.Values.SelectMany(i => i)];
            Assert.Equal(all.Length, all.Distinct().Count());
            foreach (string hidden in new[] { "MainMenu", "DataGrid", "StatusBar", "UserControl", "Form" })
            {
                Assert.DoesNotContain("System.Windows.Forms." + hidden, all);
            }

            // The base and helper types: their [ToolboxItem] decides, read inherited as Visual Studio reads it (winforms-nt
            // marks them [ToolboxItem(false)] after 1.0.0-preview.7); a type derived from a hidden one shows when it says
            // [ToolboxItem(true)] (a context menu strip). Corpus's controls derive from Control: a false of winforms-nt
            // does not hide them.
            foreach (Type type in new[] { typeof(System.Windows.Forms.Control), typeof(System.Windows.Forms.ScrollableControl), typeof(System.Windows.Forms.ContainerControl), typeof(System.Windows.Forms.ToolStripDropDown), typeof(System.Windows.Forms.ToolStripDropDownMenu), typeof(System.Windows.Forms.ToolStripPanel), typeof(System.Windows.Forms.DataGridViewTextBoxEditingControl), typeof(System.Windows.Forms.DataGridViewComboBoxEditingControl) })
            {
                bool hiddenByItself = type.GetCustomAttributes(typeof(System.ComponentModel.ToolboxItemAttribute), true) is [System.ComponentModel.ToolboxItemAttribute { ToolboxItemTypeName.Length: 0 }];
                Assert.Equal(!hiddenByItself, all.Contains(type.FullName));
            }

            Assert.Contains("Corpus.Controls.Badge", categories["Corpus Components"]);
            Assert.Contains("Corpus.AddressControl", categories["Corpus Components"]);
            Assert.DoesNotContain("Corpus.LoginForm", categories["Corpus Components"]);
        }
    }

    /// <summary>An item's tooltip details: its full name, assembly and version, and where it comes from.</summary>
    [Fact]
    public async Task ToolboxItems_TellWhereTheyComeFrom()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement result = await CallAsync(client, "toolbox/list", new { documentId });
            Dictionary<string, JsonElement> items = result.GetProperty("categories").EnumerateArray().SelectMany(c => c.GetProperty("items").EnumerateArray()).ToDictionary(i => i.GetProperty("id").GetString()!);

            JsonElement button = items["System.Windows.Forms.Button"];
            Assert.Equal("System.Windows.Forms.Button", button.GetProperty("fullName").GetString());
            Assert.StartsWith("System.Windows.Forms ", button.GetProperty("assembly").GetString(), StringComparison.Ordinal);
            Assert.Matches(@"^WinForms-NT \(package IceTeaGroup\.WinForms-NT \d+\.\d+\.\d+(-[0-9A-Za-z.]+)?\)$", button.GetProperty("origin").GetString());
            Assert.Equal("This project (Corpus.csproj)", items["Corpus.Controls.Badge"].GetProperty("origin").GetString());
        }
    }

    /// <summary>
    ///  A control's [ToolboxBitmap] is its toolbox icon: Badge's embedded Badge.bmp, as a PNG whose bottom-left
    ///  colour is transparent. winforms-nt's own controls embed none: the page draws them.
    /// </summary>
    [Fact]
    public async Task AControlsToolboxBitmap_IsItsIcon()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement result = await CallAsync(client, "toolbox/list", new { documentId });
            Dictionary<string, JsonElement> items = result.GetProperty("categories").EnumerateArray().SelectMany(c => c.GetProperty("items").EnumerateArray()).ToDictionary(i => i.GetProperty("id").GetString()!);

            Assert.False(items["System.Windows.Forms.Button"].TryGetProperty("icon", out _));
            Assert.False(items["Corpus.AddressControl"].TryGetProperty("icon", out _));
            string icon = items["Corpus.Controls.Badge"].GetProperty("icon").GetString()!;
            Assert.StartsWith("data:image/png;base64,", icon, StringComparison.Ordinal);
            using var image = new System.Drawing.Bitmap(new MemoryStream(Convert.FromBase64String(icon["data:image/png;base64,".Length..])));
            Assert.Equal(new System.Drawing.Size(16, 16), image.Size);
            Assert.Equal(0, image.GetPixel(0, 15).A);
            Assert.Equal(0, image.GetPixel(0, 0).A);
            Assert.Equal(System.Drawing.Color.FromArgb(255, 0x1f, 0x5f, 0xbf).ToArgb(), image.GetPixel(4, 8).ToArgb());
        }
    }

    [Fact]
    public async Task AddingAControl_ByAClick_UsesItsDefaultSize_AndSelectsIt()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            (double x, double y, _, _) = Rect(Assert.Single(await SelectAsync(client, documentId, "rememberCheckBox"), g => g.GetProperty("kind").GetString() == "selectionBorder"));
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Button", bounds = new { x = x - 88, y = y + 34, width = 0, height = 0 }, parentId = root });

            Assert.Equal("button1", added.GetProperty("componentId").GetString());
            Assert.Equal(["button1"], LastSelection(client));
            await AssertGoldenAsync("Add_Button", documentId);
        }
    }

    [Fact]
    public async Task AddingAControl_ByADraggedRectangle_IntoAContainer()
    {
        (TestClient client, int documentId, _) = await OpenAsync("NestedContainersForm");
        await using (client)
        {
            (double x, double y, _, _) = Rect(Assert.Single(await SelectAsync(client, documentId, "deepCheckBox"), g => g.GetProperty("kind").GetString() == "selectionBorder"));

            // Dropped on the check box: the label goes into the panel that holds it.
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Label", bounds = new { x, y = y + 40, width = 120, height = 20 }, parentId = "deepCheckBox" });
            await AssertGoldenAsync("Add_LabelInContainer", documentId);
        }
    }

    /// <summary>A panel drawn around controls takes them in, in one undo step, as in Visual Studio.</summary>
    [Fact]
    public async Task APanelDrawnAroundControls_TakesThemIn()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            string before = _server.Documents.Find(documentId)!.File!.Editor.Text;
            (double okX, double okY, _, _) = Rect(Assert.Single(await SelectAsync(client, documentId, "okButton"), g => g.GetProperty("kind").GetString() == "selectionBorder"));
            (double cancelX, double cancelY, double cancelWidth, double cancelHeight) = Rect(Assert.Single(await SelectAsync(client, documentId, "cancelButton"), g => g.GetProperty("kind").GetString() == "selectionBorder"));

            // From 6 above and left of OK to 6 below and right of Cancel.
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Panel", bounds = new { x = okX - 6, y = okY - 6, width = cancelX + cancelWidth + 6 - (okX - 6), height = cancelY + cancelHeight + 6 - (okY - 6) }, parentId = root });
            string text = _server.Documents.Find(documentId)!.File!.Editor.Text;
            Assert.Contains("this.panel1.Controls.Add(this.okButton);", text, StringComparison.Ordinal);
            Assert.Contains("this.panel1.Controls.Add(this.cancelButton);", text, StringComparison.Ordinal);
            Assert.Contains("this.okButton.Location = new System.Drawing.Point(6, 6);", text, StringComparison.Ordinal);
            Assert.Contains("this.cancelButton.Location = new System.Drawing.Point(87, 6);", text, StringComparison.Ordinal);
            Assert.Contains("this.panel1.Location = new System.Drawing.Point(158, 98);", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.panel1.Controls.Add(this.rememberCheckBox);", text, StringComparison.Ordinal);

            // One undo step takes it all back.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.undo" });
            Assert.Equal(before, _server.Documents.Find(documentId)!.File!.Editor.Text);
        }
    }

    [Fact]
    public async Task AddingAComponent_CreatesTheComponentsContainer()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Timer", bounds = new { x = 0, y = 0, width = 0, height = 0 }, parentId = root });
            await AssertGoldenAsync("Add_Timer", documentId);
        }
    }

    [Fact]
    public async Task CopyAndPaste_InTheSameForm_RenamesAndOffsetsTheCopy()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await SelectAsync(client, documentId, "okButton");
            await CommandAsync(client, documentId, "edit.copy");
            await SelectAsync(client, documentId, "LoginForm");
            await CommandAsync(client, documentId, "edit.paste");

            Assert.Equal(["button1"], LastSelection(client));
            await AssertGoldenAsync("Paste_SameForm", documentId);
        }
    }

    [Fact]
    public async Task CopyAndPaste_OfAContainer_CopiesWhatItContains()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("NestedContainersForm");
        await using (client)
        {
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "innerPanel" } });
            await CallAsync(client, "clipboard/paste", new { documentId, parentId = root });
            await AssertGoldenAsync("Paste_Container", documentId);
        }
    }

    [Fact]
    public async Task CutAndPaste_IntoAnotherForm_KeepsTheNames()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListsForm");
        await using (client)
        {
            await CallAsync(client, "clipboard/cut", new { documentId, componentIds = new[] { "fruitList" } });
            Assert.DoesNotContain("this.fruitList", Text(documentId), StringComparison.Ordinal);

            JsonElement other = await CallAsync(client, "document/open", new { path = "EventsForm.cs" });
            int otherId = other.GetProperty("documentId").GetInt32();
            JsonElement pasted = await CallAsync(client, "clipboard/paste", new { documentId = otherId });

            // The list keeps its name and its items (Items.AddRange) in the other form.
            Assert.Equal(["fruitList"], pasted.GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()));
            await AssertGoldenAsync("Paste_OtherForm", otherId);
        }
    }

    public static TheoryData<string> LayoutCommands() =>
    [
        "format.alignLefts", "format.alignCenters", "format.alignRights", "format.alignTops", "format.alignMiddles", "format.alignBottoms",
        "format.alignToGrid", "format.sizeToGrid", "format.makeSameWidth", "format.makeSameHeight", "format.makeSameSize",
        "format.horizontalSpacingEqual", "format.horizontalSpacingIncrease", "format.horizontalSpacingDecrease", "format.horizontalSpacingRemove",
        "format.verticalSpacingEqual", "format.verticalSpacingIncrease", "format.verticalSpacingDecrease", "format.verticalSpacingRemove",
        "format.centerHorizontally", "format.centerVertically", "format.bringToFront", "format.sendToBack",
    ];

    [Theory]
    [MemberData(nameof(LayoutCommands))]
    public async Task LayoutCommands_ChangeTheSource(string commandId)
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutForm");
        await using (client)
        {
            // Three buttons at uneven places and sizes, the middle one primary: every command changes something. The
            // z-order commands move one button: the back-most to the front, the front-most to the back.
            string original = Text(documentId);
            string[] selection = commandId switch
            {
                "format.bringToFront" => ["firstButton"],
                "format.sendToBack" => ["thirdButton"],
                _ => ["firstButton", "secondButton", "thirdButton"],
            };
            await CallAsync(client, "selection/set", new { documentId, componentIds = selection, primaryId = selection.Length > 1 ? "secondButton" : selection[0] });
            await CommandAsync(client, documentId, commandId);
            Assert.NotEqual(original, Text(documentId));
            await AssertGoldenAsync("Layout_" + commandId["format.".Length..], documentId);

            // One undo step.
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A toolbox item is still placed with <c>component/add</c>. <c>drag/begin</c> with <c>create</c> only
    ///  says where it may be dropped: the targets, no session, nothing to commit
    ///  (<c>DropSlotTests</c> has the slots).
    /// </summary>
    [Fact]
    public async Task DraggingFromTheToolbox_IsDoneWithComponentAdd()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string before = Text(documentId);
            JsonElement package = await CallAsync(client, "drag/begin", new { documentId, kind = "create", componentIds = Array.Empty<string>(), pointer = new { x = 0, y = 0 }, toolboxItemId = "System.Windows.Forms.Button" });
            Assert.Equal(string.Empty, package.GetProperty("sessionId").GetString());
            Assert.Equal("LoginForm", package.GetProperty("dropTargets")[0].GetProperty("componentId").GetString());
            Assert.All(package.GetProperty("dropTargets").EnumerateArray(), t => Assert.False(t.TryGetProperty("slots", out _)));

            JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 98, method = "drag/commit", @params = new { sessionId = string.Empty, bounds = Array.Empty<object>() } }));
            Assert.Equal(RpcErrorCodes.NotFound, response.GetProperty("error").GetProperty("code").GetInt32());
            Assert.Equal(before, Text(documentId));
        }
    }

    private async Task<JsonElement> AddAsync(TestClient client, int documentId, string type, string parentId, int x = 40, int y = 40, int width = 0, int height = 0)
        => await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms." + type, bounds = new { x, y, width, height }, parentId });

    private static bool ShowsActions(JsonElement added) => added.TryGetProperty("showActions", out JsonElement show) && show.GetBoolean();

    /// <summary>
    ///  Toolbox defaults: a new tab control comes with two pages, written as
    ///  components in the add's one transaction, and asks for its smart tag.
    /// </summary>
    [Fact]
    public async Task ANewTabControl_HasTwoPages_AndShowsItsSmartTag()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            string before = Text(documentId);
            JsonElement added = await AddAsync(client, documentId, "TabControl", root);
            Assert.Equal("tabControl1", added.GetProperty("componentId").GetString());
            Assert.True(ShowsActions(added));
            Assert.Equal(["tabControl1"], LastSelection(client));
            await AssertGoldenAsync("Add_TabControl", documentId);

            // The design loaded from that text: two pages, in order, each a component.
            string[] pages = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                Serialization.LoadedDesign design = _server.Documents.Find(documentId)!.File!.Design!;
                return ((System.Windows.Forms.TabControl)design.Find("tabControl1")!).TabPages.Cast<System.Windows.Forms.TabPage>().Select(p => $"{p.Site?.Name}:{p.Text}").ToArray();
            });
            Assert.Equal(["tabPage1:tabPage1", "tabPage2:tabPage2"], pages);

            // One undo removes the pages too.
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>A new table layout panel is two by two, with four 50 percent styles, and asks for its smart tag.</summary>
    [Fact]
    public async Task ANewTable_IsTwoByTwo_AndShowsItsSmartTag()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            string before = Text(documentId);
            JsonElement added = await AddAsync(client, documentId, "TableLayoutPanel", root);
            Assert.True(ShowsActions(added));
            await AssertGoldenAsync("Add_Table", documentId);

            (int columns, int rows, string styles) = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                System.Windows.Forms.TableLayoutPanel table = (System.Windows.Forms.TableLayoutPanel)_server.Documents.Find(documentId)!.File!.Design!.Find("tableLayoutPanel1")!;
                return (table.ColumnCount, table.RowCount, string.Join(" ", table.ColumnStyles.Cast<System.Windows.Forms.ColumnStyle>().Select(s => $"{s.SizeType}{s.Width}")
                    .Concat(table.RowStyles.Cast<System.Windows.Forms.RowStyle>().Select(s => $"{s.SizeType}{s.Height}"))));
            });
            Assert.Equal((2, 2, "Percent50 Percent50 Percent50 Percent50"), (columns, rows, styles));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>New combo and list boxes format their items; they show their smart tags, a property grid has none.</summary>
    [Fact]
    public async Task NewComboAndListBoxes_FormatTheirItems()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement combo = await AddAsync(client, documentId, "ComboBox", root);
            Assert.True(ShowsActions(combo));
            await AssertGoldenAsync("Add_ComboBox", documentId);

            Assert.True(ShowsActions(await AddAsync(client, documentId, "ListBox", root, 40, 70)));
            await AddAsync(client, documentId, "CheckedListBox", root, 40, 100);
            JsonElement grid = await AddAsync(client, documentId, "PropertyGrid", root, 40, 130);
            Assert.False(grid.TryGetProperty("showActions", out _));
            Assert.Contains("this.listBox1.FormattingEnabled = true;", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("this.checkedListBox1.FormattingEnabled = true;", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  A control that docks by itself (the runtime's DockingAttribute: a split container), added to a container that
    ///  has no other designed child, fills it: Dock Fill, no Location and no Size. Not on the root, not beside a sibling.
    /// </summary>
    [Fact]
    public async Task AnAutoDockingControl_AloneInAContainer_FillsIt()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LayoutForm");
        await using (client)
        {
            // A panel drawn in the empty area under the first two buttons (around a control it would take it in).
            await AddAsync(client, documentId, "Panel", root, 20, 115, 180, 40);
            Assert.DoesNotContain("this.panel1.Controls.Add", Text(documentId), StringComparison.Ordinal);
            string before = Text(documentId);
            await AddAsync(client, documentId, "SplitContainer", "panel1", 60, 125);
            await AssertGoldenAsync("Add_AutoDock", documentId);
            string text = Text(documentId);
            Assert.Contains("this.splitContainer1.Dock = System.Windows.Forms.DockStyle.Fill;", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.splitContainer1.Location", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.splitContainer1.Size", text, StringComparison.Ordinal);
            Assert.Equal(System.Windows.Forms.DockStyle.Fill, ((System.Windows.Forms.Control)(await Find(_server.Documents.Find(documentId)!.File!, "splitContainer1"))!).Dock);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));

            // A label first: the split container is not alone, and is placed where it is dropped.
            await AddAsync(client, documentId, "Label", "panel1", 30, 120);
            await AddAsync(client, documentId, "SplitContainer", "panel1", 60, 125);
            Assert.DoesNotContain("this.splitContainer1.Dock", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("this.splitContainer1.Location", Text(documentId), StringComparison.Ordinal);

            // On the root it is placed too.
            await AddAsync(client, documentId, "SplitContainer", root, 10, 40);
            Assert.DoesNotContain("this.splitContainer2.Dock", Text(documentId), StringComparison.Ordinal);
        }
    }
}
