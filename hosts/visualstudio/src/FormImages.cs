// The images of winforms-nt forms, user controls and components in Solution Explorer: Visual Studio's own
// images with the WinForms NT badge (a blue square with a window cut-out) drawn over them; and the icons of the
// designer's tool windows. The images are drawn for the light theme (tools/icons/gen-icons.mjs) and added to the image
// service as themable images, so Visual Studio inverts their lightness on a dark theme as it does for its own image
// library. Each one is made once, on the UI thread, when the package loads.
using System;
using System.Windows.Media.Imaging;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace WinFormsNT.Designer.VisualStudio
{
    internal static class FormImages
    {
        private static ImageMoniker? s_form;
        private static ImageMoniker? s_userControl;
        private static ImageMoniker? s_component;
        private static ImageMoniker? s_project;
        private static ImageMoniker? s_vbProject;
        private static readonly System.Collections.Generic.Dictionary<string, ImageMoniker> s_toolWindows = new System.Collections.Generic.Dictionary<string, ImageMoniker>();
        // The handles keep the images in the image service's cache.
        private static readonly System.Collections.Generic.List<object> s_handles = new System.Collections.Generic.List<object>();

        /// <summary>The badged images are made.</summary>
        public static bool Ready => s_form != null;

        /// <summary>The badged image of a kind; Visual Studio's own until the package has made them.</summary>
        public static ImageMoniker For(DesignKind kind) => kind switch
        {
            DesignKind.Form => s_form ?? KnownMonikers.WindowsForm,
            DesignKind.UserControl => s_userControl ?? KnownMonikers.UserControl,
            _ => s_component ?? KnownMonikers.Component,
        };

        /// <summary>The badged image of a winforms-nt project's node; Visual Studio's C# project until the package has made it.</summary>
        public static ImageMoniker Project => s_project ?? KnownMonikers.CSProjectNode;

        /// <summary>The badged image of a winforms-nt project's node: a VB project's on the VB project image.</summary>
        public static ImageMoniker ProjectOf(string projectPath)
            => projectPath.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase) ? s_vbProject ?? KnownMonikers.VBProjectNode : Project;

        /// <summary>The icon of a tool window (toolbox, properties, outline); Visual Studio's own until the package has made them.</summary>
        public static ImageMoniker ToolWindow(string kind) => s_toolWindows.TryGetValue(kind, out ImageMoniker image) ? image : kind switch
        {
            "toolbox" => KnownMonikers.ToolBox,
            "properties" => KnownMonikers.Property,
            _ => KnownMonikers.DocumentOutline,
        };

        public static void Initialize(IServiceProvider services, Action<string> log)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (s_form != null)
            {
                return;
            }

            try
            {
                object service = services.GetService(typeof(SVsImageService));
                if (service is not IVsManagedImageService managed || service is not IVsImageService2 images)
                {
                    return;
                }

                ImageMoniker badge = Embedded(managed, "Badge32.png");
                foreach (string kind in new[] { "toolbox", "properties", "outline" })
                {
                    s_toolWindows[kind] = Embedded(managed, "ToolWindow" + char.ToUpperInvariant(kind[0]) + kind.Substring(1) + "32.png");
                }

                s_form = Badged(images, KnownMonikers.WindowsForm, badge);
                s_userControl = Badged(images, KnownMonikers.UserControl, badge);
                s_component = Badged(images, KnownMonikers.Component, badge);
                s_project = Badged(images, KnownMonikers.CSProjectNode, badge);
                s_vbProject = Badged(images, KnownMonikers.VBProjectNode, badge);
                log("Form images ready.");
            }
            catch (Exception e)
            {
                log("The form images could not be made: " + e.Message);
            }
        }

        /// <summary>An image embedded in the assembly (32 px: 16 device-independent pixels at 192 dpi), added as themable.</summary>
        private static ImageMoniker Embedded(IVsManagedImageService managed, string name)
        {
            using System.IO.Stream stream = typeof(FormImages).Assembly.GetManifestResourceStream("WinFormsNT.Designer.VisualStudio." + name)!;
            BitmapFrame image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            image.Freeze();
            var handle = managed.AddCustomImage(image, true);
            s_handles.Add(handle);
            return handle.Moniker;
        }

        private static ImageMoniker Badged(IVsImageService2 images, ImageMoniker image, ImageMoniker badge)
        {
            ImageCompositionLayer[] layers = { Layer(image), Layer(badge) };
            IImageHandle handle = images.AddCustomCompositeImage(16, 16, layers.Length, layers);
            s_handles.Add(handle);
            return handle.Moniker;
        }

        /// <summary>
        ///  A whole-image layer. Its alignments must be set: they start at 1, and the default 0 is rejected when
        ///  Visual Studio draws the composite (an ArgumentException in Solution Explorer's rendering ended Visual Studio).
        /// </summary>
        private static ImageCompositionLayer Layer(ImageMoniker moniker) => new ImageCompositionLayer
        {
            ImageMoniker = moniker,
            VirtualWidth = 16,
            VirtualHeight = 16,
            HorizontalAlignment = (uint)_UIImageHorizontalAlignment.IHA_Left,
            VerticalAlignment = (uint)_UIImageVerticalAlignment.IVA_Top,
        };
    }
}
