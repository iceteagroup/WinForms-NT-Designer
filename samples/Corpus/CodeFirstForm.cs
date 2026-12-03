using System;
using System.Drawing;
using System.Windows.Forms;

namespace Corpus
{
    /// <summary>A form built in its constructor: no InitializeComponent and no designer file, as hand-written and generated code often is.</summary>
    public class CodeFirstForm : Form
    {
        private readonly Button saveButton;

        public CodeFirstForm()
        {
            Text = "Code first";
            ClientSize = new Size(300, 160);
            saveButton = new Button { Text = "Save", Location = new Point(12, 12), Size = new Size(100, 30) };
            Controls.Add(saveButton);
            var noteLabel = new Label { Text = "Built in the constructor", Location = new Point(12, 60), AutoSize = true };
            Controls.Add(noteLabel);
        }
    }
}
