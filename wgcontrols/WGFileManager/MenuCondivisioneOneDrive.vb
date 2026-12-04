Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports System.Windows.Forms
Imports wgcontrols

' La condivisione di un file o di una cartella di OneDrive personale, con rclone: collegamenti pubblici (in sola lettura o con modifica), mandati in chat,
' per posta elettronica o copiati negli appunti, e rimozione dei collegamenti. Le persone già invitate si vedono con il loro ruolo.
Public Class MenuCondivisioneOneDrive

    Private ReadOnly _percorso As String
    Private ReadOnly _relativo As String
    Private ReadOnly _nome As String
    Private ReadOnly _log As New Logger()
    Private _contesto As SynchronizationContext
    Private _processo As WGProcessoInCorso

    Public Sub New(percorso As String)
        _percorso = percorso
        _nome = Path.GetFileName(percorso.TrimEnd("\"c))
        Dim radice As String = OneDriveLocale.RadicePersonale()
        If radice <> "" AndAlso percorso.StartsWith(radice & "\", StringComparison.OrdinalIgnoreCase) Then
            _relativo = percorso.Substring(radice.Length + 1).Replace("\"c, "/"c)
        Else
            _relativo = ""
        End If
    End Sub

    Private Sub Messaggio(testo As String)
        Try
            Dim m As New WGMessaggi()
            m.Messaggio(testo)
            m.ShowDialog()
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisioneOneDrive.Messaggio: " & ex.Message)
        End Try
    End Sub

    Private Sub InizioAttesa(testo As String)
        Try
            FineAttesa()
            _processo = New WGProcessoInCorso()
            _processo.Avvia(testo)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisioneOneDrive.InizioAttesa: " & ex.Message)
        End Try
    End Sub

    Private Sub FineAttesa()
        Try
            If _processo IsNot Nothing Then _processo.Fine()
        Catch
        End Try
        _processo = Nothing
    End Sub

    Public Sub Avvia()
        Try
            _contesto = SynchronizationContext.Current
            If _relativo = "" Then
                Messaggio("La condivisione si gestisce solo per gli elementi di OneDrive personale.")
                Return
            End If
            If Not OneDriveRclone.Disponibile() Then
                WGDomanda.Chiedi("Per gestire le condivisioni di OneDrive serve rclone, un programma libero che si scarica dal sito rclone.org, circa venti megabyte. Vuoi scaricarlo adesso?", AddressOf ScaricaRclone)
                Return
            End If
            If Not OneDriveRclone.Configurato() Then
                WGDomanda.Chiedi("Per gestire le condivisioni serve accedere a OneDrive con il tuo account Microsoft, dal browser. Vuoi farlo adesso?", AddressOf Accedi)
                Return
            End If
            MostraMenu()
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisioneOneDrive.Avvia: " & ex.Message)
        End Try
    End Sub

    Private Sub ScaricaRclone()
        Try
            WGCentroDiControllo.GetInstance().AggiungiLavoroCloud("Scaricamento di rclone",
                Function(op As OperazioneCloud) OneDriveRclone.ScaricaRclone(op),
                "rclone è pronto: si può gestire la condivisione di OneDrive.", Nothing)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisioneOneDrive.ScaricaRclone: " & ex.Message)
        End Try
    End Sub

    Private Async Sub Accedi()
        Dim annulla As New CancellationTokenSource()
        Try
            ' mentre il browser è in primo piano il contenitore non deve riportare il fuoco su WinGabriel
            WGContenitore.SospendiGuardiaFocus()
            FineAttesa()
            _processo = New WGProcessoInCorso()
            AddHandler _processo.cancella, Sub(mittente As Object, e As EventArgs) annulla.Cancel()
            _processo.Avvia("Accesso a OneDrive in corso: l'accesso si completa nel browser.", True)
            Dim esito As String = Await OneDriveRclone.AccediAsync(Sub(indirizzo As String) WGImpostazioniComuni.ApriLinkConBrowserPreferito(indirizzo, True), annulla.Token)
            FineAttesa()
            If esito = "" Then
                Messaggio("Accesso a OneDrive eseguito.")
                MostraMenu()
            ElseIf esito <> "annullato" Then
                Messaggio(esito)
            End If
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuCondivisioneOneDrive.Accedi: " & ex.Message)
        Finally
            WGContenitore.RiprendiGuardiaFocus()
        End Try
    End Sub

    ' ---------- Menu ----------

    Private Async Sub MostraMenu()
        Try
            InizioAttesa("Lettura delle condivisioni in corso...")
            Dim errore As String = ""
            Dim relativo As String = _relativo
            Dim permessi As List(Of OneDriveRclone.PermessoOd) = Await System.Threading.Tasks.Task.Run(Function()
                                                                                                           Dim e As String = ""
                                                                                                           Dim r As List(Of OneDriveRclone.PermessoOd) = OneDriveRclone.Permessi(relativo, e)
                                                                                                           errore = e
                                                                                                           Return r
                                                                                                       End Function)
            FineAttesa()
            If permessi Is Nothing Then
                Messaggio("Le condivisioni non si sono potute leggere: " & errore)
                Return
            End If
            Dim m As New WGMenu()
            m.aggiungi("Crea un collegamento in sola lettura", Sub() CreaCollegamento(False))
            m.aggiungi("Crea un collegamento che permette di modificare", Sub() CreaCollegamento(True))
            For Each p As OneDriveRclone.PermessoOd In permessi
                Dim scelto As OneDriveRclone.PermessoOd = p
                If p.ECollegamento Then
                    m.aggiungi("Collegamento pubblico, " & If(p.Modificabile, "con modifica", "sola lettura"), Sub() MenuCollegamentoEsistente(scelto))
                Else
                    m.aggiungi("Con " & If(p.Chi = "", "una persona", p.Chi) & ", " & If(p.Modificabile, "lettura e modifica", "sola lettura"), Sub() Messaggio("Gli inviti a persone si cambiano da OneDrive sul web."))
                End If
            Next
            m.avvia("Condivisione di " & _nome, True)
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuCondivisioneOneDrive.MostraMenu: " & ex.Message)
        End Try
    End Sub

    Private Async Sub CreaCollegamento(modificabile As Boolean)
        Try
            InizioAttesa("Creazione del collegamento in corso...")
            Dim errore As String = ""
            Dim relativo As String = _relativo
            Dim url As String = Await System.Threading.Tasks.Task.Run(Function()
                                                                          Dim e As String = ""
                                                                          Dim r As String = OneDriveRclone.CreaCollegamento(relativo, modificabile, e)
                                                                          errore = e
                                                                          Return r
                                                                      End Function)
            FineAttesa()
            If url = "" Then
                Messaggio("Il collegamento non si è creato: " & errore)
                Return
            End If
            MenuInvio(url)
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuCondivisioneOneDrive.CreaCollegamento: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuCollegamentoEsistente(p As OneDriveRclone.PermessoOd)
        Try
            Dim m As New WGMenu()
            m.aggiungi("Invia il collegamento", Sub() MenuInvio(p.Url))
            m.aggiungi("Rimuovi i collegamenti", AddressOf ChiediRimozione)
            m.avvia("Collegamento pubblico, " & If(p.Modificabile, "con modifica", "sola lettura"), True)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisioneOneDrive.MenuCollegamentoEsistente: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiediRimozione()
        Try
            WGDomanda.Chiedi("Vuoi rimuovere i collegamenti pubblici di " & _nome & "?", Async Sub()
                                                                                              Try
                                                                                                  InizioAttesa("Rimozione in corso...")
                                                                                                  Dim errore As String = ""
                                                                                                  Dim relativo As String = _relativo
                                                                                                  Dim riuscita As Boolean = Await System.Threading.Tasks.Task.Run(Function()
                                                                                                                                                                      Dim e As String = ""
                                                                                                                                                                      Dim r As Boolean = OneDriveRclone.RimuoviCollegamenti(relativo, e)
                                                                                                                                                                      errore = e
                                                                                                                                                                      Return r
                                                                                                                                                                  End Function)
                                                                                                  FineAttesa()
                                                                                                  Messaggio(If(riuscita, "I collegamenti pubblici sono stati rimossi.", "La rimozione non è riuscita: " & errore))
                                                                                              Catch exRim As Exception
                                                                                                  FineAttesa()
                                                                                                  _log.ScriviLog("MenuCondivisioneOneDrive.ChiediRimozione: " & exRim.Message)
                                                                                              End Try
                                                                                          End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisioneOneDrive.ChiediRimozione: " & ex.Message)
        End Try
    End Sub

    ' Cosa fare con il collegamento: mandarlo in chat, per posta elettronica o copiarlo negli appunti.
    Private Sub MenuInvio(url As String)
        Try
            Dim testo As String = "Ecco il collegamento a " & _nome & ": " & url
            Dim m As New WGMenu()
            m.aggiungi("Invia in chat", Sub()
                                            Dim chat As Action(Of String) = WGImpostazioniComuni.GestoreChatWinGabriel
                                            If chat Is Nothing Then Messaggio("La chat non è disponibile.") Else chat(testo)
                                        End Sub)
            m.aggiungi("Invia per posta elettronica", Sub()
                                                          Dim posta As Action(Of String, String, String) = WGImpostazioniComuni.GestoreEmailWinGabriel
                                                          If posta Is Nothing Then Messaggio("La posta elettronica non è disponibile.") Else posta("", "Collegamento a " & _nome, testo)
                                                      End Sub)
            m.aggiungi("Copia il collegamento negli appunti", Sub()
                                                                  Try
                                                                      Clipboard.SetText(url)
                                                                      Messaggio("Il collegamento è negli appunti.")
                                                                  Catch exAppunti As Exception
                                                                      _log.ScriviLog("MenuCondivisioneOneDrive.MenuInvio: " & exAppunti.Message)
                                                                      Messaggio("Non è stato possibile copiare negli appunti.")
                                                                  End Try
                                                              End Sub)
            m.avvia("Collegamento a " & _nome, True)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisioneOneDrive.MenuInvio: " & ex.Message)
        End Try
    End Sub

End Class
