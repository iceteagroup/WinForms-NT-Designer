// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Globalization;
using System.Windows.Forms;
using System.Windows.Forms.Design;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The editors of last resort, for a property whose type has no
///  editor and, most of them, no converter from text, so that the grid could not change it at all: a list of plain
///  objects gets winforms-nt's collection editor; an array of simple values a drop-down with a value per line; an
///  <c>object</c> a drop-down that takes text; a <c>Nullable&lt;T&gt;</c> the editor of <c>T</c> with a "(none)"
///  choice. Each is an editor of the <see cref="EditorCatalog"/>: how the grid reads a value is not changed.
/// </summary>
internal static class FallbackEditors
{
    /// <summary>The fallback editor of a property and its name in the catalog's audit, or null: the property stays as it is.</summary>
    public static (UITypeEditor Editor, string Name)? For(ITypeDescriptorContext context, PropertyDescriptor property)
    {
        Type type = property.PropertyType;
        if (property.SerializationVisibility == DesignerSerializationVisibility.Hidden)
        {
            return null;
        }

        // A list of plain objects is changed in place, so a property that cannot be set has it too.
        if (EditorCatalog.IsPlainList(type))
        {
            return (new System.ComponentModel.Design.CollectionEditor(type), "PlainList");
        }

        if (property.IsReadOnly)
        {
            return null;
        }

        if (Nullable.GetUnderlyingType(type) is { } inner)
        {
            try
            {
                return TypeDescriptor.GetEditor(inner, typeof(UITypeEditor)) is UITypeEditor of && of.GetEditStyle(context) is UITypeEditorEditStyle.DropDown or UITypeEditorEditStyle.Modal
                    ? (new NullableEditor(of), $"Nullable({of.GetType().Name})")
                    : null;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // An editor that fails to say how it edits is no editor.
                return null;
            }
        }

        if (LinesEditor.Edits(type))
        {
            return (new LinesEditor(type.GetElementType()!), "Lines");
        }

        if (type == typeof(object) && !property.Converter.CanConvertFrom(context, typeof(string)))
        {
            return (new ObjectTextEditor(), "ObjectText");
        }

        return null;
    }

    /// <summary>
    ///  The drop-down the text editors show, as the usual multi-line text drop-down: a text box, Enter begins a new
    ///  line, Ctrl+Enter accepts, Escape cancels. The hint under the box (below a separating line) says so in this
    ///  project's own words, and turns into the reason when the text is refused. (A streamed drop-down that is clicked away
    ///  is cancelled, so the hint is always shown.)
    /// </summary>
    /// <returns>The text accepted, or null when the drop-down was cancelled.</returns>
    internal static string? EditText(IWindowsFormsEditorService service, string text, Func<string, string?> refuse)
    {
        using Panel panel = new() { Name = "textEditor", Size = new Size(260, 150) };
        Label hint = new()
        {
            Name = "hint",
            Dock = DockStyle.Bottom,
            Height = 34,
            Text = "Enter begins a new line.\r\nCtrl+Enter accepts, Escape cancels.",
            ForeColor = SystemColors.GrayText,
            Padding = new Padding(2, 2, 2, 0),
        };
        TextBox box = new()
        {
            Name = "text",
            Dock = DockStyle.Fill,
            Multiline = true,
            AcceptsReturn = true,
            AcceptsTab = false,
            WordWrap = false,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            Text = text,
        };
        // Docked from the bottom up: the hint, the line that separates it from the box, the box in what is left.
        panel.Controls.Add(box);
        panel.Controls.Add(new Panel { Name = "separator", Dock = DockStyle.Bottom, Height = 1, BackColor = SystemColors.ControlDark });
        panel.Controls.Add(hint);
        string? result = null;
        box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && e.Control)
            {
                e.Handled = e.SuppressKeyPress = true;
                if (refuse(box.Text) is { } reason)
                {
                    hint.ForeColor = Color.Firebrick;
                    hint.Text = reason;
                    return;
                }

                result = box.Text;
                service.CloseDropDown();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.Handled = e.SuppressKeyPress = true;
                service.CloseDropDown();
            }
        };
        panel.VisibleChanged += (_, _) => box.Select();
        box.SelectionStart = box.TextLength;
        service.DropDownControl(panel);
        return result;
    }

    /// <summary>The lines of a text, without the empty ones and the spaces around each.</summary>
    internal static string[] Lines(string text)
        => [.. text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];
}

/// <summary>
///  An array of simple values (numbers, strings, enumeration values...) as text, a value per line: the fallback for an
///  array winforms-nt gives no editor. Accepting gives a new array; a line that is no value of the element's
///  type is named under the box and the drop-down stays open.
/// </summary>
internal sealed class LinesEditor(Type elementType) : UITypeEditor
{
    /// <summary>Whether a type is an array this editor edits: one dimension, of values written on a line each.</summary>
    public static bool Edits(Type type) => type.IsArray && type.GetArrayRank() == 1 && IsSimple(type.GetElementType()!);

    /// <summary>
    ///  Whether an element type is written on a line: a primitive, a string, a decimal, a date or an enumeration. Not
    ///  a byte or a character: an array of those is data or a text, not a list of values to type.
    /// </summary>
    private static bool IsSimple(Type type)
        => type != typeof(byte) && type != typeof(char) && (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(DateTime));

    /// <summary>
    ///  The formats of a date on a line, the same for showing and for reading whatever the machine's culture: the
    ///  date alone at midnight, else with the time, and with the fraction of the second when it has one.
    /// </summary>
    private static readonly string[] s_dateFormats = ["yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.fffffff"];

    /// <summary>A value as its line.</summary>
    private static string Line(TypeConverter converter, object? value)
        => value is DateTime date
            ? date.ToString(date.TimeOfDay == TimeSpan.Zero ? s_dateFormats[0] : date.Ticks % TimeSpan.TicksPerSecond == 0 ? s_dateFormats[1] : s_dateFormats[2], CultureInfo.InvariantCulture)
            : converter.ConvertToInvariantString(value) ?? "";

    /// <summary>A line as a value of the element type; throws when it is none.</summary>
    private object? Value(TypeConverter converter, string line)
        => elementType == typeof(DateTime)
            ? DateTime.ParseExact(line, s_dateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None)
            : converter.ConvertFromInvariantString(line);

    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.DropDown;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        if (provider.GetService(typeof(IWindowsFormsEditorService)) is not IWindowsFormsEditorService service)
        {
            return value;
        }

        TypeConverter converter = TypeDescriptor.GetConverter(elementType);
        string text = value is Array array ? string.Join("\r\n", array.Cast<object?>().Select(v => Line(converter, v))) : "";
        Array? parsed = null;
        string? accepted = FallbackEditors.EditText(service, text, candidate =>
        {
            string[] lines = FallbackEditors.Lines(candidate);
            Array values = Array.CreateInstance(elementType, lines.Length);
            for (int i = 0; i < lines.Length; i++)
            {
                try
                {
                    values.SetValue(Value(converter, lines[i]), i);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    return elementType == typeof(DateTime)
                        ? string.Create(CultureInfo.InvariantCulture, $"Line {i + 1}: \"{lines[i]}\" is not a date (yyyy-MM-dd, or yyyy-MM-dd HH:mm:ss).")
                        : string.Create(CultureInfo.InvariantCulture, $"Line {i + 1}: \"{lines[i]}\" is not a valid {elementType.Name}.");
                }
            }

            parsed = values;
            return null;
        });
        // The text left as it was, or the same values typed again: no change.
        return accepted is null || parsed is null || FallbackEditors.Lines(accepted).SequenceEqual(FallbackEditors.Lines(text))
            || (value is Array before && before.Cast<object?>().SequenceEqual(parsed.Cast<object?>())) ? value : parsed;
    }
}

/// <summary>
///  An <c>object</c> property without a converter from text as text: accepting commits the string typed, an empty
///  text nothing (null). The fallback for a property like a control's <c>Tag</c> that names no converter.
/// </summary>
internal sealed class ObjectTextEditor : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.DropDown;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        if (provider.GetService(typeof(IWindowsFormsEditorService)) is not IWindowsFormsEditorService service)
        {
            return value;
        }

        string before = value as string ?? "";
        string? accepted = FallbackEditors.EditText(service, before, _ => null);
        return accepted is null || accepted == before ? value : accepted.Length == 0 ? null : accepted;
    }
}

/// <summary>
///  The editor of <c>T</c> for a <c>Nullable&lt;T&gt;</c>: the same drop-down, under a "(none)" row that
///  chooses no value (shown selected when the property has none, lit under the pointer). A dialog is shown as it
///  is (the grid's text, emptied, gives no value).
/// </summary>
internal sealed class NullableEditor(UITypeEditor inner) : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => inner.GetEditStyle(context);

    public override bool GetPaintValueSupported(ITypeDescriptorContext? context) => inner.GetPaintValueSupported(context);

    public override void PaintValue(PaintValueEventArgs e)
    {
        if (e.Value is not null)
        {
            inner.PaintValue(e);
        }
    }

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        if (provider.GetService(typeof(IWindowsFormsEditorService)) is not IWindowsFormsEditorService service || inner.GetEditStyle(context) != UITypeEditorEditStyle.DropDown)
        {
            return inner.EditValue(context, provider, value);
        }

        WithNone withNone = new(provider, service, isNone: value is null);
        object? result = inner.EditValue(context, withNone, value);
        return withNone.NoneChosen ? null : result;
    }

    /// <summary>The editor service the inner editor gets: its drop-down is shown under the "(none)" row.</summary>
    private sealed class WithNone(IServiceProvider provider, IWindowsFormsEditorService service, bool isNone) : IServiceProvider, IWindowsFormsEditorService
    {
        private const int RowHeight = 22;

        public bool NoneChosen { get; private set; }

        public object? GetService(Type serviceType) => serviceType == typeof(IWindowsFormsEditorService) ? this : provider.GetService(serviceType);

        public void CloseDropDown() => service.CloseDropDown();

        public DialogResult ShowDialog(Form dialog) => service.ShowDialog(dialog);

        public void DropDownControl(Control? control)
        {
            if (control is null)
            {
                return;
            }

            using Panel panel = new() { Name = "nullable", Size = new Size(control.Width, control.Height + RowHeight) };
            // A row of a list, and so a list of one row: it is drawn selected, in the list's own colors, when the
            // property has no value now, and while the pointer is over it (as a drop-down list follows the pointer).
            ListBox none = new()
            {
                Name = "none",
                Bounds = new Rectangle(0, 0, control.Width, RowHeight),
                BorderStyle = BorderStyle.None,
                IntegralHeight = false,
                ItemHeight = RowHeight,
                TabStop = false,
            };
            none.Items.Add("(none)");
            none.SelectedIndex = isNone ? 0 : -1;
            none.MouseMove += (_, _) => none.SelectedIndex = 0;
            none.MouseLeave += (_, _) => none.SelectedIndex = isNone ? 0 : -1;
            none.Click += (_, _) =>
            {
                NoneChosen = true;
                service.CloseDropDown();
            };
            control.Location = new Point(0, RowHeight);
            panel.Controls.Add(none);
            panel.Controls.Add(control);
            try
            {
                service.DropDownControl(panel);
            }
            finally
            {
                // The editor owns its control (and may show it again): it leaves the panel before the panel is disposed.
                panel.Controls.Remove(control);
            }
        }
    }
}
