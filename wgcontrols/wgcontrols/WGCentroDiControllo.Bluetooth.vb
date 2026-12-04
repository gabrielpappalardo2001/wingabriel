Imports System.IO
Imports System.Text
Imports System.Threading

' L'invio di file a un dispositivo Bluetooth come lavoro del centro di controllo: va avanti in sottofondo, si vede l'avanzamento
' e si può fermare. Chi spedisce (la libreria WGConnessioni) passa la funzione che manda un file: qui sta solo la coda.
Partial Public Class WGCentroDiControllo

    ''' <summary>Manda un file: percorso, funzione per l'avanzamento (0-100), funzione che dice se fermarsi. Restituisce "" se è arrivato, altrimenti il motivo.</summary>
    Public Delegate Function InviaFileBluetoothDelegato(percorso As String, progresso As Action(Of Integer), annulla As Func(Of Boolean)) As String

    Public Sub AggiungiInvioBluetooth(files As List(Of String), nomeDispositivo As String, invia As InviaFileBluetoothDelegato)
        Try
            If files Is Nothing OrElse files.Count = 0 OrElse invia Is Nothing Then Return
            Dim lavoro As New LavoroBluetooth()
            lavoro.Files.AddRange(files)
            lavoro.NomeDispositivo = nomeDispositivo
            lavoro.Info = "Invio a " & nomeDispositivo
            lavoro.Annulla = False
            lavoro.Progresso = 0
            RegistraLavoro(lavoro, "Invio Bluetooth a " & nomeDispositivo, StatoOperazioneCorrente.Bluetooth)
            lavoro.InPreparazione = False
            lavoro.ThreadLavoro = New Thread(Sub() EseguiInvioBluetooth(lavoro, invia))
            lavoro.ThreadLavoro.IsBackground = True
            lavoro.ThreadLavoro.Start()
        Catch ex As Exception
            _log.ScriviLog("WGCentroDiControllo.AggiungiInvioBluetooth: " & ex.Message)
        End Try
    End Sub

    Private Sub EseguiInvioBluetooth(lavoro As LavoroBluetooth, invia As InviaFileBluetoothDelegato)
        Dim riassunto As New StringBuilder()
        Try
            lavoro.InEsecuzione = True
            Dim totale As Integer = lavoro.Files.Count
            Dim arrivati As Integer = 0
            For i As Integer = 0 To totale - 1
                If lavoro.Annulla Then Exit For
                Dim percorso As String = lavoro.Files(i)
                Dim nome As String = Path.GetFileName(percorso)
                lavoro.Info = "Invio di " & nome & " a " & lavoro.NomeDispositivo & " (" & (i + 1).ToString() & " di " & totale.ToString() & ")"
                Dim indice As Integer = i
                Dim motivo As String = invia(percorso, Sub(percentuale As Integer) lavoro.Progresso = CInt(((indice * 100) + percentuale) / totale), Function() lavoro.Annulla)
                If motivo = "" Then
                    arrivati += 1
                Else
                    riassunto.AppendLine(nome & ": " & motivo)
                    ' se il dispositivo ha rifiutato o non risponde, inutile insistere con gli altri
                    If lavoro.Annulla OrElse motivo.StartsWith("Non riesco a collegarmi", StringComparison.Ordinal) OrElse motivo.StartsWith("Il dispositivo non accetta file", StringComparison.Ordinal) Then Exit For
                End If
            Next
            lavoro.InEsecuzione = False
            lavoro.Progresso = 100
            If lavoro.Annulla Then
                NotificaFineOperazione("Invio Bluetooth annullato.")
            ElseIf riassunto.Length = 0 Then
                NotificaFineOperazione(If(totale = 1, "File inviato a " & lavoro.NomeDispositivo & ".", totale.ToString() & " file inviati a " & lavoro.NomeDispositivo & "."))
            Else
                NotificaFineOperazione(If(arrivati > 0, arrivati.ToString() & " file inviati su " & totale.ToString() & ". ", "") & riassunto.ToString().Trim())
            End If
        Catch ex As Exception
            _log.ScriviLog("WGCentroDiControllo.EseguiInvioBluetooth: " & ex.Message)
            Try
                lavoro.InEsecuzione = False
            Catch
            End Try
            NotificaFineOperazione("Errore durante l'invio Bluetooth.")
        Finally
            Try
                RimuoviLavoro(lavoro)
            Catch exRim As Exception
                _log.ScriviLog("WGCentroDiControllo.EseguiInvioBluetooth (rimuovi): " & exRim.Message)
            End Try
        End Try
    End Sub

End Class
