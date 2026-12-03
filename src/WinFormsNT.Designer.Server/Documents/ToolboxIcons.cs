// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The toolbox icon of a project's or a package's control, as a <c>data:</c> URI:
///  <list type="number">
///   <item>its <c>[ToolboxBitmap]</c>, inherited as in Windows Forms, whose image System.Drawing.Managed loads (an
///   embedded <c>T.bmp</c> or <c>.ico</c> next to <c>T</c>, a named resource, or a file; a bitmap's bottom-left
///   colour is transparent), sent as a PNG;</item>
///   <item>Visual Studio's convention: an embedded <c>Namespace.Type.Icon.png</c> (or .svg, .bmp, .ico) in the
///   control's assembly;</item>
///   <item>none: the toolbox draws its own icon for the type.</item>
///  </list>
///  winforms-nt's own controls embed no bitmaps, so their attribute gives nothing and the page draws them.
/// </summary>
internal static class ToolboxIcons
{
    private const int MaxBytes = 256 * 1024;

    private static readonly Dictionary<string, string> s_types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".bmp"] = "image/bmp",
        [".ico"] = "image/x-icon",
        [".svg"] = "image/svg+xml",
    };

    public static string? For(Type type)
    {
        try
        {
            return FromAttribute(type) ?? FromConvention(type);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException or TypeLoadException or NotSupportedException or CustomAttributeFormatException or ArgumentException or InvalidOperationException or ExternalException)
        {
            return null;
        }
    }

    private static string? FromAttribute(Type type)
    {
        if (type.GetCustomAttribute<ToolboxBitmapAttribute>(inherit: true) is not { } attribute)
        {
            return null;
        }

        using Image? image = attribute.GetImage(type, large: false);
        if (image is null)
        {
            return null;
        }

        using var png = new MemoryStream();
        image.Save(png, ImageFormat.Png);
        return Uri(".png", png.ToArray());
    }

    private static string? FromConvention(Type type)
    {
        string[] names = type.Assembly.GetManifestResourceNames();
        foreach (string extension in (string[])[".svg", ".png", ".bmp", ".ico"])
        {
            string exact = $"{type.FullName}.Icon{extension}";
            string suffix = $".{type.Name}.Icon{extension}";
            // The exact manifest name, else one that ends with it (SDK projects prefix the root namespace and folders).
            string? name = names.FirstOrDefault(n => n.Equals(exact, StringComparison.OrdinalIgnoreCase))
                ?? names.FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            if (name is null)
            {
                continue;
            }

            using Stream? stream = type.Assembly.GetManifestResourceStream(name);
            if (stream is null || stream.Length > MaxBytes)
            {
                return null;
            }

            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return Uri(extension, bytes.ToArray());
        }

        return null;
    }

    private static string? Uri(string extension, byte[] bytes) =>
        s_types.TryGetValue(extension, out string? mime) && bytes.Length <= MaxBytes ? $"data:{mime};base64,{Convert.ToBase64String(bytes)}" : null;
}
