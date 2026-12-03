namespace App
{
    partial class PlannerForm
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
            this.planner1 = new Vendor.Gauges.Planner();
            this.SuspendLayout();
            //
            // planner1
            //
            this.planner1.Location = new System.Drawing.Point(12, 12);
            this.planner1.Name = "planner1";
            this.planner1.Size = new System.Drawing.Size(120, 22);
            this.planner1.TabIndex = 0;
            //
            // PlannerForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(240, 140);
            this.Controls.Add(this.planner1);
            this.Name = "PlannerForm";
            this.Text = "Planner";
            this.ResumeLayout(false);

        }

        #endregion

        private Vendor.Gauges.Planner planner1;
    }
}
