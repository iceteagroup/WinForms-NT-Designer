// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.DataSources.Tests;

/// <summary>The loading code in a form's code file: only additions, in the file's style.</summary>
public sealed class LoadingCodeTests
{
    private static readonly LoadingCode s_code = new()
    {
        Method = "LoadOrders", Summary = "Loads Orders.", Usings = ["System.Linq", "Shop.Data"], Field = ("ShopContext?", "_shopContext"),
        Body = ["if (true)", "{", "    " + LoadingCode.SourcePlaceholder + ".DataSource = null;", "}"],
    };

    [Fact]
    public void AnEmptyHandler_CallsTheNewMethod()
    {
        const string Text = "using System;\n\nnamespace Shop;\n\npublic partial class MainForm : Form\n{\n    private void MainForm_Load(object sender, EventArgs e)\n    {\n\n    }\n}\n";
        Assert.Equal("""
            using System;
            using System.Linq;
            using Shop.Data;

            namespace Shop;

            public partial class MainForm : Form
            {
                private ShopContext? _shopContext;

                private void MainForm_Load(object sender, EventArgs e)
                {
                    LoadOrders();
                }

                /// <summary>Loads Orders.</summary>
                private void LoadOrders()
                {
                    if (true)
                    {
                        orderBindingSource.DataSource = null;
                    }
                }
            }

            """.ReplaceLineEndings("\n"), s_code.AddTo(Text, "MainForm", "MainForm_Load", "orderBindingSource"));
    }

    [Fact]
    public void CodeThatIsThere_Stays_AndNamesAreNotTakenTwice()
    {
        string text = "using System.Linq;\r\nusing Shop.Data;\r\nnamespace Shop\r\n{\r\n\tclass MainForm : Form\r\n\t{\r\n\t\tprivate ShopContext _shopContext;\r\n\t\tvoid LoadOrders() { }\r\n\t\tvoid OnLoad(object sender, EventArgs e)\r\n\t\t{\r\n\t\t\tText = \"x\"; // mine\r\n\t\t}\r\n\t}\r\n}\r\n";
        string after = s_code.AddTo(text, "MainForm", "OnLoad", "orders");
        Assert.Contains("\t\t\tText = \"x\"; // mine\r\n\t\t\tLoadOrders1();\r\n\t\t}\r\n\r\n\t\t/// <summary>Loads Orders.</summary>\r\n\t\tprivate void LoadOrders1()\r\n\t\t{\r\n\t\t\tif (true)\r\n\t\t\t{\r\n\t\t\t\torders.DataSource = null;", after, StringComparison.Ordinal);
        Assert.StartsWith(text[..text.IndexOf("\t\t}\r\n", StringComparison.Ordinal)], after, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", after.Replace("\r\n", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }
}
