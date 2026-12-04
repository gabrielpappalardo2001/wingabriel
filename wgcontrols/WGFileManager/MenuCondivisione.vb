Imports System.Collections.Generic
Imports System.Threading
Imports System.Windows.Forms
Imports wgcontrols

' La condivisione di un file o di una cartella di Nextcloud: chi la vede e con quali permessi. Si condivide con un utente (si scrive il nome, o una parte,
' e si sceglie tra i suggerimenti) oppure con un collegamento (che si manda in chat, per posta elettronica o si copia negli appunti).
' Per ogni condivisione si cambiano i permessi, uno alla volta (attivo o disattivo), o la si rimuove.
Public Class MenuCondivisione

    Private ReadOnly _dav As WGNextcloudDav
    Private ReadOnly _percorso As String
    Private ReadOnly _nome As String
    Private ReadOnly _eraCartella As Boolean
    Private ReadOnly _log As New Logger()
    Private _processo As WGProcessoInCorso

    Public Sub New(dav As WGNextcloudDav, percorso As String, nome As String, eraCartella As Boolean)
        _dav = dav
        _percorso = percorso
        _nome = nome
        _eraCartella = eraCartella
    End Sub

    Private Sub Messaggio(testo As String)
        Try
            Dim m As New WGMessaggi()
            m.Messaggio(testo)
            m.ShowDialog()
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.Messaggio: " & ex.Message)
        End Try
    End Sub

    Private Sub InizioAttesa(testo As String)
        Try
            FineAttesa()
            _processo = New WGProcessoInCorso()
            _processo.Avvia(testo)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.InizioAttesa: " & ex.Message)
        End Try
    End Sub

    Private Sub FineAttesa()
        Try
            If _processo IsNot Nothing Then _processo.Fine()
        Catch
        End Try
        _processo = Nothing
    End Sub

    ' ---------- Menu della condivisione ----------

    Public Async Sub Avvia()
        Try
            InizioAttesa("Lettura delle condivisioni in corso...")
            Dim condivisioni As List(Of WGNextcloudDav.CondivisioneNc) = Await _dav.CondivisioniDelPercorsoAsync(_percorso, CancellationToken.None)
            FineAttesa()
            If condivisioni Is Nothing Then
                Messaggio("Nextcloud non ha risposto: le condivisioni non si possono leggere. Controllare la connessione a Internet.")
                Return
            End If
            Dim m As New WGMenu()
            If condivisioni.Count = 0 Then
                m.aggiungi("Condividi con un utente", AddressOf CondividiConUtente)
                m.aggiungi("Condividi con un collegamento", AddressOf CondividiConCollegamento)
                m.avvia("Condividi " & _nome, True)
                Return
            End If
            MostraGestione(condivisioni)
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuCondivisione.Avvia: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private Shared Function TestoPermessi(permessi As Integer, eraCartella As Boolean) As String
        Dim voci As New List(Of String)
        If (permessi And 2) <> 0 Then voci.Add("modifica")
        If eraCartella AndAlso (permessi And 4) <> 0 Then voci.Add("creazione")
        If eraCartella AndAlso (permessi And 8) <> 0 Then voci.Add("eliminazione")
        If (permessi And 16) <> 0 Then voci.Add("condivisione")
        Return If(voci.Count = 0, "solo lettura", "lettura e " & String.Join(", ", voci))
    End Function

    Private Function Descrizione(c As WGNextcloudDav.CondivisioneNc) As String
        Return If(c.Tipo = 3, "Collegamento pubblico", "Con " & c.Altro) & ", " & TestoPermessi(c.Permessi, _eraCartella)
    End Function

    ' ---------- Gestione delle condivisioni già attive ----------

    Private _gestione As WGMenuLista
    Private ReadOnly _voci As New Dictionary(Of String, WGNextcloudDav.CondivisioneNc)

    ' L'elenco delle condivisioni dell'elemento: Invio su una permette di rimuoverla (o di mandare il collegamento); nelle opzioni ci sono
    ' aggiungere un utente o un collegamento, cambiare i permessi, rimuovere.
    Private Sub MostraGestione(condivisioni As List(Of WGNextcloudDav.CondivisioneNc))
        Try
            _gestione = New WGMenuLista()
            AddHandler _gestione.ElementoSelezionato, AddressOf CondivisioneSelezionata
            AddHandler _gestione.escPremuto, Sub(s As Object, e As EventArgs) _gestione.abbandona()
            RiempiGestione(condivisioni)
            _gestione.avvia()
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.MostraGestione: " & ex.Message)
        End Try
    End Sub

    Private Sub RiempiGestione(condivisioni As List(Of WGNextcloudDav.CondivisioneNc))
        _voci.Clear()
        _gestione.pulisci()
        _gestione.opzioniPulisci()
        _gestione.impostaTitolo("Gestisci la condivisione di " & _nome)
        _gestione.multiselezioneConsentita = False
        _gestione.ciclono = False
        _gestione.invioNonConsentito = False
        For Each c As WGNextcloudDav.CondivisioneNc In condivisioni
            Dim id As String = "s:" & c.Id
            _voci(id) = c
            _gestione.aggiungiElemento(Descrizione(c), id)
        Next
        _gestione.aggiungiOpzione("Aggiungi un utente", Sub(s As Object, e As EventArgs) CondividiConUtente())
        If Not condivisioni.Any(Function(x) x.Tipo = 3) Then _gestione.aggiungiOpzione("Aggiungi un collegamento", Sub(s As Object, e As EventArgs) CondividiConCollegamento())
        _gestione.aggiungiOpzione("Modifica i permessi", Sub(s As Object, e As EventArgs)
                                                             Dim c As WGNextcloudDav.CondivisioneNc = Corrente()
                                                             If c IsNot Nothing Then MenuPermessi(c, Nothing)
                                                         End Sub)
        _gestione.aggiungiOpzione("Password del collegamento", Sub(s As Object, e As EventArgs) PasswordCollegamento(Corrente()))
        _gestione.aggiungiOpzione("Scadenza del collegamento", Sub(s As Object, e As EventArgs) ScadenzaCollegamento(Corrente()))
        _gestione.aggiungiOpzione("Rimuovi la condivisione", Sub(s As Object, e As EventArgs)
                                                                 Dim c As WGNextcloudDav.CondivisioneNc = Corrente()
                                                                 If c IsNot Nothing Then ChiediRimozione(c)
                                                             End Sub)
        _gestione.aggiungiOpzione("Invia il collegamento", Sub(s As Object, e As EventArgs)
                                                               Dim c As WGNextcloudDav.CondivisioneNc = Corrente()
                                                               If c IsNot Nothing AndAlso c.Tipo = 3 AndAlso c.Url <> "" Then MenuCollegamento(c.Url) Else Messaggio("Il collegamento c'è solo per le condivisioni con un collegamento pubblico.")
                                                           End Sub)
    End Sub

    Private Function Corrente() As WGNextcloudDav.CondivisioneNc
        Try
            Dim c As WGNextcloudDav.CondivisioneNc = Nothing
            Dim id As String = _gestione.ottieniElemento()
            If id IsNot Nothing AndAlso _voci.TryGetValue(id, c) Then Return c
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.Corrente: " & ex.Message)
        End Try
        Return Nothing
    End Function

    ' Premendo Invio su una condivisione: si può rimuoverla (o mandare il collegamento).
    Private Sub CondivisioneSelezionata(id As String)
        Try
            Dim c As WGNextcloudDav.CondivisioneNc = Nothing
            If id Is Nothing OrElse Not _voci.TryGetValue(id, c) Then Return
            Dim m As New WGMenu()
            m.aggiungi("Modifica i permessi", Sub() MenuPermessi(c, Nothing))
            If c.Tipo = 3 Then
                m.aggiungi("Password del collegamento", Sub() PasswordCollegamento(c))
                m.aggiungi("Scadenza del collegamento", Sub() ScadenzaCollegamento(c))
            End If
            m.aggiungi("Rimuovi la condivisione", Sub() ChiediRimozione(c))
            If c.Tipo = 3 AndAlso c.Url <> "" Then m.aggiungi("Invia il collegamento", Sub() MenuCollegamento(c.Url))
            m.avvia(Descrizione(c), True)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.CondivisioneSelezionata: " & ex.Message)
        End Try
    End Sub

    ' Rilegge le condivisioni e aggiorna l'elenco (dopo aver aggiunto, rimosso o cambiato qualcosa).
    Private Async Sub Ricarica()
        Try
            If _gestione Is Nothing OrElse _gestione.Chiusa Then Return
            Dim condivisioni As List(Of WGNextcloudDav.CondivisioneNc) = Await _dav.CondivisioniDelPercorsoAsync(_percorso, CancellationToken.None)
            If condivisioni Is Nothing OrElse _gestione.Chiusa Then Return
            If condivisioni.Count = 0 Then
                _gestione.abbandona()
                Messaggio(_nome & " non è più condiviso.")
                Return
            End If
            RiempiGestione(condivisioni)
            _gestione.avvia()
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.Ricarica: " & ex.Message)
        End Try
    End Sub

    ' ---------- Collegamenti: password e scadenza ----------

    Private Sub PasswordCollegamento(c As WGNextcloudDav.CondivisioneNc)
        Try
            If c Is Nothing OrElse c.Tipo <> 3 Then
                Messaggio("La password c'è solo per le condivisioni con un collegamento pubblico.")
                Return
            End If
            AiutoRevisione.ChiediTesto("Password del collegamento (si lascia vuota per toglierla)", "", Async Sub(testo As String)
                                                                                                           Try
                                                                                                               InizioAttesa("Un attimo...")
                                                                                                               Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.ImpostaPasswordCondivisioneAsync(c.Id, If(testo, "").Trim(), CancellationToken.None)
                                                                                                               FineAttesa()
                                                                                                               If esito.Riuscito Then
                                                                                                                   Messaggio(If(If(testo, "").Trim() = "", "La password del collegamento è stata tolta.", "La password del collegamento è stata impostata."))
                                                                                                                   Ricarica()
                                                                                                               Else
                                                                                                                   Messaggio("La password non è cambiata: " & If(esito.Messaggio <> "", esito.Messaggio, "Nextcloud ha risposto " & esito.Stato.ToString() & "."))
                                                                                                               End If
                                                                                                           Catch exPass As Exception
                                                                                                               FineAttesa()
                                                                                                               _log.ScriviLog("MenuCondivisione.PasswordCollegamento: " & exPass.Message)
                                                                                                           End Try
                                                                                                       End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.PasswordCollegamento: " & ex.Message)
        End Try
    End Sub

    Private Sub ScadenzaCollegamento(c As WGNextcloudDav.CondivisioneNc)
        Try
            If c Is Nothing OrElse c.Tipo <> 3 Then
                Messaggio("La scadenza c'è solo per le condivisioni con un collegamento pubblico.")
                Return
            End If
            AiutoRevisione.ChiediTesto("Scadenza del collegamento, giorno/mese/anno (si lascia vuota per toglierla)", "", Async Sub(testo As String)
                                                                                                                          Try
                                                                                                                              Dim valore As String = If(testo, "").Trim()
                                                                                                                              Dim data As String = ""
                                                                                                                              If valore <> "" Then
                                                                                                                                  Dim d As DateTime
                                                                                                                                  If Not DateTime.TryParse(valore, New System.Globalization.CultureInfo("it-IT"), System.Globalization.DateTimeStyles.None, d) Then
                                                                                                                                      Messaggio("La data non si capisce: si scrive nella forma giorno/mese/anno, per esempio 31/12/2026.")
                                                                                                                                      Return
                                                                                                                                  End If
                                                                                                                                  If d.Date <= DateTime.Today Then
                                                                                                                                      Messaggio("La scadenza deve essere una data futura.")
                                                                                                                                      Return
                                                                                                                                  End If
                                                                                                                                  data = d.ToString("yyyy-MM-dd")
                                                                                                                              End If
                                                                                                                              InizioAttesa("Un attimo...")
                                                                                                                              Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.ImpostaScadenzaCondivisioneAsync(c.Id, data, CancellationToken.None)
                                                                                                                              FineAttesa()
                                                                                                                              If esito.Riuscito Then
                                                                                                                                  Messaggio(If(data = "", "La scadenza del collegamento è stata tolta.", "Il collegamento scade il " & valore & "."))
                                                                                                                                  Ricarica()
                                                                                                                              Else
                                                                                                                                  Messaggio("La scadenza non è cambiata: " & If(esito.Messaggio <> "", esito.Messaggio, "Nextcloud ha risposto " & esito.Stato.ToString() & "."))
                                                                                                                              End If
                                                                                                                          Catch exScad As Exception
                                                                                                                              FineAttesa()
                                                                                                                              _log.ScriviLog("MenuCondivisione.ScadenzaCollegamento: " & exScad.Message)
                                                                                                                          End Try
                                                                                                                      End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.ScadenzaCollegamento: " & ex.Message)
        End Try
    End Sub

    ' ---------- Con un utente ----------

    Private Sub CondividiConUtente()
        Try
            AiutoRevisione.ChiediTesto("Nome dell'utente, o una parte, con cui condividere " & _nome, "", Async Sub(testo As String)
                                                                                                             Try
                                                                                                                 If String.IsNullOrWhiteSpace(testo) Then Return
                                                                                                                 InizioAttesa("Ricerca degli utenti in corso...")
                                                                                                                 Dim utenti As List(Of WGNextcloudDav.UtenteNc) = Await _dav.CercaUtentiAsync(testo.Trim(), CancellationToken.None)
                                                                                                                 FineAttesa()
                                                                                                                 If utenti Is Nothing Then
                                                                                                                     Messaggio("Nextcloud non ha risposto: gli utenti non si possono cercare.")
                                                                                                                     Return
                                                                                                                 End If
                                                                                                                 If utenti.Count = 0 Then
                                                                                                                     Messaggio("Nessun utente trovato.")
                                                                                                                     Return
                                                                                                                 End If
                                                                                                                 MostraSuggerimenti(utenti)
                                                                                                             Catch exCerca As Exception
                                                                                                                 FineAttesa()
                                                                                                                 _log.ScriviLog("MenuCondivisione.CondividiConUtente: " & exCerca.Message)
                                                                                                             End Try
                                                                                                         End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.CondividiConUtente: " & ex.Message)
        End Try
    End Sub

    Private Sub MostraSuggerimenti(utenti As List(Of WGNextcloudDav.UtenteNc))
        Try
            Dim m As New WGMenu()
            For Each u As WGNextcloudDav.UtenteNc In utenti
                Dim scelto As WGNextcloudDav.UtenteNc = u
                m.aggiungi(If(scelto.Nome = scelto.Id, scelto.Nome, scelto.Nome & ", " & scelto.Id), Async Sub()
                                                                                                          Try
                                                                                                              InizioAttesa("Condivisione in corso...")
                                                                                                              Dim esito As WGNextcloudDav.EsitoCondivisione = Await _dav.CreaCondivisioneAsync(_percorso, 0, scelto.Id, 1, CancellationToken.None)
                                                                                                              FineAttesa()
                                                                                                              If esito.Riuscita Then
                                                                                                                  Messaggio(_nome & " è condiviso con " & scelto.Nome & ", in sola lettura. Adesso si scelgono i permessi.")
                                                                                                                  MenuPermessi(esito.Condivisione, Sub()
                                                                                                                                                                             Messaggio("La condivisione di " & _nome & " con " & scelto.Nome & " è pronta.")
                                                                                                                                                                             Ricarica()
                                                                                                                                                                         End Sub)
                                                                                                              Else
                                                                                                                  Messaggio("La condivisione non è riuscita: " & esito.Messaggio)
                                                                                                              End If
                                                                                                          Catch exCrea As Exception
                                                                                                              FineAttesa()
                                                                                                              _log.ScriviLog("MenuCondivisione.MostraSuggerimenti: " & exCrea.Message)
                                                                                                          End Try
                                                                                                      End Sub)
            Next
            m.avvia("Utenti trovati", True)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.MostraSuggerimenti: " & ex.Message)
        End Try
    End Sub

    ' ---------- Con un collegamento ----------

    Private Async Sub CondividiConCollegamento()
        Try
            InizioAttesa("Creazione del collegamento in corso...")
            Dim esito As WGNextcloudDav.EsitoCondivisione = Await _dav.CreaCondivisioneAsync(_percorso, 3, "", 1, CancellationToken.None)
            FineAttesa()
            If Not esito.Riuscita OrElse esito.Condivisione.Url = "" Then
                Messaggio("Il collegamento non si è creato: " & esito.Messaggio)
                Return
            End If
            Dim url As String = esito.Condivisione.Url
            MenuPermessi(esito.Condivisione, Sub()
                                                         Ricarica()
                                                         MenuCollegamento(url)
                                                     End Sub)
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuCondivisione.CondividiConCollegamento: " & ex.Message)
        End Try
    End Sub

    ' Cosa fare con il collegamento: mandarlo in chat, per posta elettronica o copiarlo negli appunti.
    Private Sub MenuCollegamento(url As String)
        Try
            Dim testo As String = "Ecco il collegamento a " & _nome & ": " & url
            Dim m As New WGMenu()
            m.aggiungi("Invia in chat", Sub()
                                            Dim chat As Action(Of String) = WGImpostazioniComuni.GestoreChatWinGabriel
                                            If chat Is Nothing Then
                                                Messaggio("La chat non è disponibile.")
                                            Else
                                                chat(testo)
                                            End If
                                        End Sub)
            m.aggiungi("Invia per posta elettronica", Sub()
                                                          Dim posta As Action(Of String, String, String) = WGImpostazioniComuni.GestoreEmailWinGabriel
                                                          If posta Is Nothing Then
                                                              Messaggio("La posta elettronica non è disponibile.")
                                                          Else
                                                              posta("", "Collegamento a " & _nome, testo)
                                                          End If
                                                      End Sub)
            m.aggiungi("Copia il collegamento negli appunti", Sub()
                                                                  Try
                                                                      Clipboard.SetText(url)
                                                                      Messaggio("Il collegamento è negli appunti.")
                                                                  Catch exAppunti As Exception
                                                                      _log.ScriviLog("MenuCondivisione.MenuCollegamento: " & exAppunti.Message)
                                                                      Messaggio("Non è stato possibile copiare negli appunti.")
                                                                  End Try
                                                              End Sub)
            m.avvia("Collegamento a " & _nome, True)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.MenuCollegamento: " & ex.Message)
        End Try
    End Sub

    ' ---------- Una condivisione: permessi e rimozione ----------

    Private Sub MenuCondivisioneSingola(c As WGNextcloudDav.CondivisioneNc)
        Try
            Dim m As New WGMenu()
            m.aggiungi("Permessi", Sub() MenuPermessi(c, Nothing))
            If c.Tipo = 3 AndAlso c.Url <> "" Then m.aggiungi("Invia il collegamento", Sub() MenuCollegamento(c.Url))
            m.aggiungi("Rimuovi la condivisione", Sub() ChiediRimozione(c))
            m.avvia(Descrizione(c), True)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.MenuCondivisioneSingola: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiediRimozione(c As WGNextcloudDav.CondivisioneNc)
        Try
            WGDomanda.Chiedi("Vuoi rimuovere la condivisione di " & _nome & If(c.Tipo = 3, " con il collegamento pubblico?", " con " & c.Altro & "?"), Async Sub()
                                                                                                                                                         Try
                                                                                                                                                             InizioAttesa("Rimozione in corso...")
                                                                                                                                                             Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.TogliCondivisioneAsync(c.Id, CancellationToken.None)
                                                                                                                                                             FineAttesa()
                                                                                                                                                             Messaggio(If(esito.Riuscito, "La condivisione è stata rimossa.", "La rimozione non è riuscita" & If(esito.Stato > 0, " (Nextcloud ha risposto " & esito.Stato.ToString() & ").", ".")))
                                                                                                                                                             If esito.Riuscito Then Ricarica()
                                                                                                                                                         Catch exTogli As Exception
                                                                                                                                                             FineAttesa()
                                                                                                                                                             _log.ScriviLog("MenuCondivisione.ChiediRimozione: " & exTogli.Message)
                                                                                                                                                         End Try
                                                                                                                                                     End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.ChiediRimozione: " & ex.Message)
        End Try
    End Sub

    ' I permessi che si possono cambiare: la lettura c'è sempre; creazione ed eliminazione servono solo alle cartelle; la condivisione ulteriore solo agli utenti.
    Private Function PermessiModificabili(c As WGNextcloudDav.CondivisioneNc) As List(Of KeyValuePair(Of Integer, String))
        Dim voci As New List(Of KeyValuePair(Of Integer, String))
        voci.Add(New KeyValuePair(Of Integer, String)(2, "Modifica"))
        If _eraCartella Then
            voci.Add(New KeyValuePair(Of Integer, String)(4, "Creazione di file e cartelle"))
            voci.Add(New KeyValuePair(Of Integer, String)(8, "Eliminazione"))
        End If
        If c.Tipo <> 3 Then voci.Add(New KeyValuePair(Of Integer, String)(16, "Condivisione con altri"))
        Return voci
    End Function

    ' Con dopo, in fondo c'è la voce "Fatto" per proseguire (dopo aver creato una condivisione); senza, il menu si chiude con Esc.
    Private Sub MenuPermessi(c As WGNextcloudDav.CondivisioneNc, dopo As Action)
        Try
            Dim m As New WGMenu()
            For Each voce As KeyValuePair(Of Integer, String) In PermessiModificabili(c)
                Dim bit As Integer = voce.Key
                Dim nome As String = voce.Value
                m.aggiungi(nome & ", " & If((c.Permessi And bit) <> 0, "attivo", "disattivo"), Sub() ScegliPermesso(c, bit, nome, dopo))
            Next
            If dopo IsNot Nothing Then m.aggiungi("Fatto", Sub() dopo())
            m.avvia("Permessi, " & Descrizione(c), True)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.MenuPermessi: " & ex.Message)
        End Try
    End Sub

    ' Il menu con due voci, attivo o disattivo, per un solo permesso.
    Private Sub ScegliPermesso(c As WGNextcloudDav.CondivisioneNc, bit As Integer, nome As String, dopo As Action)
        Try
            Dim m As New WGMenu()
            m.aggiungi("Attivo", Sub() ApplicaPermesso(c, bit, nome, True, dopo))
            m.aggiungi("Disattivo", Sub() ApplicaPermesso(c, bit, nome, False, dopo))
            m.posiziona(If((c.Permessi And bit) <> 0, 0, 1))
            m.avvia(nome, True)
        Catch ex As Exception
            _log.ScriviLog("MenuCondivisione.ScegliPermesso: " & ex.Message)
        End Try
    End Sub

    Private Async Sub ApplicaPermesso(c As WGNextcloudDav.CondivisioneNc, bit As Integer, nome As String, attivo As Boolean, dopo As Action)
        Try
            Dim nuovi As Integer = If(attivo, c.Permessi Or bit, c.Permessi And Not bit) Or 1
            If nuovi = c.Permessi Then
                MenuPermessi(c, dopo)
                Return
            End If
            InizioAttesa("Cambio dei permessi in corso...")
            Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.ImpostaPermessiAsync(c.Id, nuovi, CancellationToken.None)
            FineAttesa()
            If esito.Riuscito Then
                c.Permessi = nuovi
                c.Modificabile = (nuovi And 2) <> 0
                Messaggio(nome & If(attivo, " attivo.", " disattivo."))
                Ricarica()
            Else
                Messaggio("Il permesso non è cambiato: " & If(esito.Messaggio <> "", esito.Messaggio, "Nextcloud ha risposto " & esito.Stato.ToString() & "."))
            End If
            MenuPermessi(c, dopo)
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuCondivisione.ApplicaPermesso: " & ex.Message)
        End Try
    End Sub

End Class
