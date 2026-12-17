// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;
using System.Text;
using System.Windows.Forms;

namespace WinFormsNT.Design.Designers;

/// <summary>
///  A strip's smart tag: add an item of the kinds the strip takes (menu items on a menu strip, status labels on a status
///  strip; buttons, labels and separators on a tool strip), named and titled as Visual Studio does (<c>toolStripButton1</c>),
///  and Insert Standard Items on a menu strip and a tool strip.
/// </summary>
public sealed class ToolStripActions(ToolStrip strip) : DesignerActionList(strip)
{
    /// <summary>Adds a menu item.</summary>
    public void AddMenuItem() => Add(typeof(ToolStripMenuItem));

    /// <summary>Adds a button.</summary>
    public void AddButton() => Add(typeof(ToolStripButton));

    /// <summary>Adds a label.</summary>
    public void AddLabel() => Add(typeof(ToolStripLabel));

    /// <summary>Adds a separator.</summary>
    public void AddSeparator() => Add(typeof(ToolStripSeparator));

    /// <summary>Adds a status label.</summary>
    public void AddStatusLabel() => Add(typeof(ToolStripStatusLabel));

    /// <summary>
    ///  Adds the standard items after those the strip has, as one change: on a menu strip the File, Edit, Tools and
    ///  Help menus with their usual entries, access keys and shortcut keys; on a tool strip New, Open, Save, Print, Cut,
    ///  Copy, Paste and Help. The usual ones have their images (StandardItemImages).
    /// </summary>
    public void InsertStandardItems()
    {
        IDesignerHost host = Host();
        if (strip is MenuStrip)
        {
            StripItems.AddStandardMenus(host, strip);
        }
        else
        {
            StripItems.AddStandardButtons(host, strip);
        }

        StripItems.Announce(strip, strip, nameof(ToolStrip.Items));
    }

    /// <summary>The strip's items (the "…" opens the component's Items editor).</summary>
    public object Items => GetProperty(nameof(ToolStrip.Items))!;

    /// <summary>How the strip is painted.</summary>
    public ToolStripRenderMode RenderMode
    {
        get => (ToolStripRenderMode)GetProperty(nameof(ToolStrip.RenderMode))!;
        set => SetProperty(nameof(ToolStrip.RenderMode), value);
    }

    /// <summary>Where the strip is docked.</summary>
    public DockStyle Dock
    {
        get => (DockStyle)GetProperty(nameof(ToolStrip.Dock))!;
        set => SetProperty(nameof(ToolStrip.Dock), value);
    }

    /// <summary>Whether the strip shows its move grip.</summary>
    public ToolStripGripStyle GripStyle
    {
        get => (ToolStripGripStyle)GetProperty(nameof(ToolStrip.GripStyle))!;
        set => SetProperty(nameof(ToolStrip.GripStyle), value);
    }

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems()
    {
        List<DesignerActionItem> items = strip switch
        {
            MenuStrip => [new DesignerActionMethodItem(nameof(AddMenuItem), "Add Menu Item")],
            StatusStrip => [new DesignerActionMethodItem(nameof(AddStatusLabel), "Add Status Label")],
            _ =>
            [
                new DesignerActionMethodItem(nameof(AddButton), "Add Button"),
                new DesignerActionMethodItem(nameof(AddLabel), "Add Label"),
                new DesignerActionMethodItem(nameof(AddSeparator), "Add Separator"),
            ],
        };
        // A menu strip and a tool strip on the form; not a status strip, nor a context menu.
        if (strip is not (StatusStrip or ToolStripDropDown))
        {
            items.Add(new DesignerActionMethodItem(nameof(InsertStandardItems), "Insert Standard Items"));
        }

        // The strip's own settings, as Visual Studio's smart tag has them; a context menu is not docked.
        items.Add(new DesignerActionPropertyItem(nameof(RenderMode), "RenderMode"));
        if (strip is not ToolStripDropDown)
        {
            items.Add(new DesignerActionPropertyItem(nameof(Dock), "Dock"));
            items.Add(new DesignerActionPropertyItem(nameof(GripStyle), "GripStyle"));
        }

        items.Add(new DesignerActionPropertyItem(nameof(Items), "Edit Items"));
        return items;
    }

    private IDesignerHost Host() => (IDesignerHost)(GetService(typeof(IDesignerHost)) ?? throw new InvalidOperationException("The design has no designer host."));

    private void Add(Type type)
    {
        ToolStripItem item = (ToolStripItem)Host().CreateComponent(type);
        if (item is not ToolStripSeparator)
        {
            item.Text = item.Name;
        }

        strip.Items.Add(item);
    }
}

/// <summary>A kind of item a strip's "Type Here" and an item's Insert menu offer: its label and its type.</summary>
internal sealed record StripItemKind(string Label, Type Type);

/// <summary>
///  What the strips' designer and smart tag share: the kinds of item a strip
///  takes, how a new item is created and named, and the standard items. Everything goes through the designer host and
///  the change service, so the host writes it as one change.
/// </summary>
internal static class StripItems
{
    private static readonly StripItemKind s_menuItem = new("MenuItem", typeof(ToolStripMenuItem));
    private static readonly StripItemKind s_comboBox = new("ComboBox", typeof(ToolStripComboBox));
    private static readonly StripItemKind s_separator = new("Separator", typeof(ToolStripSeparator));
    private static readonly StripItemKind s_textBox = new("TextBox", typeof(ToolStripTextBox));
    private static readonly StripItemKind s_progressBar = new("ProgressBar", typeof(ToolStripProgressBar));
    private static readonly StripItemKind s_splitButton = new("SplitButton", typeof(ToolStripSplitButton));
    private static readonly StripItemKind s_dropDownButton = new("DropDownButton", typeof(ToolStripDropDownButton));

    /// <summary>
    ///  The kinds of item a strip takes (null: the menu of an item), the one a text typed creates first: a menu strip
    ///  takes menu items, combo boxes and text boxes, a menu also separators; a status strip status labels, progress
    ///  bars and drop-down and split buttons; a tool strip buttons, labels, split and drop-down buttons, separators,
    ///  combo boxes, text boxes and progress bars.
    /// </summary>
    public static IReadOnlyList<StripItemKind> Kinds(ToolStrip? strip) => strip switch
    {
        MenuStrip => [s_menuItem, s_comboBox, s_textBox],
        null or ToolStripDropDown => [s_menuItem, s_comboBox, s_separator, s_textBox],
        StatusStrip => [new("StatusLabel", typeof(ToolStripStatusLabel)), s_progressBar, s_dropDownButton, s_splitButton],
        _ => [new("Button", typeof(ToolStripButton)), new("Label", typeof(ToolStripLabel)), s_splitButton, s_dropDownButton, s_separator, s_comboBox, s_textBox, s_progressBar],
    };

    /// <summary>Whether an item shows a caption that is typed in place: not a separator, nor an item that hosts a control (a combo box, a text box, a progress bar).</summary>
    public static bool HasCaption(ToolStripItem item) => item is not (ToolStripSeparator or ToolStripControlHost);

    /// <summary>
    ///  Creates an item of a kind chosen from a list: named as Visual Studio names it (<c>toolStripMenuItem1</c>), with
    ///  its name as its text when it shows one.
    /// </summary>
    public static ToolStripItem Create(IDesignerHost host, Type type)
    {
        ToolStripItem item = (ToolStripItem)host.CreateComponent(type);
        if (HasCaption(item))
        {
            item.Text = item.Name;
        }

        return item;
    }

    /// <summary>
    ///  Creates the item a text typed stands for: a separator for "-" (<c>toolStripSeparator1</c>), else an item of
    ///  <paramref name="type"/> with that text, named after it (<c>fileToolStripMenuItem</c> for "&amp;File").
    /// </summary>
    public static ToolStripItem CreateTyped(IDesignerHost host, Type type, string text)
    {
        if (text == "-")
        {
            return (ToolStripItem)host.CreateComponent(typeof(ToolStripSeparator));
        }

        ToolStripItem item = CreateNamed(host, type, NameFromText(text, type));
        item.Text = text;

        return item;
    }

    /// <summary>
    ///  The name of an item with a text: the text's letters and digits, the first in lower case, then the type's name
    ///  (<c>saveAsToolStripMenuItem</c> for "Save &amp;As"). Null when that is no name (no letter, or a digit first).
    /// </summary>
    internal static string? NameFromText(string text, Type type)
    {
        StringBuilder name = new();
        foreach (char c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                name.Append(name.Length == 0 ? char.ToLowerInvariant(c) : c);
            }
        }

        return name.Length == 0 || !char.IsLetter(name[0]) ? null : name.Append(type.Name).ToString();
    }

    /// <summary>
    ///  Creates a component named <paramref name="name"/>, or that name with the first number that makes it unused
    ///  (<c>fileToolStripMenuItem1</c>); with the host's own name for the type when there is none or none is free.
    /// </summary>
    internal static ToolStripItem CreateNamed(IDesignerHost host, Type type, string? name)
    {
        for (int n = 0; name is not null && n < 1000; n++)
        {
            string candidate = n == 0 ? name : name + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (host.Container.Components[candidate] is not null)
            {
                continue;
            }

            try
            {
                return (ToolStripItem)host.CreateComponent(type, candidate);
            }
            catch (ArgumentException)
            {
                // The name is a field's that is no component, or no identifier at all: the next one.
            }
        }

        return (ToolStripItem)host.CreateComponent(type);
    }

    /// <summary>Tells the change service that a collection of items changed (<c>Items</c>, <c>DropDownItems</c>): the host writes it again, in its order.</summary>
    public static void Announce(IComponent site, IComponent owner, string property)
    {
        if (site.Site?.GetService(typeof(IComponentChangeService)) is IComponentChangeService changes && TypeDescriptor.GetProperties(owner)[property] is { } descriptor)
        {
            changes.OnComponentChanging(owner, descriptor);
            changes.OnComponentChanged(owner, descriptor, null, null);
        }
    }

    private const Keys None = Keys.None;

    /// <summary>The standard menus: each menu's text, then its entries with their shortcut keys ("-" is a separator).</summary>
    private static readonly (string Text, (string Text, Keys Shortcut)[] Items)[] s_standardMenus =
    [
        ("&File",
        [
            ("&New", Keys.Control | Keys.N), ("&Open", Keys.Control | Keys.O), ("-", None), ("&Save", Keys.Control | Keys.S), ("Save &As", None), ("-", None),
            ("&Print", Keys.Control | Keys.P), ("Print Pre&view", None), ("-", None), ("E&xit", None),
        ]),
        ("&Edit",
        [
            ("&Undo", Keys.Control | Keys.Z), ("&Redo", Keys.Control | Keys.Y), ("-", None), ("Cu&t", Keys.Control | Keys.X), ("&Copy", Keys.Control | Keys.C),
            ("&Paste", Keys.Control | Keys.V), ("-", None), ("Select &All", None),
        ]),
        ("&Tools", [("&Customize", None), ("&Options", None)]),
        ("&Help", [("&Contents", None), ("&Index", None), ("&Search", None), ("-", None), ("&About...", None)]),
    ];

    /// <summary>The standard buttons of a tool strip ("-" is a separator).</summary>
    private static readonly string[] s_standardButtons = ["&New", "&Open", "&Save", "&Print", "-", "C&ut", "&Copy", "&Paste", "-", "He&lp"];

    /// <summary>Adds the File, Edit, Tools and Help menus to a menu strip, each item named after its text and unique beside the items there are.</summary>
    public static void AddStandardMenus(IDesignerHost host, ToolStrip strip)
    {
        foreach ((string text, (string Text, Keys Shortcut)[] entries) in s_standardMenus)
        {
            ToolStripMenuItem menu = (ToolStripMenuItem)Standard(host, typeof(ToolStripMenuItem), text);
            foreach ((string entryText, Keys shortcut) in entries)
            {
                ToolStripItem entry = Standard(host, typeof(ToolStripMenuItem), entryText);
                if (entry is ToolStripMenuItem item && shortcut != None)
                {
                    item.ShortcutKeys = shortcut;
                }

                menu.DropDownItems.Add(entry);
            }

            // Laid out once, so the entries are written with the sizes they have in their menu.
            menu.DropDown.PerformLayout();

            strip.Items.Add(menu);
        }
    }

    /// <summary>
    ///  Adds the standard buttons to a tool strip: each shows its image, its text being its tooltip.
    /// </summary>
    public static void AddStandardButtons(IDesignerHost host, ToolStrip strip)
    {
        foreach (string text in s_standardButtons)
        {
            strip.Items.Add(Standard(host, typeof(ToolStripButton), text));
        }
    }

    /// <summary>A standard item: a separator named <c>toolStripSeparator</c> (then with a number), else an item with its text, named after it.</summary>
    private static ToolStripItem Standard(IDesignerHost host, Type type, string text)
    {
        if (text == "-")
        {
            return CreateNamed(host, typeof(ToolStripSeparator), "toolStripSeparator");
        }

        ToolStripItem item = CreateNamed(host, type, NameFromText(text, type));
        item.Text = text;

        // The usual image of New, Open, Save, Print, Cut, Copy, Paste and Help, as Visual Studio's standard items have
        // (written to the form's .resx); a tool strip's button shows its image only, its text being its tooltip.
        // (The Help menu has none: its entries are the help.)
        if (!(item is ToolStripMenuItem && text == "&Help") && StandardItemImages.For(text) is { } image)
        {
            item.Image = image;
            item.ImageTransparentColor = System.Drawing.Color.Magenta;
            if (item is ToolStripButton)
            {
                item.DisplayStyle = ToolStripItemDisplayStyle.Image;
            }
        }

        return item;
    }
}
