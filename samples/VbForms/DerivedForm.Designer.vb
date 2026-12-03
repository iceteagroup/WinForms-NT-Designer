<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class DerivedForm
    Inherits VbForms.BaseForm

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
        Me.NotesTextBox = New System.Windows.Forms.TextBox()
        Me.SuspendLayout()
        '
        'HeaderLabel
        '
        Me.HeaderLabel.Text = "Derived"
        '
        'OkButton
        '
        Me.OkButton.Text = "Save"
        '
        'NotesTextBox
        '
        Me.NotesTextBox.Location = New System.Drawing.Point(12, 44)
        Me.NotesTextBox.Multiline = True
        Me.NotesTextBox.Name = "NotesTextBox"
        Me.NotesTextBox.Size = New System.Drawing.Size(260, 70)
        Me.NotesTextBox.TabIndex = 2
        '
        'DerivedForm
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(7.0!, 15.0!)
        Me.ClientSize = New System.Drawing.Size(284, 161)
        Me.Controls.Add(Me.NotesTextBox)
        Me.Name = "DerivedForm"
        Me.Text = "Derived"
        Me.Controls.SetChildIndex(Me.OkButton, 0)
        Me.Controls.SetChildIndex(Me.HeaderLabel, 0)
        Me.Controls.SetChildIndex(Me.NotesTextBox, 0)
        Me.ResumeLayout(False)
        Me.PerformLayout()

    End Sub

    Friend WithEvents NotesTextBox As System.Windows.Forms.TextBox
End Class
