Imports System.Collections.Generic
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports Newtonsoft.Json.Linq

' Collaborazione in tempo reale con l'editor online passando da un editor vero aperto in una scheda nascosta del browser (WGEditorNascosto):
' il documento si legge come JSON (Office JS API), si unisce con quello di WinGabriel come per il file (unione a tre vie) e le differenze si
' mandano all'editor come operazioni (plugin di sistema), quindi arrivano agli altri utenti come se le avesse scritte una persona.
' Se il browser nascosto non c'è o non funziona, o il documento contiene cose che non si sanno rappresentare, si usa il vecchio sistema
' (WGWordCollabLive: collegamento diretto e modifiche scritte a mano) e poi, se anche quello non va, la sincronizzazione del file.
Friend NotInheritable Partial Class WGCollaborazione

    Private _editor As WGEditorSessione = Nothing
    ' Come erano gli elementi dell'editor (JSON) all'ultima sincronizzazione, uno per ogni elemento di _base.
    Private _baseJson As New List(Of JToken)
    Private _erroriEditor As Integer = 0
    Private _editorFalliti As Integer = 0
    Private _editorDisabilitato As Boolean = False

    ' Prova ad avviare la sessione con l'editor nascosto. Vero se è partita (e il vecchio sistema non serve).
    Private Async Function ProvaEditorAsync(riavvio As Boolean) As Task(Of Boolean)
        Try
            If _editorDisabilitato OrElse Not WGEditorNascosto.Disponibile OrElse _base Is Nothing Then
                WGTracciaLive.Aggiungi("editor nascosto: non usato (" & If(_editorDisabilitato, "disattivato dopo due tentativi falliti", If(Not WGEditorNascosto.Disponibile, "browser non collegato", "documento di partenza assente")) & ")")
                Return False
            End If
            Dim r As WGEoEsitoEditor = Await WGEditorSessione.AvviaAsync(_dav, _percorso, CancellationToken.None).ConfigureAwait(False)
            If r.Sessione Is Nothing Then
                EditorNonRiuscito("avvio non riuscito: " & r.Errore)
                Return False
            End If
            Dim s As WGEditorSessione = r.Sessione
            Dim json As String = Await s.LeggiAsync().ConfigureAwait(False)
            If json Is Nothing OrElse json.StartsWith("!") Then
                s.Dispose()
                EditorNonRiuscito("lettura del documento non riuscita: " & If(json, "nessuna risposta"))
                Return False
            End If
            Dim radice As JObject = JObject.Parse(json)
            Dim nj As List(Of JToken) = WGEditorJson.Elementi(radice)
            Dim inizio, coda As Integer
            WGEditorSincro.Nascosti(nj, _base.Elementi, inizio, coda)
            Dim inclusi As List(Of JToken) = nj.Skip(inizio).Take(nj.Count - inizio - coda).ToList()
            Dim motivo As String = ControllaStruttura(inclusi, _base.Elementi)
            If motivo <> "" Then
                s.Dispose()
                EditorNonRiuscito("il documento non coincide: " & motivo)
                Return False
            End If
            Dim testoDiverso As Boolean = False
            For i As Integer = 0 To inclusi.Count - 1
                If WGEditorJson.TestoElemento(inclusi(i)) <> WGUnioneDocumento.TestoElemento(_base.Elementi(i)) Then testoDiverso = True
            Next
            _baseJson = inclusi
            _erroriEditor = 0
            AddHandler s.Cambiata, AddressOf EditorCambiato
            AddHandler s.Persa, AddressOf EditorPerso
            _editor = s
            _editorFalliti = 0
            _tentativiAllinea = 0
            ' Non si segna l'editor come modificato: il file appena aperto coincide con quello locale. Se l'editor ha già modifiche non salvate
            ' degli altri, il primo giro le porta nel documento.
            If testoDiverso Then
                _liveRemotoCambiato = True
                _ultimaModifica = DateTime.UtcNow
            End If
            WGTracciaLive.Aggiungi("sessione in tempo reale attiva (editor nascosto)")
            _sospesoDal = DateTime.MinValue
            If Not riavvio Then
                Notifica("Collaborazione in tempo reale attiva.")
            ElseIf _pausaNotificata Then
                Notifica("Collaborazione in tempo reale ripresa.")
            End If
            _pausaNotificata = False
            Return True
        Catch ex As WGEditorNonSupportato
            EditorNonRiuscito("documento non supportato: " & ex.Message)
            Return False
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.ProvaEditorAsync: " & ex.Message & Environment.NewLine & ex.StackTrace)
            EditorNonRiuscito("errore: " & ex.Message)
            Return False
        End Try
    End Function

    Private Sub EditorNonRiuscito(motivo As String)
        WGTracciaLive.Aggiungi("editor nascosto: " & motivo)
        _editorFalliti += 1
        ' Dopo due tentativi di seguito andati male si lascia perdere l'editor nascosto per questo documento e si usa il vecchio sistema.
        If _editorFalliti >= 2 Then _editorDisabilitato = True
    End Sub

    ' Gli elementi dell'editor e quelli di WinGabriel devono coincidere nella struttura, altrimenti le modifiche andrebbero nel posto sbagliato.
    Private Shared Function ControllaStruttura(inclusi As List(Of JToken), elementi As List(Of DocElement)) As String
        If inclusi.Count <> elementi.Count Then Return "il documento ha un numero di elementi diverso da quello dell'editor online."
        For i As Integer = 0 To inclusi.Count - 1
            Dim tipo As String = WGEditorJson.Tipo(inclusi(i))
            Dim p As DocParagraph = TryCast(elementi(i), DocParagraph)
            Dim t As DocTable = TryCast(elementi(i), DocTable)
            If tipo = "paragraph" AndAlso p IsNot Nothing Then
            ElseIf tipo = "table" AndAlso t IsNot Nothing Then
                Dim righe As List(Of JObject) = WGEditorJson.Righe(DirectCast(inclusi(i), JObject))
                If righe.Count <> t.Rows.Count Then Return "una tabella ha un numero di righe diverso da quello dell'editor online."
                For r As Integer = 0 To righe.Count - 1
                    Dim celle As List(Of JObject) = WGEditorJson.Celle(righe(r))
                    If celle.Count <> t.Rows(r).Cells.Count Then Return "una riga di tabella ha un numero di celle diverso da quello dell'editor online."
                    For c As Integer = 0 To celle.Count - 1
                        Dim tcPr As JObject = TryCast(celle(c)("tcPr"), JObject)
                        Dim paragrafi As List(Of JToken) = WGEditorJson.ParagrafiDiCella(celle(c))
                        If paragrafi.Count <> t.Rows(r).Cells(c).Paragraphs.Count Then Return "una cella di tabella ha un numero di paragrafi diverso da quello dell'editor online."
                        For Each pj As JToken In paragrafi
                            If WGEditorJson.Tipo(pj) <> "paragraph" Then Return "una cella contiene un elemento che non si può modificare in tempo reale."
                        Next
                    Next
                Next
            Else
                Return "un elemento del documento è di tipo diverso da quello dell'editor online (" & tipo & ")."
            End If
        Next
        Return ""
    End Function

    Private Sub EditorCambiato()
        _liveRemotoCambiato = True
    End Sub

    Private Sub EditorPerso(motivo As String)
        _liveRemotoCambiato = True ' il ciclo se ne accorge e sospende
    End Sub

    ' ---------- Giro di sincronizzazione ----------

    Private Async Function SincronizzaEditorAsync(token As CancellationToken, Optional chiusura As Boolean = False) As Task
        Try
            Await _rete.WaitAsync(token).ConfigureAwait(False)
        Catch ex As OperationCanceledException
            Return
        End Try
        Try
            Dim s As WGEditorSessione = _editor
            If s Is Nothing Then Return
            If Not s.Attiva Then
                SospendiLive("l'editor nascosto non risponde.")
                Return
            End If
            _ultimoControllo = DateTime.UtcNow
            Dim remotoCambiato As Boolean = _liveRemotoCambiato
            _liveRemotoCambiato = False
            Dim eraSporco As Boolean = _modificheDaInviare
            _modificheDaInviare = False
            _primaModificaInAttesa = DateTime.MinValue
            If Not remotoCambiato AndAlso Not eraSporco Then Return
            WGTracciaLive.Aggiungi("giro (editor nascosto): modifiche dell'editor online=" & remotoCambiato & ", modifiche locali=" & eraSporco)

            Dim locale As WGEstatoDoc = _word.CollabIstantanea()
            locale.CalcolaFirme()
            Dim json As String = Await s.LeggiAsync().ConfigureAwait(False)
            If json Is Nothing OrElse json.StartsWith("!") Then
                RitentaEditor(eraSporco, "lettura del documento non riuscita: " & If(json, "nessuna risposta"))
                Await Task.Delay(300 * _erroriEditor).ConfigureAwait(False)
                Return
            End If

            ' Uno stile che l'editor non aveva ancora usato ha un numero nuovo: si rileggono i nomi.
            For Each m As System.Text.RegularExpressions.Match In System.Text.RegularExpressions.Regex.Matches(json, """pStyle"":""([^""]+)""")
                If Not s.Stili.ContainsKey(m.Groups(1).Value) Then
                    Await s.CaricaStiliAsync().ConfigureAwait(False)
                    Exit For
                End If
            Next
            Dim remoto As WGEditorRemoto
            Try
                remoto = WGEditorSincro.CostruisciRemoto(JObject.Parse(json), _base, _baseJson, s.Stili, AddressOf CopiaEstato)
            Catch ex As WGEditorNonSupportato
                SospendiLive(ex.Message)
                Return
            End Try
            Dim unione As WGUnione = If(eraSporco, WGUnioneDocumento.Unisci(_base, locale, remoto.Stato), WGUnioneDocumento.SoloRemoto(_base, locale, remoto.Stato))
            If unione.Stato Is Nothing Then Return
            If unione.Conflitti > 0 Then
                Notifica(DescriviNumero(unione.Conflitti, "punto è stato cambiato", "punti sono stati cambiati") & " da due utenti in modo diverso: restano entrambe le versioni.")
            End If
            If unione.CambiatoRispettoALocale Then
                If Not _word.CollabApplica(unione, locale) AndAlso Not chiusura Then
                    ' L'utente ha scritto nel frattempo: non si manda niente e si rifà il giro dal nuovo stato.
                    WGTracciaLive.Aggiungi("giro rimandato: si è scritto nel frattempo")
                    _modificheDaInviare = True
                    _liveRemotoCambiato = True
                    _ultimaModifica = DateTime.UtcNow
                    Return
                End If
                If unione.ElementiArrivati > 0 Then
                    Notifica("Un altro utente ha modificato il documento: " & DescriviNumero(unione.ElementiArrivati, "paragrafo cambiato", "paragrafi cambiati") & ".")
                Else
                    Notifica("Un altro utente ha modificato il documento.")
                End If
            End If
            Dim unito As WGEstatoDoc = unione.Stato
            ' Parti del documento che non si trasmettono: se cambiano dal lato di WinGabriel si sospende.
            If unito.Intestazione <> _base.Intestazione OrElse unito.PiePagina <> _base.PiePagina Then
                SospendiLive("è stata cambiata l'intestazione o il piè di pagina.")
                Return
            End If
            If CommentiDiversi(unito.Commenti, _base.Commenti) Then
                SospendiLive("sono stati cambiati dei commenti.")
                Return
            End If
            If unito.Pagina.Count <> _base.Pagina.Count OrElse unito.Pagina.Any(Function(kv) Not _base.Pagina.ContainsKey(kv.Key) OrElse _base.Pagina(kv.Key) <> kv.Value) Then
                SospendiLive("sono state cambiate le impostazioni della pagina.")
                Return
            End If

            Dim operazioni As WGEditorOperazioni
            Try
                operazioni = WGEditorSincro.Differenza(remoto, unito, s.Stili, AddressOf s.IdStile)
            Catch ex As WGEditorNonSupportato
                SospendiLive(ex.Message)
                Return
            End Try
            If operazioni.Operazioni.Count > 0 Then
                WGTracciaLive.Aggiungi("giro (editor nascosto): operazioni da mandare=" & operazioni.Operazioni.Count)
                Dim esito As String = Await s.ApplicaAsync(operazioni.Operazioni.ToString(Newtonsoft.Json.Formatting.None), True).ConfigureAwait(False)
                If esito = "!cambiato" Then
                    ' Mentre si preparavano le modifiche gli altri hanno scritto: non si è applicato niente, si rifà il giro.
                    WGTracciaLive.Aggiungi("giro da rifare: sono arrivate modifiche degli altri durante la preparazione")
                    _modificheDaInviare = True
                    _liveRemotoCambiato = True
                    _ultimaModifica = DateTime.UtcNow
                    Return
                End If
                If esito IsNot Nothing AndAlso esito.StartsWith("!") AndAlso esito <> "!cambiato" Then
                    ' Le operazioni mirate non sono state accettate: si riprova una volta rimpiazzando i paragrafi e le tabelle interi.
                    WGTracciaLive.Aggiungi("giro (editor nascosto): operazioni non accettate (" & esito.TrimStart("!"c) & "), si riprova in modo sicuro")
                    Try
                        Dim sicure As WGEditorOperazioni = WGEditorSincro.Differenza(remoto, unito, s.Stili, AddressOf s.IdStile, True)
                        esito = Await s.ApplicaAsync(sicure.Operazioni.ToString(Newtonsoft.Json.Formatting.None), True).ConfigureAwait(False)
                        If esito = "ok" Then operazioni = sicure
                    Catch ex As WGEditorNonSupportato
                        SospendiLive(ex.Message)
                        Return
                    End Try
                End If
                If esito = "!cambiato" Then
                    WGTracciaLive.Aggiungi("giro da rifare: sono arrivate modifiche degli altri durante la preparazione")
                    _modificheDaInviare = True
                    _liveRemotoCambiato = True
                    _ultimaModifica = DateTime.UtcNow
                    Return
                End If
                If esito Is Nothing OrElse esito <> "ok" Then
                    WGTracciaLive.Aggiungi("giro (editor nascosto): modifiche non applicate: " & If(esito, "nessuna risposta"))
                    RitentaEditor(True, "le modifiche non sono arrivate all'editor online" & If(esito Is Nothing, ".", " (" & esito.TrimStart("!"c) & ")."))
                    Await Task.Delay(300 * _erroriEditor).ConfigureAwait(False)
                    Return
                End If
            End If
            _erroriEditor = 0
            _tentativiAllinea = 0
            _sospensioniDiSeguito = 0
            _base = CopiaEstato(unito)
            _baseJson = operazioni.JsonDopo
        Catch ex As OperationCanceledException
            Return
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.SincronizzaEditorAsync: " & ex.Message & Environment.NewLine & ex.StackTrace)
        Finally
            _rete.Release()
        End Try
    End Function

    ' Un giro non è riuscito (l'editor non ha risposto o non ha accettato le modifiche): si riprova, e se si ripete si passa al vecchio sistema.
    Private Sub RitentaEditor(eraSporco As Boolean, motivo As String)
        _erroriEditor += 1
        If _erroriEditor >= 5 Then
            _editorFalliti += 1
            If _editorFalliti >= 2 Then _editorDisabilitato = True
            SospendiLive(motivo)
            Return
        End If
        If eraSporco Then _modificheDaInviare = True
        _liveRemotoCambiato = True
        _ultimaModifica = DateTime.UtcNow
    End Sub

End Class
