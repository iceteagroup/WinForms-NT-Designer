namespace App
{
    partial class GaugesForm
    {
        /// <summary>
        /// The components that need disposing with the form.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Disposes the components the designer created.
        /// </summary>
        /// <param name="disposing">true when called from Dispose().</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Creates and lays out the components (maintained by the designer).
        /// </summary>
        private void InitializeComponent()
        {
            this.dial1 = new Vendor.Gauges.Dial();
            this.fragile1 = new Vendor.Gauges.Fragile();
            this.ruler1 = new Vendor.Gauges.Ruler();
            this.SuspendLayout();
            // 
            // dial1
            // 
            this.dial1.Location = new System.Drawing.Point(12, 12);
            this.dial1.Name = "dial1";
            this.dial1.Size = new System.Drawing.Size(64, 64);
            this.dial1.TabIndex = 0;
            this.dial1.Value = 25;
            // 
            // fragile1
            // 
            this.fragile1.Location = new System.Drawing.Point(96, 30);
            this.fragile1.Name = "fragile1";
            this.fragile1.Size = new System.Drawing.Size(80, 24);
            this.fragile1.TabIndex = 1;
            // 
            // ruler1
            // 
            this.ruler1.Location = new System.Drawing.Point(112, 39);
            this.ruler1.Marks.Add(0);
            this.ruler1.Marks.Add(50);
            this.ruler1.Marks.Add(100);
            this.ruler1.Name = "ruler1";
            this.ruler1.Size = new System.Drawing.Size(160, 16);
            this.ruler1.TabIndex = 2;
            // 
            // GaugesForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(200, 100);
            this.Controls.Add(this.ruler1);
            this.Controls.Add(this.fragile1);
            this.Controls.Add(this.dial1);
            this.Name = "GaugesForm";
            this.Text = "Gauges";
            this.ResumeLayout(false);

        }

        #endregion

        private Vendor.Gauges.Dial dial1;
        private Vendor.Gauges.Fragile fragile1;
        private Vendor.Gauges.Ruler ruler1;
    }
}
