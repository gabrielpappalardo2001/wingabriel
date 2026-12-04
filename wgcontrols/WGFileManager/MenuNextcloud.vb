Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports wgcontrols

' La gestione file di Nextcloud: i file, le condivisioni (ricevute e fatte) e il cestino dell'account in uso. Si può entrare nelle cartelle, aprire i
' file (si scaricano e si aprono come quelli locali), copiare, tagliare e incollare (anche file copiati dal computer), creare cartelle, rinominare,
' eliminare (vanno nel cestino di Nextcloud), scaricare sul computer, caricare dal computer e condividere con un altro utente.
Partial Public Class MenuNextcloud

    Private Const IdFile As String = "R:file"
    Private Const IdConMe As String = "R:conme"
    Private Const IdDaMe As String = "R:dame"
    Private Const IdCestino As String = "R:cestino"

    Private Enum Vista
        Radice
        Archivio
        ConMe
        DaMe
        Cestino
        Risultati
        Notifiche
        Attivita
    End Enum

    Private NotInheritable Class Posizione
        Public Property Vista As Vista
        Public Property Cartella As String = ""
        Public Property IdSelezionato As String = ""
    End Class

    Private ReadOnly _chiusura As Action
    Private ReadOnly _apriFileLocale As Action(Of String)
    Private ReadOnly _riproduciStreaming As Action(Of List(Of String), List(Of String), Boolean, Boolean)
    Private ReadOnly _lista As New WGMenuLista()
    Private ReadOnly _log As New Logger()
    Private _contesto As SynchronizationContext
    Private _dav As WGNextcloudDav
    Private _account As WGAccountNextcloud.AccountNc
    Private _vista As Vista = Vista.Radice
    Private _cartella As String = ""
    Private ReadOnly _cronologia As New List(Of Posizione)
    Private ReadOnly _elementi As New Dictionary(Of String, WGNextcloudDav.ElementoNc)
    Private ReadOnly _condivisioni As New Dictionary(Of String, WGNextcloudDav.CondivisioneNc)
    Private _processo As WGProcessoInCorso

    ' Gli appunti restano finché si cambia cartella (anche tra una visita e l'altra alla gestione file).
    Private Shared _appunti As New List(Of WGNextcloudDav.ElementoNc)
    Private Shared _appuntiTaglia As Boolean = False
    Private Shared _appuntiAccount As String = ""

    ''' <param name="chiusura">Cosa fare quando si esce da Nextcloud (di solito tornare alla scelta delle risorse).</param>
    ''' <param name="apriFileLocale">Apre un file del computer come fa la gestione file (editor, lettore, programma predefinito).</param>
    Private _chiaveAccount As String = ""

    Public Sub New(chiusura As Action, apriFileLocale As Action(Of String), Optional riproduciStreaming As Action(Of List(Of String), List(Of String), Boolean, Boolean) = Nothing)
        _chiusura = chiusura
        _apriFileLocale = apriFileLocale
        _riproduciStreaming = riproduciStreaming
    End Sub

    ' ---------- Avvio ----------

    ''' <summary>Apre l'account indicato (la sua chiave); senza, quello in uso.</summary>
    Public Sub Avvia(Optional chiaveAccount As String = "")
        Try
            _chiaveAccount = chiaveAccount
            _contesto = SynchronizationContext.Current
            _account = If(_chiaveAccount <> "", WGAccountNextcloud.Tutti().FirstOrDefault(Function(a) a.Chiave = _chiaveAccount), Nothing)
            If _account Is Nothing Then _account = WGAccountNextcloud.InUso()
            _dav = If(_account IsNot Nothing, WGAccountNextcloud.Dav(_account), Nothing)
            If _dav Is Nothing Then
                WGDomanda.Chiedi("Non c'è nessun account di Nextcloud. Vuoi aggiungerne uno?", Sub()
                                                                                                    WGAccountNextcloud.AggiungiDaBrowser()
                                                                                                    Uscita()
                                                                                                End Sub, Sub() Uscita())
                Return
            End If
            AddHandler _lista.ElementoSelezionato, AddressOf Selezionato
            AddHandler _lista.ElementiSelezionati, AddressOf PiuSelezionati
            AddHandler _lista.VoceCambiata, AddressOf VoceCambiataNc
            AddHandler _lista.escPremuto, AddressOf Indietro
            MostraRadice()
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.Avvia: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private Sub Uscita()
        Try
            Try
                _lista.abbandona()
            Catch
            End Try
            If _chiusura IsNot Nothing Then _chiusura()
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.Uscita: " & ex.Message)
        End Try
    End Sub

    Private Sub Messaggio(testo As String)
        Try
            Dim m As New WGMessaggi()
            m.Messaggio(testo)
            m.ShowDialog()
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.Messaggio: " & ex.Message)
        End Try
    End Sub

    Private Sub InizioAttesa(testo As String)
        Try
            FineAttesa()
            _processo = New WGProcessoInCorso()
            _processo.Avvia(testo)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.InizioAttesa: " & ex.Message)
        End Try
    End Sub

    Private Sub AggiornaAttesa(testo As String)
        Try
            If _processo IsNot Nothing Then _processo.AggiornaTesto(testo)
        Catch
        End Try
    End Sub

    Private Sub FineAttesa()
        Try
            If _processo IsNot Nothing Then _processo.Fine()
        Catch
        End Try
        _processo = Nothing
    End Sub

    Private Shared Function Dimensione(byteTotali As Long) As String
        If byteTotali < 1024 Then Return byteTotali.ToString() & " byte"
        If byteTotali < 1024L * 1024L Then Return (byteTotali / 1024.0).ToString("0.#") & " kilobyte"
        If byteTotali < 1024L * 1024L * 1024L Then Return (byteTotali / (1024.0 * 1024.0)).ToString("0.#") & " megabyte"
        Return (byteTotali / (1024.0 * 1024.0 * 1024.0)).ToString("0.##") & " gigabyte"
    End Function

    Private Shared Function Data(quando As DateTime) As String
        If quando = DateTime.MinValue Then Return ""
        Return quando.ToLocalTime().ToString("dd/MM/yyyy HH:mm")
    End Function

    Private Shared Function Unisci(cartella As String, nome As String) As String
        If String.IsNullOrEmpty(cartella) Then Return nome
        Return cartella.TrimEnd("/"c) & "/" & nome
    End Function

    Private Shared Function CartellaDi(percorso As String) As String
        Dim i As Integer = percorso.TrimEnd("/"c).LastIndexOf("/"c)
        Return If(i < 0, "", percorso.Substring(0, i))
    End Function

    ' ---------- Navigazione ----------

    Private Sub Memorizza()
        Dim p As New Posizione() With {.Vista = _vista, .Cartella = _cartella}
        Try
            p.IdSelezionato = _lista.ottieniElemento()
        Catch
        End Try
        _cronologia.Add(p)
    End Sub

    Private Sub Indietro(sender As Object, e As EventArgs)
        Try
            If _cronologia.Count = 0 Then
                If _vista = Vista.Radice Then
                    Uscita()
                Else
                    MostraRadice()
                End If
                Return
            End If
            Dim p As Posizione = _cronologia(_cronologia.Count - 1)
            _cronologia.RemoveAt(_cronologia.Count - 1)
            Vai(p.Vista, p.Cartella, p.IdSelezionato)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.Indietro: " & ex.Message)
        End Try
    End Sub

    Private Sub Vai(vista As Vista, cartella As String, Optional idDaEvidenziare As String = "")
        Select Case vista
            Case Vista.Radice
                MostraRadice()
            Case Vista.Archivio
                CaricaCartella(cartella, idDaEvidenziare)
            Case Vista.ConMe
                CaricaCondivisioni(True, idDaEvidenziare)
            Case Vista.DaMe
                CaricaCondivisioni(False, idDaEvidenziare)
            Case Vista.Cestino
                CaricaCestino(idDaEvidenziare)
            Case Vista.Risultati
                CaricaRisultati(cartella, idDaEvidenziare)
            Case Vista.Notifiche
                CaricaNotifiche()
            Case Vista.Attivita
                CaricaAttivita()
        End Select
    End Sub

    Private Sub Prepara(titolo As String)
        _lista.pulisci()
        _lista.opzioniPulisci()
        _lista.impostaTitolo(titolo)
        _lista.multiselezioneConsentita = False
        _lista.ciclono = False
        _lista.invioNonConsentito = False
    End Sub

    Private Sub MostraRadice()
        Try
            _vista = Vista.Radice
            _cartella = ""
            _cronologia.Clear()
            Prepara("Nextcloud, " & _account.Descrizione)
            _lista.aggiungiElemento("I miei file", IdFile)
            _lista.aggiungiElemento("Condivisi con me", IdConMe)
            _lista.aggiungiElemento("Condivisi da me", IdDaMe)
            _lista.aggiungiElemento("Preferiti", IdPreferiti)
            _lista.aggiungiElemento("Notifiche", IdNotifiche)
            _lista.aggiungiElemento("Attività", IdAttivita)
            _lista.aggiungiElemento("Cestino", IdCestino)
            _lista.aggiungiOpzione("Cerca", Sub(s As Object, e As EventArgs) Cerca())
            _lista.aggiungiOpzione("Informazioni sull'account", Sub(s As Object, e As EventArgs) InformazioniAccount())
            _lista.aggiungiOpzione("Cambia account", AddressOf CambiaAccount)
            _lista.aggiungiOpzione("Gestisci gli account", Sub(s As Object, e As EventArgs) WGAccountNextcloud.MostraGestione())
            _lista.avvia()
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.MostraRadice: " & ex.Message)
        End Try
    End Sub

    Private Sub CambiaAccount(sender As Object, e As EventArgs)
        Try
            Dim elenco As List(Of WGAccountNextcloud.AccountNc) = WGAccountNextcloud.Tutti()
            If elenco.Count <= 1 Then
                Messaggio("C'è un solo account. Se ne aggiungono altri da Gestisci gli account.")
                Return
            End If
            Dim m As New WGMenu()
            For Each a As WGAccountNextcloud.AccountNc In elenco
                Dim scelto As WGAccountNextcloud.AccountNc = a
                m.aggiungi(a.Descrizione, Sub(s As Object, ev As EventArgs)
                                              WGAccountNextcloud.MettiInUso(scelto.Chiave)
                                              _account = scelto
                                              _dav = WGAccountNextcloud.Dav(scelto)
                                              _appunti = New List(Of WGNextcloudDav.ElementoNc)()
                                              MostraRadice()
                                          End Sub)
            Next
            m.avvia("Cambia account", True)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.CambiaAccount: " & ex.Message)
        End Try
    End Sub

    ' Come nella gestione file: con più elementi scelti, se sono audio o video si riproducono insieme (con la scelta della modalità).
    Private Sub PiuSelezionati(ids As List(Of String))
        Try
            If _vista <> Vista.Archivio OrElse ids Is Nothing Then Return
            Dim scelti As New List(Of WGNextcloudDav.ElementoNc)
            For Each id As String In ids
                Dim el As WGNextcloudDav.ElementoNc = Nothing
                If _elementi.TryGetValue(id, el) AndAlso Not el.EraCartella AndAlso EMedia(el.Nome) Then scelti.Add(el)
            Next
            If scelti.Count = 0 Then
                Messaggio("Tra gli elementi scelti non ci sono file audio o video.")
                Return
            End If
            RiproduciInStreaming(scelti, True)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.PiuSelezionati: " & ex.Message)
        End Try
    End Sub

    Private Sub Selezionato(id As String)
        Try
            If String.IsNullOrEmpty(id) Then Return
            If _vista = Vista.Radice Then
                Memorizza()
                Select Case id
                    Case IdFile : CaricaCartella("", "", True)
                    Case IdConMe : CaricaCondivisioni(True, "", True)
                    Case IdDaMe : CaricaCondivisioni(False, "", True)
                    Case IdPreferiti : CaricaRisultati("preferiti", "", True)
                    Case IdNotifiche : CaricaNotifiche(True)
                    Case IdAttivita : CaricaAttivita(True)
                    Case IdCestino : CaricaCestino("", True)
                End Select
                Return
            End If
            If _vista = Vista.Archivio OrElse _vista = Vista.Risultati Then
                Dim el As WGNextcloudDav.ElementoNc = Nothing
                If Not _elementi.TryGetValue(id, el) Then Return
                If el.EraCartella Then
                    Memorizza()
                    CaricaCartella(el.Percorso, "", True)
                Else
                    ApriFile(el)
                End If
            ElseIf _vista = Vista.ConMe OrElse _vista = Vista.DaMe Then
                ' tra le condivisioni fatte, Invio apre la gestione (utenti, collegamenti, permessi); tra quelle ricevute apre il file o la cartella
                If _vista = Vista.DaMe Then
                    CondivisioneDaCondivisi()
                Else
                    ApriCondivisione()
                End If
            ElseIf _vista = Vista.Notifiche Then
                MenuNotifica(id)
            ElseIf _vista = Vista.Attivita Then
                Dim a As WGNextcloudDav.AttivitaNc = Nothing
                If _attivita.TryGetValue(id, a) Then Messaggio(Data(a.Quando) & ". " & a.Soggetto & If(a.Messaggio <> "", ". " & a.Messaggio, ""))
            ElseIf _vista = Vista.Cestino Then
                Dim el As WGNextcloudDav.ElementoNc = Nothing
                If Not _elementi.TryGetValue(id, el) Then Return
                MostraAzioniCestino(New List(Of WGNextcloudDav.ElementoNc) From {el})
            End If
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.Selezionato: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    ' ---------- I miei file ----------

    ' Se non c'è niente da mostrare (elenco vuoto o non leggibile) non si apre nessun elenco: solo un messaggio.
    Private Sub NienteDaMostrare(testo As String, ingresso As Boolean, vuoto As Boolean)
        If ingresso AndAlso _cronologia.Count > 0 Then _cronologia.RemoveAt(_cronologia.Count - 1)
        Messaggio(testo)
        If vuoto AndAlso Not ingresso Then Indietro(Nothing, Nothing)
    End Sub

    Private Async Sub CaricaCartella(percorso As String, Optional idDaEvidenziare As String = "", Optional ingresso As Boolean = False)
        Try
            InizioAttesa("Lettura della cartella in corso...")
            Dim elenco As List(Of WGNextcloudDav.ElementoNc) = Await _dav.ElencoDettagliatoAsync(percorso, CancellationToken.None)
            FineAttesa()
            If elenco Is Nothing Then
                NienteDaMostrare("Nextcloud non ha risposto: la cartella non si può leggere. Controllare la connessione a Internet.", ingresso, False)
                Return
            End If
            If elenco.Count = 0 Then
                NienteDaMostrare("La cartella è vuota.", ingresso, True)
                Return
            End If
            _vista = Vista.Archivio
            _cartella = percorso
            _elementi.Clear()
            Prepara("Nextcloud, " & If(percorso = "", "I miei file", percorso))
            _lista.multiselezioneConsentita = True
            Dim ordinati As List(Of WGNextcloudDav.ElementoNc) = elenco.OrderByDescending(Function(x) x.EraCartella).ThenBy(Function(x) x.Nome, StringComparer.CurrentCultureIgnoreCase).ToList()
            If ordinati.Count = 0 Then
                _lista.aggiungiElemento("La cartella è vuota", "")
            End If
            For Each el As WGNextcloudDav.ElementoNc In ordinati
                Dim id As String = If(el.EraCartella, "d:", "f:") & el.Percorso
                _elementi(id) = el
                Dim testo As String = el.Nome & If(el.EraCartella, ", cartella", ", " & Dimensione(el.Dimensione) & If(el.Modificato <> DateTime.MinValue, ", " & Data(el.Modificato), ""))
                _lista.aggiungiElemento(testo, id)
            Next
            OpzioniArchivio()
            _lista.avvia()
            If idDaEvidenziare <> "" Then
                Try
                    _lista.posiziona(idDaEvidenziare)
                Catch
                End Try
            End If
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuNextcloud.CaricaCartella: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private _etichettaCondividi As String = "Condividi"

    ' "Condividi" per un elemento non condiviso, "Gestisci la condivisione" per uno già condiviso: la voce cambia da sola spostandosi sugli elementi.
    Private Sub VoceCambiataNc(sender As Object, e As VoceCambiataEventArgs)
        Try
            If _vista <> Vista.Archivio AndAlso _vista <> Vista.Risultati Then Return
            Dim el As WGNextcloudDav.ElementoNc = Nothing
            If e Is Nothing OrElse e.IdVoce Is Nothing OrElse Not _elementi.TryGetValue(e.IdVoce, el) Then Return
            AggiornaVocePreferito(el)
            Dim voluta As String = If(el.Condiviso, "Gestisci la condivisione", "Condividi")
            If voluta = _etichettaCondividi Then Return
            _lista.sostituisciOpzione(_etichettaCondividi, voluta, Sub(s As Object, ev As EventArgs) Condividi())
            _etichettaCondividi = voluta
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.VoceCambiataNc: " & ex.Message)
        End Try
    End Sub

    Private Sub OpzioniArchivio()
        _etichettaCondividi = "Condividi"
        _etichettaPreferito = "Aggiungi ai preferiti"
        _lista.aggiungiOpzione("Copia", Sub(s As Object, e As EventArgs) PreparaAppunti(False))
        _lista.aggiungiOpzione("Taglia", Sub(s As Object, e As EventArgs) PreparaAppunti(True))
        _lista.aggiungiOpzione("Incolla", Sub(s As Object, e As EventArgs) Incolla())
        _lista.aggiungiOpzione("Incolla nella cartella selezionata", Sub(s As Object, e As EventArgs) IncollaNellaSelezionata())
        _lista.aggiungiOpzione("Nuova cartella", Sub(s As Object, e As EventArgs) NuovaCartella())
        _lista.aggiungiOpzione("Rinomina", Sub(s As Object, e As EventArgs) Rinomina())
        _lista.aggiungiOpzione("Elimina", Sub(s As Object, e As EventArgs) Elimina())
        _lista.aggiungiOpzione("Scarica nel computer", Sub(s As Object, e As EventArgs) ScaricaNelComputer())
        _lista.aggiungiOpzione("Carica dal computer", Sub(s As Object, e As EventArgs) CaricaDalComputer())
        _lista.aggiungiOpzione("Condividi", Sub(s As Object, e As EventArgs) Condividi())
        _lista.aggiungiOpzione("Aggiungi ai preferiti", Sub(s As Object, e As EventArgs) PreferitoAttivaDisattiva())
        _lista.aggiungiOpzione("Versioni", Sub(s As Object, e As EventArgs) Versioni())
        _lista.aggiungiOpzione("Cerca", Sub(s As Object, e As EventArgs) Cerca())
        _lista.aggiungiOpzione("Proprietà", Sub(s As Object, e As EventArgs) Proprieta())
        _lista.aggiungiOpzione("Aggiorna", Sub(s As Object, e As EventArgs) CaricaCartella(_cartella, ""))
    End Sub

    ' Gli elementi scelti: quelli selezionati, altrimenti quello su cui ci si trova.
    Private Function ElementiScelti() As List(Of WGNextcloudDav.ElementoNc)
        Dim risultato As New List(Of WGNextcloudDav.ElementoNc)
        Try
            Dim ids As List(Of String) = _lista.ottieniElementi()
            If ids Is Nothing OrElse ids.Count = 0 Then
                ids = New List(Of String) From {_lista.ottieniElemento()}
            End If
            For Each id As String In ids
                Dim el As WGNextcloudDav.ElementoNc = Nothing
                If id IsNot Nothing AndAlso _elementi.TryGetValue(id, el) Then risultato.Add(el)
            Next
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.Scelti: " & ex.Message)
        End Try
        Return risultato
    End Function

    Private Shared ReadOnly EstensioniAudio() As String = {".mp3", ".wav", ".flac", ".ogg", ".m4a", ".aac", ".wma", ".opus"}
    Private Shared ReadOnly EstensioniVideo() As String = {".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".flv"}

    Private Shared Function EMedia(nome As String) As Boolean
        Dim e As String = Path.GetExtension(nome).ToLowerInvariant()
        Return EstensioniAudio.Contains(e) OrElse EstensioniVideo.Contains(e)
    End Function

    ' I file audio e video si ascoltano e si guardano in streaming, senza scaricarli; gli altri si scaricano e si aprono.
    Private Sub ApriFile(el As WGNextcloudDav.ElementoNc)
        Try
            If EMedia(el.Nome) AndAlso _riproduciStreaming IsNot Nothing Then
                RiproduciInStreaming(New List(Of WGNextcloudDav.ElementoNc) From {el}, False)
                Return
            End If
            Dim cartella As String = Path.Combine(Path.GetTempPath(), "WinGabriel_Nextcloud_Temp", If(el.IdFile > 0, el.IdFile.ToString(), Math.Abs(el.Percorso.GetHashCode()).ToString()))
            Dim locale As String = Path.Combine(cartella, el.Nome)
            ScaricaEApri(el, locale)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.ApriFile: " & ex.Message)
        End Try
    End Sub

    Private Sub RiproduciInStreaming(elementi As List(Of WGNextcloudDav.ElementoNc), forzaScelta As Boolean)
        Try
            Dim indirizzi As New List(Of String)
            Dim nomi As New List(Of String)
            Dim conVideo As Boolean = False
            For Each el As WGNextcloudDav.ElementoNc In elementi
                If el.EraCartella OrElse Not EMedia(el.Nome) Then Continue For
                Dim url As String = WGStreamingNextcloud.Indirizzo(_dav, el.Percorso)
                If url = "" Then Continue For
                indirizzi.Add(url)
                nomi.Add(el.Nome)
                If EstensioniVideo.Contains(Path.GetExtension(el.Nome).ToLowerInvariant()) Then conVideo = True
            Next
            If indirizzi.Count = 0 Then
                Messaggio("Tra gli elementi scelti non ci sono file audio o video.")
                Return
            End If
            _riproduciStreaming(indirizzi, nomi, conVideo, forzaScelta)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.RiproduciInStreaming: " & ex.Message)
        End Try
    End Sub

    Private Async Sub ScaricaEApri(el As WGNextcloudDav.ElementoNc, locale As String)
        Try
            InizioAttesa("Apertura di """ & el.Nome & """ in corso...")
            Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.ScaricaSuFileAsync(el.Percorso, locale, CancellationToken.None)
            FineAttesa()
            If Not esito.Riuscito Then
                Messaggio("Il file non si è aperto" & If(esito.Stato > 0, " (Nextcloud ha risposto " & esito.Stato.ToString() & ").", ": Nextcloud non risponde."))
                Return
            End If
            ' i salvataggi fatti nell'editor (o in Word) tornano su Nextcloud
            ModificheNextcloud.Segui(_dav, el.Percorso, locale, esito.Etag)
            If _apriFileLocale IsNot Nothing Then _apriFileLocale(locale)
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuNextcloud.ScaricaEApri: " & ex.Message)
        End Try
    End Sub

    ' ---------- Appunti, copia, taglia, incolla ----------

    Private Sub PreparaAppunti(taglia As Boolean)
        Try
            Dim scelti As List(Of WGNextcloudDav.ElementoNc) = ElementiScelti()
            If scelti.Count = 0 Then
                Messaggio("Prima si scelgono uno o più elementi.")
                Return
            End If
            _appunti = scelti
            _appuntiTaglia = taglia
            _appuntiAccount = _account.Chiave
            Messaggio(If(taglia, "Tagliato: ", "Copiato: ") & If(scelti.Count = 1, scelti(0).Nome, scelti.Count.ToString() & " elementi") & ". Si incolla in un'altra cartella di Nextcloud.")
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.PreparaAppunti: " & ex.Message)
        End Try
    End Sub

    ' Un nome che nella cartella non c'è ancora: "nome", poi "nome (copia)", "nome (copia 2)"...
    Private Shared Function NomeLibero(nome As String, usati As HashSet(Of String)) As String
        If Not usati.Contains(nome) Then Return nome
        Dim est As String = Path.GetExtension(nome)
        Dim senza As String = Path.GetFileNameWithoutExtension(nome)
        Dim candidato As String = senza & " (copia)" & est
        Dim n As Integer = 2
        While usati.Contains(candidato)
            candidato = senza & " (copia " & n.ToString() & ")" & est
            n += 1
        End While
        Return candidato
    End Function

    ' La copia, lo spostamento, il caricamento e lo scaricamento vanno avanti nel centro di controllo, in sottofondo.
    Private Sub IncollaNellaSelezionata()
        Try
            Dim scelti As List(Of WGNextcloudDav.ElementoNc) = ElementiScelti()
            If scelti.Count <> 1 OrElse Not scelti(0).EraCartella Then
                Messaggio("Prima si sceglie la cartella in cui incollare.")
                Return
            End If
            Incolla(scelti(0).Percorso)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.IncollaNellaSelezionata: " & ex.Message)
        End Try
    End Sub

    Private Async Sub Incolla(Optional cartellaDestinazione As String = Nothing)
        Try
            Dim dav As WGNextcloudDav = _dav
            Dim cartella As String = If(cartellaDestinazione, _cartella)
            Dim presenti As List(Of WGNextcloudDav.ElementoNc) = Await dav.ElencoDettagliatoAsync(cartella, CancellationToken.None)
            If presenti Is Nothing Then
                Messaggio("Nextcloud non ha risposto: non si può incollare adesso.")
                Return
            End If
            Dim usati As New HashSet(Of String)(presenti.Select(Function(x) x.Nome), StringComparer.CurrentCultureIgnoreCase)
            If _appunti.Count > 0 AndAlso _appuntiAccount = _account.Chiave Then
                Dim elementi As List(Of WGNextcloudDav.ElementoNc) = _appunti.ToList()
                Dim taglia As Boolean = _appuntiTaglia
                If taglia Then _appunti = New List(Of WGNextcloudDav.ElementoNc)()
                WGCentroDiControllo.GetInstance().AggiungiLavoroCloud(If(taglia, "Spostamento", "Copia") & " su Nextcloud",
                    Function(op As OperazioneCloud) EseguiCopia(dav, elementi, taglia, cartella, usati, op),
                    If(taglia, "Spostamento", "Copia") & " su Nextcloud terminato.", Nothing)
            ElseIf Clipboard.ContainsFileDropList() Then
                Dim origini As New List(Of String)
                For Each p As String In Clipboard.GetFileDropList()
                    origini.Add(p)
                Next
                WGCentroDiControllo.GetInstance().AggiungiLavoroCloud("Caricamento su Nextcloud",
                    Function(op As OperazioneCloud) EseguiCarico(dav, origini, cartella, usati, op),
                    "Caricamento su Nextcloud terminato.", Nothing)
            Else
                Messaggio("Non c'è niente da incollare.")
            End If
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.Incolla: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private Function EseguiCopia(dav As WGNextcloudDav, elementi As List(Of WGNextcloudDav.ElementoNc), taglia As Boolean, cartella As String, usati As HashSet(Of String), op As OperazioneCloud) As String
        Dim errori As Integer = 0
        For i As Integer = 0 To elementi.Count - 1
            op.ControllaPausa()
            Dim el As WGNextcloudDav.ElementoNc = elementi(i)
            If taglia AndAlso CartellaDi(el.Percorso) = cartella Then Continue For
            op.Imposta(CInt(i * 100 / elementi.Count), el.Nome)
            If el.EraCartella AndAlso (String.Equals(cartella, el.Percorso, StringComparison.OrdinalIgnoreCase) OrElse cartella.StartsWith(el.Percorso & "/", StringComparison.OrdinalIgnoreCase)) Then
                errori += 1
                Continue For
            End If
            Dim nome As String = NomeLibero(el.Nome, usati)
            usati.Add(nome)
            Dim esito As WGNextcloudDav.RisultatoDav = If(taglia,
                dav.SpostaAsync(el.Percorso, Unisci(cartella, nome), op.Token).GetAwaiter().GetResult(),
                dav.CopiaAsync(el.Percorso, Unisci(cartella, nome), op.Token).GetAwaiter().GetResult())
            If Not esito.Riuscito Then errori += 1
        Next
        Return If(errori = 0, "", errori.ToString() & If(errori = 1, " elemento non si è potuto incollare.", " elementi non si sono potuti incollare."))
    End Function

    Private Function EseguiCarico(dav As WGNextcloudDav, origini As List(Of String), cartella As String, usati As HashSet(Of String), op As OperazioneCloud) As String
        Dim errori As Integer = 0
        For i As Integer = 0 To origini.Count - 1
            op.ControllaPausa()
            Dim nome As String = NomeLibero(Path.GetFileName(origini(i).TrimEnd("\"c)), usati)
            usati.Add(nome)
            op.Imposta(CInt(i * 100 / origini.Count), nome)
            errori += CaricaUno(dav, origini(i), Unisci(cartella, nome), op)
        Next
        Return If(errori = 0, "", errori.ToString() & If(errori = 1, " file non si è caricato.", " file non si sono caricati."))
    End Function

    ' Carica un file o una cartella (con tutto il suo contenuto); restituisce quanti file non sono arrivati.
    Private Function CaricaUno(dav As WGNextcloudDav, origine As String, destinazioneNc As String, op As OperazioneCloud) As Integer
        op.ControllaPausa()
        If File.Exists(origine) Then
            Dim esito As WGNextcloudDav.RisultatoDav = dav.CaricaDaFileAsync(origine, destinazioneNc, op.Token).GetAwaiter().GetResult()
            Return If(esito.Riuscito, 0, 1)
        ElseIf Directory.Exists(origine) Then
            Dim esitoCartella As WGNextcloudDav.RisultatoDav = dav.CreaCartellaAsync(destinazioneNc, op.Token).GetAwaiter().GetResult()
            If Not esitoCartella.Riuscito Then Return 1
            Dim errori As Integer = 0
            For Each figlio As String In Directory.GetFileSystemEntries(origine)
                errori += CaricaUno(dav, figlio, Unisci(destinazioneNc, Path.GetFileName(figlio)), op)
            Next
            Return errori
        End If
        Return 0
    End Function

    ' ---------- Cartelle, nomi, eliminazione ----------

    Private Sub NuovaCartella()
        Try
            AiutoRevisione.ChiediTesto("Nome della nuova cartella", "", Async Sub(nome As String)
                                                                              Try
                                                                                  If String.IsNullOrWhiteSpace(nome) Then Return
                                                                                  InizioAttesa("Creazione della cartella in corso...")
                                                                                  Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.CreaCartellaAsync(Unisci(_cartella, nome.Trim()), CancellationToken.None)
                                                                                  FineAttesa()
                                                                                  If esito.Riuscito Then
                                                                                      CaricaCartella(_cartella, "d:" & Unisci(_cartella, nome.Trim()))
                                                                                  Else
                                                                                      Messaggio("La cartella non si è creata" & If(esito.Stato > 0, " (Nextcloud ha risposto " & esito.Stato.ToString() & ").", ": Nextcloud non risponde."))
                                                                                  End If
                                                                              Catch exNuova As Exception
                                                                                  FineAttesa()
                                                                                  _log.ScriviLog("MenuNextcloud.NuovaCartella: " & exNuova.Message)
                                                                              End Try
                                                                          End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.NuovaCartella: " & ex.Message)
        End Try
    End Sub

    Private Sub Rinomina()
        Try
            Dim scelti As List(Of WGNextcloudDav.ElementoNc) = ElementiScelti()
            If scelti.Count <> 1 Then
                Messaggio("Si rinomina un elemento alla volta: se ne sceglie uno solo.")
                Return
            End If
            Dim el As WGNextcloudDav.ElementoNc = scelti(0)
            AiutoRevisione.ChiediTesto("Nuovo nome di " & el.Nome, el.Nome, Async Sub(nome As String)
                                                                                 Try
                                                                                     If String.IsNullOrWhiteSpace(nome) OrElse nome.Trim() = el.Nome Then Return
                                                                                     InizioAttesa("Cambio del nome in corso...")
                                                                                     Dim nuovoPercorso As String = Unisci(CartellaDi(el.Percorso), nome.Trim())
                                                                                     Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.SpostaAsync(el.Percorso, nuovoPercorso, CancellationToken.None)
                                                                                     FineAttesa()
                                                                                     If esito.Riuscito Then
                                                                                         CaricaCartella(_cartella, If(el.EraCartella, "d:", "f:") & nuovoPercorso)
                                                                                     Else
                                                                                         Messaggio(If(esito.Stato = 412, "Esiste già un elemento con questo nome.", "Il nome non è cambiato" & If(esito.Stato > 0, " (Nextcloud ha risposto " & esito.Stato.ToString() & ").", ": Nextcloud non risponde.")))
                                                                                     End If
                                                                                 Catch exNome As Exception
                                                                                     FineAttesa()
                                                                                     _log.ScriviLog("MenuNextcloud.Rinomina: " & exNome.Message)
                                                                                 End Try
                                                                             End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.Rinomina: " & ex.Message)
        End Try
    End Sub

    Private Sub Elimina()
        Try
            Dim scelti As List(Of WGNextcloudDav.ElementoNc) = ElementiScelti()
            If scelti.Count = 0 Then
                Messaggio("Prima si scelgono uno o più elementi.")
                Return
            End If
            WGDomanda.Chiedi("Vuoi eliminare " & If(scelti.Count = 1, scelti(0).Nome, scelti.Count.ToString() & " elementi") & "? Vanno nel cestino di Nextcloud.", Sub() EseguiElimina(scelti))
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.Elimina: " & ex.Message)
        End Try
    End Sub

    ' Eliminare, eliminare per sempre e svuotare il cestino vanno avanti nel centro di controllo. Alla fine gli elementi eliminati spariscono dall'elenco, se è ancora quello.
    Private Sub EseguiElimina(scelti As List(Of WGNextcloudDav.ElementoNc))
        Try
            Dim dav As WGNextcloudDav = _dav
            Dim riusciti As New List(Of String)
            WGCentroDiControllo.GetInstance().AggiungiLavoroCloud("Eliminazione da Nextcloud",
                Function(op As OperazioneCloud) EliminaElementi(dav, scelti, riusciti, op),
                "Eliminazione da Nextcloud terminata.", Sub(esito As String) TogliDallaLista(riusciti))
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.EseguiElimina: " & ex.Message)
        End Try
    End Sub

    ' Un file condiviso con noi non si elimina davvero: se Nextcloud non lo permette si toglie la condivisione, e il file sparisce dalla nostra cartella.
    Private Function EliminaElementi(dav As WGNextcloudDav, scelti As List(Of WGNextcloudDav.ElementoNc), riusciti As List(Of String), op As OperazioneCloud) As String
        Dim ricevute As List(Of WGNextcloudDav.CondivisioneNc) = Nothing
        Dim problemi As New List(Of String)
        For i As Integer = 0 To scelti.Count - 1
            op.ControllaPausa()
            Dim el As WGNextcloudDav.ElementoNc = scelti(i)
            op.Imposta(CInt(i * 100 / scelti.Count), el.Nome)
            Dim id As String = If(el.EraCartella, "d:", "f:") & el.Percorso
            Dim esito As WGNextcloudDav.RisultatoDav = dav.EliminaAsync(el.Percorso, op.Token).GetAwaiter().GetResult()
            If esito.Riuscito OrElse esito.Stato = 404 Then
                riusciti.Add(id)
                Continue For
            End If
            If ricevute Is Nothing Then ricevute = dav.CondivisioniRicevuteAsync(op.Token).GetAwaiter().GetResult()
            Dim condivisione As WGNextcloudDav.CondivisioneNc = If(ricevute Is Nothing, Nothing, ricevute.FirstOrDefault(Function(x) String.Equals(x.Percorso, el.Percorso, StringComparison.OrdinalIgnoreCase)))
            If condivisione IsNot Nothing Then
                Dim tolta As WGNextcloudDav.RisultatoDav = dav.TogliCondivisioneAsync(condivisione.Id, op.Token).GetAwaiter().GetResult()
                If tolta.Riuscito Then
                    riusciti.Add(id)
                Else
                    problemi.Add(el.Nome & ": la condivisione non si è potuta togliere (Nextcloud ha risposto " & tolta.Stato.ToString() & ")")
                End If
            Else
                problemi.Add(el.Nome & ": Nextcloud ha risposto " & esito.Stato.ToString() & If(esito.Stato = 403, ", cioè il proprietario non permette di eliminarlo", ""))
            End If
        Next
        Return String.Join("; ", problemi)
    End Function

    Private Sub TogliDallaLista(ids As List(Of String))
        Try
            If _lista.Chiusa Then Return
            For Each id As String In ids
                If _elementi.ContainsKey(id) Then
                    _elementi.Remove(id)
                    _lista.RimuoviElemento(id)
                End If
            Next
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.TogliDallaLista: " & ex.Message)
        End Try
    End Sub

    Private Sub Proprieta()
        Try
            Dim scelti As List(Of WGNextcloudDav.ElementoNc) = ElementiScelti()
            If scelti.Count = 0 Then Return
            If scelti.Count > 1 Then
                Messaggio(scelti.Count.ToString() & " elementi scelti, per " & Dimensione(scelti.Where(Function(x) Not x.EraCartella).Sum(Function(x) x.Dimensione)) & " in tutto (le cartelle non contano).")
                Return
            End If
            Dim el As WGNextcloudDav.ElementoNc = scelti(0)
            Messaggio(el.Nome & ". " & If(el.EraCartella, "Cartella", "File di " & Dimensione(el.Dimensione)) & ". Modificato il " & Data(el.Modificato) & ". Percorso: " & el.Percorso & ". Numero del file su Nextcloud: " & el.IdFile.ToString() & ".")
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.Proprieta: " & ex.Message)
        End Try
    End Sub

    ' Condivisione: utenti, collegamenti e permessi, per il file o la cartella scelti.
    Private Sub Condividi()
        Try
            Dim scelti As List(Of WGNextcloudDav.ElementoNc) = ElementiScelti()
            If scelti.Count <> 1 Then
                Messaggio("Si gestisce la condivisione di un elemento alla volta: se ne sceglie uno solo.")
                Return
            End If
            Dim el As WGNextcloudDav.ElementoNc = scelti(0)
            Dim menu As New MenuCondivisione(_dav, el.Percorso, el.Nome, el.EraCartella)
            menu.Avvia()
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.Condividi: " & ex.Message)
        End Try
    End Sub

    Private Sub ApriCondivisione()
        Try
            Dim c As WGNextcloudDav.CondivisioneNc = Nothing
            Dim id As String = _lista.ottieniElemento()
            If id Is Nothing OrElse Not _condivisioni.TryGetValue(id, c) Then Return
            If c.EraCartella Then
                Memorizza()
                CaricaCartella(c.Percorso, "", True)
            Else
                ApriFile(New WGNextcloudDav.ElementoNc() With {.Nome = c.Nome, .Percorso = c.Percorso})
            End If
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.ApriCondivisione: " & ex.Message)
        End Try
    End Sub

    Private Sub CondivisioneDaCondivisi()
        Try
            Dim id As String = _lista.ottieniElemento()
            Dim c As WGNextcloudDav.CondivisioneNc = Nothing
            If id Is Nothing OrElse Not _condivisioni.TryGetValue(id, c) Then Return
            Dim menu As New MenuCondivisione(_dav, c.Percorso, c.Nome, c.EraCartella)
            menu.Avvia()
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.CondivisioneDaCondivisi: " & ex.Message)
        End Try
    End Sub

    ' ---------- Dal computer e verso il computer ----------

    Private Sub ScaricaNelComputer()
        Try
            Dim scelti As List(Of WGNextcloudDav.ElementoNc) = ElementiScelti()
            If scelti.Count = 0 Then
                Messaggio("Prima si scelgono uno o più elementi.")
                Return
            End If
            Dim dav As WGNextcloudDav = _dav
            Dim dialogo As New WGFileDialog()
            dialogo.MultiselezioneConsentita = False
            AddHandler dialogo.singolaselezione, Sub(cartella As String)
                                                     Try
                                                         If String.IsNullOrWhiteSpace(cartella) Then Return
                                                         Dim destinazione As String = If(Directory.Exists(cartella), cartella, Path.GetDirectoryName(cartella))
                                                         WGCentroDiControllo.GetInstance().AggiungiLavoroCloud("Scaricamento da Nextcloud",
                                                             Function(op As OperazioneCloud) EseguiScarico(dav, scelti, destinazione, op),
                                                             "Scaricamento da Nextcloud terminato, in " & destinazione & ".", Nothing)
                                                     Catch exScarica As Exception
                                                         _log.ScriviLog("MenuNextcloud.ScaricaNelComputer: " & exScarica.Message)
                                                     End Try
                                                 End Sub
            dialogo.Avvia()
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.ScaricaNelComputer: " & ex.Message)
        End Try
    End Sub

    Private Function EseguiScarico(dav As WGNextcloudDav, scelti As List(Of WGNextcloudDav.ElementoNc), destinazione As String, op As OperazioneCloud) As String
        Dim errori As Integer = 0
        For i As Integer = 0 To scelti.Count - 1
            op.ControllaPausa()
            op.Imposta(CInt(i * 100 / scelti.Count), scelti(i).Nome)
            errori += ScaricaUno(dav, scelti(i), destinazione, op)
        Next
        Return If(errori = 0, "", errori.ToString() & If(errori = 1, " file non si è scaricato.", " file non si sono scaricati."))
    End Function

    ' Scarica un file o una cartella (con tutto il suo contenuto); restituisce quanti file non sono arrivati.
    Private Function ScaricaUno(dav As WGNextcloudDav, el As WGNextcloudDav.ElementoNc, cartellaDestinazione As String, op As OperazioneCloud) As Integer
        op.ControllaPausa()
        If Not el.EraCartella Then
            Dim esito As WGNextcloudDav.RisultatoDav = dav.ScaricaSuFileAsync(el.Percorso, Path.Combine(cartellaDestinazione, el.Nome), op.Token).GetAwaiter().GetResult()
            Return If(esito.Riuscito, 0, 1)
        End If
        Dim sotto As String = Path.Combine(cartellaDestinazione, el.Nome)
        Directory.CreateDirectory(sotto)
        Dim contenuto As List(Of WGNextcloudDav.ElementoNc) = dav.ElencoDettagliatoAsync(el.Percorso, op.Token).GetAwaiter().GetResult()
        If contenuto Is Nothing Then Return 1
        Dim errori As Integer = 0
        For Each figlio As WGNextcloudDav.ElementoNc In contenuto
            errori += ScaricaUno(dav, figlio, sotto, op)
        Next
        Return errori
    End Function

    Private Sub CaricaDalComputer()
        Try
            Dim dav As WGNextcloudDav = _dav
            Dim cartella As String = _cartella
            Dim dialogo As New WGFileDialog()
            dialogo.MultiselezioneConsentita = True
            AddHandler dialogo.selezioneterminata, Async Sub(elementi As List(Of String))
                                                       Try
                                                           If elementi Is Nothing OrElse elementi.Count = 0 Then Return
                                                           Dim presenti As List(Of WGNextcloudDav.ElementoNc) = Await dav.ElencoDettagliatoAsync(cartella, CancellationToken.None)
                                                           Dim usati As New HashSet(Of String)(If(presenti, New List(Of WGNextcloudDav.ElementoNc)()).Select(Function(x) x.Nome), StringComparer.CurrentCultureIgnoreCase)
                                                           WGCentroDiControllo.GetInstance().AggiungiLavoroCloud("Caricamento su Nextcloud",
                                                               Function(op As OperazioneCloud) EseguiCarico(dav, elementi, cartella, usati, op),
                                                               "Caricamento su Nextcloud terminato.", Nothing)
                                                       Catch exCarica As Exception
                                                           _log.ScriviLog("MenuNextcloud.CaricaDalComputer: " & exCarica.Message)
                                                       End Try
                                                   End Sub
            dialogo.Avvia()
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.CaricaDalComputer: " & ex.Message)
        End Try
    End Sub

    ' ---------- Condivisioni ----------

    Private Async Sub CaricaCondivisioni(ricevute As Boolean, Optional idDaEvidenziare As String = "", Optional ingresso As Boolean = False)
        Try
            InizioAttesa("Lettura delle condivisioni in corso...")
            Dim elenco As List(Of WGNextcloudDav.CondivisioneNc) = If(ricevute, Await _dav.CondivisioniRicevuteAsync(CancellationToken.None), Await _dav.CondivisioniFatteAsync(CancellationToken.None))
            FineAttesa()
            If elenco Is Nothing Then
                NienteDaMostrare("Nextcloud non ha risposto: le condivisioni non si possono leggere.", ingresso, False)
                Return
            End If
            If elenco.Count = 0 Then
                NienteDaMostrare(If(ricevute, "Non c'è nessuna condivisione ricevuta.", "Non c'è nessuna condivisione fatta."), ingresso, True)
                Return
            End If
            _vista = If(ricevute, Vista.ConMe, Vista.DaMe)
            _cartella = ""
            _condivisioni.Clear()
            Prepara("Nextcloud, " & If(ricevute, "Condivisi con me", "Condivisi da me"))
            If elenco.Count = 0 Then _lista.aggiungiElemento("Non c'è niente", "")
            For Each c As WGNextcloudDav.CondivisioneNc In elenco.OrderBy(Function(x) x.Nome, StringComparer.CurrentCultureIgnoreCase)
                Dim id As String = "s:" & c.Id
                _condivisioni(id) = c
                Dim testo As String = c.Nome & If(c.EraCartella, ", cartella", "") & If(c.Altro <> "", If(ricevute, ", da ", ", con ") & c.Altro, "") & If(c.Modificabile, ", modificabile", ", solo lettura")
                _lista.aggiungiElemento(testo, id)
            Next
            If Not ricevute Then _lista.aggiungiOpzione("Apri", Sub(s As Object, e As EventArgs) ApriCondivisione())
            _lista.aggiungiOpzione(If(ricevute, "Togli dai condivisi con me", "Smetti di condividere"), Sub(s As Object, e As EventArgs) TogliCondivisione(ricevute))
            _lista.aggiungiOpzione("Aggiorna", Sub(s As Object, e As EventArgs) CaricaCondivisioni(ricevute))
            _lista.avvia()
            If idDaEvidenziare <> "" Then
                Try
                    _lista.posiziona(idDaEvidenziare)
                Catch
                End Try
            End If
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuNextcloud.CaricaCondivisioni: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private Sub TogliCondivisione(ricevute As Boolean)
        Try
            Dim id As String = _lista.ottieniElemento()
            Dim c As WGNextcloudDav.CondivisioneNc = Nothing
            If id Is Nothing OrElse Not _condivisioni.TryGetValue(id, c) Then Return
            WGDomanda.Chiedi(If(ricevute, "Vuoi togliere " & c.Nome & " dai condivisi con te?", "Vuoi smettere di condividere " & c.Nome & "?"), Async Sub()
                                                                                                                                                     Try
                                                                                                                                                         InizioAttesa("Un attimo...")
                                                                                                                                                         Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.TogliCondivisioneAsync(c.Id, CancellationToken.None)
                                                                                                                                                         FineAttesa()
                                                                                                                                                         If Not esito.Riuscito Then Messaggio("L'operazione non è riuscita" & If(esito.Stato > 0, " (Nextcloud ha risposto " & esito.Stato.ToString() & ").", "."))
                                                                                                                                                         CaricaCondivisioni(ricevute)
                                                                                                                                                     Catch exTogli As Exception
                                                                                                                                                         FineAttesa()
                                                                                                                                                         _log.ScriviLog("MenuNextcloud.TogliCondivisione: " & exTogli.Message)
                                                                                                                                                     End Try
                                                                                                                                                 End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.TogliCondivisione: " & ex.Message)
        End Try
    End Sub

    ' ---------- Cestino ----------

    Private Async Sub CaricaCestino(Optional idDaEvidenziare As String = "", Optional ingresso As Boolean = False)
        Try
            InizioAttesa("Lettura del cestino in corso...")
            Dim elenco As List(Of WGNextcloudDav.ElementoNc) = Await _dav.ElencoCestinoAsync(CancellationToken.None)
            FineAttesa()
            If elenco Is Nothing Then
                NienteDaMostrare("Nextcloud non ha risposto: il cestino non si può leggere.", ingresso, False)
                Return
            End If
            If elenco.Count = 0 Then
                NienteDaMostrare("Il cestino è vuoto.", ingresso, True)
                Return
            End If
            _vista = Vista.Cestino
            _cartella = ""
            _elementi.Clear()
            Prepara("Nextcloud, Cestino")
            _lista.multiselezioneConsentita = True
            If elenco.Count = 0 Then _lista.aggiungiElemento("Il cestino è vuoto", "")
            For Each el As WGNextcloudDav.ElementoNc In elenco.OrderByDescending(Function(x) x.Eliminato)
                Dim id As String = "t:" & el.Percorso
                _elementi(id) = el
                _lista.aggiungiElemento(el.Nome & If(el.EraCartella, ", cartella", ", " & Dimensione(el.Dimensione)) & If(el.Eliminato <> DateTime.MinValue, ", eliminato il " & Data(el.Eliminato), "") & If(el.Origine <> "", ", era in " & el.Origine, ""), id)
            Next
            _lista.aggiungiOpzione("Ripristina", Sub(s As Object, e As EventArgs) MostraAzioniCestino(ElementiScelti()))
            _lista.aggiungiOpzione("Elimina definitivamente", Sub(s As Object, e As EventArgs) ChiediEliminazioneDefinitiva(ElementiScelti()))
            _lista.aggiungiOpzione("Svuota il cestino", Sub(s As Object, e As EventArgs) ChiediSvuota())
            _lista.aggiungiOpzione("Aggiorna", Sub(s As Object, e As EventArgs) CaricaCestino())
            _lista.avvia()
            If idDaEvidenziare <> "" Then
                Try
                    _lista.posiziona(idDaEvidenziare)
                Catch
                End Try
            End If
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuNextcloud.CaricaCestino: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private Sub MostraAzioniCestino(scelti As List(Of WGNextcloudDav.ElementoNc))
        Try
            If scelti.Count = 0 Then Return
            Dim nome As String = If(scelti.Count = 1, scelti(0).Nome, scelti.Count.ToString() & " elementi")
            Dim m As New WGMenu()
            m.aggiungi("Ripristina " & nome, Async Sub(s As Object, e As EventArgs)
                                                  Try
                                                      InizioAttesa("Ripristino in corso...")
                                                      Dim errori As Integer = 0
                                                      For Each el As WGNextcloudDav.ElementoNc In scelti
                                                          Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.RipristinaAsync(el, CancellationToken.None)
                                                          If Not esito.Riuscito Then errori += 1
                                                      Next
                                                      FineAttesa()
                                                      Messaggio(If(errori = 0, "Ripristinato: " & nome & ".", errori.ToString() & " elementi non si sono ripristinati: forse esiste già un elemento con lo stesso nome."))
                                                      CaricaCestino()
                                                  Catch exRip As Exception
                                                      FineAttesa()
                                                      _log.ScriviLog("MenuNextcloud.Ripristina: " & exRip.Message)
                                                  End Try
                                              End Sub)
            m.aggiungi("Elimina definitivamente " & nome, Sub(s As Object, e As EventArgs) ChiediEliminazioneDefinitiva(scelti))
            m.avvia("Cestino", True)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.MostraAzioniCestino: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiediEliminazioneDefinitiva(scelti As List(Of WGNextcloudDav.ElementoNc))
        Try
            If scelti.Count = 0 Then Return
            Dim nome As String = If(scelti.Count = 1, scelti(0).Nome, scelti.Count.ToString() & " elementi")
            WGDomanda.Chiedi("Vuoi eliminare per sempre " & nome & "? Non si può tornare indietro.", Sub()
                                                                                                          Dim dav As WGNextcloudDav = _dav
                                                                                                          Dim riusciti As New List(Of String)
                                                                                                          WGCentroDiControllo.GetInstance().AggiungiLavoroCloud("Eliminazione definitiva da Nextcloud",
                                                                                                              Function(op As OperazioneCloud)
                                                                                                                  Dim errori As Integer = 0
                                                                                                                  For i As Integer = 0 To scelti.Count - 1
                                                                                                                      op.ControllaPausa()
                                                                                                                      op.Imposta(CInt(i * 100 / scelti.Count), scelti(i).Nome)
                                                                                                                      Dim esito As WGNextcloudDav.RisultatoDav = dav.EliminaDalCestinoAsync(scelti(i), op.Token).GetAwaiter().GetResult()
                                                                                                                      If esito.Riuscito Then riusciti.Add("t:" & scelti(i).Percorso) Else errori += 1
                                                                                                                  Next
                                                                                                                  Return If(errori = 0, "", errori.ToString() & " elementi non si sono eliminati.")
                                                                                                              End Function,
                                                                                                              "Eliminazione definitiva da Nextcloud terminata.", Sub(esito As String) TogliDallaLista(riusciti))
                                                                                                      End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.ChiediEliminazioneDefinitiva: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiediSvuota()
        Try
            WGDomanda.Chiedi("Vuoi svuotare il cestino? Non si può tornare indietro.", Sub()
                                                                                           Dim dav As WGNextcloudDav = _dav
                                                                                           Dim tutti As List(Of String) = _elementi.Keys.ToList()
                                                                                           WGCentroDiControllo.GetInstance().AggiungiLavoroCloud("Svuotamento del cestino di Nextcloud",
                                                                                               Function(op As OperazioneCloud)
                                                                                                   op.Imposta(0, "svuotamento in corso")
                                                                                                   Dim esito As WGNextcloudDav.RisultatoDav = dav.SvuotaCestinoAsync(op.Token).GetAwaiter().GetResult()
                                                                                                   Return If(esito.Riuscito, "", "Nextcloud ha risposto " & esito.Stato.ToString() & ".")
                                                                                               End Function,
                                                                                               "Il cestino di Nextcloud è stato svuotato.", Sub(esito As String) If esito = "" Then TogliDallaLista(tutti))
                                                                                       End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.ChiediSvuota: " & ex.Message)
        End Try
    End Sub

End Class
