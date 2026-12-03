using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Windows.Forms;
using System.Windows.Forms.Design;

namespace Corpus.Controls
{
    /// <summary>A custom control of the corpus project: a rounded label with a count.</summary>
    [ToolboxBitmap(typeof(Badge), "Badge.bmp")]
    public class Badge : Control
    {
        private int _count;

        public int Count
        {
            get => _count;
            set
            {
                _count = value;
                Invalidate();
            }
        }

        /// <summary>
        ///  A note shown in the badge's tooltip. Its editor is the project's own dialog (<see cref="BadgeNoteEditor"/>): a
        ///  sizable dialog with an icon and a maximize button, as many custom controls have.
        /// </summary>
        [Editor(typeof(BadgeNoteEditor), typeof(UITypeEditor))]
        [DefaultValue("")]
        public string Note { get; set; } = "";

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using SolidBrush brush = new(BackColor);
            e.Graphics.FillRectangle(brush, ClientRectangle);
            TextRenderer.DrawText(e.Graphics, $"{Text} {_count}", Font, ClientRectangle, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>The badge's note in a dialog of the project's own: sizable, with an icon and a maximize button.</summary>
    internal class BadgeNoteEditor : UITypeEditor
    {
        public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext context) => UITypeEditorEditStyle.Modal;

        public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
        {
            using Form dialog = new()
            {
                Text = "Badge Note",
                FormBorderStyle = FormBorderStyle.Sizable,
                MinimizeBox = false,
                MaximizeBox = true,
                ShowIcon = true,
                ShowInTaskbar = false,
                ClientSize = new Size(491, 334),
                StartPosition = FormStartPosition.CenterParent,
            };
            dialog.MinimumSize = dialog.Size;
            TextBox note = new() { Name = "note", Multiline = true, Text = value as string ?? "", Bounds = new Rectangle(12, 12, 467, 275), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            Button ok = new() { Name = "ok", Text = "OK", DialogResult = DialogResult.OK, Bounds = new Rectangle(323, 299, 75, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            Button cancel = new() { Name = "cancel", Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(404, 299, 75, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            dialog.Controls.AddRange(new Control[] { note, ok, cancel });
            dialog.AcceptButton = ok;
            dialog.CancelButton = cancel;
            IWindowsFormsEditorService service = provider?.GetService(typeof(IWindowsFormsEditorService)) as IWindowsFormsEditorService;
            DialogResult result = service != null ? service.ShowDialog(dialog) : dialog.ShowDialog();
            return result == DialogResult.OK ? note.Text : value;
        }
    }
}
