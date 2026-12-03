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
            this.deck1 = new Vendor.Gauges.Deck();
            this.dial2 = new Vendor.Gauges.Dial();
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
            // deck1
            // 
            this.deck1.Controls.Add(this.dial2);
            this.deck1.Location = new System.Drawing.Point(112, 39);
            this.deck1.Name = "deck1";
            this.deck1.Size = new System.Drawing.Size(160, 80);
            this.deck1.TabIndex = 2;
            // 
            // dial2
            // 
            this.dial2.Name = "dial2";
            this.dial2.Size = new System.Drawing.Size(64, 64);
            this.dial2.TabIndex = 0;
            this.dial2.Value = 50;
            // 
            // GaugesForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(200, 100);
            this.Controls.Add(this.deck1);
            this.Controls.Add(this.fragile1);
            this.Controls.Add(this.dial1);
            this.Name = "GaugesForm";
            this.Text = "Gauges";
            this.ResumeLayout(false);

        }

        #endregion

        private Vendor.Gauges.Dial dial1;
        private Vendor.Gauges.Fragile fragile1;
        private Vendor.Gauges.Deck deck1;
        private Vendor.Gauges.Dial dial2;
    }
}
