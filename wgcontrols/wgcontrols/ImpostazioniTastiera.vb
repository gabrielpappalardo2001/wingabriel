Imports System
Imports System.Windows.Forms

''' <summary>La tastiera con cui si scrive nei campi: si sceglie da un elenco di lingue. La usa anche WinGabriel Scuola.</summary>
Public NotInheritable Class ImpostazioniTastiera

    Private Shared ReadOnly logger As New Logger()

    Private Sub New()
    End Sub

    Public Shared Sub Mostra()
        Try
            Dim lista As New WGMenuLista()
            lista.invioNonConsentito = False
            lista.multiselezioneConsentita = False
            lista.impostaTitolo("Tastiera")
            Dim corrente As String = WGTastiera.CodiceLinguaTastiera
            For Each voce As String() In WGTastiera.LingueTastiera
                lista.aggiungiElemento(voce(1), voce(0), voce(0) = corrente)
            Next
            AddHandler lista.escPremuto, Sub() lista.abbandona()
            AddHandler lista.ElementoSelezionato, Sub(id As String)
                                                       Try
                                                           lista.abbandona()
                                                           WGTastiera.CodiceLinguaTastiera = id
                                                           Dim msg As New WGMessaggi()
                                                           msg.Messaggio("Tastiera: " & WGTastiera.NomeLinguaTastiera(id) & ".")
                                                           msg.ShowDialog()
                                                       Catch exScelta As Exception
                                                           logger.ScriviLog("ImpostazioniTastiera scelta: " & exScelta.Message)
                                                       End Try
                                                   End Sub
            lista.avvia()
        Catch ex As Exception
            logger.ScriviLog("ImpostazioniTastiera.Mostra: " & ex.Message)
        End Try
    End Sub

End Class
