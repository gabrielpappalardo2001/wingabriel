Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.Text
Imports System.Threading.Tasks
Imports wgcontrols

''' <summary>
''' Menu "Nel Quotidiano": gli articoli di nelquotidiano.news raccolti sul sito, tutti insieme o sezione per sezione, in ordine di
''' pubblicazione dal più recente. Mentre si scarica l'elenco c'è il WGProcessoInCorso; con Invio su un articolo se ne scarica il testo
''' (di nuovo con il WGProcessoInCorso) e si legge in un WGCampo.
''' </summary>
Public Class MenuNelQuotidiano

    Private Const TITOLO_MENU As String = "Nel Quotidiano"

    Private ReadOnly _logger As New Logger()
    Private _lista As WGMenuLista
    Private _campoArticolo As WGCampo
    Private _articoli As New Dictionary(Of String, NelQuotidianoApi.VoceArticolo)(StringComparer.Ordinal)

    ' Il menu di Nel Quotidiano: l'elenco degli articoli, le sezioni e la configurazione.
    Public Sub Avvia()
        Try
            Dim menu As New WGMenu()
            menu.aggiungi("Elenco articoli", AddressOf ApriElencoArticoli)
            menu.aggiungi("Sezioni", AddressOf ApriSezioni)
            menu.aggiungi("Configurazione", AddressOf MostraConfigurazione)
            menu.avvia(TITOLO_MENU, True)
        Catch ex As Exception
            _logger.ScriviLog("MenuNelQuotidiano.Avvia: " & ex.ToString())
            Messaggio("Non è stato possibile aprire Nel Quotidiano.")
        End Try
    End Sub

    ' Scarica l'elenco degli articoli e lo mostra. Si apre anche direttamente, dalla notifica di un nuovo articolo.
    Public Sub ApriElencoArticoli()
        Try
            Dim elenco As List(Of NelQuotidianoApi.VoceArticolo) = ScaricaElenco()
            If elenco Is Nothing Then Return
            If elenco.Count = 0 Then
                Messaggio("Non ci sono ancora articoli.")
                Return
            End If
            MostraElenco(elenco, TITOLO_MENU, True)
        Catch ex As Exception
            _logger.ScriviLog("MenuNelQuotidiano.ApriElencoArticoli: " & ex.ToString())
            Messaggio("Non è stato possibile aprire gli articoli di Nel Quotidiano.")
        End Try
    End Sub

#Region "Sezioni"

    ' L'elenco delle sezioni, nell'ordine del menu del sito, con il numero di articoli; Invio apre gli articoli della sezione.
    Private Sub ApriSezioni()
        Try
            Dim sezioni As List(Of NelQuotidianoApi.VoceSezione) = Nothing
            Dim elenco As List(Of NelQuotidianoApi.VoceArticolo) = Nothing
            Dim errore As String = ""
            Dim proc As New WGProcessoInCorso()
            proc.Avvia("Sto scaricando le sezioni, attendi", False)
            Try
                sezioni = Task.Run(Function() NelQuotidianoApi.SezioniAsync()).GetAwaiter().GetResult()
                elenco = Task.Run(Function() NelQuotidianoApi.ElencaAsync()).GetAwaiter().GetResult()
            Catch ex As Exception
                errore = MotivoErrore(ex)
                _logger.ScriviLog("MenuNelQuotidiano.ApriSezioni scaricamento: " & ex.ToString())
                sezioni = Nothing
            Finally
                Try
                    proc.Fine()
                Catch exFine As Exception
                    _logger.ScriviLog("MenuNelQuotidiano.ApriSezioni fine: " & exFine.Message)
                End Try
            End Try
            If sezioni Is Nothing OrElse elenco Is Nothing Then
                Messaggio(If(errore.Length > 0, errore, "Non è stato possibile scaricare le sezioni. Controlla la connessione a internet e riprova."))
                Return
            End If
            If sezioni.Count = 0 Then
                Messaggio("Non ci sono ancora articoli.")
                Return
            End If
            Dim menu As New WGMenu()
            For Each s As NelQuotidianoApi.VoceSezione In sezioni
                Dim sezione As String = s.Sezione
                Dim nome As String = If(String.IsNullOrWhiteSpace(s.Nome), sezione, s.Nome.Trim())
                Dim articoli As List(Of NelQuotidianoApi.VoceArticolo) = elenco.FindAll(Function(a) String.Equals(a.Sezione, sezione, StringComparison.OrdinalIgnoreCase))
                If articoli.Count = 0 Then Continue For
                menu.aggiungi(nome & ", " & If(articoli.Count = 1, "1 articolo", articoli.Count.ToString(CultureInfo.InvariantCulture) & " articoli"),
                              Sub() MostraElenco(articoli, nome, False))
            Next
            menu.avvia("Sezioni", True)
        Catch ex As Exception
            _logger.ScriviLog("MenuNelQuotidiano.ApriSezioni: " & ex.ToString())
            Messaggio("Non è stato possibile aprire le sezioni.")
        End Try
    End Sub

#End Region

#Region "Elenco"

    ' Scarica l'elenco con il WGProcessoInCorso. Nothing se è successo un errore (già detto all'utente).
    Private Function ScaricaElenco() As List(Of NelQuotidianoApi.VoceArticolo)
        Dim risultato As List(Of NelQuotidianoApi.VoceArticolo) = Nothing
        Dim errore As String = ""
        Dim proc As New WGProcessoInCorso()
        proc.Avvia("Sto scaricando l'elenco degli articoli, attendi", False)
        Try
            risultato = Task.Run(Function() NelQuotidianoApi.ElencaAsync()).GetAwaiter().GetResult()
        Catch ex As Exception
            errore = MotivoErrore(ex)
            _logger.ScriviLog("MenuNelQuotidiano.ScaricaElenco: " & ex.ToString())
            risultato = Nothing
        Finally
            Try
                proc.Fine()
            Catch exFine As Exception
                _logger.ScriviLog("MenuNelQuotidiano.ScaricaElenco fine: " & exFine.Message)
            End Try
        End Try
        If risultato Is Nothing Then
            Messaggio(If(errore.Length > 0, errore, "Non è stato possibile scaricare l'elenco degli articoli. Controlla la connessione a internet e riprova."))
        End If
        Return risultato
    End Function

    Private Sub MostraElenco(elenco As List(Of NelQuotidianoApi.VoceArticolo), titolo As String, conSezione As Boolean)
        Try
            ChiudiElenco()
            _articoli.Clear()
            Dim voci As New Dictionary(Of String, String)(StringComparer.Ordinal)
            For Each a As NelQuotidianoApi.VoceArticolo In elenco
                Dim etichetta As String = EtichettaArticolo(a, conSezione)
                If voci.ContainsKey(etichetta) Then etichetta &= " (" & a.Id.ToString(CultureInfo.InvariantCulture) & ")"
                voci.Add(etichetta, a.Id.ToString(CultureInfo.InvariantCulture))
                _articoli(a.Id.ToString(CultureInfo.InvariantCulture)) = a
            Next

            _lista = New WGMenuLista()
            _lista.ciclono = True
            _lista.selezioneMenu = True
            _lista.multiselezioneConsentita = False
            _lista.CaricaElementiMassivi(voci)
            AddHandler _lista.ElementoSelezionato, AddressOf ArticoloSelezionato
            AddHandler _lista.escPremuto, AddressOf ElencoEsc
            _lista.impostaTitolo(titolo)
            _lista.avvia()
        Catch ex As Exception
            _logger.ScriviLog("MenuNelQuotidiano.MostraElenco: " & ex.ToString())
            Messaggio("Non è stato possibile mostrare l'elenco degli articoli.")
        End Try
    End Sub

    Private Shared Function EtichettaArticolo(a As NelQuotidianoApi.VoceArticolo, conSezione As Boolean) As String
        Dim etichetta As String = If(String.IsNullOrWhiteSpace(a.Titolo), "Senza titolo", a.Titolo.Trim())
        If conSezione AndAlso Not String.IsNullOrWhiteSpace(a.NomeSezione) Then etichetta &= ", " & a.NomeSezione.Trim()
        If a.Data = DateTime.MinValue Then Return etichetta
        Return etichetta & ", " & DataArticolo(a.Data, a.ConOra)
    End Function

    Private Shared Function DataArticolo(data As DateTime, conOra As Boolean) As String
        Return data.ToString(If(conOra, "dd/MM/yyyy HH:mm", "dd/MM/yyyy"), CultureInfo.InvariantCulture)
    End Function

    Private Sub ElencoEsc(mittente As Object, e As EventArgs)
        ChiudiElenco()
    End Sub

    Private Sub ChiudiElenco()
        Try
            If _lista IsNot Nothing Then
                RemoveHandler _lista.ElementoSelezionato, AddressOf ArticoloSelezionato
                RemoveHandler _lista.escPremuto, AddressOf ElencoEsc
                _lista.abbandona()
                _lista = Nothing
            End If
        Catch ex As Exception
            _logger.ScriviLog("MenuNelQuotidiano.ChiudiElenco: " & ex.ToString())
        End Try
    End Sub

#End Region

#Region "Configurazione"

    ' Il menu della configurazione: per ora la scelta dell'avviso per i nuovi articoli.
    Private Sub MostraConfigurazione()
        Try
            Dim menu As New WGMenu()
            menu.aggiungi("Avviso quando viene pubblicato un nuovo articolo, " & If(NelQuotidianoAvvisi.Attivo, "attivo", "non attivo"), AddressOf SceltaAvviso)
            menu.avvia("Configurazione", True)
        Catch ex As Exception
            _logger.ScriviLog("MenuNelQuotidiano.MostraConfigurazione: " & ex.ToString())
            Messaggio("Non è stato possibile aprire la configurazione.")
        End Try
    End Sub

    Private Sub SceltaAvviso()
        Try
            Dim menu As New WGMenu()
            menu.aggiungi("Avviso attivo", Sub() ImpostaAvviso(True))
            menu.aggiungi("Avviso non attivo", Sub() ImpostaAvviso(False))
            menu.posiziona(If(NelQuotidianoAvvisi.Attivo, 0, 1))
            menu.avvia("Avviso quando viene pubblicato un nuovo articolo", True)
        Catch ex As Exception
            _logger.ScriviLog("MenuNelQuotidiano.SceltaAvviso: " & ex.ToString())
            Messaggio("Non è stato possibile aprire la scelta.")
        End Try
    End Sub

    Private Sub ImpostaAvviso(attivo As Boolean)
        Try
            NelQuotidianoAvvisi.Imposta(attivo)
            Messaggio(If(attivo, "Verrai avvisato quando viene pubblicato un nuovo articolo.", "Non verrai più avvisato dei nuovi articoli."))
        Catch ex As Exception
            _logger.ScriviLog("MenuNelQuotidiano.ImpostaAvviso: " & ex.ToString())
            Messaggio("Non è stato possibile salvare la scelta.")
        End Try
    End Sub

#End Region

#Region "Lettura di un articolo"

    Private Sub ArticoloSelezionato(id As String)
        Try
            Dim voce As NelQuotidianoApi.VoceArticolo = Nothing
            If Not _articoli.TryGetValue(id, voce) Then Return
            Dim articolo As NelQuotidianoApi.Articolo = ScaricaArticolo(voce)
            If articolo Is Nothing Then Return
            LeggiArticolo(articolo)
        Catch ex As Exception
            _logger.ScriviLog("MenuNelQuotidiano.ArticoloSelezionato: " & ex.ToString())
            Messaggio("Non è stato possibile aprire l'articolo.")
        End Try
    End Sub

    ' Scarica il testo con il WGProcessoInCorso. Nothing se è successo un errore o l'articolo non c'è più (già detto all'utente).
    Private Function ScaricaArticolo(voce As NelQuotidianoApi.VoceArticolo) As NelQuotidianoApi.Articolo
        Dim risultato As NelQuotidianoApi.Articolo = Nothing
        Dim errore As String = ""
        Dim proc As New WGProcessoInCorso()
        proc.Avvia("Sto scaricando l'articolo, attendi", False)
        Try
            Dim id As Long = voce.Id
            risultato = Task.Run(Function() NelQuotidianoApi.LeggiAsync(id)).GetAwaiter().GetResult()
        Catch ex As Exception
            errore = MotivoErrore(ex)
            _logger.ScriviLog("MenuNelQuotidiano.ScaricaArticolo: " & ex.ToString())
            risultato = Nothing
        Finally
            Try
                proc.Fine()
            Catch exFine As Exception
                _logger.ScriviLog("MenuNelQuotidiano.ScaricaArticolo fine: " & exFine.Message)
            End Try
        End Try
        If risultato Is Nothing Then
            Messaggio(If(errore.Length > 0, errore, "Questo articolo non è più disponibile."))
        End If
        Return risultato
    End Function

    ' Il testo si legge in un WGCampo di sola lettura; Esc lo chiude e si torna all'elenco.
    Private Sub LeggiArticolo(articolo As NelQuotidianoApi.Articolo)
        Try
            ChiudiCampo()
            Dim testo As New StringBuilder()
            Dim intestazione As String = ""
            If Not String.IsNullOrWhiteSpace(articolo.NomeSezione) Then intestazione = articolo.NomeSezione.Trim()
            If Not String.IsNullOrWhiteSpace(articolo.Autore) Then
                intestazione = (If(intestazione.Length > 0, intestazione & ", ", "")) & articolo.Autore.Trim()
            End If
            If articolo.Data <> DateTime.MinValue Then
                intestazione = (If(intestazione.Length > 0, intestazione & ", ", "")) & DataArticolo(articolo.Data, articolo.ConOra)
            End If
            If intestazione.Length > 0 Then testo.Append(intestazione).Append(vbCrLf).Append(vbCrLf)
            testo.Append(articolo.Testo.Replace(vbCr, "").Replace(vbLf, vbCrLf))

            _campoArticolo = New WGCampo()
            AddHandler _campoArticolo.chiusura, AddressOf CampoArticolo_Chiusura
            _campoArticolo.init(If(String.IsNullOrWhiteSpace(articolo.Titolo), "Articolo", articolo.Titolo.Trim()), testo.ToString(), True, True, False, False)
            _campoArticolo.avvia()
        Catch ex As Exception
            _logger.ScriviLog("MenuNelQuotidiano.LeggiArticolo: " & ex.ToString())
            Messaggio("Non riesco ad aprire il testo dell'articolo.")
        End Try
    End Sub

    Private Sub CampoArticolo_Chiusura(mittente As Object, e As EventArgs)
        _campoArticolo = Nothing
    End Sub

    Private Sub ChiudiCampo()
        Try
            If _campoArticolo IsNot Nothing Then
                RemoveHandler _campoArticolo.chiusura, AddressOf CampoArticolo_Chiusura
                _campoArticolo.chiudi()
                _campoArticolo = Nothing
            End If
        Catch ex As Exception
            _logger.ScriviLog("MenuNelQuotidiano.ChiudiCampo: " & ex.ToString())
        End Try
    End Sub

#End Region

    Private Shared Function MotivoErrore(ex As Exception) As String
        Dim piatto As Exception = ex
        Dim aggregato As AggregateException = TryCast(ex, AggregateException)
        If aggregato IsNot Nothing AndAlso aggregato.InnerException IsNot Nothing Then piatto = aggregato.InnerException
        If TypeOf piatto Is InvalidOperationException Then Return piatto.Message
        Return ""
    End Function

    Private Shared Sub Messaggio(testo As String)
        Dim msg As New WGMessaggi()
        msg.Messaggio(testo)
        msg.ShowDialog()
    End Sub

End Class
