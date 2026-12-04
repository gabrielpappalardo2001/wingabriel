Imports System.Threading

''' <summary>Quello che un lavoro del cloud riceve dal centro di controllo: per dire a che punto è e per sapere se l'utente l'ha annullato o messo in pausa.</summary>
Public NotInheritable Class OperazioneCloud

    Private ReadOnly _fonte As CancellationTokenSource
    Private ReadOnly _azioneAggiorna As Action(Of Integer, String)
    Private ReadOnly _inPausa As Func(Of Boolean)

    Friend Sub New(fonte As CancellationTokenSource, aggiorna As Action(Of Integer, String), inPausa As Func(Of Boolean))
        _fonte = fonte
        _azioneAggiorna = aggiorna
        _inPausa = inPausa
    End Sub

    ''' <summary>Si annulla quando l'utente annulla il lavoro dal centro di controllo.</summary>
    Public ReadOnly Property Token As CancellationToken
        Get
            Return _fonte.Token
        End Get
    End Property

    Public ReadOnly Property Annullata As Boolean
        Get
            Return _fonte.IsCancellationRequested
        End Get
    End Property

    ''' <summary>Aggiorna la percentuale (0-100) e il testo di ciò che si sta facendo.</summary>
    Public Sub Imposta(percentuale As Integer, info As String)
        _azioneAggiorna(percentuale, info)
    End Sub

    ''' <summary>Se l'utente ha messo il lavoro in pausa, aspetta che riprenda (o che sia annullato).</summary>
    Public Sub ControllaPausa()
        While _inPausa() AndAlso Not Annullata
            Thread.Sleep(300)
        End While
        Token.ThrowIfCancellationRequested()
    End Sub

End Class

Partial Public Class WGCentroDiControllo

    Private Class LavoroCloud
        Inherits LavoroBase

        Public Operazione As Func(Of OperazioneCloud, String)
        Public AlTermine As Action(Of String)
        Public MessaggioFine As String = ""
        Public Annullamento As New CancellationTokenSource()
        Public Progresso As Integer = 0
        Public Info As String = ""
        Public TempoInizio As DateTime = DateTime.Now
    End Class

    ''' <summary>
    ''' Esegue in sottofondo un lavoro sul cloud (copie, scaricamenti, caricamenti di Nextcloud e Filen): compare nel centro di controllo con la
    ''' percentuale e si può mettere in pausa o annullare. operazione gira su un altro thread e restituisce "" se è riuscito, altrimenti il motivo
    ''' dell'errore. Alla fine si avvisa l'utente (messaggioFine se è riuscito, il motivo se no) e alTermine riceve l'esito sul thread dell'interfaccia.
    ''' </summary>
    Public Sub AggiungiLavoroCloud(descrizione As String, operazione As Func(Of OperazioneCloud, String), messaggioFine As String, alTermine As Action(Of String))
        Try
            Dim lavoro As New LavoroCloud()
            lavoro.Operazione = operazione
            lavoro.AlTermine = alTermine
            lavoro.MessaggioFine = messaggioFine
            lavoro.Info = "preparazione"
            lavoro.TempoInizio = DateTime.Now
            RegistraLavoro(lavoro, descrizione, StatoOperazioneCorrente.Cloud)
            lavoro.InPreparazione = False
            lavoro.ThreadLavoro = New Thread(AddressOf EseguiLavoroCloud)
            lavoro.ThreadLavoro.IsBackground = True
            lavoro.ThreadLavoro.Start(lavoro)
            NotificaFineOperazione(descrizione & ": avviato, lo trovi nel centro di controllo.")
        Catch ex As Exception
            _log.ScriviLog("WGCentroDiControllo.AggiungiLavoroCloud: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private Sub EseguiLavoroCloud(parametro As Object)
        Dim lavoro As LavoroCloud = TryCast(parametro, LavoroCloud)
        Dim esito As String = ""
        Try
            If lavoro Is Nothing Then Return
            lavoro.InEsecuzione = True
            lavoro.TempoInizio = DateTime.Now
            Dim controllo As New Thread(Sub()
                                            While lavoro.InEsecuzione
                                                If lavoro.Annulla AndAlso Not lavoro.Annullamento.IsCancellationRequested Then lavoro.Annullamento.Cancel()
                                                Thread.Sleep(250)
                                            End While
                                        End Sub)
            controllo.IsBackground = True
            controllo.Start()
            Dim operazione As New OperazioneCloud(lavoro.Annullamento, Sub(percentuale As Integer, info As String)
                                                                          lavoro.Progresso = Math.Max(0, Math.Min(99, percentuale))
                                                                          If info IsNot Nothing Then lavoro.Info = info
                                                                      End Sub, Function() lavoro.InPausa)
            Try
                esito = lavoro.Operazione(operazione)
            Catch exAnnullata As OperationCanceledException
                esito = "annullato"
            End Try
            If lavoro.Annulla Then esito = "annullato"
        Catch ex As Exception
            _log.ScriviLog("WGCentroDiControllo.EseguiLavoroCloud: " & ex.Message & Environment.NewLine & ex.StackTrace)
            If esito = "" Then esito = "Il lavoro non è riuscito per un errore. Controlla il log."
        Finally
            Try
                lavoro.InEsecuzione = False
            Catch
            End Try
            Try
                RimuoviLavoro(lavoro)
            Catch exRim As Exception
                _log.ScriviLog("WGCentroDiControllo.EseguiLavoroCloud (rimuovi): " & exRim.Message)
            End Try
        End Try

        Try
            If esito = "annullato" Then
                NotificaFineOperazione(lavoro.Descrizione & " annullato.")
            ElseIf esito <> "" Then
                NotificaFineOperazione(lavoro.Descrizione & ": " & esito)
            ElseIf lavoro.MessaggioFine <> "" Then
                NotificaFineOperazione(lavoro.MessaggioFine)
            End If
            If lavoro.AlTermine IsNot Nothing Then EseguiSuThreadInterfaccia(Sub() lavoro.AlTermine(esito))
        Catch ex As Exception
            _log.ScriviLog("WGCentroDiControllo.EseguiLavoroCloud (esito): " & ex.Message)
        End Try
    End Sub

    Private Function InfoCloud(lavoro As LavoroCloud) As String
        Dim righe As String = ""
        If lavoro.Info <> "" Then righe &= "Sto facendo: " & lavoro.Info & vbCrLf
        righe &= "Avanzamento: " & lavoro.Progresso.ToString() & " per cento"
        If lavoro.InPausa Then righe &= vbCrLf & "In pausa"
        Return righe
    End Function
End Class
