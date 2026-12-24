// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Svg;
using System.Windows.Forms;
using System.Windows.Forms.Design;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>One image of an ImageList as the editor keeps it: its key and its file's bytes (SVG and metafiles kept as they are).</summary>
internal sealed record ImageListEntry(string Key, byte[] Bytes);

/// <summary>What the ImageList editor left: the images, in order.</summary>
internal sealed record ImageListImages(IReadOnlyList<ImageListEntry> Images);

/// <summary>
///  The editor of <c>ImageList.Images</c>: the designer's, as only the designer can read the images' bytes from
///  the form's .resx and keep an SVG as an SVG. The images come from the code's <c>Images.Add</c> statements (their
///  .resx entries), else from the list itself (a Visual Studio ImageStream: bitmaps, kept as PNG).
/// </summary>
internal sealed class ImageListImagesEditor(DesignerFile? file, IReadOnlyList<ImageListEntry> current) : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        if (file is null)
        {
            return value;
        }

        using ImageListImagesDialog dialog = new(file, current);
        DialogResult result = provider.GetService(typeof(IWindowsFormsEditorService)) is IWindowsFormsEditorService service ? service.ShowDialog(dialog) : dialog.ShowDialog();
        return result == DialogResult.OK && dialog.Changed ? new ImageListImages(dialog.Images) : value;
    }

    /// <summary>The images of an ImageList as the editor starts with them (UI thread).</summary>
    public static IReadOnlyList<ImageListEntry> Current(DesignerFile file, string component, ImageList list)
    {
        // Images.Add("key", resources.GetObject("name")) statements: the bytes of their .resx entries.
        List<ImageListEntry> fromCode = [];
        foreach (DesignerStatement statement in file.Editor.Code.Statements.Where(s => s.Component == component && s is { Kind: StatementKind.Call, Member: "Images.Add" }))
        {
            if (statement.Node is Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionStatementSyntax { Expression: Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax { ArgumentList.Arguments: [var key, var image] } }
                && key.Expression is Microsoft.CodeAnalysis.CSharp.Syntax.LiteralExpressionSyntax keyLiteral
                && image.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.LiteralExpressionSyntax>().LastOrDefault() is { } name
                && ResxData.GetBytes(file.ResxText, name.Token.ValueText) is { } bytes)
            {
                fromCode.Add(new ImageListEntry(keyLiteral.Token.ValueText, bytes));
            }
        }

        if (fromCode.Count > 0)
        {
            return fromCode;
        }

        // An ImageStream (Visual Studio's): the list's bitmaps, as PNG, with their keys.
        List<ImageListEntry> fromList = [];
        for (int i = 0; i < list.Images.Count; i++)
        {
            using MemoryStream png = new();
            list.Images[i].Save(png, ImageFormat.Png);
            string? key = list.Images.Keys[i];
            fromList.Add(new ImageListEntry(string.IsNullOrEmpty(key) ? $"image{i + 1}" : key, png.ToArray()));
        }

        return fromList;
    }
}

/// <summary>The Images Collection Editor of an ImageList. Layout in a 560 x 380 client area.</summary>
internal sealed class ImageListImagesDialog : Form
{
    private readonly DesignerFile _file;
    private readonly List<ImageListEntry> _images;
    private readonly IReadOnlyList<ImageListEntry> _original;
    private readonly ListBox _list;
    private readonly Dictionary<byte[], Image?> _thumbnails = [];
    private readonly TextBox _key;
    private readonly PictureBox _preview;
    private readonly Label _info;
    private readonly ComboBox _tint;
    private readonly TextBox _path;
    private readonly Label _pathLabel;
    private readonly bool _picks;
    private readonly Label _error;
    private bool _showing;

    public ImageListImagesDialog(DesignerFile file, IReadOnlyList<ImageListEntry> images)
    {
        _file = file;
        _images = [.. images];
        _original = images;
        Text = "Images Collection Editor";
        FormBorderStyle = FormBorderStyle.Sizable;
        ClientSize = new Size(560, 380);
        MinimumSize = Size;
        MinimizeBox = false;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterParent;

        _list = new ListBox { Name = "images", Bounds = new Rectangle(12, 30, 220, 250), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left, IntegralHeight = false };
        ImageRows.Show(_list, i => i < _images.Count ? Thumbnail(_images[i].Bytes) : null);
        Button add = new() { Text = "Add", Name = "add", Bounds = new Rectangle(12, 288, 70, 26), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        Button remove = new() { Text = "Remove", Name = "remove", Bounds = new Rectangle(88, 288, 70, 26), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        Button up = ArrowButton("up", "Move Up", up: true, new Rectangle(164, 288, 32, 26));
        Button down = ArrowButton("down", "Move Down", up: false, new Rectangle(200, 288, 32, 26));
        _path = new TextBox { Name = "path", Bounds = new Rectangle(90, 320, 142, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        _key = new TextBox { Name = "key", Bounds = new Rectangle(250, 30, 298, 23), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        _preview = new PictureBox { Name = "preview", Bounds = new Rectangle(250, 82, 298, 180), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle };
        _info = new Label { Name = "info", Bounds = new Rectangle(250, 268, 298, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        _tint = new ComboBox { Name = "tint", Bounds = new Rectangle(340, 296, 208, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, DropDownStyle = ComboBoxStyle.DropDown };
        _tint.Items.AddRange(ImageResourceDialog.Tints);
        _error = new Label { Name = "error", Bounds = new Rectangle(12, 350, 370, 24), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, ForeColor = Color.Firebrick };
        Button ok = new() { Text = "OK", DialogResult = DialogResult.OK, Name = "ok", Bounds = new Rectangle(392, 346, 75, 26), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Button cancel = new() { Text = "Cancel", DialogResult = DialogResult.Cancel, Name = "cancel", Bounds = new Rectangle(473, 346, 75, 26), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Controls.AddRange([
            new Label { Text = "Members:", Bounds = new Rectangle(12, 10, 220, 20) }, _list, add, remove, up, down,
            _pathLabel = new Label { Text = "File to add:", Bounds = new Rectangle(12, 322, 78, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left }, _path,
            new Label { Text = "Key:", Bounds = new Rectangle(250, 10, 298, 20) }, _key,
            new Label { Text = "Preview:", Bounds = new Rectangle(250, 62, 298, 20) }, _preview, _info,
            new Label { Text = "SVG tint:", Bounds = new Rectangle(250, 298, 90, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left }, _tint,
            _error, ok, cancel]);
        AcceptButton = ok;
        CancelButton = cancel;

        _list.SelectedIndexChanged += (_, _) => ShowSelected();
        // A window of the system: Add opens the Open dialog for one image or several, as is usual; the path box
        // is a streamed dialog's only.
        _picks = ImageFilePicker.Available;
        _pathLabel.Visible = !_picks;
        _path.Visible = !_picks;
        add.Click += (_, _) =>
        {
            if (!_picks)
            {
                Add();
                return;
            }

            foreach (string chosen in ImageFilePicker.Choose(this, ProjectResources.ProjectDirectory(_file.DesignerPath) ?? Path.GetDirectoryName(_file.DesignerPath), multiple: true))
            {
                _path.Text = chosen;
                Add();
            }
        };
        remove.Click += (_, _) =>
        {
            if (_list.SelectedIndex is int i and >= 0)
            {
                _images.RemoveAt(i);
                Refill(Math.Min(i, _images.Count - 1));
            }
        };
        up.Click += (_, _) => MoveSelected(-1);
        down.Click += (_, _) => MoveSelected(1);
        _key.TextChanged += (_, _) => Change(entry => entry with { Key = _key.Text });
        _tint.TextChanged += (_, _) => SetTint();
        _tint.SelectedIndexChanged += (_, _) => SetTint();
        Refill(_images.Count > 0 ? 0 : -1);
    }

    /// <summary>The images (read after OK).</summary>
    public IReadOnlyList<ImageListEntry> Images => _images;

    /// <summary>Whether the images differ from the ones the editor started with.</summary>
    public bool Changed => _images.Count != _original.Count || _images.Where((e, i) => e.Key != _original[i].Key || !e.Bytes.AsSpan().SequenceEqual(_original[i].Bytes)).Any();

    /// <summary>A button with a thin line arrow (the shape of winforms-nt's collection editors and of VS Code's icons).</summary>
    private static Button ArrowButton(string name, string accessibleName, bool up, Rectangle bounds)
    {
        Button button = new() { Name = name, AccessibleName = accessibleName, Bounds = bounds, Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        button.Paint += (_, e) =>
        {
            float x = button.ClientSize.Width / 2f, y = button.ClientSize.Height / 2f, d = up ? 1 : -1;
            SmoothingMode smoothing = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using Pen pen = new(button.Enabled ? button.ForeColor : SystemColors.GrayText, 1.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            e.Graphics.DrawLine(pen, x, y + (5 * d), x, y - (5 * d));
            e.Graphics.DrawLines(pen, [new PointF(x - 4, y - d), new PointF(x, y - (5 * d)), new PointF(x + 4, y - d)]);
            e.Graphics.SmoothingMode = smoothing;
        };
        return button;
    }

    /// <summary>The image of an entry's bytes for its row, read once; null when they cannot be read.</summary>
    private Image? Thumbnail(byte[] bytes)
    {
        if (!_thumbnails.TryGetValue(bytes, out Image? image))
        {
            try
            {
                image = Image.FromStream(new MemoryStream(bytes));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                image = null;
            }

            _thumbnails[bytes] = image;
        }

        return image;
    }

    private void Refill(int selected)
    {
        _list.Items.Clear();
        foreach (ImageListEntry entry in _images)
        {
            _list.Items.Add(entry.Key);
        }

        _list.SelectedIndex = selected;
        ShowSelected();
    }

    private void MoveSelected(int by)
    {
        int i = _list.SelectedIndex;
        if (i < 0 || i + by < 0 || i + by >= _images.Count)
        {
            return;
        }

        (_images[i], _images[i + by]) = (_images[i + by], _images[i]);
        Refill(i + by);
    }

    private void Change(Func<ImageListEntry, ImageListEntry> change)
    {
        if (_showing || _list.SelectedIndex is not (int i and >= 0))
        {
            return;
        }

        _images[i] = change(_images[i]);
        _showing = true;
        try
        {
            _list.Items[i] = _images[i].Key;
            _list.Invalidate();
        }
        finally
        {
            _showing = false;
        }

        ShowPreview(_images[i]);
    }

    private void SetTint()
    {
        if (_showing || _list.SelectedIndex is not (int i and >= 0))
        {
            return;
        }

        if (ImageResourceDialog.ParseTint(_tint.Text) is not { } tint)
        {
            _error.Text = $"\"{_tint.Text}\" is not a color: a name (SteelBlue) or #RRGGBB.";
            return;
        }

        _error.Text = "";
        if (Image.FromStream(new MemoryStream(_images[i].Bytes)) is SvgImage svg && svg.TintColor != tint)
        {
            Change(entry => entry with { Bytes = ImageResourceDialog.TintedSvg(svg, tint) });
        }
    }

    private void ShowSelected()
    {
        _showing = true;
        try
        {
            ImageListEntry? entry = _list.SelectedIndex >= 0 ? _images[_list.SelectedIndex] : null;
            _key.Text = entry?.Key ?? "";
            _key.Enabled = entry is not null;
            Image? image = entry is null ? null : Image.FromStream(new MemoryStream(entry.Bytes));
            _tint.Text = ImageResourceDialog.TintText(image is SvgImage svg ? svg.TintColor : Color.Empty);
            _tint.Enabled = image is SvgImage;
            ShowPreview(entry);
        }
        finally
        {
            _showing = false;
        }
    }

    private void ShowPreview(ImageListEntry? entry)
    {
        Image? image = entry is null ? null : Image.FromStream(new MemoryStream(entry.Bytes));
        _preview.Image = image;
        _info.Text = image switch
        {
            null => "",
            SvgImage => $"SVG, {image.Width} x {image.Height}",
            Metafile => $"Metafile, {image.Width} x {image.Height}",
            _ => $"{image.Width} x {image.Height}",
        };
    }

    /// <summary>Adds the file of the path box (relative to the project's folder, or full), named after the file.</summary>
    private void Add()
    {
        _error.Text = "";
        string path = _path.Text.Trim();
        if (path.Length == 0)
        {
            _error.Text = "Type the image file's path (relative to the project's folder, or full).";
            return;
        }

        string full = Path.GetFullPath(path, ProjectResources.ProjectDirectory(_file.DesignerPath) ?? Path.GetDirectoryName(_file.DesignerPath)!);
        try
        {
            byte[] bytes = File.ReadAllBytes(full);
            using Image check = Image.FromStream(new MemoryStream(bytes));
            string key = Path.GetFileName(full);
            for (int n = 1; _images.Any(e => e.Key == key); n++)
            {
                key = $"{Path.GetFileNameWithoutExtension(full)}{n}{Path.GetExtension(full)}";
            }

            _images.Add(new ImageListEntry(key, bytes));
            Refill(_images.Count - 1);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _error.Text = $"{Path.GetFileName(full)} is not an image that can be read.";
        }
    }
}
