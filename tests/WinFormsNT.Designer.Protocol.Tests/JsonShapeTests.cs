// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Reflection;
using System.Text.Json;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Protocol.Tests;

/// <summary>The JSON rules every message follows (camelCase, omitted nulls, string enums, strict reading).</summary>
public class JsonShapeTests
{
    [Fact]
    public void Members_AreCamelCase_AndNullsAreOmitted()
    {
        string json = ProtocolJson.Serialize(new SelectionSetParams(1, ["a"]));

        Assert.Equal("""{"documentId":1,"componentIds":["a"]}""", json);
    }

    [Fact]
    public void Enums_AreCamelCaseStrings()
    {
        string json = ProtocolJson.Serialize(new InitializeParams(1, 2, ThemeKind.HighContrast, HostName.Vscode));

        Assert.Equal("""{"protocolVersion":1,"dpr":2,"theme":"highContrast","host":"vscode"}""", json);
    }

    [Fact]
    public void OmittedNullableMember_ReadsAsNull()
    {
        Assert.Null(ProtocolJson.Deserialize<HitTestResult>("{}").ComponentId);
        Assert.Null(ProtocolJson.Deserialize<DragPackage>("""{"sessionId":"s","snapLines":[],"grid":{"size":8,"snapToGrid":false},"dropTargets":[],"constraints":{"minSize":{"width":1,"height":1},"locked":false,"resizeHandles":[]}}""").Preview);
    }

    [Theory]
    [InlineData("""{"protocolVersion":1,"dpr":1,"theme":"light"}""", "missing member")]
    [InlineData("""{"protocolVersion":1,"dpr":1,"theme":"light","host":"vscode","extra":1}""", "unknown member")]
    [InlineData("""{"protocolVersion":1,"dpr":1,"theme":0,"host":"vscode"}""", "integer enum")]
    [InlineData("""{"protocolVersion":1,"dpr":1,"theme":"Purple","host":"vscode"}""", "unknown enum value")]
    [InlineData("""{"protocolVersion":"1","dpr":1,"theme":"light","host":"vscode"}""", "string for a number")]
    public void InvalidJson_IsRejected(string json, string reason)
    {
        Assert.ThrowsAny<JsonException>(() => ProtocolJson.Deserialize<InitializeParams>(json));
        Assert.NotEmpty(reason);
    }

    [Fact]
    public void NullForANonNullableMember_IsRejected()
    {
        Assert.ThrowsAny<JsonException>(() => ProtocolJson.Deserialize<DocumentOpenParams>("""{"path":null}"""));
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":"session/initialize","params":{}}""", JsonValueKind.Number)]
    [InlineData("""{"jsonrpc":"2.0","id":"a-1","method":"undo","params":{"documentId":1}}""", JsonValueKind.String)]
    public void RpcRequest_KeepsItsId(string json, JsonValueKind idKind)
    {
        RpcMessage message = ProtocolJson.Deserialize<RpcMessage>(json);

        Assert.Equal(idKind, message.Id!.Value.ValueKind);
        Assert.NotNull(message.Method);
        Assert.Equal(json, ProtocolJson.Serialize(message));
    }

    [Fact]
    public void RpcErrorResponse_RoundTrips()
    {
        RpcMessage message = new() { Id = JsonDocument.Parse("3").RootElement, Error = new RpcError(RpcErrorCodes.MethodNotFound, "Unknown method x.") };

        string json = ProtocolJson.Serialize(message);

        Assert.Equal("""{"jsonrpc":"2.0","id":3,"error":{"code":-32601,"message":"Unknown method x."}}""", json);
        Assert.Equal(json, ProtocolJson.Serialize(ProtocolJson.Deserialize<RpcMessage>(json)));
    }

    /// <summary>Version 22: the streamed dialogs. Every addition is an optional member of an existing message.</summary>
    [Fact]
    public void Version22_MembersAreOptional()
    {

        // Messages as a version 21 peer wrote them still read, and the members of version 22 are absent.
        PointerInputParams pointer = ProtocolJson.Deserialize<PointerInputParams>("""{"documentId":7,"kind":"down","position":{"x":1,"y":2},"button":"left","modifiers":{"shift":false,"ctrl":false,"alt":false,"meta":false}}""");
        Assert.Null(pointer.PopupsVersion);
        SurfacePopupsParams popups = ProtocolJson.Deserialize<SurfacePopupsParams>("""{"documentId":7,"popups":[{"surfaceId":9,"bounds":{"x":0,"y":0,"width":1,"height":1}}]}""");
        Assert.Null(popups.Version);
        Assert.Null(popups.Popups[0].Tooltip);
        Assert.Null(ProtocolJson.Deserialize<ViewportSetParams>("""{"documentId":1,"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":1,"height":1}""").VisibleArea);

        // An unset member is not written: what the server sends without them is what version 21 sent.
        Assert.Equal("""{"documentId":7,"popups":[{"surfaceId":9,"bounds":{"x":0,"y":0,"width":1,"height":1}}]}""",
            ProtocolJson.Serialize(new SurfacePopupsParams(7, [new SurfacePopup(9, new DesignRect(0, 0, 1, 1))])));
        Assert.Equal("""{"documentId":1,"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":1,"height":1}""",
            ProtocolJson.Serialize(new ViewportSetParams(1, 1, 1, 0, 0, 1, 1)));

        // And set, they are written as numbers, a flag and a rectangle.
        Assert.Equal("""{"documentId":7,"popups":[{"surfaceId":9,"bounds":{"x":0,"y":0,"width":1,"height":1},"tooltip":true}],"version":4}""",
            ProtocolJson.Serialize(new SurfacePopupsParams(7, [new SurfacePopup(9, new DesignRect(0, 0, 1, 1)) { Tooltip = true }]) { Version = 4 }));
        Assert.Equal(4, ProtocolJson.Deserialize<PointerInputParams>("""{"documentId":7,"kind":"down","position":{"x":1,"y":2},"button":"left","modifiers":{"shift":false,"ctrl":false,"alt":false,"meta":false},"popupsVersion":4}""").PopupsVersion);
        Assert.Equal(new DesignRect(-312, -180.5, 1280, 720),
            ProtocolJson.Deserialize<ViewportSetParams>("""{"documentId":1,"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":1,"height":1,"visibleArea":{"x":-312,"y":-180.5,"width":1280,"height":720}}""").VisibleArea);
    }

    /// <summary>Version 27: a form's code file beside the file its design is in; its addition is optional.</summary>
    [Fact]
    public void Version27_IsTheVersion_AndItsMemberIsOptional()
    {
        Assert.Equal(27, ProtocolInfo.Version);
        DocumentSourceResult source = ProtocolJson.Deserialize<DocumentSourceResult>("""{"path":"F.Designer.cs","text":""}""");
        Assert.Null(source.CodePath);
        Assert.Equal("""{"path":"F.Designer.cs","text":""}""", ProtocolJson.Serialize(source));
        Assert.Equal("""{"path":"F.Designer.xaml","text":"","codePath":"F.cs"}""", ProtocolJson.Serialize(new DocumentSourceResult("F.Designer.xaml", "") { CodePath = "F.cs" }));
    }

    /// <summary>Version 26: an editor shown by another page; its additions are optional.</summary>
    [Fact]
    public void Version26_MembersAreOptional()
    {
        // A version 25 viewport still reads, and does not ask a dialog to fill the page.
        const string Viewport = """{"documentId":1,"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":1,"height":1}""";
        Assert.Null(ProtocolJson.Deserialize<ViewportSetParams>(Viewport).Fill);
        Assert.Equal(Viewport, ProtocolJson.Serialize(new ViewportSetParams(1, 1, 1, 0, 0, 1, 1)));
        Assert.True(ProtocolJson.Deserialize<ViewportSetParams>(Viewport.Replace("}", ",\"fill\":true}", StringComparison.Ordinal)).Fill);
    }

    /// <summary>Version 25: the outline's eye and padlock; its additions are optional.</summary>
    [Fact]
    public void Version25_MembersAreOptional()
    {
        // A version 24 node still reads, without the flags, and is written as before.
        OutlineResult outline = ProtocolJson.Deserialize<OutlineResult>("""{"root":{"id":"button1","typeName":"B","children":[],"acceptsChildren":false},"tray":[]}""");
        Assert.Null(outline.Root.IsHidden);
        Assert.Null(outline.Root.IsLocked);
        Assert.Equal("""{"root":{"id":"button1","typeName":"B","children":[],"acceptsChildren":false},"tray":[]}""", ProtocolJson.Serialize(outline));
        Assert.Equal("""{"root":{"id":"button1","typeName":"B","children":[],"acceptsChildren":false,"isHidden":true,"isLocked":false},"tray":[]}""",
            ProtocolJson.Serialize(outline with { Root = outline.Root with { IsHidden = true, IsLocked = false } }));
    }

    /// <summary>Version 24: the toolbox follows the selection; its additions are optional.</summary>
    [Fact]
    public void Version24_MembersAreOptional()
    {

        // A version 23 toolbox/list (a DocumentRef) still reads; an item is not disabled unless it says so.
        Assert.Null(ProtocolJson.Deserialize<ToolboxListParams>("""{"documentId":1}""").ComponentId);
        Assert.Equal("panel1", ProtocolJson.Deserialize<ToolboxListParams>("""{"documentId":1,"componentId":"panel1"}""").ComponentId);
        Assert.Equal("""{"id":"A.B","displayName":"B"}""", ProtocolJson.Serialize(new ToolboxItem("A.B", "B")));
        Assert.Contains("\"disabled\":true", ProtocolJson.Serialize(new ToolboxItem("A.B", "B") { Disabled = true }), StringComparison.Ordinal);
    }

    /// <summary>Version 23: inherited components marked, bands inside containers. Every addition is optional.</summary>
    [Fact]
    public void Version23_MembersAreOptional()
    {

        // What a version 22 peer wrote still reads, and the members of version 23 are absent.
        Assert.False(ProtocolJson.Deserialize<HitTestResult>("""{"componentId":"panel1"}""").BandsInside);
        Assert.Null(ProtocolJson.Deserialize<SelectionSelectRectParams>("""{"documentId":1,"rect":{"x":0,"y":0,"width":1,"height":1}}""").ContainerId);
        Assert.Null(ProtocolJson.Deserialize<OutlineNode>("""{"id":"a","typeName":"T","children":[]}""").Inheritance);

        // Unset, nothing new is written; set, they are a flag, a name, a string and a glyph kind.
        Assert.Equal("""{"documentId":1,"rect":{"x":0,"y":0,"width":1,"height":1},"toggle":false}""",
            ProtocolJson.Serialize(new SelectionSelectRectParams(1, new DesignRect(0, 0, 1, 1))));
        Assert.Equal("""{"documentId":1,"rect":{"x":0,"y":0,"width":1,"height":1},"toggle":false,"containerId":"panel1"}""",
            ProtocolJson.Serialize(new SelectionSelectRectParams(1, new DesignRect(0, 0, 1, 1)) { ContainerId = "panel1" }));
        Assert.Contains("\"bandsInside\":true", ProtocolJson.Serialize(new HitTestResult("panel1") { BandsInside = true }));
        Assert.Contains("\"inheritance\":\"inheritedReadOnly\"", ProtocolJson.Serialize(new OutlineNode("a", "T", []) { Inheritance = "inheritedReadOnly" }));
        Assert.Equal("\"inherited\"", ProtocolJson.Serialize(GlyphKind.Inherited));
    }

    [Fact]
    public void TheErrorCodesOf19AreKept()
    {
        Assert.Equal(-32006, RpcErrorCodes.RequestCancelled);
        Assert.Equal(-32007, RpcErrorCodes.DocumentReadOnly);
        int[] codes = [.. typeof(RpcErrorCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral).Select(f => (int)f.GetRawConstantValue()!)];
        Assert.Equal(codes.Length, codes.Distinct().Count());
    }

    /// <summary>Version 20: an editor answered without <c>native</c> (a version 19 server) is a streamed one.</summary>
    [Fact]
    public void Version20_NativeIsOptional_AbsentMeansStreamed()
    {
        PropertyOpenEditorResult result = ProtocolJson.Deserialize<PropertyOpenEditorResult>("""{"editorDocumentId":7,"size":{"width":300,"height":200}}""");
        Assert.False(result.Native);
        Assert.Contains("\"native\":true", ProtocolJson.Serialize(result with { Native = true }), StringComparison.Ordinal);
    }

    /// <summary>Messages as a version 18 peer wrote them still read, and the members of version 19 are absent.</summary>
    [Fact]
    public void Version19_MembersAreOptional_AbsentMeansTheBehaviorBefore()
    {
        DragCommitParams commit = ProtocolJson.Deserialize<DragCommitParams>("""{"sessionId":"s","bounds":[]}""");
        Assert.Null(commit.Copy);
        Assert.Null(commit.Slot);
        Assert.Null(ProtocolJson.Deserialize<ComponentAddResult>("""{"componentId":"button1"}""").ShowActions);
        Assert.Null(ProtocolJson.Deserialize<SnapLine>("""{"componentId":"a","orientation":"vertical","offset":1,"type":"left"}""").Priority);
        Assert.Null(ProtocolJson.Deserialize<DropTarget>("""{"componentId":"a","bounds":{"x":0,"y":0,"width":1,"height":1},"acceptsChildren":true}""").Slots);
        Assert.Null(ProtocolJson.Deserialize<GlyphsUpdateParams>("""{"documentId":1,"glyphs":[]}""").Adorners);
        Assert.Null(ProtocolJson.Deserialize<SelectionChangedParams>("""{"documentId":1,"componentIds":[]}""").PrimaryBounds);
        Assert.Null(ProtocolJson.Deserialize<DocumentOpenResult>("""{"documentId":1,"rootBounds":{"x":0,"y":0,"width":1,"height":1},"diagnostics":[]}""").Language);
        DocumentAttachResult attach = ProtocolJson.Deserialize<DocumentAttachResult>("""{"path":"/a.cs","selection":[]}""");
        Assert.Null(attach.Language);
        Assert.Null(attach.ReadOnlyReason);
    }

    /// <summary>What the server sends today is byte for byte what version 18 sent: an unset member is not written.</summary>
    [Fact]
    public void Version19_UnsetMembers_AreNotWritten()
    {
        Assert.Equal("""{"sessionId":"s","bounds":[]}""", ProtocolJson.Serialize(new DragCommitParams("s", [])));
        Assert.Equal("""{"componentId":"button1"}""", ProtocolJson.Serialize(new ComponentAddResult("button1")));
        Assert.Equal("""{"documentId":1,"glyphs":[]}""", ProtocolJson.Serialize(new GlyphsUpdateParams(1, [])));
        Assert.Equal("""{"documentId":1,"componentIds":[]}""", ProtocolJson.Serialize(new SelectionChangedParams(1, [])));
        Assert.Equal("""{"path":"/a.cs","selection":[]}""", ProtocolJson.Serialize(new DocumentAttachResult("/a.cs", [])));
        Assert.Equal("""{"componentId":"a","orientation":"vertical","offset":1,"type":"left"}""", ProtocolJson.Serialize(new SnapLine("a", SnapLineOrientation.Vertical, 1, SnapLineType.Left)));
        Assert.Equal("{}", ProtocolJson.Serialize(new AdornerTextResult()));
        Assert.Equal("{}", ProtocolJson.Serialize(new SettingsChangedParams()));
        Assert.Equal("""{"documentId":1,"readOnly":false}""", ProtocolJson.Serialize(new DocumentReadOnlyParams(1, false)));
        Assert.Equal("""{"documentId":1,"languages":[]}""", ProtocolJson.Serialize(new DocumentLanguageChangedParams(1, [])));
        Assert.Equal("""{"phase":"building","elapsedMs":10}""", ProtocolJson.Serialize(new ProjectBuildProgressParams(BuildPhase.Building, 10)));
    }

    [Fact]
    public void Version19_Enums_AreCamelCaseStrings()
    {
        Assert.Equal("""{"componentId":"a","orientation":"vertical","offset":1,"type":"left","priority":"high"}""",
            ProtocolJson.Serialize(new SnapLine("a", SnapLineOrientation.Vertical, 1, SnapLineType.Left) { Priority = SnapLinePriority.High }));
        Assert.Equal("""{"documentId":1,"adornerId":"a:x","text":"t","key":"backTab"}""", ProtocolJson.Serialize(new AdornerTextParams(1, "a:x", "t", InputAdornerKey.BackTab)));
        Assert.ThrowsAny<JsonException>(() => ProtocolJson.Deserialize<AdornerTextParams>("""{"documentId":1,"adornerId":"a:x","text":"t","key":2}"""));
        InputAdornerInfo adorner = ProtocolJson.Deserialize<InputAdornerInfo>("""{"id":"a:x","componentId":"a","kind":"drag","rect":{"x":0,"y":0,"width":4,"height":9},"cursor":"sizeHorizontal","look":"line","hasMenu":false,"drag":{"axis":"both","min":-1,"max":2}}""");
        Assert.Equal(InputAdornerKind.Drag, adorner.Kind);
        Assert.Equal(InputAdornerAxis.Both, adorner.Drag!.Axis);
        Assert.Null(adorner.Click);
        Assert.Null(adorner.Text);

        // No limit is an absent member, not a sentinel; a menu entry without a sub-menu has no items member.
        InputAdornerDrag free = ProtocolJson.Deserialize<InputAdornerDrag>("""{"axis":"vertical"}""");
        Assert.Null(free.Min);
        Assert.Null(free.Max);
        Assert.Equal("""{"axis":"vertical","max":4}""", ProtocolJson.Serialize(new InputAdornerDrag(InputAdornerAxis.Vertical) { Max = 4 }));
        Assert.Equal("""{"id":"a","label":"A","enabled":true,"checked":false,"separator":false}""", ProtocolJson.Serialize(new AdornerMenuEntry("a", "A", Enabled: true, Checked: false, Separator: false)));
        Assert.Equal("""{"gridSize":7.5}""", ProtocolJson.Serialize(new SettingsChangedParams(GridSize: 7.5)));
    }

    [Fact]
    public void Version19_Methods_HaveTheirDirections()
    {
        Assert.All(new[] { RpcMethods.RequestCancel, RpcMethods.ProjectBuildState, RpcMethods.SettingsChanged }, m => Assert.Equal(RpcMethodKind.ClientNotification, RpcMethods.Find(m)!.Kind));
        Assert.All(
            new[] { RpcMethods.DocumentSetReadOnly, RpcMethods.AdornerDrag, RpcMethods.AdornerClick, RpcMethods.AdornerText, RpcMethods.AdornerMenu, RpcMethods.AdornerMenuInvoke },
            m => Assert.Equal(RpcMethodKind.ClientRequest, RpcMethods.Find(m)!.Kind));
        Assert.All(
            new[] { RpcMethods.DocumentReadOnlyChanged, RpcMethods.DocumentLanguageChanged, RpcMethods.ProjectBuildProgress, RpcMethods.SurfacePopups, RpcMethods.SnapLinesFlash },
            m => Assert.Equal(RpcMethodKind.ServerNotification, RpcMethods.Find(m)!.Kind));

        // Not on the wire: only project/build may run beside a connection's other requests.
        Assert.Equal([RpcMethods.ProjectBuild], RpcMethods.All.Where(m => m.Concurrent).Select(m => m.Name));
    }

    [Fact]
    public void MethodTable_MatchesTheConstants()
    {
        string[] constants = [.. typeof(RpcMethods).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!)];

        Assert.Equal(constants.Order(), RpcMethods.All.Select(m => m.Name).Order());
        Assert.Equal(RpcMethods.All.Count, RpcMethods.All.Select(m => m.Name).Distinct().Count());
        Assert.Same(RpcMethods.All[0], RpcMethods.Find(RpcMethods.SessionInitialize));
        Assert.Null(RpcMethods.Find("nope"));
    }
}
