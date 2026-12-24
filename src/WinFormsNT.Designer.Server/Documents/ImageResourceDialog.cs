// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Drawing.Imaging;
using System.Drawing.Svg;
using System.Globalization;
using System.Windows.Forms;
using System.Windows.Forms.Design;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>What the image dialog chose.</summary>
internal abstract record ImageChoice
{
    /// <summary>No image: the property is reset and a local image leaves the .resx.</summary>
    public sealed record None : ImageChoice;

    /// <summary>A local image (the form's .resx), with the file's bytes when it was imported (null keeps the one there).</summary>
    public sealed record Local(byte[]? Bytes) : ImageChoice;

    /// <summary>
    ///  An image of a project resource file by name; <paramref name="Imported"/> are the bytes of a new one.
    ///  <paramref name="File"/> is the resource file (it need not exist yet); null for a name the code reads
    ///  from a class that is none of this project's resource files (another assembly's resources).
    /// </summary>
    public sealed record Project(string Name, byte[]? Imported, string? File = null) : ImageChoice;
}

/// <summary>
///  The image properties' editor, as Visual Studio's "Select Resource": a local resource (the image kept in the
///  form's .resx) or one of the project's resource file by name, with Import (a file of the project's folder or a full
///  path) and Clear. It is the designer's, not winforms-nt's: only the designer knows the project and its files. The
///  dialog is a winforms-nt form, streamed as a modal editor surface.
/// </summary>
internal sealed class ImageResourceEditor(DesignerFile? file, string resxKey, ImageChoice current) : UITypeEditor
{
    /// <summary>Whether the property holds an image (Image, Bitmap, Icon): it gets this editor.</summary>
    public static bool IsImage(Type type) => typeof(Image).IsAssignableFrom(type) || type == typeof(Icon);

    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        if (file is null)
        {
            return value;
        }

        // The project's resource files, as the usual picker lists them; a project that has none is offered the one
        // an import creates.
        string? project = ProjectResources.ProjectDirectory(file.DesignerPath);
        List<(string Path, string? Text)> files = [.. file.ProjectResourceFiles().Select(f => (f.Path, (string?)f.Text))];
        if (files.Count == 0 && project is not null)
        {
            files.Add((ProjectResources.FirstPath(project), null));
        }

        using ImageResourceDialog dialog = new(file, resxKey, project, files, current, value as Image);
        DialogResult result = provider.GetService(typeof(IWindowsFormsEditorService)) is IWindowsFormsEditorService service ? service.ShowDialog(dialog) : dialog.ShowDialog();
        return result == DialogResult.OK && dialog.Choice != current ? dialog.Choice : value;
    }
}

/// <summary>
///  The dialog of <see cref="ImageResourceEditor"/>. Layout in a 520 x 392 client area. Images are raster (PNG, JPEG,
///  BMP, GIF, ICO) or vector (SVG, WMF, EMF), as System.Drawing.Managed reads them; a local SVG can be tinted (its
///  <c>TintColor</c>, stored in its bytes).
/// </summary>
internal sealed class ImageResourceDialog : Form
{
    private readonly DesignerFile _file;
    private readonly List<(string Path, string? Text)> _files;
    private readonly ComboBox _fileList;
    private readonly ImageChoice _current;
    private readonly RadioButton _local;
    private readonly RadioButton _project;
    private readonly ListBox _names;
    private readonly PictureBox _preview;
    private readonly TextBox _importPath;
    private readonly Label _error;
    private readonly Dictionary<(string File, string Name), Image> _projectImages = [];
    private readonly Dictionary<string, List<string>> _fileNames = new(StringComparer.Ordinal);
    private byte[]? _localBytes;
    private bool _localCleared;
    private (string Name, byte[] Bytes, string File)? _projectImport;
    private readonly ComboBox _tint;
    private Color _tintColor;
    private bool _tintChanged;

    /// <summary>The tints offered (any other is typed: a color name or #RRGGBB).</summary>
    public static readonly string[] Tints = ["(none)", "Black", "White", "DimGray", "Gray", "Firebrick", "DarkOrange", "Goldenrod", "ForestGreen", "Teal", "SteelBlue", "RoyalBlue", "MediumPurple"];

    public ImageResourceDialog(DesignerFile file, string resxKey, string? project, IReadOnlyList<(string Path, string? Text)> files, ImageChoice current, Image? image)
    {
        _file = file;
        _files = [.. files];
        _current = current;
        Text = "Select Resource";
        FormBorderStyle = FormBorderStyle.Sizable;
        ClientSize = new Size(520, 392);
        MinimumSize = Size;
        MinimizeBox = false;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterParent;

        _local = new RadioButton { Text = "Local resource:", Name = "local", Bounds = new Rectangle(12, 10, 200, 22) };
        Button localImport = new() { Text = "Import...", Name = "localImport", Bounds = new Rectangle(32, 36, 80, 26) };
        Button clear = new() { Text = "Clear", Name = "clear", Bounds = new Rectangle(118, 36, 80, 26) };
        _project = new RadioButton { Text = "Project resource file:", Name = "project", Bounds = new Rectangle(12, 74, 220, 22) };
        ComboBox file1 = _fileList = new() { Name = "resourceFile", Bounds = new Rectangle(32, 100, 200, 23), DropDownStyle = ComboBoxStyle.DropDownList };
        _names = new ListBox { Name = "names", Bounds = new Rectangle(32, 128, 200, 152), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left, IntegralHeight = false };
        ImageRows.Show(_names, i => _names.Items[i] is string name && SelectedFile is { } of && _projectImages.TryGetValue((of, name), out Image? shown) ? shown : null);
        Button projectImport = new() { Text = "Import...", Name = "projectImport", Bounds = new Rectangle(32, 286, 80, 26), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        _preview = new PictureBox { Name = "preview", Bounds = new Rectangle(250, 10, 258, 270), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle };
        Label fileLabel = new() { Text = "File to import:", Bounds = new Rectangle(250, 290, 90, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        _importPath = new TextBox { Name = "importPath", Bounds = new Rectangle(340, 288, 168, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        Label tintLabel = new() { Text = "SVG tint:", Bounds = new Rectangle(250, 322, 90, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        _tint = new ComboBox { Name = "tint", Bounds = new Rectangle(340, 320, 168, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, DropDownStyle = ComboBoxStyle.DropDown };
        _tint.Items.AddRange(Tints);
        _error = new Label { Name = "error", Bounds = new Rectangle(12, 354, 330, 30), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, ForeColor = Color.Firebrick };
        Button ok = new() { Text = "OK", DialogResult = DialogResult.OK, Name = "ok", Bounds = new Rectangle(352, 356, 75, 26), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Button cancel = new() { Text = "Cancel", DialogResult = DialogResult.Cancel, Name = "cancel", Bounds = new Rectangle(433, 356, 75, 26), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Controls.AddRange([_local, localImport, clear, _project, file1, _names, projectImport, _preview, fileLabel, _importPath, tintLabel, _tint, _error, ok, cancel]);
        AcceptButton = ok;
        CancelButton = cancel;

        // A window of the system: Import... opens the Open dialog, as is usual; the path box is a streamed
        // dialog's only.
        _picks = ImageFilePicker.Available;
        fileLabel.Visible = !_picks;
        _importPath.Visible = !_picks;

        // Every resource file of the project is listed, as is usual's picker; a project without one is offered
        // Resource1.resx, which the first import creates with its class. Outside a project there is none.
        if (_files.Count == 0)
        {
            _project.Enabled = false;
            file1.Enabled = false;
            projectImport.Enabled = false;
        }
        else
        {
            foreach ((string path, _) in _files)
            {
                file1.Items.Add(Path.GetRelativePath(project ?? Path.GetDirectoryName(path)!, path));
            }

            // The file the code reads from; else the first.
            int of = current is ImageChoice.Project { File: { } currentFile } ? _files.FindIndex(f => string.Equals(f.Path, currentFile, StringComparison.OrdinalIgnoreCase)) : -1;
            file1.SelectedIndex = Math.Max(0, of);
            ListNames();
            file1.SelectedIndexChanged += (_, _) =>
            {
                ListNames();
                Show();
            };
        }

        _local.Checked = current is not ImageChoice.Project;
        _project.Checked = current is ImageChoice.Project;
        if (current is ImageChoice.Project { Name: var selected })
        {
            if (((ImageChoice.Project)current).File is not null && SelectedFile is { } shown && string.Equals(shown, ((ImageChoice.Project)current).File, StringComparison.OrdinalIgnoreCase) && _names.Items.Contains(selected))
            {
                _names.SelectedItem = selected;
            }
            else
            {
                // The code names a resource no file of this project has (another assembly's resources, a file that
                // is gone): it is kept unless something else is chosen.
                _error.Text = $"\"{selected}\" is not in a resource file of this project: it is kept unless another image is chosen.";
            }
        }

        _preview.Image = image;
        _local.CheckedChanged += (_, _) => Show();
        _names.SelectedIndexChanged += (_, _) =>
        {
            if (_names.SelectedItem is string name)
            {
                _project.Checked = true;
            }

            Show();
        };
        localImport.Click += (_, _) =>
        {
            if (Picked() && ReadImport() is { } bytes)
            {
                _localBytes = bytes;
                _localCleared = false;
                _local.Checked = true;
                Show();
            }
        };
        clear.Click += (_, _) =>
        {
            _localBytes = null;
            _localCleared = true;
            _local.Checked = true;
            Show();
        };
        projectImport.Click += (_, _) =>
        {
            if (Picked() && ReadImport() is { } bytes)
            {
                // One import a dialog: an earlier one leaves the list it was put in.
                if (_projectImport is { } earlier)
                {
                    _fileNames[earlier.File].Remove(earlier.Name);
                    _projectImages.Remove((earlier.File, earlier.Name));
                }

                string into = _files[_fileList.SelectedIndex].Path;
                ListNames();
                string name = ResourceName(Path.GetFileNameWithoutExtension(_importPath.Text));
                _projectImport = (name, bytes, into);
                _projectImages[(into, name)] = Image.FromStream(new MemoryStream(bytes));
                _fileNames[into].Add(name);
                ListNames();
                _names.SelectedItem = name;
                _project.Checked = true;
                Show();
            }
        };
        _localImage = image;
        _ = resxKey;

        // The tint of a local SVG: its current one, changed from the list or typed (a name or #RRGGBB).
        _tintColor = image is SvgImage svg ? svg.TintColor : Color.Empty;
        _tint.Text = TintText(_tintColor);
        _tint.SelectedIndexChanged += (_, _) => SetTint(_tint.Text);
        _tint.TextChanged += (_, _) => SetTint(_tint.Text);
        Show();
    }

    /// <summary>A tint as the list shows it: "(none)", or the color as its converter writes it, by a name of the list where one is that color.</summary>
    public static string TintText(Color color)
    {
        TypeConverter converter = TypeDescriptor.GetConverter(typeof(Color));
        return color.IsEmpty ? Tints[0]
            : !color.IsNamedColor && Tints.Skip(1).FirstOrDefault(n => ((Color)converter.ConvertFromInvariantString(n)!).ToArgb() == color.ToArgb()) is { } name ? name
            : converter.ConvertToInvariantString(color)!;
    }

    /// <summary>The tint of a text: "(none)" or empty is no tint; else the color its converter reads (a name, #RRGGBB, "70, 130, 180"); null when it reads none.</summary>
    public static Color? ParseTint(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || text == Tints[0])
        {
            return Color.Empty;
        }

        try
        {
            return TypeDescriptor.GetConverter(typeof(Color)).ConvertFromInvariantString(text) is Color { IsEmpty: false } color
                && (!color.IsNamedColor || color.IsKnownColor) ? color : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private void SetTint(string text)
    {
        if (ParseTint(text) is not { } tint)
        {
            _error.Text = $"\"{text}\" is not a color: a name (SteelBlue) or #RRGGBB.";
            return;
        }

        _error.Text = "";
        if (tint != _tintColor)
        {
            _tintColor = tint;
            _tintChanged = true;
            Show();
        }
    }

    /// <summary>The image shown as local: the import or the current one; null when cleared.</summary>
    private Image? LocalImage => _localCleared ? null : _localBytes is not null ? Image.FromStream(new MemoryStream(_localBytes)) : _localImage;

    /// <summary>The bytes of an SVG image with a tint (the tint instruction after its root element), as SDM saves it.</summary>
    public static byte[] TintedSvg(SvgImage svg, Color tint)
    {
        Color before = svg.TintColor;
        try
        {
            svg.TintColor = tint;
            using MemoryStream stream = new();
            svg.Save(stream, ImageFormat.Svg);
            return stream.ToArray();
        }
        finally
        {
            svg.TintColor = before;
        }
    }

    private readonly Image? _localImage;

    /// <summary>The selected resource file, or null (no project).</summary>
    private string? SelectedFile => _fileList.SelectedIndex >= 0 && _fileList.SelectedIndex < _files.Count ? _files[_fileList.SelectedIndex].Path : null;

    /// <summary>Lists the images of the selected resource file (read once), the one imported into it among them.</summary>
    private void ListNames()
    {
        if (SelectedFile is not { } path)
        {
            return;
        }

        if (!_fileNames.TryGetValue(path, out List<string>? names))
        {
            _fileNames[path] = names = [];
            if (_files[_fileList.SelectedIndex].Text is { } text)
            {
                try
                {
                    foreach ((string name, object? value) in new ProjectResources(path, text).Entries())
                    {
                        if (value is Image or System.Drawing.Icon)
                        {
                            _projectImages[(path, name)] = value is System.Drawing.Icon icon ? icon.ToBitmap() : (Image)value;
                            names.Add(name);
                        }
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // A resource file that cannot be read offers nothing, and says so.
                    _error.Text = $"{Path.GetFileName(path)} cannot be read: {ex.GetBaseException().Message}";
                }
            }
        }

        object? selected = _names.SelectedItem;
        _names.BeginUpdate();
        _names.Items.Clear();
        _names.Items.AddRange([.. names]);
        _names.EndUpdate();
        if (selected is not null && _names.Items.Contains(selected))
        {
            _names.SelectedItem = selected;
        }
    }

    /// <summary>
    ///  What the dialog chose (read after OK). What the code has now is kept, as it is, when nothing else was chosen
    ///: a project resource named by the code that no list has (nothing can be selected for it), and the
    ///  local side checked with no local image to take.
    /// </summary>
    public ImageChoice Choice
    {
        get
        {
            if (_project.Checked)
            {
                return _names.SelectedItem is string name && SelectedFile is { } path
                    ? _current is ImageChoice.Project { Imported: null } now && now.Name == name && string.Equals(now.File, path, StringComparison.OrdinalIgnoreCase) && _projectImport?.Name != name
                        ? _current
                        : new ImageChoice.Project(name, _projectImport is { } import && import.Name == name && import.File == path ? import.Bytes : null, path)
                    : _current;
            }

            return _localCleared ? new ImageChoice.None()
                : _tintChanged && LocalImage is SvgImage svg ? new ImageChoice.Local(TintedSvg(svg, _tintColor))
                : _localBytes is not null ? new ImageChoice.Local(_localBytes)
                : _current is ImageChoice.Local ? new ImageChoice.Local(null)
                : _current;
        }
    }

    private new void Show()
    {
        Image? shown = _project.Checked
            ? _names.SelectedItem is string name && SelectedFile is { } of && _projectImages.TryGetValue((of, name), out Image? image) ? image : null
            : LocalImage;

        // A local SVG takes the tint (shown on a copy); a project's image is tinted in its resource file, not here.
        bool tintable = !_project.Checked && shown is SvgImage;
        _tint.Enabled = tintable;
        if (tintable && shown is SvgImage svg && svg.TintColor != _tintColor)
        {
            shown = Image.FromStream(new MemoryStream(TintedSvg(svg, _tintColor)));
        }

        _preview.Image = shown;
    }

    // Import... opens the Open dialog (a window of the system) instead of reading the path box.
    private readonly bool _picks;

    /// <summary>
    ///  With the Open dialog: the file chosen goes in the path box, read as before; false when none was chosen. Without:
    ///  true, the path box is read.
    /// </summary>
    private bool Picked()
    {
        if (!_picks)
        {
            return true;
        }

        string[] chosen = ImageFilePicker.Choose(this, ProjectResources.ProjectDirectory(_file.DesignerPath) ?? Path.GetDirectoryName(_file.DesignerPath), multiple: false);
        if (chosen.Length == 0)
        {
            return false;
        }

        _importPath.Text = chosen[0];
        return true;
    }

    /// <summary>The bytes of the file to import: a path of the project's folder (relative) or a full path; null after an error.</summary>
    private byte[]? ReadImport()
    {
        _error.Text = "";
        string path = _importPath.Text.Trim();
        if (path.Length == 0)
        {
            _error.Text = "Type the image file's path (relative to the project's folder, or full).";
            return null;
        }

        string full = Path.GetFullPath(path, ProjectResources.ProjectDirectory(_file.DesignerPath) ?? Path.GetDirectoryName(_file.DesignerPath)!);
        try
        {
            byte[] bytes = File.ReadAllBytes(full);
            using Image check = Image.FromStream(new MemoryStream(bytes));
            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _error.Text = $"{Path.GetFileName(full)} is not an image that can be read.";
            return null;
        }
    }

    /// <summary>A resource name as Visual Studio makes one from a file name: an identifier, unique in the list.</summary>
    private string ResourceName(string fileName)
    {
        string name = new([.. fileName.Select(c => char.IsLetterOrDigit(c) ? c : '_')]);
        if (name.Length == 0 || char.IsDigit(name[0]))
        {
            name = "_" + name;
        }

        string unique = name;
        for (int n = 1; _names.Items.Contains(unique); n++)
        {
            unique = $"{name}{n}";
        }

        return unique;
    }
}
