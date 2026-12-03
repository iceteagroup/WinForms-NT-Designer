<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class ListsForm
    Inherits System.Windows.Forms.Form

    'ListsForm overrides dispose to clean up the component list.
    <System.Diagnostics.DebuggerNonUserCode()>
    Protected Overrides Sub Dispose(ByVal disposing As Boolean)
        Try
            If disposing AndAlso components IsNot Nothing Then
                components.Dispose()
            End If
        Finally
            MyBase.Dispose(disposing)
        End Try
    End Sub

    'Required by the Windows Form Designer
    Private components As System.ComponentModel.IContainer

    'NOTE: The following procedure is required by the Windows Form Designer
    'It can be modified using the Windows Form Designer.  
    'Do not modify it using the code editor.
    <System.Diagnostics.DebuggerStepThrough()>
    Private Sub InitializeComponent()
        Dim ListViewItem1 As System.Windows.Forms.ListViewItem = New System.Windows.Forms.ListViewItem(New String() {"Apple", "Red"}, -1)
        Dim ListViewItem2 As System.Windows.Forms.ListViewItem = New System.Windows.Forms.ListViewItem(New String() {"Banana", "Yellow"}, -1)
        Me.FruitList = New System.Windows.Forms.ListBox()
        Me.SizeCombo = New System.Windows.Forms.ComboBox()
        Me.FruitView = New System.Windows.Forms.ListView()
        Me.NameColumn = CType(New System.Windows.Forms.ColumnHeader(), System.Windows.Forms.ColumnHeader)
        Me.ColorColumn = CType(New System.Windows.Forms.ColumnHeader(), System.Windows.Forms.ColumnHeader)
        Me.ToppingsList = New System.Windows.Forms.CheckedListBox()
        Me.SuspendLayout()
        '
        'FruitList
        '
        Me.FruitList.FormattingEnabled = True
        Me.FruitList.ItemHeight = 15
        Me.FruitList.Items.AddRange(New Object() {"Apple", "Banana", "Cherry"})
        Me.FruitList.Location = New System.Drawing.Point(12, 12)
        Me.FruitList.Name = "FruitList"
        Me.FruitList.Size = New System.Drawing.Size(120, 94)
        Me.FruitList.TabIndex = 0
        '
        'SizeCombo
        '
        Me.SizeCombo.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList
        Me.SizeCombo.FormattingEnabled = True
        Me.SizeCombo.Items.AddRange(New Object() {"Small", "Medium", "Large"})
        Me.SizeCombo.Location = New System.Drawing.Point(138, 12)
        Me.SizeCombo.Name = "SizeCombo"
        Me.SizeCombo.Size = New System.Drawing.Size(121, 23)
        Me.SizeCombo.TabIndex = 1
        '
        'FruitView
        '
        Me.FruitView.Columns.AddRange(New System.Windows.Forms.ColumnHeader() {Me.NameColumn, Me.ColorColumn})
        Me.FruitView.Items.AddRange(New System.Windows.Forms.ListViewItem() {ListViewItem1, ListViewItem2})
        Me.FruitView.Location = New System.Drawing.Point(12, 112)
        Me.FruitView.Name = "FruitView"
        Me.FruitView.Size = New System.Drawing.Size(247, 97)
        Me.FruitView.TabIndex = 2
        Me.FruitView.UseCompatibleStateImageBehavior = False
        Me.FruitView.View = System.Windows.Forms.View.Details
        '
        'NameColumn
        '
        Me.NameColumn.Text = "Name"
        Me.NameColumn.Width = 120
        '
        'ColorColumn
        '
        Me.ColorColumn.Text = "Color"
        '
        'ToppingsList
        '
        Me.ToppingsList.CheckOnClick = True
        Me.ToppingsList.FormattingEnabled = True
        Me.ToppingsList.Items.AddRange(New Object() {"Cheese", "Olives"})
        Me.ToppingsList.Location = New System.Drawing.Point(138, 41)
        Me.ToppingsList.Name = "ToppingsList"
        Me.ToppingsList.Size = New System.Drawing.Size(121, 58)
        Me.ToppingsList.TabIndex = 3
        '
        'ListsForm
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(7.0!, 15.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.ClientSize = New System.Drawing.Size(271, 221)
        Me.Controls.Add(Me.ToppingsList)
        Me.Controls.Add(Me.FruitView)
        Me.Controls.Add(Me.SizeCombo)
        Me.Controls.Add(Me.FruitList)
        Me.Name = "ListsForm"
        Me.Text = "Lists"
        Me.ResumeLayout(False)

    End Sub

    Friend WithEvents FruitList As System.Windows.Forms.ListBox
    Friend WithEvents SizeCombo As System.Windows.Forms.ComboBox
    Friend WithEvents FruitView As System.Windows.Forms.ListView
    Friend WithEvents NameColumn As System.Windows.Forms.ColumnHeader
    Friend WithEvents ColorColumn As System.Windows.Forms.ColumnHeader
    Friend WithEvents ToppingsList As System.Windows.Forms.CheckedListBox
End Class
