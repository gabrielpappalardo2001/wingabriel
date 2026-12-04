Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Text
Imports System.Xml.Serialization

' Contenuto di un documento in un istante: elementi, immagini, commenti e impostazioni. Serve per confrontare e unire versioni dello stesso file.
Friend NotInheritable Class WGEstatoDoc
    Public Property Elementi As New List(Of DocElement)()
    Public Property Originali As New List(Of DocElement)()
    Public Property Media As New Dictionary(Of String, Byte())()
    Public Property Commenti As New Dictionary(Of String, List(Of String))()
    Public Property Intestazione As String = ""
    Public Property PiePagina As String = ""
    Public Property Pagina As New Dictionary(Of String, Integer)()
    Public Property Stili As New Dictionary(Of String, Integer)()
    Public Property Relazioni As New Dictionary(Of String, String)()
    Public Property PercorsoOrigine As String = ""
    Public Property Versione As Long = 0
    Public Property Firme As List(Of String) = Nothing
    Public Property Testi As List(Of String) = Nothing

    Friend Sub CalcolaFirme()
        If Firme IsNot Nothing Then Return
        Dim f As New List(Of String)(Elementi.Count)
        Dim x As New List(Of String)(Elementi.Count)
        For Each el As DocElement In Elementi
            f.Add(WGUnioneDocumento.Firma(el, Media))
            x.Add(WGUnioneDocumento.TestoElemento(el))
        Next
        Firme = f
        Testi = x
    End Sub

    ''' <summary>Stato a partire da un documento letto da file (senza passare dall'editor).</summary>
    Friend Shared Function DaDocumentoCaricato(st As WGDocumentState) As WGEstatoDoc
        Dim e As New WGEstatoDoc()
        If st Is Nothing Then Return e
        If st.Elements IsNot Nothing Then e.Elementi = New List(Of DocElement)(st.Elements.Where(Function(x) x IsNot Nothing))
        If st.ImmaginiMedia IsNot Nothing Then e.Media = New Dictionary(Of String, Byte())(st.ImmaginiMedia)
        If st.CommentiPerParagrafo IsNot Nothing Then
            For Each kv As KeyValuePair(Of String, List(Of String)) In st.CommentiPerParagrafo
                e.Commenti(kv.Key) = New List(Of String)(kv.Value)
            Next
        End If
        e.Intestazione = If(st.HeaderText, "")
        e.PiePagina = If(st.FooterText, "")
        If st.PageSettings IsNot Nothing Then e.Pagina = New Dictionary(Of String, Integer)(st.PageSettings)
        If st.StiliTitolo IsNot Nothing Then e.Stili = New Dictionary(Of String, Integer)(st.StiliTitolo)
        If st.MappaRelazioni IsNot Nothing Then e.Relazioni = New Dictionary(Of String, String)(st.MappaRelazioni)
        e.PercorsoOrigine = If(st.SourcePath, "")
        Return e
    End Function
End Class

' Un paragrafo cambiato sia in locale sia sul server, unito carattere per carattere.
Friend NotInheritable Class WGTestoUnito
    ''' <summary>Posizione del paragrafo nel documento unito.</summary>
    Public Property IndiceUnione As Integer = -1
    ''' <summary>Posizione del paragrafo nell'editor.</summary>
    Public Property IndiceLocale As Integer = -1
End Class

' Una modifica di un testo: dal carattere Inizio se ne tolgono Lunghezza e al loro posto va Testo.
Friend Structure WGModificaTesto
    Public Inizio As Integer
    Public Lunghezza As Integer
    Public Testo As String
    ' Dove sta il testo nuovo nel testo ottenuto con le modifiche.
    Public InizioX As Integer
End Structure

' Quello che serve a unire tre versioni: le immagini di ciascuna (per riconoscere le stesse immagini) e quante volte restano entrambe le versioni.
Friend NotInheritable Class WGContestoUnione
    Public MediaBase As Dictionary(Of String, Byte())
    Public MediaLocale As Dictionary(Of String, Byte())
    Public MediaRemoto As Dictionary(Of String, Byte())
    ' Le immagini dei paragrafi e delle righe uniti (con il nome che hanno nel documento unito).
    Public MediaUnita As New Dictionary(Of String, Byte())()
    Public Conflitti As Integer = 0
End Class

' Risultato dell'unione di tre versioni: il documento unito e quanto è cambiato rispetto alle due versioni di partenza.
Friend NotInheritable Class WGUnione
    Public Property Stato As WGEstatoDoc = Nothing
    ''' <summary>Per ogni elemento dell'unione: indice nell'elenco locale se è rimasto quello locale, altrimenti -1.</summary>
    Public Property IndiceLocale As New List(Of Integer)()
    Public Property Conflitti As Integer = 0
    ''' <summary>Paragrafi cambiati da entrambe le parti e uniti carattere per carattere (nessun conflitto).</summary>
    Public Property TestiUniti As New List(Of WGTestoUnito)()
    Public Property CambiatoRispettoALocale As Boolean = False
    Public Property CambiatoRispettoARemoto As Boolean = False
    ''' <summary>Elementi dell'unione diversi da quelli locali (arrivati dall'altra parte).</summary>
    Public Property ElementiArrivati As Integer = 0
    Public Property Rimossi As Integer = 0
End Class

' Unione a tre vie dei paragrafi di un documento: versione di partenza, versione locale e versione sul server.
' Dove una sola parte ha cambiato, vale il suo cambiamento; dove l'hanno fatto entrambe in modo diverso, resta la versione del server
' e quella locale viene tenuta subito sotto, in modo che non si perda niente.
Friend NotInheritable Class WGUnioneDocumento

    Private Const LimiteConfronto As Long = 4000000L
    Private Shared ReadOnly _serializzatore As New XmlSerializer(GetType(DocElement))

    Private Sub New()
    End Sub

    ' ---------- Navigazione negli elementi ----------

    Friend Shared Function TuttiIParagrafi(el As DocElement) As List(Of DocParagraph)
        Dim lista As New List(Of DocParagraph)()
        Dim p As DocParagraph = TryCast(el, DocParagraph)
        If p IsNot Nothing Then
            lista.Add(p)
            Return lista
        End If
        Dim t As DocTable = TryCast(el, DocTable)
        If t IsNot Nothing AndAlso t.Rows IsNot Nothing Then
            For Each riga As DocTableRow In t.Rows
                If riga Is Nothing OrElse riga.Cells Is Nothing Then Continue For
                For Each cella As DocTableCell In riga.Cells
                    If cella Is Nothing OrElse cella.Paragraphs Is Nothing Then Continue For
                    lista.AddRange(cella.Paragraphs.Where(Function(x) x IsNot Nothing))
                Next
            Next
        End If
        Return lista
    End Function

    Friend Shared Function TuttiIRun(el As DocElement) As List(Of DocRun)
        Dim lista As New List(Of DocRun)()
        For Each p As DocParagraph In TuttiIParagrafi(el)
            If p.Runs IsNot Nothing Then lista.AddRange(p.Runs.Where(Function(r) r IsNot Nothing))
        Next
        Return lista
    End Function

    ' ---------- Impronte e normalizzazione ----------

    Private Shared Function Sha1Hex(dati As Byte()) As String
        Using sha As SHA1 = SHA1.Create()
            Dim h As Byte() = sha.ComputeHash(dati)
            Dim sb As New StringBuilder()
            For Each b As Byte In h
                sb.Append(b.ToString("x2"))
            Next
            Return sb.ToString()
        End Using
    End Function

    ''' <summary>Copia dell'elemento con le immagini identificate dal contenuto, uguale per tutte le versioni dello stesso documento.</summary>
    Friend Shared Function NormalizzaCopia(el As DocElement, media As Dictionary(Of String, Byte()), mediaOut As Dictionary(Of String, Byte())) As DocElement
        Dim copia As DocElement = el.Clone()
        If copia Is Nothing Then Return Nothing
        Dim tabella As DocTable = TryCast(copia, DocTable)
        If tabella IsNot Nothing Then
            tabella.SavedRow = 0
            tabella.SavedCol = 0
            tabella.SavedPara = 0
            tabella.SavedCharIndex = 0
        End If
        For Each r As DocRun In TuttiIRun(copia)
            If Not r.IsImage Then Continue For
            Dim dati As Byte() = Nothing
            Dim daFile As Boolean = False
            If r.ImageBytes IsNot Nothing AndAlso r.ImageBytes.Length > 0 Then
                dati = r.ImageBytes
            ElseIf r.OriginalRId <> "" AndAlso media IsNot Nothing AndAlso media.ContainsKey(r.OriginalRId) Then
                dati = media(r.OriginalRId)
            ElseIf r.OriginalRId = "" AndAlso r.RawContent <> "" Then
                Try
                    If File.Exists(r.RawContent) AndAlso New FileInfo(r.RawContent).Length <= 20L * 1024 * 1024 Then
                        dati = File.ReadAllBytes(r.RawContent)
                        daFile = True
                    End If
                Catch
                End Try
            End If
            If dati Is Nothing OrElse dati.Length = 0 Then Continue For
            Dim chiave As String = "wg" & Sha1Hex(dati).Substring(0, 12)
            Dim vecchia As String = r.OriginalRId
            If daFile Then
                r.RawContent = ""
            ElseIf r.RawContent <> "" AndAlso vecchia <> "" Then
                r.RawContent = r.RawContent.Replace("""" & vecchia & """", """" & chiave & """")
            End If
            r.OriginalRId = chiave
            r.ImageBytes = Nothing
            If mediaOut IsNot Nothing Then mediaOut(chiave) = dati
        Next
        Return copia
    End Function

    Friend Shared Function Firma(el As DocElement, media As Dictionary(Of String, Byte())) As String
        Try
            Dim copia As DocElement = NormalizzaCopia(el, media, Nothing)
            If copia Is Nothing Then Return ""
            Using sw As New StringWriter()
                _serializzatore.Serialize(sw, copia)
                Using sha As SHA1 = SHA1.Create()
                    Return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(sw.ToString())))
                End Using
            End Using
        Catch ex As Exception
            Dim log As New Logger()
            log.ScriviLog("WGUnioneDocumento.Firma: " & ex.Message)
            Return Guid.NewGuid().ToString("N")
        End Try
    End Function

    ' ---------- Allineamento ----------

    ''' <summary>Per ogni elemento di a, la posizione dell'elemento corrispondente in b (sottosequenza comune più lunga), oppure -1.</summary>
    Friend Shared Function Abbina(a As List(Of String), b As List(Of String)) As Integer()
        Dim n As Integer = a.Count
        Dim m As Integer = b.Count
        Dim risultato(Math.Max(n - 1, 0)) As Integer
        For i As Integer = 0 To risultato.Length - 1
            risultato(i) = -1
        Next
        If n = 0 Then Return New Integer() {}
        Dim p As Integer = 0
        While p < n AndAlso p < m AndAlso a(p) = b(p)
            risultato(p) = p
            p += 1
        End While
        Dim s As Integer = 0
        While s < n - p AndAlso s < m - p AndAlso a(n - 1 - s) = b(m - 1 - s)
            risultato(n - 1 - s) = m - 1 - s
            s += 1
        End While
        Dim n2 As Integer = n - p - s
        Dim m2 As Integer = m - p - s
        If n2 <= 0 OrElse m2 <= 0 Then Return risultato
        If CLng(n2) * CLng(m2) > LimiteConfronto Then Return risultato

        Dim lung(n2, m2) As Integer
        For i As Integer = n2 - 1 To 0 Step -1
            For j As Integer = m2 - 1 To 0 Step -1
                If a(p + i) = b(p + j) Then
                    lung(i, j) = lung(i + 1, j + 1) + 1
                Else
                    lung(i, j) = Math.Max(lung(i + 1, j), lung(i, j + 1))
                End If
            Next
        Next
        Dim x As Integer = 0
        Dim y As Integer = 0
        While x < n2 AndAlso y < m2
            If a(p + x) = b(p + y) Then
                risultato(p + x) = p + y
                x += 1
                y += 1
            ElseIf lung(x + 1, y) >= lung(x, y + 1) Then
                x += 1
            Else
                y += 1
            End If
        End While
        Return risultato
    End Function

    ''' <summary>Testo semplice di un elemento, per riconoscere un paragrafo modificato come lo stesso paragrafo.</summary>
    Friend Shared Function TestoElemento(el As DocElement) As String
        Try
            Dim sb As New StringBuilder()
            For Each p As DocParagraph In TuttiIParagrafi(el)
                If p.Runs Is Nothing Then Continue For
                For Each r As DocRun In p.Runs
                    If r IsNot Nothing AndAlso Not r.IsImage Then sb.Append(r.Text)
                Next
                sb.Append(ChrW(9))
            Next
            Return sb.ToString().Trim()
        Catch ex As Exception
            Return ""
        End Try
    End Function

    ''' <summary>Vero se due testi sono molto probabilmente lo stesso paragrafo modificato (stesso inizio o stessa fine, o parole in comune).</summary>
    Friend Shared Function Simili(a As String, b As String) As Boolean
        If a = b Then Return True
        If a.Length < 4 OrElse b.Length < 4 Then
            ' Testi molto corti: lo stesso paragrafo se uno continua l'altro (si è scritto all'inizio o in fondo).
            If a.Length = 0 OrElse b.Length = 0 Then Return False
            Return b.StartsWith(a, StringComparison.Ordinal) OrElse a.StartsWith(b, StringComparison.Ordinal) OrElse b.EndsWith(a, StringComparison.Ordinal) OrElse a.EndsWith(b, StringComparison.Ordinal)
        End If
        Dim massimo As Integer = Math.Max(a.Length, b.Length)
        Dim p As Integer = 0
        While p < a.Length AndAlso p < b.Length AndAlso a(p) = b(p)
            p += 1
        End While
        Dim s As Integer = 0
        While s < a.Length - p AndAlso s < b.Length - p AndAlso a(a.Length - 1 - s) = b(b.Length - 1 - s)
            s += 1
        End While
        If (p + s) * 2 >= massimo Then Return True
        Dim parolePrima As New HashSet(Of String)(a.Split(New Char() {" "c, ChrW(9)}, StringSplitOptions.RemoveEmptyEntries))
        Dim paroleDopo As New HashSet(Of String)(b.Split(New Char() {" "c, ChrW(9)}, StringSplitOptions.RemoveEmptyEntries))
        If parolePrima.Count = 0 OrElse paroleDopo.Count = 0 Then Return False
        Dim comuni As Integer = parolePrima.Where(Function(x) paroleDopo.Contains(x)).Count()
        Dim unione As Integer = parolePrima.Count + paroleDopo.Count - comuni
        Return unione > 0 AndAlso comuni * 10 >= unione * 6
    End Function

    ''' <summary>
    ''' Come Abbina, ma dopo gli elementi uguali abbina anche quelli che si somigliano (un paragrafo modificato resta lo stesso paragrafo)
    ''' nei tratti tra due abbinamenti sicuri, rispettando l'ordine.
    ''' </summary>
    Friend Shared Function AbbinaConSomiglianza(a As List(Of String), b As List(Of String), ta As List(Of String), tb As List(Of String)) As Integer()
        Dim ris As Integer() = Abbina(a, b)
        Dim n As Integer = a.Count
        Dim m As Integer = b.Count
        If n = 0 OrElse m = 0 Then Return ris
        Dim ultimoA As Integer = -1
        Dim ultimoB As Integer = -1
        For i As Integer = 0 To n
            If i = n OrElse ris(i) >= 0 Then
                Dim fineA As Integer = i
                Dim fineB As Integer = If(i = n, m, ris(i))
                Dim jb As Integer = ultimoB + 1
                For ia As Integer = ultimoA + 1 To fineA - 1
                    For j As Integer = jb To fineB - 1
                        If Simili(ta(ia), tb(j)) Then
                            ris(ia) = j
                            jb = j + 1
                            Exit For
                        End If
                    Next
                Next
                ultimoA = i
                ultimoB = fineB
            End If
        Next
        Return ris
    End Function

    Private Shared Function Uguali(a As List(Of String), a0 As Integer, a1 As Integer, b As List(Of String), b0 As Integer, b1 As Integer) As Boolean
        If a1 - a0 <> b1 - b0 Then Return False
        For k As Integer = 0 To a1 - a0 - 1
            If a(a0 + k) <> b(b0 + k) Then Return False
        Next
        Return True
    End Function

    ' ---------- Unione ----------

    ' Un elemento dell'unione: preso dall'elenco locale, da quello del server, oppure unito dai due.
    Friend Structure Voce
        Public DaLocale As Boolean
        Public Indice As Integer
        ' Elemento unito (DocElement, DocTableRow o DocParagraph) al posto di quello locale di posizione Indice.
        Public Elemento As Object
    End Structure

    ' ---------- Unione del testo ----------

    ''' <summary>Le modifiche che portano il testo b a x, in ordine e senza sovrapposizioni (posizioni nel testo b; InizioX è dove sta il testo nuovo in x).</summary>
    Friend Shared Function ModificheTesto(b As String, x As String) As List(Of WGModificaTesto)
        Dim res As New List(Of WGModificaTesto)()
        Try
            If b = x Then Return res
            Dim p As Integer = 0
            While p < b.Length AndAlso p < x.Length AndAlso b(p) = x(p)
                p += 1
            End While
            Dim s As Integer = 0
            While s < b.Length - p AndAlso s < x.Length - p AndAlso b(b.Length - 1 - s) = x(x.Length - 1 - s)
                s += 1
            End While
            Dim n As Integer = b.Length - p - s
            Dim m As Integer = x.Length - p - s
            If n = 0 OrElse m = 0 OrElse CLng(n) * CLng(m) > LimiteConfronto Then
                res.Add(New WGModificaTesto() With {.Inizio = p, .Lunghezza = n, .Testo = x.Substring(p, m), .InizioX = p})
                Return res
            End If
            ' Sottosequenza comune più lunga, calcolata dal fondo.
            Dim lcs(n, m) As Integer
            For i As Integer = n - 1 To 0 Step -1
                For j As Integer = m - 1 To 0 Step -1
                    If b(p + i) = x(p + j) Then
                        lcs(i, j) = lcs(i + 1, j + 1) + 1
                    Else
                        lcs(i, j) = Math.Max(lcs(i + 1, j), lcs(i, j + 1))
                    End If
                Next
            Next
            Dim ii As Integer = 0
            Dim jj As Integer = 0
            Dim inizio As Integer = -1
            Dim inizioX As Integer = 0
            Dim tolti As Integer = 0
            Dim messi As New StringBuilder()
            While ii < n OrElse jj < m
                If ii < n AndAlso jj < m AndAlso b(p + ii) = x(p + jj) AndAlso lcs(ii, jj) = lcs(ii + 1, jj + 1) + 1 Then
                    If inizio >= 0 Then
                        res.Add(New WGModificaTesto() With {.Inizio = inizio, .Lunghezza = tolti, .Testo = messi.ToString(), .InizioX = inizioX})
                        inizio = -1
                        tolti = 0
                        messi.Clear()
                    End If
                    ii += 1
                    jj += 1
                ElseIf jj < m AndAlso (ii = n OrElse lcs(ii, jj + 1) >= lcs(ii + 1, jj)) Then
                    If inizio < 0 Then
                        inizio = p + ii
                        inizioX = p + jj
                    End If
                    messi.Append(x(p + jj))
                    jj += 1
                Else
                    If inizio < 0 Then
                        inizio = p + ii
                        inizioX = p + jj
                    End If
                    tolti += 1
                    ii += 1
                End If
            End While
            If inizio >= 0 Then res.Add(New WGModificaTesto() With {.Inizio = inizio, .Lunghezza = tolti, .Testo = messi.ToString(), .InizioX = inizioX})
        Catch ex As Exception
            Dim log As New Logger()
            log.ScriviLog("WGUnioneDocumento.ModificheTesto: " & ex.Message)
            res.Clear()
            res.Add(New WGModificaTesto() With {.Inizio = 0, .Lunghezza = b.Length, .Testo = x, .InizioX = 0})
        End Try
        Return res
    End Function

    ' Per ogni carattere di b la sua posizione nel testo ottenuto con le modifiche, oppure -1 se è stato tolto.
    Private Shared Function MappaPosizioni(lunghezzaB As Integer, modifiche As List(Of WGModificaTesto)) As Integer()
        Dim ris As Integer() = New Integer(lunghezzaB) {}
        Dim pos As Integer = 0
        Dim spostamento As Integer = 0
        For Each e As WGModificaTesto In modifiche
            For k As Integer = pos To e.Inizio - 1
                ris(k) = k + spostamento
            Next
            For k As Integer = e.Inizio To e.Inizio + e.Lunghezza - 1
                ris(k) = -1
            Next
            spostamento += e.Testo.Length - e.Lunghezza
            pos = e.Inizio + e.Lunghezza
        Next
        For k As Integer = pos To lunghezzaB - 1
            ris(k) = k + spostamento
        Next
        Return ris
    End Function

    ' Aggiunge ai caratteri dell'unione il tratto [da, a) del testo b con le modifiche indicate (tutte dentro il tratto).
    ' Ogni carattere è {origine, posizione}: origine 0 = testo di partenza, 1 = locale, 2 = server.
    Private Shared Sub AggiungiTratto(uscita As List(Of Integer()), da As Integer, a As Integer, modifiche As List(Of WGModificaTesto), origine As Integer)
        Dim pos As Integer = da
        For Each e As WGModificaTesto In modifiche
            For k As Integer = pos To e.Inizio - 1
                uscita.Add(New Integer() {0, k})
            Next
            For k As Integer = 0 To e.Testo.Length - 1
                uscita.Add(New Integer() {origine, e.InizioX + k})
            Next
            pos = e.Inizio + e.Lunghezza
        Next
        For k As Integer = pos To a - 1
            uscita.Add(New Integer() {0, k})
        Next
    End Sub

    ''' <summary>
    ''' Unione a tre vie dei caratteri: le modifiche di entrambe le parti restano, ciascuna al suo posto. Nello stesso punto viene prima il testo del
    ''' server e subito dopo quello locale: niente si perde. Restituisce per ogni carattere dell'unione {origine, posizione}.
    ''' </summary>
    Private Shared Function UnisciOrigini(b As String, l As String, r As String, el As List(Of WGModificaTesto), er As List(Of WGModificaTesto)) As List(Of Integer())
        Dim uscita As New List(Of Integer())()
        Dim pos As Integer = 0
        Dim il As Integer = 0
        Dim ir As Integer = 0
        While il < el.Count OrElse ir < er.Count
            Dim clL As New List(Of WGModificaTesto)()
            Dim clR As New List(Of WGModificaTesto)()
            Dim inizio As Integer
            If ir >= er.Count OrElse (il < el.Count AndAlso el(il).Inizio < er(ir).Inizio) Then
                inizio = el(il).Inizio
            Else
                inizio = er(ir).Inizio
            End If
            Dim fine As Integer = inizio
            Dim esteso As Boolean = True
            While esteso
                esteso = False
                If il < el.Count AndAlso el(il).Inizio <= fine Then
                    clL.Add(el(il))
                    fine = Math.Max(fine, el(il).Inizio + el(il).Lunghezza)
                    il += 1
                    esteso = True
                End If
                If ir < er.Count AndAlso er(ir).Inizio <= fine Then
                    clR.Add(er(ir))
                    fine = Math.Max(fine, er(ir).Inizio + er(ir).Lunghezza)
                    ir += 1
                    esteso = True
                End If
            End While
            For k As Integer = pos To inizio - 1
                uscita.Add(New Integer() {0, k})
            Next
            If clL.Count > 0 AndAlso clR.Count = 0 Then
                AggiungiTratto(uscita, inizio, fine, clL, 1)
            ElseIf clR.Count > 0 AndAlso clL.Count = 0 Then
                AggiungiTratto(uscita, inizio, fine, clR, 2)
            Else
                ' Stesso punto modificato da entrambe: prima quello del server, poi quello che l'utente locale ha scritto.
                Dim dalServer As New List(Of Integer())()
                AggiungiTratto(dalServer, inizio, fine, clR, 2)
                Dim testoServer As New StringBuilder()
                For Each c As Integer() In dalServer
                    testoServer.Append(If(c(0) = 0, b(c(1)), r(c(1))))
                Next
                uscita.AddRange(dalServer)
                Dim giaPresente As String = testoServer.ToString()
                For Each e As WGModificaTesto In clL
                    If e.Testo.Length > 0 AndAlso giaPresente.IndexOf(e.Testo, StringComparison.Ordinal) < 0 Then
                        For k As Integer = 0 To e.Testo.Length - 1
                            uscita.Add(New Integer() {1, e.InizioX + k})
                        Next
                    End If
                Next
            End If
            pos = fine
        End While
        For k As Integer = pos To b.Length - 1
            uscita.Add(New Integer() {0, k})
        Next
        Return uscita
    End Function

    ''' <summary>Dove va il cursore (posizione di carattere) quando il testo passa da "vecchio" a "nuovo" con più modifiche.</summary>
    Friend Shared Function AdattaCursorePerParti(cursore As Integer, vecchio As String, nuovo As String) As Integer
        Try
            Dim spostamento As Integer = 0
            For Each e As WGModificaTesto In ModificheTesto(vecchio, nuovo)
                If cursore <= e.Inizio Then Exit For
                If cursore >= e.Inizio + e.Lunghezza Then
                    spostamento += e.Testo.Length - e.Lunghezza
                Else
                    Return Math.Min(Math.Max(e.Inizio + spostamento + e.Testo.Length, 0), nuovo.Length)
                End If
            Next
            Return Math.Min(Math.Max(cursore + spostamento, 0), nuovo.Length)
        Catch ex As Exception
            Return Math.Min(Math.Max(cursore, 0), nuovo.Length)
        End Try
    End Function

    ' ---------- Unione dei paragrafi ----------

    ' Un carattere del paragrafo con il run da cui viene, oppure un oggetto che non è testo (immagine) rappresentato da un carattere speciale.
    Private Structure UnitaTesto
        Public Ch As Char
        Public Run As DocRun
        Public Chiave As String
        Public Atomica As Boolean
    End Structure

    Private Shared Function FormatoRun(r As DocRun) As String
        Return String.Join("|", New Object() {r.StyleId, r.Bold, r.Italic, r.Underline, r.Strikethrough, r.FontSize, r.ColorHex, r.HighlightColorHex,
                                              r.FontFamily, r.IsSuperscript, r.IsSubscript, r.SmallCaps, r.AllCaps, r.Hidden, r.LinkUrl, r.IsHyperlink,
                                              r.Language, r.SpacingPt, r.ScalePercent, r.RawProperties})
    End Function

    Private Shared Function ChiaveAtomica(r As DocRun, media As Dictionary(Of String, Byte())) As String
        If r.IsImage Then
            Dim dati As Byte() = Nothing
            If r.ImageBytes IsNot Nothing AndAlso r.ImageBytes.Length > 0 Then
                dati = r.ImageBytes
            ElseIf r.OriginalRId <> "" AndAlso media IsNot Nothing AndAlso media.ContainsKey(r.OriginalRId) Then
                dati = media(r.OriginalRId)
            End If
            If dati IsNot Nothing Then Return "img:" & Sha1Hex(dati)
            Return "img:" & r.OriginalRId & "|" & r.RawContent
        End If
        Return "raw:" & r.RawContent & "|" & r.RawProperties
    End Function

    Private Shared Function UnitaDelParagrafo(p As DocParagraph, media As Dictionary(Of String, Byte()), simboli As Dictionary(Of String, Char)) As List(Of UnitaTesto)
        Dim lista As New List(Of UnitaTesto)()
        If p.Runs Is Nothing Then Return lista
        For Each r As DocRun In p.Runs
            If r Is Nothing Then Continue For
            If r.IsImage OrElse (String.IsNullOrEmpty(r.Text) AndAlso r.RawContent <> "") Then
                Dim k As String = ChiaveAtomica(r, media)
                Dim c As Char
                If Not simboli.TryGetValue(k, c) Then
                    c = ChrW(&HE000 + simboli.Count)
                    simboli(k) = c
                End If
                lista.Add(New UnitaTesto() With {.Ch = c, .Run = r, .Chiave = k, .Atomica = True})
            ElseIf Not String.IsNullOrEmpty(r.Text) Then
                Dim k As String = FormatoRun(r)
                For Each ch As Char In r.Text
                    lista.Add(New UnitaTesto() With {.Ch = ch, .Run = r, .Chiave = k, .Atomica = False})
                Next
            End If
        Next
        Return lista
    End Function

    Private Shared Function TestoDelleUnita(u As List(Of UnitaTesto)) As String
        Dim sb As New StringBuilder(u.Count)
        For Each x As UnitaTesto In u
            sb.Append(x.Ch)
        Next
        Return sb.ToString()
    End Function

    ' Tutto il paragrafo tranne i run: allineamento, rientri, stile, elenchi e così via.
    Private Shared Function FirmaProprieta(p As DocParagraph) As String
        Dim c As DocParagraph = DirectCast(p.Clone(), DocParagraph)
        c.Runs = New List(Of DocRun)()
        c.CachedHeight = -1
        Using sw As New StringWriter()
            _serializzatore.Serialize(sw, c)
            Return sw.ToString()
        End Using
    End Function

    ''' <summary>
    ''' Il paragrafo cambiato da entrambe le parti, unito: testo, formattazione dei caratteri e oggetti (immagini) di entrambe le versioni.
    ''' Un carattere conserva la formattazione che una delle due parti gli ha dato; quelli scritti da una parte hanno la sua. Le proprietà del
    ''' paragrafo (allineamento, rientri, stile) sono quelle della parte che le ha cambiate, del server se le hanno cambiate entrambe.
    ''' Nothing se non sono paragrafi.
    ''' </summary>
    Private Shared Function UnisciParagrafo(b As DocElement, l As DocElement, r As DocElement, cx As WGContestoUnione) As DocParagraph
        Try
            If Not (TypeOf b Is DocParagraph AndAlso TypeOf l Is DocParagraph AndAlso TypeOf r Is DocParagraph) Then Return Nothing
            ' Le immagini delle tre versioni prendono lo stesso nome (il contenuto), così si riconoscono e non si confondono.
            Dim pb As DocParagraph = NormParagrafo(DirectCast(b, DocParagraph), cx.MediaBase, cx)
            Dim pl As DocParagraph = NormParagrafo(DirectCast(l, DocParagraph), cx.MediaLocale, cx)
            Dim pr As DocParagraph = NormParagrafo(DirectCast(r, DocParagraph), cx.MediaRemoto, cx)
            Dim simboli As New Dictionary(Of String, Char)()
            Dim ub As List(Of UnitaTesto) = UnitaDelParagrafo(pb, cx.MediaUnita, simboli)
            Dim ul As List(Of UnitaTesto) = UnitaDelParagrafo(pl, cx.MediaUnita, simboli)
            Dim ur As List(Of UnitaTesto) = UnitaDelParagrafo(pr, cx.MediaUnita, simboli)
            Dim sb As String = TestoDelleUnita(ub)
            Dim sl As String = TestoDelleUnita(ul)
            Dim sr As String = TestoDelleUnita(ur)
            Dim el As List(Of WGModificaTesto) = ModificheTesto(sb, sl)
            Dim er As List(Of WGModificaTesto) = ModificheTesto(sb, sr)
            Dim origini As List(Of Integer()) = UnisciOrigini(sb, sl, sr, el, er)
            Dim mappaL As Integer() = MappaPosizioni(sb.Length, el)
            Dim mappaR As Integer() = MappaPosizioni(sb.Length, er)
            Dim unito As New List(Of UnitaTesto)(origini.Count)
            For Each o As Integer() In origini
                If o(0) = 1 Then
                    unito.Add(ul(o(1)))
                ElseIf o(0) = 2 Then
                    unito.Add(ur(o(1)))
                Else
                    Dim base As UnitaTesto = ub(o(1))
                    Dim il As Integer = mappaL(o(1))
                    Dim ir As Integer = mappaR(o(1))
                    If il >= 0 AndAlso ul(il).Chiave <> base.Chiave Then
                        unito.Add(ul(il))
                    ElseIf ir >= 0 AndAlso ur(ir).Chiave <> base.Chiave Then
                        unito.Add(ur(ir))
                    Else
                        unito.Add(base)
                    End If
                End If
            Next
            Dim nuoviRun As New List(Of DocRun)()
            Dim i As Integer = 0
            While i < unito.Count
                Dim u As UnitaTesto = unito(i)
                If u.Atomica Then
                    Dim copiaRun As DocRun = u.Run.Clone()
                    If copiaRun IsNot Nothing Then nuoviRun.Add(copiaRun)
                    i += 1
                Else
                    Dim testo As New StringBuilder()
                    Dim j As Integer = i
                    While j < unito.Count AndAlso Not unito(j).Atomica AndAlso unito(j).Chiave = u.Chiave
                        testo.Append(unito(j).Ch)
                        j += 1
                    End While
                    Dim nr As DocRun = u.Run.Clone()
                    If nr IsNot Nothing Then
                        nr.Text = testo.ToString()
                        nuoviRun.Add(nr)
                    End If
                    i = j
                End If
            End While
            If nuoviRun.Count = 0 Then nuoviRun.Add(New DocRun() With {.Text = ""})
            Dim firmaB As String = FirmaProprieta(pb)
            Dim proprieta As DocParagraph = If(FirmaProprieta(pl) = firmaB, pr, If(FirmaProprieta(pr) = firmaB, pl, pr))
            Dim risultato As DocParagraph = DirectCast(proprieta.Clone(), DocParagraph)
            risultato.Runs = nuoviRun
            risultato.CachedHeight = -1
            Return risultato
        Catch ex As Exception
            Dim log As New Logger()
            log.ScriviLog("WGUnioneDocumento.UnisciParagrafo: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Return Nothing
        End Try
    End Function

    ' ---------- Unione delle tabelle ----------

    Private Shared Function NormParagrafo(p As DocParagraph, media As Dictionary(Of String, Byte()), cx As WGContestoUnione) As DocParagraph
        Dim n As DocParagraph = TryCast(NormalizzaCopia(p, media, cx.MediaUnita), DocParagraph)
        If n Is Nothing Then Return DirectCast(p.Clone(), DocParagraph)
        Return n
    End Function

    Private Shared Function NormRiga(riga As DocTableRow, media As Dictionary(Of String, Byte()), cx As WGContestoUnione) As DocTableRow
        Dim t As New DocTable()
        t.Rows.Add(riga)
        Dim n As DocTable = TryCast(NormalizzaCopia(t, media, cx.MediaUnita), DocTable)
        If n Is Nothing OrElse n.Rows.Count = 0 Then Return riga.Clone()
        Return n.Rows(0)
    End Function

    Private Shared Function NormCella(c As DocTableCell, media As Dictionary(Of String, Byte()), cx As WGContestoUnione) As DocTableCell
        Dim r As DocTableRow = NormRiga(RigaDi(c), media, cx)
        If r Is Nothing OrElse r.Cells.Count = 0 Then Return c.Clone()
        Return r.Cells(0)
    End Function

    Private Shared Function FirmaRiga(riga As DocTableRow, media As Dictionary(Of String, Byte())) As String
        Dim t As New DocTable()
        t.Rows.Add(riga)
        Return Firma(t, media)
    End Function

    Private Shared Function TestoRiga(riga As DocTableRow) As String
        Dim t As New DocTable()
        t.Rows.Add(riga)
        Return TestoElemento(t)
    End Function

    Private Shared Function ProprietaCella(c As DocTableCell) As String
        Return c.ColSpan & "|" & c.RowSpan & "|" & c.ShadingColorHex & "|" & c.WidthTwips & "|" & c.IsHeader
    End Function

    Private Shared Function ParagrafoVuoto() As DocParagraph
        Dim p As New DocParagraph()
        p.Runs.Add(New DocRun() With {.Text = ""})
        Return p
    End Function

    ' Una cella cambiata da entrambe le parti: i paragrafi si uniscono uno per uno.
    Private Shared Function UnisciCella(cb As DocTableCell, cl As DocTableCell, cr As DocTableCell, cx As WGContestoUnione) As DocTableCell
        Dim pb As List(Of DocParagraph) = If(cb.Paragraphs, New List(Of DocParagraph)()).Where(Function(x) x IsNot Nothing).ToList()
        Dim pl As List(Of DocParagraph) = If(cl.Paragraphs, New List(Of DocParagraph)()).Where(Function(x) x IsNot Nothing).ToList()
        Dim pr As List(Of DocParagraph) = If(cr.Paragraphs, New List(Of DocParagraph)()).Where(Function(x) x IsNot Nothing).ToList()
        Dim scheletro As DocTableCell = If(ProprietaCella(cl) = ProprietaCella(cb), cr, cl)
        Dim nuova As DocTableCell = scheletro.Clone()
        Dim voci As List(Of Voce) = UnisciSequenza(
            pb.Select(Function(p) Firma(p, cx.MediaBase)).ToList(), pl.Select(Function(p) Firma(p, cx.MediaLocale)).ToList(), pr.Select(Function(p) Firma(p, cx.MediaRemoto)).ToList(),
            pb.Select(Function(p) TestoElemento(p)).ToList(), pl.Select(Function(p) TestoElemento(p)).ToList(), pr.Select(Function(p) TestoElemento(p)).ToList(),
            cx, Function(ib As Integer, il As Integer, ir As Integer) As Object
                    Return UnisciParagrafo(pb(ib), pl(il), pr(ir), cx)
                End Function)
        nuova.Paragraphs = New List(Of DocParagraph)()
        For Each v As Voce In voci
            If v.Elemento IsNot Nothing Then
                nuova.Paragraphs.Add(DirectCast(v.Elemento, DocParagraph))
            ElseIf v.DaLocale Then
                nuova.Paragraphs.Add(NormParagrafo(pl(v.Indice), cx.MediaLocale, cx))
            Else
                nuova.Paragraphs.Add(NormParagrafo(pr(v.Indice), cx.MediaRemoto, cx))
            End If
        Next
        If nuova.Paragraphs.Count = 0 Then nuova.Paragraphs.Add(ParagrafoVuoto())
        Return nuova
    End Function

    ' Una riga cambiata da entrambe le parti: se le celle sono le stesse si uniscono cella per cella.
    Private Shared Function UnisciRiga(rb As DocTableRow, rl As DocTableRow, rr As DocTableRow, cx As WGContestoUnione) As DocTableRow
        Dim cb As List(Of DocTableCell) = If(rb.Cells, New List(Of DocTableCell)())
        Dim cl As List(Of DocTableCell) = If(rl.Cells, New List(Of DocTableCell)())
        Dim cr As List(Of DocTableCell) = If(rr.Cells, New List(Of DocTableCell)())
        If cb.Count <> cl.Count OrElse cb.Count <> cr.Count Then
            ' Cambiate le celle (colonne aggiunte o tolte): vale la riga della parte che le ha cambiate, del server se entrambe.
            Dim firmaB As String = FirmaRiga(rb, cx.MediaBase)
            If FirmaRiga(rl, cx.MediaLocale) = firmaB Then Return NormRiga(rr, cx.MediaRemoto, cx)
            If FirmaRiga(rr, cx.MediaRemoto) = firmaB Then Return NormRiga(rl, cx.MediaLocale, cx)
            Return NormRiga(rr, cx.MediaRemoto, cx)
        End If
        Dim nuova As New DocTableRow()
        nuova.IsHeader = If(rl.IsHeader = rb.IsHeader, rr.IsHeader, rl.IsHeader)
        For c As Integer = 0 To cb.Count - 1
            Dim cellaB As DocTableCell = cb(c)
            Dim cellaL As DocTableCell = cl(c)
            Dim cellaR As DocTableCell = cr(c)
            Dim fb As String = FirmaRiga(RigaDi(cellaB), cx.MediaBase)
            Dim fl As String = FirmaRiga(RigaDi(cellaL), cx.MediaLocale)
            Dim fr As String = FirmaRiga(RigaDi(cellaR), cx.MediaRemoto)
            If fl = fb Then
                nuova.Cells.Add(NormCella(cellaR, cx.MediaRemoto, cx))
            ElseIf fr = fb OrElse fl = fr Then
                nuova.Cells.Add(NormCella(cellaL, cx.MediaLocale, cx))
            Else
                nuova.Cells.Add(UnisciCella(cellaB, cellaL, cellaR, cx))
            End If
        Next
        Return nuova
    End Function

    Private Shared Function RigaDi(c As DocTableCell) As DocTableRow
        Dim r As New DocTableRow()
        r.Cells.Add(c)
        Return r
    End Function

    ' Una tabella cambiata da entrambe le parti: si uniscono le righe, e di ogni riga le celle.
    Private Shared Function UnisciTabella(b As DocElement, l As DocElement, r As DocElement, cx As WGContestoUnione) As DocTable
        Try
            Dim tb As DocTable = TryCast(b, DocTable)
            Dim tl As DocTable = TryCast(l, DocTable)
            Dim tr As DocTable = TryCast(r, DocTable)
            If tb Is Nothing OrElse tl Is Nothing OrElse tr Is Nothing Then Return Nothing
            Dim rb As List(Of DocTableRow) = If(tb.Rows, New List(Of DocTableRow)()).Where(Function(x) x IsNot Nothing).ToList()
            Dim rl As List(Of DocTableRow) = If(tl.Rows, New List(Of DocTableRow)()).Where(Function(x) x IsNot Nothing).ToList()
            Dim rr As List(Of DocTableRow) = If(tr.Rows, New List(Of DocTableRow)()).Where(Function(x) x IsNot Nothing).ToList()
            Dim voci As List(Of Voce) = UnisciSequenza(
                rb.Select(Function(x) FirmaRiga(x, cx.MediaBase)).ToList(), rl.Select(Function(x) FirmaRiga(x, cx.MediaLocale)).ToList(), rr.Select(Function(x) FirmaRiga(x, cx.MediaRemoto)).ToList(),
                rb.Select(Function(x) TestoRiga(x)).ToList(), rl.Select(Function(x) TestoRiga(x)).ToList(), rr.Select(Function(x) TestoRiga(x)).ToList(),
                cx, Function(ib As Integer, il As Integer, ir As Integer) As Object
                        Return UnisciRiga(rb(ib), rl(il), rr(ir), cx)
                    End Function)
            Dim nuova As New DocTable()
            For Each v As Voce In voci
                Dim riga As DocTableRow
                If v.Elemento IsNot Nothing Then
                    riga = DirectCast(v.Elemento, DocTableRow)
                ElseIf v.DaLocale Then
                    riga = NormRiga(rl(v.Indice), cx.MediaLocale, cx)
                Else
                    riga = NormRiga(rr(v.Indice), cx.MediaRemoto, cx)
                End If
                If riga IsNot Nothing Then nuova.Rows.Add(riga)
            Next
            If nuova.Rows.Count = 0 Then Return Nothing
            Return nuova
        Catch ex As Exception
            Dim log As New Logger()
            log.ScriviLog("WGUnioneDocumento.UnisciTabella: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Return Nothing
        End Try
    End Function

    Private Shared Function UnisciElemento(b As DocElement, l As DocElement, r As DocElement, cx As WGContestoUnione) As Object
        If TypeOf b Is DocParagraph AndAlso TypeOf l Is DocParagraph AndAlso TypeOf r Is DocParagraph Then Return UnisciParagrafo(b, l, r, cx)
        If TypeOf b Is DocTable AndAlso TypeOf l Is DocTable AndAlso TypeOf r Is DocTable Then Return UnisciTabella(b, l, r, cx)
        Return Nothing
    End Function

    ' ---------- Unione di una sequenza ----------

    ''' <summary>
    ''' Unione a tre vie di una sequenza (elementi di un documento, righe di una tabella, paragrafi di una cella) data dalle firme e dai testi delle tre
    ''' versioni. Dove una sola parte ha cambiato vale il suo cambiamento; lo stesso elemento cambiato da entrambe si unisce con "unisciStesso";
    ''' se non si può (cambiamenti incompatibili) restano il server e, sotto, la versione locale.
    ''' </summary>
    Private Shared Function UnisciSequenza(fb As List(Of String), fl As List(Of String), fr As List(Of String),
                                           tb As List(Of String), tl As List(Of String), tr As List(Of String),
                                           cx As WGContestoUnione, unisciStesso As Func(Of Integer, Integer, Integer, Object)) As List(Of Voce)
        Dim mbl As Integer() = AbbinaConSomiglianza(fb, fl, tb, tl)
        Dim mbr As Integer() = AbbinaConSomiglianza(fb, fr, tb, tr)
        Dim ancore As New List(Of Integer())()
        For i As Integer = 0 To fb.Count - 1
            If mbl(i) >= 0 AndAlso mbr(i) >= 0 Then ancore.Add(New Integer() {i, mbl(i), mbr(i)})
        Next
        ancore.Add(New Integer() {fb.Count, fl.Count, fr.Count})

        Dim voci As New List(Of Voce)()
        Dim pb As Integer = 0
        Dim pl As Integer = 0
        Dim pr As Integer = 0

        Dim daL As Action(Of Integer) = Sub(i As Integer) voci.Add(New Voce() With {.DaLocale = True, .Indice = i})
        Dim daR As Action(Of Integer) = Sub(i As Integer) voci.Add(New Voce() With {.DaLocale = False, .Indice = i})
        ' Lo stesso elemento cambiato da entrambe le parti: se si può, si uniscono i due cambiamenti.
        Dim unisci As Func(Of Integer, Integer, Integer, Boolean) =
            Function(ib As Integer, il As Integer, ir As Integer) As Boolean
                Dim o As Object = unisciStesso(ib, il, ir)
                If o Is Nothing Then Return False
                voci.Add(New Voce() With {.DaLocale = True, .Indice = il, .Elemento = o})
                Return True
            End Function

        For Each a As Integer() In ancore
            Dim b1 As Integer = a(0)
            Dim l1 As Integer = a(1)
            Dim r1 As Integer = a(2)
            ' Tratto tra due punti fermi.
            If b1 > pb OrElse l1 > pl OrElse r1 > pr Then
                If Uguali(fl, pl, l1, fb, pb, b1) Then
                    For k As Integer = pr To r1 - 1
                        daR(k)
                    Next
                ElseIf Uguali(fr, pr, r1, fb, pb, b1) Then
                    For k As Integer = pl To l1 - 1
                        daL(k)
                    Next
                ElseIf Uguali(fl, pl, l1, fr, pr, r1) Then
                    For k As Integer = pl To l1 - 1
                        daL(k)
                    Next
                ElseIf b1 - pb = 0 Then
                    ' Inserimenti da entrambe le parti nello stesso punto: restano tutti.
                    Dim presenti As New HashSet(Of String)()
                    For k As Integer = pr To r1 - 1
                        presenti.Add(fr(k))
                        daR(k)
                    Next
                    For k As Integer = pl To l1 - 1
                        If Not presenti.Contains(fl(k)) Then daL(k)
                    Next
                ElseIf b1 - pb = l1 - pl AndAlso b1 - pb = r1 - pr Then
                    ' Stesse posizioni modificate: si decide elemento per elemento.
                    For k As Integer = 0 To b1 - pb - 1
                        Dim sb As String = fb(pb + k)
                        Dim sl As String = fl(pl + k)
                        Dim sr As String = fr(pr + k)
                        If sl = sb Then
                            daR(pr + k)
                        ElseIf sr = sb OrElse sl = sr Then
                            daL(pl + k)
                        ElseIf Not unisci(pb + k, pl + k, pr + k) Then
                            daR(pr + k)
                            daL(pl + k)
                            cx.Conflitti += 1
                        End If
                    Next
                Else
                    ' Cambiamenti incompatibili: resta la versione del server e, sotto, quella locale.
                    Dim presenti As New HashSet(Of String)()
                    For k As Integer = pr To r1 - 1
                        presenti.Add(fr(k))
                        daR(k)
                    Next
                    For k As Integer = pl To l1 - 1
                        If Not presenti.Contains(fl(k)) Then daL(k)
                    Next
                    cx.Conflitti += 1
                End If
            End If
            If b1 < fb.Count Then
                Dim sb As String = fb(b1)
                Dim sl As String = fl(l1)
                Dim sr As String = fr(r1)
                If sl = sb AndAlso sr = sb Then
                    daL(l1)
                ElseIf sl = sb Then
                    daR(r1)
                ElseIf sr = sb OrElse sl = sr Then
                    daL(l1)
                ElseIf Not unisci(b1, l1, r1) Then
                    daR(r1)
                    daL(l1)
                    cx.Conflitti += 1
                End If
            End If
            pb = b1 + 1
            pl = l1 + 1
            pr = r1 + 1
        Next
        Return voci
    End Function

    Private Shared Function Scelta(Of T)(b As T, l As T, r As T, uguali As Func(Of T, T, Boolean)) As T
        If uguali(l, b) Then Return r
        If uguali(r, b) Then Return l
        Return r
    End Function

    Private Shared Function DizionariUguali(Of V)(a As Dictionary(Of String, V), b As Dictionary(Of String, V), uguali As Func(Of V, V, Boolean)) As Boolean
        If a Is Nothing Then a = New Dictionary(Of String, V)()
        If b Is Nothing Then b = New Dictionary(Of String, V)()
        If a.Count <> b.Count Then Return False
        For Each kv As KeyValuePair(Of String, V) In a
            Dim altro As V = Nothing
            If Not b.TryGetValue(kv.Key, altro) Then Return False
            If Not uguali(kv.Value, altro) Then Return False
        Next
        Return True
    End Function

    ''' <summary>Unione quando in locale non c'è niente di nuovo: il documento è quello del server.</summary>
    Friend Shared Function SoloRemoto(b As WGEstatoDoc, l As WGEstatoDoc, r As WGEstatoDoc) As WGUnione
        Dim esito As New WGUnione()
        Dim m As New WGEstatoDoc()
        For Each el As DocElement In r.Elementi
            Dim copia As DocElement = NormalizzaCopia(el, r.Media, m.Media)
            If copia Is Nothing Then Continue For
            m.Elementi.Add(copia)
            esito.IndiceLocale.Add(-1)
            Dim para As DocParagraph = TryCast(copia, DocParagraph)
            If para IsNot Nothing AndAlso para.BookmarkId <> "" AndAlso r.Commenti.ContainsKey(para.BookmarkId) Then
                m.Commenti(para.BookmarkId) = New List(Of String)(r.Commenti(para.BookmarkId))
            End If
        Next
        m.Intestazione = r.Intestazione
        m.PiePagina = r.PiePagina
        m.Pagina = r.Pagina
        m.Stili = r.Stili
        m.Relazioni = r.Relazioni
        m.PercorsoOrigine = r.PercorsoOrigine
        m.CalcolaFirme()
        b.CalcolaFirme()
        r.CalcolaFirme()
        Dim rb As Integer() = AbbinaConSomiglianza(r.Firme, b.Firme, r.Testi, b.Testi)
        esito.ElementiArrivati = rb.Where(Function(x) x < 0).Count()
        esito.Stato = m
        l.CalcolaFirme()
        Dim ugInt As Func(Of Integer, Integer, Boolean) = Function(x, y) x = y
        esito.CambiatoRispettoALocale = Not (m.Firme.SequenceEqual(l.Firme)) OrElse m.Intestazione <> l.Intestazione OrElse m.PiePagina <> l.PiePagina OrElse
            Not DizionariUguali(m.Pagina, l.Pagina, ugInt) OrElse Not DizionariUguali(m.Stili, l.Stili, ugInt)
        esito.CambiatoRispettoARemoto = False
        Return esito
    End Function

    Friend Shared Function Unisci(b As WGEstatoDoc, l As WGEstatoDoc, r As WGEstatoDoc) As WGUnione
        Dim esito As New WGUnione()
        b.CalcolaFirme()
        l.CalcolaFirme()
        r.CalcolaFirme()
        Dim fb As List(Of String) = b.Firme
        Dim fl As List(Of String) = l.Firme
        Dim fr As List(Of String) = r.Firme

        Dim cx As New WGContestoUnione() With {.MediaBase = b.Media, .MediaLocale = l.Media, .MediaRemoto = r.Media}
        Dim voci As List(Of Voce) = UnisciSequenza(fb, fl, fr, b.Testi, l.Testi, r.Testi, cx,
            Function(ib As Integer, il As Integer, ir As Integer) As Object
                Return UnisciElemento(b.Elementi(ib), l.Elementi(il), r.Elementi(ir), cx)
            End Function)
        Dim conflitti As Integer = cx.Conflitti

        ' Costruzione del documento unito.
        Dim m As New WGEstatoDoc()
        For Each v As Voce In voci
            Dim origine As WGEstatoDoc = If(v.DaLocale, l, r)
            Dim copia As DocElement
            If v.Elemento IsNot Nothing Then
                copia = NormalizzaCopia(DirectCast(v.Elemento, DocElement), cx.MediaUnita, m.Media)
            Else
                copia = NormalizzaCopia(origine.Elementi(v.Indice), origine.Media, m.Media)
            End If
            If copia Is Nothing Then Continue For
            m.Elementi.Add(copia)
            esito.IndiceLocale.Add(If(v.DaLocale, v.Indice, -1))
            If v.Elemento IsNot Nothing Then
                esito.TestiUniti.Add(New WGTestoUnito() With {.IndiceUnione = m.Elementi.Count - 1, .IndiceLocale = v.Indice})
            End If
            Dim para As DocParagraph = TryCast(copia, DocParagraph)
            If para IsNot Nothing AndAlso para.BookmarkId <> "" AndAlso origine.Commenti.ContainsKey(para.BookmarkId) Then
                m.Commenti(para.BookmarkId) = New List(Of String)(origine.Commenti(para.BookmarkId))
            End If
        Next
        m.Intestazione = Scelta(Of String)(b.Intestazione, l.Intestazione, r.Intestazione, Function(x, y) x = y)
        m.PiePagina = Scelta(Of String)(b.PiePagina, l.PiePagina, r.PiePagina, Function(x, y) x = y)
        Dim ugInt As Func(Of Integer, Integer, Boolean) = Function(x, y) x = y
        m.Pagina = Scelta(Of Dictionary(Of String, Integer))(b.Pagina, l.Pagina, r.Pagina, Function(x, y) DizionariUguali(x, y, ugInt))
        m.Stili = Scelta(Of Dictionary(Of String, Integer))(b.Stili, l.Stili, r.Stili, Function(x, y) DizionariUguali(x, y, ugInt))
        m.Relazioni = r.Relazioni
        m.PercorsoOrigine = r.PercorsoOrigine

        m.CalcolaFirme()
        esito.Stato = m
        esito.Conflitti = conflitti
        esito.CambiatoRispettoALocale = Not (m.Firme.SequenceEqual(fl)) OrElse m.Intestazione <> l.Intestazione OrElse m.PiePagina <> l.PiePagina OrElse
            Not DizionariUguali(m.Pagina, l.Pagina, ugInt) OrElse Not DizionariUguali(m.Stili, l.Stili, ugInt)
        esito.CambiatoRispettoARemoto = Not (m.Firme.SequenceEqual(fr)) OrElse m.Intestazione <> r.Intestazione OrElse m.PiePagina <> r.PiePagina OrElse
            Not DizionariUguali(m.Pagina, r.Pagina, ugInt) OrElse Not DizionariUguali(m.Stili, r.Stili, ugInt)
        ' Elementi arrivati: quelli dell'unione che nell'editor non c'erano (per contenuto).
        Dim ml As Integer() = Abbina(m.Firme, fl)
        esito.ElementiArrivati = ml.Where(Function(x) x < 0).Count()
        esito.Rimossi = Math.Max(0, fl.Count - esito.IndiceLocale.Where(Function(x) x >= 0).Count())
        Return esito
    End Function

End Class
