Imports System.IO
Imports wgcontrols
Imports WGOcr

''' <summary>
''' La configurazione dello scanner (menu Scanner, voce Configurazione; anche da Impostazioni, Applicazioni). Le voci hanno solo il nome e
''' ognuna apre l'elenco delle scelte con quella attuale già selezionata. Le voci dipendono da quello che lo scanner scelto sa fare: la
''' risoluzione e il colore compaiono solo se c'è più di una scelta, l'alimentatore solo se lo scanner ce l'ha.
''' </summary>
Public NotInheritable Class ConfigurazioneScanner

    Private Shared ReadOnly log As New Logger()
    Private Shared _selettoreCartella As SelettoreCartellaMusica

    ' L'identificativo della voce, in fondo all'elenco degli scanner, che aggiunge uno scanner in rete con l'indirizzo.
    Private Const IdAggiungiRete As String = "*aggiungi*"

    Private Sub New()
    End Sub

    Public Shared Async Sub Mostra()
        Try
            Await AssicuraCapacitaAsync()
            Dim menu As New WGMenu()
            menu.aggiungi(TestiOcr.ConfScanner, Sub() ScegliScanner(menu))
            menu.aggiungi(TestiOcr.ConfFormato, Sub() ScegliFormato())
            menu.aggiungi(TestiOcr.ConfCartella, Sub() ScegliCartella())
            AggiornaVoci(menu)
            menu.avvia(TestiOcr.MenuConfigurazione)
        Catch ex As Exception
            log.ScriviLog("ConfigurazioneScanner.Mostra: " & ex.ToString())
        End Try
    End Sub

    ''' <summary>Se c'è uno scanner scelto ma non si sa ancora cosa sa fare (scelto con una versione di prima), glielo si chiede.</summary>
    Private Shared Async Function AssicuraCapacitaAsync() As Task
        Try
            Dim scanner As DispositivoScanner = ImpostazioniScanner.ScannerPredefinito()
            If scanner Is Nothing OrElse ImpostazioniScanner.CapacitaSalvate() IsNot Nothing Then Return
            Dim capacita As CapacitaScanner = Await WGProcessoInCorso.EseguiAsync(TestiOcr.AttesaLeggoCapacita, Function() CapacitaScanner.LeggiAsync(scanner))
            ImpostazioniScanner.SalvaCapacita(capacita)
        Catch ex As Exception
            log.ScriviLog("ConfigurazioneScanner.AssicuraCapacitaAsync: " & ex.ToString())
        End Try
    End Function

    ''' <summary>Mette o toglie Risoluzione, Colore e Alimentatore secondo quello che sa fare lo scanner scelto.</summary>
    Private Shared Sub AggiornaVoci(menu As WGMenu)
        Try
            For Each voce As String In {TestiOcr.ConfRisoluzione, TestiOcr.ConfColore, TestiOcr.ConfAlimentatore}
                menu.RimuoviVoce(voce)
            Next
            If ImpostazioniScanner.ScannerPredefinito() Is Nothing Then Return
            Dim capacita As CapacitaScanner = If(ImpostazioniScanner.CapacitaSalvate(), CapacitaScanner.Comuni())
            Dim dopo As String = TestiOcr.ConfScanner
            If capacita.Risoluzioni.Count > 1 Then
                menu.AggiungiDopo(dopo, TestiOcr.ConfRisoluzione, Sub() ScegliRisoluzione())
                dopo = TestiOcr.ConfRisoluzione
            End If
            If capacita.Colori.Count > 1 Then
                menu.AggiungiDopo(dopo, TestiOcr.ConfColore, Sub() ScegliColore())
                dopo = TestiOcr.ConfColore
            End If
            If capacita.Alimentatore Then menu.AggiungiDopo(dopo, TestiOcr.ConfAlimentatore, Sub() ScegliAlimentatore())
        Catch ex As Exception
            log.ScriviLog("ConfigurazioneScanner.AggiornaVoci: " & ex.ToString())
        End Try
    End Sub

    ''' <summary>Un elenco di WinGabriel con la voce attuale già selezionata; alScelto riceve l'identificativo della voce scelta.</summary>
    Private Shared Sub Scegli(titolo As String, voci As List(Of KeyValuePair(Of String, String)), corrente As String, alScelto As Action(Of String))
        Try
            Dim lista As New WGMenuLista()
            lista.invioNonConsentito = False
            lista.multiselezioneConsentita = False
            lista.impostaTitolo(titolo)
            For Each voce As KeyValuePair(Of String, String) In voci
                lista.aggiungiElemento(voce.Value, voce.Key, voce.Key = corrente)
            Next
            AddHandler lista.escPremuto, Sub() lista.abbandona()
            AddHandler lista.ElementoSelezionato, Sub(id As String)
                                                       Try
                                                           lista.abbandona()
                                                           alScelto(id)
                                                       Catch exScelta As Exception
                                                           log.ScriviLog("ConfigurazioneScanner.Scegli (" & titolo & "): " & exScelta.ToString())
                                                       End Try
                                                   End Sub
            lista.avvia()
        Catch ex As Exception
            log.ScriviLog("ConfigurazioneScanner.Scegli: " & ex.ToString())
        End Try
    End Sub

    Private Shared Function Voci(ParamArray coppie As String()) As List(Of KeyValuePair(Of String, String))
        Dim elenco As New List(Of KeyValuePair(Of String, String))()
        For i As Integer = 0 To coppie.Length - 2 Step 2
            elenco.Add(New KeyValuePair(Of String, String)(coppie(i), coppie(i + 1)))
        Next
        Return elenco
    End Function

    ''' <summary>Cerca gli scanner e fa scegliere quello predefinito; poi aggiorna le voci secondo quello che sa fare.</summary>
    Private Shared Async Sub ScegliScanner(menu As WGMenu)
        Try
            Dim elenco As List(Of DispositivoScanner) = Await WGProcessoInCorso.EseguiAsync(TestiScanner.CercoScanner, Function() GestoreScanner.ElencaTuttiAsync())
            ScegliDaElenco(elenco, Sub(scelto As DispositivoScanner)
                                       MenuScanner.Messaggio(TestiScanner.ScannerScelto(scelto.NomeCompleto))
                                       AggiornaVoci(menu)
                                   End Sub)
        Catch ex As Exception
            log.ScriviLog("ConfigurazioneScanner.ScegliScanner: " & ex.ToString())
        End Try
    End Sub

    ''' <summary>
    ''' L'elenco degli scanner trovati, con in fondo la voce per aggiungere uno scanner in rete con l'indirizzo. Lo scanner scelto (o aggiunto)
    ''' diventa il predefinito, dopo avergli chiesto cosa sa fare; alScelto lo riceve.
    ''' </summary>
    Public Shared Sub ScegliDaElenco(elenco As List(Of DispositivoScanner), alScelto As Action(Of DispositivoScanner))
        Try
            Dim corrente As DispositivoScanner = ImpostazioniScanner.ScannerPredefinito()
            Dim elencoVoci As List(Of KeyValuePair(Of String, String)) = elenco.Select(Function(d) New KeyValuePair(Of String, String)(d.Codice, d.NomeCompleto)).ToList()
            elencoVoci.Add(New KeyValuePair(Of String, String)(IdAggiungiRete, TestiOcr.ConfAggiungiRete))
            Scegli(TestiOcr.ConfScanner, elencoVoci, If(corrente Is Nothing, "", corrente.Codice),
                   Sub(codice As String)
                       If codice = IdAggiungiRete Then
                           AggiungiScannerRete(alScelto)
                           Return
                       End If
                       Dim scelto As DispositivoScanner = elenco.FirstOrDefault(Function(d) d.Codice = codice)
                       If scelto IsNot Nothing Then ImpostaEContinua(scelto, alScelto)
                   End Sub)
        Catch ex As Exception
            log.ScriviLog("ConfigurazioneScanner.ScegliDaElenco: " & ex.ToString())
        End Try
    End Sub

    ''' <summary>Chiede allo scanner cosa sa fare, lo rende predefinito e continua.</summary>
    Friend Shared Async Sub ImpostaEContinua(scanner As DispositivoScanner, alScelto As Action(Of DispositivoScanner))
        Try
            Dim capacita As CapacitaScanner = Await WGProcessoInCorso.EseguiAsync(TestiOcr.AttesaLeggoCapacita, Function() CapacitaScanner.LeggiAsync(scanner))
            ImpostazioniScanner.ImpostaScannerPredefinito(scanner, capacita)
            If Not capacita.Lette Then MenuScanner.Messaggio(TestiOcr.MsgCapacitaNonLette)
            alScelto(scanner)
        Catch ex As Exception
            log.ScriviLog("ConfigurazioneScanner.ImpostaEContinua: " & ex.ToString())
        End Try
    End Sub

    Private Shared Sub ScegliRisoluzione()
        Try
            Dim capacita As CapacitaScanner = If(ImpostazioniScanner.CapacitaSalvate(), CapacitaScanner.Comuni())
            Dim elencoVoci As List(Of KeyValuePair(Of String, String)) = capacita.Risoluzioni.Select(Function(r) New KeyValuePair(Of String, String)(r.ToString(), TestiScanner.PuntiPerPollice(r))).ToList()
            Scegli(TestiOcr.ConfRisoluzione, elencoVoci, ImpostazioniScanner.Risoluzione.ToString(),
                   Sub(id As String)
                       ImpostazioniScanner.Risoluzione = CInt(id)
                       MenuScanner.Messaggio(TestiScanner.RisoluzioneImpostata(CInt(id)))
                   End Sub)
        Catch ex As Exception
            log.ScriviLog("ConfigurazioneScanner.ScegliRisoluzione: " & ex.ToString())
        End Try
    End Sub

    Private Shared Sub ScegliColore()
        Try
            Dim capacita As CapacitaScanner = If(ImpostazioniScanner.CapacitaSalvate(), CapacitaScanner.Comuni())
            Dim tutte As List(Of KeyValuePair(Of String, String)) = Voci("colori", TestiScanner.Colori, "grigi", TestiScanner.Grigi, "biancoenero", TestiScanner.BiancoENero)
            Scegli(TestiOcr.ConfColore, tutte.Where(Function(v) capacita.Colori.Contains(v.Key)).ToList(), ImpostazioniScanner.Colore,
                   Sub(id As String)
                       ImpostazioniScanner.Colore = id
                       MenuScanner.Messaggio(TestiScanner.ColoreImpostato(id))
                   End Sub)
        Catch ex As Exception
            log.ScriviLog("ConfigurazioneScanner.ScegliColore: " & ex.ToString())
        End Try
    End Sub

    ''' <summary>Con l'alimentatore attivato si prendono tutti i fogli messi nell'alimentatore; disattivato, il foglio sul piano di vetro.</summary>
    Private Shared Sub ScegliAlimentatore()
        Try
            Scegli(TestiOcr.ConfAlimentatore, Voci("si", "Attivato", "no", "Disattivato"), If(ImpostazioniScanner.DaAlimentatore, "si", "no"),
                   Sub(id As String)
                       ImpostazioniScanner.DaAlimentatore = (id = "si")
                       MenuScanner.Messaggio(If(id = "si", TestiScanner.AlimentatoreAttivato, TestiScanner.AlimentatoreDisattivato))
                   End Sub)
        Catch ex As Exception
            log.ScriviLog("ConfigurazioneScanner.ScegliAlimentatore: " & ex.ToString())
        End Try
    End Sub

    Private Shared Sub ScegliFormato()
        Try
            Scegli(TestiOcr.ConfFormato, Voci("pdf", "PDF", "png", "PNG", "jpg", "JPEG"), ImpostazioniScanner.Formato,
                   Sub(id As String)
                       ImpostazioniScanner.Formato = id
                       MenuScanner.Messaggio(TestiScanner.FormatoImpostato(ImpostazioniScanner.NomeFormato(id)))
                   End Sub)
        Catch ex As Exception
            log.ScriviLog("ConfigurazioneScanner.ScegliFormato: " & ex.ToString())
        End Try
    End Sub

    Private Shared Sub ScegliCartella()
        Try
            _selettoreCartella = New SelettoreCartellaMusica()
            _selettoreCartella.Scegli(Sub(cartella As String)
                                          ImpostazioniScanner.Cartella = cartella
                                          MenuScanner.Messaggio(TestiScanner.CartellaImpostata(cartella))
                                      End Sub)
        Catch ex As Exception
            log.ScriviLog("ConfigurazioneScanner.ScegliCartella: " & ex.ToString())
        End Try
    End Sub

    ''' <summary>Uno scanner in rete che non si trova da solo: si scrive l'indirizzo, si controlla che risponda e diventa lo scanner scelto.</summary>
    Private Shared Sub AggiungiScannerRete(alScelto As Action(Of DispositivoScanner))
        Try
            AiutoRevisione.ChiediTesto(TestiOcr.CampoIndirizzo, "",
                Async Sub(testo As String)
                    Try
                        If String.IsNullOrWhiteSpace(testo) Then Return
                        Dim indirizzo As String = testo.Trim()
                        Dim trovato As DispositivoScanner = Await WGProcessoInCorso.EseguiAsync(TestiScanner.ControlloIndirizzo(indirizzo), Function() ScannerRete.Verifica(indirizzo))
                        If trovato Is Nothing Then
                            MenuScanner.Messaggio(TestiScanner.IndirizzoSenzaScanner(indirizzo))
                            Return
                        End If
                        ImpostazioniScanner.AggiungiScannerRete(trovato)
                        ImpostaEContinua(trovato, alScelto)
                    Catch exVerifica As Exception
                        log.ScriviLog("ConfigurazioneScanner.AggiungiScannerRete (verifica): " & exVerifica.ToString())
                    End Try
                End Sub)
        Catch ex As Exception
            log.ScriviLog("ConfigurazioneScanner.AggiungiScannerRete: " & ex.ToString())
        End Try
    End Sub

End Class
