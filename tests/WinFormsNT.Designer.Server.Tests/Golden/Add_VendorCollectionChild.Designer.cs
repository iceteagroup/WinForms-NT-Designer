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
            this.legend1 = new Vendor.Gauges.Legend();
            this.legendEntry1 = new Vendor.Gauges.LegendEntry();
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
            // legend1
            // 
            this.legend1.Entries.Add(this.legendEntry1);
            this.legend1.Location = new System.Drawing.Point(112, 39);
            this.legend1.Name = "legend1";
            this.legend1.Size = new System.Drawing.Size(120, 40);
            this.legend1.TabIndex = 2;
            // 
            // legendEntry1
            // 
            this.legendEntry1.Text = "First";
            // 
            // GaugesForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(200, 100);
            this.Controls.Add(this.legend1);
            this.Controls.Add(this.fragile1);
            this.Controls.Add(this.dial1);
            this.Name = "GaugesForm";
            this.Text = "Gauges";
            this.ResumeLayout(false);

        }

        #endregion

        private Vendor.Gauges.Dial dial1;
        private Vendor.Gauges.Fragile fragile1;
        private Vendor.Gauges.Legend legend1;
        private Vendor.Gauges.LegendEntry legendEntry1;
    }
}
