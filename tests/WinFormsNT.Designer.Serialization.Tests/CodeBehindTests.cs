// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>renaming a component renames its uses in the code-behind, and nothing else.</summary>
public class CodeBehindTests
{
    private const string Code = """
        using System.Windows.Forms;

        namespace App
        {
            public partial class LoginForm : Form
            {
                public LoginForm()
                {
                    InitializeComponent();
                    okButton.Enabled = false;
                    this.okButton.Text = "OK";
                }

                private void okButton_Click(object sender, EventArgs e)
                {
                    var other = new Other();
                    other.okButton = null;
                    Focus(okButton);
                }

                private void Show(Button okButton)
                {
                    okButton.Visible = true;
                }
            }

            public class Other
            {
                public Button okButton;
            }
        }
        """;

    [Fact]
    public void RenameField_RenamesTheFieldsUses_AndNothingElse()
    {
        string renamed = CodeBehind.RenameField(Code, "LoginForm", "okButton", "signInButton");
        string expected = Code
            .Replace("        okButton.Enabled = false;", "        signInButton.Enabled = false;", StringComparison.Ordinal)
            .Replace("this.okButton.Text", "this.signInButton.Text", StringComparison.Ordinal)
            .Replace("Focus(okButton);", "Focus(signInButton);", StringComparison.Ordinal);
        Assert.Equal(expected, renamed);
        // Kept: the handler's name, another object's member, a parameter of that name, another class's field.
        Assert.Contains("private void okButton_Click", renamed, StringComparison.Ordinal);
        Assert.Contains("other.okButton = null;", renamed, StringComparison.Ordinal);
        Assert.Contains("okButton.Visible = true;", renamed, StringComparison.Ordinal);
        Assert.Contains("public Button okButton;", renamed, StringComparison.Ordinal);
    }

    /// <summary>
    ///  (R3): what names the field and what does not. Not the field: a named argument, an object
    ///  initializer's member, another object's member (also after <c>?.</c>), a type of that name, a lambda's parameter
    ///  and what its body names, a local of an inner block (in that block only), a nested class's member. The field:
    ///  <c>this.</c> and <c>base.</c> uses, the bare name outside those scopes, also inside a lambda of a method.
    /// </summary>
    private const string Tricky = """
        using System;
        using System.Windows.Forms;

        namespace App
        {
            public partial class LoginForm : Form
            {
                private void Uses(Other other)
                {
                    Configure(okButton: 1);
                    var made = new Other { okButton = null };
                    other?.okButton?.Focus();
                    object boxed = (okButton)null ?? typeof(okButton);
                    Action<Button> each = okButton => okButton.Focus();
                    Action later = () => okButton.Focus();
                    if (other != null)
                    {
                        Button okButton = null;
                        okButton.Focus();
                    }
                    okButton.Select();
                    base.okButton.Hide();
                    this.okButton.Show();
                }

                private void Configure(int okButton) => Console.WriteLine(okButton);

                private sealed class Inner
                {
                    private Button okButton;

                    private void Run() => okButton.Focus();
                }
            }

            public class Other
            {
                public Button okButton;
            }
        }
        """;

    [Fact]
    public void FieldUses_AreNotMisledByOtherNames()
        => Assert.Equal([15, 21, 22, 23], CodeBehind.FieldUses(Tricky, "LoginForm", "okButton"));

    [Fact]
    public void RenameField_LeavesOtherNamesAlone()
    {
        string renamed = CodeBehind.RenameField(Tricky, "LoginForm", "okButton", "signInButton");
        string expected = Tricky
            .Replace("Action later = () => okButton.Focus();", "Action later = () => signInButton.Focus();", StringComparison.Ordinal)
            .Replace("            okButton.Select();", "            signInButton.Select();", StringComparison.Ordinal)
            .Replace("base.okButton.Hide();", "base.signInButton.Hide();", StringComparison.Ordinal)
            .Replace("this.okButton.Show();", "this.signInButton.Show();", StringComparison.Ordinal);
        Assert.Equal(expected, renamed);
    }

    /// <summary>the lines where the class uses a component's field (what keeps it a field), found as the rename finds them.</summary>
    [Fact]
    public void FieldUses_AreTheLinesOfTheFieldsUses()
    {
        Assert.Equal([10, 11, 18], CodeBehind.FieldUses(Code, "LoginForm", "okButton"));
        Assert.Empty(CodeBehind.FieldUses(Code, "LoginForm", "cancelButton"));
        Assert.Empty(CodeBehind.FieldUses(Code, "Other", "okButton"));

        // A method left out (InitializeComponent, for the designer file itself).
        Assert.Equal([10, 11], CodeBehind.FieldUses(Code, "LoginForm", "okButton", exceptMethod: "okButton_Click"));
    }
}
