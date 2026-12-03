// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  Surfaces built in code, opened with <c>document/open {path: "sample:&lt;name&gt;"}</c> when the server runs with
///  <c>--samples</c> (development and tests: "a sample surface built in code"). They
///  are deterministic: no focus, no animation, nothing that depends on the date or the machine.
///  Documents of the user's forms come from their .Designer.cs files (DesignerFile); samples stay for tests.
/// </summary>
public static class SampleSurfaces
{
    public const string Scheme = "sample:";

    public static IReadOnlyList<string> Names { get; } = ["basic", "large"];

    /// <summary>Creates the sample's form (on the UI thread), or null for an unknown name.</summary>
    public static Form? Create(string name) => name switch
    {
        "basic" => Basic(),
        "large" => Large(),
        _ => null,
    };

    /// <summary>A small form with common controls.</summary>
    private static SampleForm Basic()
    {
        SampleForm form = new("Basic sample", new Size(640, 400));
        form.SuspendLayout();
        form.Controls.Add(new Label { Text = "Name:", Location = new Point(16, 20), AutoSize = true });
        form.Controls.Add(new TextBox { Text = "winforms-nt", Location = new Point(96, 16), Width = 220 });
        form.Controls.Add(new Button { Text = "OK", Location = new Point(332, 15), Size = new Size(90, 28) });
        form.Controls.Add(new CheckBox { Text = "Remember me", Location = new Point(96, 52), AutoSize = true, Checked = true });
        form.Controls.Add(new RadioButton { Text = "Option A", Location = new Point(96, 80), AutoSize = true, Checked = true });
        form.Controls.Add(new RadioButton { Text = "Option B", Location = new Point(196, 80), AutoSize = true });
        GroupBox group = new() { Text = "Details", Location = new Point(16, 116), Size = new Size(300, 160) };
        ListBox list = new() { Location = new Point(12, 24), Size = new Size(130, 120) };
        list.Items.AddRange(["Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf"]);
        group.Controls.Add(list);
        ComboBox combo = new() { Location = new Point(156, 24), Width = 130, DropDownStyle = ComboBoxStyle.DropDownList };
        combo.Items.AddRange(["Small", "Medium", "Large"]);
        combo.SelectedIndex = 1;
        group.Controls.Add(combo);
        group.Controls.Add(new NumericUpDown { Location = new Point(156, 60), Width = 130, Value = 42 });
        form.Controls.Add(group);
        form.Controls.Add(new ProgressBar { Location = new Point(332, 124), Size = new Size(280, 22), Value = 60 });
        form.Controls.Add(new TrackBar { Location = new Point(332, 160), Size = new Size(280, 45), Value = 3 });
        Panel swatch = new() { Location = new Point(332, 220), Size = new Size(280, 56), BackColor = Color.FromArgb(0x33, 0x66, 0x99), BorderStyle = BorderStyle.FixedSingle };
        swatch.Controls.Add(new Label { Text = "Panel with a label", ForeColor = Color.White, Location = new Point(10, 18), AutoSize = true, BackColor = Color.Transparent });
        form.Controls.Add(swatch);
        form.Controls.Add(new LinkLabel { Text = "A link label", Location = new Point(16, 300), AutoSize = true });
        form.ResumeLayout();
        return form;
    }

    /// <summary>A 1920x1080 window (chrome included) filled with controls: the full-frame benchmark (Phase 2 "Done when").</summary>
    private static SampleForm Large()
    {
        SampleForm form = new("Large sample", Size.Empty) { Size = new Size(1920, 1080) };
        form.SuspendLayout();
        Size client = form.ClientSize;
        int columns = 12;
        int rows = 24;
        int cellWidth = client.Width / columns;
        int cellHeight = client.Height / rows;
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                Rectangle cell = new(column * cellWidth, row * cellHeight, cellWidth - 6, cellHeight - 6);
                int kind = ((row * columns) + column) % 4;
                Control control = kind switch
                {
                    0 => (Control)new Button { Text = $"Button {row}.{column}" },
                    1 => new TextBox { Text = $"Text {row}.{column}" },
                    2 => new CheckBox { Text = $"Check {row}.{column}", Checked = (row + column) % 2 == 0 },
                    _ => new Label { Text = $"Label {row}.{column}", BackColor = Color.FromArgb(255, (row * 10) % 256, (column * 20) % 256, 200) },
                };
                control.Bounds = new Rectangle(cell.X + 3, cell.Y + 3, cell.Width, cell.Height);
                form.Controls.Add(control);
            }
        }

        form.ResumeLayout();
        return form;
    }

    /// <summary>A form that is never activated (no focus cues, no blinking caret) and sits at the surface origin.</summary>
    private sealed class SampleForm : Form
    {
        public SampleForm(string text, Size clientSize)
        {
            Text = text;
            StartPosition = FormStartPosition.Manual;
            Location = Point.Empty;
            if (!clientSize.IsEmpty)
            {
                ClientSize = clientSize;
            }
        }

        protected override bool ShowWithoutActivation => true;
    }
}
