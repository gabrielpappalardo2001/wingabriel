Imports System

''' <summary>Il punto d'ingresso con cui WinGabriel Scuola apre questo componente scaricato a parte.</summary>
Public NotInheritable Class IngressoComponente

    Private Sub New()
    End Sub

    Public Shared Sub Apri()
        Dim m As New MenuNelQuotidiano()
        m.Avvia()
    End Sub

End Class
