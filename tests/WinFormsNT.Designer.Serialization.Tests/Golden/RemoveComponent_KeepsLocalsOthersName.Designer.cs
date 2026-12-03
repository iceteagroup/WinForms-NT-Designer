namespace Corpus
{
    partial class ListGroupsForm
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
            this.plainList = new System.Windows.Forms.ListView();
            System.Windows.Forms.ListViewGroup listViewGroup1 = new System.Windows.Forms.ListViewGroup("Fruit", System.Windows.Forms.HorizontalAlignment.Left);
            System.Windows.Forms.ListViewGroup listViewGroup2 = new System.Windows.Forms.ListViewGroup("Vegetables", System.Windows.Forms.HorizontalAlignment.Left);
            this.SuspendLayout();
            listViewGroup1.Name = "listViewGroup1";
            listViewGroup2.Name = "listViewGroup2";
            //
            // plainList
            //
            this.plainList.Items.AddRange(new System.Windows.Forms.ListViewItem[] {
                        new System.Windows.Forms.ListViewItem("One", listViewGroup1),
                        new System.Windows.Forms.ListViewItem("Two")});
            this.plainList.Location = new System.Drawing.Point(224, 12);
            this.plainList.Name = "plainList";
            this.plainList.Size = new System.Drawing.Size(120, 160);
            this.plainList.TabIndex = 1;
            this.plainList.UseCompatibleStateImageBehavior = false;
            this.plainList.View = System.Windows.Forms.View.List;
            //
            // ListGroupsForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(356, 184);
            this.Controls.Add(this.plainList);
            this.Name = "ListGroupsForm";
            this.Text = "Groups of a list";
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.ListView plainList;
    }
}
