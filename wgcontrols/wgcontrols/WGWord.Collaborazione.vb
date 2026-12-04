Imports System.Collections.Generic
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

' Collaborazione su un file Word di Nextcloud: collegamento tra l'editor e la sessione, scelta del file, account e inviti.
Partial Public Class WGWord

    ''' <summary>Riceve le novità della collaborazione (chi ha modificato, conflitti); il programma le manda al centro notifiche.</summary>
    Public Shared Property PubblicaNovitaCollaborazione As Action(Of String)

    Friend _collab As WGCollaborazione = Nothing
    Friend _collabVersione As Long = 0


    ''' <summary>Vero se il documento è in collaborazione (si sincronizza da solo: niente salvataggio).</summary>
    Public ReadOnly Property CollaborazioneAttiva As Boolean
        Get
            Return _collab IsNot Nothing
        End Get
    End Property

    ''' <summary>Chiede a chi ospita il documento di chiuderlo, come premendo Esc.</summary>
    Friend Sub CollabRichiediChiusura()
        Try
            If Me.IsDisposed OrElse Me.Disposing Then Return
            If Me.IsHandleCreated AndAlso Me.InvokeRequired Then
                Me.BeginInvoke(New MethodInvoker(AddressOf CollabRichiediChiusura))
                Return
            End If
            RaiseEvent RichiestaChiusuraCollaborazione(Me, EventArgs.Empty)
        Catch ex As Exception
            logger.ScriviLog("WGWord.CollabRichiediChiusura: " & ex.Message)
        End Try
    End Sub

    Friend Function CollabTitolo() As String
        Return _docTitle
    End Function

    ''' <summary>Chiamato prima di ogni modifica del testo (anche annulla e ripeti).</summary>
    Friend Sub CollabSegnaModifica()
        Try
            Interlocked.Increment(_collabVersione)
            Dim c As WGCollaborazione = _collab
            If c IsNot Nothing Then c.SegnaModifica()
        Catch ex As Exception
            logger.ScriviLog("WGWord.CollabSegnaModifica: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Copia del documento com'è ora nell'editor: elementi, immagini, commenti, intestazione, piè di pagina, pagina e stili.</summary>
    Friend Function CollabIstantanea() As WGEstatoDoc
        Dim e As New WGEstatoDoc()
        Try
            SyncLock _elementsLock
                e.Versione = Interlocked.Read(_collabVersione)
                If _elements IsNot Nothing Then
                    For Each el As DocElement In _elements
                        If el Is Nothing Then Continue For
                        Dim c As DocElement = el.Clone()
                        If c Is Nothing Then Continue For
                        e.Originali.Add(el)
                        e.Elementi.Add(c)
                    Next
                End If
                If _documentState IsNot Nothing Then
                    If _documentState.ImmaginiMedia IsNot Nothing Then e.Media = New Dictionary(Of String, Byte())(_documentState.ImmaginiMedia)
                    If _documentState.MappaRelazioni IsNot Nothing Then e.Relazioni = New Dictionary(Of String, String)(_documentState.MappaRelazioni)
                    If _documentState.PageSettings IsNot Nothing Then e.Pagina = New Dictionary(Of String, Integer)(_documentState.PageSettings)
                    e.PercorsoOrigine = If(_documentState.SourcePath, "")
                End If
                For Each kv As KeyValuePair(Of String, List(Of String)) In _commentiPerParagrafo
                    e.Commenti(kv.Key) = New List(Of String)(kv.Value)
                Next
                For Each kv As KeyValuePair(Of String, Integer) In _stiliTitolo
                    e.Stili(kv.Key) = kv.Value
                Next
                e.Intestazione = If(HeaderText, "")
                e.PiePagina = If(FooterText, "")
            End SyncLock
        Catch ex As Exception
            logger.ScriviLog("WGWord.CollabIstantanea: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
        Return e
    End Function

    ''' <summary>Mostra nell'editor un documento letto da Nextcloud.</summary>
    Friend Sub CollabApriStato(stato As WGDocumentState, titolo As String)
        Try
            If Me.IsDisposed OrElse Me.Disposing Then Return
            If Me.IsHandleCreated AndAlso Me.InvokeRequired Then
                Me.Invoke(New MethodInvoker(Sub() CollabApriStato(stato, titolo)))
                Return
            End If
            _docTitle = titolo
            _pendingDocumentState = stato
            ApplicaDocumentoCaricato()
            _undoStack.Clear()
            _redoStack.Clear()
        Catch ex As Exception
            logger.ScriviLog("WGWord.CollabApriStato: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    ''' <summary>
    ''' Porta nell'editor il documento unito. Gli elementi rimasti quelli locali restano gli stessi oggetti (cursore e caratteri invariati);
    ''' i punti di annullamento si aggiornano con le stesse modifiche arrivate dal server. Restituisce falso, senza cambiare niente, se
    ''' nel frattempo l'utente ha scritto.
    ''' </summary>
    Friend Function CollabApplica(unione As WGUnione, locale As WGEstatoDoc) As Boolean
        Try
            If Me.IsDisposed OrElse Me.Disposing Then Return False
            If Me.IsHandleCreated AndAlso Me.InvokeRequired Then
                Dim esito As Boolean = False
                Me.Invoke(New MethodInvoker(Sub() esito = CollabApplica(unione, locale)))
                Return esito
            End If
            Dim m As WGEstatoDoc = unione.Stato
            SyncLock _elementsLock
                If _elements Is Nothing Then Return False
                If Interlocked.Read(_collabVersione) <> locale.Versione Then Return False
                If _elements.Count <> locale.Originali.Count Then Return False
                ' Controllo definitivo: gli elementi devono essere ancora quelli della copia. Il contatore sale prima e dopo ogni modifica.
                For i As Integer = 0 To _elements.Count - 1
                    If Not Object.ReferenceEquals(_elements(i), locale.Originali(i)) Then Return False
                Next

                Dim indiceCursore As Integer = _caretIndex
                ' Corrispondenza tra gli elementi dell'editor e quelli del documento unito: dove sono uguali resta l'oggetto di prima.
                Dim abbina As Integer() = WGUnioneDocumento.Abbina(locale.Firme, m.Firme)
                Dim daM(Math.Max(m.Elementi.Count - 1, 0)) As Integer
                For k As Integer = 0 To daM.Length - 1
                    daM(k) = -1
                Next
                For i As Integer = 0 To abbina.Length - 1
                    If abbina(i) >= 0 AndAlso abbina(i) < m.Elementi.Count Then daM(abbina(i)) = i
                Next
                ' Quale elemento dell'editor corrisponde a ciascuno dell'unione: prima per identità (l'unione sa da dove viene ogni elemento),
                ' poi per contenuto. Con più paragrafi uguali (per esempio vuoti) il solo contenuto non basta a seguire il cursore.
                For k As Integer = 0 To m.Elementi.Count - 1
                    If unione.IndiceLocale.Count = m.Elementi.Count AndAlso unione.IndiceLocale(k) >= 0 Then daM(k) = unione.IndiceLocale(k)
                Next
                Dim nuova As New List(Of DocElement)()
                For k As Integer = 0 To m.Elementi.Count - 1
                    Dim idx As Integer = daM(k)
                    If idx >= 0 AndAlso idx < locale.Originali.Count Then
                        nuova.Add(locale.Originali(idx))
                    Else
                        nuova.Add(m.Elementi(k))
                    End If
                Next
                If nuova.Count = 0 Then
                    Dim p As New DocParagraph()
                    p.Runs.Add(New DocRun() With {.Text = ""})
                    nuova.Add(p)
                    ReDim daM(0)
                    daM(0) = -1
                End If

                ' Elementi cambiati da entrambe le parti e uniti (paragrafi, tabelle): al posto dell'elemento dell'editor va quello unito, e il cursore
                ' resta nello stesso punto del testo anche se i due testi sono cambiati attorno a lui.
                For Each tu As WGTestoUnito In unione.TestiUniti
                    If tu.IndiceUnione < 0 OrElse tu.IndiceUnione >= nuova.Count OrElse tu.IndiceUnione >= m.Elementi.Count Then Continue For
                    If tu.IndiceLocale < 0 OrElse tu.IndiceLocale >= locale.Originali.Count Then Continue For
                    Dim loc As DocParagraph = TryCast(locale.Originali(tu.IndiceLocale), DocParagraph)
                    Dim uni As DocParagraph = TryCast(m.Elementi(tu.IndiceUnione), DocParagraph)
                    nuova(tu.IndiceUnione) = m.Elementi(tu.IndiceUnione)
                    If loc IsNot Nothing AndAlso uni IsNot Nothing AndAlso tu.IndiceLocale = indiceCursore Then
                        _caretCharIndex = WGUnioneDocumento.AdattaCursorePerParti(_caretCharIndex, loc.GetText(), uni.GetText())
                    End If
                Next

                ' Punti di annullamento e di ripristino: ricevono le stesse modifiche arrivate dal server.
                If unione.ElementiArrivati > 0 OrElse unione.Rimossi > 0 Then
                    AggiornaPuntiDiAnnullamento(locale, m)
                End If

                ' Immagini: si aggiungono, senza togliere quelle che i punti di annullamento potrebbero ancora usare.
                If _documentState IsNot Nothing Then
                    If _documentState.ImmaginiMedia Is Nothing Then _documentState.ImmaginiMedia = New Dictionary(Of String, Byte())()
                    For Each kv As KeyValuePair(Of String, Byte()) In m.Media
                        _documentState.ImmaginiMedia(kv.Key) = kv.Value
                    Next
                    _documentState.PageSettings = New Dictionary(Of String, Integer)(m.Pagina)
                    If Not String.IsNullOrEmpty(m.PercorsoOrigine) Then _documentState.SourcePath = m.PercorsoOrigine
                End If
                _commentiPerParagrafo.Clear()
                For Each kv As KeyValuePair(Of String, List(Of String)) In m.Commenti
                    _commentiPerParagrafo(kv.Key) = New List(Of String)(kv.Value)
                Next
                _stiliTitolo.Clear()
                For Each kv As KeyValuePair(Of String, Integer) In m.Stili
                    _stiliTitolo(kv.Key) = kv.Value
                Next
                HeaderText = m.Intestazione
                FooterText = m.PiePagina

                ' Gli elementi che restano gli stessi oggetti di prima conservano l'altezza già calcolata (e il testo già impaginato): si rifà solo
                ' quello che è cambiato. Ricalcolare tutto a ogni modifica degli altri rallentava lo scorrimento, soprattutto nelle tabelle.
                Dim inizialiLocali As New HashSet(Of DocElement)(locale.Originali)
                _elements.Clear()
                _elements.AddRange(nuova)
                For Each el As DocElement In _elements
                    If el IsNot Nothing AndAlso Not inizialiLocali.Contains(el) Then el.CachedHeight = -1
                Next

                ' Cursore: sullo stesso elemento di prima, se c'è ancora.
                Dim nuovoIndice As Integer = Array.IndexOf(daM, indiceCursore)
                Dim cursoreSeguito As Boolean = False
                If nuovoIndice < 0 Then
                    ' L'elemento del cursore è cambiato da un altro utente (per esempio una cella della tabella in cui sei): è lo stesso elemento
                    ' modificato, quindi il cursore ci resta (stessa cella, stesso punto del testo) invece di tornare all'inizio.
                    nuovoIndice = TrovaElementoDelCursore(locale, m, daM, indiceCursore)
                    cursoreSeguito = nuovoIndice >= 0
                    If cursoreSeguito Then
                        Dim vecchioP As DocParagraph = TryCast(locale.Originali(indiceCursore), DocParagraph)
                        Dim nuovoP As DocParagraph = TryCast(m.Elementi(nuovoIndice), DocParagraph)
                        If vecchioP IsNot Nothing AndAlso nuovoP IsNot Nothing Then
                            _caretCharIndex = WGUnioneDocumento.AdattaCursorePerParti(_caretCharIndex, vecchioP.GetText(), nuovoP.GetText())
                        End If
                    End If
                End If
                If nuovoIndice >= 0 Then
                    _caretIndex = nuovoIndice
                Else
                    ' Il paragrafo del cursore non c'è più identico: il cursore resta subito dopo l'ultimo elemento riconosciuto che lo precedeva,
                    ' non passa al paragrafo che segue (chi scrive finirebbe a scrivere nel paragrafo sbagliato).
                    Dim precedente As Integer = -1
                    For k As Integer = 0 To daM.Length - 1
                        If daM(k) >= 0 AndAlso daM(k) < indiceCursore Then precedente = k
                    Next
                    _caretIndex = Math.Min(precedente + 1, Math.Max(_elements.Count - 1, 0))
                    _tblRow = 0
                    _tblCol = 0
                    _tblPara = 0
                End If
                Dim paraCursore As DocParagraph = If(_caretIndex >= 0 AndAlso _caretIndex < _elements.Count, TryCast(_elements(_caretIndex), DocParagraph), Nothing)
                If paraCursore IsNot Nothing Then
                    _caretCharIndex = Math.Min(Math.Max(_caretCharIndex, 0), paraCursore.GetText().Length)
                Else
                    Dim tabCursore As DocTable = If(_caretIndex >= 0 AndAlso _caretIndex < _elements.Count, TryCast(_elements(_caretIndex), DocTable), Nothing)
                    If tabCursore IsNot Nothing AndAlso tabCursore.Rows.Count > 0 Then
                        ' Cursore in una tabella unita: resta nella stessa cella se c'è ancora, altrimenti nella più vicina.
                        _tblRow = Math.Min(Math.Max(_tblRow, 0), tabCursore.Rows.Count - 1)
                        Dim riga As DocTableRow = tabCursore.Rows(_tblRow)
                        Dim lunghezza As Integer = 0
                        If riga IsNot Nothing AndAlso riga.Cells IsNot Nothing AndAlso riga.Cells.Count > 0 Then
                            _tblCol = Math.Min(Math.Max(_tblCol, 0), riga.Cells.Count - 1)
                            Dim cella As DocTableCell = riga.Cells(_tblCol)
                            If cella IsNot Nothing AndAlso cella.Paragraphs IsNot Nothing AndAlso cella.Paragraphs.Count > 0 Then
                                _tblPara = Math.Min(Math.Max(_tblPara, 0), cella.Paragraphs.Count - 1)
                                lunghezza = cella.Paragraphs(_tblPara).GetText().Length
                            End If
                        End If
                        _caretCharIndex = Math.Min(Math.Max(_caretCharIndex, 0), lunghezza)
                    Else
                        _caretCharIndex = 0
                    End If
                End If
                _caretIndex = Math.Min(Math.Max(_caretIndex, 0), Math.Max(_elements.Count - 1, 0))
                _selectionActive = False
                Interlocked.Increment(_collabVersione)
            End SyncLock
            TriggerLayout()
            If Me.IsHandleCreated Then InvalidateRect(Me.Handle, IntPtr.Zero, False)
            Return True
        Catch ex As Exception
            logger.ScriviLog("WGWord.CollabApplica: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Return False
        End Try
    End Function

    ''' <summary>
    ''' Collaborazione dal vivo: porta nei paragrafi indicati il testo arrivato dagli altri utenti, nello stesso oggetto di prima, così il cursore
    ''' resta dov'è (si sposta solo se la modifica cade prima di lui nello stesso paragrafo). Restituisce falso, senza cambiare niente, se
    ''' nel frattempo l'utente ha scritto.
    ''' </summary>
    ' Quale elemento dell'unione è l'elemento in cui stava il cursore, quando un altro utente lo ha cambiato (e quindi non è più uguale a nessuno di prima):
    ' una tabella è la stessa se ha lo stesso numero d'ordine tra le tabelle, un paragrafo se il testo è simile. -1 se non si trova.
    Private Shared Function TrovaElementoDelCursore(locale As WGEstatoDoc, m As WGEstatoDoc, daM As Integer(), indiceCursore As Integer) As Integer
        Try
            If indiceCursore < 0 OrElse indiceCursore >= locale.Originali.Count Then Return -1
            Dim el As DocElement = locale.Originali(indiceCursore)
            If el Is Nothing Then Return -1
            Dim eTabella As Boolean = TypeOf el Is DocTable
            If eTabella Then
                Dim ordine As Integer = 0
                For i As Integer = 0 To indiceCursore - 1
                    If TypeOf locale.Originali(i) Is DocTable Then ordine += 1
                Next
                Dim visti As Integer = 0
                For k As Integer = 0 To m.Elementi.Count - 1
                    If TypeOf m.Elementi(k) Is DocTable Then
                        If visti = ordine Then Return If(k < daM.Length AndAlso daM(k) >= 0 AndAlso daM(k) <> indiceCursore, -1, k)
                        visti += 1
                    End If
                Next
                Return -1
            End If
            Dim testo As String = WGUnioneDocumento.TestoElemento(el)
            For k As Integer = 0 To m.Elementi.Count - 1
                If k < daM.Length AndAlso daM(k) >= 0 Then Continue For
                If TypeOf m.Elementi(k) Is DocTable Then Continue For
                If WGUnioneDocumento.Simili(testo, WGUnioneDocumento.TestoElemento(m.Elementi(k))) Then Return k
            Next
            Return -1
        Catch ex As Exception
            Return -1
        End Try
    End Function

    Friend Function CollabApplicaTesti(locale As WGEstatoDoc, unito As WGEstatoDoc, indici As List(Of Integer)) As Boolean
        Try
            If Me.IsDisposed OrElse Me.Disposing Then Return False
            If Me.IsHandleCreated AndAlso Me.InvokeRequired Then
                Dim esito As Boolean = False
                Me.Invoke(New MethodInvoker(Sub() esito = CollabApplicaTesti(locale, unito, indici)))
                Return esito
            End If
            SyncLock _elementsLock
                If _elements Is Nothing Then Return False
                If Interlocked.Read(_collabVersione) <> locale.Versione Then Return False
                If _elements.Count <> locale.Originali.Count OrElse unito.Elementi.Count <> _elements.Count Then Return False
                For i As Integer = 0 To _elements.Count - 1
                    If Not Object.ReferenceEquals(_elements(i), locale.Originali(i)) Then Return False
                Next
                If indici.Count > 0 Then AggiornaPuntiDiAnnullamento(locale, unito)
                For Each i As Integer In indici
                    If i < 0 OrElse i >= _elements.Count Then Continue For
                    Dim bersaglio As DocParagraph = TryCast(_elements(i), DocParagraph)
                    Dim nuovoP As DocParagraph = TryCast(unito.Elementi(i), DocParagraph)
                    If bersaglio Is Nothing OrElse nuovoP Is Nothing Then Continue For
                    Dim vecchio As String = bersaglio.GetText()
                    Dim nuovo As String = nuovoP.GetText()
                    If vecchio = nuovo Then Continue For
                    WGTestoParagrafo.Applica(bersaglio, nuovo)
                    If i = _caretIndex Then
                        _caretCharIndex = Math.Min(Math.Max(WGTestoParagrafo.AdattaCursore(_caretCharIndex, vecchio, nuovo), 0), bersaglio.GetText().Length)
                        _selectionActive = False
                    End If
                Next
                Interlocked.Increment(_collabVersione)
            End SyncLock
            TriggerLayout()
            If Me.IsHandleCreated Then InvalidateRect(Me.Handle, IntPtr.Zero, False)
            Return True
        Catch ex As Exception
            logger.ScriviLog("WGWord.CollabApplicaTesti: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Return False
        End Try
    End Function

    Private Sub AggiornaPuntiDiAnnullamento(locale As WGEstatoDoc, unito As WGEstatoDoc)
        Try
            Dim stati As New List(Of UndoState)()
            If _undoStack IsNot Nothing Then stati.AddRange(_undoStack)
            If _redoStack IsNot Nothing Then stati.AddRange(_redoStack)
            For Each st As UndoState In stati
                If st Is Nothing OrElse st.Elements Is Nothing Then Continue For
                Dim vecchio As New WGEstatoDoc()
                vecchio.Elementi = New List(Of DocElement)(st.Elements.Where(Function(x) x IsNot Nothing))
                vecchio.Media = locale.Media
                vecchio.Commenti = locale.Commenti
                vecchio.Intestazione = locale.Intestazione
                vecchio.PiePagina = locale.PiePagina
                vecchio.Pagina = locale.Pagina
                vecchio.Stili = locale.Stili
                Dim aggiornato As WGUnione = WGUnioneDocumento.Unisci(locale, vecchio, unito)
                If aggiornato.Stato Is Nothing Then Continue For
                st.Elements = New List(Of DocElement)(aggiornato.Stato.Elementi)
                For Each kv As KeyValuePair(Of String, Byte()) In aggiornato.Stato.Media
                    If _documentState IsNot Nothing AndAlso _documentState.ImmaginiMedia IsNot Nothing Then _documentState.ImmaginiMedia(kv.Key) = kv.Value
                Next
                st.CaretIndex = Math.Min(Math.Max(st.CaretIndex, 0), Math.Max(st.Elements.Count - 1, 0))
            Next
        Catch ex As Exception
            logger.ScriviLog("WGWord.AggiornaPuntiDiAnnullamento: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Try
                _undoStack.Clear()
                _redoStack.Clear()
            Catch
            End Try
        End Try
    End Sub

    ' ---------- Account ----------

    Private Function CollabLeggiAccount() As WGNextcloudDav
        Try
            Return WGAccountNextcloud.Dav()
        Catch ex As Exception
            logger.ScriviLog("WGWord.CollabLeggiAccount: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Avviso non bloccante (centro notifiche) per quello che succede mentre l'utente fa altro, per esempio nel browser.</summary>
    Private Sub NotificaCollab(testo As String)
        Try
            Dim azione As Action(Of String) = PubblicaNovitaCollaborazione
            If azione IsNot Nothing Then azione(testo)
        Catch ex As Exception
            logger.ScriviLog("WGWord.NotificaCollab: " & ex.Message)
        End Try
    End Sub

    Private Sub CollabMessaggio(testo As String)
        Try
            Dim m As New WGMessaggi()
            m.messaggio(testo)
            m.ShowDialog()
        Catch ex As Exception
            logger.ScriviLog("WGWord.CollabMessaggio: " & ex.Message)
        End Try
    End Sub

    Private Sub CollabImpostaAccount(seFatto As Action(Of WGNextcloudDav))
        Try
            WGAccountNextcloud.AggiungiDaBrowser(seFatto)
        Catch ex As Exception
            logger.ScriviLog("WGWord.CollabImpostaAccount: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Esegue l'azione con l'account di Nextcloud; se manca, lo chiede prima.</summary>
    Private Sub CollabConAccount(azione As Action(Of WGNextcloudDav))
        Try
            Dim dav As WGNextcloudDav = CollabLeggiAccount()
            If dav IsNot Nothing Then
                azione(dav)
            Else
                CollabImpostaAccount(azione)
            End If
        Catch ex As Exception
            logger.ScriviLog("WGWord.CollabConAccount: " & ex.Message)
        End Try
    End Sub

    ' ---------- Menu ----------

    Friend Sub CollabAggiungiVoceMenu(m As WGMenu)
        Try
            m.aggiungi("Collaborazione", AddressOf VoceMenuCollaborazione)
        Catch ex As Exception
            logger.ScriviLog("WGWord.CollabAggiungiVoceMenu: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Apre il menu Collaborazione (dalle opzioni del campo di testo Word).</summary>
    Public Sub MostraMenuCollaborazione()
        VoceMenuCollaborazione(Nothing, EventArgs.Empty)
    End Sub

    Private Sub VoceMenuCollaborazione(sender As Object, e As EventArgs)
        Try
            Dim m As New WGMenu()
            If _collab Is Nothing Then
                m.aggiungi("Apri un documento di Nextcloud", AddressOf VoceCollabApri)
                m.aggiungi("Carica questo documento su Nextcloud", AddressOf VoceCollabCarica)
                m.aggiungi("Impostazioni di collaborazione", AddressOf VoceCollabImpostazioni)
            Else
                m.aggiungi("Invita un utente", AddressOf VoceCollabInvita)
                m.aggiungi("Sincronizza ora", AddressOf VoceCollabSincronizza)
                m.aggiungi("Esci dalla collaborazione", AddressOf VoceCollabEsci)
            End If
            m.avvia("Collaborazione", True)
        Catch ex As Exception
            logger.ScriviLog("WGWord.VoceMenuCollaborazione: " & ex.Message)
        End Try
    End Sub

    Private Sub VoceCollabAccount(sender As Object, e As EventArgs)
        Try
            CollabImpostaAccount(Nothing)
        Catch ex As Exception
            logger.ScriviLog("WGWord.VoceCollabAccount: " & ex.Message)
        End Try
    End Sub

    Private Sub CollabAvviata(sessione As WGCollaborazione)
        Try
            _collab = sessione
            AddHandler Me.Disposed, Sub(s As Object, ev As EventArgs)
                                        Try
                                            Dim c As WGCollaborazione = _collab
                                            If c IsNot Nothing Then
                                                ' Le ultime modifiche partono prima di chiudere (al massimo qualche secondo di attesa).
                                                Try
                                                    c.TerminaAsync(True).Wait(6000)
                                                Catch
                                                End Try
                                                c.Dispose()
                                            End If
                                        Catch
                                        End Try
                                    End Sub
        Catch ex As Exception
            logger.ScriviLog("WGWord.CollabAvviata: " & ex.Message)
        End Try
    End Sub

    Private Shared Function CollabUnisciPercorso(cartella As String, nome As String) As String
        If String.IsNullOrEmpty(cartella) Then Return nome
        Return cartella.TrimEnd("/"c) & "/" & nome
    End Function

    Private Shared Function CollabCartellaSuperiore(cartella As String) As String
        Dim i As Integer = cartella.TrimEnd("/"c).LastIndexOf("/"c)
        If i <= 0 Then Return ""
        Return cartella.Substring(0, i)
    End Function

    ''' <summary>Sfoglia le cartelle di Nextcloud. Per aprire mostra anche i file Word; per caricare, la voce "Carica qui" sceglie la cartella.</summary>
    Private Async Sub CollabSfoglia(dav As WGNextcloudDav, cartella As String, perCaricare As Boolean, seScelto As Action(Of String))
        Try
            Dim voci As List(Of WGNextcloudDav.VoceDav) = Await WGProcessoInCorso.EseguiAsync("Lettura della cartella",
                Function() dav.ElencaAsync(cartella, CancellationToken.None))
            If voci Is Nothing Then
                CollabMessaggio("Non è stato possibile leggere la cartella.")
                Return
            End If
            Dim cartelle As List(Of WGNextcloudDav.VoceDav) = voci.Where(Function(v) v.EraCartella AndAlso Not v.Nome.StartsWith(".")).OrderBy(Function(v) v.Nome, StringComparer.CurrentCultureIgnoreCase).ToList()
            Dim file As List(Of WGNextcloudDav.VoceDav) = voci.Where(Function(v) Not v.EraCartella AndAlso v.Nome.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)).OrderBy(Function(v) v.Nome, StringComparer.CurrentCultureIgnoreCase).ToList()
            If Not perCaricare AndAlso cartella = "" AndAlso cartelle.Count = 0 AndAlso file.Count = 0 Then
                CollabMessaggio("Non ci sono documenti Word su Nextcloud.")
                Return
            End If
            Dim m As New WGMenu()
            If perCaricare Then m.aggiungi("Carica qui", Sub(s As Object, ev As EventArgs) seScelto(cartella))
            For Each c As WGNextcloudDav.VoceDav In cartelle
                Dim nome As String = c.Nome
                m.aggiungi(nome, Sub(s As Object, ev As EventArgs) CollabSfoglia(dav, CollabUnisciPercorso(cartella, nome), perCaricare, seScelto))
            Next
            If Not perCaricare Then
                For Each f As WGNextcloudDav.VoceDav In file
                    Dim nome As String = f.Nome
                    m.aggiungi(nome, Sub(s As Object, ev As EventArgs) seScelto(CollabUnisciPercorso(cartella, nome)))
                Next
            End If
            If cartella <> "" Then m.aggiungi("Cartella superiore", Sub(s As Object, ev As EventArgs) CollabSfoglia(dav, CollabCartellaSuperiore(cartella), perCaricare, seScelto))
            Dim titolo As String = If(cartella = "", "Nextcloud", cartella.TrimEnd("/"c).Substring(cartella.TrimEnd("/"c).LastIndexOf("/"c) + 1))
            m.avvia(titolo, True)
        Catch ex As Exception
            logger.ScriviLog("WGWord.CollabSfoglia: " & ex.Message)
            CollabMessaggio("Non è stato possibile leggere la cartella.")
        End Try
    End Sub

    Private Sub VoceCollabApri(sender As Object, e As EventArgs)
        Try
            CollabConAccount(Sub(dav As WGNextcloudDav) CollabSfoglia(dav, "", False, Sub(percorso As String) CollabApriFile(dav, percorso)))
        Catch ex As Exception
            logger.ScriviLog("WGWord.VoceCollabApri: " & ex.Message)
        End Try
    End Sub

    Private Async Sub CollabApriFile(dav As WGNextcloudDav, percorso As String)
        Try
            If _isModified Then
                Dim continua As Boolean = Await WGDomanda.ChiediAsync("Il documento aperto sarà sostituito. Continuare?")
                If Not continua Then Return
            End If
            Dim esito As WGEsitoCollab = Await WGProcessoInCorso.EseguiAsync("Apertura del documento",
                Function() WGCollaborazione.ApriAsync(Me, dav, percorso))
            If esito Is Nothing OrElse esito.Sessione Is Nothing Then
                CollabMessaggio(If(esito Is Nothing OrElse esito.Errore = "", "Non è stato possibile aprire il documento.", esito.Errore))
                Return
            End If
            CollabAvviata(esito.Sessione)
        Catch ex As Exception
            logger.ScriviLog("WGWord.CollabApriFile: " & ex.Message)
            CollabMessaggio("Non è stato possibile aprire il documento.")
        End Try
    End Sub

    Private Sub VoceCollabCarica(sender As Object, e As EventArgs)
        Try
            CollabConAccount(
                Sub(dav As WGNextcloudDav)
                    CollabSfoglia(dav, "", True,
                        Sub(cartella As String)
                            AiutoRevisione.ChiediTesto("Nome del file", _docTitle,
                                Async Sub(nomeFile As String)
                                    Try
                                        If String.IsNullOrWhiteSpace(nomeFile) Then Return
                                        Dim nome As String = nomeFile.Trim()
                                        If Not nome.EndsWith(".docx", StringComparison.OrdinalIgnoreCase) Then nome &= ".docx"
                                        Dim percorso As String = CollabUnisciPercorso(cartella, nome)
                                        Dim esito As WGEsitoCollab = Await WGProcessoInCorso.EseguiAsync("Caricamento del documento",
                                            Function() WGCollaborazione.PubblicaAsync(Me, dav, percorso))
                                        If esito Is Nothing OrElse esito.Sessione Is Nothing Then
                                            CollabMessaggio(If(esito Is Nothing OrElse esito.Errore = "", "Non è stato possibile caricare il documento.", esito.Errore))
                                            Return
                                        End If
                                        CollabAvviata(esito.Sessione)
                                        CollabMessaggio("Documento caricato su Nextcloud.")
                                    Catch exCarica As Exception
                                        logger.ScriviLog("WGWord.VoceCollabCarica: " & exCarica.Message)
                                        CollabMessaggio("Non è stato possibile caricare il documento.")
                                    End Try
                                End Sub)
                        End Sub)
                End Sub)
        Catch ex As Exception
            logger.ScriviLog("WGWord.VoceCollabCarica: " & ex.Message)
        End Try
    End Sub

    Private Sub VoceCollabInvita(sender As Object, e As EventArgs)
        Try
            Dim c As WGCollaborazione = _collab
            If c Is Nothing Then Return
            CollabConAccount(
                Sub(dav As WGNextcloudDav)
                    AiutoRevisione.ChiediTesto("Utente da invitare", "",
                        Async Sub(utente As String)
                            Try
                                If String.IsNullOrWhiteSpace(utente) Then Return
                                Dim nome As String = utente.Trim()
                                Dim esito As WGNextcloudDav.RisultatoDav = Await WGProcessoInCorso.EseguiAsync("Invio dell'invito",
                                    Function() dav.CondividiConUtenteAsync(c.Percorso, nome, CancellationToken.None, 3))
                                If esito.Riuscito Then
                                    CollabMessaggio("Invito inviato a " & nome & ".")
                                ElseIf esito.Messaggio <> "" Then
                                    CollabMessaggio("Invito non inviato: " & esito.Messaggio)
                                Else
                                    CollabMessaggio(WGCollaborazione.DescriviErrore(esito))
                                End If
                            Catch exInvito As Exception
                                logger.ScriviLog("WGWord.VoceCollabInvita: " & exInvito.Message)
                                CollabMessaggio("Invito non inviato.")
                            End Try
                        End Sub)
                End Sub)
        Catch ex As Exception
            logger.ScriviLog("WGWord.VoceCollabInvita: " & ex.Message)
        End Try
    End Sub

    Private Async Sub VoceCollabSincronizza(sender As Object, e As EventArgs)
        Try
            Dim c As WGCollaborazione = _collab
            If c Is Nothing Then Return
            Await WGProcessoInCorso.EseguiAsync("Sincronizzazione del documento", Function() c.SincronizzaOraAsync())
        Catch ex As Exception
            logger.ScriviLog("WGWord.VoceCollabSincronizza: " & ex.Message)
            CollabMessaggio("Sincronizzazione non riuscita.")
        End Try
    End Sub

    ''' <summary>Le ultime cose successe nella collaborazione in tempo reale (la più recente per prima): collegamento, messaggi, invii, sospensioni.</summary>

    Private Async Sub VoceCollabEsci(sender As Object, e As EventArgs)
        Try
            Dim c As WGCollaborazione = _collab
            If c Is Nothing Then Return
            Await WGProcessoInCorso.EseguiAsync("Uscita dalla collaborazione", Function() c.TerminaAsync())
            c.Dispose()
            _collab = Nothing
            CollabMessaggio("Collaborazione terminata.")
        Catch ex As Exception
            logger.ScriviLog("WGWord.VoceCollabEsci: " & ex.Message)
            CollabMessaggio("Uscita non riuscita.")
        End Try
    End Sub

End Class
