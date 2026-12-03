Public Class ListsForm

    Private Sub FruitList_SelectedIndexChanged(sender As Object, e As EventArgs) Handles FruitList.SelectedIndexChanged
        Text = CStr(FruitList.SelectedItem)
    End Sub
End Class
