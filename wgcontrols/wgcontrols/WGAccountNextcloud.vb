Imports System.Collections.Generic
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

' Gli account di Nextcloud di WinGabriel: l'elenco (con quello in uso) serve a tutto quello che parla con Nextcloud, cioè la collaborazione sui
' documenti, la gestione file e la sincronizzazione. Le password sono cifrate con la cifratura di WinGabriel; l'accesso si fa dal browser
' (Login Flow di Nextcloud), quindi la password vera dell'utente non passa mai dal programma.
Public NotInheritable Class WGAccountNextcloud

    Private Shared ReadOnly log As New Logger()
    Private Const ChiaveIndirizzo As String = "collab_nc_indirizzo"
    Private Const ChiaveUtente As String = "collab_nc_utente"
    Private Const ChiavePassword As String = "collab_nc_password"
    Private Const ChiaveElenco As String = "collab_account_elenco"
    Private Const ChiaveAttivo As String = "collab_account_attivo"

    Private Sub New()
    End Sub

    ''' <summary>Un account salvato: indirizzo, nome utente e password (cifrata).</summary>
    Public NotInheritable Class AccountNc
        Public Property Indirizzo As String = ""
        Public Property Utente As String = ""
        Friend Property Password As String = ""
        Public ReadOnly Property Chiave As String
            Get
                Return Utente & "|" & Indirizzo.TrimEnd("/"c).ToLowerInvariant()
            End Get
        End Property
        Public ReadOnly Property Descrizione As String
            Get
                Return Utente & " su " & Indirizzo.TrimEnd("/"c)
            End Get
        End Property
    End Class

    ''' <summary>Riceve gli avvisi (l'accesso è in corso in un altro thread): la imposta il programma principale; senza, si usa il centro notifiche della collaborazione.</summary>
    Public Shared Sub Avvisa(testo As String)
        Try
            Dim azione As Action(Of String) = WGWord.PubblicaNovitaCollaborazione
            If azione IsNot Nothing Then azione(testo)
        Catch ex As Exception
            log.ScriviLog("WGAccountNextcloud.Avvisa: " & ex.Message)
        End Try
    End Sub

    Private Shared Sub Messaggio(testo As String)
        Try
            Dim m As New WGMessaggi()
            m.messaggio(testo)
            m.ShowDialog()
        Catch ex As Exception
            log.ScriviLog("WGAccountNextcloud.Messaggio: " & ex.Message)
        End Try
    End Sub

    ' ---------- Dati ----------

    ''' <summary>L'elenco degli account. Chi aveva già un account (le vecchie impostazioni, uno solo) lo ritrova nell'elenco.</summary>
    Public Shared Function Tutti() As List(Of AccountNc)
        Dim elenco As New List(Of AccountNc)
        Try
            Dim testo As String = LeggiValoreConfigurazione(ChiaveElenco)
            If Not String.IsNullOrWhiteSpace(testo) Then
                For Each x As JToken In JArray.Parse(testo)
                    Dim a As New AccountNc()
                    a.Indirizzo = CStr(x("i"))
                    a.Utente = CStr(x("u"))
                    a.Password = CStr(x("p"))
                    If a.Indirizzo <> "" AndAlso a.Utente <> "" AndAlso a.Password <> "" Then elenco.Add(a)
                Next
                Return elenco
            End If
            Dim indirizzo As String = LeggiValoreConfigurazione(ChiaveIndirizzo)
            Dim utente As String = LeggiValoreConfigurazione(ChiaveUtente)
            Dim cifrata As String = LeggiValoreConfigurazione(ChiavePassword)
            If Not String.IsNullOrWhiteSpace(indirizzo) AndAlso Not String.IsNullOrWhiteSpace(utente) AndAlso Not String.IsNullOrWhiteSpace(cifrata) Then
                elenco.Add(New AccountNc() With {.Indirizzo = indirizzo, .Utente = utente, .Password = cifrata})
                Salva(elenco)
                ScriviValoreConfigurazione(ChiaveAttivo, elenco(0).Chiave)
                ScriviValoreConfigurazione(ChiaveIndirizzo, "")
                ScriviValoreConfigurazione(ChiaveUtente, "")
                ScriviValoreConfigurazione(ChiavePassword, "")
            End If
        Catch ex As Exception
            log.ScriviLog("WGAccountNextcloud.Elenco: " & ex.Message)
        End Try
        Return elenco
    End Function

    Private Shared Sub Salva(elenco As List(Of AccountNc))
        Try
            Dim array As New JArray()
            For Each a As AccountNc In elenco
                array.Add(New JObject(New JProperty("i", a.Indirizzo), New JProperty("u", a.Utente), New JProperty("p", a.Password)))
            Next
            ScriviValoreConfigurazione(ChiaveElenco, If(elenco.Count = 0, "", array.ToString(Formatting.None)))
        Catch ex As Exception
            log.ScriviLog("WGAccountNextcloud.Salva: " & ex.Message)
        End Try
    End Sub

    ''' <summary>L'account in uso: quello scelto, altrimenti il primo. Nullo se non ce ne sono.</summary>
    ''' <summary>La password (di applicazione) dell'account in chiaro, per darla ai servizi che parlano con Nextcloud (agenda e rubrica).</summary>
    Public Shared Function PasswordInChiaro(account As AccountNc) As String
        Try
            If account Is Nothing OrElse String.IsNullOrEmpty(account.Password) Then Return ""
            Return WGDb.WGCifraturaNativa.RivelaTesto("chiavi-api", account.Password)
        Catch ex As Exception
            log.ScriviLog("WGAccountNextcloud.PasswordInChiaro: " & ex.Message)
            Return ""
        End Try
    End Function

    Public Shared Function InUso() As AccountNc
        Try
            Dim elenco As List(Of AccountNc) = WGAccountNextcloud.Tutti()
            If elenco.Count = 0 Then Return Nothing
            Dim scelto As String = LeggiValoreConfigurazione(ChiaveAttivo)
            Return If(elenco.FirstOrDefault(Function(x) x.Chiave = scelto), elenco(0))
        Catch ex As Exception
            log.ScriviLog("WGAccountNextcloud.InUso: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>L'accesso a Nextcloud per l'account indicato (o per quello in uso). Nullo se non c'è o la password non si apre.</summary>
    Public Shared Function Dav(Optional account As AccountNc = Nothing) As WGNextcloudDav
        Try
            Dim a As AccountNc = If(account, InUso())
            If a Is Nothing Then Return Nothing
            Dim password As String = WGDb.WGCifraturaNativa.RivelaTesto("chiavi-api", a.Password)
            If String.IsNullOrEmpty(password) Then Return Nothing
            Return New WGNextcloudDav(a.Indirizzo, a.Utente, password)
        Catch ex As Exception
            log.ScriviLog("WGAccountNextcloud.Dav: " & ex.Message)
            Return Nothing
        End Try
    End Function

    Public Shared Sub Aggiungi(indirizzo As String, utente As String, password As String)
        Try
            Dim elenco As List(Of AccountNc) = WGAccountNextcloud.Tutti()
            Dim nuovo As New AccountNc() With {.Indirizzo = indirizzo, .Utente = utente, .Password = WGDb.WGCifraturaNativa.ProteggiTesto("chiavi-api", password)}
            Dim esistente As AccountNc = elenco.FirstOrDefault(Function(x) x.Chiave = nuovo.Chiave)
            If esistente IsNot Nothing Then elenco.Remove(esistente)
            elenco.Add(nuovo)
            Salva(elenco)
            ScriviValoreConfigurazione(ChiaveAttivo, nuovo.Chiave)
        Catch ex As Exception
            log.ScriviLog("WGAccountNextcloud.Aggiungi: " & ex.Message)
        End Try
    End Sub

    Public Shared Sub Togli(chiave As String)
        Try
            Dim elenco As List(Of AccountNc) = WGAccountNextcloud.Tutti()
            Dim da As AccountNc = elenco.FirstOrDefault(Function(x) x.Chiave = chiave)
            If da IsNot Nothing Then elenco.Remove(da)
            Salva(elenco)
            If LeggiValoreConfigurazione(ChiaveAttivo) = chiave Then ScriviValoreConfigurazione(ChiaveAttivo, "")
        Catch ex As Exception
            log.ScriviLog("WGAccountNextcloud.Togli: " & ex.Message)
        End Try
    End Sub

    Public Shared Sub MettiInUso(chiave As String)
        Try
            ScriviValoreConfigurazione(ChiaveAttivo, chiave)
        Catch ex As Exception
            log.ScriviLog("WGAccountNextcloud.MettiInUso: " & ex.Message)
        End Try
    End Sub

    ' ---------- Accesso da browser ----------

    ''' <summary>Chiede l'indirizzo di Nextcloud, apre il browser per l'accesso e salva l'account. L'esito arriva con un avviso; seFatto riceve l'accesso se riesce.</summary>
    Public Shared Sub AggiungiDaBrowser(Optional seFatto As Action(Of WGNextcloudDav) = Nothing)
        Try
            Dim attuale As AccountNc = InUso()
            AiutoRevisione.ChiediTesto("Indirizzo di Nextcloud", If(attuale IsNot Nothing, attuale.Indirizzo, ""),
                Sub(indirizzo As String)
                    Try
                        If String.IsNullOrWhiteSpace(indirizzo) Then Return
                        ' Tutto l'accesso (richiesta al server, apertura del browser, attesa della conferma) va in un altro thread:
                        ' l'interfaccia resta libera per il browser, senza schermate d'attesa. L'esito arriva con un avviso.
                        Task.Run(Function() AccessoDaBrowserAsync(indirizzo, seFatto))
                    Catch exAccount As Exception
                        log.ScriviLog("WGAccountNextcloud.AggiungiDaBrowser: " & exAccount.Message)
                    End Try
                End Sub)
        Catch ex As Exception
            log.ScriviLog("WGAccountNextcloud.AggiungiDaBrowser: " & ex.Message)
        End Try
    End Sub

    Private Shared Async Function AccessoDaBrowserAsync(indirizzo As String, seFatto As Action(Of WGNextcloudDav)) As Task
        Dim urlAccesso As String = ""
        Try
            ' In modalità scuola internet può essere chiuso: il server dell'account che si sta aggiungendo si apre per il tempo dell'accesso.
            WGScuolaRete.ApriPerAccesso(indirizzo, TimeSpan.FromMinutes(20))
            Dim accesso As WGNextcloudDav.AccessoBrowser = Await WGNextcloudDav.AvviaAccessoBrowserAsync(indirizzo, CancellationToken.None).ConfigureAwait(False)
            If accesso Is Nothing Then
                WGScuolaRete.ChiudiAccesso(indirizzo)
                Avvisa("Nextcloud non è raggiungibile o non consente l'accesso dal programma.")
                Return
            End If
            urlAccesso = accesso.UrlAccesso
            WGScuolaRete.ApriPerAccesso(urlAccesso, TimeSpan.FromMinutes(20))
            If Not WGImpostazioniComuni.ApriNelBrowserWinGabriel(accesso.UrlAccesso) Then
                Avvisa("Non è stato possibile aprire il browser di WinGabriel.")
                Return
            End If
            ' L'utente entra nella pagina di Nextcloud con la sua password e la verifica in due passaggi e conferma l'accesso.
            Dim scadenza As New CancellationTokenSource(TimeSpan.FromMinutes(18))
            Dim cred As WGNextcloudDav.CredenzialiBrowser = Await WGNextcloudDav.AttendiAccessoBrowserAsync(accesso, scadenza.Token).ConfigureAwait(False)
            WGScuolaRete.ChiudiAccesso(urlAccesso)
            WGScuolaRete.ChiudiAccesso(indirizzo)
            If cred Is Nothing Then
                Avvisa("Accesso a Nextcloud non completato.")
                Return
            End If
            Aggiungi(cred.Indirizzo, cred.Utente, cred.Password)
            Avvisa("Account Nextcloud salvato: " & cred.Utente & ".")
            If seFatto IsNot Nothing Then seFatto(Dav())
        Catch ex As Exception
            log.ScriviLog("WGAccountNextcloud.AccessoDaBrowserAsync: " & ex.Message & Environment.NewLine & ex.StackTrace)
            WGScuolaRete.ChiudiAccesso(urlAccesso)
            WGScuolaRete.ChiudiAccesso(indirizzo)
            Avvisa("Non è stato possibile salvare l'account.")
        End Try
    End Function

    ' ---------- Gestione (elenco, uso, rimozione) ----------

    ''' <summary>L'elenco degli account come lista: Invio su un account apre le sue voci; "Aggiungi un account" sta nel menu delle opzioni.</summary>
    Public Shared Sub MostraGestione()
        Try
            Dim elenco As List(Of AccountNc) = WGAccountNextcloud.Tutti()
            If elenco.Count = 0 Then
                AggiungiDaBrowser()
                Return
            End If
            Dim inUso As AccountNc = WGAccountNextcloud.InUso()
            Dim lista As New WGMenuLista()
            lista.impostaTitolo("Account di Nextcloud")
            For Each a As AccountNc In elenco
                lista.aggiungiElemento(a.Descrizione & If(inUso IsNot Nothing AndAlso a.Chiave = inUso.Chiave, " (in uso)", ""), a.Chiave)
            Next
            AddHandler lista.ElementoSelezionato, Sub(id As String)
                                                      Try
                                                          Dim scelto As AccountNc = elenco.FirstOrDefault(Function(x) x.Chiave = id)
                                                          If scelto IsNot Nothing Then MostraVociAccount(scelto)
                                                      Catch exScelta As Exception
                                                          log.ScriviLog("WGAccountNextcloud.MostraGestione scelta: " & exScelta.Message)
                                                      End Try
                                                  End Sub
            lista.aggiungiOpzione("Aggiungi un account", Sub(s As Object, e As EventArgs) AggiungiDaBrowser())
            AddHandler lista.escPremuto, Sub(s As Object, e As EventArgs)
                                             Try
                                                 lista.abbandona()
                                             Catch exEsc As Exception
                                                 log.ScriviLog("WGAccountNextcloud.MostraGestione esc: " & exEsc.Message)
                                             End Try
                                         End Sub
            lista.avvia(True)
        Catch ex As Exception
            log.ScriviLog("WGAccountNextcloud.MostraGestione: " & ex.Message)
        End Try
    End Sub

    Private Shared Sub MostraVociAccount(account As AccountNc)
        Try
            Dim m As New WGMenu()
            m.aggiungi("Usa questo account", Sub(s As Object, e As EventArgs)
                                                 MettiInUso(account.Chiave)
                                                 Messaggio("Account in uso: " & account.Descrizione & ". Vale dal prossimo documento aperto in collaborazione e dalla prossima apertura della gestione file.")
                                             End Sub)
            m.aggiungi("Togli questo account", Sub(s As Object, e As EventArgs)
                                                   WGDomanda.Chiedi("Vuoi togliere l'account " & account.Descrizione & "?", Sub()
                                                                                                                         Togli(account.Chiave)
                                                                                                                         Messaggio("Account tolto: " & account.Descrizione & ". L'accesso resta valido su Nextcloud: si revoca dalle impostazioni di sicurezza del server.")
                                                                                                                     End Sub)
                                               End Sub)
            m.avvia(account.Descrizione, True)
        Catch ex As Exception
            log.ScriviLog("WGAccountNextcloud.MostraVociAccount: " & ex.Message)
        End Try
    End Sub

End Class
