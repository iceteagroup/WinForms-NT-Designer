// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Windows.Forms;
using System.Windows.Forms.Design;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>A property the Application Settings dialog lists: its name, type, the setting it is bound to, and its value as text.</summary>
internal sealed record SettingsBindingRow(string Property, Type Type, string? Bound, string CurrentText, string? UnboundValueCode);

/// <summary>What the Application Settings dialog changed: properties bound to another setting (null: none), and the settings it created.</summary>
internal sealed record SettingsBindings(IReadOnlyList<(string Property, string? Setting, string? UnboundValueCode)> Changes, IReadOnlyList<NewSetting> NewSettings);

/// <summary>
///  (ApplicationSettings)'s (PropertyBinding), as is usual: the Application Settings dialog of a component.
///  It is the designer's: only the designer knows the project's settings and its files.
/// </summary>
internal sealed class ApplicationSettingsEditor(string componentName, IReadOnlyList<SettingsBindingRow> rows, IReadOnlyList<(string Name, Type Type)> settings) : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        using ApplicationSettingsDialog dialog = new(componentName, rows, settings);
        DialogResult result = provider.GetService(typeof(IWindowsFormsEditorService)) is IWindowsFormsEditorService service ? service.ShowDialog(dialog) : dialog.ShowDialog();
        return result == DialogResult.OK && dialog.Result is { Changes.Count: > 0 } changed ? changed : null;
    }
}

/// <summary>"Application Settings for 'textBox1'": a setting per property, (New...) creates one.</summary>
internal sealed class ApplicationSettingsDialog : Form
{
    internal const string New = "(New...)";

    private readonly IReadOnlyList<SettingsBindingRow> _rows;
    private readonly List<(string Name, Type Type)> _settings;
    private readonly List<NewSetting> _created = [];
    private readonly Dictionary<string, ComboBox> _choices = new(StringComparer.Ordinal);

    /// <summary>The list that is open (a combo box tells its selection before it hides its list).</summary>
    private ComboBox? _dropped;

    /// <summary>(New...) was chosen from the open list of this combo box: its dialog is shown once the list has closed.</summary>
    private ComboBox? _newOnClose;

    public SettingsBindings? Result { get; private set; }

    public ApplicationSettingsDialog(string componentName, IReadOnlyList<SettingsBindingRow> rows, IReadOnlyList<(string Name, Type Type)> settings)
    {
        _rows = rows;
        _settings = [.. settings];
        Text = $"Application Settings for '{componentName}'";
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(440, 360);
        MinimumSize = Size;

        Label prompt = new() { Text = "Bind properties to application settings:", Bounds = new Rectangle(12, 12, 416, 18), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        Panel list = new() { Name = "properties", Bounds = new Rectangle(12, 34, 416, 279), AutoScroll = true, BorderStyle = BorderStyle.FixedSingle, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        int y = 4;
        foreach (SettingsBindingRow row in rows)
        {
            Label name = new() { Text = row.Property, Bounds = new Rectangle(6, y + 3, 170, 18) };
            ComboBox choice = new() { Name = "setting" + row.Property, Bounds = new Rectangle(180, y, 210, 23), DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            Fill(choice, row);
            choice.SelectedItem = row.Bound ?? DocumentHost.NoSetting;
            choice.Tag = choice.SelectedItem;
            choice.SelectedIndexChanged += (_, _) => Chosen(choice, row);
            choice.DropDown += (_, _) => _dropped = choice;
            choice.DropDownClosed += (_, _) => ListClosed(choice, row);
            _choices[row.Property] = choice;
            list.Controls.Add(name);
            list.Controls.Add(choice);
            y += 29;
        }

        Button ok = new() { Name = "ok", Text = "OK", DialogResult = DialogResult.OK, Bounds = new Rectangle(272, 325, 75, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Button cancel = new() { Name = "cancel", Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(353, 325, 75, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Controls.AddRange([prompt, list, ok, cancel]);
        AcceptButton = ok;
        CancelButton = cancel;
        ok.Click += (_, _) => Result = Changes();
    }

    /// <summary>A property's list: "(none)", the settings of its type, "(New...)".</summary>
    private void Fill(ComboBox choice, SettingsBindingRow row)
    {
        choice.Items.Clear();
        choice.Items.Add(DocumentHost.NoSetting);
        foreach ((string name, Type type) in _settings.Where(s => s.Type == row.Type).OrderBy(s => s.Name, StringComparer.Ordinal))
        {
            choice.Items.Add(name);
        }

        choice.Items.Add(New);
    }

    /// <summary>(New...) chosen: the New Application Setting dialog; the setting it makes is offered to the properties of its type.</summary>
    private void Chosen(ComboBox choice, SettingsBindingRow row)
    {
        if (!Equals(choice.SelectedItem, New))
        {
            choice.Tag = choice.SelectedItem;
            return;
        }

        // Chosen from the open list: the dialog is shown once the list has closed. Shown from here, it went under the
        // list, which stayed open and took its clicks.
        if (_dropped == choice)
        {
            _newOnClose = choice;
            return;
        }

        CreateSetting(choice, row);
    }

    /// <summary>A list closed: the dialog of the (New...) chosen in it, now that nothing is over it.</summary>
    private void ListClosed(ComboBox choice, SettingsBindingRow row)
    {
        _dropped = null;
        if (_newOnClose == choice)
        {
            _newOnClose = null;
            // Here, not posted: the designer streams a dialog shown while the press that shows it is given.
            CreateSetting(choice, row);
        }
    }

    /// <summary>The New Application Setting dialog of (New...); the setting it makes is offered to the properties of its type.</summary>
    private void CreateSetting(ComboBox choice, SettingsBindingRow row)
    {
        if (IsDisposed || !Equals(choice.SelectedItem, New))
        {
            return;
        }

        using NewSettingDialog dialog = new(row, [.. _settings.Select(s => s.Name)]);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Setting is not { } setting)
        {
            choice.SelectedItem = choice.Tag;
            return;
        }

        _created.Add(setting);
        _settings.Add((setting.Name, row.Type));
        foreach (SettingsBindingRow other in _rows.Where(r => r.Type == row.Type))
        {
            ComboBox list = _choices[other.Property];
            object? selected = list == choice ? setting.Name : list.SelectedItem;
            Fill(list, other);
            list.SelectedItem = selected;
            list.Tag = selected;
        }
    }

    private SettingsBindings Changes()
    {
        List<(string, string?, string?)> changes = [];
        foreach (SettingsBindingRow row in _rows)
        {
            string? chosen = _choices[row.Property].SelectedItem is string s && s != DocumentHost.NoSetting && s != New ? s : null;
            if (!string.Equals(chosen, row.Bound, StringComparison.Ordinal))
            {
                changes.Add((row.Property, chosen, row.UnboundValueCode));
            }
        }

        // Only the settings something is bound to are created (one made and then not chosen is left out).
        HashSet<string> used = [.. changes.Select(c => c.Item2).OfType<string>()];
        return new SettingsBindings(changes, [.. _created.Where(c => used.Contains(c.Name))]);
    }
}

/// <summary>"New Application Setting": the default value, the name and the scope, as is usual.</summary>
internal sealed class NewSettingDialog : Form
{
    private readonly TextBox _default;
    private readonly TextBox _name;
    private readonly ComboBox _scope;
    private readonly Label _error;
    private readonly SettingsBindingRow _row;
    private readonly HashSet<string> _existing;

    public NewSetting? Setting { get; private set; }

    public NewSettingDialog(SettingsBindingRow row, IReadOnlyList<string> existing)
    {
        _row = row;
        _existing = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        Text = "New Application Setting";
        FormBorderStyle = FormBorderStyle.Sizable;
        SizeGripStyle = SizeGripStyle.Hide;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(360, 160);
        MinimumSize = Size;
        // A real width: Form.UpdateMaximumSize, as in .NET, takes a 0 width as the limit and shrinks the dialog to it.
        MaximumSize = new Size(4096, Height);

        string name = row.Property;
        for (int n = 1; _existing.Contains(name); n++)
        {
            name = row.Property + n;
        }

        Controls.Add(new Label { Text = "DefaultValue:", Bounds = new Rectangle(12, 15, 90, 18) });
        _default = new TextBox { Name = "defaultValue", Text = row.CurrentText, Bounds = new Rectangle(106, 12, 242, 23), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        Controls.Add(new Label { Text = "Name:", Bounds = new Rectangle(12, 44, 90, 18) });
        _name = new TextBox { Name = "name", Text = name, Bounds = new Rectangle(106, 41, 242, 23), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        Controls.Add(new Label { Text = "Scope:", Bounds = new Rectangle(12, 73, 90, 18) });
        _scope = new ComboBox { Name = "scope", Bounds = new Rectangle(106, 70, 242, 23), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, DropDownStyle = ComboBoxStyle.DropDownList };
        _scope.Items.AddRange(["User", "Application"]);
        _scope.SelectedIndex = 0;
        _error = new Label { Name = "error", Bounds = new Rectangle(12, 99, 336, 18), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, ForeColor = SystemColors.GrayText };
        Button ok = new() { Name = "ok", Text = "OK", Bounds = new Rectangle(192, 125, 75, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Button cancel = new() { Name = "cancel", Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(273, 125, 75, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Controls.AddRange([_default, _name, _scope, _error, ok, cancel]);
        AcceptButton = ok;
        CancelButton = cancel;
        ok.Click += (_, _) => Accept();
    }

    private void Accept()
    {
        string name = _name.Text.Trim();
        if (!Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(name))
        {
            _error.Text = "The name must be an identifier (letters, digits and _).";
            return;
        }

        if (_existing.Contains(name))
        {
            _error.Text = $"There is a setting named {name} already.";
            return;
        }

        // The default value as the property's type reads it, so the setting's class can be built.
        try
        {
            TypeDescriptor.GetConverter(_row.Type).ConvertFromInvariantString(_default.Text);
        }
        catch (Exception ex) when (ex is NotSupportedException or FormatException or ArgumentException)
        {
            _error.Text = $"\"{_default.Text}\" is not a value of {_row.Type.Name}.";
            return;
        }

        Setting = new NewSetting(name, _row.Type.FullName!, _default.Text, UserScope: _scope.SelectedIndex == 0);
        DialogResult = DialogResult.OK;
    }
}
