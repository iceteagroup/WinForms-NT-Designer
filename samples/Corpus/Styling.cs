using System.Drawing;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace Corpus
{
    /// <summary>
    ///  a C# 14 extension property (StyleKey, set on any control in StyledForm's InitializeComponent).
    /// </summary>
    public static class Styling
    {
        private static readonly ConditionalWeakTable<Control, string> s_keys = new();

        extension(Control control)
        {
            /// <summary>A style of the corpus: "accent" draws the control's text in red.</summary>
            public string StyleKey
            {
                get => s_keys.TryGetValue(control, out string key) ? key : null;
                set
                {
                    s_keys.AddOrUpdate(control, value);
                    if (value == "accent")
                    {
                        control.ForeColor = Color.Red;
                    }
                }
            }
        }
    }
}
