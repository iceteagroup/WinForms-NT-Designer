// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Serialization;
using System.Windows.Forms;
using Microsoft.CodeAnalysis.CSharp;
using WinFormsNT.Designer.ProjectSystem;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>What an inherited item is: a form that inherits from a form, or a user control from a user control.</summary>
public enum BaseClassKind
{
    Form,
    UserControl,
}

/// <summary>
///  A form or user control a new one can inherit from: <paramref name="FullName"/> as code writes it, its name and
///  namespace, and where it comes from (this project, a project reference, a NuGet package).
/// </summary>
public sealed record BaseClass(string FullName, string Name, string Namespace, string Origin)
{
    /// <summary>Its toolbox image as a data: URI (<see cref="ToolboxIcons"/>), or null; for the picker only, not the hosts' own lists.</summary>
    [JsonIgnore]
    public string? Icon { get; init; }
}

/// <summary>
///  The forms and user controls of a project, its project references and its packages (the assemblies the toolbox looks
///  through) that a new form or user control can inherit from. The IDEs' Inherited Form and Inherited User Control items
///  list them, in <see cref="BaseClassDialog"/> or a list of their own.
/// </summary>
internal static class BaseClasses
{
    /// <summary>
    ///  The base classes of <paramref name="kind"/>: the project's own first, then the others by where they come from, each
    ///  by name. None without a build.
    /// </summary>
    public static IReadOnlyList<BaseClass> Find(ProjectLoadContext? context, BaseClassKind kind)
    {
        if (context is null)
        {
            return [];
        }

        Assembly main = context.MainAssembly;
        return [.. context.DesignAssemblies()
            .SelectMany(a => Types(a).Where(t => IsBaseClass(t, kind, ofProject: a == main)))
            .Select(t => (Own: t.Assembly == main, Class: new BaseClass(t.FullName!, t.Name, t.Namespace ?? "", DocumentHost.OriginOf(t.Assembly, context)) { Icon = ToolboxIcons.For(t) }))
            .OrderByDescending(c => c.Own)
            .ThenBy(c => c.Class.Origin, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Class.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Class.FullName, StringComparer.Ordinal)
            .Select(c => c.Class)];
    }

    /// <summary>
    ///  Whether a new class of the project can inherit from a type and open in the designer, which creates the base class
    ///  as the root of the design: not sealed, abstract, generic or nested, with a public constructor without parameters;
    ///  public, or internal in the project itself.
    /// </summary>
    internal static bool IsBaseClass(Type type, BaseClassKind kind, bool ofProject)
    {
        try
        {
            return type is { IsClass: true, IsSealed: false, IsAbstract: false, IsNested: false, IsGenericTypeDefinition: false }
                && (type.IsPublic || ofProject)
                && (kind == BaseClassKind.Form ? typeof(Form) : typeof(UserControl)).IsAssignableFrom(type)
                && SyntaxFacts.IsValidIdentifier(type.Name)
                && type.GetConstructor(Type.EmptyTypes) is not null
                && type.GetCustomAttribute<EditorBrowsableAttribute>() is not { State: EditorBrowsableState.Never };
        }
        catch (Exception ex) when (DocumentHost.IsLoadFailure(ex))
        {
            // Its base class or an attribute is in an assembly that is not there.
            return false;
        }
    }

    private static Type[] Types(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return [.. ex.Types.OfType<Type>()];
        }
        catch (Exception ex) when (DocumentHost.IsLoadFailure(ex))
        {
            return [];
        }
    }

    /// <summary>What the lists say when the project's last build failed (its new classes are missing), or null.</summary>
    public static string? Notice(ProjectHost project)
        => project.Diagnostics.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error) is not { } error ? null
            : project.Current is null ? $"The project does not build, so its classes cannot be listed: {error.Message}"
            : $"The project does not build: the classes are those of its last build. {error.Message}";
}

/// <summary>
///  "Inheritance Picker", as Visual Studio's: the forms or user controls a new item can inherit from, with a box that
///  filters them by any part of their name, namespace or origin. Each has its toolbox image, or the toolbox's generic
///  component icon.
/// </summary>
internal sealed class BaseClassDialog : Form
{
    /// <summary>The key of the generic image in the list's images; the others have their data: URI as key.</summary>
    internal const string GenericImage = "component";

    private readonly IReadOnlyList<BaseClass> _classes;
    private readonly ImageList _images;
    private readonly ListView _list;
    private readonly TextBox _filter;
    private readonly Button _ok;

    /// <summary>The class chosen with OK (or a double click), or null.</summary>
    public BaseClass? Chosen { get; private set; }

    public BaseClassDialog(BaseClassKind kind, string? itemName, IReadOnlyList<BaseClass> classes, string? notice, ThemeKind theme = ThemeKind.Light)
    {
        _classes = classes;
        string what = kind == BaseClassKind.Form ? "form" : "user control";
        Text = "Inheritance Picker";
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(620, 400);
        MinimumSize = new Size(420, 300);

        const AnchorStyles Across = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Label prompt = new()
        {
            Name = "prompt",
            Text = string.IsNullOrEmpty(itemName) ? $"Choose the {what} to inherit from:" : $"Choose the {what} that {itemName} inherits from:",
            Bounds = new Rectangle(12, 12, 596, 18),
            Anchor = Across,
        };
        _filter = new TextBox { Name = "filter", PlaceholderText = "Filter", Bounds = new Rectangle(12, 34, 596, 23), Anchor = Across };
        bool said = !string.IsNullOrEmpty(notice) || classes.Count == 0;
        _list = new ListView
        {
            Name = "classes",
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            Bounds = new Rectangle(12, 65, 596, said ? 246 : 288),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        _images = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = LogicalToDeviceUnits(new Size(16, 16)) };
        _images.Images.Add(GenericImage, GenericIcon(theme, _images.ImageSize));
        foreach (string icon in classes.Select(c => c.Icon).OfType<string>().Distinct())
        {
            if (ToolboxImage(icon, _images.ImageSize) is { } image)
            {
                _images.Images.Add(icon, image);
            }
        }

        _list.SmallImageList = _images;
        _list.Columns.Add("Name", 170);
        _list.Columns.Add("Namespace", 190);
        _list.Columns.Add("Location", 215);
        Label note = new()
        {
            Name = "notice",
            Text = !string.IsNullOrEmpty(notice) ? notice : $"There is no {what} to inherit from in the project, its references or its packages.",
            Bounds = new Rectangle(12, 317, 596, 36),
            AutoEllipsis = true,
            Visible = said,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        _ok = new Button { Name = "ok", Text = "OK", Bounds = new Rectangle(452, 365, 75, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Button cancel = new() { Name = "cancel", Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(533, 365, 75, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Controls.AddRange([prompt, _filter, _list, note, _ok, cancel]);
        AcceptButton = _ok;
        CancelButton = cancel;

        _filter.TextChanged += (_, _) => Fill();
        _list.SelectedIndexChanged += (_, _) => _ok.Enabled = _list.SelectedItems.Count == 1;
        _list.DoubleClick += (_, _) => Accept();
        _ok.Click += (_, _) => Accept();
        Fill();
    }

    /// <summary>The classes the filter leaves, the first selected.</summary>
    private void Fill()
    {
        string filter = _filter.Text.Trim();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (BaseClass found in _classes.Where(c => c.FullName.Contains(filter, StringComparison.OrdinalIgnoreCase) || c.Origin.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            _list.Items.Add(new ListViewItem([found.Name, found.Namespace, found.Origin]) 
            {
                Tag = found,
                ImageKey = found.Icon is { } icon && _images.Images.ContainsKey(icon) ? icon : GenericImage,
            });
        }

        if (_list.Items.Count > 0)
        {
            _list.Items[0].Selected = true;
        }

        _list.EndUpdate();
        _ok.Enabled = _list.SelectedItems.Count == 1;
    }

    /// <summary>
    ///  The toolbox's generic component icon (the Component shape of shared/web-client/src/icons.ts), in the text and
    ///  product colors of the client's theme.
    /// </summary>
    private static Bitmap GenericIcon(ThemeKind theme, Size size)
    {
        (string line, string accent) = theme == ThemeKind.Light ? ("#424242", "#1f5fbf") : ("#c5c5c5", "#6fa8ff");
        string svg = $"""
            <svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" viewBox="0 0 16 16">
            <rect x="3.5" y="3.5" width="9" height="9" fill="none" stroke="{line}"/>
            <path d="M8 1v2.5M8 12.5V15M1 8h2.5M12.5 8H15" stroke="{line}"/>
            <rect x="6" y="6" width="4" height="4" fill="{accent}"/>
            </svg>
            """;
        return Draw(Encoding.UTF8.GetBytes(svg), size);
    }

    /// <summary>The image of a toolbox icon's data: URI, or null when it cannot be read.</summary>
    private static Bitmap? ToolboxImage(string uri, Size size)
    {
        try
        {
            return Draw(Convert.FromBase64String(uri[(uri.IndexOf(',') + 1)..]), size);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException or NotSupportedException or IOException or ExternalException)
        {
            return null;
        }
    }

    private static Bitmap Draw(byte[] bytes, Size size)
    {
        using Image image = Image.FromStream(new MemoryStream(bytes));
        Bitmap bitmap = new(size.Width, size.Height);
        using Graphics graphics = Graphics.FromImage(bitmap);
        graphics.DrawImage(image, new Rectangle(Point.Empty, size));
        return bitmap;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _images.Dispose();
        }

        base.Dispose(disposing);
    }

    private void Accept()
    {
        if (_list.SelectedItems.Count == 1)
        {
            Chosen = (BaseClass)_list.SelectedItems[0].Tag!;
            DialogResult = DialogResult.OK;
        }
    }
}
