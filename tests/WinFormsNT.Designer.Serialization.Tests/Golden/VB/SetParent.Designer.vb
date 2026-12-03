<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class GroupsForm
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
        Me.optionsGroup = New System.Windows.Forms.GroupBox()
        Me.smallRadio = New System.Windows.Forms.RadioButton()
        Me.mediumRadio = New System.Windows.Forms.RadioButton()
        Me.largeRadio = New System.Windows.Forms.RadioButton()
        Me.previewPanel = New System.Windows.Forms.Panel()
        Me.previewLabel = New System.Windows.Forms.Label()
        Me.optionsGroup.SuspendLayout()
        Me.previewPanel.SuspendLayout()
        Me.SuspendLayout()
        '
        'optionsGroup
        '
        Me.optionsGroup.Controls.Add(Me.previewLabel)
        Me.optionsGroup.Controls.Add(Me.largeRadio)
        Me.optionsGroup.Controls.Add(Me.mediumRadio)
        Me.optionsGroup.Controls.Add(Me.smallRadio)
        Me.optionsGroup.Dock = System.Windows.Forms.DockStyle.Left
        Me.optionsGroup.Location = New System.Drawing.Point(0, 0)
        Me.optionsGroup.Name = "optionsGroup"
        Me.optionsGroup.Size = New System.Drawing.Size(140, 220)
        Me.optionsGroup.TabIndex = 0
        Me.optionsGroup.TabStop = False
        Me.optionsGroup.Text = "Size"
        '
        'smallRadio
        '
        Me.smallRadio.AutoSize = True
        Me.smallRadio.Location = New System.Drawing.Point(12, 24)
        Me.smallRadio.Name = "smallRadio"
        Me.smallRadio.Size = New System.Drawing.Size(54, 19)
        Me.smallRadio.TabIndex = 0
        Me.smallRadio.Text = "Small"
        Me.smallRadio.UseVisualStyleBackColor = True
        '
        'mediumRadio
        '
        Me.mediumRadio.AutoSize = True
        Me.mediumRadio.Checked = True
        Me.mediumRadio.Location = New System.Drawing.Point(12, 49)
        Me.mediumRadio.Name = "mediumRadio"
        Me.mediumRadio.Size = New System.Drawing.Size(70, 19)
        Me.mediumRadio.TabIndex = 1
        Me.mediumRadio.TabStop = True
        Me.mediumRadio.Text = "Medium"
        Me.mediumRadio.UseVisualStyleBackColor = True
        '
        'largeRadio
        '
        Me.largeRadio.AutoSize = True
        Me.largeRadio.Location = New System.Drawing.Point(12, 74)
        Me.largeRadio.Name = "largeRadio"
        Me.largeRadio.Size = New System.Drawing.Size(52, 19)
        Me.largeRadio.TabIndex = 2
        Me.largeRadio.Text = "Large"
        Me.largeRadio.UseVisualStyleBackColor = True
        '
        'previewPanel
        '
        Me.previewPanel.AutoScroll = True
        Me.previewPanel.BackColor = System.Drawing.SystemColors.Window
        Me.previewPanel.BorderStyle = System.Windows.Forms.BorderStyle.Fixed3D
        Me.previewPanel.Dock = System.Windows.Forms.DockStyle.Fill
        Me.previewPanel.Location = New System.Drawing.Point(140, 0)
        Me.previewPanel.Name = "previewPanel"
        Me.previewPanel.Padding = New System.Windows.Forms.Padding(8, 6, 8, 6)
        Me.previewPanel.Size = New System.Drawing.Size(260, 220)
        Me.previewPanel.TabIndex = 1
        '
        'previewLabel
        '
        Me.previewLabel.Dock = System.Windows.Forms.DockStyle.Top
        Me.previewLabel.Location = New System.Drawing.Point(8, 6)
        Me.previewLabel.Name = "previewLabel"
        Me.previewLabel.Size = New System.Drawing.Size(240, 40)
        Me.previewLabel.TabIndex = 0
        Me.previewLabel.Text = "Preview"
        '
        'GroupsForm
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(7.0!, 15.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.ClientSize = New System.Drawing.Size(400, 220)
        Me.Controls.Add(Me.previewPanel)
        Me.Controls.Add(Me.optionsGroup)
        Me.Name = "GroupsForm"
        Me.Text = "Groups"
        Me.optionsGroup.ResumeLayout(False)
        Me.optionsGroup.PerformLayout()
        Me.previewPanel.ResumeLayout(False)
        Me.ResumeLayout(False)

    End Sub

    Friend WithEvents optionsGroup As System.Windows.Forms.GroupBox
    Friend WithEvents smallRadio As System.Windows.Forms.RadioButton
    Friend WithEvents mediumRadio As System.Windows.Forms.RadioButton
    Friend WithEvents largeRadio As System.Windows.Forms.RadioButton
    Friend WithEvents previewPanel As System.Windows.Forms.Panel
    Friend WithEvents previewLabel As System.Windows.Forms.Label
End Class
