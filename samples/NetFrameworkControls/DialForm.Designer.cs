// Point, Size and SizeF are written without their namespace, as the designer writes them for .NET Framework: there the
// SystemDrawing-NT package gives the framework's System.Drawing.dll the extern alias sdc, and only the package's
// global using aliases name these structs.

namespace NetFrameworkControls
{
    partial class DialForm
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        private void InitializeComponent()
        {
            this.dial = new NetFrameworkControls.Dial();
            this.label = new System.Windows.Forms.Label();
            this.SuspendLayout();
            //
            // dial
            //
            this.dial.Location = new Point(24, 24);
            this.dial.Name = "dial";
            this.dial.Size = new Size(96, 96);
            this.dial.TabIndex = 0;
            this.dial.Value = 70;
            //
            // label
            //
            this.label.AutoSize = true;
            this.label.Location = new Point(136, 64);
            this.label.Name = "label";
            this.label.Size = new Size(80, 15);
            this.label.TabIndex = 1;
            this.label.Text = "Built for net48";
            //
            // DialForm
            //
            this.AutoScaleDimensions = new SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new Size(320, 144);
            this.Controls.Add(this.dial);
            this.Controls.Add(this.label);
            this.Name = "DialForm";
            this.Text = "Dial";
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        #endregion

        private NetFrameworkControls.Dial dial;
        private System.Windows.Forms.Label label;
    }
}
