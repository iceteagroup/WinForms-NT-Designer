<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class InheritedForm
    Inherits InheritedBaseForm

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
        Me.agreeCheckBox = New System.Windows.Forms.CheckBox()
        Me.contentPanel.SuspendLayout()
        Me.SuspendLayout()
        '
        'contentPanel
        '
        Me.contentPanel.Controls.Add(Me.agreeCheckBox)
        AddHandler Me.contentPanel.Click, AddressOf Me.okButton_Click
        '
        'okButton
        '
        Me.okButton.Text = "Save"
        AddHandler Me.okButton.Click, AddressOf Me.okButton_Click
        '
        'agreeCheckBox
        '
        Me.agreeCheckBox.AutoSize = True
        Me.agreeCheckBox.Location = New System.Drawing.Point(12, 12)
        Me.agreeCheckBox.Name = "agreeCheckBox"
        Me.agreeCheckBox.Size = New System.Drawing.Size(123, 19)
        Me.agreeCheckBox.TabIndex = 0
        Me.agreeCheckBox.Text = "I agree to the terms"
        Me.agreeCheckBox.UseVisualStyleBackColor = True
        '
        'InheritedForm
        '
        Me.ClientSize = New System.Drawing.Size(360, 220)
        Me.Name = "InheritedForm"
        Me.Text = "InheritedForm"
        Me.contentPanel.ResumeLayout(False)
        Me.contentPanel.PerformLayout()
        Me.ResumeLayout(False)
        Me.PerformLayout()

    End Sub

    Friend WithEvents agreeCheckBox As System.Windows.Forms.CheckBox
End Class
