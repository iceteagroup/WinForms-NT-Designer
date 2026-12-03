using System;
using System.Drawing;
using System.Windows.Forms;

namespace Corpus
{
    /// <summary>A form built in a loop in its constructor: shown as it runs, read-only (the designer does not edit a loop).</summary>
    public class LoopForm : Form
    {
        public LoopForm()
        {
            Text = "Loop";
            ClientSize = new Size(240, 160);
            for (int i = 0; i < 3; i++)
            {
                var button = new Button { Text = "Button " + (i + 1), Location = new Point(12, 12 + i * 36), Size = new Size(100, 30) };
                Controls.Add(button);
            }
        }
    }
}
