<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class DataEntryForm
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
        Me.phoneLabel = New System.Windows.Forms.Label()
        Me.phoneMaskedTextBox = New System.Windows.Forms.MaskedTextBox()
        Me.birthLabel = New System.Windows.Forms.Label()
        Me.birthPicker = New System.Windows.Forms.DateTimePicker()
        Me.commentTextBox = New System.Windows.Forms.TextBox()
        Me.SuspendLayout()
        '
        'phoneLabel
        '
        Me.phoneLabel.AutoSize = True
        Me.phoneLabel.BackColor = System.Drawing.Color.FromArgb(CType(CType(240, Byte), Integer), CType(CType(240, Byte), Integer), CType(CType(255, Byte), Integer))
        Me.phoneLabel.Font = New System.Drawing.Font("Segoe UI", 9.5!, System.Drawing.FontStyle.Italic, System.Drawing.GraphicsUnit.Point)
        Me.phoneLabel.Location = New System.Drawing.Point(12, 15)
        Me.phoneLabel.Name = "phoneLabel"
        Me.phoneLabel.Size = New System.Drawing.Size(44, 15)
        Me.phoneLabel.TabIndex = 0
        Me.phoneLabel.Text = "Phone" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & """mobile"""
        '
        'phoneMaskedTextBox
        '
        Me.phoneMaskedTextBox.Anchor = CType(System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Right, System.Windows.Forms.AnchorStyles)
        Me.phoneMaskedTextBox.Location = New System.Drawing.Point(90, 12)
        Me.phoneMaskedTextBox.Mask = "(999) 000-0000"
        Me.phoneMaskedTextBox.Name = "phoneMaskedTextBox"
        Me.phoneMaskedTextBox.Size = New System.Drawing.Size(120, 23)
        Me.phoneMaskedTextBox.TabIndex = 1
        '
        'birthLabel
        '
        Me.birthLabel.AutoSize = True
        Me.birthLabel.Location = New System.Drawing.Point(12, 44)
        Me.birthLabel.Name = "birthLabel"
        Me.birthLabel.Size = New System.Drawing.Size(54, 15)
        Me.birthLabel.TabIndex = 2
        Me.birthLabel.Text = "Birthday:"
        '
        'birthPicker
        '
        Me.birthPicker.Format = System.Windows.Forms.DateTimePickerFormat.Short
        Me.birthPicker.Location = New System.Drawing.Point(90, 41)
        Me.birthPicker.Name = "birthPicker"
        Me.birthPicker.Size = New System.Drawing.Size(120, 23)
        Me.birthPicker.TabIndex = 3
        '
        'commentTextBox
        '
        Me.commentTextBox.Anchor = CType(((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Bottom) Or System.Windows.Forms.AnchorStyles.Left) Or System.Windows.Forms.AnchorStyles.Right, System.Windows.Forms.AnchorStyles)
        Me.commentTextBox.Location = New System.Drawing.Point(12, 76)
        Me.commentTextBox.Multiline = True
        Me.commentTextBox.Name = "commentTextBox"
        Me.commentTextBox.Size = New System.Drawing.Size(320, 120)
        Me.commentTextBox.TabIndex = 4
        '
        'DataEntryForm
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(7.0!, 15.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.ClientSize = New System.Drawing.Size(344, 208)
        Me.Controls.Add(Me.commentTextBox)
        Me.Controls.Add(Me.birthPicker)
        Me.Controls.Add(Me.birthLabel)
        Me.Controls.Add(Me.phoneMaskedTextBox)
        Me.Controls.Add(Me.phoneLabel)
        Me.Name = "DataEntryForm"
        Me.Text = "Contact"
        Me.ResumeLayout(False)
        Me.PerformLayout()

    End Sub

    Friend WithEvents phoneLabel As System.Windows.Forms.Label
    Friend WithEvents phoneMaskedTextBox As System.Windows.Forms.MaskedTextBox
    Friend WithEvents birthLabel As System.Windows.Forms.Label
    Friend WithEvents birthPicker As System.Windows.Forms.DateTimePicker
    Friend WithEvents commentTextBox As System.Windows.Forms.TextBox
End Class
