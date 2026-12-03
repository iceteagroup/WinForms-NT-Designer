// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>
///  a rename reaches the other files of the designed class. The class is in three
///  files (the designer file, the code-behind and a third one); the third file's text after the rename is a golden
///  file in Golden/ (<c>UPDATE_GOLDEN=1</c> writes it, for review).
/// </summary>
public class ClassPartTests
{
    private const string Designer = """
        namespace App.Forms
        {
            partial class LoginForm
            {
                private void InitializeComponent()
                {
                    this.okButton = new System.Windows.Forms.Button();
                }

                private System.Windows.Forms.Button okButton;
            }
        }
        """;

    /// <summary>
    ///  The third file: a part of the class in two declarations, a class of another name that has a member of the
    ///  field's name, and a class of the form's name that is not partial, in another namespace.
    /// </summary>
    private const string Part = """
        using System;
        using System.Windows.Forms;

        namespace App.Forms
        {
            public partial class LoginForm
            {
                // okButton is enabled once the name is typed.
                private void Validate(string name)
                {
                    okButton.Enabled = name.Length > 0;
                    this.okButton.Text = "okButton";
                    var helper = new Helper();
                    helper.okButton = okButton;
                }

                private void Shadow(Button okButton)
                {
                    okButton.Visible = true;
                }
            }

            partial class LoginForm
            {
                private bool Ready => okButton.Enabled;

                private sealed class Inner
                {
                    private readonly Button okButton = new Button();

                    public void Press() => okButton.PerformClick();
                }
            }

            public class Helper
            {
                public Button okButton;

                public void Hide() => okButton.Hide();
            }
        }

        namespace App.Other
        {
            public class LoginForm
            {
                private Button okButton = new Button();

                public void Show() => okButton.Show();
            }

            public partial class Unrelated
            {
                private partial class LoginForm
                {
                    private Button okButton;

                    private void Reset() => okButton = null;
                }
            }
        }
        """;

    private static string Scope(string designer)
        => CodeBehind.Scope(CSharpSyntaxTree.ParseText(designer).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().First());

    [Fact]
    public void Scope_IsTheNamespacesAndTheTypesAroundTheClass()
    {
        Assert.Equal("App.Forms", Scope(Designer));
        Assert.Equal("", Scope("partial class LoginForm { }"));
        Assert.Equal("App.Forms", Scope("namespace App { namespace Forms { partial class LoginForm { } } }"));
        Assert.Equal("App.Forms", Scope("namespace App.Forms;\npartial class LoginForm { }"));
        Assert.Equal("App+Outer", CodeBehind.Scope(CSharpSyntaxTree.ParseText("namespace App { partial class Outer { partial class LoginForm { } } }").GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Last()));
    }

    [Fact]
    public void DeclaresPart_TakesAPartialClassOfTheSameNameAndPlace_Only()
    {
        Assert.True(CodeBehind.DeclaresPart(Part, "LoginForm", "App.Forms"));
        Assert.True(CodeBehind.DeclaresPart("namespace App.Forms;\npartial class LoginForm { }", "LoginForm", "App.Forms"));
        Assert.True(CodeBehind.DeclaresPart("namespace App { namespace Forms { partial class LoginForm { } } }", "LoginForm", "App.Forms"));

        // Another namespace, not partial, nested in a type, another name, only a mention.
        Assert.False(CodeBehind.DeclaresPart("namespace App.Other { partial class LoginForm { } }", "LoginForm", "App.Forms"));
        Assert.False(CodeBehind.DeclaresPart("namespace App.Forms { class LoginForm { } }", "LoginForm", "App.Forms"));
        Assert.False(CodeBehind.DeclaresPart("namespace App.Forms { partial class Outer { partial class LoginForm { } } }", "LoginForm", "App.Forms"));
        Assert.False(CodeBehind.DeclaresPart("namespace App.Forms { partial class LoginFormHelper { } }", "LoginForm", "App.Forms"));
        Assert.False(CodeBehind.DeclaresPart("namespace App.Forms { class Opener { void Open() => new LoginForm().Show(); } }", "LoginForm", "App.Forms"));
    }

    [Fact]
    public void PartFieldUses_AreTheLinesInTheClasssParts()
    {
        Assert.Equal([11, 12, 14, 25], CodeBehind.PartFieldUses(Part, "LoginForm", Scope(Designer), "okButton"));
        Assert.Empty(CodeBehind.PartFieldUses(Part, "LoginForm", Scope(Designer), "cancelButton"));

        // The classes of the form's name elsewhere: one is not partial, the other is nested in a type.
        Assert.Empty(CodeBehind.PartFieldUses(Part, "LoginForm", "App.Other", "okButton"));
        Assert.Equal([58], CodeBehind.PartFieldUses(Part, "LoginForm", "App.Other+Unrelated", "okButton"));
    }

    /// <summary>
    ///  The rename in the third file: the uses in both declarations of the part. Left alone: a comment, a string, a
    ///  parameter of the name, another object's member, a nested class's own field, the member of a class of another
    ///  name, and both classes named as the form elsewhere.
    /// </summary>
    [Fact]
    public async Task RenamePartField_RenamesTheUsesInTheClasssParts_AndNothingElse()
    {
        string renamed = CodeBehind.RenamePartField(Part, "LoginForm", Scope(Designer), "okButton", "signInButton");
        string expected = Part
            .Replace("            okButton.Enabled = name.Length > 0;", "            signInButton.Enabled = name.Length > 0;", StringComparison.Ordinal)
            .Replace("this.okButton.Text", "this.signInButton.Text", StringComparison.Ordinal)
            .Replace("helper.okButton = okButton;", "helper.okButton = signInButton;", StringComparison.Ordinal)
            .Replace("Ready => okButton.Enabled", "Ready => signInButton.Enabled", StringComparison.Ordinal);
        Assert.Equal(expected, renamed);

        string golden = Path.Combine(SampleProject.RepoRoot, "tests", "WinFormsNT.Designer.Serialization.Tests", "Golden", "RenameComponent_Part.cs");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            await File.WriteAllTextAsync(golden, renamed);
        }

        Assert.True(File.Exists(golden), $"{golden} is missing; run the tests with UPDATE_GOLDEN=1 and review it.");
        Assert.Equal(await File.ReadAllTextAsync(golden), renamed);

        // The designer file's own rename and the code-behind's are the other two files (golden RenameComponent).
        DesignerCodeEditor editor = new(Designer);
        editor.RenameComponent("okButton", "signInButton");
        Assert.DoesNotContain("okButton", editor.Text, StringComparison.Ordinal);

        // A file without a part of the class is not changed, whatever it names.
        const string Elsewhere = "namespace App.Other { partial class LoginForm { void M() { okButton.Show(); } } }";
        Assert.Equal(Elsewhere, CodeBehind.RenamePartField(Elsewhere, "LoginForm", Scope(Designer), "okButton", "signInButton"));
    }
}
