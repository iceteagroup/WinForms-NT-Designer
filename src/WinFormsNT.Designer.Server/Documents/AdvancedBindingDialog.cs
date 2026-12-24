// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Globalization;
using System.Windows.Forms;
using System.Windows.Forms.Design;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>One property's binding as the Advanced dialog edits it; a null <see cref="Member"/> is no binding.</summary>
internal sealed record BindingSpec(string? Source, string? Member, DataSourceUpdateMode UpdateMode, object? NullValue, string FormatString, bool FormattingEnabled = true)
{
    public static BindingSpec None { get; } = new(null, null, DataSourceUpdateMode.OnValidation, null, "");

    /// <summary>The project type of the member, when the binding needs a new BindingSource on it.</summary>
    public Type? NewSourceType { get; init; }

    public ControlUpdateMode ControlUpdateMode { get; init; } = ControlUpdateMode.OnPropertyChanged;

    /// <summary>The format provider: a culture, as a rule; null is the current culture.</summary>
    public IFormatProvider? FormatInfo { get; init; }

    /// <summary>What the source gets for the null value; null is the default (which depends on the member's type).</summary>
    public SetValue? DataSourceNull { get; init; }

    public bool IsBound => Member is not null && (Source is not null || NewSourceType is not null);

    public static BindingSpec Of(Binding? binding) => binding is null
        ? None
        : new(binding.DataSource is IComponent { Site.Name: { } source } ? source : null, binding.BindingMemberInfo.BindingMember, binding.DataSourceUpdateMode, binding.NullValue, binding.FormatString ?? "", binding.FormattingEnabled)
        {
            ControlUpdateMode = binding.ControlUpdateMode,
            FormatInfo = binding.FormatInfo,
            DataSourceNull = TypeDescriptor.GetProperties(binding)[nameof(Binding.DataSourceNullValue)]?.ShouldSerializeValue(binding) == true ? new SetValue(binding.DataSourceNullValue) : null,
        };

    /// <summary>A value that is set, null too.</summary>
    internal sealed record SetValue(object? Value);
}

/// <summary>What the Advanced dialog changed: the bindings it changed, by property (DB.3).</summary>
internal sealed record AdvancedBindings(IReadOnlyDictionary<string, BindingSpec> Changed);

/// <summary>The (DataBindings) "(Advanced)" row's editor: the Formatting and Advanced Binding dialog (DB.3).</summary>
internal sealed class AdvancedBindingEditor(IBindableComponent component, IReadOnlyList<string> properties, IReadOnlyList<(string Name, IComponent Component)> instances, IReadOnlyList<Type> projectTypes) : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        using AdvancedBindingDialog dialog = new(component, properties, instances, projectTypes);
        DialogResult result = provider.GetService(typeof(IWindowsFormsEditorService)) is IWindowsFormsEditorService service ? service.ShowDialog(dialog) : dialog.ShowDialog();
        return result == DialogResult.OK && dialog.Changed.Count > 0 ? new AdvancedBindings(dialog.Changed) : value;
    }
}

/// <summary>
///  Formatting and Advanced Binding, as Visual Studio's (written for this designer): the bindable properties on
///  the left; for the one selected, its binding (a member of one of the form's sources, or of a project type, which
///  adds a BindingSource), the update modes, the format type with a sample, the null values, the culture, and decimal
///  places, a date and time format or a custom format. Visual Studio's has no control update mode, data source null
///  value and culture.
/// </summary>
internal sealed class AdvancedBindingDialog : Form
{
    /// <summary>The format types, in Visual Studio's order.</summary>
    public static readonly string[] FormatTypes = ["No Formatting", "Numeric", "Currency", "Date Time", "Scientific", "Custom"];

    /// <summary>The date and time formats offered (standard format strings).</summary>
    public static readonly string[] DateFormats = ["d", "D", "f", "F", "g", "G", "t", "T", "M", "Y"];

    /// <summary>What each format type is for, in the order of <see cref="FormatTypes"/>.</summary>
    private static readonly string[] s_explanations =
    [
        "The value is shown as the source has it.",
        "Specify the format for numeric values.",
        "Specify the format for monetary values.",
        "Specify the format for date and time values.",
        "Specify the format for values in scientific notation.",
        "Type a custom format string.",
    ];

    private const string NoBinding = "(none)";
    private const string DefaultNull = "(default)";
    private const string NullText = "(null)";

    /// <summary>The members offered, by the text of the binding list.</summary>
    private readonly Dictionary<string, (string? Source, Type? NewSourceType, PropertyDescriptor Member)> _members = new(StringComparer.Ordinal);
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
    private readonly ComboBox _controlUpdateMode;
    private readonly ComboBox _dataSourceNull;
    private readonly ComboBox _culture;
    private readonly Label _explanation;
    private readonly Button _ok;
    private bool _showing;

    public AdvancedBindingDialog(IBindableComponent component, IReadOnlyList<string> properties, IReadOnlyList<(string Name, IComponent Component)> instances, IReadOnlyList<Type>? projectTypes = null)
    {
        Text = "Formatting and Advanced Binding";
        FormBorderStyle = FormBorderStyle.Sizable;
        ClientSize = new Size(680, 460);
        MinimumSize = Size;
        MinimizeBox = false;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterParent;

        const AnchorStyles Wide = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        const AnchorStyles Tall = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
        _properties = new ListBox { Name = "properties", Bounds = new Rectangle(12, 30, 180, 382), Anchor = Tall, IntegralHeight = false };
        _binding = new ComboBox { Name = "binding", Bounds = new Rectangle(210, 30, 458, 23), Anchor = Wide, DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 16 };
        _updateMode = new ComboBox { Name = "updateMode", Bounds = new Rectangle(210, 82, 221, 23), DropDownStyle = ComboBoxStyle.DropDownList };
        _controlUpdateMode = new ComboBox { Name = "controlUpdateMode", Bounds = new Rectangle(447, 82, 221, 23), Anchor = Wide, DropDownStyle = ComboBoxStyle.DropDownList };
        _explanation = new Label { Name = "explanation", Bounds = new Rectangle(210, 118, 458, 20), Anchor = Wide, AutoEllipsis = true };
        _formatType = new ListBox { Name = "formatType", Bounds = new Rectangle(210, 164, 120, 248), Anchor = Tall, IntegralHeight = false };
        _sample = new Label { Name = "sample", Bounds = new Rectangle(345, 164, 323, 23), Anchor = Wide, BorderStyle = BorderStyle.FixedSingle, TextAlign = ContentAlignment.MiddleLeft };
        _nullValue = new TextBox { Name = "nullValue", Bounds = new Rectangle(345, 214, 154, 23) };
        _dataSourceNull = new ComboBox { Name = "dataSourceNull", Bounds = new Rectangle(514, 214, 154, 23), Anchor = Wide };
        _culture = new ComboBox { Name = "culture", Bounds = new Rectangle(345, 264, 323, 23), Anchor = Wide, DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 16 };
        _detailLabel = new Label { Bounds = new Rectangle(345, 294, 323, 20) };
        _decimals = new NumericUpDown { Name = "decimals", Bounds = new Rectangle(345, 314, 80, 23), Minimum = 0, Maximum = 15, Value = 2 };
        _custom = new TextBox { Name = "custom", Bounds = new Rectangle(345, 314, 323, 23), Anchor = Wide };
        _dateFormats = new ListBox { Name = "dateFormats", Bounds = new Rectangle(345, 314, 323, 98), Anchor = Wide | AnchorStyles.Bottom, IntegralHeight = false, FormattingEnabled = true };
        _ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Name = "ok", Bounds = new Rectangle(512, 424, 75, 26), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Button cancel = new() { Text = "Cancel", DialogResult = DialogResult.Cancel, Name = "cancel", Bounds = new Rectangle(593, 424, 75, 26), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Controls.AddRange([
            new Label { Text = "Property:", Bounds = new Rectangle(12, 10, 180, 20) }, _properties,
            new Label { Text = "Binding:", Bounds = new Rectangle(210, 10, 458, 20) }, _binding,
            new Label { Text = "Data Source Update Mode:", Bounds = new Rectangle(210, 62, 221, 20) }, _updateMode,
            new Label { Text = "Control Update Mode:", Bounds = new Rectangle(447, 62, 221, 20) }, _controlUpdateMode,
            _explanation,
            new Label { Text = "Format type:", Bounds = new Rectangle(210, 144, 120, 20) }, _formatType,
            new Label { Text = "Sample:", Bounds = new Rectangle(345, 144, 323, 20) }, _sample,
            new Label { Text = "Null value:", Bounds = new Rectangle(345, 194, 154, 20) }, _nullValue,
            new Label { Text = "Data source null value:", Bounds = new Rectangle(514, 194, 154, 20) }, _dataSourceNull,
            new Label { Text = "Culture:", Bounds = new Rectangle(345, 244, 323, 20) }, _culture,
            _detailLabel, _decimals, _custom, _dateFormats, _ok, cancel]);
        AcceptButton = _ok;
        CancelButton = cancel;

        // The form's sources, then the project's types.
        _binding.Items.Add(NoBinding);
        foreach ((string name, IComponent source) in instances)
        {
            AddMembers(name, name, null, source);
        }

        foreach (Type type in projectTypes ?? [])
        {
            AddMembers($"{type.FullName} (new source)", null, type, type);
        }

        _controlUpdateMode.Items.AddRange([nameof(ControlUpdateMode.OnPropertyChanged), nameof(ControlUpdateMode.Never)]);
        _dataSourceNull.Items.AddRange([DefaultNull, NullText]);
        _culture.Items.Add(new CultureItem(null));
        foreach (CultureInfo culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures).OrderBy(c => c.DisplayName, StringComparer.CurrentCulture))
        {
            _culture.Items.Add(new CultureItem(culture));
        }

        // The date formats as samples of themselves.
        _dateFormats.Format += (_, e) => e.Value = Sample((string)e.ListItem!, SelectedSpec?.FormatInfo);
        _updateMode.Items.AddRange([nameof(DataSourceUpdateMode.OnValidation), nameof(DataSourceUpdateMode.OnPropertyChanged), nameof(DataSourceUpdateMode.Never)]);
        _formatType.Items.AddRange(FormatTypes);
        foreach (string property in properties)
        {
            BindingSpec spec = BindingSpec.Of(component.DataBindings[property]);
            _specs[property] = spec;
            _original[property] = spec;
            _properties.Items.Add(property);
        }

        _properties.SelectedIndexChanged += (_, _) => ShowSelected();
        _binding.SelectedIndexChanged += (_, _) => Update(spec => _binding.SelectedItem is string item && _members.TryGetValue(item, out (string? Source, Type? NewSourceType, PropertyDescriptor Member) m)
            ? spec with { Source = m.Source, NewSourceType = m.NewSourceType, Member = m.Member.Name }
            : spec with { Source = null, NewSourceType = null, Member = null });
        _controlUpdateMode.SelectedIndexChanged += (_, _) => Update(spec => spec with { ControlUpdateMode = Enum.Parse<ControlUpdateMode>((string)_controlUpdateMode.SelectedItem!) });
        _dataSourceNull.TextChanged += (_, _) => ChangeDataSourceNull();
        _culture.SelectedIndexChanged += (_, _) =>
        {
            Update(spec => WithFormatting(spec with { FormatInfo = (_culture.SelectedItem as CultureItem)?.Provider }));
            ShowDateFormats();
        };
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
    ///  A binding uses its format, culture and null value only with formatting enabled, so setting one enables it. Without
    ///  any, the binding keeps what its code says.
    /// </summary>
    private static BindingSpec WithFormatting(BindingSpec spec)
        => spec.FormatString.Length > 0 || spec.NullValue is not null || spec.FormatInfo is not null ? spec with { FormattingEnabled = true } : spec;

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

    private void AddMembers(string prefix, string? source, Type? type, object list)
    {
        foreach (PropertyDescriptor member in ListBindingHelper.GetListItemProperties(list))
        {
            string text = $"{prefix} - {member.Name}";
            _members[text] = (source, type, member);
            _binding.Items.Add(text);
        }
    }

    /// <summary>A culture of the list; null is the current one. A provider of the code that is no culture has its type's name.</summary>
    private sealed record CultureItem(IFormatProvider? Provider)
    {
        public override string ToString() => Provider switch
        {
            null => "(current culture)",
            CultureInfo { Name: "" } culture => culture.DisplayName,
            CultureInfo culture => $"{culture.DisplayName} [{culture.Name}]",
            _ => Provider.GetType().Name,
        };
    }

    /// <summary>
    ///  The data source null value typed, as a value of the member's type; text that is none is explained and keeps
    ///  the dialog open.
    /// </summary>
    private void ChangeDataSourceNull()
    {
        if (_showing || SelectedSpec is null)
        {
            return;
        }

        string text = _dataSourceNull.Text;
        Type type = _binding.SelectedItem is string item && _members.TryGetValue(item, out (string? Source, Type? NewSourceType, PropertyDescriptor Member) m) ? m.Member.PropertyType : typeof(string);
        BindingSpec.SetValue? value;
        try
        {
            value = text switch
            {
                DefaultNull or "" => null,
                NullText => new(null),
                _ when type == typeof(string) || type == typeof(object) => new(text),
                _ => new(TypeDescriptor.GetConverter(type).ConvertFromString(text)),
            };
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or NotSupportedException or InvalidCastException or OverflowException)
        {
            _explanation.Text = $"The data source null value is not a valid {(Nullable.GetUnderlyingType(type) ?? type).Name}.";
            _ok.Enabled = false;
            return;
        }

        Update(spec => spec with { DataSourceNull = value });
    }

    private void ShowDateFormats()
    {
        bool showing = _showing;
        _showing = true;
        object? selected = _dateFormats.SelectedItem;
        _dateFormats.Items.Clear();
        _dateFormats.Items.AddRange(DateFormats);
        _dateFormats.SelectedItem = selected;
        _showing = showing;
    }

    /// <summary>A sample of the format: a number, or a date and time.</summary>
    public static string Sample(string format, IFormatProvider? provider = null)
    {
        provider ??= CultureInfo.CurrentCulture;
        try
        {
            return FormatTypeOf(format) switch
            {
                0 => "-1234.5",
                3 => new DateTime(2026, 11, 17, 13, 45, 30).ToString(format, provider),
                5 => string.Format(provider, $"{{0:{format}}}", -1234.5678),
                _ => (-1234.5678).ToString(format, provider),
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

    private BindingSpec? SelectedSpec => Selected is { } property ? _specs[property] : null;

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
            _binding.SelectedItem = spec.Member is null
                ? NoBinding
                : _members.FirstOrDefault(m => m.Value.Source == spec.Source && m.Value.NewSourceType == spec.NewSourceType && m.Value.Member.Name == spec.Member).Key;
            _updateMode.SelectedItem = spec.UpdateMode.ToString();
            _controlUpdateMode.SelectedItem = spec.ControlUpdateMode.ToString();
            _nullValue.Text = Convert.ToString(spec.NullValue, CultureInfo.CurrentCulture) ?? "";
            _dataSourceNull.Text = spec.DataSourceNull switch
            {
                null => DefaultNull,
                { Value: null } => NullText,
                { Value: { } value } => TypeDescriptor.GetConverter(value).ConvertToString(value) ?? "",
            };
            CultureItem culture = new(spec.FormatInfo);
            if (!_culture.Items.Contains(culture))
            {
                _culture.Items.Add(culture);
            }

            _culture.SelectedItem = culture;
            ShowDateFormats();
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
        bool bound = SelectedSpec is { IsBound: true };
        int type = _formatType.SelectedIndex;
        _updateMode.Enabled = bound;
        _formatType.Enabled = bound;
        _controlUpdateMode.Enabled = bound;
        _nullValue.Enabled = bound;
        _dataSourceNull.Enabled = bound;
        _culture.Enabled = bound;
        _explanation.Text = bound && type >= 0 ? s_explanations[type] : "";
        _ok.Enabled = true;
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
        _sample.Text = Selected is { } selected ? Sample(_specs[selected].FormatString, _specs[selected].FormatInfo) : "";
    }
}
