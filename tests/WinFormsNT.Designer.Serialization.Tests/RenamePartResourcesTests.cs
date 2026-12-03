// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>
///  A rename of a Localizable form's container renames its parts' entries too: the panels' own
///  <c>ApplyResources</c> keys and the <c>&gt;&gt;child.Parent</c> values that name a panel.
/// </summary>
public sealed class RenamePartResourcesTests
{
    private const string Code = """
        namespace Sample
        {
            partial class Form1
            {
                private System.Windows.Forms.SplitContainer splitContainer1;

                private void InitializeComponent()
                {
                    System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(Form1));
                    this.splitContainer1 = new System.Windows.Forms.SplitContainer();
                    resources.ApplyResources(this.splitContainer1, "splitContainer1");
                    resources.ApplyResources(this.splitContainer1.Panel1, "splitContainer1.Panel1");
                    this.splitContainer1.Name = "splitContainer1";
                    this.Controls.Add(this.splitContainer1);
                }
            }
        }
        """;

    [Fact]
    public void APartsApplyResourcesKey_FollowsTheRename()
    {
        DesignerCodeEditor editor = new(Code);
        editor.RenameComponent("splitContainer1", "split");
        Assert.Contains("resources.ApplyResources(this.split.Panel1, \"split.Panel1\");", editor.Text, StringComparison.Ordinal);
        Assert.Contains("resources.ApplyResources(this.split, \"split\");", editor.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void AChildsParent_ThatIsAPart_FollowsTheRename()
    {
        string resx = ResxMetadata.NewResx("\n");
        resx = ResxData.SetValue(resx, "splitContainer1.Panel1.BackColor", null, "Red");
        resx = ResxData.SetValue(resx, ">>button1.Parent", null, "splitContainer1.Panel1");
        resx = ResxData.SetValue(resx, ">>button10.Parent", null, "splitContainer10");
        string renamed = ResxData.RenameComponent(resx, ["splitContainer1"], "splitContainer1", "split");
        Assert.Equal("Red", ResxData.GetValue(renamed, "split.Panel1.BackColor"));
        Assert.Equal("split.Panel1", ResxData.GetValue(renamed, ">>button1.Parent"));
        Assert.Equal("splitContainer10", ResxData.GetValue(renamed, ">>button10.Parent"));
    }
}
