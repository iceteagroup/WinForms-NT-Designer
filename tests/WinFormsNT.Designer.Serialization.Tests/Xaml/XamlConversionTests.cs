// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization.Xaml;

namespace WinFormsNT.Designer.Serialization.Tests.Xaml;

/// <summary>Every form of the corpus as XAML: the same form as its code, both ways.</summary>
[Collection(CorpusCollection.Name)]
public sealed class XamlConversionTests(Corpus corpus)
{
    /// <summary>The number of statements that stay code after the Load call, for the forms that have any.</summary>
    private static readonly Dictionary<string, int> s_leftOver = new()
    {
        // A loop and a call of the form's own method.
        ["HandEditedForm"] = 2,
        // imageList1.Images.Add("red.png", ...): the images have keys.
        ["ImageIndexForm"] = 2,
        // The text beside its binding.
        ["SettingsBoundForm"] = 1,
        // A C# 14 extension property.
        ["StyledForm"] = 1,
    };

    [Theory]
    [MemberData(nameof(Corpus.FormData), MemberType = typeof(Corpus))]
    public Task FromCode_SameForm(string form) => corpus.LoadAsync(Corpus.Source(form), before =>
    {
        DesignerSource source = Corpus.Source(form);
        (string baseText, string xaml, IReadOnlyList<(string Statement, string Reason)> leftOver) = XamlDesign.FromCode(source, corpus.Assemblies);
        XamlDesign design = XamlDesign.Project(source with { DesignerText = baseText }, xaml, corpus.Assemblies);
        Assert.Empty(design.Problems);
        LoadedDesign after = DesignerLoader.Load(source with { DesignerText = design.ToCode() }, corpus.Assemblies);
        try
        {
            Assert.Empty(DesignComparison.FormDifferences(before, after));
        }
        finally
        {
            after.Container.Dispose();
        }

        Assert.Equal(s_leftOver.GetValueOrDefault(form), leftOver.Count);
    });
}
