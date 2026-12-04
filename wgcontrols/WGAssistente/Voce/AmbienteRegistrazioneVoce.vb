Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports wgcontrols

''' <summary>
''' L'ambiente della registrazione guidata della voce (Impostazioni, Assistente, Registra la tua voce), costruito come quello dei giochi: uno
''' schermo disegnato a mano (SchermoRegistrazioneVoce) collegato al contenitore di WinGabriel. Come con Siri sull'iPhone, l'utente dice la
''' parola di attivazione alcune volte e poi alcuni comandi di esempio; da queste prese il programma ricava l'impronta della sua voce
''' (ImprontaVoce) e da quel momento l'assistente risponde solo a lui. Non si addestra nessun modello.
'''  - Ogni passo comincia con un annuncio: il testo si vede sullo schermo e la sintesi vocale lo legge. La registrazione parte solo quando
'''    la sintesi ha finito di parlare, con un segnale sonoro, e finisce da sola quando l'utente smette di parlare.
'''  - Durante la registrazione l'assistente vocale resta fermo (AssistenteVocale.RegistrazioneVoceInCorso): non si attiva e non ascolta.
'''  - Dopo ogni presa si dice (a voce e sullo schermo) cosa si è capito. Una chiamata che non si riconosce si ripete fino a tre volte.
'''  - Con Esc si esce in qualunque momento; la voce già registrata resta com'è.
''' </summary>
Friend NotInheritable Class AmbienteRegistrazioneVoce

    Private Shared ReadOnly log As New Logger()
    Private Shared _inCorso As Boolean = False

    Private Const PROVE_CHIAMATA As Integer = 5
    Private Const TENTATIVI_PER_PROVA As Integer = 3
    Private Const SECONDI_ATTESA_VOCE As Integer = 7
    Private Const SECONDI_MASSIMI_PRESA As Integer = 7
    Private Const MS_SILENZIO_FINE As Integer = 900
    Private Const BYTE_PER_MS As Integer = 32       ' 16000 campioni al secondo, 2 byte l'uno

    Private Class EsempioComando
        Public Testo As String
        Public Atteso As TipoComandoVocale
    End Class

    Private Class Presa
        Public Pcm As Byte()
        Public Testo As String = ""
        Public Sequenza As Single()()
        Public Campione As ImprontaVoce.Campione
        Public Riconosciuta As Boolean
        Public Esempio As EsempioComando
    End Class

    Private _schermo As SchermoRegistrazioneVoce
    Private _annullato As Boolean
    Private _attesaTasto As TaskCompletionSource(Of Keys)
    Private _fineRegistrazione As TaskCompletionSource(Of Boolean)
    Private _sintesiIniziata As TaskCompletionSource(Of Boolean)
    Private _sintesiFinita As TaskCompletionSource(Of Boolean)
    Private _passo As Integer
    Private _esito As Integer       ' 0 annullata, 1 completata, 3 messaggio già mostrato

    ''' <summary>
    ''' Si chiama dal menu delle impostazioni (Attiva o Calibra il riconoscimento della voce dell'utente): apre l'ambiente della registrazione.
    ''' Alla fine il riconoscimento è attivo e un messaggio lo conferma.
    ''' </summary>
    Public Shared Async Sub Avvia(ricalibra As Boolean)
        Try
            If _inCorso Then Return
            _inCorso = True
            Try
                Dim ambiente As New AmbienteRegistrazioneVoce()
                Await ambiente.EseguiAsync()
                Select Case ambiente._esito
                    Case 0
                        Messaggio(TestiRegistrazioneVoce.Testo("msg_annullata"))
                    Case 1
                        AssistenteVocale.ImpostaVoceUtente(True)
                        Messaggio(TestiRegistrazioneVoce.Testo(If(ricalibra, "msg_calibrato", "msg_attivato")))
                End Select
            Finally
                _inCorso = False
            End Try
        Catch ex As Exception
            log.ScriviLog("AmbienteRegistrazioneVoce.Avvia: " & ex.ToString())
            _inCorso = False
        End Try
    End Sub

    Private Shared Sub Messaggio(testo As String)
        Try
            Dim m As New WGMessaggi()
            m.Messaggio(testo)
            m.ShowDialog()
        Catch ex As Exception
            log.ScriviLog("AmbienteRegistrazioneVoce.Messaggio: " & ex.Message)
        End Try
    End Sub

    Private Shared Function EsempiComandi() As List(Of EsempioComando)
        Dim l As New List(Of EsempioComando)()
        l.Add(New EsempioComando With {.Testo = "che ore sono", .Atteso = TipoComandoVocale.OraData})
        l.Add(New EsempioComando With {.Testo = "leggi la posta", .Atteso = TipoComandoVocale.LeggiPosta})
        l.Add(New EsempioComando With {.Testo = "che tempo fa domani", .Atteso = TipoComandoVocale.Meteo})
        l.Add(New EsempioComando With {.Testo = "metti radio uno", .Atteso = TipoComandoVocale.AscoltaRadio})
        l.Add(New EsempioComando With {.Testo = "apri l'agenda", .Atteso = TipoComandoVocale.ApriSezione})
        Return l
    End Function

    ' ------------------------------------------------------------------ svolgimento
    Private Async Function EseguiAsync() As Task
        Dim parola As AssistenteVocale.ParolaAttivazione = AssistenteVocale.ParolaImpostata()
        If parola = AssistenteVocale.ParolaAttivazione.HeyJarvis Then
            _esito = 3
            Messaggio(TestiRegistrazioneVoce.Testo("msg_parola_non_adatta"))
            Return
        End If
        If Not ImprontaVoce.ModelliPresenti() Then
            _esito = 3
            Messaggio(TestiRegistrazioneVoce.Testo("msg_manca_modelli"))
            Return
        End If

        Dim nomeParola As String = AssistenteVocale.DescrizioneParola(parola)
        Dim esempi As List(Of EsempioComando) = EsempiComandi()
        Dim prese As New List(Of Presa)()
        Dim completata As Boolean = False

        Dim contenitore As WGContenitore = WGContenitore.Istanza
        If contenitore IsNot Nothing Then contenitore.ApriComeNuovaApplicazione(TestiRegistrazioneVoce.Testo("titolo"))
        _schermo = New SchermoRegistrazioneVoce()
        _schermo.Titolo = TestiRegistrazioneVoce.Testo("titolo")
        AddHandler _schermo.Tasto, AddressOf AlTasto
        _schermo.ImpostaPassi(PROVE_CHIAMATA + esempi.Count)
        _schermo.Aiuto = TestiRegistrazioneVoce.Testo("aiuto")
        _schermo.Avvia()
        AssistenteVocale.RegistrazioneVoceInCorso = True
        Try
            Dim intro As String = TestiRegistrazioneVoce.Testo("intro", "parola", nomeParola)
            Await AnnunciaAsync(intro)
            If _annullato Then Return
            _schermo.Fase = FaseRegistrazioneVoce.Attesa
            _schermo.Stato = ""
            _schermo.Istruzione = TestiRegistrazioneVoce.Testo("istruzione_inizio")
            If (Await AspettaTastoAsync()) = Keys.Escape OrElse _annullato Then Return
            _schermo.Istruzione = ""

            ' ---- la parola di attivazione
            For i As Integer = 1 To PROVE_CHIAMATA
                _passo = i
                _schermo.ImpostaPasso(i)
                Dim p As Presa = Await ProvaChiamataAsync(i, nomeParola)
                If _annullato Then Return
                If p IsNot Nothing Then prese.Add(p)
            Next

            ' ---- i comandi di esempio
            For k As Integer = 0 To esempi.Count - 1
                _passo = PROVE_CHIAMATA + k + 1
                _schermo.ImpostaPasso(_passo)
                Dim p As Presa = Await ProvaComandoAsync(k + 1, esempi.Count, nomeParola, esempi(k))
                If _annullato Then Return
                If p IsNot Nothing Then prese.Add(p)
            Next

            ' ---- l'impronta
            _schermo.Fase = FaseRegistrazioneVoce.Elaborazione
            _schermo.Stato = TestiRegistrazioneVoce.Testo("stato_impronta")
            Dim frasi As New List(Of Single()())
            Dim campioni As New List(Of ImprontaVoce.Campione)
            For Each p As Presa In prese
                If p.Campione IsNot Nothing Then campioni.Add(p.Campione)
            Next
            For Each p As Presa In prese
                If p.Sequenza IsNot Nothing AndAlso p.Pcm IsNot Nothing AndAlso p.Pcm.Length > 0 AndAlso p.Riconosciuta Then frasi.Add(p.Sequenza)
            Next
            Dim profilo As ImprontaVoce.Profilo = Await Task.Run(Function() ImprontaVoce.Costruisci(frasi, campioni))
            If profilo IsNot Nothing Then profilo.Parola = AssistenteVocale.NomeParolaRegistrata()
            ' l'adattamento alla voce: si prova la registrazione in tutti i modi e si tiene quello che capisce meglio
            Dim motoreScelto As String = ""
            If profilo IsNot Nothing Then
                Dim chiamate As New List(Of Byte())
                Dim comandi As New List(Of Byte())
                Dim attesi As New List(Of TipoComandoVocale)
                Dim frasiAttese As New List(Of String)
                For Each p As Presa In prese
                    If p.Pcm Is Nothing OrElse p.Pcm.Length = 0 Then Continue For
                    If p.Esempio Is Nothing Then
                        If p.Riconosciuta Then chiamate.Add(p.Pcm)
                    Else
                        comandi.Add(p.Pcm)
                        attesi.Add(p.Esempio.Atteso)
                        frasiAttese.Add(p.Esempio.Testo)
                    End If
                Next
                Await Task.Run(Sub() AssistenteVocale.AdattaAllaVoce(chiamate, comandi, attesi, frasiAttese, motoreScelto))
            End If
            _schermo.Fase = FaseRegistrazioneVoce.Fine
            _schermo.Stato = ""
            If profilo Is Nothing Then
                Await AnnunciaAsync(TestiRegistrazioneVoce.Testo("fine_poche_prese"))
            Else
                ImprontaVoce.Salva(profilo)
                completata = True
                Dim finale As String = TestiRegistrazioneVoce.Testo("fine_ok", "parola", nomeParola)
                If motoreScelto <> "" Then finale &= " " & TestiRegistrazioneVoce.Testo("fine_motore", "motore", motoreScelto)
                Await AnnunciaAsync(finale)
            End If
            _schermo.Fase = FaseRegistrazioneVoce.Fine
            _schermo.Istruzione = TestiRegistrazioneVoce.Testo("istruzione_fine")
            Await AspettaTastoAsync()
            If completata Then _esito = 1
        Catch ex As Exception
            log.ScriviLog("AmbienteRegistrazioneVoce.EseguiAsync: " & ex.ToString())
            _esito = 3
            Messaggio(TestiRegistrazioneVoce.Testo("msg_errore"))
        Finally
            Try
                AssistenteVocale.RegistrazioneVoceInCorso = False
                ImprontaVoce.Rilascia()
                AssistenteVocale.RilasciaRiconoscimentoRegistrazione()
                Try
                    sintesivocale.GetInstance().FermaVoce()
                Catch exVoce As Exception
                    log.ScriviLog("AmbienteRegistrazioneVoce.EseguiAsync (voce): " & exVoce.Message)
                End Try
                If _schermo IsNot Nothing Then
                    RemoveHandler _schermo.Tasto, AddressOf AlTasto
                    _schermo.Chiudi()
                End If
            Catch exFine As Exception
                log.ScriviLog("AmbienteRegistrazioneVoce.EseguiAsync (chiusura): " & exFine.Message)
            End Try
        End Try
    End Function

    Private Sub AlTasto(codice As Keys)
        Try
            If codice = Keys.Escape Then
                _annullato = True
                Dim t As TaskCompletionSource(Of Keys) = _attesaTasto
                If t IsNot Nothing Then t.TrySetResult(Keys.Escape)
                Dim r As TaskCompletionSource(Of Boolean) = _fineRegistrazione
                If r IsNot Nothing Then r.TrySetResult(False)
                Dim s As TaskCompletionSource(Of Boolean) = _sintesiFinita
                If s IsNot Nothing Then s.TrySetResult(True)
                Dim i As TaskCompletionSource(Of Boolean) = _sintesiIniziata
                If i IsNot Nothing Then i.TrySetResult(True)
            ElseIf codice = Keys.Enter Then
                Dim t As TaskCompletionSource(Of Keys) = _attesaTasto
                If t IsNot Nothing Then t.TrySetResult(Keys.Enter)
            End If
        Catch ex As Exception
            log.ScriviLog("AmbienteRegistrazioneVoce.AlTasto: " & ex.Message)
        End Try
    End Sub

    Private Async Function AspettaTastoAsync() As Task(Of Keys)
        _attesaTasto = New TaskCompletionSource(Of Keys)()
        Dim tasto As Keys = Await _attesaTasto.Task
        _attesaTasto = Nothing
        Return tasto
    End Function

    ' ------------------------------------------------------------------ annunci: testo sullo schermo, voce, e poi si prosegue
    Private Sub StatoParlatoCambiato(staParlando As Boolean)
        Try
            If staParlando Then
                Dim i As TaskCompletionSource(Of Boolean) = _sintesiIniziata
                If i IsNot Nothing Then i.TrySetResult(True)
            Else
                Dim f As TaskCompletionSource(Of Boolean) = _sintesiFinita
                If f IsNot Nothing Then f.TrySetResult(True)
            End If
        Catch ex As Exception
            log.ScriviLog("AmbienteRegistrazioneVoce.StatoParlatoCambiato: " & ex.Message)
        End Try
    End Sub

    ''' <summary>
    ''' Scrive il testo sullo schermo, lo fa leggere dalla sintesi e torna solo quando la sintesi ha finito: il passo dopo (di solito la
    ''' registrazione) non parte mai mentre la voce sta ancora parlando.
    ''' </summary>
    Private Async Function AnnunciaAsync(testo As String) As Task
        Dim voce As sintesivocale = Nothing
        Try
            _schermo.Annuncio = testo
            _schermo.Fase = FaseRegistrazioneVoce.Annuncio
            _schermo.Stato = TestiRegistrazioneVoce.Testo("stato_annuncio")
            _schermo.Livello = 0.0F
            voce = sintesivocale.GetInstance()
            _sintesiIniziata = New TaskCompletionSource(Of Boolean)()
            _sintesiFinita = New TaskCompletionSource(Of Boolean)()
            AddHandler voce.OnStatoParlatoCambiato, AddressOf StatoParlatoCambiato
            voce.LeggiTesto(testo)
            ' la voce deve cominciare entro un paio di secondi; se non comincia (voce muta o assente) si aspetta un tempo proporzionale al testo
            Dim prima As Task = Await Task.WhenAny(_sintesiIniziata.Task, Task.Delay(2500))
            If prima Is _sintesiIniziata.Task Then
                Await Task.WhenAny(_sintesiFinita.Task, Task.Delay(8000 + testo.Length * 110))
            Else
                Await Task.WhenAny(_sintesiFinita.Task, Task.Delay(Math.Min(6000, 500 + testo.Length * 60)))
            End If
            ' un attimo di pausa, perché la coda della voce non finisca nella registrazione
            If Not _annullato Then Await Task.Delay(400)
        Catch ex As Exception
            log.ScriviLog("AmbienteRegistrazioneVoce.AnnunciaAsync: " & ex.Message)
        Finally
            Try
                If voce IsNot Nothing Then RemoveHandler voce.OnStatoParlatoCambiato, AddressOf StatoParlatoCambiato
            Catch exRimozione As Exception
                log.ScriviLog("AmbienteRegistrazioneVoce.AnnunciaAsync (rimozione): " & exRimozione.Message)
            End Try
        End Try
    End Function

    ' ------------------------------------------------------------------ una presa
    Private Shared Function Rms(buffer As Byte(), quanti As Integer) As Double
        Dim somma As Double = 0.0
        Dim n As Integer = quanti \ 2
        If n <= 0 Then Return 0.0
        For i As Integer = 0 To n - 1
            Dim v As Double = BitConverter.ToInt16(buffer, i * 2)
            somma += v * v
        Next
        Return Math.Sqrt(somma / n)
    End Function

    ''' <summary>Registra dal microfono finché l'utente parla e poi smette; Nothing se non si è sentito niente o si è premuto Esc.</summary>
    Private Async Function RegistraAsync() As Task(Of Byte())
        Dim dati As New List(Of Byte)()
        Dim bloccoDati As New Object()
        Dim rumoreSomma As Double = 0.0
        Dim rumoreN As Integer = 0
        Dim soglia As Double = 500.0
        Dim inizioVoce As Integer = -1
        Dim ultimaVoce As Integer = 0
        Dim microfono As NAudio.Wave.WaveInEvent = Nothing
        _fineRegistrazione = New TaskCompletionSource(Of Boolean)()
        Dim fine As TaskCompletionSource(Of Boolean) = _fineRegistrazione
        Try
            Try
                WGAudio.AttivaMicrofonoPredefinitoSeChiuso()
            Catch exAttivazione As Exception
                log.ScriviLog("AmbienteRegistrazioneVoce.RegistraAsync (attivazione microfono): " & exAttivazione.Message)
            End Try
            microfono = New NAudio.Wave.WaveInEvent()
            microfono.DeviceNumber = -1
            microfono.WaveFormat = New NAudio.Wave.WaveFormat(16000, 16, 1)
            microfono.BufferMilliseconds = 50
            Dim schermo As SchermoRegistrazioneVoce = _schermo
            AddHandler microfono.DataAvailable,
                Sub(sender As Object, e As NAudio.Wave.WaveInEventArgs)
                    Try
                        If e.BytesRecorded <= 0 Then Return
                        Dim livello As Double = Rms(e.Buffer, e.BytesRecorded)
                        SyncLock bloccoDati
                            Dim prima As Integer = dati.Count
                            For i As Integer = 0 To e.BytesRecorded - 1
                                dati.Add(e.Buffer(i))
                            Next
                            Dim ms As Integer = dati.Count \ BYTE_PER_MS
                            If ms <= 300 Then
                                ' i primi 300 millisecondi dicono quanto è rumorosa la stanza
                                rumoreSomma += livello
                                rumoreN += 1
                                soglia = Math.Max(450.0, Math.Min(2500.0, rumoreSomma / rumoreN * 3.0))
                            Else
                                If livello > soglia Then
                                    If inizioVoce < 0 Then inizioVoce = prima
                                    ultimaVoce = dati.Count
                                ElseIf inizioVoce >= 0 AndAlso (dati.Count - ultimaVoce) \ BYTE_PER_MS > MS_SILENZIO_FINE Then
                                    fine.TrySetResult(True)
                                End If
                                If inizioVoce < 0 AndAlso ms > SECONDI_ATTESA_VOCE * 1000 Then fine.TrySetResult(False)
                                If ms > SECONDI_MASSIMI_PRESA * 1000 Then fine.TrySetResult(True)
                            End If
                        End SyncLock
                        Dim valore As Single = CSng(Math.Min(1.0, livello / 6000.0))
                        If schermo IsNot Nothing AndAlso schermo.IsHandleCreated AndAlso Not schermo.IsDisposed Then
                            schermo.BeginInvoke(New MethodInvoker(Sub() schermo.Livello = valore))
                        End If
                    Catch exDati As Exception
                        log.ScriviLog("AmbienteRegistrazioneVoce.RegistraAsync (dati): " & exDati.Message)
                    End Try
                End Sub
            microfono.StartRecording()
            Dim completata As Boolean = Await fine.Task
            Try
                microfono.StopRecording()
            Catch exStop As Exception
                log.ScriviLog("AmbienteRegistrazioneVoce.RegistraAsync (stop): " & exStop.Message)
            End Try
            _fineRegistrazione = Nothing
            If _annullato OrElse Not completata Then Return Nothing
            SyncLock bloccoDati
                If inizioVoce < 0 Then Return Nothing
                Dim da As Integer = Math.Max(0, inizioVoce - 200 * BYTE_PER_MS)
                Dim a As Integer = Math.Min(dati.Count, ultimaVoce + 300 * BYTE_PER_MS)
                da -= da Mod 2
                a -= a Mod 2
                If a - da < 300 * BYTE_PER_MS Then Return Nothing
                Return dati.GetRange(da, a - da).ToArray()
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("AmbienteRegistrazioneVoce.RegistraAsync: " & ex.Message)
            Return Nothing
        Finally
            _fineRegistrazione = Nothing
            Try
                If microfono IsNot Nothing Then microfono.Dispose()
            Catch exFine As Exception
                log.ScriviLog("AmbienteRegistrazioneVoce.RegistraAsync (rilascio): " & exFine.Message)
            End Try
            Try
                If _schermo IsNot Nothing AndAlso Not _schermo.IsDisposed Then _schermo.Livello = 0.0F
            Catch exLivello As Exception
                log.ScriviLog("AmbienteRegistrazioneVoce.RegistraAsync (livello): " & exLivello.Message)
            End Try
        End Try
    End Function

    ''' <summary>Il segnale di inizio registrazione, poi la registrazione vera e propria.</summary>
    Private Async Function AscoltaAsync() As Task(Of Byte())
        Try
            _schermo.Fase = FaseRegistrazioneVoce.Ascolto
            _schermo.Stato = TestiRegistrazioneVoce.Testo("stato_ascolto")
            Try
                Console.Beep(880, 140)
            Catch exBeep As Exception
                log.ScriviLog("AmbienteRegistrazioneVoce.AscoltaAsync (segnale): " & exBeep.Message)
            End Try
            Await Task.Delay(120)
            If _annullato Then Return Nothing
            Return Await RegistraAsync()
        Catch ex As Exception
            log.ScriviLog("AmbienteRegistrazioneVoce.AscoltaAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ' Il lavoro di una presa (riconoscimento, impronte, timbro) fuori dall'interfaccia.
    Private Shared Function Analizza(pcm As Byte(), controllaChiamata As Boolean) As Presa
        Dim p As New Presa With {.Pcm = pcm}
        Try
            Dim alternative As String = ""
            p.Testo = AssistenteVocale.TrascriviPerRegistrazione(pcm, alternative)
            p.Riconosciuta = Not controllaChiamata OrElse If(alternative = "", AssistenteVocale.ChiamataInTesto(p.Testo), AssistenteVocale.ChiamataInAlternative(alternative))
            p.Sequenza = ImprontaVoce.Sequenza(pcm)
            p.Campione = ImprontaVoce.NuovoCampione(pcm, False)
        Catch ex As Exception
            log.ScriviLog("AmbienteRegistrazioneVoce.Analizza: " & ex.Message)
        End Try
        Return p
    End Function

    Private Shared Function TestoSentito(p As Presa) As String
        Dim t As String = If(p.Testo, "").Trim()
        Return If(t = "", "niente di comprensibile", t)
    End Function

    Private Async Function ProvaChiamataAsync(numero As Integer, nomeParola As String) As Task(Of Presa)
        Dim ultima As Presa = Nothing
        For tentativo As Integer = 1 To TENTATIVI_PER_PROVA
            Dim annuncio As String = If(tentativo = 1,
                TestiRegistrazioneVoce.Testo("prova_chiamata", "n", numero.ToString(), "tot", PROVE_CHIAMATA.ToString(), "parola", nomeParola),
                TestiRegistrazioneVoce.Testo("prova_chiamata_ripetizione", "parola", nomeParola))
            Await AnnunciaAsync(annuncio)
            If _annullato Then Return Nothing
            Dim pcm As Byte() = Await AscoltaAsync()
            If _annullato Then Return Nothing
            If pcm Is Nothing Then
                _schermo.AggiungiRisultato(TestiRegistrazioneVoce.Testo("risultato_non_sentito", "n", numero.ToString()), False)
                Await AnnunciaAsync(TestiRegistrazioneVoce.Testo("non_sentito"))
                If _annullato Then Return Nothing
                Continue For
            End If
            _schermo.Fase = FaseRegistrazioneVoce.Elaborazione
            _schermo.Stato = TestiRegistrazioneVoce.Testo("stato_elaborazione")
            Dim p As Presa = Await Task.Run(Function() Analizza(pcm, True))
            If _annullato Then Return Nothing
            If p.Sequenza Is Nothing OrElse p.Campione Is Nothing Then
                _schermo.AggiungiRisultato(TestiRegistrazioneVoce.Testo("risultato_breve", "n", numero.ToString()), False)
                Await AnnunciaAsync(TestiRegistrazioneVoce.Testo("troppo_breve"))
                If _annullato Then Return Nothing
                Continue For
            End If
            ultima = p
            If p.Riconosciuta Then
                _schermo.AggiungiRisultato(TestiRegistrazioneVoce.Testo("risultato_chiamata_ok", "n", numero.ToString(), "testo", TestoSentito(p)), True)
                _schermo.SegnaEsitoPasso(True)
                Await AnnunciaAsync(TestiRegistrazioneVoce.Testo("chiamata_ok", "testo", If(p.Testo.Trim() = "", nomeParola, p.Testo.Trim())))
                Return p
            End If
            _schermo.AggiungiRisultato(TestiRegistrazioneVoce.Testo("risultato_chiamata_no", "n", numero.ToString(), "testo", TestoSentito(p), "parola", nomeParola), False)
            If tentativo < TENTATIVI_PER_PROVA Then
                Await AnnunciaAsync(TestiRegistrazioneVoce.Testo("chiamata_non_riconosciuta", "parola", nomeParola, "testo", TestoSentito(p)))
                If _annullato Then Return Nothing
            End If
        Next
        ' dopo tre tentativi si tiene l'ultima presa, segnata come non riconosciuta: la sua impronta non entra tra le frasi
        _schermo.SegnaEsitoPasso(False)
        Await AnnunciaAsync(TestiRegistrazioneVoce.Testo("passiamo_avanti"))
        If ultima IsNot Nothing Then ultima.Riconosciuta = False
        Return ultima
    End Function

    Private Async Function ProvaComandoAsync(numero As Integer, totale As Integer, nomeParola As String, esempio As EsempioComando) As Task(Of Presa)
        For tentativo As Integer = 1 To 2
            Dim annuncio As String = If(tentativo = 1,
                TestiRegistrazioneVoce.Testo("esempio", "n", numero.ToString(), "tot", totale.ToString(), "parola", nomeParola, "frase", esempio.Testo),
                TestiRegistrazioneVoce.Testo("esempio_ripetizione", "parola", nomeParola, "frase", esempio.Testo))
            Await AnnunciaAsync(annuncio)
            If _annullato Then Return Nothing
            Dim pcm As Byte() = Await AscoltaAsync()
            If _annullato Then Return Nothing
            If pcm Is Nothing Then
                _schermo.AggiungiRisultato(TestiRegistrazioneVoce.Testo("risultato_non_sentito", "n", numero.ToString()).Replace("Prova", "Esempio"), False)
                Await AnnunciaAsync(TestiRegistrazioneVoce.Testo("non_sentito"))
                If _annullato Then Return Nothing
                Continue For
            End If
            _schermo.Fase = FaseRegistrazioneVoce.Elaborazione
            _schermo.Stato = TestiRegistrazioneVoce.Testo("stato_elaborazione")
            Dim p As Presa = Await Task.Run(Function() Analizza(pcm, False))
            If _annullato Then Return Nothing
            If p.Campione Is Nothing Then
                _schermo.AggiungiRisultato(TestiRegistrazioneVoce.Testo("risultato_breve", "n", numero.ToString()).Replace("Prova", "Esempio"), False)
                Await AnnunciaAsync(TestiRegistrazioneVoce.Testo("troppo_breve"))
                If _annullato Then Return Nothing
                Continue For
            End If
            ' questa presa serve solo per il timbro della voce: la sua sequenza non entra tra le frasi della chiamata
            p.Sequenza = Nothing
            p.Esempio = esempio
            Dim frase As String = ""
            Dim comando As ComandoVocale = AssistenteVocale.InterpretaPerRegistrazione(p.Testo, frase)
            Dim capito As Boolean = comando IsNot Nothing AndAlso comando.Tipo = esempio.Atteso
            If capito Then
                _schermo.AggiungiRisultato(TestiRegistrazioneVoce.Testo("risultato_esempio_ok", "n", numero.ToString(), "frase", frase), True)
                _schermo.SegnaEsitoPasso(True)
                Await AnnunciaAsync(TestiRegistrazioneVoce.Testo("esempio_capito", "frase", frase))
            Else
                _schermo.AggiungiRisultato(TestiRegistrazioneVoce.Testo("risultato_esempio_no", "n", numero.ToString(), "testo", TestoSentito(p)), False)
                _schermo.SegnaEsitoPasso(False)
                If frase = "" Then
                    Await AnnunciaAsync(TestiRegistrazioneVoce.Testo("esempio_nessun_testo"))
                Else
                    Await AnnunciaAsync(TestiRegistrazioneVoce.Testo("esempio_non_capito", "frase", frase))
                End If
            End If
            Return p
        Next
        _schermo.SegnaEsitoPasso(False)
        Return Nothing
    End Function

End Class
