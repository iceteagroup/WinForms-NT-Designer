// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using WinFormsNT.Designer.Serialization.VisualBasic;

namespace WinFormsNT.Designer.Serialization.Tests.VisualBasic;

/// <summary>
///  Every corpus form written in VB, as Visual Studio writes it: it compiles, its projection loads the same
///  design as the C# form, and the projection given back unchanged writes the file unchanged.
/// </summary>
[Collection(CorpusCollection.Name)]
public sealed class VbRoundTripTests(Corpus corpus)
{
    /// <summary>
    ///  The corpus's forms that are VB forms too. HandEditedForm is left out: its hand-written loop is C# no VB form has
    ///  (VbForms's HandEditedForm is the VB one, <see cref="VbFormsTests"/>).
    /// </summary>
    public static TheoryData<string> Forms() => [.. Corpus.Forms.Where(f => f != "HandEditedForm")];

    /// <summary>StyledForm sets a C# 14 extension property, which VB code cannot name: it loads, but does not compile as VB.</summary>
    public static TheoryData<string> CompiledForms() => [.. Corpus.Forms.Where(f => f is not ("HandEditedForm" or "StyledForm"))];

    [Theory]
    [MemberData(nameof(CompiledForms))]
    public void TheVbForm_Compiles(string form)
    {
        VbForm vb = VbForm.FromCorpus(form);
        IReadOnlyList<string> errors = VbForm.CompileErrors(corpus.Assemblies, vb.DesignerText, vb.CodeText);
        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void TheProjection_GivenBackUnchanged_WritesTheFileUnchanged(string form)
    {
        VbForm vb = VbForm.FromCorpus(form);
        VisualBasicDesign design = vb.Project();
        VisualBasicEdit edit = design.Apply(design.Shadow);
        Assert.Equal(vb.DesignerText, edit.Text);
        Assert.Empty(edit.Parts);

        // A copy of the shadow (another string, the same text) too, and the file projects again to the same shadow.
        Assert.Equal(vb.DesignerText, design.Apply(new string(design.Shadow.AsSpan())).Text);
        Assert.Equal(design.Shadow, VisualBasicDesign.Parse(edit.Text, vb.RootNamespace, [vb.CodeText]).Shadow);
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task TheProjection_LoadsTheSameDesign(string form)
    {
        VbForm vb = VbForm.FromCorpus(form);
        VisualBasicDesign design = vb.Project();
        string expected = "", actual = "";
        await corpus.LoadAsync(vb.CSharpSource(), d => expected = VbForm.Dump(d));
        await corpus.LoadAsync(vb.Source(design), d => actual = VbForm.Dump(d));
        if (Environment.GetEnvironmentVariable("VB_DUMP") is { } dump) { File.WriteAllText(Path.Combine(dump, form + ".cs.txt"), expected); File.WriteAllText(Path.Combine(dump, form + ".vb.txt"), actual); File.WriteAllText(Path.Combine(dump, form + ".shadow.cs"), design.Shadow); }
        Assert.Equal(expected, actual);
    }
}
