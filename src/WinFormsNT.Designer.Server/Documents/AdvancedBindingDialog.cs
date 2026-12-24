// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Globalization;
using System.Windows.Forms;
using System.Windows.Forms.Design;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>One property's binding as the Advanced dialog edits it; a null <see cref="Member"/> is no binding.</summary>
internal sealed record BindingSpec(string? Source, string? Member, DataSourceUpdateMode UpdateMode, string? NullValue, string FormatString, bool FormattingEnabled = true)
{
    public static BindingSpec None { get; } = new(null, null, DataSourceUpdateMode.OnValidation, null, "");

    public static BindingSpec Of(Binding? binding) => binding is null
        ? None
        : new(binding.DataSource is IComponent { Site.Name: { } source } ? source : null, binding.BindingMemberInfo.BindingMember, binding.DataSourceUpdateMode, binding.NullValue as string, binding.FormatString ?? "", binding.FormattingEnabled);
}

/// <summary>What the Advanced dialog changed: the bindings it changed, by property (DB.3).</summary>
internal sealed record AdvancedBindings(IReadOnlyDictionary<string, BindingSpec> Changed);

/// <summary>The (DataBindings) "(Advanced)" row's editor: the Formatting and Advanced Binding dialog (DB.3).</summary>
internal sealed class AdvancedBindingEditor(IBindableComponent component, IReadOnlyList<string> properties, IReadOnlyList<(string Name, IComponent Component)> instances) : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        using AdvancedBindingDialog dialog = new(component, properties, instances);
        DialogResult result = provider.GetService(typeof(IWindowsFormsEditorService)) is IWindowsFormsEditorService service ? service.ShowDialog(dialog) : dialog.ShowDialog();
        return result == DialogResult.OK && dialog.Changed.Count > 0 ? new AdvancedBindings(dialog.Changed) : value;
    }
}

/// <summary>
///  Formatting and Advanced Binding, as Visual Studio's (written for this designer): the bindable properties on
///  the left; for the one selected, its binding (a member of one of the form's sources), the update mode, the format
///  type with a sample, the null value, and decimal places, a date and time format or a custom format. Layout in a
///  600 x 380 client area.
/// </summary>
internal sealed class AdvancedBindingDialog : Form
{
    /// <summary>The format types, in Visual Studio's order.</summary>
    public static readonly string[] FormatTypes = ["No Formatting", "Numeric", "Currency", "Date Time", "Scientific", "Custom"];

    /// <summary>The date and time formats offered (standard format strings).</summary>
    public static readonly string[] DateFormats = ["d", "D", "f", "F", "g", "G", "t", "T", "M", "Y"];

    private readonly Dictionary<string, BindingSpec> _specs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BindingSpec> _original = new(StringComparer.Ordinal);
    private readonly ListBox _properties;
    private readonly ComboBox _binding;
    private readonly ComboBox _updateMode;
    private readonly ListBox _formatType;
    private readonly Label _sample;
    private readonly TextBox _nullValue;
    private readonly Label _detailLabel;
    private readonly NumericUpDown _decimals;
    private readonly TextBox _custom;
    private readonly ListBox _dateFormats;
    private bool _showing;

    public AdvancedBindingDialog(IBindableComponent component, IReadOnlyList<string> properties, IReadOnlyList<(string Name, IComponent Component)> instances)
    {
        Text = "Formatting and Advanced Binding";
        ClientSize = new Size(600, 380);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterParent;

        _properties = new ListBox { Name = "properties", Bounds = new Rectangle(12, 30, 180, 300), IntegralHeight = false };
        _binding = new ComboBox { Name = "binding", Bounds = new Rectangle(210, 30, 370, 23), DropDownStyle = ComboBoxStyle.DropDownList };
        _updateMode = new ComboBox { Name = "updateMode", Bounds = new Rectangle(210, 82, 200, 23), DropDownStyle = ComboBoxStyle.DropDownList };
        _formatType = new ListBox { Name = "formatType", Bounds = new Rectangle(210, 136, 120, 130), IntegralHeight = false };
        _sample = new Label { Name = "sample", Bounds = new Rectangle(345, 136, 235, 23), BorderStyle = BorderStyle.FixedSingle, TextAlign = ContentAlignment.MiddleLeft };
        _nullValue = new TextBox { Name = "nullValue", Bounds = new Rectangle(345, 186, 235, 23) };
        _detailLabel = new Label { Bounds = new Rectangle(345, 216, 235, 20) };
        _decimals = new NumericUpDown { Name = "decimals", Bounds = new Rectangle(345, 236, 80, 23), Minimum = 0, Maximum = 15, Value = 2 };
        _custom = new TextBox { Name = "custom", Bounds = new Rectangle(345, 236, 235, 23) };
        _dateFormats = new ListBox { Name = "dateFormats", Bounds = new Rectangle(345, 236, 235, 94), IntegralHeight = false };
        Button ok = new() { Text = "OK", DialogResult = DialogResult.OK, Name = "ok", Bounds = new Rectangle(424, 344, 75, 26) };
        Button cancel = new() { Text = "Cancel", DialogResult = DialogResult.Cancel, Name = "cancel", Bounds = new Rectangle(505, 344, 75, 26) };
        Controls.AddRange([
            new Label { Text = "Property:", Bounds = new Rectangle(12, 10, 180, 20) }, _properties,
            new Label { Text = "Binding:", Bounds = new Rectangle(210, 10, 370, 20) }, _binding,
            new Label { Text = "Data Source Update Mode:", Bounds = new Rectangle(210, 62, 370, 20) }, _updateMode,
            new Label { Text = "Format type:", Bounds = new Rectangle(210, 116, 120, 20) }, _formatType,
            new Label { Text = "Sample:", Bounds = new Rectangle(345, 116, 235, 20) }, _sample,
            new Label { Text = "Null value:", Bounds = new Rectangle(345, 166, 235, 20) }, _nullValue,
            _detailLabel, _decimals, _custom, _dateFormats, ok, cancel]);
        AcceptButton = ok;
        CancelButton = cancel;

        _binding.Items.Add("(none)");
        foreach ((string name, IComponent source) in instances)
        {
            foreach (string member in ListBindingHelper.GetListItemProperties(source).Cast<PropertyDescriptor>().Select(p => p.Name))
            {
                _binding.Items.Add($"{name} - {member}");
            }
        }

        _updateMode.Items.AddRange([nameof(DataSourceUpdateMode.OnValidation), nameof(DataSourceUpdateMode.OnPropertyChanged), nameof(DataSourceUpdateMode.Never)]);
        _formatType.Items.AddRange(FormatTypes);
        _dateFormats.Items.AddRange(DateFormats);
        foreach (string property in properties)
        {
            BindingSpec spec = BindingSpec.Of(component.DataBindings[property]);
            _specs[property] = spec;
            _original[property] = spec;
            _properties.Items.Add(property);
        }

        _properties.SelectedIndexChanged += (_, _) => ShowSelected();
        _binding.SelectedIndexChanged += (_, _) => Update(spec => _binding.SelectedItem is string item && item != "(none)" && item.IndexOf(" - ", StringComparison.Ordinal) is int dash and > 0
            ? spec with { Source = item[..dash], Member = item[(dash + 3)..] }
            : spec with { Source = null, Member = null });
        _updateMode.SelectedIndexChanged += (_, _) => Update(spec => spec with { UpdateMode = Enum.Parse<DataSourceUpdateMode>((string)_updateMode.SelectedItem!) });
        _nullValue.TextChanged += (_, _) => Update(spec => WithFormatting(spec with { NullValue = _nullValue.Text.Length == 0 ? null : _nullValue.Text }));
        _formatType.SelectedIndexChanged += (_, _) => Update(spec => WithFormatting(spec with { FormatString = FormatOf(_formatType.SelectedIndex) }));
        _decimals.ValueChanged += (_, _) => Update(spec => WithFormatting(spec with { FormatString = FormatOf(_formatType.SelectedIndex) }));
        _custom.TextChanged += (_, _) => Update(spec => WithFormatting(spec with { FormatString = FormatOf(_formatType.SelectedIndex) }));
        _dateFormats.SelectedIndexChanged += (_, _) => Update(spec => WithFormatting(spec with { FormatString = FormatOf(_formatType.SelectedIndex) }));

        // The property bound by default (Text, or the first bound one) is selected first.
        string first = properties.FirstOrDefault(p => _specs[p].Member is not null) ?? (properties.Contains("Text") ? "Text" : properties.FirstOrDefault() ?? "");
        _properties.SelectedItem = first;
    }

    /// <summary>The bindings changed (read after OK).</summary>
    public IReadOnlyDictionary<string, BindingSpec> Changed => _specs.Where(p => p.Value != _original[p.Key]).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

    /// <summary>
    ///  A binding uses its format and null value only with formatting enabled, so setting one enables it. Without
    ///  either, the binding keeps what its code says.
    /// </summary>
    private static BindingSpec WithFormatting(BindingSpec spec)
        => spec.FormatString.Length > 0 || spec.NullValue is not null ? spec with { FormattingEnabled = true } : spec;

    /// <summary>The format type of a format string: its index in <see cref="FormatTypes"/>.</summary>
    public static int FormatTypeOf(string format) => format switch
    {
        "" => 0,
        ['N' or 'n', .. var d] when IsDigits(d) => 1,
        ['C' or 'c', .. var d] when IsDigits(d) => 2,
        ['E' or 'e', .. var d] when IsDigits(d) => 4,
        _ when DateFormats.Contains(format) => 3,
        _ => 5,
    };

    private static bool IsDigits(string text) => text.All(char.IsAsciiDigit);

    /// <summary>A sample of the format: a number, or a date and time.</summary>
    public static string Sample(string format)
    {
        try
        {
            return FormatTypeOf(format) switch
            {
                0 => "-1234.5",
                3 => new DateTime(2026, 11, 17, 13, 45, 30).ToString(format, CultureInfo.CurrentCulture),
                5 => string.Format(CultureInfo.CurrentCulture, $"{{0:{format}}}", -1234.5678),
                _ => (-1234.5678).ToString(format, CultureInfo.CurrentCulture),
            };
        }
        catch (FormatException)
        {
            return "(not a valid format)";
        }
    }

    private string FormatOf(int formatType) => formatType switch
    {
        1 => $"N{_decimals.Value}",
        2 => $"C{_decimals.Value}",
        3 => _dateFormats.SelectedItem as string ?? "d",
        4 => $"E{_decimals.Value}",
        5 => _custom.Text,
        _ => "",
    };

    private string? Selected => _properties.SelectedItem as string;

    private void Update(Func<BindingSpec, BindingSpec> change)
    {
        if (_showing || Selected is not { } property)
        {
            return;
        }

        _specs[property] = change(_specs[property]);
        ShowDetails();
    }

    /// <summary>Shows the selected property's binding in the controls.</summary>
    private void ShowSelected()
    {
        if (Selected is not { } property)
        {
            return;
        }

        _showing = true;
        try
        {
            BindingSpec spec = _specs[property];
            _binding.SelectedItem = spec.Member is null ? "(none)" : $"{spec.Source} - {spec.Member}";
            _updateMode.SelectedItem = spec.UpdateMode.ToString();
            _nullValue.Text = spec.NullValue ?? "";
            int type = FormatTypeOf(spec.FormatString);
            _formatType.SelectedIndex = type;
            if (type is 1 or 2 or 4 && int.TryParse(spec.FormatString[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int places))
            {
                _decimals.Value = Math.Min(15, places);
            }

            _dateFormats.SelectedItem = type == 3 ? spec.FormatString : null;
            _custom.Text = type == 5 ? spec.FormatString : "";
        }
        finally
        {
            _showing = false;
        }

        ShowDetails();
    }

    /// <summary>The controls of the format type (decimal places, date formats, custom format) and the sample.</summary>
    private void ShowDetails()
    {
        bool bound = Selected is { } property && _specs[property].Member is not null;
        int type = _formatType.SelectedIndex;
        _updateMode.Enabled = bound;
        _formatType.Enabled = bound;
        _nullValue.Enabled = bound;
        _decimals.Visible = type is 1 or 2 or 4;
        _dateFormats.Visible = type == 3;
        _custom.Visible = type == 5;
        _detailLabel.Text = type switch
        {
            1 or 2 or 4 => "Decimal places:",
            3 => "Date and time format:",
            5 => "Custom format:",
            _ => "",
        };
        _sample.Text = Selected is { } selected ? Sample(_specs[selected].FormatString) : "";
    }
}
