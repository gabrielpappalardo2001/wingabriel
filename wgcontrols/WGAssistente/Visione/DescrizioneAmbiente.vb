Imports wgcontrols

''' <summary>Che cosa si vuole sapere dalla foto.</summary>
Public Enum TipoDescrizione
    ''' <summary>"Cosa c'è davanti a me?": una descrizione breve.</summary>
    Davanti
    ''' <summary>"Mi descrivi l'ambiente?", "Cosa c'è intorno a me?": una descrizione completa.</summary>
    Ambiente
    ''' <summary>"Che cos'è questo?": l'oggetto mostrato alla fotocamera.</summary>
    Oggetto
    ''' <summary>"Di che colore è questo?": il colore dell'oggetto mostrato.</summary>
    Colore
End Enum

''' <summary>
''' La descrizione dell'ambiente e degli oggetti per l'assistente vocale: scatta una foto e la fa descrivere. Con l'elaborazione dei comandi
''' affidata a Gemini descrive Gemini (se non risponde, i modelli sul computer). Sul computer il predefinito è Qwen3-VL, che risponde in
''' italiano; SmolVLM resta l'alternativa, con la risposta tradotta dall'inglese.
''' </summary>
Public NotInheritable Class DescrizioneAmbiente

    Private Shared ReadOnly log As New Logger()

    Private Sub New()
    End Sub

    Public Shared Sub RegistraAggiornamento()
        ImpostazioniVisione.RegistraAggiornamenti()
    End Sub

    Public Shared Function TipoDaArgomento(argomento As String) As TipoDescrizione
        Select Case If(argomento, "").Trim().ToLowerInvariant()
            Case "ambiente", "intorno" : Return TipoDescrizione.Ambiente
            Case "oggetto" : Return TipoDescrizione.Oggetto
            Case "colore" : Return TipoDescrizione.Colore
            Case Else : Return TipoDescrizione.Davanti
        End Select
    End Function

    Public Shared Function ArgomentoDaTipo(tipo As TipoDescrizione) As String
        Select Case tipo
            Case TipoDescrizione.Ambiente : Return "ambiente"
            Case TipoDescrizione.Oggetto : Return "oggetto"
            Case TipoDescrizione.Colore : Return "colore"
            Case Else : Return "davanti"
        End Select
    End Function

    ''' <summary>
    ''' Scatta la foto e la descrive. Restituisce il testo da leggere e l'errore da mostrare; tutti e due vuoti quando mancano i modelli e il
    ''' centro di controllo li sta scaricando (l'utente è già avvisato).
    ''' </summary>
    Public Shared Async Function DescriviAsync(tipo As TipoDescrizione, domanda As String, conGemini As Boolean, fase As Action(Of String)) As Task(Of Tuple(Of String, String))
        Try
            fase(TestiVisione.FaseScatto)
            Dim scatto As FotoAmbiente.Scatto = Await Task.Run(Function() FotoAmbiente.Scatta())
            If scatto.Errore <> "" Then Return Tuple.Create("", scatto.Errore)

            If conGemini AndAlso WGAi.ChiaveApiConfigurata(WGAi.ProviderAi.Gemini) Then
                fase(TestiVisione.FaseGemini)
                Dim risposta As Tuple(Of String, String) = Await WGAi.OttieniRispostaAsync(IstruzioniGemini(tipo, domanda), New List(Of String) From {scatto.Percorso}, WGAi.ProviderAi.Gemini)
                If risposta IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(risposta.Item1) Then Return Tuple.Create(risposta.Item1.Trim(), "")
                log.ScriviLog("DescrizioneAmbiente.DescriviAsync: Gemini non ha descritto la foto (" & If(risposta IsNot Nothing, risposta.Item2, "") & "), si usano i modelli sul computer")
            End If

            Dim sistema As SistemaVisione = ImpostazioniVisione.SistemaScelto()
            Dim soloCentro As Boolean = tipo = TipoDescrizione.Oggetto OrElse tipo = TipoDescrizione.Colore
            If sistema = SistemaVisione.Qwen3Vl Then
                If Not ModelliVisione.PresentiQwen() Then
                    ModelliVisione.AvviaScaricamentoQwen()
                    Return Tuple.Create("", "")
                End If
                fase(TestiVisione.FaseAnalisi)
                Dim italiano As String = ""
                Try
                    italiano = Await Task.Run(Function() DescrittoreQwen.Chiedi(scatto.Percorso, DomandaQwen(tipo), soloCentro, MassimoParole(tipo)))
                Catch exQwen As Exception
                    log.ScriviLog("DescrizioneAmbiente.DescriviAsync: Qwen3-VL non ha descritto la foto (" & exQwen.Message & "), si prova SmolVLM")
                    If Not ModelliVisione.PresentiSmol() Then
                        Return Tuple.Create("", TestiVisione.Componi(TestiVisione.ErrAnalisi, "errore", exQwen.Message))
                    End If
                    sistema = SistemaVisione.SmolVlm
                End Try
                If sistema = SistemaVisione.Qwen3Vl Then
                    If String.IsNullOrWhiteSpace(italiano) Then Return Tuple.Create("", TestiVisione.NessunaDescrizione)
                    Return Tuple.Create(italiano.Trim(), "")
                End If
            End If

            ' SmolVLM, scelto oppure come alternativa se Qwen non ha risposto: descrive in inglese, poi si traduce.
            Dim modelliPronti As Boolean = ModelliVisione.PresentiSmol()
            If Not modelliPronti Then ModelliVisione.AvviaScaricamento()
            Dim traduttorePronto As Boolean = Await WGTraduttore.OfflineProntoAsync("en", "it", TestiVisione.TraduttorePronto)
            If Not modelliPronti Then Return Tuple.Create("", "")
            If Not traduttorePronto Then Return Tuple.Create("", TestiVisione.TraduttoreMancante)
            fase(TestiVisione.FaseAnalisi)
            Dim inglese As String
            Try
                inglese = Await Task.Run(Function() DescrittoreLocale.Chiedi(scatto.Percorso, DomandaLocale(tipo), soloCentro, MassimoParole(tipo)))
            Catch exAnalisi As Exception
                Return Tuple.Create("", TestiVisione.Componi(TestiVisione.ErrAnalisi, "errore", exAnalisi.Message))
            End Try
            If String.IsNullOrWhiteSpace(inglese) Then Return Tuple.Create("", TestiVisione.NessunaDescrizione)

            fase(TestiVisione.FaseTraduzione)
            Dim tradotta As Tuple(Of String, String) = Await WGTraduttore.TraduciOfflineAsync(inglese, "en", "it")
            If tradotta.Item2 <> "" OrElse String.IsNullOrWhiteSpace(tradotta.Item1) Then
                log.ScriviLog("DescrizioneAmbiente.DescriviAsync: traduzione non riuscita (" & tradotta.Item2 & "), testo inglese: " & inglese)
                Return Tuple.Create("", TestiVisione.Componi(TestiVisione.ErrTraduzione, "errore", tradotta.Item2))
            End If
            Return Tuple.Create(tradotta.Item1.Trim(), "")
        Catch ex As Exception
            log.ScriviLog("DescrizioneAmbiente.DescriviAsync: " & ex.ToString())
            Return Tuple.Create("", TestiVisione.Componi(TestiVisione.ErrAnalisi, "errore", ex.Message))
        End Try
    End Function

    ''' <summary>Le domande in italiano per Qwen3-VL, in forma impersonale e adatte alla sintesi vocale.</summary>
    Private Shared Function DomandaQwen(tipo As TipoDescrizione) As String
        Select Case tipo
            Case TipoDescrizione.Ambiente : Return "Descrivere in italiano, in modo completo, questa immagine: che tipo di luogo è, gli oggetti principali e dove si trovano, le persone, la luce e gli eventuali testi. Frasi brevi impersonali adatte alla sintesi vocale, senza elenchi e senza premesse."
            Case TipoDescrizione.Oggetto : Return "Dire in italiano, in una frase breve impersonale adatta alla sintesi vocale, che cos'è l'oggetto in primo piano."
            Case TipoDescrizione.Colore : Return "Dire in italiano, in una frase breve impersonale adatta alla sintesi vocale, di che colore è l'oggetto in primo piano e che oggetto è."
            Case Else : Return "Descrivere in italiano, in poche frasi, che cosa c'è in questa immagine. Frasi brevi impersonali adatte alla sintesi vocale, senza elenchi e senza premesse."
        End Select
    End Function

    ''' <summary>Le domande in inglese per SmolVLM, provate sulle foto: brevi e dirette danno le risposte migliori.</summary>
    Private Shared Function DomandaLocale(tipo As TipoDescrizione) As String
        Select Case tipo
            Case TipoDescrizione.Ambiente : Return "Describe this image in detail."
            Case TipoDescrizione.Oggetto : Return "What is this object? Answer with one short sentence."
            Case TipoDescrizione.Colore : Return "What color is this object? Answer with one short sentence."
            Case Else : Return "Describe this image briefly."
        End Select
    End Function

    Private Shared Function MassimoParole(tipo As TipoDescrizione) As Integer
        Select Case tipo
            Case TipoDescrizione.Ambiente : Return 220
            Case TipoDescrizione.Oggetto, TipoDescrizione.Colore : Return 40
            Case Else : Return 110
        End Select
    End Function

    Private Shared Function IstruzioniGemini(tipo As TipoDescrizione, domanda As String) As String
        Dim richiesta As String
        Select Case tipo
            Case TipoDescrizione.Ambiente
                richiesta = "Descrivere in modo completo l'ambiente: che tipo di luogo è, i mobili e gli oggetti principali e dove si trovano rispetto alla fotocamera, le persone, la luce e gli eventuali testi leggibili."
            Case TipoDescrizione.Oggetto
                richiesta = "Dire che cos'è l'oggetto mostrato alla fotocamera, di solito al centro o in primo piano, con le caratteristiche utili a riconoscerlo e l'eventuale testo scritto sopra."
            Case TipoDescrizione.Colore
                richiesta = "Dire di che colore è l'oggetto mostrato alla fotocamera, di solito al centro o in primo piano, con le sfumature e i colori secondari, e che oggetto è."
            Case Else
                richiesta = "Descrivere in poche frasi che cosa c'è davanti alla fotocamera: le cose principali e dove si trovano."
        End Select
        Dim testo As String = "La foto è stata appena scattata con la fotocamera del computer di una persona cieca, per sapere che cosa ha intorno. " & richiesta
        If Not String.IsNullOrWhiteSpace(domanda) Then testo &= " Domanda della persona: """ & domanda.Trim() & """."
        testo &= " Rispondere in italiano, in forma impersonale, con frasi brevi adatte alla sintesi vocale, senza elenchi, senza simboli e senza premesse. Se la foto è buia, sfocata o coperta, dirlo."
        Return testo
    End Function

End Class
