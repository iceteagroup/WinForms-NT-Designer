Public Class ContactForm

    Private Sub SaveButton_Click(sender As Object, e As EventArgs) Handles SaveButton.Click
        Text = NameTextBox.Text & ": " & HomeAddress.Address
    End Sub
End Class
