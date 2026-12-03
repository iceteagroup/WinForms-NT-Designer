namespace CustomControls
{
    partial class SamplerForm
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
            this.sampler1 = new CustomControls.Sampler();
            this.sampler2 = new CustomControls.Sampler();
            CustomControls.Marker marker1 = new CustomControls.Marker();
            CustomControls.Marker marker2 = new CustomControls.Marker();
            this.SuspendLayout();
            // 
            // sampler1
            // 
            this.sampler1.Location = new System.Drawing.Point(12, 12);
            marker1.Label = "Start";
            marker1.Position = 10;
            this.sampler1.Markers.Add(marker1);
            this.sampler1.Name = "sampler1";
            this.sampler1.Size = new System.Drawing.Size(240, 48);
            this.sampler1.TabIndex = 0;
            this.sampler1.Ticks = new int[] {
        10,
        20};
            // 
            // sampler2
            // 
            this.sampler2.Location = new System.Drawing.Point(20, 20);
            marker2.Label = "Start";
            marker2.Position = 10;
            this.sampler2.Markers.Add(marker2);
            this.sampler2.Name = "sampler2";
            this.sampler2.Size = new System.Drawing.Size(240, 48);
            this.sampler2.TabIndex = 1;
            this.sampler2.Ticks = new int[] {
        10,
        20};
            // 
            // SamplerForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(264, 72);
            this.Controls.Add(this.sampler2);
            this.Controls.Add(this.sampler1);
            this.Name = "SamplerForm";
            this.Text = "Sampler";
            this.ResumeLayout(false);

        }

        #endregion

        private CustomControls.Sampler sampler1;
        private CustomControls.Sampler sampler2;
    }
}
