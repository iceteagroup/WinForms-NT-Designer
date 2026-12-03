// The extension's GUIDs; the pkgdef (vsix/WinFormsNT.Designer.VisualStudio.pkgdef) registers the same ones.
namespace WinFormsNT.Designer.VisualStudio
{
    internal static class Guids
    {
        public const string Package = "13ec476a-d555-45ec-a4f9-170f5976c188";
        public const string EditorFactory = "d86d8626-915a-4718-a2bd-a7132b925860";
        public const string ToolboxWindow = "9d826d5d-160f-4777-ba08-db6a47b17ee1";
        public const string PropertiesWindow = "72b85b5e-8e46-4fab-bba5-39a50796cb8f";
        public const string OutlineWindow = "f7d5cfce-4948-4ec8-bc75-c875e738f6f4";
        public const string OutputPane = "300cfaaa-9601-4a57-a4d8-f12adfc69b17";
        public const string OptionsPage = "d22b7edd-ee71-4e28-8f0d-7b950a19df30";

        /// <summary>The designers' entries in the Error List; used in code only.</summary>
        public const string ErrorList = "585d86ca-0135-406a-8f1f-1acb1b53caef";

        /// <summary>The menu commands of vsix/Commands.vsct.</summary>
        public const string CommandSet = "a78d2431-738c-4e08-bd7e-753eaabe8f2d";

        /// <summary>
        ///  The Windows Forms designer UI context (guidWindowsFormsDesigner, its package's GUID): the Layout
        ///  toolbar and the Format menu are visible in it, and its keyboard bindings apply.
        /// </summary>
        public const string WindowsFormsDesignerContext = "7494682b-37a0-11d2-a273-00c04f8ef4ff";
    }
}
