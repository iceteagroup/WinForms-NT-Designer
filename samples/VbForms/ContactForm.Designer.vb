<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class ContactForm
    Inherits System.Windows.Forms.Form

    'ContactForm overrides dispose to clean up the component list.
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
        Me.NameTextBox = New System.Windows.Forms.TextBox()
        Me.HomeAddress = New VbForms.AddressControl()
        Me.SaveButton = New System.Windows.Forms.Button()
        Me.SuspendLayout()
        '
        'NameTextBox
        '
        Me.NameTextBox.Location = New System.Drawing.Point(12, 12)
        Me.NameTextBox.Name = "NameTextBox"
        Me.NameTextBox.Size = New System.Drawing.Size(216, 23)
        Me.NameTextBox.TabIndex = 0
        '
        'HomeAddress
        '
        Me.HomeAddress.Location = New System.Drawing.Point(12, 41)
        Me.HomeAddress.Name = "HomeAddress"
        Me.HomeAddress.Size = New System.Drawing.Size(216, 60)
        Me.HomeAddress.TabIndex = 1
        '
        'SaveButton
        '
        Me.SaveButton.Location = New System.Drawing.Point(153, 107)
        Me.SaveButton.Name = "SaveButton"
        Me.SaveButton.Size = New System.Drawing.Size(75, 23)
        Me.SaveButton.TabIndex = 2
        Me.SaveButton.Text = "Save"
        Me.SaveButton.UseVisualStyleBackColor = True
        '
        'ContactForm
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(7.0!, 15.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.ClientSize = New System.Drawing.Size(240, 142)
        Me.Controls.Add(Me.SaveButton)
        Me.Controls.Add(Me.HomeAddress)
        Me.Controls.Add(Me.NameTextBox)
        Me.Name = "ContactForm"
        Me.Text = "Contact"
        Me.ResumeLayout(False)
        Me.PerformLayout()

    End Sub

    Friend WithEvents NameTextBox As System.Windows.Forms.TextBox
    Friend WithEvents HomeAddress As VbForms.AddressControl
    Friend WithEvents SaveButton As System.Windows.Forms.Button
End Class
