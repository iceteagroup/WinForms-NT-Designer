// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Reflection;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Serialization.Tests;

#pragma warning disable CA1051, CA1823, CS0414, IDE0044, IDE0051, IDE0052, IDE1006, SA1401 // A base form as users write them: fields of every accessibility.

/// <summary>A base form whose fields are the cases of D-146 (this assembly stands for the base's).</summary>
public class EdgeBaseForm : Form
{
    private Label titleLabel = new() { Text = "Base title" };
    internal Button internalButton = new();
    private protected Button familyButton = new();
    protected internal Button sharedButton = new();
    protected Button okButton = new();
    protected Button OKBUTTON = new();
    protected Panel edgeForm = new();

    public EdgeBaseForm()
    {
        Controls.AddRange([titleLabel, internalButton, familyButton, sharedButton, okButton, OKBUTTON, edgeForm, AutoPanel]);
    }

    /// <summary>Kept in a field only the compiler can name.</summary>
    protected Panel AutoPanel { get; } = new();
}

/// <summary>
///  A base form whose values are the cases of D-341: a label that takes its font and colors from the form, one whose
///  font the base makes anew for every instance, a picture whose image is another object on every instance, and a
///  label the base hides.
/// </summary>
public class ValuesBaseForm : Form
{
    protected Label ambientLabel = new() { Text = "Ambient" };
    protected Label fontLabel = new() { Text = "Font", Font = new System.Drawing.Font("Segoe UI", 12F, System.Drawing.FontStyle.Bold) };
    protected PictureBox picture = new() { Image = new System.Drawing.Bitmap(4, 4) };
    protected Label hiddenLabel = new() { Text = "Hidden", Visible = false };
    protected Label autoLabel = new() { Text = "A label as wide as its text", AutoSize = true };

    public ValuesBaseForm()
    {
        Controls.AddRange([ambientLabel, fontLabel, picture, hiddenLabel, autoLabel]);
    }
}

/// <summary>A base form of 300 x 200 with a button anchored to its bottom right and a panel anchored to its four sides.</summary>
public class AnchoredBaseForm : Form
{
    protected Button cornerButton = new() { Location = new System.Drawing.Point(210, 160), Size = new System.Drawing.Size(80, 30) };
    protected Panel fillPanel = new() { Location = new System.Drawing.Point(10, 10), Size = new System.Drawing.Size(280, 140) };

    public AnchoredBaseForm()
    {
        SuspendLayout();
        ClientSize = new System.Drawing.Size(300, 200);
        cornerButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        fillPanel.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        Controls.AddRange([cornerButton, fillPanel]);
        ResumeLayout(false);
    }
}

#pragma warning restore CA1051, CA1823, CS0414, IDE0044, IDE0051, IDE0052, IDE1006, SA1401

/// <summary>The fields of a base class that become inherited components, and their levels.</summary>
[Collection(CorpusCollection.Name)]
public sealed class InheritedFieldTests
{
    private const string Empty = """
        namespace EdgeApp
        {
            partial class EdgeForm : WinFormsNT.Designer.Serialization.Tests.EdgeBaseForm
            {
                private void InitializeComponent()
                {
                    this.SuspendLayout();
                    this.Name = "EdgeForm";
                    this.ResumeLayout(false);
                }
            }
        }

        """;

    private static Task LoadAsync(string text, IEnumerable<Assembly> assemblies, Action<LoadedDesign> check) => Corpus.Ui.InvokeAsync(() =>
    {
        LoadedDesign design = DesignerLoader.Load(new DesignerSource(text), assemblies);
        try
        {
            check(design);
        }
        finally
        {
            design.Container.Dispose();
        }
    });

    private static InheritanceLevel Level(LoadedDesign design, string name) => design.InheritanceOf(design.Find(name) ?? throw new InvalidOperationException($"{name} is not a component."));

    /// <summary>
    ///  A backing field has no name code can use, and a name that differs only by case from the class's or another
    ///  field's cannot be sited beside it: each is left out, and the form loads.
    /// </summary>
    [Fact]
    public Task FieldsWithoutAUsableName_AreNotComponents() => LoadAsync(Empty, [typeof(EdgeBaseForm).Assembly], design =>
    {
        string[] names = [.. design.Inheritance.Keys.Select(c => c.Site!.Name!).Order(StringComparer.Ordinal)];
        Assert.Equal(["familyButton", "internalButton", "okButton", "sharedButton", "titleLabel"], names);
        Assert.Same(design.Root, design.Find("EdgeForm"));
        Assert.Empty(design.Diagnostics);
    });

    /// <summary>Internal and private protected fields are the designed class's to change only in the base's own assembly.</summary>
    [Fact]
    public async Task InternalFields_AreReadOnlyFromAnotherAssembly()
    {
        await LoadAsync(Empty, [typeof(EdgeBaseForm).Assembly], design =>
        {
            Assert.Equal(InheritanceLevel.Inherited, Level(design, "internalButton"));
            Assert.Equal(InheritanceLevel.Inherited, Level(design, "familyButton"));
            Assert.Equal(InheritanceLevel.Inherited, Level(design, "sharedButton"));
            Assert.Equal(InheritanceLevel.InheritedReadOnly, Level(design, "titleLabel"));
        });

        // The project is another assembly (the first one given, while the designed class is not built).
        await LoadAsync(Empty, [typeof(DesignerLoader).Assembly, typeof(EdgeBaseForm).Assembly], design =>
        {
            Assert.Equal(InheritanceLevel.InheritedReadOnly, Level(design, "internalButton"));
            Assert.Equal(InheritanceLevel.InheritedReadOnly, Level(design, "familyButton"));
            Assert.Equal(InheritanceLevel.Inherited, Level(design, "sharedButton"));
            Assert.Equal(InheritanceLevel.Inherited, Level(design, "okButton"));
            Assert.Equal(InheritanceLevel.InheritedReadOnly, Level(design, "titleLabel"));
        });
    }

    private const string Values = """
        namespace EdgeApp
        {
            partial class ValuesForm : WinFormsNT.Designer.Serialization.Tests.ValuesBaseForm
            {
                private void InitializeComponent()
                {
                    this.SuspendLayout();
                    this.hiddenLabel.Enabled = false;
                    this.BackColor = System.Drawing.Color.Beige;
                    this.Font = new System.Drawing.Font("Segoe UI", 11F);
                    this.Name = "ValuesForm";
                    this.ResumeLayout(false);
                }
            }
        }

        """;

    private static PropertyDescriptor Property(object owner, string name) => TypeDescriptor.GetProperties(owner)[name]!;

    private static string Sized(string body) => """
        namespace EdgeApp
        {
            partial class SizedForm : WinFormsNT.Designer.Serialization.Tests.AnchoredBaseForm
            {
                private void InitializeComponent()
                {
        BODY
                }
            }
        }

        """.Replace("BODY", string.Join("\n", body.Split('\n').Select(l => "            " + l.Trim())), StringComparison.Ordinal);

    /// <summary>
    ///  the base's bounds of an anchored control are read from a base instance that got this file's size the way
    ///  this file gives it. Set outside SuspendLayout and ResumeLayout, the size moves the control the base anchors to
    ///  the bottom right, and where it then is is the base's place; set between them, as the designer writes it, the
    ///  control is where the two calls leave it, and that is the base's place.
    /// </summary>
    [Theory]
    [InlineData("this.ClientSize = new System.Drawing.Size(400, 300);\nthis.Name = \"SizedForm\";")]
    [InlineData("this.SuspendLayout();\nthis.ClientSize = new System.Drawing.Size(400, 300);\nthis.Name = \"SizedForm\";\nthis.ResumeLayout(false);\nthis.PerformLayout();")]
    [InlineData("this.SuspendLayout();\nthis.ClientSize = new System.Drawing.Size(400, 300);\nthis.Name = \"SizedForm\";\nthis.ResumeLayout(true);")]
    public Task AnAnchoredControl_HasItsBaseBoundsAtThisFormsSize(string body) => LoadAsync(Sized(body), [typeof(AnchoredBaseForm).Assembly], design =>
    {
        Assert.Empty(design.Diagnostics);
        Assert.Equal(new System.Drawing.Size(400, 300), ((Form)design.Root).ClientSize);
        Button corner = (Button)design.Find("cornerButton")!;
        Panel fill = (Panel)design.Find("fillPanel")!;
        Assert.True(design.IsDefaultValue(corner, Property(corner, "Location")), $"cornerButton is at {corner.Location}.");
        Assert.True(design.IsBaseValue(corner, "Location", corner.Location));
        Assert.True(design.IsDefaultValue(fill, Property(fill, "Size")), $"fillPanel is {fill.Size}.");
        Assert.False(design.IsBaseValue(corner, "Location", corner.Location + new System.Drawing.Size(8, 0)));
    });

    /// <summary>outside the layout calls the size moves the anchored control, and the base's place moves with it.</summary>
    [Fact]
    public Task AnAnchoredControl_FollowsASizeSetOutsideTheLayoutCalls() => LoadAsync(Sized("this.ClientSize = new System.Drawing.Size(400, 300);\nthis.Name = \"SizedForm\";"), [typeof(AnchoredBaseForm).Assembly], design =>
    {
        Button corner = (Button)design.Find("cornerButton")!;
        Assert.Equal(new System.Drawing.Point(310, 260), corner.Location);
        Assert.True(design.IsBaseValue(corner, "Location", new System.Drawing.Point(310, 260)));
        Assert.False(design.IsBaseValue(corner, "Location", new System.Drawing.Point(210, 160)));
        Assert.Equal(new System.Drawing.Size(380, 240), ((Panel)design.Find("fillPanel")!).Size);
    });

    /// <summary>
    ///  a font and a color an inherited control takes from the form are the base's although this form has
    ///  others than the base's (neither side serializes them), and are not written; one given to the control is.
    /// </summary>
    [Fact]
    public Task AnAmbientValue_IsTheBases() => LoadAsync(Values, [typeof(ValuesBaseForm).Assembly], design =>
    {
        Label ambient = (Label)design.Find("ambientLabel")!;
        Assert.Equal(11F, ambient.Font.Size);
        Assert.Equal(System.Drawing.Color.Beige, ambient.BackColor);
        foreach (string name in new[] { "Font", "BackColor", "ForeColor" })
        {
            Assert.True(design.IsDefaultValue(ambient, Property(ambient, name)), name);
            Assert.Null(design.ValueCode(ambient, Property(ambient, name), Property(ambient, name).GetValue(ambient)));
        }

        // A value that is not the control's now is not judged by what the control would serialize.
        Assert.Equal("System.Drawing.Color.Red", design.ValueCode(ambient, Property(ambient, "BackColor"), System.Drawing.Color.Red));
        ambient.Font = new System.Drawing.Font("Segoe UI", 14F);
        Assert.False(design.IsDefaultValue(ambient, Property(ambient, "Font")));
        Assert.Equal("new System.Drawing.Font(\"Segoe UI\", 14F)", design.ValueCode(ambient, Property(ambient, "Font"), ambient.Font));
        Assert.Empty(design.Diagnostics);
    });

    /// <summary>
    ///  B1 of a value given to the control itself is the control's, also when it equals what the
    ///  base's control takes from its form. The base form is of the default color; this form is beige. The label made
    ///  of the default color keeps it here, so it is written and is no default; so for the fore color and the font.
    /// </summary>
    [Fact]
    public Task AValueGivenToTheControl_IsItsOwn_AlsoWhenItEqualsTheBasesAmbientOne() => LoadAsync(Values, [typeof(ValuesBaseForm).Assembly], design =>
    {
        Label ambient = (Label)design.Find("ambientLabel")!;
        using Form plain = new();
        Assert.NotEqual(plain.BackColor, ambient.BackColor);
        ambient.BackColor = plain.BackColor;
        Assert.False(design.IsDefaultValue(ambient, Property(ambient, "BackColor")));
        Assert.NotNull(design.ValueCode(ambient, Property(ambient, "BackColor"), ambient.BackColor));
        Assert.False(design.IsBaseValue(ambient, "BackColor", ambient.BackColor));

        ambient.ForeColor = plain.ForeColor;
        Assert.False(design.IsDefaultValue(ambient, Property(ambient, "ForeColor")));
        Assert.NotNull(design.ValueCode(ambient, Property(ambient, "ForeColor"), ambient.ForeColor));

        // The font the label takes from this form (which the base's instance was given too), given to it.
        System.Drawing.Font shown = ambient.Font;
        Assert.True(design.IsDefaultValue(ambient, Property(ambient, "Font")));
        // A copy of the font shown (its family, not its name: where Segoe UI is not installed the name is winforms-nt's
        // stand-in, Selawik, which a font could also ask for itself).
        ambient.Font = new System.Drawing.Font(shown, shown.Style);
        Assert.False(design.IsDefaultValue(ambient, Property(ambient, "Font")));
        Assert.Equal("new System.Drawing.Font(\"Segoe UI\", 11F)", design.ValueCode(ambient, Property(ambient, "Font"), ambient.Font));

        // Taken back, it is the form's again, and the base's.
        ambient.ResetBackColor();
        Assert.True(design.IsDefaultValue(ambient, Property(ambient, "BackColor")));
    });

    /// <summary>
    ///  R3 of the base's instance is given this form's font (and padding and scale mode) with its
    ///  size, so what follows from them on an inherited control (the size of a label as wide as its text) is the
    ///  base's and not a change of this form's.
    /// </summary>
    [Fact]
    public Task TheBasesInstance_HasThisFormsFont() => LoadAsync(Values, [typeof(ValuesBaseForm).Assembly], design =>
    {
        Label auto = (Label)design.Find("autoLabel")!;
        using ValuesBaseForm plain = new();
        Label plainAuto = plain.Controls.OfType<Label>().Single(l => l.AutoSize);
        Assert.Equal(11F, auto.Font.Size);
        Assert.NotEqual(plainAuto.Size, auto.Size);
        Assert.True(design.IsDefaultValue(auto, Property(auto, "Size")), $"autoLabel is {auto.Size}, the base's at its own font {plainAuto.Size}.");
        Assert.True(design.IsBaseValue(auto, "Size", auto.Size));
        Assert.False(design.IsBaseValue(auto, "Size", plainAuto.Size));
    });

    /// <summary>N5 of the review: the designed class's field hides a base's field of the same name whatever the base's access.</summary>
    [Fact]
    public Task AFieldHidingAProtectedBaseField_IsTheFormsOwn()
    {
        string text = Empty
            .Replace("            this.SuspendLayout();\n", "            this.okButton = new System.Windows.Forms.Button();\n            this.SuspendLayout();\n            this.okButton.Name = \"okButton\";\n            this.okButton.Text = \"Derived\";\n            this.Controls.Add(this.okButton);\n", StringComparison.Ordinal)
            .Replace("        private void InitializeComponent()", "        private new System.Windows.Forms.Button okButton;\n\n        private void InitializeComponent()", StringComparison.Ordinal);
        Assert.Contains("this.okButton.Text = \"Derived\";", text.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        return LoadAsync(text, [typeof(EdgeBaseForm).Assembly], design =>
        {
            Assert.DoesNotContain(design.Diagnostics, d => d.Severity != DiagnosticSeverity.Info);
            Button ok = Assert.IsType<Button>(design.Find("okButton"));
            Assert.Equal("Derived", ok.Text);
            Assert.Equal(InheritanceLevel.NotInherited, design.InheritanceOf(ok));
            Assert.DoesNotContain(design.Inheritance.Keys, c => c.Site?.Name == "okButton");
        });
    }

    /// <summary>
    ///  a font the base makes for each instance is the base's (the same code), also when made once more; an
    ///  image is the base's as long as the control holds the object the base's constructor gave it.
    /// </summary>
    [Fact]
    public Task AReferenceValue_IsTheBases_WhenItIsTheSameCodeOrTheSameObject() => LoadAsync(Values, [typeof(ValuesBaseForm).Assembly], design =>
    {
        Label font = (Label)design.Find("fontLabel")!;
        Assert.True(design.IsDefaultValue(font, Property(font, "Font")));
        Assert.Null(design.ValueCode(font, Property(font, "Font"), new System.Drawing.Font("Segoe UI", 12F, System.Drawing.FontStyle.Bold)));
        Assert.NotNull(design.ValueCode(font, Property(font, "Font"), new System.Drawing.Font("Segoe UI", 12F)));

        PictureBox picture = (PictureBox)design.Find("picture")!;
        Assert.NotNull(picture.Image);
        Assert.True(design.IsDefaultValue(picture, Property(picture, "Image")));
        Assert.True(design.IsBaseValue(picture, "Image", picture.Image));
        Assert.False(design.IsBaseValue(picture, "Image", new System.Drawing.Bitmap(4, 4)));
        Assert.False(design.IsBaseValue(picture, "Image", null));
        picture.Image = new System.Drawing.Bitmap(4, 4);
        Assert.False(design.IsDefaultValue(picture, Property(picture, "Image")));

        // Two components are never the same by their code.
        Assert.False(design.IsBaseValue(font, "ContextMenuStrip", new ContextMenuStrip()));
    });

    /// <summary>
    ///  Visible and Enabled of an inherited control are read through the shadow: the base hides
    ///  hiddenLabel, so hidden needs no statement and shown does; a statement outside a section is kept in the
    ///  shadow and leaves the control enabled on the surface.
    /// </summary>
    [Fact]
    public Task VisibleAndEnabled_AreComparedThroughTheShadow() => LoadAsync(Values, [typeof(ValuesBaseForm).Assembly], design =>
    {
        Label hidden = (Label)design.Find("hiddenLabel")!;
        Label ambient = (Label)design.Find("ambientLabel")!;
        Assert.Equal(false, design.UnsetShadowedValue(hidden, Property(hidden, "Visible")));
        Assert.Null(design.ShadowedValueCode(hidden, Property(hidden, "Visible"), false));
        Assert.Equal("true", design.ShadowedValueCode(hidden, Property(hidden, "Visible"), true));
        Assert.Equal(true, design.UnsetShadowedValue(ambient, Property(ambient, "Visible")));
        Assert.Null(design.ShadowedValueCode(ambient, Property(ambient, "Visible"), true));

        Assert.Equal(false, design.Shadowed[("hiddenLabel", "Enabled")]);
        Assert.True(hidden.Enabled);
        Assert.Contains(design.Code.Statements, s => s is { Kind: StatementKind.Assign, Component: "hiddenLabel", Member: "Enabled", Block: null });
        Assert.Null(design.ShadowedValueCode(hidden, Property(hidden, "Enabled"), true));
    });

    /// <summary>The designed class's own field of a base's private field's name is its component; the base's is no longer one.</summary>
    [Fact]
    public Task AFieldHidingAPrivateBaseField_IsTheFormsOwn()
    {
        string text = Empty
            .Replace("            this.SuspendLayout();\n", "            this.titleLabel = new System.Windows.Forms.Label();\n            this.SuspendLayout();\n            this.titleLabel.Name = \"titleLabel\";\n            this.titleLabel.Text = \"Derived\";\n            this.Controls.Add(this.titleLabel);\n", StringComparison.Ordinal)
            .Replace("        private void InitializeComponent()", "        private System.Windows.Forms.Label titleLabel;\n\n        private void InitializeComponent()", StringComparison.Ordinal);
        Assert.Contains("this.titleLabel.Text = \"Derived\";", text.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        return LoadAsync(text, [typeof(EdgeBaseForm).Assembly], design =>
        {
            Assert.DoesNotContain(design.Diagnostics, d => d.Severity != DiagnosticSeverity.Info);
            Label title = Assert.IsType<Label>(design.Find("titleLabel"));
            Assert.Equal("Derived", title.Text);
            Assert.Equal(InheritanceLevel.NotInherited, design.InheritanceOf(title));
            Assert.DoesNotContain(design.Inheritance.Keys, c => c is Label);
            Assert.Single(design.Container.Components.Cast<IComponent>(), c => c is Label);
        });
    }
}
