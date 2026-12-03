using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using WinFormsNT.Design;

namespace Vendor.Gauges.Design
{
    /// <summary>
    ///  The editor of Planner.Due: a date picker under a menu of presets; OK commits the day as text. The picker's
    ///  calendar and the menu's drop-down open over the editor, and OK has a tooltip.
    /// </summary>
    public class DueEditor : PropertyEditor
    {
        private const string Format = "yyyy-MM-dd";

        public override Control CreateEditor(PropertyEditorContext context)
        {
            Panel panel = new() { Size = new Size(260, 112), BackColor = SystemColors.Control };
            DateTimePicker picker = new()
            {
                Name = "due",
                Format = DateTimePickerFormat.Custom,
                CustomFormat = Format,
                Bounds = new Rectangle(12, 40, 150, 23),
                Value = DateTime.TryParseExact(context.Value as string, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime due) ? due : new DateTime(2026, 1, 15),
            };

            MenuStrip menu = new() { Name = "menu" };
            ToolStripMenuItem presets = new("Presets") { Name = "presets" };
            presets.DropDownItems.Add(new ToolStripMenuItem("New Year", null, (_, _) => picker.Value = new DateTime(2027, 1, 1)) { Name = "newYear" });
            presets.DropDownItems.Add(new ToolStripMenuItem("Leap day", null, (_, _) => picker.Value = new DateTime(2028, 2, 29)) { Name = "leapDay" });
            menu.Items.Add(presets);

            Button ok = new() { Text = "OK", Name = "ok", Bounds = new Rectangle(173, 76, 75, 24) };
            ok.Click += (_, _) => context.Commit(picker.Value.ToString(Format, CultureInfo.InvariantCulture));
            ToolTip tip = new();
            tip.SetToolTip(ok, "Sets Due to the day above");
            panel.Disposed += (_, _) => tip.Dispose();

            panel.Controls.Add(picker);
            panel.Controls.Add(ok);
            panel.Controls.Add(menu);
            return panel;
        }
    }
}
