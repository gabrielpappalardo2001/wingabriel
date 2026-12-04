Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports GabrielSync.Filen
Imports wgcontrols

' La gestione file di Filen: i file, le cartelle e il cestino dell'account collegato (lo stesso della sincronizzazione). Si può entrare nelle cartelle,
' aprire i file (si scaricano e si aprono come quelli locali), copiare, tagliare e incollare (anche file copiati dal computer), creare cartelle,
' rinominare, eliminare (vanno nel cestino di Filen), scaricare sul computer e caricare dal computer.
Public Class MenuFilen

    Private Const IdFile As String = "R:file"
    Private Const IdCestino As String = "R:cestino"

    Private Enum Vista
        Radice
        Archivio
        Cestino
    End Enum

    Private NotInheritable Class Posizione
        Public Property Vista As Vista
        Public Property Cartella As String = ""
        Public Property Nome As String = ""
        Public Property IdSelezionato As String = ""
    End Class

    Private ReadOnly _chiusura As Action
    Private ReadOnly _apriFileLocale As Action(Of String)
    Private ReadOnly _lista As New WGMenuLista()
    Private ReadOnly _log As New Logger()
    Private _client As FilenClient
    Private _vista As Vista = Vista.Radice
    Private _cartella As String = ""
    Private _nomeCartella As String = ""
    Private ReadOnly _cronologia As New List(Of Posizione)
    Private ReadOnly _elementi As New Dictionary(Of String, FilenClient.FilenFile)
    Private _processo As WGProcessoInCorso

    Private Shared _appunti As New List(Of FilenClient.FilenFile)
    Private Shared _appuntiTaglia As Boolean = False

    Public Sub New(chiusura As Action, apriFileLocale As Action(Of String))
        _chiusura = chiusura
        _apriFileLocale = apriFileLocale
    End Sub

    ' ---------- Avvio e utilità ----------

    Public Sub Avvia()
        Try
            _client = WGSincronizzazioneCloud.NuovoClient()
            If _client Is Nothing Then
                WGDomanda.Chiedi("Non è stato eseguito l'accesso a Filen. Vuoi accedere adesso?", Sub()
                                                                                                     Uscita()
                                                                                                     Dim accesso As Action = WGSincronizzazioneCloud.RichiestaAccessoFilen
                                                                                                     If accesso IsNot Nothing Then accesso()
                                                                                                 End Sub, Sub() Uscita())
                Return
            End If
            AddHandler _lista.ElementoSelezionato, AddressOf Selezionato
            AddHandler _lista.escPremuto, AddressOf Indietro
            MostraRadice()
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.Avvia: " & ex.Message & Environment.NewLine & ex.StackTrace)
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
            _log.ScriviLog("MenuFilen.Uscita: " & ex.Message)
        End Try
    End Sub

    Private Sub Messaggio(testo As String)
        Try
            Dim m As New WGMessaggi()
            m.Messaggio(testo)
            m.ShowDialog()
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.Messaggio: " & ex.Message)
        End Try
    End Sub

    Private Sub InizioAttesa(testo As String)
        Try
            FineAttesa()
            _processo = New WGProcessoInCorso()
            _processo.Avvia(testo)
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.InizioAttesa: " & ex.Message)
        End Try
    End Sub

    Private Sub FineAttesa()
        Try
            If _processo IsNot Nothing Then _processo.Fine()
        Catch
        End Try
        _processo = Nothing
    End Sub

    Private Function TestoErrore(ex As Exception, azione As String) As String
        Try
            Return WGSincronizzazioneCloud.DescriviErrore(ex, azione)
        Catch
            Return "Non è stato possibile " & azione & "."
        End Try
    End Function

    Private Shared Function Dimensione(byteTotali As Long) As String
        If byteTotali < 1024 Then Return byteTotali.ToString() & " byte"
        If byteTotali < 1024L * 1024L Then Return (byteTotali / 1024.0).ToString("0.#") & " kilobyte"
        If byteTotali < 1024L * 1024L * 1024L Then Return (byteTotali / (1024.0 * 1024.0)).ToString("0.#") & " megabyte"
        Return (byteTotali / (1024.0 * 1024.0 * 1024.0)).ToString("0.##") & " gigabyte"
    End Function

    ' Filen dà le date in secondi oppure in millisecondi dal 1970.
    Private Shared Function Data(valore As Long) As String
        If valore <= 0 Then Return ""
        Try
            Dim secondi As Long = If(valore > 100000000000L, valore \ 1000L, valore)
            Return DateTimeOffset.FromUnixTimeSeconds(secondi).LocalDateTime.ToString("dd/MM/yyyy HH:mm")
        Catch
            Return ""
        End Try
    End Function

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

    ' ---------- Navigazione ----------

    Private Sub Memorizza()
        Dim p As New Posizione() With {.Vista = _vista, .Cartella = _cartella, .Nome = _nomeCartella}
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
            Select Case p.Vista
                Case Vista.Radice : MostraRadice()
                Case Vista.Archivio : CaricaCartella(p.Cartella, p.Nome, p.IdSelezionato)
                Case Vista.Cestino : CaricaCestino(p.IdSelezionato)
            End Select
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.Indietro: " & ex.Message)
        End Try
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
            _nomeCartella = ""
            _cronologia.Clear()
            Prepara("Filen, " & WGSincronizzazioneCloud.Email)
            _lista.aggiungiElemento("I miei file", IdFile)
            _lista.aggiungiElemento("Cestino", IdCestino)
            _lista.avvia()
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.MostraRadice: " & ex.Message)
        End Try
    End Sub

    Private Sub Selezionato(id As String)
        Try
            If String.IsNullOrEmpty(id) Then Return
            If _vista = Vista.Radice Then
                Memorizza()
                If id = IdFile Then CaricaCartella("", "", "", True) Else If id = IdCestino Then CaricaCestino("", True)
                Return
            End If
            Dim el As FilenClient.FilenFile = Nothing
            If Not _elementi.TryGetValue(id, el) Then Return
            If _vista = Vista.Archivio Then
                If el.EraCartella Then
                    Memorizza()
                    CaricaCartella(el.Uuid, el.Nome, "", True)
                Else
                    ScaricaEApri(el)
                End If
            ElseIf _vista = Vista.Cestino Then
                MostraAzioniCestino(New List(Of FilenClient.FilenFile) From {el})
            End If
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.Selezionato: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private Function ElementiScelti() As List(Of FilenClient.FilenFile)
        Dim risultato As New List(Of FilenClient.FilenFile)
        Try
            Dim ids As List(Of String) = _lista.ottieniElementi()
            If ids Is Nothing OrElse ids.Count = 0 Then ids = New List(Of String) From {_lista.ottieniElemento()}
            For Each id As String In ids
                Dim el As FilenClient.FilenFile = Nothing
                If id IsNot Nothing AndAlso _elementi.TryGetValue(id, el) Then risultato.Add(el)
            Next
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.ElementiScelti: " & ex.Message)
        End Try
        Return risultato
    End Function

    ' ---------- I miei file ----------

    ' Se non c'è niente da mostrare (elenco vuoto o non leggibile) non si apre nessun elenco: solo un messaggio.
    Private Sub NienteDaMostrare(testo As String, ingresso As Boolean, vuoto As Boolean)
        If ingresso AndAlso _cronologia.Count > 0 Then _cronologia.RemoveAt(_cronologia.Count - 1)
        Messaggio(testo)
        If vuoto AndAlso Not ingresso Then Indietro(Nothing, Nothing)
    End Sub

    Private Async Sub CaricaCartella(cartella As String, nome As String, Optional idDaEvidenziare As String = "", Optional ingresso As Boolean = False)
        Try
            InizioAttesa("Lettura della cartella in corso...")
            Dim elenco As List(Of FilenClient.FilenFile)
            Try
                elenco = Await _client.ElencaCartellaAsync(cartella, CancellationToken.None)
            Catch exLettura As Exception
                FineAttesa()
                _log.ScriviLog("MenuFilen.CaricaCartella lettura: " & exLettura.Message)
                NienteDaMostrare(TestoErrore(exLettura, "leggere la cartella"), ingresso, False)
                Return
            End Try
            FineAttesa()
            If elenco.Count = 0 Then
                NienteDaMostrare("La cartella è vuota.", ingresso, True)
                Return
            End If
            _vista = Vista.Archivio
            _cartella = cartella
            _nomeCartella = nome
            _elementi.Clear()
            Prepara("Filen, " & If(nome = "", "I miei file", nome))
            _lista.multiselezioneConsentita = True
            Dim ordinati As List(Of FilenClient.FilenFile) = elenco.OrderByDescending(Function(x) x.EraCartella).ThenBy(Function(x) x.Nome, StringComparer.CurrentCultureIgnoreCase).ToList()
            If ordinati.Count = 0 Then _lista.aggiungiElemento("La cartella è vuota", "")
            For Each el As FilenClient.FilenFile In ordinati
                Dim id As String = If(el.EraCartella, "d:", "f:") & el.Uuid
                _elementi(id) = el
                _lista.aggiungiElemento(el.Nome & If(el.EraCartella, ", cartella", ", " & Dimensione(el.Dimensione) & If(Data(el.Modificato) <> "", ", " & Data(el.Modificato), "")), id)
            Next
            _lista.aggiungiOpzione("Copia", Sub(s As Object, e As EventArgs) PreparaAppunti(False))
            _lista.aggiungiOpzione("Taglia", Sub(s As Object, e As EventArgs) PreparaAppunti(True))
            _lista.aggiungiOpzione("Incolla", Sub(s As Object, e As EventArgs) Incolla())
            _lista.aggiungiOpzione("Incolla nella cartella selezionata", Sub(s As Object, e As EventArgs) IncollaNellaSelezionata())
            _lista.aggiungiOpzione("Nuova cartella", Sub(s As Object, e As EventArgs) NuovaCartella())
            _lista.aggiungiOpzione("Rinomina", Sub(s As Object, e As EventArgs) Rinomina())
            _lista.aggiungiOpzione("Elimina", Sub(s As Object, e As EventArgs) Elimina())
            _lista.aggiungiOpzione("Scarica nel computer", Sub(s As Object, e As EventArgs) ScaricaNelComputer())
            _lista.aggiungiOpzione("Carica dal computer", Sub(s As Object, e As EventArgs) CaricaDalComputer())
            _lista.aggiungiOpzione("Proprietà", Sub(s As Object, e As EventArgs) Proprieta())
            _lista.aggiungiOpzione("Aggiorna", Sub(s As Object, e As EventArgs) CaricaCartella(_cartella, _nomeCartella, ""))
            _lista.avvia()
            If idDaEvidenziare <> "" Then
                Try
                    _lista.posiziona(idDaEvidenziare)
                Catch
                End Try
            End If
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuFilen.CaricaCartella: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private Async Sub ScaricaEApri(el As FilenClient.FilenFile)
        Try
            Dim cartellaTemp As String = Path.Combine(Path.GetTempPath(), "WinGabriel_Filen_Temp", el.Uuid)
            Directory.CreateDirectory(cartellaTemp)
            Dim locale As String = Path.Combine(cartellaTemp, el.Nome)
            InizioAttesa("Scaricamento e apertura di """ & el.Nome & """ in corso...")
            Try
                Await _client.ScaricaFileAsync(el, locale, CancellationToken.None)
            Catch exScarica As Exception
                FineAttesa()
                _log.ScriviLog("MenuFilen.ScaricaEApri: " & exScarica.Message)
                Messaggio(TestoErrore(exScarica, "scaricare il file"))
                Return
            End Try
            FineAttesa()
            If _apriFileLocale IsNot Nothing Then _apriFileLocale(locale)
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuFilen.ScaricaEApri: " & ex.Message)
        End Try
    End Sub

    ' ---------- Copia, taglia, incolla ----------

    Private Sub PreparaAppunti(taglia As Boolean)
        Try
            Dim scelti As List(Of FilenClient.FilenFile) = ElementiScelti()
            If scelti.Count = 0 Then
                Messaggio("Prima si scelgono uno o più elementi.")
                Return
            End If
            _appunti = scelti
            _appuntiTaglia = taglia
            Messaggio(If(taglia, "Tagliato: ", "Copiato: ") & If(scelti.Count = 1, scelti(0).Nome, scelti.Count.ToString() & " elementi") & ". Si incolla in un'altra cartella di Filen.")
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.PreparaAppunti: " & ex.Message)
        End Try
    End Sub

    ' Filen non copia sul server: file e cartelle si scaricano e si ricaricano nella nuova posizione.
    Private Async Function CopiaVoceAsync(voce As FilenClient.FilenFile, cartellaDestinazione As String, nome As String) As Task(Of Boolean)
        Try
            If Not voce.EraCartella Then
                Dim temp As String = Path.Combine(Path.GetTempPath(), "WinGabriel_Filen_Temp", "copia_" & Guid.NewGuid().ToString("N"))
                Try
                    Await _client.ScaricaFileAsync(voce, temp, CancellationToken.None)
                    Await _client.CaricaFileAsync(nome, temp, 0, CancellationToken.None, cartellaDestinazione)
                Finally
                    Try
                        If File.Exists(temp) Then File.Delete(temp)
                    Catch
                    End Try
                End Try
                Return True
            End If
            Dim nuova As String = Await _client.CreaCartellaAsync(nome, cartellaDestinazione, CancellationToken.None)
            Dim figli As List(Of FilenClient.FilenFile) = Await _client.ElencaCartellaAsync(voce.Uuid, CancellationToken.None)
            Dim tutti As Boolean = True
            For Each figlio As FilenClient.FilenFile In figli
                If Not Await CopiaVoceAsync(figlio, nuova, figlio.Nome) Then tutti = False
            Next
            Return tutti
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.CopiaVoceAsync: " & ex.Message)
            Return False
        End Try
    End Function

    ' Filen non copia sul server: file e cartelle si scaricano e si ricaricano nella nuova posizione, in sottofondo, nel centro di controllo.
    Private Function CopiaVoce(client As FilenClient, voce As FilenClient.FilenFile, cartellaDestinazione As String, nome As String, op As OperazioneCloud) As Integer
        op.ControllaPausa()
        If Not voce.EraCartella Then
            Dim temp As String = Path.Combine(Path.GetTempPath(), "WinGabriel_Filen_Temp", "copia_" & Guid.NewGuid().ToString("N"))
            Try
                Directory.CreateDirectory(Path.GetDirectoryName(temp))
                client.ScaricaFileAsync(voce, temp, op.Token).GetAwaiter().GetResult()
                client.CaricaFileAsync(nome, temp, 0, op.Token, cartellaDestinazione).GetAwaiter().GetResult()
                Return 0
            Catch exAnnullata As OperationCanceledException
                Throw
            Catch ex As Exception
                _log.ScriviLog("MenuFilen.CopiaVoce: " & ex.Message)
                Return 1
            Finally
                Try
                    If File.Exists(temp) Then File.Delete(temp)
                Catch
                End Try
            End Try
        End If
        Dim nuova As String = client.CreaCartellaAsync(nome, cartellaDestinazione, op.Token).GetAwaiter().GetResult()
        Dim errori As Integer = 0
        For Each figlio As FilenClient.FilenFile In client.ElencaCartellaAsync(voce.Uuid, op.Token).GetAwaiter().GetResult()
            errori += CopiaVoce(client, figlio, nuova, figlio.Nome, op)
        Next
        Return errori
    End Function

    Private Function EseguiIncolla(client As FilenClient, elementi As List(Of FilenClient.FilenFile), taglia As Boolean, cartella As String, usati As HashSet(Of String), op As OperazioneCloud) As String
        Dim errori As Integer = 0
        For i As Integer = 0 To elementi.Count - 1
            op.ControllaPausa()
            Dim el As FilenClient.FilenFile = elementi(i)
            If taglia AndAlso el.Genitore = cartella Then Continue For
            If el.EraCartella AndAlso el.Uuid = cartella Then
                errori += 1
                Continue For
            End If
            op.Imposta(CInt(i * 100 / elementi.Count), el.Nome)
            Dim nome As String = NomeLibero(el.Nome, usati)
            usati.Add(nome)
            Try
                If taglia Then
                    client.SpostaVoceAsync(el, cartella, op.Token).GetAwaiter().GetResult()
                    If nome <> el.Nome Then client.RinominaVoceAsync(el, nome, op.Token).GetAwaiter().GetResult()
                Else
                    errori += CopiaVoce(client, el, cartella, nome, op)
                End If
            Catch exAnnullata As OperationCanceledException
                Throw
            Catch exEl As Exception
                errori += 1
                _log.ScriviLog("MenuFilen.EseguiIncolla: " & exEl.Message)
            End Try
        Next
        Return If(errori = 0, "", errori.ToString() & If(errori = 1, " elemento non si è potuto incollare.", " elementi non si sono potuti incollare."))
    End Function

    Private Sub IncollaNellaSelezionata()
        Try
            Dim scelti As List(Of FilenClient.FilenFile) = ElementiScelti()
            If scelti.Count <> 1 OrElse Not scelti(0).EraCartella Then
                Messaggio("Prima si sceglie la cartella in cui incollare.")
                Return
            End If
            Incolla(scelti(0).Uuid)
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.IncollaNellaSelezionata: " & ex.Message)
        End Try
    End Sub

    Private Async Sub Incolla(Optional cartellaDestinazione As String = Nothing)
        Try
            Dim client As FilenClient = _client
            Dim cartella As String = If(cartellaDestinazione, _cartella)
            Dim presenti As List(Of FilenClient.FilenFile)
            Try
                presenti = Await client.ElencaCartellaAsync(cartella, CancellationToken.None)
            Catch exLettura As Exception
                Messaggio(TestoErrore(exLettura, "leggere la cartella"))
                Return
            End Try
            ' la cartella principale ha un identificativo suo: i genitori degli elementi lo riportano
            Dim idCartella As String = cartella
            If idCartella = "" Then
                Try
                    idCartella = Await client.CartellaPrincipaleAsync(CancellationToken.None)
                Catch
                End Try
            End If
            Dim usati As New HashSet(Of String)(presenti.Select(Function(x) x.Nome), StringComparer.CurrentCultureIgnoreCase)
            If _appunti.Count > 0 Then
                Dim elementi As List(Of FilenClient.FilenFile) = _appunti.ToList()
                Dim taglia As Boolean = _appuntiTaglia
                If taglia Then _appunti = New List(Of FilenClient.FilenFile)()
                WGCentroDiControllo.GetInstance().AggiungiLavoroCloud(If(taglia, "Spostamento", "Copia") & " su Filen",
                    Function(op As OperazioneCloud) EseguiIncolla(client, elementi, taglia, idCartella, usati, op),
                    If(taglia, "Spostamento", "Copia") & " su Filen terminato.", Nothing)
            ElseIf Clipboard.ContainsFileDropList() Then
                Dim origini As New List(Of String)
                For Each p As String In Clipboard.GetFileDropList()
                    origini.Add(p)
                Next
                WGCentroDiControllo.GetInstance().AggiungiLavoroCloud("Caricamento su Filen",
                    Function(op As OperazioneCloud) EseguiCarico(client, origini, cartella, usati, op),
                    "Caricamento su Filen terminato.", Nothing)
            Else
                Messaggio("Non c'è niente da incollare.")
            End If
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.Incolla: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    ' ---------- Cartelle, nomi, eliminazione ----------

    Private Sub NuovaCartella()
        Try
            AiutoRevisione.ChiediTesto("Nome della nuova cartella", "", Async Sub(nome As String)
                                                                              Try
                                                                                  If String.IsNullOrWhiteSpace(nome) Then Return
                                                                                  InizioAttesa("Creazione della cartella in corso...")
                                                                                  Dim uuid As String = ""
                                                                                  Try
                                                                                      uuid = Await _client.CreaCartellaAsync(nome.Trim(), _cartella, CancellationToken.None)
                                                                                  Catch exCrea As Exception
                                                                                      FineAttesa()
                                                                                      Messaggio(TestoErrore(exCrea, "creare la cartella"))
                                                                                      Return
                                                                                  End Try
                                                                                  FineAttesa()
                                                                                  CaricaCartella(_cartella, _nomeCartella, "d:" & uuid)
                                                                              Catch exNuova As Exception
                                                                                  FineAttesa()
                                                                                  _log.ScriviLog("MenuFilen.NuovaCartella: " & exNuova.Message)
                                                                              End Try
                                                                          End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.NuovaCartella: " & ex.Message)
        End Try
    End Sub

    Private Sub Rinomina()
        Try
            Dim scelti As List(Of FilenClient.FilenFile) = ElementiScelti()
            If scelti.Count <> 1 Then
                Messaggio("Si rinomina un elemento alla volta: se ne sceglie uno solo.")
                Return
            End If
            Dim el As FilenClient.FilenFile = scelti(0)
            AiutoRevisione.ChiediTesto("Nuovo nome di " & el.Nome, el.Nome, Async Sub(nome As String)
                                                                                 Try
                                                                                     If String.IsNullOrWhiteSpace(nome) OrElse nome.Trim() = el.Nome Then Return
                                                                                     InizioAttesa("Cambio del nome in corso...")
                                                                                     Try
                                                                                         Await _client.RinominaVoceAsync(el, nome.Trim(), CancellationToken.None)
                                                                                     Catch exNome As Exception
                                                                                         FineAttesa()
                                                                                         Messaggio(TestoErrore(exNome, "cambiare il nome"))
                                                                                         Return
                                                                                     End Try
                                                                                     FineAttesa()
                                                                                     CaricaCartella(_cartella, _nomeCartella, If(el.EraCartella, "d:", "f:") & el.Uuid)
                                                                                 Catch exRin As Exception
                                                                                     FineAttesa()
                                                                                     _log.ScriviLog("MenuFilen.Rinomina: " & exRin.Message)
                                                                                 End Try
                                                                             End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.Rinomina: " & ex.Message)
        End Try
    End Sub

    Private Sub Elimina()
        Try
            Dim scelti As List(Of FilenClient.FilenFile) = ElementiScelti()
            If scelti.Count = 0 Then
                Messaggio("Prima si scelgono uno o più elementi.")
                Return
            End If
            WGDomanda.Chiedi("Vuoi eliminare " & If(scelti.Count = 1, scelti(0).Nome, scelti.Count.ToString() & " elementi") & "? Vanno nel cestino di Filen.", Sub() EseguiElimina(scelti))
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.Elimina: " & ex.Message)
        End Try
    End Sub

    ' Eliminare, eliminare per sempre e svuotare il cestino vanno avanti nel centro di controllo. Alla fine gli elementi eliminati spariscono dall'elenco, se è ancora quello.
    Private Sub EseguiElimina(scelti As List(Of FilenClient.FilenFile))
        Try
            Dim client As FilenClient = _client
            Dim riusciti As New List(Of String)
            WGCentroDiControllo.GetInstance().AggiungiLavoroCloud("Eliminazione da Filen",
                Function(op As OperazioneCloud)
                    Dim problemi As New List(Of String)
                    For i As Integer = 0 To scelti.Count - 1
                        op.ControllaPausa()
                        op.Imposta(CInt(i * 100 / scelti.Count), scelti(i).Nome)
                        Try
                            client.CestinaVoceAsync(scelti(i), op.Token).GetAwaiter().GetResult()
                            riusciti.Add(If(scelti(i).EraCartella, "d:", "f:") & scelti(i).Uuid)
                        Catch exAnnullata As OperationCanceledException
                            Throw
                        Catch exEl As Exception
                            _log.ScriviLog("MenuFilen.EseguiElimina: " & exEl.Message)
                            problemi.Add(scelti(i).Nome & ": " & TestoErrore(exEl, "eliminarlo"))
                        End Try
                    Next
                    Return String.Join("; ", problemi)
                End Function,
                "Eliminazione da Filen terminata.", Sub(esito As String) TogliDallaLista(riusciti))
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.EseguiElimina: " & ex.Message)
        End Try
    End Sub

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
            _log.ScriviLog("MenuFilen.TogliDallaLista: " & ex.Message)
        End Try
    End Sub

    Private Sub Proprieta()
        Try
            Dim scelti As List(Of FilenClient.FilenFile) = ElementiScelti()
            If scelti.Count = 0 Then Return
            If scelti.Count > 1 Then
                Messaggio(scelti.Count.ToString() & " elementi scelti, per " & Dimensione(scelti.Where(Function(x) Not x.EraCartella).Sum(Function(x) x.Dimensione)) & " in tutto (le cartelle non contano).")
                Return
            End If
            Dim el As FilenClient.FilenFile = scelti(0)
            Messaggio(el.Nome & ". " & If(el.EraCartella, "Cartella", "File di " & Dimensione(el.Dimensione)) & If(Data(el.Modificato) <> "", ". Modificato il " & Data(el.Modificato), "") & ".")
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.Proprieta: " & ex.Message)
        End Try
    End Sub

    ' ---------- Dal computer e verso il computer ----------

    Private Sub ScaricaNelComputer()
        Try
            Dim scelti As List(Of FilenClient.FilenFile) = ElementiScelti()
            If scelti.Count = 0 Then
                Messaggio("Prima si scelgono uno o più elementi.")
                Return
            End If
            Dim client As FilenClient = _client
            Dim dialogo As New WGFileDialog()
            dialogo.MultiselezioneConsentita = False
            AddHandler dialogo.singolaselezione, Sub(cartella As String)
                                                     Try
                                                         If String.IsNullOrWhiteSpace(cartella) Then Return
                                                         Dim destinazione As String = If(Directory.Exists(cartella), cartella, Path.GetDirectoryName(cartella))
                                                         WGCentroDiControllo.GetInstance().AggiungiLavoroCloud("Scaricamento da Filen",
                                                             Function(op As OperazioneCloud) EseguiScarico(client, scelti, destinazione, op),
                                                             "Scaricamento da Filen terminato, in " & destinazione & ".", Nothing)
                                                     Catch exScarica As Exception
                                                         _log.ScriviLog("MenuFilen.ScaricaNelComputer: " & exScarica.Message)
                                                     End Try
                                                 End Sub
            dialogo.Avvia()
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.ScaricaNelComputer: " & ex.Message)
        End Try
    End Sub

    Private Function EseguiScarico(client As FilenClient, scelti As List(Of FilenClient.FilenFile), destinazione As String, op As OperazioneCloud) As String
        Dim errori As Integer = 0
        For i As Integer = 0 To scelti.Count - 1
            op.ControllaPausa()
            op.Imposta(CInt(i * 100 / scelti.Count), scelti(i).Nome)
            errori += ScaricaUno(client, scelti(i), destinazione, op)
        Next
        Return If(errori = 0, "", errori.ToString() & If(errori = 1, " file non si è scaricato.", " file non si sono scaricati."))
    End Function

    Private Function ScaricaUno(client As FilenClient, el As FilenClient.FilenFile, destinazione As String, op As OperazioneCloud) As Integer
        op.ControllaPausa()
        Try
            If Not el.EraCartella Then
                client.ScaricaFileAsync(el, Path.Combine(destinazione, el.Nome), op.Token).GetAwaiter().GetResult()
                Return 0
            End If
            Dim sotto As String = Path.Combine(destinazione, el.Nome)
            Directory.CreateDirectory(sotto)
            Dim errori As Integer = 0
            For Each figlio As FilenClient.FilenFile In client.ElencaCartellaAsync(el.Uuid, op.Token).GetAwaiter().GetResult()
                errori += ScaricaUno(client, figlio, sotto, op)
            Next
            Return errori
        Catch exAnnullata As OperationCanceledException
            Throw
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.ScaricaUno: " & ex.Message)
            Return 1
        End Try
    End Function

    Private Sub CaricaDalComputer()
        Try
            Dim client As FilenClient = _client
            Dim cartella As String = _cartella
            Dim dialogo As New WGFileDialog()
            dialogo.MultiselezioneConsentita = True
            AddHandler dialogo.selezioneterminata, Async Sub(elementi As List(Of String))
                                                       Try
                                                           If elementi Is Nothing OrElse elementi.Count = 0 Then Return
                                                           Dim presenti As List(Of FilenClient.FilenFile) = Await client.ElencaCartellaAsync(cartella, CancellationToken.None)
                                                           Dim usati As New HashSet(Of String)(presenti.Select(Function(x) x.Nome), StringComparer.CurrentCultureIgnoreCase)
                                                           WGCentroDiControllo.GetInstance().AggiungiLavoroCloud("Caricamento su Filen",
                                                               Function(op As OperazioneCloud) EseguiCarico(client, elementi, cartella, usati, op),
                                                               "Caricamento su Filen terminato.", Nothing)
                                                       Catch exCarica As Exception
                                                           _log.ScriviLog("MenuFilen.CaricaDalComputer: " & exCarica.Message)
                                                           Messaggio(TestoErrore(exCarica, "caricare i file"))
                                                       End Try
                                                   End Sub
            dialogo.Avvia()
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.CaricaDalComputer: " & ex.Message)
        End Try
    End Sub

    Private Function EseguiCarico(client As FilenClient, origini As List(Of String), cartella As String, usati As HashSet(Of String), op As OperazioneCloud) As String
        Dim errori As Integer = 0
        For i As Integer = 0 To origini.Count - 1
            op.ControllaPausa()
            Dim nome As String = NomeLibero(Path.GetFileName(origini(i).TrimEnd("\"c)), usati)
            usati.Add(nome)
            op.Imposta(CInt(i * 100 / origini.Count), nome)
            errori += CaricaUno(client, origini(i), cartella, nome, op)
        Next
        Return If(errori = 0, "", errori.ToString() & If(errori = 1, " file non si è caricato (Filen non accetta file vuoti).", " file non si sono caricati (Filen non accetta file vuoti)."))
    End Function

    Private Function CaricaUno(client As FilenClient, origine As String, cartella As String, nome As String, op As OperazioneCloud) As Integer
        op.ControllaPausa()
        Try
            If File.Exists(origine) Then
                client.CaricaFileAsync(nome, origine, 0, op.Token, cartella).GetAwaiter().GetResult()
                Return 0
            ElseIf Directory.Exists(origine) Then
                Dim nuova As String = client.CreaCartellaAsync(nome, cartella, op.Token).GetAwaiter().GetResult()
                Dim errori As Integer = 0
                For Each figlio As String In Directory.GetFileSystemEntries(origine)
                    errori += CaricaUno(client, figlio, nuova, Path.GetFileName(figlio), op)
                Next
                Return errori
            End If
        Catch exAnnullata As OperationCanceledException
            Throw
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.CaricaUno: " & ex.Message)
            Return 1
        End Try
        Return 0
    End Function

    ' ---------- Cestino ----------

    Private Async Sub CaricaCestino(Optional idDaEvidenziare As String = "", Optional ingresso As Boolean = False)
        Try
            InizioAttesa("Lettura del cestino in corso...")
            Dim elenco As List(Of FilenClient.FilenFile)
            Try
                elenco = Await _client.ElencaCestinoAsync(CancellationToken.None)
            Catch exLettura As Exception
                FineAttesa()
                _log.ScriviLog("MenuFilen.CaricaCestino lettura: " & exLettura.Message)
                NienteDaMostrare(TestoErrore(exLettura, "leggere il cestino"), ingresso, False)
                Return
            End Try
            FineAttesa()
            If elenco.Count = 0 Then
                NienteDaMostrare("Il cestino è vuoto.", ingresso, True)
                Return
            End If
            _vista = Vista.Cestino
            _cartella = ""
            _elementi.Clear()
            Prepara("Filen, Cestino")
            _lista.multiselezioneConsentita = True
            If elenco.Count = 0 Then _lista.aggiungiElemento("Il cestino è vuoto", "")
            For Each el As FilenClient.FilenFile In elenco.OrderByDescending(Function(x) x.Timestamp)
                Dim id As String = "t:" & el.Uuid
                _elementi(id) = el
                _lista.aggiungiElemento(el.Nome & If(el.EraCartella, ", cartella", ", " & Dimensione(el.Dimensione)) & If(Data(el.Timestamp) <> "", ", eliminato il " & Data(el.Timestamp), ""), id)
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
            _log.ScriviLog("MenuFilen.CaricaCestino: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private Sub MostraAzioniCestino(scelti As List(Of FilenClient.FilenFile))
        Try
            If scelti.Count = 0 Then Return
            Dim nome As String = If(scelti.Count = 1, scelti(0).Nome, scelti.Count.ToString() & " elementi")
            Dim m As New WGMenu()
            m.aggiungi("Ripristina " & nome, Async Sub(s As Object, e As EventArgs)
                                                  Try
                                                      InizioAttesa("Ripristino in corso...")
                                                      Dim errori As Integer = 0
                                                      For Each el As FilenClient.FilenFile In scelti
                                                          Try
                                                              Await _client.RipristinaVoceAsync(el, CancellationToken.None)
                                                          Catch exEl As Exception
                                                              errori += 1
                                                              _log.ScriviLog("MenuFilen.Ripristina: " & exEl.Message)
                                                          End Try
                                                      Next
                                                      FineAttesa()
                                                      Messaggio(If(errori = 0, "Ripristinato: " & nome & ".", errori.ToString() & " elementi non si sono ripristinati."))
                                                      CaricaCestino()
                                                  Catch exRip As Exception
                                                      FineAttesa()
                                                      _log.ScriviLog("MenuFilen.Ripristina: " & exRip.Message)
                                                  End Try
                                              End Sub)
            m.aggiungi("Elimina definitivamente " & nome, Sub(s As Object, e As EventArgs) ChiediEliminazioneDefinitiva(scelti))
            m.avvia("Cestino", True)
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.MostraAzioniCestino: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiediEliminazioneDefinitiva(scelti As List(Of FilenClient.FilenFile))
        Try
            If scelti.Count = 0 Then Return
            Dim nome As String = If(scelti.Count = 1, scelti(0).Nome, scelti.Count.ToString() & " elementi")
            WGDomanda.Chiedi("Vuoi eliminare per sempre " & nome & "? Non si può tornare indietro.", Sub()
                                                                                                          Dim client As FilenClient = _client
                                                                                                          Dim riusciti As New List(Of String)
                                                                                                          WGCentroDiControllo.GetInstance().AggiungiLavoroCloud("Eliminazione definitiva da Filen",
                                                                                                              Function(op As OperazioneCloud)
                                                                                                                  Dim errori As Integer = 0
                                                                                                                  For i As Integer = 0 To scelti.Count - 1
                                                                                                                      op.ControllaPausa()
                                                                                                                      op.Imposta(CInt(i * 100 / scelti.Count), scelti(i).Nome)
                                                                                                                      Try
                                                                                                                          client.EliminaPerSempreAsync(scelti(i), op.Token).GetAwaiter().GetResult()
                                                                                                                          riusciti.Add("t:" & scelti(i).Uuid)
                                                                                                                      Catch exAnnullata As OperationCanceledException
                                                                                                                          Throw
                                                                                                                      Catch exEl As Exception
                                                                                                                          errori += 1
                                                                                                                          _log.ScriviLog("MenuFilen.EliminaPerSempre: " & exEl.Message)
                                                                                                                      End Try
                                                                                                                  Next
                                                                                                                  Return If(errori = 0, "", errori.ToString() & " elementi non si sono eliminati.")
                                                                                                              End Function,
                                                                                                              "Eliminazione definitiva da Filen terminata.", Sub(esito As String) TogliDallaLista(riusciti))
                                                                                                      End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.ChiediEliminazioneDefinitiva: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiediSvuota()
        Try
            WGDomanda.Chiedi("Vuoi svuotare il cestino? Non si può tornare indietro.", Sub()
                                                                                           Dim client As FilenClient = _client
                                                                                           Dim tutti As List(Of String) = _elementi.Keys.ToList()
                                                                                           WGCentroDiControllo.GetInstance().AggiungiLavoroCloud("Svuotamento del cestino di Filen",
                                                                                               Function(op As OperazioneCloud)
                                                                                                   op.Imposta(0, "svuotamento in corso")
                                                                                                   Try
                                                                                                       client.SvuotaCestinoAsync(op.Token).GetAwaiter().GetResult()
                                                                                                       Return ""
                                                                                                   Catch exAnnullata As OperationCanceledException
                                                                                                       Throw
                                                                                                   Catch exSv As Exception
                                                                                                       Return TestoErrore(exSv, "svuotare il cestino")
                                                                                                   End Try
                                                                                               End Function,
                                                                                               "Il cestino di Filen è stato svuotato.", Sub(esito As String) If esito = "" Then TogliDallaLista(tutti))
                                                                                       End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuFilen.ChiediSvuota: " & ex.Message)
        End Try
    End Sub

End Class
