namespace App
{
    partial class DeckForm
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
            this.deck1 = new Vendor.Gauges.Deck();
            this.dial1 = new Vendor.Gauges.Dial();
            this.dial2 = new Vendor.Gauges.Dial();
            this.deck1.SuspendLayout();
            this.SuspendLayout();
            //
            // deck1
            //
            this.deck1.Controls.Add(this.dial1);
            this.deck1.Controls.Add(this.dial2);
            this.deck1.Location = new System.Drawing.Point(12, 40);
            this.deck1.Name = "deck1";
            this.deck1.Size = new System.Drawing.Size(240, 80);
            this.deck1.TabIndex = 0;
            //
            // dial1
            //
            this.dial1.Location = new System.Drawing.Point(8, 8);
            this.dial1.Name = "dial1";
            this.dial1.Size = new System.Drawing.Size(64, 64);
            this.dial1.TabIndex = 0;
            this.dial1.Value = 25;
            // 
            // dial2
            // 
            this.dial2.Location = new System.Drawing.Point(80, 8);
            this.dial2.Name = "dial2";
            this.dial2.Size = new System.Drawing.Size(64, 64);
            this.dial2.TabIndex = 1;
            this.dial2.Value = 50;
            //
            // DeckForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(280, 140);
            this.Controls.Add(this.deck1);
            this.Name = "DeckForm";
            this.Text = "Deck";
            this.deck1.ResumeLayout(false);
            this.ResumeLayout(false);

        }

        #endregion

        private Vendor.Gauges.Deck deck1;
        private Vendor.Gauges.Dial dial1;
        private Vendor.Gauges.Dial dial2;
    }
}
