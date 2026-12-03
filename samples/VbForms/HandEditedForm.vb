Public Class HandEditedForm

    Private Sub AddItem(sender As Object, e As EventArgs)
        ItemsList.Items.Add("Item " & (ItemsList.Items.Count + 1))
    End Sub

    Private Sub ItemsList_DoubleClick(sender As Object, e As EventArgs) Handles itemsList.DoubleClick
        ItemsList.Items.Clear()
    End Sub
End Class
