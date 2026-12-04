Imports System.Collections.Generic
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks

' Collaborazione in tempo reale con l'editor online (Euro-Office): parte di WGCollaborazione che manda e riceve le modifiche man mano
' che avvengono, invece di leggere e riscrivere il file. Il documento dell'editor online è tenuto come modello di oggetti (WGEoModello);
' a ogni giro si costruisce da lì la versione "remota", si unisce con quella locale come per il file (unione a tre vie) e si manda al server
' la differenza tra la versione remota e quella unita.
' Si trasmettono il testo, la formattazione di caratteri e paragrafi (grassetto, corsivo, sottolineato, barrato, grandezza, colore, evidenziatore, carattere,
' apice e pedice, maiuscolo, allineamento, rientro, spaziature, stile titolo) e i paragrafi aggiunti o tolti, anche nelle celle. Non si trasmettono la struttura delle tabelle (righe, colonne, tabelle nuove), le immagini aggiunte o tolte, i collegamenti nuovi, i commenti e gli elenchi: se uno dei due lati li cambia la sessione dal vivo si sospende e riprende la sincronizzazione del file.
Friend NotInheritable Partial Class WGCollaborazione

    ' Le modifiche locali partono dopo una breve pausa nella scrittura, e comunque almeno ogni mezzo secondo anche se si scrive di continuo.
    Private Const AttesaInvioLiveMs As Integer = 120
    Private Const AttesaMassimaInvioLiveMs As Integer = 500
    Private Const AttesaSalvataggioEditorMs As Integer = 40000

    Private _live As WGEuroOfficeSessione = Nothing
    Private _liveAvvio As Boolean = False
    Private _liveRemotoCambiato As Boolean = False
    ' Vero se, all'ingresso, il documento in memoria dell'editor online ha già un testo diverso dal file: va portato nell'editor.
    Private _liveDaAggiornare As Boolean = False
    ' Quali oggetti dell'editor online corrispondono agli elementi di WinGabriel: identificatore del paragrafo o della tabella -> elemento.
    Private _corrispondenza As New Dictionary(Of String, DocElement)
    ' Paragrafi iniziali vuoti che l'editor online ha e WinGabriel non mostra.
    Private _liveSaltati As New HashSet(Of String)
    ' Le righe di tabella dell'editor online e le righe corrispondenti di WinGabriel.
    Private _corrRighe As New Dictionary(Of String, DocTableRow)
    ' Le celle dell'editor online e le celle corrispondenti di WinGabriel.
    Private _corrCelle As New Dictionary(Of String, DocTableCell)
    Private _sospesoDal As DateTime = DateTime.MinValue
    Private _tentativiAllinea As Integer = 0
    Private _ultimoRiavvioLive As DateTime = DateTime.MinValue
    ' Quante sospensioni (o tentativi di ripresa falliti) di seguito: allunga l'attesa prima del prossimo tentativo e decide quando avvisare.
    Private _sospensioniDiSeguito As Integer = 0
    Private _pausaNotificata As Boolean = False

    ' Esito della preparazione di un giro: le modifiche da mandare e il documento unito, oppure il motivo per cui non si può continuare.
    Private NotInheritable Class PreparazioneLive
        Public Property Pronte As WGEoModifichePronte = Nothing
        Public Property Unito As WGEstatoDoc = Nothing
        Public Property Sospendi As String = ""
        Public Property Ritenta As Boolean = False
        Public Property Notifiche As New List(Of String)
        Public Property NienteDaFare As Boolean = False
    End Class

    ' Copia indipendente di uno stato del documento.
    Private Shared Function CopiaEstato(s As WGEstatoDoc) As WGEstatoDoc
        Dim e As New WGEstatoDoc()
        e.Elementi = New List(Of DocElement)(s.Elementi.Select(Function(x) x.Clone()).Where(Function(x) x IsNot Nothing))
        e.Media = New Dictionary(Of String, Byte())(s.Media)
        For Each kv As KeyValuePair(Of String, List(Of String)) In s.Commenti
            e.Commenti(kv.Key) = New List(Of String)(kv.Value)
        Next
        e.Intestazione = s.Intestazione
        e.PiePagina = s.PiePagina
        e.Pagina = New Dictionary(Of String, Integer)(s.Pagina)
        e.Stili = New Dictionary(Of String, Integer)(s.Stili)
        e.Relazioni = New Dictionary(Of String, String)(s.Relazioni)
        e.PercorsoOrigine = s.PercorsoOrigine
        e.CalcolaFirme()
        Return e
    End Function

    ' Prova ad avviare la sessione in tempo reale. docx è il contenuto del file che ha dato il documento di partenza.
    Private Async Function AvviaLiveAsync(docx As Byte(), Optional riavvio As Boolean = False) As Task
        Try
            _liveAvvio = True
            ' Se nelle impostazioni di collaborazione il tempo reale è disattivato si sincronizza solo il file.
            If Not WGWord.CollabTempoRealeAttivo() Then Return
            ' Prima si prova con l'editor vero nella scheda nascosta del browser; se non c'è o non funziona, con il vecchio sistema.
            If Await ProvaEditorAsync(riavvio).ConfigureAwait(False) Then Return
            Dim r As WGEoEsitoSessione = Await WGEuroOfficeSessione.AvviaAsync(_dav, _percorso, docx, CancellationToken.None).ConfigureAwait(False)
            If r.Sessione Is Nothing Then
                WGTracciaLive.Aggiungi("avvio non riuscito: " & r.Errore)
                If riavvio Then _sospensioniDiSeguito += 1
                If Not riavvio Then Notifica("Collaborazione in tempo reale non disponibile: " & r.Errore & " Si sincronizza il file.")
                Return
            End If
            Dim s As WGEuroOfficeSessione = r.Sessione
            Dim motivo As String = AllineaLive(s, _base)
            If motivo <> "" Then
                WGTracciaLive.Aggiungi("avvio non riuscito: " & motivo)
                If riavvio Then _sospensioniDiSeguito += 1
                s.Dispose()
                If Not riavvio Then Notifica("Collaborazione in tempo reale non disponibile: " & motivo & " Si sincronizza il file.")
                Return
            End If
            AddHandler s.Cambiata, AddressOf LiveCambiata
            AddHandler s.Persa, AddressOf LivePersa
            _live = s
            _tentativiAllinea = 0
            ' Non si segna l'editor come modificato: il file appena aperto coincide con quello locale.
            ' Se l'editor online ha già modifiche non salvate, il primo giro le porta nel documento.
            If _liveDaAggiornare Then
                _liveRemotoCambiato = True
                _ultimaModifica = DateTime.UtcNow
            End If
            WGTracciaLive.Aggiungi("sessione in tempo reale attiva")
            _sospesoDal = DateTime.MinValue
            If Not riavvio Then
                Notifica("Collaborazione in tempo reale attiva.")
            ElseIf _pausaNotificata Then
                Notifica("Collaborazione in tempo reale ripresa.")
            End If
            _pausaNotificata = False
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.AvviaLiveAsync: " & ex.Message & Environment.NewLine & ex.StackTrace)
        Finally
            _liveAvvio = False
        End Try
    End Function

    ' Dopo una sospensione si riprova da soli a tornare in tempo reale (il motivo è quasi sempre una modifica di un altro editor che non si
    ' è saputa seguire): si rilegge il file e ci si ricollega all'editor online, che ridà le modifiche non ancora salvate degli altri.
    Private Sub RiavviaLiveSeServe()
        Try
            If _live IsNot Nothing OrElse _editor IsNot Nothing OrElse _liveAvvio OrElse _terminata Then Return
            If _sospesoDal = DateTime.MinValue OrElse _base Is Nothing Then Return
            Dim ora As DateTime = DateTime.UtcNow
            ' Prima ripresa dopo un secondo e mezzo; se non basta l'attesa raddoppia, fino a 40 secondi.
            Dim attesa As Double = Math.Min(1500.0 * Math.Pow(2.0, Math.Min(Math.Max(_sospensioniDiSeguito - 1, 0), 5)), 40000.0)
            If (ora - _sospesoDal).TotalMilliseconds < attesa Then Return
            If (ora - _ultimoRiavvioLive).TotalMilliseconds < attesa Then Return
            If _rete.CurrentCount = 0 Then Return
            _ultimoRiavvioLive = ora
            _liveAvvio = True
            Dim t As Task = Task.Run(Function() RiavviaLiveAsync())
        Catch ex As Exception
            _liveAvvio = False
            _log.ScriviLog("WGCollaborazione.RiavviaLiveSeServe: " & ex.Message)
        End Try
    End Sub

    Private Async Function RiavviaLiveAsync() As Task
        Try
            WGTracciaLive.Aggiungi("tentativo di tornare in tempo reale")
            Dim lettura As WGNextcloudDav.RisultatoDav = Await _dav.LeggiAsync(_percorso, CancellationToken.None, "").ConfigureAwait(False)
            If lettura Is Nothing OrElse lettura.Stato <> 200 OrElse lettura.Dati Is Nothing Then
                WGTracciaLive.Aggiungi("tentativo di tornare in tempo reale: file non letto")
                _liveAvvio = False
                Return
            End If
            Await AvviaLiveAsync(lettura.Dati, True).ConfigureAwait(False)
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.RiavviaLiveAsync: " & ex.Message & Environment.NewLine & ex.StackTrace)
            _liveAvvio = False
        End Try
    End Function

    ' Mette in corrispondenza gli oggetti dell'editor online con gli elementi dello stato indicato. La struttura deve coincidere, altrimenti
    ' si manderebbero modifiche sbagliate. Il testo può già differire: sono le modifiche non ancora salvate degli altri, e il primo giro le porta
    ' nell'editor. Restituisce "" se va bene, altrimenti il motivo.
    Private Function AllineaLive(s As WGEuroOfficeSessione, stato As WGEstatoDoc) As String
        Try
            Return s.ConBlocco(
                Function() As String
                    Dim m As WGEoModello = s.Modello
                    Dim corpo As List(Of String) = m.Documento.Contenuto
                    Dim elementi As List(Of DocElement) = stato.Elementi
                    Dim saltati As Integer = corpo.Count - elementi.Count
                    If saltati < 0 Then Return "il documento ha meno elementi di quelli dell'editor online."
                    Dim nuovi As New HashSet(Of String)
                    For i As Integer = 0 To saltati - 1
                        Dim n As WGEoNodo = m.Nodo(corpo(i))
                        If n Is Nothing OrElse n.Tipo <> WGEoTipoNodo.Paragrafo OrElse Not String.IsNullOrWhiteSpace(m.TestoParagrafo(n.Id)) Then Return "gli elementi iniziali non coincidono."
                        nuovi.Add(n.Id)
                    Next
                    Dim corr As New Dictionary(Of String, DocElement)
                    Dim righe As New Dictionary(Of String, DocTableRow)
                    Dim celleMap As New Dictionary(Of String, DocTableCell)
                    Dim testoDiverso As Boolean = False
                    For i As Integer = 0 To elementi.Count - 1
                        Dim id As String = corpo(i + saltati)
                        Dim n As WGEoNodo = m.Nodo(id)
                        Dim motivo As String = AbbinaElemento(m, n, elementi(i), corr, righe, celleMap, testoDiverso)
                        If motivo <> "" Then Return motivo
                    Next
                    _corrispondenza = corr
                    _corrRighe = righe
                    _corrCelle = celleMap
                    _liveSaltati = nuovi
                    _liveDaAggiornare = testoDiverso
                    Return ""
                End Function)
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.AllineaLive: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Return "controllo del documento non riuscito."
        End Try
    End Function

    Private Shared Function AbbinaElemento(m As WGEoModello, n As WGEoNodo, el As DocElement, corr As Dictionary(Of String, DocElement), righe As Dictionary(Of String, DocTableRow), celleMap As Dictionary(Of String, DocTableCell), ByRef testoDiverso As Boolean) As String
        If n Is Nothing Then Return "un elemento dell'editor online non si trova."
        Dim p As DocParagraph = TryCast(el, DocParagraph)
        Dim t As DocTable = TryCast(el, DocTable)
        If n.Tipo = WGEoTipoNodo.Paragrafo AndAlso p IsNot Nothing Then
            If p.GetText() <> m.TestoParagrafo(n.Id) Then testoDiverso = True
            corr(n.Id) = p
            Return ""
        End If
        If n.Tipo = WGEoTipoNodo.Tabella AndAlso t IsNot Nothing Then
            If t.Rows.Count <> n.Contenuto.Count Then Return "una tabella ha un numero di righe diverso da quello dell'editor online."
            corr(n.Id) = t
            For r As Integer = 0 To t.Rows.Count - 1
                Dim riga As WGEoNodo = m.Nodo(n.Contenuto(r))
                If riga Is Nothing OrElse riga.Contenuto.Count <> t.Rows(r).Cells.Count Then Return "una riga di tabella ha un numero di celle diverso da quello dell'editor online."
                righe(riga.Id) = t.Rows(r)
                For c As Integer = 0 To t.Rows(r).Cells.Count - 1
                    Dim cella As WGEoNodo = m.Nodo(riga.Contenuto(c))
                    Dim dc As DocTableCell = t.Rows(r).Cells(c)
                    If cella Is Nothing OrElse cella.Contenuto.Count <> dc.Paragraphs.Count Then Return "una cella di tabella ha un numero di paragrafi diverso da quello dell'editor online."
                    celleMap(cella.Id) = dc
                    For k As Integer = 0 To dc.Paragraphs.Count - 1
                        If dc.Paragraphs(k).GetText() <> m.TestoParagrafo(cella.Contenuto(k)) Then testoDiverso = True
                        corr(cella.Contenuto(k)) = dc.Paragraphs(k)
                    Next
                Next
            Next
            Return ""
        End If
        Return "un elemento del documento è di tipo diverso da quello dell'editor online."
    End Function

    Private Sub LiveCambiata()
        WGTracciaLive.Aggiungi("l'editor online ha modifiche nuove da portare qui")
        _liveRemotoCambiato = True
    End Sub

    Private Sub LivePersa(motivo As String)
        Try
            _liveRemotoCambiato = True ' il ciclo se ne accorge e sospende
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.LivePersa: " & ex.Message)
        End Try
    End Sub

    ' La sessione in tempo reale si ferma: si lascia l'editor online e si torna a sincronizzare il file, dopo aver dato il tempo all'editor online
    ' di salvare quello che ha (se non c'è nessun altro, salva da solo pochi secondi dopo che si è usciti).
    Private Sub SospendiLive(motivo As String)
        Try
            WGTracciaLive.Aggiungi("tempo reale sospeso: " & motivo)
            Dim s As WGEuroOfficeSessione = _live
            _live = Nothing
            _tentativiAllinea = 0
            If s IsNot Nothing Then s.Dispose()
            Dim ed As WGEditorSessione = _editor
            _editor = Nothing
            If ed IsNot Nothing Then ed.Dispose()
            _sospesoDal = DateTime.UtcNow
            _modificheDaInviare = True
            _ultimaModifica = DateTime.UtcNow
            _sospensioniDiSeguito += 1
            ' Il collegamento si ristabilisce da solo: si avvisa soltanto se la pausa si ripete e si deve ricorrere al file.
            If _sospensioniDiSeguito >= 3 AndAlso Not _pausaNotificata Then
                _pausaNotificata = True
                Notifica("Collaborazione in tempo reale in pausa: " & motivo & " Si sincronizza il file e si riprova da soli.")
            End If
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.SospendiLive: " & ex.Message)
        End Try
    End Sub

    ' ---------- Costruzione della versione remota ----------

    ' Un paragrafo di WinGabriel con il testo indicato.
    Private Shared Function NuovoParagrafoDoc(testo As String) As DocParagraph
        Dim p As New DocParagraph()
        Dim r As New DocRun()
        r.Text = testo
        p.Runs.Add(r)
        Return p
    End Function

    ' Il paragrafo di WinGabriel che corrisponde a un paragrafo dell'editor online: quello dell'ultima versione sincronizzata con il testo e la
    ' formattazione che l'editor online ha scritto dopo, oppure uno nuovo.
    Private Function ParagrafoRemoto(m As WGEoModello, idp As String) As DocParagraph
        Dim bp As DocParagraph = Nothing
        Dim el As DocElement = Nothing
        If _corrispondenza.TryGetValue(idp, el) Then bp = TryCast(el, DocParagraph)
        Dim testo As String = m.TestoParagrafo(idp)
        Dim p As DocParagraph
        If bp IsNot Nothing Then
            p = DirectCast(bp.Clone(), DocParagraph)
            WGTestoParagrafo.Applica(p, testo)
        Else
            p = NuovoParagrafoDoc(testo)
        End If
        Dim nodo As WGEoNodo = m.Nodo(idp)
        If nodo Is Nothing Then Return p
        WGEoProp.ApplicaAParagrafo(p, nodo.Props)
        Dim elenco As Object = Nothing
        If nodo.Props.TryGetValue(WGEoProp.Elenco, elenco) Then
            Dim wg As String = m.ElencoPerWinGabriel(CStr(elenco))
            If wg = "" Then
                p.IsListItem = False
                p.NumberingId = 0
            Else
                Dim parti As String() = wg.Split("|"c)
                p.IsListItem = True
                p.NumberingId = Integer.Parse(parti(0), Globalization.CultureInfo.InvariantCulture)
                p.NumberingLevel = Integer.Parse(parti(1), Globalization.CultureInfo.InvariantCulture)
            End If
        End If
        Dim pos As Integer = 0
        For Each idRun As String In nodo.Contenuto
            Dim run As WGEoNodo = m.Nodo(idRun)
            If run Is Nothing Then Continue For
            Dim figli As New List(Of WGEoNodo)
            Dim href As String = ""
            If run.Tipo = WGEoTipoNodo.Collegamento Then
                Dim h As Object = Nothing
                run.Props.TryGetValue("href", h)
                href = If(h Is Nothing, "", CStr(h))
                For Each idr As String In run.Contenuto
                    Dim r2 As WGEoNodo = m.Nodo(idr)
                    If r2 IsNot Nothing AndAlso r2.Tipo = WGEoTipoNodo.Run Then figli.Add(r2)
                Next
            ElseIf run.Tipo = WGEoTipoNodo.Run Then
                figli.Add(run)
            End If
            For Each fr As WGEoNodo In figli
                Dim lung As Integer = 0
                For Each e As WGEoElemento In fr.Elementi
                    lung += e.Carattere().Length
                Next
                Dim props As New Dictionary(Of String, Object)(fr.Props)
                If run.Tipo = WGEoTipoNodo.Collegamento Then props(WGEoProp.Collegamento) = href
                If props.Count > 0 AndAlso lung > 0 Then WGTestoParagrafo.ApplicaFormato(p, pos, pos + lung, props)
                pos += lung
            Next
        Next
        Return p
    End Function

    ' La versione remota: lo stato di partenza con il testo e i paragrafi come li ha ora l'editor online. Nothing in caso di struttura che
    ' WinGabriel non sa rappresentare; in "motivo" il perché.
    Private Function CostruisciRemoto(m As WGEoModello, ByRef ids As List(Of String), ByRef motivo As String) As WGEstatoDoc
        Dim r As WGEstatoDoc = CopiaEstato(_base)
        r.Elementi.Clear()
        ids = New List(Of String)
        Dim inCoda As Boolean = False
        For Each id As String In m.Documento.Contenuto
            If Not inCoda AndAlso _liveSaltati.Contains(id) Then Continue For
            inCoda = True
            Dim n As WGEoNodo = m.Nodo(id)
            If n Is Nothing Then
                motivo = "un elemento dell'editor online non si trova."
                Return Nothing
            End If
            Dim base As DocElement = Nothing
            _corrispondenza.TryGetValue(id, base)
            If n.Tipo = WGEoTipoNodo.Paragrafo Then
                r.Elementi.Add(ParagrafoRemoto(m, id))
            ElseIf n.Tipo = WGEoTipoNodo.Tabella Then
                Dim bt As DocTable = TryCast(base, DocTable)
                Dim t As DocTable
                If bt Is Nothing Then
                    ' Tabella creata da un altro utente: si costruisce da quello che dice l'editor online.
                    t = New DocTable()
                    bt = New DocTable()
                Else
                    t = DirectCast(bt.Clone(), DocTable)
                End If
                Dim modelloRiga As DocTableRow = If(bt.Rows.Count > 0, bt.Rows(0), Nothing)
                Dim nuoveRighe As New List(Of DocTableRow)
                For Each idRiga As String In n.Contenuto
                    Dim riga As WGEoNodo = m.Nodo(idRiga)
                    If riga Is Nothing Then
                        motivo = "un elemento dell'editor online non si trova."
                        Return Nothing
                    End If
                    Dim br As DocTableRow = Nothing
                    _corrRighe.TryGetValue(idRiga, br)
                    Dim nr As DocTableRow
                    If br IsNot Nothing Then
                        nr = br.Clone()
                    ElseIf modelloRiga IsNot Nothing AndAlso modelloRiga.Cells.Count = riga.Contenuto.Count Then
                        nr = modelloRiga.Clone()
                        For Each cl As DocTableCell In nr.Cells
                            cl.Paragraphs = New List(Of DocParagraph) From {NuovoParagrafoDoc("")}
                        Next
                    Else
                        ' Riga nuova di un altro utente senza una riga di riferimento (tabella nuova o numero di celle diverso): celle semplici.
                        nr = New DocTableRow()
                        For Each idCella As String In riga.Contenuto
                            Dim nodoCella As WGEoNodo = m.Nodo(idCella)
                            Dim nc As New DocTableCell()
                            Dim larghezza As Object = Nothing
                            If nodoCella IsNot Nothing AndAlso nodoCella.Props.TryGetValue("cellW", larghezza) Then
                                nc.WidthTwips = CInt(Math.Round(CDbl(larghezza) * 1440.0 / 25.4))
                            End If
                            nc.Paragraphs = New List(Of DocParagraph) From {NuovoParagrafoDoc("")}
                            nr.Cells.Add(nc)
                        Next
                    End If
                    If riga.Contenuto.Count <> nr.Cells.Count OrElse riga.Contenuto.Any(Function(idc) Not _corrCelle.ContainsKey(idc)) Then
                        ' Colonne aggiunte o tolte da un altro utente: le celle che c'erano restano quelle di WinGabriel, le nuove sono semplici.
                        Dim celleNuove As New List(Of DocTableCell)
                        For Each idCella As String In riga.Contenuto
                            Dim vecchia As DocTableCell = Nothing
                            If _corrCelle.TryGetValue(idCella, vecchia) Then
                                celleNuove.Add(vecchia.Clone())
                            Else
                                Dim nodoNuovo As WGEoNodo = m.Nodo(idCella)
                                Dim cn As New DocTableCell()
                                Dim larg As Object = Nothing
                                If nodoNuovo IsNot Nothing AndAlso nodoNuovo.Props.TryGetValue("cellW", larg) Then cn.WidthTwips = CInt(Math.Round(CDbl(larg) * 1440.0 / 25.4))
                                cn.Paragraphs = New List(Of DocParagraph) From {NuovoParagrafoDoc("")}
                                celleNuove.Add(cn)
                            End If
                        Next
                        nr.Cells = celleNuove
                    End If
                    For ci As Integer = 0 To nr.Cells.Count - 1
                        Dim cella As WGEoNodo = m.Nodo(riga.Contenuto(ci))
                        Dim dc As DocTableCell = nr.Cells(ci)
                        Dim nuovi As New List(Of DocParagraph)
                        For Each idp As String In cella.Contenuto
                            nuovi.Add(ParagrafoRemoto(m, idp))
                        Next
                        dc.Paragraphs = nuovi
                    Next
                    nuoveRighe.Add(nr)
                Next
                t.Rows = nuoveRighe
                r.Elementi.Add(t)
            Else
                motivo = "elemento del documento non gestito."
                Return Nothing
            End If
            ids.Add(id)
        Next
        r.Firme = Nothing
        r.CalcolaFirme()
        Return r
    End Function

    ' ---------- Differenza da mandare ----------

    ' Quante immagini ha il paragrafo.
    Private Shared Function Immagini(p As DocParagraph) As Integer
        If p.Runs Is Nothing Then Return 0
        Return p.Runs.Where(Function(r) r IsNot Nothing AndAlso r.IsImage).Count()
    End Function

    Private Shared Function Testi(el As List(Of DocElement)) As List(Of String)
        Return el.Select(Function(x) WGUnioneDocumento.TestoElemento(x)).ToList()
    End Function

    ' Allinea due elenchi di paragrafi (o elementi) e produce le modifiche per portare quello del server (a) a quello unito (b) dentro il
    ' contenitore indicato. idA: gli identificatori degli elementi di a. offset: quanti elementi del server stanno prima del primo di a.
    Private Shared Function DifferenzaElenco(m As WGEoModello, media As Dictionary(Of String, Byte()), corr As Dictionary(Of String, DocElement), idContenitore As String, offset As Integer, a As List(Of DocElement), idA As List(Of String), b As List(Of DocElement), res As WGEoModifichePronte, ByRef motivo As String) As Boolean
        Dim fa As List(Of String) = a.Select(Function(x) WGUnioneDocumento.Firma(x, media)).ToList()
        Dim fb As List(Of String) = b.Select(Function(x) WGUnioneDocumento.Firma(x, media)).ToList()
        Dim ta As List(Of String) = Testi(a)
        Dim tb As List(Of String) = Testi(b)
        Dim abbina As Integer() = WGUnioneDocumento.AbbinaConSomiglianza(fa, fb, ta, tb)
        ' i tipi devono coincidere: un paragrafo non diventa una tabella
        For i As Integer = 0 To a.Count - 1
            If abbina(i) >= 0 AndAlso (TypeOf a(i) Is DocTable) <> (TypeOf b(abbina(i)) Is DocTable) Then abbina(i) = -1
        Next
        Dim abbinatoB As New HashSet(Of Integer)
        For i As Integer = 0 To a.Count - 1
            If abbina(i) >= 0 Then abbinatoB.Add(abbina(i))
        Next

        ' 1. togliere gli elementi che non ci sono più, partendo dal fondo
        For i As Integer = a.Count - 1 To 0 Step -1
            If abbina(i) < 0 Then m.RimuoviVoce(idContenitore, offset + i, idA(i), res)
        Next

        ' 2. aggiungere i nuovi, in ordine: ognuno va nella sua posizione finale
        For j As Integer = 0 To b.Count - 1
            If abbinatoB.Contains(j) Then Continue For
            If TypeOf b(j) Is DocTable Then
                If Not CreaTabellaNuova(m, idContenitore, offset + j, DirectCast(b(j), DocTable), res, motivo) Then Return False
                Continue For
            End If
            Dim p As DocParagraph = TryCast(b(j), DocParagraph)
            If p IsNot Nothing AndAlso p.IsPageBreak Then
                motivo = "è stata aggiunta un'interruzione di pagina."
                Return False
            End If
            If p IsNot Nothing AndAlso Immagini(p) > 0 Then
                motivo = "è stata aggiunta un'immagine."
                Return False
            End If
            Dim idNuovo As String = m.NuovoParagrafo(idContenitore, offset + j, If(p IsNot Nothing, p.GetText(), ""), res)
            If idNuovo <> "" AndAlso p IsNot Nothing Then m.Formatta(idNuovo, p, Nothing, res)
        Next

        ' 3. gli abbinati: cambia il testo, o il contenuto delle celle
        For i As Integer = 0 To a.Count - 1
            If abbina(i) < 0 Then Continue For
            Dim pa As DocParagraph = TryCast(a(i), DocParagraph)
            Dim pb As DocParagraph = TryCast(b(abbina(i)), DocParagraph)
            If pa IsNot Nothing AndAlso pb IsNot Nothing Then
                If pa.IsPageBreak <> pb.IsPageBreak Then
                    motivo = "è stata aggiunta o tolta un'interruzione di pagina."
                    Return False
                End If
                If Immagini(pa) <> Immagini(pb) Then
                    motivo = "sono state aggiunte o tolte delle immagini."
                    Return False
                End If
                If pa.GetText() <> pb.GetText() Then m.CambiTesto(idA(i), pb.GetText(), res)
                ' Base di formattazione: il paragrafo com'è ora sul server, non quello dell'ultimo giro. Così il testo appena
                ' arrivato dagli altri non viene rimandato indietro come formattazione nuova.
                m.Formatta(idA(i), pb, pa, res)
            Else
                Dim ta2 As DocTable = TryCast(a(i), DocTable)
                Dim tb2 As DocTable = TryCast(b(abbina(i)), DocTable)
                If ta2 IsNot Nothing AndAlso tb2 IsNot Nothing Then
                    If Not DifferenzaTabella(m, media, corr, idA(i), ta2, tb2, res, motivo) Then Return False
                End If
            End If
        Next
        Return True
    End Function

    ' Una tabella nuova (di sole celle semplici) con il contenuto di quella di WinGabriel.
    Private Shared Function CreaTabellaNuova(m As WGEoModello, idContenitore As String, posizione As Integer, t As DocTable, res As WGEoModifichePronte, ByRef motivo As String) As Boolean
        If idContenitore <> WGEuroOfficeCodec.IdDocumento Then
            motivo = "è stata aggiunta una tabella dentro una cella."
            Return False
        End If
        If t.Rows.Count = 0 OrElse t.Rows(0).Cells.Count = 0 OrElse t.Rows.Any(Function(r) r.Cells.Count <> t.Rows(0).Cells.Count) OrElse t.Rows.Any(Function(r) r.Cells.Any(Function(c) c.ColSpan <> 1 OrElse c.RowSpan <> 1)) Then
            motivo = "è stata aggiunta una tabella con celle unite."
            Return False
        End If
        Dim colonne As Integer = t.Rows(0).Cells.Count
        Dim larghezze As New List(Of Double)
        For Each c As DocTableCell In t.Rows(0).Cells
            larghezze.Add(If(c.WidthTwips > 0, c.WidthTwips * 25.4 / 1440.0, 170.0 / colonne))
        Next
        Dim tab As WGEoNodo = m.NuovaTabella(idContenitore, posizione, t.Rows.Count, larghezze, res)
        If tab Is Nothing Then
            motivo = "non è stato possibile aggiungere la tabella."
            Return False
        End If
        For ri As Integer = 0 To t.Rows.Count - 1
            Dim riga As WGEoNodo = m.Nodo(tab.Contenuto(ri))
            For ci As Integer = 0 To colonne - 1
                Dim cella As WGEoNodo = m.Nodo(riga.Contenuto(ci))
                Dim paragrafi As List(Of DocParagraph) = t.Rows(ri).Cells(ci).Paragraphs
                If paragrafi.Count = 0 Then Continue For
                Dim primo As DocParagraph = paragrafi(0)
                If primo.GetText() <> "" Then m.CambiTesto(cella.Contenuto(0), primo.GetText(), res)
                m.Formatta(cella.Contenuto(0), primo, Nothing, res)
                For k As Integer = 1 To paragrafi.Count - 1
                    Dim idk As String = m.NuovoParagrafo(cella.IdContenitore, k, paragrafi(k).GetText(), res)
                    If idk <> "" Then m.Formatta(idk, paragrafi(k), Nothing, res)
                Next
            Next
        Next
        Return True
    End Function

    Private Shared Function TestoRiga(r As DocTableRow) As String
        Return String.Join(ChrW(9), r.Cells.Select(Function(c) String.Join(ChrW(10), c.Paragraphs.Select(Function(p) p.GetText()))))
    End Function

    ' Il testo di una colonna (le celle di tutte le righe).
    Private Shared Function TestoColonna(t As DocTable, c As Integer) As String
        Return String.Join(ChrW(1), t.Rows.Select(Function(r) String.Join(ChrW(10), r.Cells(c).Paragraphs.Select(Function(p) p.GetText()))))
    End Function

    ' Dove è la colonna aggiunta (b ne ha una in più) o tolta (a ne ha una in più): la posizione dopo la quale i testi tornano uguali.
    Private Shared Function PosizioneColonnaDiversa(a As DocTable, b As DocTable, aggiunta As Boolean) As Integer
        Dim lungo As DocTable = If(aggiunta, b, a)
        Dim corto As DocTable = If(aggiunta, a, b)
        Dim nCorto As Integer = corto.Rows(0).Cells.Count
        For k As Integer = nCorto To 0 Step -1
            Dim ok As Boolean = True
            For c As Integer = 0 To nCorto - 1
                If TestoColonna(corto, c) <> TestoColonna(lungo, If(c < k, c, c + 1)) Then
                    ok = False
                    Exit For
                End If
            Next
            If ok Then Return k
        Next
        Return -1
    End Function

    ' La tabella con una colonna vuota in più (in posizione k) o con la colonna k tolta, per confrontarla con quella che ha ora l'editor.
    Private Shared Function ConColonna(t As DocTable, k As Integer, aggiungi As Boolean) As DocTable
        Dim copia As DocTable = DirectCast(t.Clone(), DocTable)
        For Each r As DocTableRow In copia.Rows
            If aggiungi Then
                Dim modello As DocTableCell = r.Cells(Math.Min(Math.Max(k - 1, 0), r.Cells.Count - 1))
                Dim nuova As DocTableCell = modello.Clone()
                nuova.Paragraphs = New List(Of DocParagraph) From {NuovoParagrafoDoc("")}
                r.Cells.Insert(Math.Min(k, r.Cells.Count), nuova)
            ElseIf k < r.Cells.Count Then
                r.Cells.RemoveAt(k)
            End If
        Next
        Return copia
    End Function

    Private Shared Function DifferenzaTabella(m As WGEoModello, media As Dictionary(Of String, Byte()), corr As Dictionary(Of String, DocElement), idTabella As String, a As DocTable, b As DocTable, res As WGEoModifichePronte, ByRef motivo As String) As Boolean
        Dim tn As WGEoNodo = m.Nodo(idTabella)
        If tn Is Nothing Then
            motivo = "una tabella non si trova."
            Return False
        End If
        Dim colonne As Integer = If(a.Rows.Count > 0, a.Rows(0).Cells.Count, 0)
        Dim colonneB As Integer = If(b.Rows.Count > 0, b.Rows(0).Cells.Count, 0)
        If a.Rows.Any(Function(r) r.Cells.Count <> colonne) OrElse b.Rows.Any(Function(r) r.Cells.Count <> colonneB) OrElse a.Rows.Any(Function(r) r.Cells.Any(Function(c) c.ColSpan <> 1)) OrElse b.Rows.Any(Function(r) r.Cells.Any(Function(c) c.ColSpan <> 1)) Then
            motivo = "sono state unite o divise delle celle di una tabella."
            Return False
        End If
        If colonneB <> colonne Then
            ' Una colonna aggiunta o tolta (le righe restano le stesse): si manda la colonna, poi il contenuto delle celle si confronta come sempre.
            If Math.Abs(colonneB - colonne) <> 1 OrElse a.Rows.Count <> b.Rows.Count Then
                motivo = "sono state cambiate più colonne o insieme anche le righe di una tabella."
                Return False
            End If
            If colonneB > colonne Then
                Dim k As Integer = PosizioneColonnaDiversa(a, b, True)
                If k < 0 OrElse Not m.NuovaColonna(idTabella, k, res) Then
                    motivo = "non è stato possibile aggiungere la colonna."
                    Return False
                End If
                a = ConColonna(a, k, True)
            Else
                Dim k As Integer = PosizioneColonnaDiversa(a, b, False)
                If k < 0 OrElse Not m.RimuoviColonna(idTabella, k, res) Then
                    motivo = "non è stato possibile togliere la colonna."
                    Return False
                End If
                a = ConColonna(a, k, False)
            End If
            colonne = colonneB
        End If
        Dim idRighe As List(Of String) = tn.Contenuto.ToList()
        Dim ra As List(Of String) = a.Rows.Select(Function(r) TestoRiga(r)).ToList()
        Dim rb As List(Of String) = b.Rows.Select(Function(r) TestoRiga(r)).ToList()
        Dim abbina As Integer() = WGUnioneDocumento.AbbinaConSomiglianza(ra, rb, ra, rb)
        ' Tra due righe riconosciute, se da una parte e dall'altra restano lo stesso numero di righe, sono le stesse righe modificate (si scrive in una
        ' cella vuota: il testo della riga cambia e non somiglia più a quello di prima). Altrimenti ogni lettera toglierebbe e rifarebbe la riga.
        Dim ultimoA As Integer = -1
        Dim ultimoB As Integer = -1
        For i As Integer = 0 To a.Rows.Count
            If i = a.Rows.Count OrElse abbina(i) >= 0 Then
                Dim fineA As Integer = i
                Dim fineB As Integer = If(i = a.Rows.Count, b.Rows.Count, abbina(i))
                If fineA - ultimoA = fineB - ultimoB Then
                    For k As Integer = 1 To fineA - ultimoA - 1
                        If abbina(ultimoA + k) < 0 Then abbina(ultimoA + k) = ultimoB + k
                    Next
                End If
                ultimoA = i
                ultimoB = fineB
            End If
        Next
        Dim abbinatoB As New HashSet(Of Integer)
        For i As Integer = 0 To a.Rows.Count - 1
            If abbina(i) >= 0 Then abbinatoB.Add(abbina(i))
        Next
        ' le righe che non ci sono più, dal fondo
        For i As Integer = a.Rows.Count - 1 To 0 Step -1
            If abbina(i) < 0 Then m.RimuoviRiga(idTabella, i, idRighe(i), res)
        Next
        ' le righe nuove, in ordine
        Dim nuoveRighe As New Dictionary(Of Integer, WGEoNodo)
        For j As Integer = 0 To b.Rows.Count - 1
            If abbinatoB.Contains(j) Then Continue For
            Dim nodoRiga As WGEoNodo = m.NuovaRiga(idTabella, j, colonne, res)
            If nodoRiga Is Nothing Then
                motivo = "non è stato possibile aggiungere una riga."
                Return False
            End If
            nuoveRighe(j) = nodoRiga
            For ci As Integer = 0 To colonne - 1
                Dim cella As WGEoNodo = m.Nodo(nodoRiga.Contenuto(ci))
                Dim par As DocParagraph = b.Rows(j).Cells(ci).Paragraphs.FirstOrDefault()
                If par Is Nothing Then Continue For
                Dim testo As String = par.GetText()
                If testo <> "" Then m.CambiTesto(cella.Contenuto(0), testo, res)
                m.Formatta(cella.Contenuto(0), par, Nothing, res)
                ' altri paragrafi della cella
                Dim k As Integer = 1
                While k < b.Rows(j).Cells(ci).Paragraphs.Count
                    Dim pk As DocParagraph = b.Rows(j).Cells(ci).Paragraphs(k)
                    Dim idk As String = m.NuovoParagrafo(cella.IdContenitore, k, pk.GetText(), res)
                    If idk <> "" Then m.Formatta(idk, pk, Nothing, res)
                    k += 1
                End While
            Next
        Next
        ' le righe che restano: il contenuto delle celle
        For i As Integer = 0 To a.Rows.Count - 1
            If abbina(i) < 0 Then Continue For
            Dim riga As WGEoNodo = m.Nodo(idRighe(i))
            Dim rigaB As DocTableRow = b.Rows(abbina(i))
            For ci As Integer = 0 To colonne - 1
                Dim cella As WGEoNodo = m.Nodo(riga.Contenuto(ci))
                Dim ea As List(Of DocElement) = a.Rows(i).Cells(ci).Paragraphs.Cast(Of DocElement).ToList()
                Dim eb As List(Of DocElement) = rigaB.Cells(ci).Paragraphs.Cast(Of DocElement).ToList()
                If Not DifferenzaElenco(m, media, corr, cella.IdContenitore, 0, ea, cella.Contenuto.ToList(), eb, res, motivo) Then Return False
            Next
        Next
        Return True
    End Function

    Private Shared Function CommentiDiversi(a As Dictionary(Of String, List(Of String)), b As Dictionary(Of String, List(Of String))) As Boolean
        If a.Count <> b.Count Then Return True
        For Each kv As KeyValuePair(Of String, List(Of String)) In a
            Dim l As List(Of String) = Nothing
            If Not b.TryGetValue(kv.Key, l) OrElse l.Count <> kv.Value.Count Then Return True
            For i As Integer = 0 To l.Count - 1
                If l(i) <> kv.Value(i) Then Return True
            Next
        Next
        Return False
    End Function

    ' ---------- Giro di sincronizzazione ----------

    ' Una parte del giro che si fa mentre gli altri utenti non possono cambiare il modello: costruisce la versione remota, la unisce con
    ' quella locale, porta il risultato nell'editor e calcola le modifiche da mandare.
    Private Function PreparaGiro(s As WGEuroOfficeSessione, locale As WGEstatoDoc, eraSporco As Boolean, chiusura As Boolean) As PreparazioneLive
        Dim prep As New PreparazioneLive()
        Dim m As WGEoModello = s.Modello
        Dim motivo As String = ""
        Dim ids As List(Of String) = Nothing
        Dim remoto As WGEstatoDoc = CostruisciRemoto(m, ids, motivo)
        If remoto Is Nothing Then
            prep.Sospendi = motivo
            Return prep
        End If
        Dim unione As WGUnione = If(eraSporco, WGUnioneDocumento.Unisci(_base, locale, remoto), WGUnioneDocumento.SoloRemoto(_base, locale, remoto))
        If unione.Stato Is Nothing Then
            prep.NienteDaFare = True
            Return prep
        End If
        ' Due utenti hanno cambiato lo stesso punto in modo che non si può unire (per esempio hanno tolto e riscritto lo stesso paragrafo):
        ' restano entrambe le versioni, una sotto l'altra, e si continua in tempo reale.
        If unione.Conflitti > 0 Then
            prep.Notifiche.Add(DescriviNumero(unione.Conflitti, "punto è stato cambiato", "punti sono stati cambiati") & " da due utenti in modo diverso: restano entrambe le versioni.")
        End If
        If unione.CambiatoRispettoALocale Then
            If Not _word.CollabApplica(unione, locale) AndAlso Not chiusura Then
                prep.Ritenta = True
                Return prep
            End If
            If unione.ElementiArrivati > 0 Then
                prep.Notifiche.Add("Un altro utente ha modificato il documento: " & DescriviNumero(unione.ElementiArrivati, "paragrafo cambiato", "paragrafi cambiati") & ".")
            Else
                prep.Notifiche.Add("Un altro utente ha modificato il documento.")
            End If
        End If
        Dim unito As WGEstatoDoc = unione.Stato
        ' Parti del documento che non si trasmettono: se cambiano dal lato di WinGabriel si sospende.
        If unito.Intestazione <> _base.Intestazione OrElse unito.PiePagina <> _base.PiePagina Then
            prep.Sospendi = "è stata cambiata l'intestazione o il piè di pagina."
            Return prep
        End If
        If CommentiDiversi(unito.Commenti, _base.Commenti) Then
            prep.Sospendi = "sono stati cambiati dei commenti."
            Return prep
        End If
        If unito.Pagina.Count <> _base.Pagina.Count OrElse unito.Pagina.Any(Function(kv) Not _base.Pagina.ContainsKey(kv.Key) OrElse _base.Pagina(kv.Key) <> kv.Value) Then
            prep.Sospendi = "sono state cambiate le impostazioni della pagina."
            Return prep
        End If
        Dim pronte As New WGEoModifichePronte()
        Dim offset As Integer = 0
        Dim corpo As List(Of String) = m.Documento.Contenuto
        While offset < corpo.Count AndAlso _liveSaltati.Contains(corpo(offset))
            offset += 1
        End While
        Try
            If Not DifferenzaElenco(m, unito.Media, _corrispondenza, m.Documento.Id, offset, remoto.Elementi, ids, unito.Elementi, pronte, motivo) Then
                prep.Sospendi = motivo
                Return prep
            End If
        Catch ex As WGEoNonSupportato
            prep.Sospendi = ex.Message
            Return prep
        End Try
        prep.Pronte = pronte
        prep.Unito = unito
        Return prep
    End Function

    Private Async Function SincronizzaLiveAsync(token As CancellationToken, Optional chiusura As Boolean = False) As Task
        Try
            Await _rete.WaitAsync(token).ConfigureAwait(False)
        Catch ex As OperationCanceledException
            Return
        End Try
        Try
            Dim s As WGEuroOfficeSessione = _live
            If s Is Nothing Then Return
            If Not s.Attiva Then
                SospendiLive("il collegamento con l'editor online è caduto.")
                Return
            End If
            _ultimoControllo = DateTime.UtcNow
            Dim remotoCambiato As Boolean = _liveRemotoCambiato
            _liveRemotoCambiato = False
            Dim eraSporco As Boolean = _modificheDaInviare
            _modificheDaInviare = False
            _primaModificaInAttesa = DateTime.MinValue
            If Not remotoCambiato AndAlso Not eraSporco Then Return
            WGTracciaLive.Aggiungi("giro: modifiche dell'editor online=" & remotoCambiato & ", modifiche locali=" & eraSporco)

            Dim locale As WGEstatoDoc = _word.CollabIstantanea()
            locale.CalcolaFirme()
            Dim sporco As Boolean = eraSporco
            Dim prep As PreparazioneLive = s.ConBlocco(
                Function() As PreparazioneLive
                    s.IniziaGiro()
                    Return PreparaGiro(s, locale, sporco, chiusura)
                End Function)

            If prep.Sospendi <> "" Then
                SospendiLive(prep.Sospendi)
                Return
            End If
            If prep.Ritenta Then
                WGTracciaLive.Aggiungi("giro rimandato: si è scritto nel frattempo")
                s.FineGiro()
                ' L'utente ha scritto nel frattempo: non si manda niente e si rifà il giro dal nuovo stato.
                _modificheDaInviare = True
                _liveRemotoCambiato = True
                _ultimaModifica = DateTime.UtcNow
                Return
            End If
            If prep.NienteDaFare OrElse prep.Pronte Is Nothing Then
                WGTracciaLive.Aggiungi("giro: niente da fare")
                s.FineGiro()
                Return
            End If
            WGTracciaLive.Aggiungi("giro: modifiche da mandare=" & prep.Pronte.Cambi.Count & ", avvisi=" & prep.Notifiche.Count)
            For Each t As String In prep.Notifiche
                Notifica(t)
            Next

            If prep.Pronte.Cambi.Count > 0 Then
                Dim ok As Boolean = Await s.InviaModificheAsync(prep.Pronte.Cambi, token).ConfigureAwait(False)
                If Not ok Then
                    If s.InvioAnnullato Then
                        ' Mentre si aspettava il via del server sono arrivate modifiche degli altri: le nostre si tolgono dal modello e si rifà il giro.
                        WGTracciaLive.Aggiungi("giro da rifare: sono arrivate modifiche degli altri durante l'invio")
                        s.FineGiro()
                        _modificheDaInviare = True
                        _liveRemotoCambiato = True
                        _ultimaModifica = DateTime.UtcNow
                        Return
                    End If
                    SospendiLive("le modifiche non sono arrivate all'editor online.")
                    Return
                End If
                s.Conferma(prep.Pronte)
            End If
            s.FineGiro()
            Dim unito As WGEstatoDoc = CopiaEstato(prep.Unito)
            Dim motivo As String = AllineaLive(s, unito)
            If motivo <> "" Then
                ' Durante l'invio possono arrivare altre modifiche: si rifà il giro sul modello aggiornato invece di chiudere la sessione.
                If _liveRemotoCambiato AndAlso _tentativiAllinea < 2 Then
                    _tentativiAllinea += 1
                    _modificheDaInviare = True
                    _liveRemotoCambiato = True
                    _ultimaModifica = DateTime.UtcNow
                    Return
                End If
                SospendiLive(motivo)
                Return
            End If
            _tentativiAllinea = 0
            _sospensioniDiSeguito = 0
            _base = unito
        Catch ex As OperationCanceledException
            Return
        Catch ex As Exception
            _log.ScriviLog("WGCollaborazione.SincronizzaLiveAsync: " & ex.Message & Environment.NewLine & ex.StackTrace)
        Finally
            _rete.Release()
        End Try
    End Function
End Class
