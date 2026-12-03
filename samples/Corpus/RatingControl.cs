using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Corpus
{
    /// <summary>A control drawn by its own code (no designer file): a row of stars.</summary>
    public class RatingControl : Control
    {
        private int value = 3;

        public RatingControl()
        {
            Size = new Size(120, 24);
        }

        [DefaultValue(3)]
        public int Value
        {
            get => value;
            set
            {
                this.value = Math.Clamp(value, 0, 5);
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            for (int i = 0; i < 5; i++)
            {
                using Brush brush = new SolidBrush(i < value ? Color.Goldenrod : Color.LightGray);
                e.Graphics.FillRectangle(brush, i * 24 + 2, 2, 20, 20);
            }
        }
    }
}
