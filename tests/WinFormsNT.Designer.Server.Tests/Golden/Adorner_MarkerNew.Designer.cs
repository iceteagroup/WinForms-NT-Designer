namespace App
{
    partial class MarkersForm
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
            this.marker1 = new Vendor.Gauges.Marker();
            this.marker2 = new Vendor.Gauges.Marker();
            this.marker3 = new Vendor.Gauges.Marker();
            this.SuspendLayout();
            //
            // marker1
            //
            this.marker1.Location = new System.Drawing.Point(12, 12);
            this.marker1.Name = "marker1";
            this.marker1.Size = new System.Drawing.Size(80, 22);
            this.marker1.TabIndex = 0;
            this.marker1.Text = "North";
            //
            // marker2
            //
            this.marker2.Location = new System.Drawing.Point(12, 40);
            this.marker2.Name = "marker2";
            this.marker2.Size = new System.Drawing.Size(80, 22);
            this.marker2.TabIndex = 1;
            this.marker2.Text = "South";
            // 
            // marker3
            // 
            this.marker3.Location = new System.Drawing.Point(12, 68);
            this.marker3.Name = "marker3";
            this.marker3.Size = new System.Drawing.Size(80, 22);
            this.marker3.TabIndex = 2;
            this.marker3.Text = "East";
            //
            // MarkersForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(240, 140);
            this.Controls.Add(this.marker2);
            this.Controls.Add(this.marker1);
            this.Controls.Add(this.marker3);
            this.Name = "MarkersForm";
            this.Text = "Markers";
            this.ResumeLayout(false);

        }

        #endregion

        private Vendor.Gauges.Marker marker1;
        private Vendor.Gauges.Marker marker2;
        private Vendor.Gauges.Marker marker3;
    }
}
