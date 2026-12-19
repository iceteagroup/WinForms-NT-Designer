// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WinFormsNT.Design.Analyzers;

namespace WinFormsNT.Designer.Extensibility.Analyzers.Tests;

/// <summary>
///  The vendor analyzer's rules: for each one a design assembly it reports on
///  and one it is silent on. A test fails on a diagnostic that is not expected as much as on one that is missing.
/// </summary>
public sealed class RuleTests
{
    /// <summary>A vendor's runtime assembly: a control that names its designer and a property that names its editor.</summary>
    private static MetadataReference Runtime(string designer, string editor = "Vendor.AccentEditor, TestProject") => DesignAssemblyTest.Compile("Vendor.Gauges", $$"""
        namespace Vendor
        {
            [Designer("{{designer}}")]
            public class Dial : Control
            {
                [Editor("{{editor}}", "WinFormsNT.Design.PropertyEditor, WinFormsNT.Designer.Extensibility")]
                public int Accent { get; set; }

                // An editor of another base (winforms-nt's own) is not the designer's to resolve.
                [Editor("Vendor.Nothing, TestProject", "System.Drawing.Design.UITypeEditor, System.Drawing")]
                public int Other { get; set; }
            }
        }
        """);

    private const string GoodDesignAssembly = """
        namespace Vendor
        {
            public class DialDesigner : ControlDesigner
            {
            }

            public class AccentEditor : PropertyEditor
            {
                public override Control CreateEditor(PropertyEditorContext context) => new Control();
            }
        }
        """;

    // WFDA001

    [Fact]
    public async Task WFDA001_AStockDesktopAssembly_IsReported()
    {
        DesignAssemblyTest test = new(GoodDesignAssembly, references: [DesignAssemblyTest.Compile("System.Design"), DesignAssemblyTest.Compile("PresentationFramework"), DesignAssemblyTest.Compile("Vendor.Other")]);
        test.ExpectedDiagnostics.Add(DesignAssemblyTest.NoLocation(DesignAssemblyAnalyzer.StockAssembly, "PresentationFramework, System.Design"));
        await test.RunAsync();
    }

    [Fact]
    public async Task WFDA001_WinFormsNT_IsNotReported()
    {
        // The test's references hold winforms-nt's System.Windows.Forms and the whole of .NET.
        await new DesignAssemblyTest(GoodDesignAssembly, references: [DesignAssemblyTest.Compile("Vendor.Other")]).RunAsync();
    }

    [Fact]
    public async Task WFDA001_AnAssemblyWithoutTheApi_IsNotLookedAt()
    {
        // Not a design assembly: an application may reference what it likes (and use P/Invoke).
        await new DesignAssemblyTest("""
            public static class Native
            {
                [DllImport("user32")]
                public static extern int Beep();
            }
            """, api: false, references: [DesignAssemblyTest.Compile("System.Design")]).RunAsync();
    }

    [Fact]
    public void WFDA001_SystemWindowsForms_IsStockWhenSigned()
    {
        // winforms-nt's assembly has the stock name and key (unsigned before 1.0.0-preview.8), and version 1.0.0.0 up to
        // 1.0.0-preview.17; the stock one is 4.0 and later. Later winforms-nt carries upstream's version (12.0.0.0): see
        // WFDA001_WinFormsNT_IsToldByItsContent.
        ImmutableArray<byte> token = [0xb7, 0x7a, 0x5c, 0x56, 0x19, 0x34, 0xe0, 0x89];
        Assert.True(DesignAssemblyAnalyzer.IsStockDesktop(new AssemblyIdentity("System.Windows.Forms", new Version(10, 0, 0, 0), publicKeyOrToken: token)));
        Assert.False(DesignAssemblyAnalyzer.IsStockDesktop(new AssemblyIdentity("System.Windows.Forms", new Version(1, 0, 0, 0))));
        Assert.False(DesignAssemblyAnalyzer.IsStockDesktop(new AssemblyIdentity("System.Windows.Forms", new Version(1, 0, 0, 0), publicKeyOrToken: token)));
        Assert.False(DesignAssemblyAnalyzer.IsStockDesktop(Symbol(MetadataReference.CreateFromFile(typeof(System.Windows.Forms.Control).Assembly.Location))));
        Assert.True(DesignAssemblyAnalyzer.IsStockDesktop(new AssemblyIdentity("Microsoft.DotNet.DesignTools.Client")));
        // winforms-nt's design assembly has the stock name and no key; the stock one is signed.
        Assert.False(DesignAssemblyAnalyzer.IsStockDesktop(new AssemblyIdentity("system.windows.forms.design")));
        Assert.True(DesignAssemblyAnalyzer.IsStockDesktop(new AssemblyIdentity("System.Windows.Forms.Design", new Version(10, 0, 0, 0), publicKeyOrToken: token)));
        Assert.False(DesignAssemblyAnalyzer.IsStockDesktop(new AssemblyIdentity("System.Windows.Forms.Design", new Version(1, 0, 0, 0), publicKeyOrToken: token)));
        Assert.False(DesignAssemblyAnalyzer.IsStockDesktop(new AssemblyIdentity("System.Drawing.Managed")));
        Assert.False(DesignAssemblyAnalyzer.IsStockDesktop(new AssemblyIdentity("WinFormsNT.Designer.Extensibility")));

        // An assembly of that name signed with another key is not the stock one (winforms-nt may be signed one day).
        ImmutableArray<byte> other = [0x17, 0xbe, 0xf3, 0x5e, 0x11, 0xb8, 0x41, 0x71];
        Assert.False(DesignAssemblyAnalyzer.IsStockDesktop(new AssemblyIdentity("System.Windows.Forms", new Version(1, 0, 0, 0), publicKeyOrToken: other)));

        foreach (string name in (string[])["UIAutomationClient", "UIAutomationProvider", "UIAutomationTypes", "ReachFramework", "System.Windows.Forms.DataVisualization", "Microsoft.VisualBasic.Forms", "System.Xaml"])
        {
            Assert.True(DesignAssemblyAnalyzer.IsStockDesktop(new AssemblyIdentity(name)), name);
        }

        // .NET's own assemblies of a desktop name.
        Assert.False(DesignAssemblyAnalyzer.IsStockDesktop(new AssemblyIdentity("WindowsBase")));
        Assert.False(DesignAssemblyAnalyzer.IsStockDesktop(new AssemblyIdentity("Microsoft.VisualBasic")));
    }

    [Fact]
    public void WFDA001_WinFormsNT_IsToldByItsContent()
    {
        // winforms-nt with upstream's assembly version has the stock name, key and version: its platform interface tells
        // it apart, and its System.Windows.Forms.Design is the one built on it.
        MetadataReference ntForms = StockNamed("System.Windows.Forms", "namespace System.Windows.Forms { public class Control { } } namespace System.Windows.Forms.Platform { public interface IPlatform { } }");
        MetadataReference stockForms = StockNamed("System.Windows.Forms", "namespace System.Windows.Forms { public class Control { } }");
        MetadataReference ntDesign = StockNamed("System.Windows.Forms.Design", "namespace System.Windows.Forms.Design { public class ControlDesigner : System.Windows.Forms.Control { } }", ntForms);
        MetadataReference stockDesign = StockNamed("System.Windows.Forms.Design", "namespace System.Windows.Forms.Design { public class ControlDesigner : System.Windows.Forms.Control { } }", stockForms);

        Assert.True(DesignAssemblyAnalyzer.IsStockDesktop(Symbol(ntForms).Identity));
        Assert.False(DesignAssemblyAnalyzer.IsStockDesktop(Symbol(ntForms)));
        Assert.True(DesignAssemblyAnalyzer.IsStockDesktop(Symbol(stockForms)));
        Assert.False(DesignAssemblyAnalyzer.IsStockDesktop(Symbol(ntForms, ntDesign)));
        Assert.True(DesignAssemblyAnalyzer.IsStockDesktop(Symbol(stockForms, stockDesign)));
    }

    /// <summary>An assembly with a stock name, Microsoft's key (b77a5c561934e089, the ECMA key) and version 12.0.0.0.</summary>
    private static MetadataReference StockNamed(string name, string source, params MetadataReference[] references)
    {
        byte[] ecmaKey = [0, 0, 0, 0, 0, 0, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0];
        CSharpCompilation compilation = CSharpCompilation.Create(
            name,
            [CSharpSyntaxTree.ParseText("[assembly: System.Reflection.AssemblyVersion(\"12.0.0.0\")]\n" + source)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. references],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary).WithCryptoPublicKey([.. ecmaKey]).WithPublicSign(true));
        using MemoryStream image = new();
        Microsoft.CodeAnalysis.Emit.EmitResult result = compilation.Emit(image);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    /// <summary>The symbol of the last reference, in a compilation that has all of them.</summary>
    private static IAssemblySymbol Symbol(params MetadataReference[] references)
    {
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Probe", references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. references]);
        return (IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(references[^1])!;
    }

    // WFDA002

    [Fact]
    public async Task WFDA002_NativeCode_IsReported()
    {
        await new DesignAssemblyTest("""
            namespace Vendor
            {
                public partial class DialDesigner : ControlDesigner
                {
                    [DllImport("user32")]
                    private static extern int {|WFDA002:MessageBeep|}(int kind);

                    [LibraryImport("gauges")]
                    private static partial int {|WFDA002:Measure|}();

                    private static partial int Measure() => 0;
                }
            }
            """).RunAsync();
    }

    [Fact]
    public async Task WFDA002_ExternWithoutDllImport_AndLocalFunctions_AreReported()
    {
        await new DesignAssemblyTest("""
            namespace Vendor
            {
                public class DialDesigner : ControlDesigner
                {
                    // No attribute: the runtime is to supply it. Still no .NET code.
                    private static extern int {|WFDA002:Measure|}();

                    public override bool GetHitTest(System.Drawing.Point point)
                    {
                        return Beep() > Managed();

                        [DllImport("user32")]
                        static extern int {|WFDA002:Beep|}();

                        static int Managed() => 0;
                    }
                }
            }
            """).RunAsync();
    }

    [Fact]
    public async Task WFDA002_ManagedCode_IsNotReported()
    {
        await new DesignAssemblyTest("""
            namespace Vendor
            {
                public partial class DialDesigner : ControlDesigner
                {
                    private static partial int Measure();

                    private static partial int Measure() => Marshal.SizeOf<int>();

                    public override bool GetHitTest(System.Drawing.Point point) => Measure() > point.X;
                }
            }
            """).RunAsync();
    }

    // WFDA003

    [Fact]
    public async Task WFDA003_ATypeTheAssemblyDoesNotHave_IsReported()
    {
        // Named by the runtime assembly's control: there is no place in this assembly's source to point at.
        DesignAssemblyTest test = new(GoodDesignAssembly, references: [Runtime("Vendor.DailDesigner, TestProject", "Vendor.Missing, TestProject, Version=1.0.0.0")]);
        test.ExpectedDiagnostics.Add(DesignAssemblyTest.NoLocation(DesignAssemblyAnalyzer.NamedType, "Designer", "Vendor.Dial", "Vendor.DailDesigner", "a type this assembly does not have"));
        test.ExpectedDiagnostics.Add(DesignAssemblyTest.NoLocation(DesignAssemblyAnalyzer.NamedType, "Editor", "Vendor.Dial.Accent", "Vendor.Missing", "a type this assembly does not have"));
        await test.RunAsync();
    }

    [Fact]
    public async Task WFDA003_ATypeOfTheWrongBase_IsReported_AtTheType()
    {
        // A control's designer must be a ControlDesigner (the designer ignores a ComponentDesigner for it); an editor a PropertyEditor.
        await new DesignAssemblyTest("""
            namespace Vendor
            {
                public class {|WFDA003:DialDesigner|} : ComponentDesigner
                {
                }

                public class {|WFDA003:AccentEditor|}
                {
                }
            }
            """, references: [Runtime("Vendor.DialDesigner, TestProject")]).RunAsync();
    }

    [Fact]
    public async Task WFDA003_AttributesInTheDesignAssemblyItself_AreReported_AtTheAttribute()
    {
        await new DesignAssemblyTest("""
            namespace Vendor
            {
                [{|WFDA003:Designer("Vendor.Nowhere")|}]
                public class Meter : Control
                {
                    [{|WFDA003:Editor(typeof(string), typeof(PropertyEditor))|}]
                    public int Accent { get; set; }
                }

                [{|WFDA003:Designer(typeof(Meter))|}]
                public class Clock : Component
                {
                }
            }
            """).RunAsync();
    }

    [Fact]
    public async Task WFDA003_TypesThatExistAndDerive_AreNotReported()
    {
        // The runtime assembly names both by string; the design assembly's own control names them by type. A designer
        // named in another assembly (winforms-nt's controls name the stock ones) is not this assembly's.
        await new DesignAssemblyTest(GoodDesignAssembly + """

            namespace Vendor
            {
                [Designer(typeof(DialDesigner))]
                [Designer("System.Windows.Forms.Design.ControlDesigner, System.Design")]
                public class Meter : Button
                {
                    [Editor(typeof(AccentEditor), typeof(PropertyEditor))]
                    [Editor("Vendor.Elsewhere, Vendor.Other.Design", typeof(PropertyEditor))]
                    public int Accent { get; set; }
                }

                [Designer("Vendor.TimerDesigner")]
                public class Ticker : Component
                {
                }

                public class TimerDesigner : ComponentDesigner
                {
                }
            }
            """, references: [Runtime("Vendor.DialDesigner, TestProject")]).RunAsync();
    }

    [Fact]
    public async Task WFDA003_NestedAndGenericNames_AreLookedUp()
    {
        // Outer+Inner is a nested type's name; a generic type's arguments are in brackets, with commas of their own.
        MetadataReference runtime = DesignAssemblyTest.Compile("Vendor.Gauges", """
            namespace Vendor
            {
                [Designer("Vendor.Designers+DialDesigner, TestProject")]
                public class Dial : Control
                {
                    [Editor("Vendor.ListEditor`1[[System.Int32, System.Private.CoreLib, Version=10.0.0.0]], TestProject", "WinFormsNT.Design.PropertyEditor, WinFormsNT.Designer.Extensibility")]
                    public int Accent { get; set; }
                }

                [Designer("Vendor.Designers+Missing, TestProject")]
                public class Ruler : Control
                {
                    [Editor("Vendor.NoEditor`1[[System.Int32, System.Private.CoreLib]], TestProject, Version=1.0.0.0", "WinFormsNT.Design.PropertyEditor, WinFormsNT.Designer.Extensibility")]
                    public int Accent { get; set; }
                }
            }
            """);
        DesignAssemblyTest test = new("""
            namespace Vendor
            {
                public static class Designers
                {
                    public class DialDesigner : ControlDesigner
                    {
                    }
                }

                public class ListEditor<T> : PropertyEditor
                {
                    public override Control CreateEditor(PropertyEditorContext context) => new Control();
                }
            }
            """, references: [runtime]);
        test.ExpectedDiagnostics.Add(DesignAssemblyTest.NoLocation(DesignAssemblyAnalyzer.NamedType, "Designer", "Vendor.Ruler", "Vendor.Designers+Missing", "a type this assembly does not have"));
        test.ExpectedDiagnostics.Add(DesignAssemblyTest.NoLocation(DesignAssemblyAnalyzer.NamedType, "Editor", "Vendor.Ruler.Accent", "Vendor.NoEditor`1[[System.Int32, System.Private.CoreLib]]", "a type this assembly does not have"));
        await test.RunAsync();
    }

    [Fact]
    public void WFDA003_ATypeName_IsSplitAtTheCommaOutsideBrackets()
    {
        Assert.Equal(("Vendor.Dial", null), DesignAssemblyAnalyzer.SplitTypeName(" Vendor.Dial "));
        Assert.Equal(("Vendor.Dial", "Vendor.Design"), DesignAssemblyAnalyzer.SplitTypeName("Vendor.Dial, Vendor.Design"));
        Assert.Equal(("Vendor.Dial", "Vendor.Design"), DesignAssemblyAnalyzer.SplitTypeName("Vendor.Dial,Vendor.Design, Version=1.0.0.0, Culture=neutral"));
        Assert.Equal(("Vendor.A+B", "Vendor.Design"), DesignAssemblyAnalyzer.SplitTypeName("Vendor.A+B, Vendor.Design"));
        Assert.Equal(("Vendor.E`2[[System.Int32, System.Private.CoreLib],[System.String, System.Private.CoreLib]]", "Vendor.Design"),
            DesignAssemblyAnalyzer.SplitTypeName("Vendor.E`2[[System.Int32, System.Private.CoreLib],[System.String, System.Private.CoreLib]], Vendor.Design, Version=1.0.0.0"));
        Assert.Equal(("Vendor.E`1[[System.Int32, System.Private.CoreLib]]", null), DesignAssemblyAnalyzer.SplitTypeName("Vendor.E`1[[System.Int32, System.Private.CoreLib]]"));
    }

    [Fact]
    public async Task WFDA003_ATypeTheCompilerDoesNotKnow_IsTheCompilersError()
    {
        // typeof of a missing type is an error already; an attribute that names another assembly is not looked at,
        // also when that name is this assembly's with a typing error.
        await new DesignAssemblyTest("""
            namespace Vendor
            {
                [Designer(typeof({|CS0246:Missing|}))]
                [Designer("Vendor.Nowhere, TestProjekt")]
                public class Meter : Control
                {
                }
            }
            """).RunAsync();
    }

    // WFDA004

    [Fact]
    public async Task WFDA004_TypesTheDesignerCannotCreate_AreReported()
    {
        await new DesignAssemblyTest("""
            namespace Vendor
            {
                // Named by the control, and abstract.
                public abstract class {|WFDA004:DialDesigner|} : ControlDesigner
                {
                }

                // No constructor without parameters.
                public class {|WFDA004:AccentEditor|} : PropertyEditor
                {
                    public AccentEditor(int accent)
                    {
                    }

                    public override Control CreateEditor(PropertyEditorContext context) => new Control();
                }

                // Named by a control of this assembly, twice; its constructor is not public. Reported once.
                public class {|WFDA004:RulerDesigner|} : DialDesigner
                {
                    internal RulerDesigner()
                    {
                    }
                }

                [Designer(typeof(RulerDesigner))]
                public class Ruler : Control
                {
                }

                [Designer("Vendor.RulerDesigner")]
                public class Scale : Control
                {
                }

                // Named without type arguments: there is nothing to create.
                public class {|WFDA004:ListEditor|}<T> : PropertyEditor
                {
                    public override Control CreateEditor(PropertyEditorContext context) => new Control();
                }

                public class Tape : Control
                {
                    [Editor("Vendor.ListEditor`1", typeof(PropertyEditor))]
                    public int Accent { get; set; }
                }
            }
            """, references: [Runtime("Vendor.DialDesigner, TestProject")]).RunAsync();
    }

    [Fact]
    public async Task WFDA004_TypesTheDesignerCanCreate_AreNotReported()
    {
        // An abstract base of the vendor's own that no attribute names; a type that is not public with a public constructor;
        // an action list (the designer that returns it creates it); a designer no attribute names, which the vendor's
        // own code creates with what it likes.
        await new DesignAssemblyTest("""
            namespace Vendor
            {
                public abstract class GaugeDesigner : ControlDesigner
                {
                    protected GaugeDesigner(int kind)
                    {
                    }
                }

                internal sealed class DialDesigner : GaugeDesigner
                {
                    public DialDesigner()
                        : base(1)
                    {
                    }

                    public DialDesigner(int kind)
                        : base(kind)
                    {
                    }
                }

                public class AccentEditor : PropertyEditor
                {
                    public override Control CreateEditor(PropertyEditorContext context) => new Control();
                }

                public class DialActions : DesignerActionList
                {
                    public DialActions(IComponent component)
                        : base(component)
                    {
                    }

                    public override IReadOnlyList<DesignerActionItem> GetItems() => [];
                }

                public class PartDesigner : ComponentDesigner
                {
                    public PartDesigner(ControlDesigner owner)
                    {
                    }
                }
            }
            """, references: [Runtime("Vendor.DialDesigner, TestProject")]).RunAsync();
    }

    // WFDA005

    private const string LevelTwoDesigner = """
        namespace Vendor
        {
            public class DialDesigner : ControlDesigner
            {
                public override IReadOnlyList<{|#0:InputAdorner|}> {|#1:InputAdorners|} => [];

                public override IReadOnlyList<SnapLine> SnapLines => [new SnapLine(SnapLineType.Left, 0) { {|#2:Priority|} = {|#3:SnapLinePriority|}.High }];

                public override IReadOnlyList<{|#4:DropSlot|}> {|#5:GetDropSlots|}(IComponent dragged) => base.{|#6:GetDropSlots|}(dragged);

                public override void InitializeNewComponent(NewComponentValues values)
                {
                    values.Set("Value", {|#7:DesignerApi|}.Level);
                    values.{|#8:AddItem|}("Marks", 1);
                    {|#9:SetProperty|}("Value", 2);
                }

                /// <summary>As <see cref="InputAdorner"/> (a comment names what it likes).</summary>
                public override SelectionRules SelectionRules => SelectionRules.Moveable;
            }
        }
        """;

    private static DesignAssemblyTest LevelTwo(string? level) => new(LevelTwoDesigner, level);

    [Fact]
    public async Task WFDA005_MembersAboveTheTargetedLevel_AreReported()
    {
        DesignAssemblyTest test = LevelTwo("1");
        (int Location, string Name)[] expected =
        [
            (0, "InputAdorner"), (1, "ControlDesigner.InputAdorners"), (2, "SnapLine.Priority"), (3, "SnapLinePriority"), (4, "DropSlot"),
            (5, "ControlDesigner.GetDropSlots(IComponent)"), (6, "ControlDesigner.GetDropSlots(IComponent)"), (7, "DesignerApi"),
            (8, "NewComponentValues.AddItem(string, object)"), (9, "ComponentDesigner.SetProperty(string, object?)"),
        ];
        foreach ((int location, string name) in expected)
        {
            test.ExpectedDiagnostics.Add(new Microsoft.CodeAnalysis.Testing.DiagnosticResult(DesignAssemblyAnalyzer.AboveLevel).WithLocation(location).WithArguments(name, "2", "1"));
        }

        await test.RunAsync();
    }

    [Theory]
    [InlineData(null)] // not said: the level of the API referenced
    [InlineData("2")]
    [InlineData("3")] // a level this analyzer does not know yet
    [InlineData("")] // the property is not set (the compiler is given an empty value)
    [InlineData(" 2 ")]
    public async Task WFDA005_AtTheTargetedLevel_NothingIsReported(string? level)
    {
        await LevelTwo(level).RunAsync();
    }

    [Fact]
    public async Task WFDA005_LevelOneMembers_AreNotReported_AtLevelOne()
    {
        await new DesignAssemblyTest("""
            namespace Vendor
            {
                public class DialDesigner : ControlDesigner
                {
                    public override SelectionRules SelectionRules => SelectionRules.Moveable;

                    public override IReadOnlyList<SnapLine> SnapLines => [new SnapLine(SnapLineType.Baseline, Control.Height / 2)];

                    public override IReadOnlyList<DesignerActionList> ActionLists => [new DialActions(Control)];

                    public override void InitializeNewComponent(NewComponentValues values) => values.Set("Value", 50);
                }

                public class DialActions : DesignerActionList
                {
                    public DialActions(IComponent component)
                        : base(component)
                    {
                    }

                    public int Value
                    {
                        get => (int)GetProperty("TabIndex")!;
                        set => SetProperty("TabIndex", value);
                    }

                    public override IReadOnlyList<DesignerActionItem> GetItems() => [new DesignerActionPropertyItem(nameof(Value), "Value")];
                }
            }
            """, "1").RunAsync();
    }

    [Fact]
    public async Task WFDA005_VendorOverrides_Constructors_AndAliases_AreReported()
    {
        DesignAssemblyTest test = new("""
            using {|#0:Slot|} = WinFormsNT.Design.{|#1:DropSlot|};

            namespace Vendor
            {
                public class GaugeDesigner : ControlDesigner
                {
                    public override IReadOnlyList<{|#2:InputAdorner|}> {|#3:InputAdorners|} => [];
                }

                public class DialDesigner : GaugeDesigner
                {
                    // An override of the vendor's own override is the API's member still, and so is a use of it.
                    public override IReadOnlyList<{|#4:InputAdorner|}> {|#5:InputAdorners|} => base.{|#6:InputAdorners|};

                    public int Count(GaugeDesigner other) => other.{|#7:InputAdorners|}.Count;

                    // The constructor of level 2 of a type of level 1; the one of level 1 is fine.
                    public NewComponentValues Named() => new {|#8:NewComponentValues|}("dial", type => type.Name);

                    public NewComponentValues Plain() => new NewComponentValues("dial");

                    public NewComponentValues Short() => {|#9:new|}("dial", type => type.Name);

                    // A type of level 2 created without its name (the return type names it).
                    public {|#10:AdornerMenuItem|} Item() => {|#11:new|}("Item", null);
                }
            }
            """, "1");

        // The alias itself is the vendor's name: it is reported where the directive names the type.
        test.ExpectedDiagnostics.Add(Above(1, "DropSlot"));
        foreach (int location in (int[])[2, 4])
        {
            test.ExpectedDiagnostics.Add(Above(location, "InputAdorner"));
        }

        foreach (int location in (int[])[3, 5, 6, 7])
        {
            test.ExpectedDiagnostics.Add(Above(location, "ControlDesigner.InputAdorners"));
        }

        foreach (int location in (int[])[8, 9])
        {
            test.ExpectedDiagnostics.Add(Above(location, "NewComponentValues.NewComponentValues(string, Func<Type, string>)"));
        }

        test.ExpectedDiagnostics.Add(Above(10, "AdornerMenuItem"));
        test.ExpectedDiagnostics.Add(Above(11, "AdornerMenuItem"));
        await test.RunAsync();

        static Microsoft.CodeAnalysis.Testing.DiagnosticResult Above(int location, string name)
            => new Microsoft.CodeAnalysis.Testing.DiagnosticResult(DesignAssemblyAnalyzer.AboveLevel).WithLocation(location).WithArguments(name, "2", "1");
    }

    // WFDA006

    [Theory]
    [InlineData("02")]
    [InlineData("0")]
    [InlineData("two")]
    [InlineData("2.0")]
    [InlineData("-1")]
    [InlineData("v1")]
    [InlineData("99999999999")]
    public async Task WFDA006_AValueThatIsNoLevel_IsReported_Once(string level)
    {
        // The source uses level 2: with no level known WFDA005 says nothing, and this says why.
        DesignAssemblyTest test = LevelTwo(level);
        test.ExpectedDiagnostics.Add(DesignAssemblyTest.NoLocation(DesignAssemblyAnalyzer.NoLevel, level));
        await test.RunAsync();
    }

    [Fact]
    public void ALevel_IsWrittenAsItsFolderIs()
    {
        Assert.True(ApiLevels.TryParseLevel("1", out int level));
        Assert.Equal(1, level);
        Assert.True(ApiLevels.TryParseLevel("10", out level));
        Assert.Equal(10, level);
        Assert.True(ApiLevels.TryParseLevel("2147483647", out _));
        foreach (string text in (string[])["", "0", "02", "+2", "-2", " 2", "2 ", "2.0", "0x2", "2147483648", "٢"])
        {
            Assert.False(ApiLevels.TryParseLevel(text, out _), text);
        }
    }

    // The table of levels

    [Fact]
    public void TheLevels_NameWhatTheApiHas_AndTheHighestIsTheApis()
    {
        System.Reflection.Assembly api = typeof(WinFormsNT.Design.DesignerApi).Assembly;
        Assert.Equal(ApiLevels.Assembly, api.GetName().Name);

        // A new level of the API needs its names in the analyzer: this fails until they are there.
        Assert.Equal(ApiLevels.Highest, WinFormsNT.Design.DesignerApi.Level);
        Assert.Equal(ApiLevels.Highest, ApiLevels.Types.Values.Concat(ApiLevels.Members.Values).Max());
        Assert.All(ApiLevels.Types.Values.Concat(ApiLevels.Members.Values), level => Assert.InRange(level, 2, ApiLevels.Highest));

        foreach (string name in ApiLevels.Types.Keys)
        {
            Assert.True(api.GetType(ApiLevels.Namespace + "." + name) is { IsPublic: true }, $"{name} is not a public type of the API.");
        }

        foreach (string name in ApiLevels.Members.Keys)
        {
            Assert.False(ApiLevels.Types.ContainsKey(name.Split('.')[0]), $"{name}: its type is of a later level itself, its members are not listed.");
        }

        // The types of level 2 and later as the architecture tests list them (PublicApiTests): every type that is not of level 1.
        string[] levelOne =
        [
            "Adorner", "ComponentDesigner", "ControlDesigner", "DesignerActionHeaderItem", "DesignerActionItem", "DesignerActionList",
            "DesignerActionMethodItem", "DesignerActionPropertyItem", "DesignerActionTextItem", "DocumentDesigner", "NewComponentValues",
            "ParentControlDesigner", "PropertyEditor", "PropertyEditorContext", "PropertyEditorStyle", "SelectionRules", "SnapLine", "SnapLineType",
        ];
        Assert.Equal(api.GetExportedTypes().Select(t => t.Name).Except(levelOne).Order(StringComparer.Ordinal), ApiLevels.Types.Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>The API's members a design assembly can name (public and protected), as the table of levels writes them.</summary>
    private static IEnumerable<string> MemberKeys(Type type)
    {
        const System.Reflection.BindingFlags Declared = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;
        foreach (System.Reflection.MemberInfo member in type.GetMembers(Declared))
        {
            switch (member)
            {
                case System.Reflection.MethodBase method when Visible(method):
                    // Accessors are their property's or event's.
                    if (method is System.Reflection.ConstructorInfo || !(method.IsSpecialName && method.Name.Split('_')[0] is "get" or "set" or "add" or "remove"))
                    {
                        yield return $"{type.Name}.{method.Name}({string.Join(",", method.GetParameters().Select(p => TypeName(p.ParameterType)))})";
                    }

                    break;
                case System.Reflection.PropertyInfo property when property.GetAccessors(nonPublic: true).Any(Visible):
                    yield return $"{type.Name}.{property.Name}";
                    break;
                case System.Reflection.EventInfo @event when @event.AddMethod is { } add && Visible(add):
                    yield return $"{type.Name}.{@event.Name}";
                    break;
                case System.Reflection.FieldInfo field when !field.IsSpecialName && (field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly):
                    yield return $"{type.Name}.{field.Name}";
                    break;
            }
        }

        static bool Visible(System.Reflection.MethodBase method) => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly;

        static string TypeName(Type parameter)
            => parameter.IsByRef ? TypeName(parameter.GetElementType()!)
                : parameter.IsArray ? TypeName(parameter.GetElementType()!) + "[]"
                : parameter.Name.Split('`')[0];
    }

    /// <summary>
    ///  Every member of a type of level 1 is in the list of level 1 (Level1Members.txt, written once when level 2 was
    ///  declared) or in the analyzer's table of later levels: a member added to the API without either fails here, so
    ///  the analyzer cannot fall behind the API unnoticed. A member of the list is never moved to the table: what
    ///  level 1 had, it has. UPDATE_BASELINE=1 writes the list anew (for a member that was of level 1 all along).
    /// </summary>
    [Fact]
    public void EveryMemberOfALevelOneType_IsOfLevelOne_OrInTheTable()
    {
        System.Reflection.Assembly api = typeof(WinFormsNT.Design.DesignerApi).Assembly;
        string[] members = [.. api.GetExportedTypes().Where(t => !ApiLevels.Types.ContainsKey(t.Name)).SelectMany(MemberKeys).Distinct().Order(StringComparer.Ordinal)];
        static bool Listed(string key) => ApiLevels.Members.ContainsKey(key) || ApiLevels.Members.ContainsKey(key.Split('(')[0]);

        string path = Path.Combine(WinFormsNT.Designer.Tests.Shared.SampleProject.RepoRoot, "tests", "WinFormsNT.Designer.Extensibility.Analyzers.Tests", "Level1Members.txt");
        if (Environment.GetEnvironmentVariable("UPDATE_BASELINE") == "1")
        {
            File.WriteAllText(path, string.Join("\n", members.Where(m => !Listed(m))) + "\n");
        }

        HashSet<string> levelOne = [.. File.ReadAllLines(path).Where(line => line.Length > 0)];
        Assert.Empty(members.Where(m => !levelOne.Contains(m) && !Listed(m)).Select(m => m + " is in neither the list of level 1 nor the analyzer's table."));
        Assert.Empty(members.Where(m => levelOne.Contains(m) && Listed(m)).Select(m => m + " is in both."));
        Assert.Empty(levelOne.Except(members).Select(m => m + " is in the list of level 1 and not in the API."));

        // Every entry of the table names a member there is: one overload by its parameters, or a name.
        Assert.Empty(ApiLevels.Members.Keys.Where(key => !members.Any(m => m == key || m.Split('(')[0] == key)).Select(key => key + " is in the table and not in the API."));

        // The names the analyzer looks at are the table's.
        Assert.Contains("NewComponentValues", ApiLevels.Names);
        Assert.Contains("InputAdorners", ApiLevels.Names);
        Assert.Contains("SnapLinePriority", ApiLevels.Names);
        Assert.DoesNotContain(".ctor", ApiLevels.Names);
        Assert.DoesNotContain("SelectionRules", ApiLevels.Names);
    }
}
