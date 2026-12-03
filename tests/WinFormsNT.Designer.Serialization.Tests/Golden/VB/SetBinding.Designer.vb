<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class BindingForm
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
        Me.components = New System.ComponentModel.Container()
        Me.customerBindingSource = New System.Windows.Forms.BindingSource(Me.components)
        Me.customerComboBox = New System.Windows.Forms.ComboBox()
        Me.nameTextBox = New System.Windows.Forms.TextBox()
        Me.balanceTextBox = New System.Windows.Forms.TextBox()
        Me.activeCheckBox = New System.Windows.Forms.CheckBox()
        Me.customersGrid = New System.Windows.Forms.DataGridView()
        Me.idDataGridViewTextBoxColumn = New System.Windows.Forms.DataGridViewTextBoxColumn()
        Me.nameDataGridViewTextBoxColumn = New System.Windows.Forms.DataGridViewTextBoxColumn()
        Me.activeDataGridViewCheckBoxColumn = New System.Windows.Forms.DataGridViewCheckBoxColumn()
        CType(Me.customerBindingSource, System.ComponentModel.ISupportInitialize).BeginInit()
        CType(Me.customersGrid, System.ComponentModel.ISupportInitialize).BeginInit()
        Me.SuspendLayout()
        '
        'customerBindingSource
        '
        Me.customerBindingSource.DataSource = GetType(Corpus.Customer)
        '
        'customerComboBox
        '
        Me.customerComboBox.DataSource = Me.customerBindingSource
        Me.customerComboBox.DisplayMember = "Name"
        Me.customerComboBox.Location = New System.Drawing.Point(12, 12)
        Me.customerComboBox.Name = "customerComboBox"
        Me.customerComboBox.Size = New System.Drawing.Size(200, 23)
        Me.customerComboBox.TabIndex = 0
        Me.customerComboBox.ValueMember = "Id"
        '
        'nameTextBox
        '
        Me.nameTextBox.DataBindings.Add(New System.Windows.Forms.Binding("Text", Me.customerBindingSource, "Name", True))
        Me.nameTextBox.Location = New System.Drawing.Point(12, 44)
        Me.nameTextBox.Name = "nameTextBox"
        Me.nameTextBox.Size = New System.Drawing.Size(200, 23)
        Me.nameTextBox.TabIndex = 1
        '
        'balanceTextBox
        '
        Me.balanceTextBox.DataBindings.Add(New System.Windows.Forms.Binding("Text", Me.customerBindingSource, "Balance", True, System.Windows.Forms.DataSourceUpdateMode.OnPropertyChanged, Nothing, "N2"))
        Me.balanceTextBox.Location = New System.Drawing.Point(12, 76)
        Me.balanceTextBox.Name = "balanceTextBox"
        Me.balanceTextBox.Size = New System.Drawing.Size(120, 23)
        Me.balanceTextBox.TabIndex = 2
        '
        'activeCheckBox
        '
        Me.activeCheckBox.DataBindings.Add(New System.Windows.Forms.Binding("Checked", Me.customerBindingSource, "Active", True))
        Me.activeCheckBox.Location = New System.Drawing.Point(144, 76)
        Me.activeCheckBox.Name = "activeCheckBox"
        Me.activeCheckBox.Size = New System.Drawing.Size(68, 23)
        Me.activeCheckBox.TabIndex = 3
        Me.activeCheckBox.Text = "Active"
        Me.activeCheckBox.UseVisualStyleBackColor = True
        '
        'customersGrid
        '
        Me.customersGrid.AutoGenerateColumns = False
        Me.customersGrid.Columns.AddRange(New System.Windows.Forms.DataGridViewColumn() {Me.idDataGridViewTextBoxColumn, Me.nameDataGridViewTextBoxColumn, Me.activeDataGridViewCheckBoxColumn})
        Me.customersGrid.DataSource = Me.customerBindingSource
        Me.customersGrid.Location = New System.Drawing.Point(12, 108)
        Me.customersGrid.Name = "customersGrid"
        Me.customersGrid.Size = New System.Drawing.Size(360, 140)
        Me.customersGrid.TabIndex = 4
        '
        'idDataGridViewTextBoxColumn
        '
        Me.idDataGridViewTextBoxColumn.DataPropertyName = "Id"
        Me.idDataGridViewTextBoxColumn.HeaderText = "Id"
        Me.idDataGridViewTextBoxColumn.Name = "idDataGridViewTextBoxColumn"
        '
        'nameDataGridViewTextBoxColumn
        '
        Me.nameDataGridViewTextBoxColumn.DataPropertyName = "Name"
        Me.nameDataGridViewTextBoxColumn.HeaderText = "Name"
        Me.nameDataGridViewTextBoxColumn.Name = "nameDataGridViewTextBoxColumn"
        '
        'activeDataGridViewCheckBoxColumn
        '
        Me.activeDataGridViewCheckBoxColumn.DataPropertyName = "Active"
        Me.activeDataGridViewCheckBoxColumn.HeaderText = "Active"
        Me.activeDataGridViewCheckBoxColumn.Name = "activeDataGridViewCheckBoxColumn"
        '
        'BindingForm
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(7.0!, 15.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.ClientSize = New System.Drawing.Size(384, 261)
        Me.Controls.Add(Me.customersGrid)
        Me.Controls.Add(Me.activeCheckBox)
        Me.Controls.Add(Me.balanceTextBox)
        Me.Controls.Add(Me.nameTextBox)
        Me.Controls.Add(Me.customerComboBox)
        Me.Name = "BindingForm"
        Me.Text = "Customers"
        CType(Me.customerBindingSource, System.ComponentModel.ISupportInitialize).EndInit()
        CType(Me.customersGrid, System.ComponentModel.ISupportInitialize).EndInit()
        Me.ResumeLayout(False)
        Me.PerformLayout()

    End Sub

    Friend WithEvents customerBindingSource As System.Windows.Forms.BindingSource
    Friend WithEvents customerComboBox As System.Windows.Forms.ComboBox
    Friend WithEvents nameTextBox As System.Windows.Forms.TextBox
    Friend WithEvents balanceTextBox As System.Windows.Forms.TextBox
    Friend WithEvents activeCheckBox As System.Windows.Forms.CheckBox
    Friend WithEvents customersGrid As System.Windows.Forms.DataGridView
    Friend WithEvents idDataGridViewTextBoxColumn As System.Windows.Forms.DataGridViewTextBoxColumn
    Friend WithEvents nameDataGridViewTextBoxColumn As System.Windows.Forms.DataGridViewTextBoxColumn
    Friend WithEvents activeDataGridViewCheckBoxColumn As System.Windows.Forms.DataGridViewCheckBoxColumn
End Class
