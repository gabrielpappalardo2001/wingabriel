Imports System
Imports System.Collections.Generic
Imports System.Windows.Forms

' La matematica nell'editor Word di WinGabriel.
'
'   - Una formula è un run con IsMath: il suo testo è scritto con la notazione di NotazioneMatematica (x^2/3, sqrt(x), frac(a)(b)...) e nel file
'     Word diventa una formula vera (m:oMath); aprendo un file Word le sue formule diventano la stessa notazione, da leggere e modificare.
'   - Modalità matematica: finché è accesa, quello che si scrive è formula. Spenta, il testo nuovo è testo, ma dentro una formula si continua
'     a scrivere formula.
'   - Nei paragrafi con una formula, la sintesi dice i segni con le parole della matematica (fratto, elevato a, per...): lo fa il gestore del
'     movimento (vedi WGWordGestoreMovimento).
'   - Control D copia la riga in un paragrafo sotto e ci porta il cursore, all'inizio: per scrivere il passaggio successivo di una risoluzione.
'   - Sulla barra braille le righe di matematica si leggono e si scrivono con la tabella per la matematica (WGBraille.TabellaFileMatematica).
'   - Control Alt M accende e spegne la modalità matematica; nel menu dell'editor (WGCampo) ci sono le voci Modalità matematica e Matematica.
Partial Public Class WGWord

    Private _modalitaMatematica As Boolean = False

    ''' <summary>Cambiata la modalità matematica.</summary>
    Public Event ModalitaMatematicaCambiata As EventHandler

    Public Property ModalitaMatematica As Boolean
        Get
            Return _modalitaMatematica
        End Get
        Set(value As Boolean)
            If _modalitaMatematica = value Then Return
            _modalitaMatematica = value
            RaiseEvent ModalitaMatematicaCambiata(Me, EventArgs.Empty)
        End Set
    End Property

    ''' <summary>Vero se il paragrafo sotto il cursore ha una formula o se la modalità matematica è accesa.</summary>
    Friend Function ContestoMatematico() As Boolean
        Try
            If _modalitaMatematica Then Return True
            Dim p As DocParagraph = GetCurrentParagraph()
            Return p IsNot Nothing AndAlso p.HaMatematica
        Catch ex As Exception
            logger.ScriviLog("WGWord.ContestoMatematico: " & ex.Message)
            Return False
        End Try
    End Function

    Private Sub DiciMatematica(testo As String)
        Try
            If _gestoreMovimento IsNot Nothing Then _gestoreMovimento.LeggiTesto(testo)
        Catch ex As Exception
            logger.ScriviLog("WGWord.DiciMatematica: " & ex.Message)
        End Try
    End Sub

#Region "Scrittura"

    ''' <summary>
    ''' Il run su cui mettere il carattere che si sta scrivendo. Con la modalità matematica accesa il testo nuovo diventa formula (il run si divide se
    ''' serve); con la modalità spenta, alla fine di una formula si ricomincia con il testo. Dentro una formula si resta nella formula.
    ''' </summary>
    Friend Function RunPerDigitare(para As DocParagraph, run As DocRun, ByRef offset As Integer) As DocRun
        Try
            If para Is Nothing OrElse run Is Nothing OrElse run.IsImage OrElse Not String.IsNullOrEmpty(run.LinkUrl) Then Return run
            If run.IsMath = _modalitaMatematica Then Return run
            Dim testo As String = If(run.Text, "")
            Dim indice As Integer = para.Runs.IndexOf(run)
            If indice < 0 Then Return run

            If run.IsMath Then
                ' Modalità spenta: dentro la formula si scrive formula, alla fine si passa al testo.
                If offset < testo.Length Then Return run
                Dim nuovo As DocRun = run.Clone()
                nuovo.IsMath = False
                nuovo.Text = ""
                para.Runs.Insert(indice + 1, nuovo)
                offset = 0
                Return nuovo
            End If

            ' Modalità accesa su un run di testo.
            If testo.Length = 0 Then
                run.IsMath = True
                Return run
            End If
            offset = Math.Max(0, Math.Min(offset, testo.Length))
            Dim prima As String = testo.Substring(0, offset)
            Dim dopo As String = testo.Substring(offset)
            Dim formula As DocRun = run.Clone()
            formula.Text = ""
            formula.IsMath = True
            If dopo.Length > 0 Then
                Dim resto As DocRun = run.Clone()
                resto.Text = dopo
                para.Runs.Insert(indice + 1, resto)
            End If
            para.Runs.Insert(indice + 1, formula)
            run.Text = prima
            If prima.Length = 0 AndAlso para.Runs.Count > 1 Then para.Runs.Remove(run)
            offset = 0
            Return formula
        Catch ex As Exception
            logger.ScriviLog("WGWord.RunPerDigitare: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Return run
        End Try
    End Function

    ''' <summary>Mette una formula nel punto del cursore.</summary>
    Public Sub InserisciFormula(notazione As String)
        Try
            If SolaLettura OrElse String.IsNullOrWhiteSpace(notazione) Then Return
            Dim para As DocParagraph = GetCurrentParagraph()
            If para Is Nothing OrElse para.Runs Is Nothing Then Return
            SaveUndoState()
            If _selectionActive Then DeleteSelection()
            If para.Runs.Count = 0 Then para.Runs.Add(New DocRun())

            Dim trovato As Tuple(Of DocRun, Integer) = TrovaRunEOffsetDaPosizione(para, _caretCharIndex)
            Dim run As DocRun = If(trovato IsNot Nothing, trovato.Item1, para.Runs(para.Runs.Count - 1))
            Dim offset As Integer = If(trovato IsNot Nothing, trovato.Item2, If(run.Text, "").Length)
            Dim testo As String = If(run.Text, "")
            offset = Math.Max(0, Math.Min(offset, testo.Length))
            Dim indice As Integer = para.Runs.IndexOf(run)

            Dim formula As DocRun = run.Clone()
            formula.Text = notazione
            formula.IsMath = True
            If run.IsMath Then
                ' Dentro una formula si aggiunge al suo testo.
                run.Text = testo.Insert(offset, notazione)
            Else
                Dim dopo As String = testo.Substring(offset)
                run.Text = testo.Substring(0, offset)
                If dopo.Length > 0 Then
                    Dim resto As DocRun = run.Clone()
                    resto.Text = dopo
                    para.Runs.Insert(indice + 1, resto)
                End If
                para.Runs.Insert(indice + 1, formula)
                If run.Text.Length = 0 AndAlso para.Runs.Count > 1 Then para.Runs.Remove(run)
            End If
            _caretCharIndex += notazione.Length
            AggiornaDopoModificaMatematica()
        Catch ex As Exception
            logger.ScriviLog("WGWord.InserisciFormula: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    ''' <summary>Il paragrafo sotto il cursore diventa tutto formula, o tutto testo.</summary>
    Public Sub TrasformaParagrafo(inFormula As Boolean)
        Try
            If SolaLettura Then Return
            Dim para As DocParagraph = GetCurrentParagraph()
            If para Is Nothing OrElse para.Runs Is Nothing Then Return
            SaveUndoState()
            For Each r As DocRun In para.Runs
                If r IsNot Nothing AndAlso Not r.IsImage AndAlso String.IsNullOrEmpty(r.LinkUrl) Then r.IsMath = inFormula
            Next
            AggiornaDopoModificaMatematica()
            DiciMatematica(If(inFormula, "La riga è una formula", "La riga è testo"))
        Catch ex As Exception
            logger.ScriviLog("WGWord.TrasformaParagrafo: " & ex.Message)
        End Try
    End Sub

    Private Sub AggiornaDopoModificaMatematica()
        SyncLock _elementsLock
            If _elements IsNot Nothing AndAlso _caretIndex >= 0 AndAlso _caretIndex < _elements.Count Then
                _elements(_caretIndex).CachedHeight = -1
            End If
        End SyncLock
        TriggerLayout()
        ScrollToCaret()
        Invalidate()
        UpdateCaretAndNotify(True)
    End Sub

#End Region

#Region "Control D"

    ''' <summary>Copia la riga in un paragrafo sotto e ci porta il cursore, in fondo: per il passaggio successivo di una risoluzione.</summary>
    Friend Function DuplicaRigaSotto() As Boolean
        Try
            If SolaLettura Then Return False
            Dim corrente As DocParagraph = GetCurrentParagraph()
            If corrente Is Nothing Then Return False
            SaveUndoState()
            Dim copia As DocParagraph = TryCast(corrente.Clone(), DocParagraph)
            If copia Is Nothing Then Return False
            SyncLock _elementsLock
                If _elements Is Nothing OrElse _caretIndex < 0 OrElse _caretIndex >= _elements.Count Then Return False
                Dim elemento As DocElement = _elements(_caretIndex)
                elemento.CachedHeight = -1
                If TypeOf elemento Is DocParagraph Then
                    _elements.Insert(_caretIndex + 1, copia)
                    _caretIndex += 1
                ElseIf TypeOf elemento Is DocTable Then
                    Dim tbl As DocTable = DirectCast(elemento, DocTable)
                    Dim cella As DocTableCell = tbl.Rows(_tblRow).Cells(_tblCol)
                    cella.Paragraphs.Insert(_tblPara + 1, copia)
                    tbl.CachedHeight = -1
                    _tblPara += 1
                Else
                    Return False
                End If
                ' Il cursore va all'inizio della riga nuova, non in fondo a quella vecchia: il passaggio successivo si scrive da lì.
                _caretCharIndex = 0
            End SyncLock
            TriggerLayout()
            ScrollToCaret()
            Invalidate()
            UpdateCaretAndNotify(True)
            DiciMatematica("Riga copiata sotto")
            Return True
        Catch ex As Exception
            logger.ScriviLog("WGWord.DuplicaRigaSotto: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Return False
        End Try
    End Function

    ''' <summary>Accende o spegne la modalità matematica e lo dice (Control Alt M).</summary>
    Friend Sub CommutaModalitaMatematica()
        ModalitaMatematica = Not ModalitaMatematica
        DiciMatematica(If(ModalitaMatematica, "Modalità matematica attiva", "Modalità matematica disattivata"))
    End Sub

#End Region

#Region "Lettura"

    ' Il testo del paragrafo con le formule dette a parole.
    Private Function TestoParlatoParagrafo(para As DocParagraph) As String
        Dim sb As New System.Text.StringBuilder()
        If para Is Nothing OrElse para.Runs Is Nothing Then Return ""
        For Each r As DocRun In para.Runs
            If r Is Nothing OrElse r.IsImage OrElse String.IsNullOrEmpty(r.Text) Then Continue For
            If r.IsMath Then
                sb.Append(WGMatematicaParlato.Parla(r.Text)).Append(" ")
            Else
                sb.Append(r.Text)
            End If
        Next
        Return sb.ToString().Trim()
    End Function

    ' La formula sotto il cursore, o la prima del paragrafo.
    Private Function FormulaCorrente() As DocRun
        Dim para As DocParagraph = GetCurrentParagraph()
        If para Is Nothing OrElse para.Runs Is Nothing Then Return Nothing
        Dim trovato As Tuple(Of DocRun, Integer) = TrovaRunEOffsetDaPosizione(para, _caretCharIndex)
        If trovato IsNot Nothing AndAlso trovato.Item1.IsMath Then Return trovato.Item1
        For Each r As DocRun In para.Runs
            If r IsNot Nothing AndAlso r.IsMath AndAlso Not String.IsNullOrEmpty(r.Text) Then Return r
        Next
        Return Nothing
    End Function

    Public Sub LeggiFormulaCorrente()
        Try
            Dim para As DocParagraph = GetCurrentParagraph()
            If para Is Nothing OrElse Not para.HaMatematica Then
                DiciMatematica("Nessuna formula")
                Return
            End If
            DiciMatematica(TestoParlatoParagrafo(para))
        Catch ex As Exception
            logger.ScriviLog("WGWord.LeggiFormulaCorrente: " & ex.Message)
        End Try
    End Sub

    ' ---- Movimento dentro la formula con i tasti, come la matematica in NVDA ----
    Private _navRun As DocRun
    Private _navTesto As String = ""
    Private _navRadice As WGFormula.NodoFormula
    Private ReadOnly _navPercorso As New List(Of Integer)()

    Private Function NodoDelPercorso() As WGFormula.NodoFormula
        Dim n As WGFormula.NodoFormula = _navRadice
        For Each i As Integer In _navPercorso
            If n Is Nothing OrElse i < 0 OrElse i >= n.Figli.Count Then Return n
            n = n.Figli(i)
        Next
        Return n
    End Function

    ' Costruisce l'albero della formula e riparte dall'inizio. Falso se la formula non si capisce.
    Private Function IniziaNavigazione(run As DocRun) As Boolean
        _navPercorso.Clear()
        _navRun = run
        _navTesto = run.Text
        _navRadice = Nothing
        Dim errore As String = ""
        Dim mathml As String = NotazioneMatematica.AMathML(run.Text, errore)
        If mathml = "" Then
            MessaggioMatematica(If(errore <> "", errore, "Formula non comprensibile."))
            Return False
        End If
        Dim f As WGFormula = WGFormula.DaMathML(mathml)
        If f Is Nothing OrElse f.Radice Is Nothing Then Return False
        _navRadice = f.Radice
        Return True
    End Function

    ''' <summary>
    ''' Si muove dentro la formula sotto il cursore (Control Alt con le frecce): giù entra nel pezzo, su ne esce, destra e sinistra passano al pezzo
    ''' accanto, Home torna alla formula intera. Ogni mossa dice il pezzo in cui si arriva.
    ''' </summary>
    Friend Sub NavigaFormula(mossa As String)
        Try
            Dim run As DocRun = FormulaCorrente()
            If run Is Nothing Then
                DiciMatematica("Nessuna formula")
                Return
            End If
            If Not Object.ReferenceEquals(run, _navRun) OrElse run.Text <> _navTesto OrElse _navRadice Is Nothing Then
                If Not IniziaNavigazione(run) Then Return
            End If
            Select Case mossa
                Case "giu"
                    Dim n As WGFormula.NodoFormula = NodoDelPercorso()
                    If n.Figli.Count = 0 Then
                        DiciMatematica("Non ci sono parti più piccole. " & n.Parlato)
                        Return
                    End If
                    _navPercorso.Add(0)
                Case "su"
                    If _navPercorso.Count = 0 Then
                        DiciMatematica("Sei alla formula intera")
                        Return
                    End If
                    _navPercorso.RemoveAt(_navPercorso.Count - 1)
                Case "avanti", "indietro"
                    If _navPercorso.Count = 0 Then
                        DiciMatematica("Sei alla formula intera: scendi con freccia giù")
                        Return
                    End If
                    Dim ultimo As Integer = _navPercorso(_navPercorso.Count - 1)
                    _navPercorso.RemoveAt(_navPercorso.Count - 1)
                    Dim padre As WGFormula.NodoFormula = NodoDelPercorso()
                    Dim nuovo As Integer = ultimo + If(mossa = "avanti", 1, -1)
                    If nuovo < 0 OrElse nuovo >= padre.Figli.Count Then
                        _navPercorso.Add(ultimo)
                        DiciMatematica(If(mossa = "avanti", "Ultima parte. ", "Prima parte. ") & DescriviPezzo())
                        Return
                    End If
                    _navPercorso.Add(nuovo)
                Case "inizio"
                    _navPercorso.Clear()
            End Select
            DiciMatematica(DescriviPezzo())
        Catch ex As Exception
            logger.ScriviLog("WGWord.NavigaFormula: " & ex.Message)
        End Try
    End Sub

    ' Il pezzo in cui si è, con il ruolo e la posizione fra i pezzi accanto.
    Private Function DescriviPezzo() As String
        Dim n As WGFormula.NodoFormula = NodoDelPercorso()
        If n Is Nothing Then Return ""
        If _navPercorso.Count = 0 Then Return "Formula intera: " & n.Parlato
        Dim posizione As Integer = _navPercorso(_navPercorso.Count - 1)
        _navPercorso.RemoveAt(_navPercorso.Count - 1)
        Dim padre As WGFormula.NodoFormula = NodoDelPercorso()
        _navPercorso.Add(posizione)
        Dim quanti As Integer = If(padre Is Nothing, 1, padre.Figli.Count)
        Return n.Descrizione & ", " & (posizione + 1).ToString() & " di " & quanti.ToString()
    End Function

    Public Sub EsploraFormulaCorrente()
        Try
            Dim run As DocRun = FormulaCorrente()
            If run Is Nothing Then
                DiciMatematica("Nessuna formula")
                Return
            End If
            Dim errore As String = ""
            Dim mathml As String = NotazioneMatematica.AMathML(run.Text, errore)
            If mathml = "" Then
                MessaggioMatematica(If(errore <> "", errore, "Formula non comprensibile."))
                Return
            End If
            WGEsploraFormula.Mostra(WGFormula.DaMathML(mathml))
        Catch ex As Exception
            logger.ScriviLog("WGWord.EsploraFormulaCorrente: " & ex.Message)
        End Try
    End Sub

#End Region

#Region "Menu"


    Private Sub MessaggioMatematica(testo As String)
        Try
            Dim m As New WGMessaggi()
            m.Messaggio(testo)
            m.ShowDialog()
        Catch ex As Exception
            logger.ScriviLog("WGWord.MessaggioMatematica: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Il menu Matematica, dal menu dell'editor (WGCampo).</summary>
    Friend Sub VoceMenuMatematica(sender As Object, e As EventArgs)
        Try
            Dim m As New WGMenu()
            If Not SolaLettura Then
                m.aggiungi("Inserisci formula", Sub()
                                                    m.chiudi()
                                                    ChiediFormulaDaInserire()
                                                End Sub)
                m.aggiungi("Riga in formula", Sub()
                                                  m.chiudi()
                                                  TrasformaParagrafo(True)
                                              End Sub)
                m.aggiungi("Riga in testo", Sub()
                                                m.chiudi()
                                                TrasformaParagrafo(False)
                                            End Sub)
            End If
            m.aggiungi("Leggi la formula", Sub()
                                               m.chiudi()
                                               LeggiFormulaCorrente()
                                           End Sub)
            m.aggiungi("Esplora la formula", Sub()
                                                 m.chiudi()
                                                 EsploraFormulaCorrente()
                                             End Sub)
            m.avvia("Matematica", True)
        Catch ex As Exception
            logger.ScriviLog("WGWord.VoceMenuMatematica: " & ex.Message)
        End Try
    End Sub

    ''' <summary>La voce Modalità matematica del menu dell'editor (WGCampo): Attiva e Disattiva.</summary>
    Friend Sub ScegliModalitaMatematica()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Attiva", Sub()
                                     m.chiudi()
                                     ModalitaMatematica = True
                                     MessaggioMatematica("Modalità matematica attiva.")
                                 End Sub)
            m.aggiungi("Disattiva", Sub()
                                        m.chiudi()
                                        ModalitaMatematica = False
                                        MessaggioMatematica("Modalità matematica disattivata.")
                                    End Sub)
            m.posiziona(If(_modalitaMatematica, 0, 1))
            m.avvia("Modalità matematica")
        Catch ex As Exception
            logger.ScriviLog("WGWord.ScegliModalitaMatematica: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiediFormulaDaInserire()
        Try
            Dim campi As New Campi()
            campi.Aggiungi("Formula", "wordmatematica.formula", True)
            AddHandler campi.Fine, Sub()
                                       Try
                                           Dim testo As String = If(campi.RecuperaValore("wordmatematica.formula"), "").Trim()
                                           Dim errore As String = ""
                                           If NotazioneMatematica.AMathML(testo, errore) = "" Then
                                               MessaggioMatematica(If(errore <> "", errore, "Formula non comprensibile."))
                                               Return
                                           End If
                                           InserisciFormula(testo)
                                       Catch ex As Exception
                                           logger.ScriviLog("WGWord.ChiediFormulaDaInserire: " & ex.Message)
                                       End Try
                                   End Sub
            campi.Avvia()
        Catch ex As Exception
            logger.ScriviLog("WGWord.ChiediFormulaDaInserire (apertura): " & ex.Message)
        End Try
    End Sub

#End Region

End Class
