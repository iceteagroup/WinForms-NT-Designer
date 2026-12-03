<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class ListsForm
    Inherits System.Windows.Forms.Form

    'Form overrides dispose to clean up the component list.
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
        Me.fruitList = New System.Windows.Forms.ListBox()
        Me.toppingsList = New System.Windows.Forms.CheckedListBox()
        Me.sizeUpDown = New System.Windows.Forms.DomainUpDown()
        Me.SuspendLayout()
        '
        'fruitList
        '
        Me.fruitList.Items.AddRange(New Object() {"Apple", "Mango"})
        Me.fruitList.FormattingEnabled = True
        Me.fruitList.ItemHeight = 15
        Me.fruitList.Location = New System.Drawing.Point(12, 12)
        Me.fruitList.Name = "fruitList"
        Me.fruitList.SelectionMode = System.Windows.Forms.SelectionMode.MultiExtended
        Me.fruitList.Size = New System.Drawing.Size(120, 139)
        Me.fruitList.TabIndex = 0
        '
        'toppingsList
        '
        Me.toppingsList.Items.AddRange(New Object() {"Nuts", "Honey", "Yogurt"})
        Me.toppingsList.CheckOnClick = True
        Me.toppingsList.FormattingEnabled = True
        Me.toppingsList.Location = New System.Drawing.Point(144, 12)
        Me.toppingsList.Name = "toppingsList"
        Me.toppingsList.Size = New System.Drawing.Size(120, 94)
        Me.toppingsList.TabIndex = 1
        '
        'sizeUpDown
        '
        Me.sizeUpDown.Items.Add("Small")
        Me.sizeUpDown.Items.Add("Medium")
        Me.sizeUpDown.Items.Add("Large")
        Me.sizeUpDown.Location = New System.Drawing.Point(144, 120)
        Me.sizeUpDown.Name = "sizeUpDown"
        Me.sizeUpDown.Size = New System.Drawing.Size(120, 23)
        Me.sizeUpDown.TabIndex = 2
        Me.sizeUpDown.Text = "Medium"
        '
        'ListsForm
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(7.0!, 15.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.ClientSize = New System.Drawing.Size(276, 163)
        Me.Controls.Add(Me.sizeUpDown)
        Me.Controls.Add(Me.toppingsList)
        Me.Controls.Add(Me.fruitList)
        Me.Name = "ListsForm"
        Me.Text = "Lists"
        Me.ResumeLayout(False)

    End Sub

    Friend WithEvents fruitList As System.Windows.Forms.ListBox
    Friend WithEvents toppingsList As System.Windows.Forms.CheckedListBox
    Friend WithEvents sizeUpDown As System.Windows.Forms.DomainUpDown
End Class
