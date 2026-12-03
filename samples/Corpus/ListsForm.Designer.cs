namespace Corpus
{
    partial class ListsForm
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
            this.fruitList = new System.Windows.Forms.ListBox();
            this.toppingsList = new System.Windows.Forms.CheckedListBox();
            this.sizeUpDown = new System.Windows.Forms.DomainUpDown();
            this.SuspendLayout();
            // 
            // fruitList
            // 
            this.fruitList.Items.AddRange(new object[] {
                        "Apple",
                        "Banana",
                        "Cherry",
                        "Date"});
            this.fruitList.FormattingEnabled = true;
            this.fruitList.ItemHeight = 15;
            this.fruitList.Location = new System.Drawing.Point(12, 12);
            this.fruitList.Name = "fruitList";
            this.fruitList.SelectionMode = System.Windows.Forms.SelectionMode.MultiExtended;
            this.fruitList.Size = new System.Drawing.Size(120, 139);
            this.fruitList.TabIndex = 0;
            // 
            // toppingsList
            // 
            this.toppingsList.Items.AddRange(new object[] {
                        "Nuts",
                        "Honey",
                        "Yogurt"});
            this.toppingsList.CheckOnClick = true;
            this.toppingsList.FormattingEnabled = true;
            this.toppingsList.Location = new System.Drawing.Point(144, 12);
            this.toppingsList.Name = "toppingsList";
            this.toppingsList.Size = new System.Drawing.Size(120, 94);
            this.toppingsList.TabIndex = 1;
            // 
            // sizeUpDown
            // 
            this.sizeUpDown.Items.Add("Small");
            this.sizeUpDown.Items.Add("Medium");
            this.sizeUpDown.Items.Add("Large");
            this.sizeUpDown.Location = new System.Drawing.Point(144, 120);
            this.sizeUpDown.Name = "sizeUpDown";
            this.sizeUpDown.Size = new System.Drawing.Size(120, 23);
            this.sizeUpDown.TabIndex = 2;
            this.sizeUpDown.Text = "Medium";
            // 
            // ListsForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(276, 163);
            this.Controls.Add(this.sizeUpDown);
            this.Controls.Add(this.toppingsList);
            this.Controls.Add(this.fruitList);
            this.Name = "ListsForm";
            this.Text = "Lists";
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.ListBox fruitList;
        private System.Windows.Forms.CheckedListBox toppingsList;
        private System.Windows.Forms.DomainUpDown sizeUpDown;
    }
}
