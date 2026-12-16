// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Design;
using WinFormsNT.Design.Designers;
using WinFormsNT.Designer.Core.Platform;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The built-in designers of winforms-nt's DataRepeater: the designers the repeater and its item template get, the
///  template's selection rules and what it takes, the hint of an empty template, and the repeater's smart tag.
/// </summary>
public sealed class DataRepeaterDesignerTests
{
    private static Task<T> OnUiAsync<T>(Func<T> work) => UiThread.Current.InvokeAsync(work);

    /// <summary>A design-time site: the repeater shows its template as the first item only while it is designed.</summary>
    private sealed class DesignSite(IComponent component, string name) : ISite
    {
        public IComponent Component => component;

        public IContainer? Container => null;

        public bool DesignMode => true;

        public string? Name { get; set; } = name;

        public object? GetService(Type serviceType) => null;
    }

    /// <summary>A repeater with its template sized, on a shown form (disposed by the caller).</summary>
    private static (DataRepeater Repeater, Form Form) Designed()
    {
        DataRepeater repeater = new() { Bounds = new Rectangle(10, 10, 300, 200) };
        repeater.Site = new DesignSite(repeater, "dataRepeater1");
        repeater.BeginInit();
        repeater.ItemSize = new Size(200, 60);
        repeater.EndInit();
        Form form = new() { ClientSize = new Size(320, 220), FormBorderStyle = FormBorderStyle.None };
        form.Controls.Add(repeater);
        form.Show();
        UiThread.DoEvents();
        return (repeater, form);
    }

    [Fact]
    public async Task TheRepeater_AndItsTemplate_GetTheirDesigners()
    {
        await OnUiAsync(() =>
        {
            using DataRepeater repeater = new();
            Assert.Same(typeof(DataRepeaterDesigner), BuiltInDesigners.DesignerType(typeof(DataRepeater), isRoot: false));
            Assert.Same(typeof(DataRepeaterItemDesigner), BuiltInDesigners.DesignerType(repeater.ItemTemplate.GetType(), isRoot: false));

            // The repeater takes no controls (they go to its template): its designer is not a container's.
            Assert.False(typeof(ParentControlDesigner).IsAssignableFrom(typeof(DataRepeaterDesigner)));
            Assert.True(typeof(ParentControlDesigner).IsAssignableFrom(typeof(DataRepeaterItemDesigner)));
            return 0;
        });
    }

    [Fact]
    public async Task TheTemplate_IsResizedAlongTheList_AndTakesNoItems()
    {
        await OnUiAsync(() =>
        {
            (DataRepeater repeater, Form form) = Designed();
            using (form)
            {
                DataRepeaterItemDesigner designer = new();
                designer.Initialize(repeater.ItemTemplate);
                Assert.Equal(SelectionRules.BottomSizeable, designer.SelectionRules);
                Assert.True(designer.CanParent(new Button()));
                Assert.False(designer.CanParent(new DataRepeaterItem()));

                repeater.LayoutStyle = DataRepeaterLayoutStyles.Horizontal;
                Assert.Equal(SelectionRules.RightSizeable, designer.SelectionRules);
            }

            return 0;
        });
    }

    [Fact]
    public async Task AnEmptyTemplate_ShowsWhereTheControlsGo()
    {
        await OnUiAsync(() =>
        {
            (DataRepeater repeater, Form form) = Designed();
            using (form)
            {
                DataRepeaterItemDesigner designer = new();
                designer.Initialize(repeater.ItemTemplate);

                // The hint covers the client area of the template, beside the item header.
                Adorner hint = Assert.Single(designer.Adorners);
                Assert.Equal(new Rectangle(20, 0, repeater.ItemTemplate.ClientSize.Width, 59), hint.Bounds);

                using Bitmap bitmap = new(hint.Bounds.Width, hint.Bounds.Height);
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.White);
                    hint.Paint(g);
                }

                bool painted = false;
                for (int x = 0; x < bitmap.Width && !painted; x++)
                {
                    painted = bitmap.GetPixel(x, bitmap.Height / 2).ToArgb() != Color.White.ToArgb();
                }

                Assert.True(painted, "The hint is not painted.");

                repeater.ItemTemplate.Controls.Add(new Label { Text = "Name" });
                Assert.Empty(designer.Adorners);
            }

            return 0;
        });
    }

    [Fact]
    public async Task TheSmartTag_ChangesTheRepeater()
    {
        await OnUiAsync(() =>
        {
            (DataRepeater repeater, Form form) = Designed();
            using (form)
            {
                DataRepeaterDesigner designer = new();
                designer.Initialize(repeater);
                DataRepeaterActionList actions = (DataRepeaterActionList)Assert.Single(designer.ActionLists);

                Assert.Equal(
                    ["LayoutStyle", "ItemHeaderVisible", "AllowUserToAddItems", "AllowUserToDeleteItems"],
                    actions.GetItems().Cast<DesignerActionPropertyItem>().Select(i => i.MemberName));

                actions.LayoutStyle = DataRepeaterLayoutStyles.Horizontal;
                actions.ItemHeaderVisible = false;
                actions.AllowUserToAddItems = false;
                actions.AllowUserToDeleteItems = false;

                Assert.Equal(DataRepeaterLayoutStyles.Horizontal, repeater.LayoutStyle);
                Assert.False(repeater.ItemHeaderVisible);
                Assert.False(repeater.AllowUserToAddItems);
                Assert.False(repeater.AllowUserToDeleteItems);

                // A new repeater shows its template as an item among others.
                NewComponentValues values = new("dataRepeater1");
                designer.InitializeNewComponent(values);
                KeyValuePair<string, object?> itemSize = Assert.Single(values.Values);
                Assert.Equal("ItemSize", itemSize.Key);
                Assert.Equal(new Size(100, 66), itemSize.Value);
            }

            return 0;
        });
    }
}
