Imports System.Collections.Generic
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports Newtonsoft.Json.Linq

' Esito dell'avvio di una sessione in tempo reale: la sessione oppure il motivo per cui non è partita.
Friend NotInheritable Class WGEoEsitoSessione
    Public Property Sessione As WGEuroOfficeSessione = Nothing
    Public Property Errore As String = ""
End Class

' Sessione di modifica in tempo reale di un documento Word di Nextcloud insieme agli altri utenti dell'editor online (Euro-Office).
' Si collega come un editor vero: manda e riceve le modifiche man mano che avvengono. Il documento che l'editor online ha in memoria è
' tenuto qui come elenco di paragrafi con i loro run (WGEoMappa); i numeri degli oggetti si calcolano dal file (WGEuroOfficeIds).
Friend NotInheritable Class WGEuroOfficeSessione
    Implements IDisposable

    Private ReadOnly _log As New Logger()
    Private ReadOnly _socket As New WGEuroOfficeSocket()
    Private ReadOnly _mappa As WGEoMappa
    Private ReadOnly _blocco As Object
    Private ReadOnly _attesaApertura As New TaskCompletionSource(Of String)(TaskCreationOptions.RunContinuationsAsynchronously)
    Private ReadOnly _attesaAutenticazione As New TaskCompletionSource(Of String)(TaskCreationOptions.RunContinuationsAsynchronously)
    Private ReadOnly _attesaBlocco As New List(Of TaskCompletionSource(Of Boolean))
    Private ReadOnly _attesaSalvataggio As New List(Of TaskCompletionSource(Of Boolean))
    Private _utenteId As String = ""
    Private _utenteSessione As String = ""
    Private _versioneServer As String = ""
    Private _indiceSincronia As Integer = 0
    Private _persa As Boolean = False
    Private ReadOnly _pezziCambi As New List(Of JToken)
    ' Com'era il modello all'inizio del giro in corso e se si sta aspettando che il server conceda di salvare: se in quel momento arrivano
    ' modifiche degli altri, quelle nostre non ancora accolte si tolgono dal modello e il giro si rifà da capo (così non si sovrappongono).
    Private _istantanea As WGEoIstantanea = Nothing
    Private _attesaBloccoAttiva As Boolean = False
    Private _invioAnnullato As Boolean = False

    ''' <summary>Vero se l'ultimo invio è stato interrotto perché sono arrivate modifiche degli altri: si rifà il giro, la sessione è a posto.</summary>
    Public ReadOnly Property InvioAnnullato As Boolean
        Get
            Return _invioAnnullato
        End Get
    End Property

    ''' <summary>Da chiamare con il blocco preso, prima di costruire le modifiche di un giro.</summary>
    Public Sub IniziaGiro()
        _istantanea = _mappa.Modello.Istantanea()
        _invioAnnullato = False
        _attesaBloccoAttiva = False
    End Sub

    ''' <summary>Il giro è finito (modifiche accolte o niente da mandare).</summary>
    Public Sub FineGiro()
        SyncLock _blocco
            _istantanea = Nothing
            _attesaBloccoAttiva = False
        End SyncLock
    End Sub

    ' Sono arrivate modifiche di altri che cambiano il testo o la struttura del documento.
    Public Event Cambiata()
    ' La sessione non è più allineata o il collegamento è caduto: da qui in poi non si possono più mandare modifiche.
    Public Event Persa(motivo As String)

    Private Sub New(mappa As WGEoMappa)
        _mappa = mappa
        _blocco = mappa.Modello.Blocco
    End Sub

    Public ReadOnly Property Modello As WGEoModello
        Get
            Return _mappa.Modello
        End Get
    End Property

    Public ReadOnly Property Attiva As Boolean
        Get
            Return Not _persa AndAlso _socket.Aperta
        End Get
    End Property

    ' Avvia la sessione sul file indicato. docx è il contenuto del file così com'è ora sul server.
    Public Shared Async Function AvviaAsync(dav As WGNextcloudDav, percorso As String, docx As Byte(), token As CancellationToken) As Task(Of WGEoEsitoSessione)
        Dim esito As New WGEoEsitoSessione()
        Try
            Dim mappa As WGEoMappa = WGEuroOfficeIds.Calcola(docx)
            If Not mappa.Supportato Then
                esito.Errore = "Il documento contiene elementi che non si possono ancora modificare in tempo reale: " & mappa.Motivo
                Return esito
            End If
            Dim idFile As Long = Await dav.IdFileAsync(percorso, token).ConfigureAwait(False)
            If idFile = 0 Then
                esito.Errore = If(dav.UltimoStatoIdFile = 404, "File non trovato su Nextcloud", "Nextcloud non ha risposto alla richiesta del file (stato " & dav.UltimoStatoIdFile.ToString() & ")")
                Return esito
            End If
            Dim cfg As JObject = Await dav.ConfigurazioneEditorAsync(idFile, token).ConfigureAwait(False)
            If cfg Is Nothing Then
                esito.Errore = "L'editor online non è disponibile su questo Nextcloud"
                Return esito
            End If
            Dim s As New WGEuroOfficeSessione(mappa)
            Dim errore As String = Await s.ConnettiAsync(cfg, token).ConfigureAwait(False)
            If errore <> "" Then
                s.Dispose()
                esito.Errore = errore
                Return esito
            End If
            esito.Sessione = s
        Catch ex As Exception
            Dim l As New Logger()
            l.ScriviLog("WGEuroOfficeSessione.AvviaAsync: " & ex.Message & Environment.NewLine & ex.StackTrace)
            esito.Errore = "Collegamento all'editor online non riuscito"
        End Try
        Return esito
    End Function

    Private Async Function ConnettiAsync(cfg As JObject, token As CancellationToken) As Task(Of String)
        Try
            Dim documento As JObject = TryCast(cfg("document"), JObject)
            Dim editor As JObject = TryCast(cfg("editorConfig"), JObject)
            Dim chiave As String = If(documento IsNot Nothing, CStr(documento("key")), "")
            Dim baseUrl As String = CStr(cfg("documentServerUrl"))
            Dim jwt As String = CStr(cfg("token"))
            If String.IsNullOrEmpty(chiave) OrElse String.IsNullOrEmpty(baseUrl) OrElse String.IsNullOrEmpty(jwt) OrElse editor Is Nothing Then
                Return "Configurazione dell'editor online incompleta"
            End If
            Dim utente As JObject = TryCast(editor("user"), JObject)
            _utenteId = If(utente IsNot Nothing, CStr(utente("id")), "")
            Dim nome As String = If(utente IsNot Nothing, CStr(utente("name")), "")

            Dim apertura As New JObject()
            apertura("c") = "open"
            apertura("id") = chiave
            apertura("userid") = _utenteId
            apertura("format") = "docx"
            apertura("url") = documento("url")
            apertura("title") = documento("title")
            apertura("lcid") = 1040
            apertura("nobase64") = True
            apertura("withAuthorization") = True
            apertura("outputformat") = 8193

            Dim u As New JObject()
            u("id") = _utenteId
            u("username") = nome
            u("firstname") = ""
            u("lastname") = ""
            u("indexUser") = -1

            Dim auth As New JObject()
            auth("type") = "auth"
            auth("docid") = chiave
            auth("documentCallbackUrl") = editor("callbackUrl")
            auth("token") = jwt
            auth("user") = u
            auth("editorType") = 0
            auth("lastOtherSaveTime") = -1
            auth("block") = New JArray()
            auth("sessionId") = JValue.CreateNull()
            auth("sessionTimeConnect") = CLng((DateTime.UtcNow - New DateTime(1970, 1, 1)).TotalMilliseconds)
            auth("sessionTimeIdle") = 0
            auth("documentFormatSave") = 65
            auth("isCloseCoAuthoring") = False
            auth("openCmd") = apertura
            auth("lang") = "it"
            auth("permissions") = documento("permissions")
            auth("encrypted") = False
            auth("IsAnonymousUser") = False
            auth("timezoneOffset") = CInt(-TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalMinutes)
            auth("coEditingMode") = "fast"
            auth("jwtOpen") = jwt
            auth("time") = 0
            auth("supportAuthChangesAck") = True

            AddHandler _socket.MessaggioRicevuto, AddressOf MessaggioRicevuto
            AddHandler _socket.Chiusa, AddressOf SocketChiusa

            Dim ok As Boolean = Await _socket.ConnettiAsync(baseUrl, chiave, auth, token).ConfigureAwait(False)
            If Not ok Then Return "L'editor online non ha accettato il collegamento"
            Await _socket.InviaAsync(auth).ConfigureAwait(False)

            ' Il secondo editor riceve l'accesso solo dopo che il primo conferma la co-modifica
            ' (unLockDocument). Se quello non risponde, il server sblocca da solo dopo 30 secondi.
            Dim esitoAuth As String = Await AttendiAsync(_attesaAutenticazione.Task, 45000, token).ConfigureAwait(False)
            If esitoAuth <> "ok" Then Return If(esitoAuth = "", "L'editor online non ha risposto", esitoAuth)
            Dim esitoApertura As String = Await AttendiAsync(_attesaApertura.Task, 40000, token).ConfigureAwait(False)
            If esitoApertura <> "ok" Then Return If(esitoApertura = "", "L'editor online non ha aperto il documento", esitoApertura)
            If Not WGEuroOfficeIds.VersioneSupportata(_versioneServer) Then
                Return "Versione dell'editor online non verificata (" & _versioneServer & ")"
            End If
            Return ""
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSessione.ConnettiAsync: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Return "Collegamento all'editor online non riuscito"
        End Try
    End Function

    Private Shared Async Function AttendiAsync(t As Task(Of String), ms As Integer, token As CancellationToken) As Task(Of String)
        Dim fine As Task = Await Task.WhenAny(t, Task.Delay(ms, token)).ConfigureAwait(False)
        If fine Is t Then Return t.Result
        Return ""
    End Function

    ' Il server, quando entra il secondo editor, blocca il documento e aspetta che il primo
    ' confermi la co-modifica. Senza questa conferma, dopo 30 secondi chiude il primo editor.
    Private Sub ConsentiAltriEditor(m As JObject)
        Try
            If _attesaAutenticazione.Task.Status <> TaskStatus.RanToCompletion OrElse _attesaAutenticazione.Task.Result <> "ok" Then Return
            Dim attesa As JToken = m("waitAuth")
            If attesa Is Nothing OrElse attesa.Type <> JTokenType.Boolean OrElse Not CBool(attesa) Then Return
            Dim sblocco As New JObject()
            sblocco("type") = "unLockDocument"
            sblocco("isSave") = False
            sblocco("unlock") = True
            sblocco("deleteIndex") = JValue.CreateNull()
            sblocco("releaseLocks") = False
            Dim unused As Task = _socket.InviaAsync(sblocco)
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSessione.ConsentiAltriEditor: " & ex.Message)
        End Try
    End Sub

    ' L'identificatore della connessione, con cui si firmano gli oggetti nuovi.
    Private Sub ImpostaPrefisso(m As JObject)
        Try
            Dim idx As Integer = 0
            If ProvaIntero(m("indexUser"), idx) Then
                _utenteSessione = _utenteId & idx.ToString(Globalization.CultureInfo.InvariantCulture)
            End If
            Dim sid As String = CStr(m("sessionId"))
            Dim parti As JArray = TryCast(m("participants"), JArray)
            If parti IsNot Nothing Then
                For Each p As JToken In parti
                    If CStr(p("connectionId")) = sid AndAlso CStr(p("id")) <> "" Then
                        _utenteSessione = CStr(p("id"))
                        Exit For
                    End If
                Next
            End If
            If _utenteSessione <> "" Then _mappa.Modello.ImpostaPrefisso(_utenteSessione)
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSessione.ImpostaPrefisso: " & ex.Message)
        End Try
    End Sub

    Private Sub SocketChiusa(motivo As String)
        Try
            SegnaPersa("Il collegamento con l'editor online si è chiuso")
            _attesaAutenticazione.TrySetResult("Il collegamento con l'editor online si è chiuso")
            _attesaApertura.TrySetResult("Il collegamento con l'editor online si è chiuso")
            SbloccaAttese(False)
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSessione.SocketChiusa: " & ex.Message)
        End Try
    End Sub

    Private Sub SbloccaAttese(valore As Boolean)
        Dim a As List(Of TaskCompletionSource(Of Boolean))
        SyncLock _blocco
            a = New List(Of TaskCompletionSource(Of Boolean))(_attesaBlocco)
            a.AddRange(_attesaSalvataggio)
            _attesaBlocco.Clear()
            _attesaSalvataggio.Clear()
        End SyncLock
        For Each t In a
            t.TrySetResult(valore)
        Next
    End Sub

    Private Sub SegnaPersa(motivo As String)
        Dim notifica As Boolean = False
        SyncLock _blocco
            If Not _persa Then
                _persa = True
                notifica = True
            End If
        End SyncLock
        If notifica Then
            WGTracciaLive.Aggiungi("sessione persa: " & motivo)
            Try
                RaiseEvent Persa(motivo)
            Catch ex As Exception
                _log.ScriviLog("WGEuroOfficeSessione.SegnaPersa: " & ex.Message)
            End Try
        End If
    End Sub

    ' Descrizione breve di un messaggio dell'editor online per la traccia: mai il contenuto, solo quanti cambi e gli indici.
    Private Shared Function DescriviMessaggio(m As JObject) As String
        Try
            Dim sb As New System.Text.StringBuilder()
            Dim elenco As JArray = NormalizzaElencoCambi(m("changes"))
            If elenco IsNot Nothing Then sb.Append(" cambi=" & elenco.Count)
            For Each k As String In New String() {"endSaveChanges", "startSaveChanges", "syncChangesIndex", "changesIndex", "index", "saveLock", "result"}
                Dim t As JToken = m(k)
                If t IsNot Nothing AndAlso t.Type <> JTokenType.Null Then sb.Append(" " & k & "=" & CStr(t))
            Next
            Return sb.ToString()
        Catch
            Return ""
        End Try
    End Function

    Private Sub MessaggioRicevuto(m As JObject)
        Try
            Dim tipo As String = CStr(m("type"))
            If tipo <> "cursor" AndAlso tipo <> "message" Then WGTracciaLive.Aggiungi("ricevuto " & tipo & DescriviMessaggio(m))
            Select Case tipo
                Case "license"
                    Dim l As JObject = TryCast(m("license"), JObject)
                    If l IsNot Nothing Then _versioneServer = CStr(l("buildVersion"))
                Case "auth"
                    Dim risultato As Integer = If(m("result") IsNot Nothing, CInt(m("result")), 0)
                    If risultato = 1 Then
                        ImpostaPrefisso(m)
                        _attesaAutenticazione.TrySetResult("ok")
                    Else
                        _attesaAutenticazione.TrySetResult("L'editor online ha rifiutato l'accesso")
                    End If
                Case "documentOpen"
                    Dim d As JObject = TryCast(m("data"), JObject)
                    If d IsNot Nothing AndAlso CStr(d("status")) = "ok" Then
                        _attesaApertura.TrySetResult("ok")
                    Else
                        _attesaApertura.TrySetResult("L'editor online non è riuscito ad aprire il documento")
                    End If
                Case "waitAuth"
                    ' Il documento è già aperto da un altro editor: l'accesso arriva dopo la sua conferma.
                Case "connectState"
                    ConsentiAltriEditor(m)
                Case "authChanges"
                    ApplicaModifiche(m("changes"), False)
                    AggiornaIndice(m)
                    Dim ack As New JObject()
                    ack("type") = "authChangesAck"
                    Dim unused As Task = _socket.InviaAsync(ack)
                Case "saveChanges"
                    Dim fineLotto As Boolean = True
                    Dim tFine As JToken = m("endSaveChanges")
                    If tFine IsNot Nothing AndAlso tFine.Type = JTokenType.Boolean Then fineLotto = CBool(tFine)
                    If Not fineLotto Then
                        If m("changes") IsNot Nothing Then
                            SyncLock _blocco
                                _pezziCambi.Add(m("changes"))
                            End SyncLock
                        End If
                        AggiornaIndice(m)
                    Else
                        Dim elenco As JToken = m("changes")
                        SyncLock _blocco
                            If _pezziCambi.Count > 0 Then
                                If elenco IsNot Nothing Then _pezziCambi.Add(elenco)
                                Dim tutti As New JArray()
                                For Each pezzo As JToken In _pezziCambi
                                    Dim a As JArray = NormalizzaElencoCambi(pezzo)
                                    If a IsNot Nothing Then
                                        For Each x As JToken In a
                                            tutti.Add(x)
                                        Next
                                    End If
                                Next
                                _pezziCambi.Clear()
                                elenco = tutti
                            End If
                        End SyncLock
                        ApplicaModifiche(elenco, True)
                        AggiornaIndice(m)
                    End If
                Case "savePartChanges"
                    AggiornaIndice(m)
                Case "saveLock"
                    Dim occupato As Boolean = m("saveLock") IsNot Nothing AndAlso CBool(m("saveLock"))
                    Dim t As TaskCompletionSource(Of Boolean) = Nothing
                    SyncLock _blocco
                        If _attesaBlocco.Count > 0 Then
                            t = _attesaBlocco(0)
                            _attesaBlocco.RemoveAt(0)
                        End If
                    End SyncLock
                    If t IsNot Nothing Then t.TrySetResult(Not occupato)
                Case "unSaveLock"
                    If Not AggiornaIndice(m) Then _indiceSincronia += 1
                    Dim t As TaskCompletionSource(Of Boolean) = Nothing
                    SyncLock _blocco
                        If _attesaSalvataggio.Count > 0 Then
                            t = _attesaSalvataggio(0)
                            _attesaSalvataggio.RemoveAt(0)
                        End If
                    End SyncLock
                    If t IsNot Nothing Then t.TrySetResult(True)
                Case "disconnectReason", "drop"
                    SegnaPersa("L'editor online ha chiuso la sessione")
                Case "error"
                    SegnaPersa("L'editor online ha segnalato un errore")
            End Select
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSessione.MessaggioRicevuto: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    ' Applica al documento tenuto qui le modifiche degli altri utenti. Se qualcuna non si sa interpretare la sessione non è più allineata.
    ' ignoraProprie: nelle saveChanges in diretta si saltano quelle di questa connessione (il server a volte le rimanda indietro).
    Private Sub ApplicaModifiche(elencoGrezzo As JToken, ignoraProprie As Boolean)
        Try
            Dim elenco As JArray = NormalizzaElencoCambi(elencoGrezzo)
            If elenco Is Nothing OrElse elenco.Count = 0 Then Return
            If WGTracciaLive.Dettaglio Then
                Dim crudo As String = elenco.ToString(Newtonsoft.Json.Formatting.None)
                WGTracciaLive.Aggiungi("  crudo (" & elenco.Count & " voci, " & crudo.Length & " car.): " & crudo.Substring(0, Math.Min(crudo.Length, 60000)))
            End If
            Dim cambiato As Boolean = False
            Dim proprie As Integer = 0
            Dim applicate As Integer = 0
            Dim ignorate As Integer = 0
            Dim annullato As Boolean = False
            SyncLock _blocco
                If _attesaBloccoAttiva AndAlso _istantanea IsNot Nothing Then
                    Dim ciSonoAltri As Boolean = False
                    For Each v As JToken In elenco
                        If Not (ignoraProprie AndAlso ECambioProprio(v)) Then ciSonoAltri = True
                    Next
                    If ciSonoAltri Then
                        _mappa.Modello.Ripristina(_istantanea)
                        _istantanea = Nothing
                        _attesaBloccoAttiva = False
                        _invioAnnullato = True
                        annullato = True
                        WGTracciaLive.Aggiungi("arrivate modifiche degli altri prima che il server accogliesse le nostre: il modello torna all'inizio del giro")
                    End If
                End If
                For Each voce As JToken In elenco
                    If ignoraProprie AndAlso ECambioProprio(voce) Then
                        proprie += 1
                        Continue For
                    End If
                    Dim testi As List(Of String) = TestiCambio(voce)
                    If testi.Count = 0 Then Continue For
                    For Each testoCambio As String In testi
                        Dim esito As WGEoEsito = _mappa.Modello.Applica(WGEuroOfficeCodec.Decodifica(testoCambio))
                        If WGTracciaLive.Dettaglio Then WGTracciaLive.Aggiungi("  cambio " & esito.ToString() & ": " & DescriviCambio(WGEuroOfficeCodec.Decodifica(testoCambio)))
                        If esito = WGEoEsito.NonGestita Then
                            WGTracciaLive.Aggiungi("modifica non gestita: " & DescriviCambio(WGEuroOfficeCodec.Decodifica(testoCambio)) & " (modello: " & If(_mappa.Modello.Nodo(WGEuroOfficeCodec.Decodifica(testoCambio).IdClasse) Is Nothing, "oggetto sconosciuto", "oggetto di altro tipo") & ")")
                            ' Tutte le modifiche del messaggio, senza il testo, per capire cosa non è stato seguito.
                            For Each altra As JToken In elenco
                                For Each t2 As String In TestiCambio(altra)
                                    WGTracciaLive.Aggiungi("  nel messaggio: " & DescriviCambio(WGEuroOfficeCodec.Decodifica(t2)))
                                Next
                            Next
                            SegnaPersa("Un altro utente ha fatto una modifica che WinGabriel non sa ancora seguire")
                            SbloccaAttese(False)
                            Return
                        End If
                        If esito = WGEoEsito.Applicata Then
                            cambiato = True
                            applicate += 1
                        Else
                            ignorate += 1
                        End If
                    Next
                Next
            End SyncLock
            WGTracciaLive.Aggiungi("modifiche degli altri: applicate " & applicate & ", ignorate " & ignorate & ", proprie scartate " & proprie)
            If annullato Then SbloccaAttese(False)
            If cambiato Then RaiseEvent Cambiata()
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSessione.ApplicaModifiche: " & ex.Message & Environment.NewLine & ex.StackTrace)
            SegnaPersa("Modifica non interpretabile")
        End Try
    End Sub

    ' Descrizione di una modifica per la traccia: genere, tipo, oggetto interessato, mai il testo.
    Private Shared Function DescriviCambio(c As WGEoCambio) As String
        Dim d As String = "genere " & c.Categoria.ToString() & ", tipo 0x" & c.Tipo.ToString("X") & ", oggetto " & c.IdClasse
        If c.NuovoId <> "" Then d &= ", nuovo " & c.NuovoId & " (tipo oggetto " & c.TipoOggetto & ")"
        If c.Ids.Count > 0 Then d &= ", " & c.Ids.Count & " id"
        If c.Elementi.Count > 0 Then d &= ", " & c.Elementi.Count & " elementi"
        d &= If(c.Aggiunta, ", aggiunta", "")
        Return d
    End Function

    Private Function ECambioProprio(voce As JToken) As Boolean
        If voce Is Nothing OrElse voce.Type <> JTokenType.Object Then Return False
        Dim u As JToken = voce("user")
        If u Is Nothing OrElse u.Type = JTokenType.Null Then Return False
        Dim uid As String = If(u.Type = JTokenType.Object, CStr(u("id")), CStr(u))
        If String.IsNullOrEmpty(uid) Then Return False
        Return _utenteSessione <> "" AndAlso uid = _utenteSessione
    End Function

    ' L'elenco che arriva dal server: un array di oggetti {change:...}, un array di stringhe, oppure una stringa JSON di uno dei due.
    Private Shared Function NormalizzaElencoCambi(grezzo As JToken) As JArray
        If grezzo Is Nothing OrElse grezzo.Type = JTokenType.Null Then Return Nothing
        If grezzo.Type = JTokenType.Array Then Return DirectCast(grezzo, JArray)
        If grezzo.Type = JTokenType.String Then
            Dim s As String = CStr(grezzo).Trim()
            If s = "" Then Return New JArray()
            Try
                Dim j As JToken = JToken.Parse(s)
                If j.Type = JTokenType.Array Then Return DirectCast(j, JArray)
                Return New JArray({j})
            Catch
                Return New JArray({grezzo})
            End Try
        End If
        Return New JArray({grezzo})
    End Function

    ' Ogni "change" del server è in genere una stringa JSON di un array di "lunghezza;base64", non una sola modifica.
    Private Shared Function TestiCambio(voce As JToken) As List(Of String)
        Dim res As New List(Of String)
        If voce Is Nothing OrElse voce.Type = JTokenType.Null Then Return res
        Dim c As JToken = voce
        If voce.Type = JTokenType.Object Then
            c = voce("change")
            If c Is Nothing Then Return res
        End If
        RaccogliTestiCambio(c, res)
        Return res
    End Function

    Private Shared Sub RaccogliTestiCambio(c As JToken, res As List(Of String))
        If c Is Nothing OrElse c.Type = JTokenType.Null Then Return
        If c.Type = JTokenType.Array Then
            For Each x As JToken In DirectCast(c, JArray)
                RaccogliTestiCambio(x, res)
            Next
            Return
        End If
        If c.Type <> JTokenType.String Then Return
        Dim s As String = CStr(c).Trim()
        If s = "" Then Return
        If s.StartsWith("[") OrElse s.StartsWith("""") Then
            Try
                Dim j As JToken = JToken.Parse(s)
                If j.Type = JTokenType.Array OrElse j.Type = JTokenType.String Then
                    RaccogliTestiCambio(j, res)
                    Return
                End If
            Catch
            End Try
        End If
        res.Add(s)
    End Sub

    Private Function AggiornaIndice(m As JObject) As Boolean
        If m Is Nothing Then Return False
        Dim v As Integer
        If ProvaIntero(m("syncChangesIndex"), v) AndAlso v >= 0 Then
            _indiceSincronia = v
            Return True
        End If
        If ProvaIntero(m("changesIndex"), v) AndAlso v >= 0 Then
            _indiceSincronia = v
            Return True
        End If
        If ProvaIntero(m("index"), v) AndAlso v >= 0 Then
            _indiceSincronia = v
            Return True
        End If
        Return False
    End Function

    Private Shared Function ProvaIntero(t As JToken, ByRef v As Integer) As Boolean
        v = 0
        If t Is Nothing OrElse t.Type = JTokenType.Null OrElse t.Type = JTokenType.Undefined Then Return False
        Try
            v = CInt(t)
            Return True
        Catch
            Return Integer.TryParse(CStr(t), Globalization.NumberStyles.Integer, Globalization.CultureInfo.InvariantCulture, v)
        End Try
    End Function

    ' Manda al server una serie di modifiche (stringhe già nel formato dell'editor). Vero se il server le ha accolte.
    Public Async Function InviaModificheAsync(cambi As List(Of String), token As CancellationToken) As Task(Of Boolean)
        Try
            If cambi Is Nothing OrElse cambi.Count = 0 Then Return True
            If Not Attiva Then
                WGTracciaLive.Aggiungi("invio: sessione non attiva")
                Return False
            End If
            WGTracciaLive.Aggiungi("invio di " & cambi.Count & " modifiche, indice " & _indiceSincronia)
            SyncLock _blocco
                _attesaBloccoAttiva = True
            End SyncLock
            ' L'attesa totale per il via del server non supera i venti secondi: oltre, la sessione si riallinea da capo invece di restare ferma.
            Dim scadenza As DateTime = DateTime.UtcNow.AddSeconds(20)
            For tentativo As Integer = 1 To 200
                If _invioAnnullato Then Return False
                If DateTime.UtcNow > scadenza Then Exit For
                Dim blocco As New TaskCompletionSource(Of Boolean)(TaskCreationOptions.RunContinuationsAsynchronously)
                SyncLock _blocco
                    _attesaBlocco.Add(blocco)
                End SyncLock
                Dim richiesta As New JObject()
                richiesta("type") = "isSaveLock"
                richiesta("syncChangesIndex") = _indiceSincronia
                If Not Await _socket.InviaAsync(richiesta).ConfigureAwait(False) Then Return False
                Dim finito As Task = Await Task.WhenAny(blocco.Task, Task.Delay(10000, token)).ConfigureAwait(False)
                If finito IsNot blocco.Task Then
                    WGTracciaLive.Aggiungi("invio: nessuna risposta a isSaveLock in 10 secondi")
                    Return False
                End If
                If _invioAnnullato Then
                    WGTracciaLive.Aggiungi("invio interrotto: si rifà il giro")
                    Return False
                End If
                If Not blocco.Task.Result Then
                    WGTracciaLive.Aggiungi("invio: documento bloccato (tentativo " & tentativo & ", indice " & _indiceSincronia & ")")
                    Await Task.Delay(150, token).ConfigureAwait(False)
                    Continue For
                End If
                ' Concesso: da qui in poi le modifiche sono nostre e non si torna più indietro.
                Dim annullatoOra As Boolean = False
                SyncLock _blocco
                    If _invioAnnullato Then
                        annullatoOra = True
                    Else
                        _attesaBloccoAttiva = False
                    End If
                End SyncLock
                If annullatoOra Then Return False
                Dim salvato As New TaskCompletionSource(Of Boolean)(TaskCreationOptions.RunContinuationsAsynchronously)
                SyncLock _blocco
                    _attesaSalvataggio.Add(salvato)
                End SyncLock
                Dim m As New JObject()
                m("type") = "saveChanges"
                m("changes") = New JArray(cambi).ToString(Newtonsoft.Json.Formatting.None)
                m("startSaveChanges") = True
                m("endSaveChanges") = True
                m("isCoAuthoring") = True
                m("isExcel") = False
                m("deleteIndex") = JValue.CreateNull()
                m("excelAdditionalInfo") = JValue.CreateNull()
                m("unlock") = False
                m("releaseLocks") = False
                If Not Await _socket.InviaAsync(m).ConfigureAwait(False) Then Return False
                Dim fine2 As Task = Await Task.WhenAny(salvato.Task, Task.Delay(15000, token)).ConfigureAwait(False)
                Dim accolto As Boolean = fine2 Is salvato.Task AndAlso salvato.Task.Result
                WGTracciaLive.Aggiungi(If(accolto, "invio: modifiche accolte dal server", "invio: il server non ha confermato in 15 secondi"))
                Return accolto
            Next
            WGTracciaLive.Aggiungi("invio: documento sempre bloccato per venti secondi")
            Return False
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSessione.InviaModificheAsync: " & ex.Message)
            Return False
        End Try
    End Function

    ' Esegue una funzione mentre gli altri utenti non possono cambiare il documento tenuto qui.
    Public Function ConBlocco(Of T)(f As Func(Of T)) As T
        SyncLock _blocco
            Return f()
        End SyncLock
    End Function

    ' Fa entrare nel documento tenuto qui le modifiche già accolte dal server.
    Public Sub Conferma(pronte As WGEoModifichePronte)
        Try
            SyncLock _blocco
                For Each a As Action In pronte.Azioni
                    a()
                Next
            End SyncLock
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSessione.Conferma: " & ex.Message)
        End Try
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        Try
            _socket.Dispose()
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSessione.Dispose: " & ex.Message)
        End Try
    End Sub
End Class
