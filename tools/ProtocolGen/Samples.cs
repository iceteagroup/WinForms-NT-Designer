// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Protocol;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.ProtocolGen;

/// <summary>
///  One representative value per contract type, with every optional member set, so that each member appears in the
///  fixtures. These values are test data for the cross-language round-trip, not designer data.
/// </summary>
internal static class Samples
{
    private static readonly Modifiers s_ctrlShift = new(Shift: true, Ctrl: true);
    private static readonly DesignRect s_rect = new(12, 24, 75, 23.5);

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static readonly PropertyItem s_property = new("Text", "Text", "Appearance", "System.String", "button1", IsReadOnly: false, IsDefault: false, PropertyEditorKind.None)
    {
        Description = "The text associated with the control.",
        Value = Json("\"button1\""),
        StandardValues = ["button1", "OK"],
        ProvidedBy = "toolTip1",
    };

    public static IReadOnlyDictionary<Type, object> ByType { get; } = new Dictionary<Type, object>
    {
        [typeof(InitializeParams)] = new InitializeParams(ProtocolInfo.Version, 1.5, ThemeKind.HighContrast, HostName.Vscode),
        [typeof(InitializeResult)] = new InitializeResult(ProtocolInfo.Version, "0.1.0", "c5b4b7f0a3a54d1b", "#f0f0f0"),
        [typeof(DocumentRef)] = new DocumentRef(3),
        [typeof(ToolboxListParams)] = new ToolboxListParams(3) { ComponentId = "panel1" },
        [typeof(ComponentRef)] = new ComponentRef(3, "button1"),
        [typeof(ComponentsRef)] = new ComponentsRef(3, ["button1", "label1"]),
        [typeof(DocumentOpenParams)] = new DocumentOpenParams("/repo/App/Form1.cs"),
        [typeof(DocumentOpenResult)] = new DocumentOpenResult(3, new DesignRect(0, 0, 800, 450),
            [new Diagnostic(DiagnosticSeverity.Warning, "WFD1001", "Unknown statement kept verbatim.") { Path = "/repo/App/Form1.Designer.cs", Line = 42, Column = 9, ComponentId = "panel1" }]) { RootComponentId = "Form1", Language = "it" },
        [typeof(ViewportSetParams)] = new ViewportSetParams(3, 1.25, 2, 10, 20.5, 1024, 768) { VisibleArea = new DesignRect(-312, -180.5, 1280, 720) },
        [typeof(PointerInputParams)] = new PointerInputParams(3, PointerEventKind.Wheel, new DesignPoint(100.5, 40), PointerButton.Middle, s_ctrlShift, ClickCount: 2, DeltaX: -1, DeltaY: 120) { PopupsVersion = 4 },
        [typeof(KeyInputParams)] = new KeyInputParams(3, KeyEventKind.Down, "ArrowLeft", "ArrowLeft", new Modifiers(Alt: true, Meta: true)),
        [typeof(HitTestParams)] = new HitTestParams(3, new DesignPoint(5, 6)),
        [typeof(HitTestResult)] = new HitTestResult("button1"),
        [typeof(SelectionSetParams)] = new SelectionSetParams(3, ["button1", "label1"], "label1"),
        [typeof(DragBeginParams)] = new DragBeginParams(3, DragKind.Resize, ["button1"], new DesignPoint(87, 47)) { Handle = "se", ToolboxItemId = "System.Windows.Forms.Button" },
        [typeof(DragPackage)] = new DragPackage(
            "drag-7",
            [new SnapLine("label1", SnapLineOrientation.Horizontal, 33, SnapLineType.Baseline) { Filter = "margin", Priority = SnapLinePriority.High }],
            new GridSettings(8, SnapToGrid: true),
            [new DropTarget("panel1", new DesignRect(0, 100, 300, 200), AcceptsChildren: true) { Slots = [new DropSlotInfo(2, new DesignRect(150, 100, 150, 100), new DesignRect(149, 102, 2, 96))] }],
            new DragConstraints(new DesignSize(1, 1), Locked: false, ["n", "e", "s", "w", "se"]) { MaxSize = new DesignSize(4000, 4000) })
        {
            Preview = new DragPreview(19, s_rect),
        },
        [typeof(DragCommitParams)] = new DragCommitParams("drag-7", [new ComponentBounds("button1", s_rect)], "panel1") { Copy = true, Slot = new DragCommitSlot("panel1", 2) },
        [typeof(DragSessionRef)] = new DragSessionRef("drag-7"),
        [typeof(ComponentAddParams)] = new ComponentAddParams(3, "System.Windows.Forms.Button", s_rect, "panel1"),
        [typeof(ComponentAddResult)] = new ComponentAddResult("button2") { ShowActions = true },
        [typeof(ClipboardPasteParams)] = new ClipboardPasteParams(3, "panel1"),
        [typeof(ClipboardPasteResult)] = new ClipboardPasteResult(["button3", "label2"]),
        [typeof(PropertyListResult)] = new PropertyListResult(
        [
            s_property,
            new PropertyItem("Font", "Font", "Appearance", "System.Drawing.Font", "Segoe UI, 9pt", IsReadOnly: false, IsDefault: true, PropertyEditorKind.Modal)
            {
                Children = [new PropertyItem("Font.Size", "Size", "", "System.Single", "9", IsReadOnly: false, IsDefault: true, PropertyEditorKind.None)],
            },
            new PropertyItem("Text", "Text", "Appearance", "System.String", "Name", IsReadOnly: false, IsDefault: false, PropertyEditorKind.None)
            {
                IsLocalizable = true,
                BoundTo = "customerBindingSource - Name",
            },
            new PropertyItem("Anchor", "Anchor", "Layout", "System.Windows.Forms.AnchorStyles", "", IsReadOnly: false, IsDefault: false, PropertyEditorKind.None)
            {
                IsMixed = true,
                IsFlags = true,
                StandardValues = ["Top", "Bottom", "Left", "Right"],
            },
        ]),
        [typeof(PropertySetParams)] = new PropertySetParams(3, ["button1"], "Font", Json("""{"family":"Segoe UI","size":9}""")),
        [typeof(PropertyResetParams)] = new PropertyResetParams(3, ["button1"], "Font.Size"),
        [typeof(DocumentAttachResult)] = new DocumentAttachResult("/repo/App/Form1.Designer.cs", ["button1"]) { RootComponentId = "Form1", PrimarySelection = "button1", Language = "pt-BR", ReadOnlyReason = "Read-only while debugging." },
        [typeof(EventListResult)] = new EventListResult(
        [
            new EventItem("Click", "Click", "Action", "System.EventHandler") { Description = "Occurs when the component is clicked.", Handler = "okButton_Click", Compatible = ["okButton_Click", "cancelButton_Click"] },
        ]),
        [typeof(EventSetParams)] = new EventSetParams(3, "okButton", "Click", ""),
        [typeof(EventSetResult)] = new EventSetResult("okButton_Click", "/repo/App/Form1.cs", 24),
        [typeof(OutlineResult)] = new OutlineResult(
            new OutlineNode("Form1", "App.Form1", [new OutlineNode("panel1", "System.Windows.Forms.Panel", [new OutlineNode("okButton", "System.Windows.Forms.Button", []) { IsHidden = false, IsLocked = true }]) { AcceptsChildren = true, IsHidden = true, IsLocked = false }]) { AcceptsChildren = true },
            [new OutlineNode("timer1", "System.Windows.Forms.Timer", [])]),
        [typeof(ComponentMoveParams)] = new ComponentMoveParams(3, ["okButton"], "Form1", 0),
        [typeof(ComponentSetDesignFlagsParams)] = new ComponentSetDesignFlagsParams(3, ["okButton"]) { IsHidden = true },
        [typeof(OutlineChangedParams)] = new OutlineChangedParams(3),
        [typeof(PropertyOpenEditorParams)] = new PropertyOpenEditorParams(3, ["listBox1"], "Items"),
        [typeof(PropertyOpenEditorResult)] = new PropertyOpenEditorResult(4, new DesignSize(420, 320)),
        [typeof(ActionListResult)] = new ActionListResult(
        [
            new ActionItem("dock", ActionItemKind.Method, "Dock in parent container", "Layout") { Description = "Fills the parent." },
            new ActionItem("text", ActionItemKind.Property, "Text", "Properties") { Property = s_property },
        ]),
        [typeof(ActionInvokeParams)] = new ActionInvokeParams(3, "button1", "text") { Value = Json("\"OK\"") },
        [typeof(ToolboxListResult)] = new ToolboxListResult(
        [
            new ToolboxCategory("Common Controls", [new ToolboxItem("System.Windows.Forms.Button", "Button") { Description = "Raises an event when clicked.", Icon = "data:image/png;base64,iVBORw0KGgo=", FullName = "System.Windows.Forms.Button", Assembly = "System.Windows.Forms 0.1.0-nt.20261117.8ea3fd0", Origin = "WinForms-NT (package WinFormsNT 0.1.0-nt.20261117.8ea3fd0)" }, new ToolboxItem("System.Windows.Forms.ToolStripStatusLabel", "ToolStripStatusLabel") { Disabled = true }]),
        ]),
        [typeof(FrameAckParams)] = new FrameAckParams(3, 4000000000),
        [typeof(GlyphsUpdateParams)] = new GlyphsUpdateParams(3,
        [
            new Glyph("g1", GlyphKind.SelectionBorder, s_rect, "move", "button1", IsPrimary: true),
            new Glyph("g2", GlyphKind.GrabHandle, new DesignRect(87, 47.5, 0, 0), "nwse-resize", "button1", IsPrimary: true) { Handle = "se" },
            new Glyph("g3", GlyphKind.TabOrder, new DesignRect(12, 24, 18, 14), "pointer", "button1", IsPrimary: false) { Label = "0" },
        ])
        {
            Adorners =
            [
                new InputAdornerInfo("table1:column:1", "table1", InputAdornerKind.Drag, new DesignRect(148, 40, 4, 200), InputAdornerCursor.SizeHorizontal, InputAdornerLook.Line, HasMenu: false)
                {
                    ToolTip = "Column 1",
                    Drag = new InputAdornerDrag(InputAdornerAxis.Horizontal) { Min = -92, Max = 110.5 },
                },
                new InputAdornerInfo("menuStrip1:kind", "menuStrip1", InputAdornerKind.Click, new DesignRect(96, 2, 14, 20), InputAdornerCursor.Pointer, InputAdornerLook.Button, HasMenu: true)
                {
                    Click = new InputAdornerClick(InputAdornerIcon.DropDown) { Text = "Add" },
                },
                new InputAdornerInfo("menuStrip1:new", "menuStrip1", InputAdornerKind.Text, new DesignRect(40, 2, 56, 20), InputAdornerCursor.Text, InputAdornerLook.Placeholder, HasMenu: false)
                {
                    Text = new InputAdornerText("", [InputAdornerActivation.Click]) { Placeholder = "Type Here" },
                },
                // Declared by the strip's designer for one of its items: the id is the strip's, the component the item.
                new InputAdornerInfo("menuStrip1:caption:fileToolStripMenuItem", "fileToolStripMenuItem", InputAdornerKind.Text, new DesignRect(2, 2, 38, 20), InputAdornerCursor.Text, InputAdornerLook.None, HasMenu: true)
                {
                    Text = new InputAdornerText("&File", [InputAdornerActivation.ClickWhenSelected, InputAdornerActivation.Typing]),
                },
            ],
        },
        [typeof(SelectionChangedParams)] = new SelectionChangedParams(3, ["button1"], "button1") { PrimaryBounds = s_rect },
        [typeof(DirtyChangedParams)] = new DirtyChangedParams(3, IsDirty: true),
        [typeof(SourceChangedParams)] = new SourceChangedParams(3, "/repo/App/Form1.Designer.cs", [new TextEdit(120, 128, "\"OK\" é中😀\n\t\\")]),
        [typeof(DocumentSourceResult)] = new DocumentSourceResult("/repo/App/Form1.Designer.cs", "partial class Form1 { }\n"),
        [typeof(ProjectFileParams)] = new ProjectFileParams("Form1.Designer.cs"),
        [typeof(DocumentReloadParams)] = new DocumentReloadParams(3, "/repo/App/Form1.Designer.cs", "partial class Form1 { }\n"),
        [typeof(DiagnosticsUpdateParams)] = new DiagnosticsUpdateParams(3, [new Diagnostic(DiagnosticSeverity.Error, "WFD2000", "The designer of panel1 failed.")]),
        [typeof(SurfaceSizeChangedParams)] = new SurfaceSizeChangedParams(3, 820, 480),
        [typeof(ProjectBuildResult)] = new ProjectBuildResult(false, 4, 2150.5,
            [new Diagnostic(DiagnosticSeverity.Error, "CS0103", "The name 'Mathh' does not exist in the current context") { Path = "/repo/Controls/Gauge.cs", Line = 26, Column = 22 }]),
        [typeof(ProjectLoadedParams)] = new ProjectLoadedParams(4, "CustomControls", []),
        [typeof(EditorClosedParams)] = new EditorClosedParams(3, 7, Committed: true),
        [typeof(EditorShownParams)] = new EditorShownParams(3, 7, new DesignSize(452, 342), "label1", "Font"),
        [typeof(DesignerOpenDocumentParams)] = new DesignerOpenDocumentParams("/repo/Forms/OrderForm.cs"),
        [typeof(GuideListResult)] = new GuideListResult(new DesignPoint(8, 31), [new Guide(SnapLineOrientation.Vertical, 120), new Guide(SnapLineOrientation.Horizontal, 48)]),
        [typeof(GuideSetParams)] = new GuideSetParams(3, [new Guide(SnapLineOrientation.Vertical, 120)]),
        [typeof(GuideMoveParams)] = new GuideMoveParams(3, new Guide(SnapLineOrientation.Vertical, 120), 160),
        [typeof(SetThemeParams)] = new SetThemeParams(ThemeKind.Dark),
        [typeof(SetThemeResult)] = new SetThemeResult("#252526"),
        [typeof(SelectionSelectRectParams)] = new SelectionSelectRectParams(3, new DesignRect(10, 20.5, 120, 80), Toggle: true),
        [typeof(CommandListResult)] = new CommandListResult([new CommandInfo("edit.undo", "Undo", "edit") { Shortcut = "Ctrl+Z" }, new CommandInfo("edit.selectAll", "Select All", "edit")]),
        [typeof(CommandStatusResult)] = new CommandStatusResult([new CommandState("edit.undo", true), new CommandState("format.lock", false, true)]),
        [typeof(CommandInvokeParams)] = new CommandInvokeParams(3, "edit.delete"),
        [typeof(CommandsChangedParams)] = new CommandsChangedParams(3, [new CommandState("edit.redo", false)]),
        [typeof(RequestCancelParams)] = new RequestCancelParams(41),
        [typeof(ProjectBuildStateParams)] = new ProjectBuildStateParams(Building: true),
        [typeof(SettingsChangedParams)] = new SettingsChangedParams(GridSize: 7.5, SnapToGrid: false, ModernCode: true),
        [typeof(DocumentReadOnlyParams)] = new DocumentReadOnlyParams(3, ReadOnly: true, "Read-only while debugging."),
        [typeof(DocumentLanguageChangedParams)] = new DocumentLanguageChangedParams(3, ["it", "pt-BR"]) { Language = "it" },
        [typeof(ProjectBuildProgressParams)] = new ProjectBuildProgressParams(BuildPhase.Done, 12480.5, "CustomControls", Succeeded: true),
        [typeof(AdornerRef)] = new AdornerRef(3, "menuStrip1:kind"),
        [typeof(AdornerDragParams)] = new AdornerDragParams(3, "table1:column:1", new DesignPoint(24, 0)),
        [typeof(AdornerTextParams)] = new AdornerTextParams(3, "menuStrip1:new", "&File", InputAdornerKey.Enter),
        [typeof(AdornerTextResult)] = new AdornerTextResult { EditNext = "menuStrip1:new:fileToolStripMenuItem" },
        [typeof(AdornerMenuResult)] = new AdornerMenuResult(
        [
            new AdornerMenuEntry("insert", "Insert", Enabled: true, Checked: false, Separator: false) { Items = [new AdornerMenuEntry("insert/0", "Column Before", Enabled: true, Checked: false, Separator: false)] },
            new AdornerMenuEntry("sep1", "", Enabled: false, Checked: false, Separator: true),
            new AdornerMenuEntry("percent", "Percent", Enabled: true, Checked: true, Separator: false),
        ]),
        [typeof(AdornerMenuInvokeParams)] = new AdornerMenuInvokeParams(3, "table1:column:1", "insert/0"),
        [typeof(SurfacePopupsParams)] = new SurfacePopupsParams(3, [new SurfacePopup(9, new DesignRect(8, 55, 180, 96)), new SurfacePopup(11, new DesignRect(40, 90, 120, 19)) { Tooltip = true }]) { Version = 4 },
        [typeof(SnapLinesFlashParams)] = new SnapLinesFlashParams(3, [new SnapLine("button1", SnapLineOrientation.Vertical, 12, SnapLineType.Left) { Priority = SnapLinePriority.Medium }]),
    };

    /// <summary>A frame with every header field set to a non-trivial value and two rectangles.</summary>
    public static Frame Frame { get; } = new(
        FrameFlags.FullFrame | FrameFlags.GlyphLayer,
        DocumentId: 3,
        FrameSeq: 4000000000,
        Scale: 1.5f,
        ViewportX: -16,
        ViewportY: 32,
        ViewportWidth: 1920,
        ViewportHeight: 1080,
        FrameCompression.None,
        [
            new FrameRect(0, 0, 2, 1, new byte[] { 0x00, 0x00, 0xFF, 0xFF, 0x10, 0x20, 0x30, 0x80 }),
            new FrameRect(-1, 7, 1, 2, new byte[] { 0xFF, 0x00, 0x00, 0xFF, 0x01, 0x02, 0x03, 0x04 }),
        ]);

    /// <summary>The pixels of the LZ4 fixture: 16x4, with runs (compressible) and noise (literals).</summary>
    public static byte[] Lz4Pixels { get; } = MakeLz4Pixels();

    /// <summary>A frame with one LZ4-compressed rectangle (<see cref="Lz4Pixels"/>).</summary>
    public static Frame Lz4Frame { get; } = new(
        FrameFlags.None,
        DocumentId: 7,
        FrameSeq: 2,
        Scale: 2f,
        ViewportX: 0,
        ViewportY: 0,
        ViewportWidth: 16,
        ViewportHeight: 4,
        FrameCompression.Lz4,
        [new FrameRect(0, 0, 16, 4, Lz4Block(Lz4Pixels))]);

    private static byte[] Lz4Block(byte[] pixels)
    {
        byte[] target = new byte[K4os.Compression.LZ4.LZ4Codec.MaximumOutputSize(pixels.Length)];
        int length = K4os.Compression.LZ4.LZ4Codec.Encode(pixels, target, K4os.Compression.LZ4.LZ4Level.L00_FAST);
        return target[..length];
    }

    private static byte[] MakeLz4Pixels()
    {
        byte[] pixels = new byte[16 * 4 * 4];
        for (int i = 0; i < 16 * 4; i++)
        {
            bool noise = i % 16 >= 12;
            pixels[i * 4] = noise ? (byte)(i * 37) : (byte)0xF0;
            pixels[(i * 4) + 1] = noise ? (byte)(i * 91) : (byte)0xF0;
            pixels[(i * 4) + 2] = noise ? (byte)(i * 13) : (byte)0xF0;
            pixels[(i * 4) + 3] = 0xFF;
        }

        return pixels;
    }

    /// <summary>The fixture key of a method part: "session/initialize.params".</summary>
    public static IEnumerable<(string Key, RpcMethodInfo Method, Type Type)> MethodParts()
    {
        foreach (RpcMethodInfo method in RpcMethods.All)
        {
            if (method.ParamsType is { } p)
            {
                yield return ($"{method.Name}.params", method, p);
            }

            if (method.ResultType is { } r)
            {
                yield return ($"{method.Name}.result", method, r);
            }
        }
    }
}
