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
            this.produceList = new System.Windows.Forms.ListView();
            this.nameColumn = new System.Windows.Forms.ColumnHeader();
            this.plainList = new System.Windows.Forms.ListView();
            this.listView1 = new System.Windows.Forms.ListView();
            this.columnHeader1 = new System.Windows.Forms.ColumnHeader();
            System.Windows.Forms.ListViewGroup listViewGroup1 = new System.Windows.Forms.ListViewGroup("Fruit", System.Windows.Forms.HorizontalAlignment.Left);
            System.Windows.Forms.ListViewGroup listViewGroup2 = new System.Windows.Forms.ListViewGroup("Vegetables", System.Windows.Forms.HorizontalAlignment.Left);
            System.Windows.Forms.ListViewGroup listViewGroup3 = new System.Windows.Forms.ListViewGroup("Fruit", System.Windows.Forms.HorizontalAlignment.Left);
            System.Windows.Forms.ListViewGroup listViewGroup4 = new System.Windows.Forms.ListViewGroup("Vegetables", System.Windows.Forms.HorizontalAlignment.Left);
            this.SuspendLayout();
            //
            // produceList
            //
            this.produceList.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
                        this.nameColumn});
            listViewGroup1.Name = "listViewGroup1";
            listViewGroup2.Name = "listViewGroup2";
            this.produceList.Groups.AddRange(new System.Windows.Forms.ListViewGroup[] {
                        listViewGroup1,
                        listViewGroup2});
            this.produceList.Items.AddRange(new System.Windows.Forms.ListViewItem[] {
                        new System.Windows.Forms.ListViewItem("Apple", listViewGroup1),
                        new System.Windows.Forms.ListViewItem("Carrot", listViewGroup2),
                        new System.Windows.Forms.ListViewItem("Salt")});
            this.produceList.Location = new System.Drawing.Point(12, 12);
            this.produceList.Name = "produceList";
            this.produceList.Size = new System.Drawing.Size(200, 160);
            this.produceList.TabIndex = 0;
            this.produceList.UseCompatibleStateImageBehavior = false;
            this.produceList.View = System.Windows.Forms.View.Details;
            //
            // nameColumn
            //
            this.nameColumn.Text = "Name";
            this.nameColumn.Width = 160;
            //
            // plainList
            //
            this.plainList.Items.AddRange(new System.Windows.Forms.ListViewItem[] {
                        new System.Windows.Forms.ListViewItem("One"),
                        new System.Windows.Forms.ListViewItem("Two")});
            this.plainList.Location = new System.Drawing.Point(224, 12);
            this.plainList.Name = "plainList";
            this.plainList.Size = new System.Drawing.Size(120, 160);
            this.plainList.TabIndex = 1;
            this.plainList.UseCompatibleStateImageBehavior = false;
            this.plainList.View = System.Windows.Forms.View.List;
            // 
            // listView1
            // 
            this.listView1.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
                        this.columnHeader1});
            listViewGroup3.Name = "listViewGroup1";
            listViewGroup4.Name = "listViewGroup2";
            this.listView1.Groups.AddRange(new System.Windows.Forms.ListViewGroup[] {
                        listViewGroup3,
                        listViewGroup4});
            this.listView1.Items.AddRange(new System.Windows.Forms.ListViewItem[] {
                        new System.Windows.Forms.ListViewItem("Apple", listViewGroup3),
                        new System.Windows.Forms.ListViewItem("Carrot", listViewGroup4),
                        new System.Windows.Forms.ListViewItem("Salt")});
            this.listView1.Location = new System.Drawing.Point(20, 20);
            this.listView1.Name = "listView1";
            this.listView1.Size = new System.Drawing.Size(200, 160);
            this.listView1.TabIndex = 2;
            this.listView1.UseCompatibleStateImageBehavior = false;
            this.listView1.View = System.Windows.Forms.View.Details;
            // 
            // columnHeader1
            // 
            this.columnHeader1.Name = "columnHeader1";
            this.columnHeader1.Text = "Name";
            this.columnHeader1.Width = 160;
            //
            // ListGroupsForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(356, 184);
            this.Controls.Add(this.listView1);
            this.Controls.Add(this.plainList);
            this.Controls.Add(this.produceList);
            this.Name = "ListGroupsForm";
            this.Text = "Groups of a list";
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.ListView produceList;
        private System.Windows.Forms.ColumnHeader nameColumn;
        private System.Windows.Forms.ListView plainList;
        private System.Windows.Forms.ListView listView1;
        private System.Windows.Forms.ColumnHeader columnHeader1;
    }
}
