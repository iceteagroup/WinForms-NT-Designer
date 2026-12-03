// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Hit regions of the built-in designers on the corpus' SplitterForm:
///  splitContainer1 fills the form, folderTree fills its Panel1 and fileList (Details: nameColumn 240, sizeColumn 100)
///  its Panel2. A tree's expand buttons are click adorners that write nothing. The splitter and the right edge of
///  each column of the list, in its header, are drag adorners: a drop writes <c>SplitterDistance</c> or the column's
///  <c>Width</c> as one undo step. All are declared by the built-in designers through the public API and always
///  offered; the engine drops those of a control that is covered where the adorner lies.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class HitRegionTests : FormServerTests
{
    /// <summary>The header of a list without items, in the default font (16 high): what the designer estimates.</summary>
    private const int Header = 25;

    /// <summary>
    ///  The corpus with two more forms, written into the copy before it is built: InheritedSplitterForm (derived from
    ///  SplitterForm, whose controls are private: inherited read-only) and HitRegionsForm (a list on each page of a tab
    ///  control, and a list with a panel in front of its first column's edge).
    /// </summary>
    private protected override SampleProject CreateSample()
    {
        SampleProject sample = SampleProject.Copy("Corpus");
        string directory = Path.GetDirectoryName(sample.ProjectPath)!;
        File.WriteAllText(Path.Combine(directory, "InheritedSplitterForm.cs"), Code("InheritedSplitterForm", "SplitterForm"));
        File.WriteAllText(Path.Combine(directory, "InheritedSplitterForm.Designer.cs"), Designer("InheritedSplitterForm", "",
            """
                        this.SuspendLayout();
                        this.ClientSize = new System.Drawing.Size(600, 360);
                        this.Name = "InheritedSplitterForm";
                        this.ResumeLayout(false);
            """));
        File.WriteAllText(Path.Combine(directory, "HitRegionsForm.cs"), Code("HitRegionsForm", "System.Windows.Forms.Form"));
        File.WriteAllText(Path.Combine(directory, "HitRegionsForm.Designer.cs"), Designer("HitRegionsForm",
            """
                    private System.Windows.Forms.Panel coverPanel;
                    private System.Windows.Forms.ListView coveredList;
                    private System.Windows.Forms.ColumnHeader nearColumn;
                    private System.Windows.Forms.ColumnHeader farColumn;
                    private System.Windows.Forms.TabControl tabControl1;
                    private System.Windows.Forms.TabPage pageOne;
                    private System.Windows.Forms.TabPage pageTwo;
                    private System.Windows.Forms.ListView shownList;
                    private System.Windows.Forms.ColumnHeader shownColumn;
                    private System.Windows.Forms.ListView hiddenList;
                    private System.Windows.Forms.ColumnHeader hiddenColumn;
            """,
            """
                        this.coverPanel = new System.Windows.Forms.Panel();
                        this.coveredList = new System.Windows.Forms.ListView();
                        this.nearColumn = new System.Windows.Forms.ColumnHeader();
                        this.farColumn = new System.Windows.Forms.ColumnHeader();
                        this.tabControl1 = new System.Windows.Forms.TabControl();
                        this.pageOne = new System.Windows.Forms.TabPage();
                        this.pageTwo = new System.Windows.Forms.TabPage();
                        this.shownList = new System.Windows.Forms.ListView();
                        this.shownColumn = new System.Windows.Forms.ColumnHeader();
                        this.hiddenList = new System.Windows.Forms.ListView();
                        this.hiddenColumn = new System.Windows.Forms.ColumnHeader();
                        this.tabControl1.SuspendLayout();
                        this.pageOne.SuspendLayout();
                        this.pageTwo.SuspendLayout();
                        this.SuspendLayout();
                        //
                        // coverPanel
                        //
                        this.coverPanel.Location = new System.Drawing.Point(52, 180);
                        this.coverPanel.Name = "coverPanel";
                        this.coverPanel.Size = new System.Drawing.Size(60, 100);
                        this.coverPanel.TabIndex = 2;
                        //
                        // coveredList
                        //
                        this.coveredList.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
                                    this.nearColumn,
                                    this.farColumn});
                        this.coveredList.Location = new System.Drawing.Point(12, 180);
                        this.coveredList.Name = "coveredList";
                        this.coveredList.Size = new System.Drawing.Size(300, 100);
                        this.coveredList.TabIndex = 1;
                        this.coveredList.UseCompatibleStateImageBehavior = false;
                        this.coveredList.View = System.Windows.Forms.View.Details;
                        //
                        // nearColumn
                        //
                        this.nearColumn.Text = "Near";
                        //
                        // farColumn
                        //
                        this.farColumn.Text = "Far";
                        this.farColumn.Width = 150;
                        //
                        // tabControl1
                        //
                        this.tabControl1.Controls.Add(this.pageOne);
                        this.tabControl1.Controls.Add(this.pageTwo);
                        this.tabControl1.Location = new System.Drawing.Point(12, 12);
                        this.tabControl1.Name = "tabControl1";
                        this.tabControl1.SelectedIndex = 0;
                        this.tabControl1.Size = new System.Drawing.Size(300, 150);
                        this.tabControl1.TabIndex = 0;
                        //
                        // pageOne
                        //
                        this.pageOne.Controls.Add(this.shownList);
                        this.pageOne.Location = new System.Drawing.Point(4, 24);
                        this.pageOne.Name = "pageOne";
                        this.pageOne.Size = new System.Drawing.Size(292, 122);
                        this.pageOne.TabIndex = 0;
                        this.pageOne.Text = "One";
                        //
                        // pageTwo
                        //
                        this.pageTwo.Controls.Add(this.hiddenList);
                        this.pageTwo.Location = new System.Drawing.Point(4, 24);
                        this.pageTwo.Name = "pageTwo";
                        this.pageTwo.Size = new System.Drawing.Size(292, 122);
                        this.pageTwo.TabIndex = 1;
                        this.pageTwo.Text = "Two";
                        //
                        // shownList
                        //
                        this.shownList.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
                                    this.shownColumn});
                        this.shownList.Location = new System.Drawing.Point(6, 6);
                        this.shownList.Name = "shownList";
                        this.shownList.Size = new System.Drawing.Size(200, 100);
                        this.shownList.TabIndex = 0;
                        this.shownList.UseCompatibleStateImageBehavior = false;
                        this.shownList.View = System.Windows.Forms.View.Details;
                        //
                        // shownColumn
                        //
                        this.shownColumn.Text = "Shown";
                        this.shownColumn.Width = 80;
                        //
                        // hiddenList
                        //
                        this.hiddenList.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
                                    this.hiddenColumn});
                        this.hiddenList.Location = new System.Drawing.Point(6, 6);
                        this.hiddenList.Name = "hiddenList";
                        this.hiddenList.Size = new System.Drawing.Size(200, 100);
                        this.hiddenList.TabIndex = 0;
                        this.hiddenList.UseCompatibleStateImageBehavior = false;
                        this.hiddenList.View = System.Windows.Forms.View.Details;
                        //
                        // hiddenColumn
                        //
                        this.hiddenColumn.Text = "Hidden";
                        this.hiddenColumn.Width = 80;
                        //
                        // HitRegionsForm
                        //
                        this.ClientSize = new System.Drawing.Size(330, 300);
                        this.Controls.Add(this.coverPanel);
                        this.Controls.Add(this.coveredList);
                        this.Controls.Add(this.tabControl1);
                        this.Name = "HitRegionsForm";
                        this.Text = "Hit regions";
                        this.tabControl1.ResumeLayout(false);
                        this.pageOne.ResumeLayout(false);
                        this.pageTwo.ResumeLayout(false);
                        this.ResumeLayout(false);
            """));
        return sample;

        static string Code(string name, string @base) => $$"""
            namespace Corpus
            {
                public partial class {{name}} : {{@base}}
                {
                    public {{name}}()
                    {
                        InitializeComponent();
                    }
                }
            }

            """;

        static string Designer(string name, string fields, string body) => $$"""
            namespace Corpus
            {
                partial class {{name}}
                {
                    private System.ComponentModel.IContainer components = null;

                    protected override void Dispose(bool disposing)
                    {
                        if (disposing && (components != null))
                        {
                            components.Dispose();
                        }
                        base.Dispose(disposing);
                    }

                    #region Windows Form Designer generated code

                    private void InitializeComponent()
                    {
            {{body}}

                    }

                    #endregion

            {{fields}}
                }
            }

            """;
    }

    /// <summary>Gives the sample's tree nodes, in its designer file, before the form is opened: Documents (Letters (Drafts), Reports) and Pictures.</summary>
    private void GiveTheTreeNodes()
    {
        string path = Path.Combine(Path.GetDirectoryName(_sample.ProjectPath)!, "SplitterForm.Designer.cs");
        string text = File.ReadAllText(path);
        const string Size = "            this.folderTree.Size =";
        string nodes = string.Join('\n',
            "            this.folderTree.Nodes.AddRange(new System.Windows.Forms.TreeNode[] {",
            "                        new System.Windows.Forms.TreeNode(\"Documents\", new System.Windows.Forms.TreeNode[] {",
            "                                    new System.Windows.Forms.TreeNode(\"Letters\", new System.Windows.Forms.TreeNode[] {",
            "                                                new System.Windows.Forms.TreeNode(\"Drafts\")}),",
            "                                    new System.Windows.Forms.TreeNode(\"Reports\")}),",
            "                        new System.Windows.Forms.TreeNode(\"Pictures\")});",
            Size);
        Assert.Contains(Size, text, StringComparison.Ordinal);
        File.WriteAllText(path, text.Replace(Size, nodes, StringComparison.Ordinal));
    }

    private static Task<T> OnUiAsync<T>(Func<T> read) => Core.Platform.UiThread.Current.InvokeAsync(read);

    /// <summary>Calls, and returns the notifications the call sent (all of them arrive before its answer).</summary>
    private async Task<List<JsonElement>> NotifiedAsync(TestClient client, string method, object parameters)
    {
        client.Notifications.Clear();
        await CallAsync(client, method, parameters);
        return [.. client.Notifications];
    }

    /// <summary>The adorners of the last <c>glyphs/update</c> among the notifications, by id (the member is absent when there are none).</summary>
    private static Dictionary<string, JsonElement> Adorners(IEnumerable<JsonElement> notifications)
        => Params(notifications.Last(n => n.GetProperty("method").GetString() == "glyphs/update")).TryGetProperty("adorners", out JsonElement adorners)
            ? adorners.EnumerateArray().ToDictionary(a => a.GetProperty("id").GetString()!)
            : [];

    private static bool Has(IEnumerable<JsonElement> notifications, string method) => notifications.Any(n => n.GetProperty("method").GetString() == method);

    private static IEnumerable<string> OfTree(Dictionary<string, JsonElement> adorners) => adorners.Keys.Where(k => k.StartsWith("folderTree:", StringComparison.Ordinal)).Order(StringComparer.Ordinal);

    private Task<List<JsonElement>> SelectedAsync(TestClient client, int documentId, params string[] ids) => NotifiedAsync(client, "selection/set", new { documentId, componentIds = ids });

    private Task<List<JsonElement>> SetAsync(TestClient client, int documentId, string component, string name, object value)
        => NotifiedAsync(client, "property/set", new { documentId, componentIds = new[] { component }, name, value });

    private static (string Kind, string Axis, string Cursor, string Look, string Component) Drag(JsonElement adorner)
        => (adorner.GetProperty("kind").GetString()!, adorner.GetProperty("drag").GetProperty("axis").GetString()!, adorner.GetProperty("cursor").GetString()!, adorner.GetProperty("look").GetString()!, adorner.GetProperty("componentId").GetString()!);

    private static (double? Min, double? Max) Limits(JsonElement adorner)
    {
        JsonElement drag = adorner.GetProperty("drag");
        return (drag.TryGetProperty("min", out JsonElement min) ? min.GetDouble() : null, drag.TryGetProperty("max", out JsonElement max) ? max.GetDouble() : null);
    }

    private async Task AssertUndoneAsync(TestClient client, int documentId, string expected)
    {
        await CallAsync(client, "undo", new { documentId });
        Assert.Equal(expected, Text(documentId));
    }

    private async Task<bool> CanUndoAsync(TestClient client, int documentId)
        => (await CallAsync(client, "command/status", new { documentId })).GetProperty("states").EnumerateArray().First(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean();

    /// <summary>A component of the design as it is loaded now.</summary>
    private async Task<T> LiveAsync<T>(int documentId, string name)
        where T : class
        => (T)(await Find(_server.Documents.Find(documentId)!.File!, name))!;

    /// <summary>A control's bounds and its client area, on the surface, in the design as it is loaded now.</summary>
    private async Task<(Rectangle Bounds, Rectangle Client)> AreaAsync(int documentId, string name)
    {
        DesignDocument document = _server.Documents.Find(documentId)!;
        return await OnUiAsync(() =>
        {
            Control control = (Control)document.File!.Design!.Find(name)!;
            return (DesignGeometry.Bounds(control, document.Form), DesignSnapLines.ClientBounds(control, document.Form));
        });
    }

    /// <summary>The split container's bounds and the list's client area, on the surface.</summary>
    private async Task<(Rectangle Split, Rectangle List)> AreasAsync(int documentId)
        => ((await AreaAsync(documentId, "splitContainer1")).Bounds, (await AreaAsync(documentId, "fileList")).Client);

    private static Task AckAsync(TestClient client, int documentId, byte[] frame)
        => client.SendAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", method = "frame/ack", @params = new { documentId, seq = Frame.Decode(frame).FrameSeq } }));

    [Fact]
    public async Task ATreeNodesExpandButton_IsAClickAdorner_ThatOpensAndClosesTheNode_AndWritesNothing()
    {
        GiveTheTreeNodes();
        (TestClient client, int documentId, string root) = await OpenAsync("SplitterForm");
        await using (client)
        {
            string text = Text(documentId);
            TreeView tree = await LiveAsync<TreeView>(documentId, "folderTree");
            Rectangle area = (await AreaAsync(documentId, "folderTree")).Client;
            (Rectangle documents, Rectangle pictures) = await OnUiAsync(() => (tree.Nodes[0].Bounds, tree.Nodes[1].Bounds));

            // One region, for the one node in view that has nodes: the indent column left of its label, its row high.
            // It is offered whatever is selected, draws nothing, and has no menu.
            Dictionary<string, JsonElement> adorners = Adorners(await SelectedAsync(client, documentId, root));
            Assert.Equal(["folderTree:node:0"], OfTree(adorners));
            JsonElement button = adorners["folderTree:node:0"];
            Assert.Equal(("click", "none", "default", "folderTree", false),
                (button.GetProperty("kind").GetString(), button.GetProperty("look").GetString(), button.GetProperty("cursor").GetString(), button.GetProperty("componentId").GetString(), button.GetProperty("hasMenu").GetBoolean()));
            Assert.Equal((area.X + documents.Left - 19, area.Y + documents.Top, 19, documents.Height), Rect(button));

            // The surface's hit-test is only a hit-test there now (a right click asks it too): nothing opens.
            Assert.Equal("folderTree", await HitAsync(client, documentId, area.X + 9, area.Y + 9));
            Assert.False(await OnUiAsync(() => tree.Nodes[0].IsExpanded));

            // The click opens the node and selects the tree. Nothing is recorded: no source change, no undo step; the
            // selection and the adorners are sent again (the node under it has a button now), and so is the frame.
            // (The page shows the surface and has every frame so far: the surface is quiet.)
            await CallAsync(client, "viewport/set", new { documentId, zoom = 1, dpr = 1, scrollX = 0, scrollY = 0, width = 800, height = 600 });
            await AckAsync(client, documentId, await client.ReceiveFrameAsync(TimeSpan.FromSeconds(10)));
            for (int i = 0; i < 3; i++)
            {
                await Task.Delay(300);
                await CallAsync(client, "command/status", new { documentId });
                while (client.Frames.TryDequeue(out byte[]? earlier))
                {
                    await AckAsync(client, documentId, earlier);
                }
            }

            List<JsonElement> notified = await NotifiedAsync(client, "adorner/click", new { documentId, adornerId = "folderTree:node:0" });
            Assert.True(await OnUiAsync(() => tree.Nodes[0].IsExpanded && tree.Nodes[0].Nodes[1].IsVisible));
            Assert.True((await OnUiAsync(() => tree.Nodes[1].Bounds)).Top > pictures.Top);
            Assert.False(Has(notified, "document/sourceChanged"));
            Assert.Equal(["folderTree"], Params(notified.Last(n => n.GetProperty("method").GetString() == "selection/changed")).GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()));
            adorners = Adorners(notified);
            Assert.Equal(["folderTree:node:0", "folderTree:node:0.0"], OfTree(adorners));
            Rectangle letters = await OnUiAsync(() => tree.Nodes[0].Nodes[0].Bounds);
            Assert.Equal((area.X + letters.Left - 19, area.Y + letters.Top, 19, letters.Height), Rect(adorners["folderTree:node:0.0"]));
            Assert.NotEmpty(await client.ReceiveFrameAsync(TimeSpan.FromSeconds(10)));

            // The node inside it, then the first again: closed, and the rows are where they were.
            await CallAsync(client, "adorner/click", new { documentId, adornerId = "folderTree:node:0.0" });
            Assert.True(await OnUiAsync(() => tree.Nodes[0].Nodes[0].IsExpanded));
            notified = await NotifiedAsync(client, "adorner/click", new { documentId, adornerId = "folderTree:node:0" });
            Assert.False(await OnUiAsync(() => tree.Nodes[0].IsExpanded));
            Assert.Equal(pictures, await OnUiAsync(() => tree.Nodes[1].Bounds));
            Assert.Equal(["folderTree:node:0"], OfTree(Adorners(notified)));

            // Which nodes are open is not part of the design: no change, nothing to undo.
            Assert.Equal(text, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));

            // No buttons, no regions.
            Assert.Empty(OfTree(Adorners(await SetAsync(client, documentId, "folderTree", "ShowPlusMinus", false))));
        }
    }

    [Fact]
    public async Task TheSplitterAndTheColumnsEdges_AreAlwaysOffered_WithTheirLimits()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("SplitterForm");
        await using (client)
        {
            // Nothing of the split container is selected: the adorners are there all the same (the tree has no nodes).
            Dictionary<string, JsonElement> adorners = Adorners(await SelectedAsync(client, documentId, root));
            Assert.Equal(["fileList:column:nameColumn", "fileList:column:sizeColumn", "splitContainer1:splitter"], adorners.Keys.Order(StringComparer.Ordinal));
            (Rectangle split, Rectangle list) = await AreasAsync(documentId);

            // The splitter: 4 wide at 200, the whole height; each panel keeps its 25 pixels (Panel2 is 396 wide).
            JsonElement splitter = adorners["splitContainer1:splitter"];
            Assert.Equal(("drag", "horizontal", "sizeHorizontal", "none", "splitContainer1"), Drag(splitter));
            Assert.Equal((split.X + 200, split.Y, 4, 360), Rect(splitter));
            Assert.Equal((-175, 371), Limits(splitter));
            Assert.False(splitter.GetProperty("hasMenu").GetBoolean());

            // Each column's right edge in the header, at the top of the list's client area (inside its border); it
            // stands for the column, which can shrink to nothing and has no upper limit.
            JsonElement name = adorners["fileList:column:nameColumn"];
            Assert.Equal(("drag", "horizontal", "sizeHorizontal", "none", "nameColumn"), Drag(name));
            Assert.Equal((list.X + 240 - 2, list.Y, 4, Header), Rect(name));
            Assert.Equal((-240, null), Limits(name));
            JsonElement size = adorners["fileList:column:sizeColumn"];
            Assert.Equal("sizeColumn", size.GetProperty("componentId").GetString());
            Assert.Equal((list.X + 340 - 2, list.Y, 4, Header), Rect(size));
            Assert.Equal((-100, null), Limits(size));

            // A press that does not move is a click on the surface: the splitter belongs to the split container.
            Assert.Equal("splitContainer1", await HitAsync(client, documentId, split.X + 202, split.Y + 100));
        }
    }

    [Fact]
    public async Task AColumnsRegion_IsAsHighAsTheHeader_WhereTheFirstItemStarts_OrByTheFont_AndNeverHigherThanTheList()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("SplitterForm");
        await using (client)
        {
            ListView live = await LiveAsync<ListView>(documentId, "fileList");
            double HeightOf(Dictionary<string, JsonElement> adorners) => Rect(adorners["fileList:column:nameColumn"]).H;

            // Without items: the font's height and the header's 9 pixels.
            Assert.Equal(await OnUiAsync(() => live.Font.Height) + 9, HeightOf(Adorners(await SelectedAsync(client, documentId, root))));

            // With items: where the first one starts (view state here: the items are not part of this test's source).
            int top = await OnUiAsync(() =>
            {
                live.Font = new Font(live.Font.FontFamily, 14f);
                live.Items.Add("first");
                Core.Platform.UiThread.DoEvents();
                return live.Items[0].Bounds.Top;
            });
            Assert.True(top > Header);
            Assert.Equal(top, HeightOf(Adorners(await SelectedAsync(client, documentId, root))));

            // A list lower than its header: the region ends with the list.
            int low = await OnUiAsync(() =>
            {
                live.Dock = DockStyle.None;
                live.Height = 16;
                Core.Platform.UiThread.DoEvents();
                return live.ClientSize.Height;
            });
            Assert.InRange(low, 1, top - 1);
            Assert.Equal(low, HeightOf(Adorners(await SelectedAsync(client, documentId, root))));
        }
    }

    [Fact]
    public async Task ASplitterDrag_WritesTheSplitterDistance_WithinThePanelsMinimumSizes_OneUndoEach()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("SplitterForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, root);
            (Rectangle split, Rectangle list) = await AreasAsync(documentId);

            List<JsonElement> notified = await NotifiedAsync(client, "adorner/drag", new { documentId, adornerId = "splitContainer1:splitter", delta = new { x = 60, y = 7 } });
            await AssertGoldenAsync("Adorner_SplitterDrag", documentId);
            Assert.Contains("this.splitContainer1.SplitterDistance = 260;", Text(documentId), StringComparison.Ordinal);
            Assert.Single(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");

            // The adorners are sent again where the design is now: the splitter, its limits, and the list beside it,
            // which is narrower than its columns now (it shows a scroll bar): the second column's edge is out of view.
            Dictionary<string, JsonElement> adorners = Adorners(notified);
            Assert.Equal((split.X + 260, split.Y, 4, 360), Rect(adorners["splitContainer1:splitter"]));
            Assert.Equal((-235, 311), Limits(adorners["splitContainer1:splitter"]));
            (_, Rectangle narrow) = await AreasAsync(documentId);
            Assert.Equal((list.X + 60, list.Y, list.Width - 60), (narrow.X, narrow.Y, narrow.Width));
            Assert.Equal((narrow.X + 240 - 2, narrow.Y, 4, Header), Rect(adorners["fileList:column:nameColumn"]));
            Assert.DoesNotContain("fileList:column:sizeColumn", adorners.Keys);

            // Far beyond the first panel: it keeps its minimum size (25). Far beyond the second: 600 - 4 - 25.
            string dragged = Text(documentId);
            await CallAsync(client, "adorner/drag", new { documentId, adornerId = "splitContainer1:splitter", delta = new { x = -5000, y = 0 } });
            Assert.Contains("this.splitContainer1.SplitterDistance = 25;", Text(documentId), StringComparison.Ordinal);
            notified = await NotifiedAsync(client, "adorner/drag", new { documentId, adornerId = "splitContainer1:splitter", delta = new { x = 5000, y = 0 } });
            Assert.Contains("this.splitContainer1.SplitterDistance = 571;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal((-546, 0), Limits(Adorners(notified)["splitContainer1:splitter"]));

            // One undo per drag, back to the file as it was.
            await CallAsync(client, "undo", new { documentId });
            await AssertUndoneAsync(client, documentId, dragged);
            await AssertUndoneAsync(client, documentId, original);
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    [Fact]
    public async Task AHorizontalSplitter_IsDraggedUpAndDown()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("SplitterForm");
        await using (client)
        {
            await SelectedAsync(client, documentId, root);
            Dictionary<string, JsonElement> adorners = Adorners(await SetAsync(client, documentId, "splitContainer1", "Orientation", "Horizontal"));
            string turned = Text(documentId);
            (Rectangle split, _) = await AreasAsync(documentId);
            SplitContainer live = await LiveAsync<SplitContainer>(documentId, "splitContainer1");
            int distance = await OnUiAsync(() => live.SplitterDistance);

            // The splitter lies across the container now: 4 high, the whole width; the limits are the panels' heights.
            JsonElement splitter = adorners["splitContainer1:splitter"];
            Assert.Equal(("drag", "vertical", "sizeVertical", "none", "splitContainer1"), Drag(splitter));
            Assert.Equal((split.X, split.Y + distance, 600, 4), Rect(splitter));
            Assert.Equal((25 - distance, 360 - 4 - 25 - distance), Limits(splitter));

            // Only the distance along the axis counts.
            await CallAsync(client, "adorner/drag", new { documentId, adornerId = "splitContainer1:splitter", delta = new { x = 300, y = -30 } });
            Assert.Contains($"this.splitContainer1.SplitterDistance = {distance - 30};", Text(documentId), StringComparison.Ordinal);
            await AssertUndoneAsync(client, documentId, turned);
        }
    }

    /// <summary>Right to left, winforms-nt lays the first panel out on the right: the distance is counted from the right edge.</summary>
    [Fact]
    public async Task ARightToLeftSplitContainersSplitter_CountsItsDistanceFromTheRight()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("SplitterForm");
        await using (client)
        {
            await SelectedAsync(client, documentId, root);
            Dictionary<string, JsonElement> adorners = Adorners(await SetAsync(client, documentId, "splitContainer1", "RightToLeft", "Yes"));
            (Rectangle split, _) = await AreasAsync(documentId);
            SplitContainer live = await LiveAsync<SplitContainer>(documentId, "splitContainer1");
            Assert.True(await OnUiAsync(() => live.Panel1.Left > live.Panel2.Left));

            // The splitter is left of the first panel (200 wide, on the right); it goes 371 into the second panel on
            // its left and 175 into the first on its right.
            JsonElement splitter = adorners["splitContainer1:splitter"];
            Assert.Equal((split.X + 396, split.Y, 4, 360), Rect(splitter));
            Assert.Equal((-371, 175), Limits(splitter));

            // Dragged to the right, the first panel gets narrower.
            Dictionary<string, JsonElement> after = Adorners(await NotifiedAsync(client, "adorner/drag", new { documentId, adornerId = "splitContainer1:splitter", delta = new { x = 60, y = 0 } }));
            Assert.Contains("this.splitContainer1.SplitterDistance = 140;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal((split.X + 456, split.Y, 4, 360), Rect(after["splitContainer1:splitter"]));
            Assert.Equal((-431, 115), Limits(after["splitContainer1:splitter"]));
        }
    }

    [Fact]
    public async Task AColumnsEdgeDrag_WritesThatColumnsWidth_OneUndo()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("SplitterForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, root);
            (_, Rectangle list) = await AreasAsync(documentId);

            List<JsonElement> notified = await NotifiedAsync(client, "adorner/drag", new { documentId, adornerId = "fileList:column:nameColumn", delta = new { x = -40, y = 12 } });
            await AssertGoldenAsync("Adorner_ColumnWidth", documentId);
            Assert.Contains("this.nameColumn.Width = 200;", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("this.sizeColumn.Width = 100;", Text(documentId), StringComparison.Ordinal);
            Assert.Single(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");

            // Both edges moved with it; the next column keeps its width.
            Dictionary<string, JsonElement> adorners = Adorners(notified);
            Assert.Equal((list.X + 200 - 2, list.Y, 4, Header), Rect(adorners["fileList:column:nameColumn"]));
            Assert.Equal((-200, null), Limits(adorners["fileList:column:nameColumn"]));
            Assert.Equal((list.X + 300 - 2, list.Y, 4, Header), Rect(adorners["fileList:column:sizeColumn"]));

            await AssertUndoneAsync(client, documentId, original);
            Assert.False(await CanUndoAsync(client, documentId));

            // The last column, made wider; then narrower than nothing: its width is 0, and its edge is the first one's.
            await CallAsync(client, "adorner/drag", new { documentId, adornerId = "fileList:column:sizeColumn", delta = new { x = 25, y = 0 } });
            Assert.Contains("this.sizeColumn.Width = 125;", Text(documentId), StringComparison.Ordinal);
            notified = await NotifiedAsync(client, "adorner/drag", new { documentId, adornerId = "fileList:column:sizeColumn", delta = new { x = -900, y = 0 } });
            Assert.Contains("this.sizeColumn.Width = 0;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(Rect(Adorners(notified)["fileList:column:nameColumn"]), Rect(Adorners(notified)["fileList:column:sizeColumn"]));
        }
    }

    [Fact]
    public async Task TheColumnsEdges_FollowTheDisplayOrder_AndStopAtAColumnTheListSizesItself()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("SplitterForm");
        await using (client)
        {
            (_, Rectangle list) = await AreasAsync(documentId);
            ListView live = await LiveAsync<ListView>(documentId, "fileList");

            // The second column shown first (view state here): its edge is at its own width, the first one's after it.
            await OnUiAsync(() => live.Columns[1].DisplayIndex = 0);
            int[] order = await OnUiAsync(() => live.Columns.Cast<ColumnHeader>().Select(c => c.DisplayIndex).ToArray());
            Assert.Equal([1, 0], order);
            Dictionary<string, JsonElement> adorners = Adorners(await SelectedAsync(client, documentId, root));
            Assert.Equal((list.X + 100 - 2, list.Y, 4, Header), Rect(adorners["fileList:column:sizeColumn"]));
            Assert.Equal((list.X + 340 - 2, list.Y, 4, Header), Rect(adorners["fileList:column:nameColumn"]));

            // A drag still writes the column that was dragged.
            await CallAsync(client, "adorner/drag", new { documentId, adornerId = "fileList:column:sizeColumn", delta = new { x = 10, y = 0 } });
            Assert.Contains("this.sizeColumn.Width = 110;", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("this.nameColumn.Width = 240;", Text(documentId), StringComparison.Ordinal);

            // A width the list chooses itself (-2: the header's text). Where the runtime answers the width it chose,
            // the edges are there; where it answers the negative value, the edges from that column on are not known.
            live = await LiveAsync<ListView>(documentId, "fileList");
            int[] widths = await OnUiAsync(() =>
            {
                live.Columns[0].Width = -2;
                Core.Platform.UiThread.DoEvents();
                return live.Columns.Cast<ColumnHeader>().Select(c => c.Width).ToArray();
            });
            adorners = Adorners(await SelectedAsync(client, documentId, root));
            if (widths[0] < 0)
            {
                Assert.DoesNotContain(adorners.Keys, k => k.StartsWith("fileList:", StringComparison.Ordinal));
            }
            else
            {
                Assert.Equal(list.X + widths[0] - 2, Rect(adorners["fileList:column:nameColumn"]).X);
                Assert.Equal(-widths[0], Limits(adorners["fileList:column:nameColumn"]).Min);
            }
        }
    }

    [Fact]
    public async Task NoAdorner_ForAFixedSplitter_ACollapsedPanel_OrAListThatShowsNoColumns()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("SplitterForm");
        await using (client)
        {
            await SelectedAsync(client, documentId, root);
            Task<List<JsonElement>> Set(string component, string name, object value) => SetAsync(client, documentId, component, name, value);

            Assert.DoesNotContain("splitContainer1:splitter", Adorners(await Set("splitContainer1", "IsSplitterFixed", true)).Keys);
            Assert.Contains("splitContainer1:splitter", Adorners(await Set("splitContainer1", "IsSplitterFixed", false)).Keys);
            Assert.DoesNotContain("splitContainer1:splitter", Adorners(await Set("splitContainer1", "Panel1Collapsed", true)).Keys);
            Assert.Contains("splitContainer1:splitter", Adorners(await Set("splitContainer1", "Panel1Collapsed", false)).Keys);

            // Another view, or Details without headers: no column edges. A column wider than the list: its edge is out of view.
            Assert.Equal(["splitContainer1:splitter"], Adorners(await Set("fileList", "View", "LargeIcon")).Keys);
            Assert.Equal(3, Adorners(await Set("fileList", "View", "Details")).Count);
            Assert.Equal(["splitContainer1:splitter"], Adorners(await Set("fileList", "HeaderStyle", "None")).Keys);
            Assert.Equal(3, Adorners(await Set("fileList", "HeaderStyle", "Clickable")).Count);
            Assert.Equal(["fileList:column:nameColumn", "splitContainer1:splitter"], Adorners(await Set("sizeColumn", "Width", 500)).Keys.Order(StringComparer.Ordinal));

            // A stale request (the adorner is no longer offered) is refused and changes nothing.
            string text = Text(documentId);
            JsonElement refused = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9100, method = "adorner/drag", @params = new { documentId, adornerId = "fileList:column:sizeColumn", delta = new { x = 5, y = 0 } } }));
            Assert.Equal(-32602, refused.GetProperty("error").GetProperty("code").GetInt32());
            Assert.Equal(text, Text(documentId));
        }
    }

    /// <summary>The engine's rules hold for the built-in designers' adorners: none on a locked control, none on an inherited one.</summary>
    [Fact]
    public async Task NoAdorner_OnALockedControl_OrOnAnInheritedOne()
    {
        GiveTheTreeNodes();
        (TestClient client, int documentId, string root) = await OpenAsync("SplitterForm");
        await using (client)
        {
            Assert.Equal(["fileList:column:nameColumn", "fileList:column:sizeColumn", "folderTree:node:0", "splitContainer1:splitter"],
                Adorners(await SelectedAsync(client, documentId, root)).Keys.Order(StringComparer.Ordinal));

            // One control locked: its adorners go (the columns' with their list), the others stay.
            Assert.Equal(["folderTree:node:0", "splitContainer1:splitter"], Adorners(await SetAsync(client, documentId, "fileList", "Locked", true)).Keys.Order(StringComparer.Ordinal));
            Assert.Equal(["folderTree:node:0"], Adorners(await SetAsync(client, documentId, "splitContainer1", "Locked", true)).Keys);
            Assert.Empty(Adorners(await SetAsync(client, documentId, "folderTree", "Locked", true)));
            Assert.Equal(["splitContainer1:splitter"], Adorners(await SetAsync(client, documentId, "splitContainer1", "Locked", false)).Keys);
        }

        // The same form's controls, inherited (private fields of the base: read-only): nothing is offered.
        (client, documentId, root) = await OpenAsync("InheritedSplitterForm");
        await using (client)
        {
            List<JsonElement> notified = await SelectedAsync(client, documentId, root);
            Assert.NotNull(await LiveAsync<SplitContainer>(documentId, "splitContainer1"));
            Assert.Empty(Adorners(notified));
        }
    }

    /// <summary>
    ///  An adorner that is always offered is not sent where its control does not show (HitRegionsForm): a list on a
    ///  tab page that is not the one shown, and a column's edge under a panel in front of its list.
    /// </summary>
    [Fact]
    public async Task NoAlwaysOfferedAdorner_WhereItsControlIsHiddenOrCovered()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("HitRegionsForm");
        await using (client)
        {
            // The first page's list; of the covered list only the second column's edge, right of the panel.
            Dictionary<string, JsonElement> adorners = Adorners(await SelectedAsync(client, documentId, root));
            Assert.Equal(["coveredList:column:farColumn", "shownList:column:shownColumn"], adorners.Keys.Order(StringComparer.Ordinal));
            Rectangle covered = (await AreaAsync(documentId, "coveredList")).Client;
            Rectangle panel = (await AreaAsync(documentId, "coverPanel")).Bounds;
            ColumnHeader nearColumn = await LiveAsync<ColumnHeader>(documentId, "nearColumn");
            int near = await OnUiAsync(() => nearColumn.Width);
            Assert.InRange(covered.X + near, panel.Left, panel.Right - 1);
            Assert.Equal((covered.X + near + 150 - 2, covered.Y, 4, Header), Rect(adorners["coveredList:column:farColumn"]));

            // The request for the covered edge is refused as any adorner that is not offered.
            JsonElement refused = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9200, method = "adorner/drag", @params = new { documentId, adornerId = "coveredList:column:nearColumn", delta = new { x = 5, y = 0 } } }));
            Assert.Equal(-32602, refused.GetProperty("error").GetProperty("code").GetInt32());

            // The panel sent behind the list: the edge that was under it is offered.
            await SelectedAsync(client, documentId, "coverPanel");
            adorners = Adorners(await NotifiedAsync(client, "command/invoke", new { documentId, commandId = "format.sendToBack" }));
            Assert.Contains("coveredList:column:nearColumn", adorners.Keys);

            // The second page shown (a click on its tab's header): its list's edge, not the first page's.
            Rectangle tabs = (await AreaAsync(documentId, "tabControl1")).Bounds;
            await HitAsync(client, documentId, tabs.X + 60, tabs.Y + 10);
            adorners = Adorners(await SelectedAsync(client, documentId, root));
            Assert.Contains("hiddenList:column:hiddenColumn", adorners.Keys);
            Assert.DoesNotContain("shownList:column:shownColumn", adorners.Keys);
        }
    }
}
