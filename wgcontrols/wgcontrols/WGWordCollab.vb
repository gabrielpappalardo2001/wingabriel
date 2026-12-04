Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks

' Esito dell'avvio di una collaborazione: la sessione oppure il motivo per cui non è partita.
Friend NotInheritable Class WGEsitoCollab
    Public Property Sessione As WGCollaborazione = Nothing
    Public Property Errore As String = ""
End Class

' Collaborazione su un file Word di Nextcloud. Il documento è il file .docx vero, senza cartelle o file di appoggio: chiunque lo modifichi
' (WinGabriel, un editor online, Word, LibreOffice) lavora sullo stesso file.
' La sessione tiene la versione di partenza (l'ultima sincronizzata) e l'ETag che aveva sul server. A intervalli confronta tre versioni:
' quella di partenza, quella dell'editor e quella attuale sul server; le unisce paragrafo per paragrafo (WGUnioneDocumento) e, se ci sono
' modifiche locali, riscrive il file con If-Match: se nel frattempo qualcuno ha scritto, si rilegge e si unisce di nuovo.
Friend NotInheritable Partial Class WGCollaborazione
    Implements IDisposable

    Private Const SondaggioMs As Integer = 3000
    Private Const AttesaInvioMs As Integer = 2500
    Private Const TentativiScrittura As Integer = 4

    Private ReadOnly _word As WGWord
    Private ReadOnly _dav As WGNextcloudDav
    Private ReadOnly _percorso As String
    Private ReadOnly _cartellaTemp As String
    Private ReadOnly _rete As New SemaphoreSlim(1, 1)
    Private ReadOnly _log As New Logger()
    Private ReadOnly _cts As New CancellationTokenSource()

    Private _base As WGEstatoDoc = Nothing
    Private _percorsoBase As String = ""
    Private _etag As String = ""
    Private _contatoreFile As Integer = 0
    Private _terminata As Boolean = False
    Private _modificheDaInviare As Boolean = False
    Private _ultimaModifica As DateTime = DateTime.MinValue
    ' Da quando ci sono modifiche locali non ancora mandate (serve a mandarle anche se si scrive senza pause).
    Private _primaModificaInAttesa As DateTime = DateTime.MinValue
    Private _ultimoControllo As DateTime = DateTime.MinValue

    Private Shared ReadOnly _attive As New List(Of WGCollaborazione)()
    Private ReadOnly _chiave As String

    Private Shared Function ChiaveFile(dav As WGNextcloudDav, percorso As String) As String
        Return (dav.Indirizzo & "|" & dav.Utente & "|" & percorso).ToLowerInvariant()
    End Function

    ''' <summary>Se lo stesso file è già aperto in un altro documento (o in questo), quella sessione si chiude prima: due sessioni sullo stesso file si pesterebbero.</summary>
    Private Shared Async Function ChiudiAltreAsync(word As WGWord, dav As WGNextcloudDav, percorso As String) As Task
        Try
            Dim chiave As String = ChiaveFile(dav, percorso)
            Dim altre As List(Of WGCollaborazione)
            SyncLock _attive
                altre = _attive.Where(Function(o) o._chiave = chiave).ToList()
            End SyncLock
            For Each o As WGCollaborazione In altre
                Await o.TerminaAsync(True).ConfigureAwait(False)
                If Object.ReferenceEquals(o._word, word) Then
                    o.Dispose()
                Else
                    o._word.CollabRichiediChiusura()
                    o.Notifica("Il documento era già aperto in un altro editor: è stato chiuso.")
                End If
            Next
        Catch ex As Exception
            Dim log As New Logger()
            log.ScriviLog("WGCollaborazione.ChiudiAltreAsync: " & ex.Message)
        End Try
    End Function

    Private Sub New(word As WGWord, dav As WGNextcloudDav, percorso As String)
        _word = word
        _dav = dav
        _percorso = percorso
        _chiave = ChiaveFile(dav, percorso)
        _cartellaTemp = Path.Combine(Path.GetTempPath(), "wgcollab-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(_cartellaTemp)
    End Sub

    ' ---------- Stato letto dal controllo ----------

    Friend ReadOnly Property Percorso As String
        Get
            Return _percorso
        End Get
    End Property

    Friend ReadOnly Property NomeDocumento As String
        Get
            Return Path.GetFileNameWithoutExtension(_percorso)
        End Get
    End Property

    ''' <summary>Chiamato dall'editor prima di ogni modifica locale.</summary>
    Friend Sub SegnaModifica()
        Try
            _ultimaModifica = DateTime.UtcNow
            If _primaModificaInAttesa = DateTime.MinValue Then _primaModificaInAttesa = _ultimaModifica
            _modificheDaInviare = True
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.SegnaModifica: " & ex.Message)
        End Try
    End Sub

    ' ---------- Lettura e scrittura di file Word ----------

    ''' <summary>Legge un file Word come lo legge l'editor, senza i paragrafi vuoti iniziali.</summary>
    Friend Shared Function CaricaDaFile(percorso As String) As WGDocumentState
        Dim stato As WGDocumentState = WGWordUtils.CaricaStato(percorso, Nothing)
        If stato Is Nothing OrElse stato.Elements Is Nothing Then Return stato
        While stato.Elements.Count > 0
            Dim p As DocParagraph = TryCast(stato.Elements(0), DocParagraph)
            If p Is Nothing Then Exit While
            Dim vuoto As Boolean = String.IsNullOrWhiteSpace(p.GetText())
            Dim conImmagine As Boolean = p.Runs IsNot Nothing AndAlso p.Runs.Any(Function(r) r IsNot Nothing AndAlso r.IsImage)
            If vuoto AndAlso Not conImmagine Then
                stato.Elements.RemoveAt(0)
            Else
                Exit While
            End If
        End While
        Return stato
    End Function

    ''' <summary>Copia indipendente dello stato letto da file, da tenere come versione di partenza.</summary>
    Private Shared Function CopiaStato(st As WGDocumentState) As WGEstatoDoc
        Dim e As WGEstatoDoc = WGEstatoDoc.DaDocumentoCaricato(st)
        e.Elementi = New List(Of DocElement)(e.Elementi.Select(Function(x) x.Clone()).Where(Function(x) x IsNot Nothing))
        Return e
    End Function

    Private Function ScriviDocumento(m As WGEstatoDoc, origine As String, destinazione As String) As Byte()
        WGWordUtils.SalvaDocumentoCompleto(m.Elementi, destinazione, m.Media, m.Stili, m.Commenti, m.Pagina, origine, m.Intestazione, m.PiePagina)
        Return File.ReadAllBytes(destinazione)
    End Function

    Private Function NuovoFile(prefisso As String) As String
        _contatoreFile += 1
        Return Path.Combine(_cartellaTemp, prefisso & "-" & _contatoreFile.ToString() & ".docx")
    End Function

    ' ---------- Avvio ----------

    ''' <summary>Apre un file Word di Nextcloud nell'editor e ne segue le modifiche.</summary>
    Friend Shared Async Function ApriAsync(word As WGWord, dav As WGNextcloudDav, percorso As String) As Task(Of WGEsitoCollab)
        Dim esito As New WGEsitoCollab()
        Dim log As New Logger()
        Try
            Await ChiudiAltreAsync(word, dav, percorso).ConfigureAwait(False)
            Dim lettura As WGNextcloudDav.RisultatoDav = Await dav.LeggiAsync(percorso, CancellationToken.None).ConfigureAwait(False)
            If lettura.Stato <> 200 Then
                esito.Errore = DescriviErrore(lettura)
                Return esito
            End If
            Dim s As New WGCollaborazione(word, dav, percorso)
            Dim fileBase As String = s.NuovoFile("base")
            File.WriteAllBytes(fileBase, lettura.Dati)
            Dim perEditor As WGDocumentState = CaricaDaFile(fileBase)
            Dim perBase As WGDocumentState = CaricaDaFile(fileBase)
            If perEditor Is Nothing OrElse perBase Is Nothing Then
                esito.Errore = "Il documento non si può leggere."
                s.Dispose()
                Return esito
            End If
            word.CollabApriStato(perEditor, Path.GetFileNameWithoutExtension(percorso))
            s._base = CopiaStato(perBase)
            s._base.CalcolaFirme()
            s._percorsoBase = fileBase
            s._etag = lettura.Etag
            s._liveAvvio = True
            s.Avvia()
            Dim datiBase As Byte() = lettura.Dati
            Dim avvioLive As Task = Task.Run(Function() s.AvviaLiveAsync(datiBase))
            esito.Sessione = s
            Return esito
        Catch ex As Exception
            log.ScriviLog("WGCollaborazione.ApriAsync: " & ex.Message & Environment.NewLine & ex.StackTrace)
            esito.Errore = "Non è stato possibile aprire il documento."
            Return esito
        End Try
    End Function

    ''' <summary>Carica il documento aperto su Nextcloud come file Word e ne segue le modifiche.</summary>
    Friend Shared Async Function PubblicaAsync(word As WGWord, dav As WGNextcloudDav, percorso As String) As Task(Of WGEsitoCollab)
        Dim esito As New WGEsitoCollab()
        Dim log As New Logger()
        Try
            Dim s As New WGCollaborazione(word, dav, percorso)
            Dim ist As WGEstatoDoc = word.CollabIstantanea()
            Dim fileBase As String = s.NuovoFile("base")
            Dim dati As Byte() = s.ScriviDocumento(ist, ist.PercorsoOrigine, fileBase)
            Dim scritto As WGNextcloudDav.RisultatoDav = Await dav.ScriviAsync(percorso, dati, CancellationToken.None, "", True).ConfigureAwait(False)
            If Not scritto.Riuscito Then
                esito.Errore = If(scritto.Conflitto, "Esiste già un file con questo nome.", DescriviErrore(scritto))
                s.Dispose()
                Return esito
            End If
            Dim perEditor As WGDocumentState = CaricaDaFile(fileBase)
            Dim perBase As WGDocumentState = CaricaDaFile(fileBase)
            If perEditor Is Nothing OrElse perBase Is Nothing Then
                esito.Errore = "Il documento caricato non si può rileggere."
                s.Dispose()
                Return esito
            End If
            ' L'editor riparte dal file appena scritto, così la versione locale e quella di partenza coincidono.
            word.CollabApriStato(perEditor, Path.GetFileNameWithoutExtension(percorso))
            s._base = CopiaStato(perBase)
            s._base.CalcolaFirme()
            s._percorsoBase = fileBase
            s._etag = scritto.Etag
            s._liveAvvio = True
            s.Avvia()
            Dim datiBase As Byte() = dati
            Dim avvioLive As Task = Task.Run(Function() s.AvviaLiveAsync(datiBase))
            esito.Sessione = s
            Return esito
        Catch ex As Exception
            log.ScriviLog("WGCollaborazione.PubblicaAsync: " & ex.Message & Environment.NewLine & ex.StackTrace)
            esito.Errore = "Non è stato possibile caricare il documento."
            Return esito
        End Try
    End Function

    Friend Shared Function DescriviErrore(r As WGNextcloudDav.RisultatoDav) As String
        Select Case r.Stato
            Case 0
                Return "Nextcloud non è raggiungibile."
            Case 401
                Return "Nome utente o password di Nextcloud non validi."
            Case 403
                Return "Nextcloud non consente questa operazione."
            Case 404
                Return "Il documento non esiste su Nextcloud."
            Case 423
                Return "Il documento è bloccato da un altro utente."
            Case 507
                Return "Lo spazio su Nextcloud è finito."
            Case Else
                Return "Nextcloud ha risposto con l'errore " & r.Stato.ToString() & "."
        End Select
    End Function

    Private Sub Avvia()
        Try
            SyncLock _attive
                _attive.Add(Me)
            End SyncLock
            Dim token As CancellationToken = _cts.Token
            _ultimoControllo = DateTime.UtcNow
            Task.Run(Function() CicloAsync(token))
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.Avvia: " & ex.Message)
        End Try
    End Sub

    ' ---------- Ciclo di sincronizzazione ----------

    ' Internet: ogni pochi secondi si controlla che Nextcloud risponda. Se per due volte di seguito non risponde niente si avvisa (una volta sola) che
    ' la connessione manca e che le modifiche restano qui; quando torna si avvisa di nuovo e si riprende subito.
    Private _internetAssente As Boolean = False
    Private _falliInternet As Integer = 0
    Private _ultimaVerificaInternet As DateTime = DateTime.MinValue
    Private _verificaInternetInCorso As Boolean = False

    Private Sub ControllaInternet()
        Try
            If _verificaInternetInCorso OrElse (DateTime.UtcNow - _ultimaVerificaInternet).TotalSeconds < 8 Then Return
            _ultimaVerificaInternet = DateTime.UtcNow
            _verificaInternetInCorso = True
            Task.Run(Function() VerificaInternetAsync())
        Catch ex As Exception
            _verificaInternetInCorso = False
            _log.ScriviLog("WGCollaborazione.ControllaInternet: " & ex.Message)
        End Try
    End Sub

    Private Async Function VerificaInternetAsync() As Task
        Try
            Using scadenza As New CancellationTokenSource(TimeSpan.FromSeconds(10))
                Dim r As WGNextcloudDav.RisultatoDav = Await _dav.VerificaAccessoAsync(scadenza.Token).ConfigureAwait(False)
                If r Is Nothing OrElse r.Stato = 0 Then
                    _falliInternet += 1
                    If _falliInternet >= 2 AndAlso Not _internetAssente Then
                        _internetAssente = True
                        WGTracciaLive.Aggiungi("Internet non raggiungibile: Nextcloud non risponde")
                        Notifica("Internet non funziona: Nextcloud non risponde. Le modifiche restano qui e partiranno quando la connessione tornerà.")
                    End If
                Else
                    _falliInternet = 0
                    If _internetAssente Then
                        _internetAssente = False
                        Notifica("La connessione a Internet è tornata: la collaborazione riprende.")
                        _liveRemotoCambiato = True
                        _modificheDaInviare = True
                        _ultimaModifica = DateTime.UtcNow
                    End If
                End If
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.VerificaInternetAsync: " & ex.Message)
        Finally
            _verificaInternetInCorso = False
        End Try
    End Function

    Private Async Function CicloAsync(token As CancellationToken) As Task
        While Not token.IsCancellationRequested AndAlso Not _terminata
            Try
                Await Task.Delay(50, token).ConfigureAwait(False)
                ControllaInternet()
                If _live Is Nothing AndAlso _editor Is Nothing Then RiavviaLiveSeServe()
                Dim fermo As Double = (DateTime.UtcNow - _ultimaModifica).TotalMilliseconds
                If _liveAvvio Then
                    Continue While
                ElseIf _live IsNot Nothing Then
                    Dim troppoAttesa As Boolean = _primaModificaInAttesa <> DateTime.MinValue AndAlso (DateTime.UtcNow - _primaModificaInAttesa).TotalMilliseconds > AttesaMassimaInvioLiveMs
                    If _liveRemotoCambiato OrElse (_modificheDaInviare AndAlso (fermo > AttesaInvioLiveMs OrElse troppoAttesa)) OrElse Not _live.Attiva Then
                        Await SincronizzaLiveAsync(token).ConfigureAwait(False)
                    End If
                ElseIf _editor IsNot Nothing Then
                    Dim troppoAttesa As Boolean = _primaModificaInAttesa <> DateTime.MinValue AndAlso (DateTime.UtcNow - _primaModificaInAttesa).TotalMilliseconds > AttesaMassimaInvioLiveMs
                    If _liveRemotoCambiato OrElse (_modificheDaInviare AndAlso (fermo > AttesaInvioLiveMs OrElse troppoAttesa)) OrElse Not _editor.Attiva Then
                        Await SincronizzaEditorAsync(token).ConfigureAwait(False)
                    End If
                ElseIf _sospesoDal <> DateTime.MinValue AndAlso (DateTime.UtcNow - _sospesoDal).TotalMilliseconds < AttesaSalvataggioEditorMs Then
                    Continue While
                ElseIf _modificheDaInviare AndAlso fermo > AttesaInvioMs Then
                    Await SincronizzaAsync(token).ConfigureAwait(False)
                ElseIf (DateTime.UtcNow - _ultimoControllo).TotalMilliseconds > SondaggioMs Then
                    Await SincronizzaAsync(token).ConfigureAwait(False)
                End If
            Catch ex As OperationCanceledException
                Return
            Catch ex As Exception
                _log.ScriviLog("WGCollaborazione.CicloAsync: " & ex.Message)
            End Try
        End While
    End Function

    Friend Async Function SincronizzaOraAsync() As Task
        Try
            If _editor IsNot Nothing Then
                Await SincronizzaEditorAsync(CancellationToken.None).ConfigureAwait(False)
            ElseIf _live IsNot Nothing Then
                Await SincronizzaLiveAsync(CancellationToken.None).ConfigureAwait(False)
            ElseIf Not _liveAvvio Then
                Await SincronizzaAsync(CancellationToken.None).ConfigureAwait(False)
            End If
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.SincronizzaOraAsync: " & ex.Message)
        End Try
    End Function

    Private Shared Function DocumentiDiversi(a As WGEstatoDoc, b As WGEstatoDoc) As Boolean
        a.CalcolaFirme()
        b.CalcolaFirme()
        If Not a.Firme.SequenceEqual(b.Firme) Then Return True
        If a.Intestazione <> b.Intestazione OrElse a.PiePagina <> b.PiePagina Then Return True
        If a.Pagina.Count <> b.Pagina.Count OrElse a.Pagina.Any(Function(kv) Not b.Pagina.ContainsKey(kv.Key) OrElse b.Pagina(kv.Key) <> kv.Value) Then Return True
        If a.Stili.Count <> b.Stili.Count OrElse a.Stili.Any(Function(kv) Not b.Stili.ContainsKey(kv.Key) OrElse b.Stili(kv.Key) <> kv.Value) Then Return True
        Return False
    End Function

    Private Async Function SincronizzaAsync(token As CancellationToken, Optional chiusura As Boolean = False) As Task
        Try
            Await _rete.WaitAsync(token).ConfigureAwait(False)
        Catch ex As OperationCanceledException
            Return
        End Try
        Try
            If _terminata Then Return
            _ultimoControllo = DateTime.UtcNow
            For tentativo As Integer = 1 To TentativiScrittura
                Dim eraSporco As Boolean = _modificheDaInviare
                _modificheDaInviare = False

                ' 1. Versione attuale sul server (304 se non è cambiata).
                Dim lettura As WGNextcloudDav.RisultatoDav = Await _dav.LeggiAsync(_percorso, token, _etag).ConfigureAwait(False)
                Dim remotoCambiato As Boolean = False
                Dim remoto As WGEstatoDoc = _base
                Dim etagRemoto As String = _etag
                Dim fileRemoto As String = _percorsoBase
                If lettura.Stato = 200 AndAlso lettura.Etag <> "" AndAlso lettura.Etag = _etag Then
                    ' Stesso file di prima (il server ha risposto con il contenuto invece del 304).
                    lettura.Stato = 304
                End If
                If lettura.Stato = 200 Then
                    remotoCambiato = True
                    etagRemoto = lettura.Etag
                    fileRemoto = NuovoFile("remoto")
                    File.WriteAllBytes(fileRemoto, lettura.Dati)
                    Dim st As WGDocumentState = CaricaDaFile(fileRemoto)
                    If st Is Nothing OrElse st.Elements Is Nothing Then
                        Notifica("Il documento su Nextcloud non si può leggere.")
                        Return
                    End If
                    remoto = CopiaStato(st)
                    remoto.PercorsoOrigine = fileRemoto
                ElseIf lettura.Stato = 404 Then
                    Notifica("Il documento è stato eliminato da Nextcloud.")
                    _terminata = True
                    Return
                ElseIf lettura.Stato <> 304 Then
                    ' Nessuna connessione o errore del server: si riprova al prossimo giro.
                    If eraSporco Then _modificheDaInviare = True
                    Return
                End If

                ' 2. Versione dell'editor.
                Dim locale As WGEstatoDoc = _word.CollabIstantanea()
                ' Modifiche locali: solo se l'editor le ha segnalate (un file riletto può differire in dettagli senza che qualcuno abbia scritto).
                Dim localeCambiato As Boolean = eraSporco
                If Not remotoCambiato AndAlso Not localeCambiato Then Return

                ' 3. Unione a tre vie (o semplice passaggio alla versione del server se in locale non c'è niente di nuovo).
                Dim unione As WGUnione = If(localeCambiato, WGUnioneDocumento.Unisci(_base, locale, remoto), WGUnioneDocumento.SoloRemoto(_base, locale, remoto))
                If unione.Stato Is Nothing Then Return

                ' Il server ha un file diverso ma il contenuto è lo stesso dell'editor: si registra solo la nuova versione di partenza.
                If Not unione.CambiatoRispettoALocale AndAlso Not unione.CambiatoRispettoARemoto Then
                    _base = unione.Stato
                    _percorsoBase = fileRemoto
                    _etag = etagRemoto
                    Return
                End If

                ' 4. Si porta nell'editor quello che arriva dal server. Se nel frattempo si è scritto, si rimanda.
                If unione.CambiatoRispettoALocale Then
                    ' In chiusura il controllo è già andato: si pubblica comunque il documento unito.
                    If Not _word.CollabApplica(unione, locale) AndAlso Not chiusura Then
                        _modificheDaInviare = True
                        _ultimaModifica = DateTime.UtcNow
                        Return
                    End If
                End If

                If remotoCambiato Then
                    If unione.ElementiArrivati > 0 Then
                        Notifica("Un altro utente ha modificato il documento: " & DescriviNumero(unione.ElementiArrivati, "paragrafo cambiato", "paragrafi cambiati") & ".")
                    ElseIf unione.CambiatoRispettoALocale Then
                        Notifica("Un altro utente ha modificato il documento.")
                    End If
                    If unione.Conflitti > 0 Then
                        Notifica(DescriviNumero(unione.Conflitti, "paragrafo è stato modificato", "paragrafi sono stati modificati") & " anche da un altro utente: la tua versione è sotto quella degli altri.")
                    End If
                End If

                ' 5. Se ci sono modifiche locali, il file si riscrive solo se non è cambiato nel frattempo.
                If unione.CambiatoRispettoARemoto Then
                    Dim fileNuovo As String = NuovoFile("nuovo")
                    Dim dati As Byte() = ScriviDocumento(unione.Stato, fileRemoto, fileNuovo)
                    Dim scritto As WGNextcloudDav.RisultatoDav = Await _dav.ScriviAsync(_percorso, dati, token, etagRemoto).ConfigureAwait(False)
                    If scritto.Riuscito Then
                        _base = unione.Stato
                        _percorsoBase = fileNuovo
                        _etag = scritto.Etag
                        Return
                    End If
                    If scritto.Conflitto Then Continue For
                    ' Scrittura non riuscita (rete, spazio, permessi): le modifiche restano da inviare.
                    _modificheDaInviare = True
                    _ultimaModifica = DateTime.UtcNow
                    If scritto.Stato <> 0 Then Notifica(DescriviErrore(scritto))
                    Return
                End If

                ' Niente da inviare: la versione del server è la nuova versione di partenza.
                _base = unione.Stato
                _percorsoBase = fileRemoto
                _etag = etagRemoto
                Return
            Next
            ' Troppi conflitti di scrittura di seguito: si riprova al prossimo giro.
            _modificheDaInviare = True
            _ultimaModifica = DateTime.UtcNow
        Catch ex As OperationCanceledException
            Return
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.SincronizzaAsync: " & ex.Message & Environment.NewLine & ex.StackTrace)
        Finally
            _rete.Release()
        End Try
    End Function

    Private Shared Function DescriviNumero(n As Integer, singolare As String, plurale As String) As String
        If n = 1 Then Return "1 " & singolare
        Return n.ToString() & " " & plurale
    End Function

    Private Sub Notifica(testo As String)
        Try
            Dim azione As Action(Of String) = WGWord.PubblicaNovitaCollaborazione
            If azione IsNot Nothing Then azione(testo)
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.Notifica: " & ex.Message)
        End Try
    End Sub

    ' ---------- Uscita ----------

    ''' <summary>Invia le ultime modifiche e chiude la sessione.</summary>
    Friend Async Function TerminaAsync(Optional chiusura As Boolean = False) As Task
        Try
            If _terminata Then Return
            _cts.Cancel()
            _terminata = False
            If _editor IsNot Nothing Then
                Await SincronizzaEditorAsync(CancellationToken.None, chiusura).ConfigureAwait(False)
                Dim ed As WGEditorSessione = _editor
                _editor = Nothing
                If ed IsNot Nothing Then ed.Dispose()
            ElseIf _live IsNot Nothing Then
                Await SincronizzaLiveAsync(CancellationToken.None, chiusura).ConfigureAwait(False)
                Dim l As WGEuroOfficeSessione = _live
                _live = Nothing
                If l IsNot Nothing Then l.Dispose()
            Else
                Await SincronizzaAsync(CancellationToken.None, chiusura).ConfigureAwait(False)
            End If
            _terminata = True
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.TerminaAsync: " & ex.Message)
            _terminata = True
        End Try
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        Try
            _terminata = True
            SyncLock _attive
                _attive.Remove(Me)
            End SyncLock
            _cts.Cancel()
            Dim vivo As WGEuroOfficeSessione = _live
            _live = Nothing
            If vivo IsNot Nothing Then vivo.Dispose()
            Dim edVivo As WGEditorSessione = _editor
            _editor = Nothing
            If edVivo IsNot Nothing Then edVivo.Dispose()
            Try
                If Directory.Exists(_cartellaTemp) Then Directory.Delete(_cartellaTemp, True)
            Catch
            End Try
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.Dispose: " & ex.Message)
        End Try
    End Sub

End Class
