Imports System.Collections.Generic
Imports System.Linq
Imports Newtonsoft.Json.Linq

' Il documento dell'editor nascosto tradotto in un documento di WinGabriel: gli elementi (uno per elemento dell'editor, senza i paragrafi
' vuoti che WinGabriel non mostra) e i JSON da cui vengono, per sapere cosa è cambiato la volta dopo.
Friend NotInheritable Class WGEditorRemoto
    Public Property Stato As WGEstatoDoc = Nothing
    ''' <summary>I JSON degli elementi, uno per ogni elemento di Stato.</summary>
    Public Property Json As New List(Of JToken)
    ''' <summary>Quanti paragrafi vuoti iniziali dell'editor non fanno parte di Stato.</summary>
    Public Property Saltati As Integer = 0
End Class

' Le operazioni da mandare all'editor per portarlo al documento unito, e come sarà l'editor dopo (i JSON, uno per elemento dell'unito).
Friend NotInheritable Class WGEditorOperazioni
    Public Property Operazioni As New JArray()
    Public Property JsonDopo As New List(Of JToken)
End Class

' Traduzione del documento dell'editor nascosto da e verso gli stati di WinGabriel, e calcolo delle modifiche da mandare.
Friend NotInheritable Class WGEditorSincro

    Private Sub New()
    End Sub

    ' ---------- Dal JSON dell'editor allo stato di WinGabriel ----------

    Private Shared Function ParagrafoVuotoJson(t As JToken) As Boolean
        Dim o As JObject = TryCast(t, JObject)
        If o Is Nothing OrElse WGEditorJson.Tipo(o) <> "paragraph" Then Return False
        Return WGEditorJson.TestoParagrafo(o, False) = ""
    End Function

    Private Shared Function ParagrafoVuotoDoc(e As DocElement) As Boolean
        Dim p As DocParagraph = TryCast(e, DocParagraph)
        Return p IsNot Nothing AndAlso p.GetText() = "" AndAlso Not p.Runs.Any(Function(r) r IsNot Nothing AndAlso r.IsImage)
    End Function

    ''' <summary>I paragrafi vuoti iniziali e finali dell'editor che WinGabriel non ha: non fanno parte dello stato.</summary>
    Public Shared Sub Nascosti(nj As List(Of JToken), baseElementi As List(Of DocElement), ByRef inizio As Integer, ByRef coda As Integer)
        Dim vuotiIniNj As Integer = 0
        While vuotiIniNj < nj.Count AndAlso ParagrafoVuotoJson(nj(vuotiIniNj))
            vuotiIniNj += 1
        End While
        Dim vuotiIniB As Integer = 0
        While vuotiIniB < baseElementi.Count AndAlso ParagrafoVuotoDoc(baseElementi(vuotiIniB))
            vuotiIniB += 1
        End While
        inizio = Math.Max(0, vuotiIniNj - vuotiIniB)
        If vuotiIniNj = nj.Count Then inizio = Math.Max(0, Math.Min(inizio, nj.Count - 1))
        Dim vuotiFinNj As Integer = 0
        While vuotiFinNj < nj.Count - inizio AndAlso ParagrafoVuotoJson(nj(nj.Count - 1 - vuotiFinNj))
            vuotiFinNj += 1
        End While
        Dim vuotiFinB As Integer = 0
        While vuotiFinB < baseElementi.Count AndAlso ParagrafoVuotoDoc(baseElementi(baseElementi.Count - 1 - vuotiFinB))
            vuotiFinB += 1
        End While
        coda = Math.Max(0, vuotiFinNj - vuotiFinB)
        If nj.Count - inizio - coda <= 0 AndAlso nj.Count - inizio > 0 Then coda = nj.Count - inizio - 1
    End Sub

    ''' <summary>
    ''' Lo stato di WinGabriel che corrisponde al documento dell'editor: gli elementi della versione di partenza (base) con le modifiche arrivate
    ''' dall'editor dopo l'ultima sincronizzazione (baseJson -> nuovo). Solleva WGEditorNonSupportato se c'è qualcosa che non si sa rappresentare.
    ''' </summary>
    Public Shared Function CostruisciRemoto(radice As JObject, partenza As WGEstatoDoc, baseJson As List(Of JToken), stili As Dictionary(Of String, String), copiaDi As Func(Of WGEstatoDoc, WGEstatoDoc)) As WGEditorRemoto
        Dim nj As List(Of JToken) = WGEditorJson.Elementi(radice)
        Dim r As New WGEditorRemoto()
        Dim inizio, coda As Integer
        Nascosti(nj, partenza.Elementi, inizio, coda)
        r.Saltati = inizio
        Dim inclusi As List(Of JToken) = nj.Skip(inizio).Take(nj.Count - inizio - coda).ToList()
        r.Json = inclusi
        Dim stato As WGEstatoDoc = copiaDi(partenza)
        stato.Elementi.Clear()
        Dim fa As List(Of String) = inclusi.Select(Function(x) x.ToString(Newtonsoft.Json.Formatting.None)).ToList()
        Dim fb As List(Of String) = baseJson.Select(Function(x) x.ToString(Newtonsoft.Json.Formatting.None)).ToList()
        Dim ta As List(Of String) = inclusi.Select(Function(x) WGEditorJson.TestoElemento(x)).ToList()
        Dim tb As List(Of String) = baseJson.Select(Function(x) WGEditorJson.TestoElemento(x)).ToList()
        Dim abbina As Integer() = WGUnioneDocumento.AbbinaConSomiglianza(fa, fb, ta, tb)
        For i As Integer = 0 To inclusi.Count - 1
            Dim m As Integer = abbina(i)
            If m >= 0 AndAlso (WGEditorJson.Tipo(inclusi(i)) <> WGEditorJson.Tipo(baseJson(m)) OrElse m >= partenza.Elementi.Count) Then m = -1
            Dim bj As JToken = If(m >= 0, baseJson(m), Nothing)
            Dim bd As DocElement = If(m >= 0, partenza.Elementi(m), Nothing)
            stato.Elementi.Add(ElementoDaJson(inclusi(i), bj, bd, stili))
        Next
        stato.Firme = Nothing
        stato.CalcolaFirme()
        r.Stato = stato
        Return r
    End Function

    Private Shared Function ElementoDaJson(nj As JToken, bj As JToken, bd As DocElement, stili As Dictionary(Of String, String)) As DocElement
        Dim tipo As String = WGEditorJson.Tipo(nj)
        If tipo = "paragraph" Then
            Return ParagrafoDaJson(DirectCast(nj, JObject), TryCast(bj, JObject), TryCast(bd, DocParagraph), stili)
        ElseIf tipo = "table" Then
            Return TabellaDaJson(DirectCast(nj, JObject), TryCast(bj, JObject), TryCast(bd, DocTable), stili)
        End If
        Throw New WGEditorNonSupportato("il documento contiene un elemento che non si può modificare in tempo reale (" & tipo & ").")
    End Function

    Private Shared Function ParagrafoDaJson(nj As JObject, bj As JObject, bd As DocParagraph, stili As Dictionary(Of String, String)) As DocParagraph
        ' Tutto uguale a come l'abbiamo lasciato: è il paragrafo di prima.
        If bj IsNot Nothing AndAlso bd IsNot Nothing AndAlso nj.ToString(Newtonsoft.Json.Formatting.None) = bj.ToString(Newtonsoft.Json.Formatting.None) AndAlso WGEditorJson.TestoParagrafo(nj, False) = bd.GetText() Then
            Return DirectCast(bd.Clone(), DocParagraph)
        End If
        Return WGEditorJson.ParagrafoDaJson(nj, bj, bd, stili)
    End Function

    Private Shared Function StrutturaUguale(a As JObject, b As JObject, bd As DocTable) As Boolean
        Dim ra As List(Of JObject) = WGEditorJson.Righe(a)
        Dim rb As List(Of JObject) = WGEditorJson.Righe(b)
        If ra.Count <> rb.Count OrElse ra.Count <> bd.Rows.Count Then Return False
        For i As Integer = 0 To ra.Count - 1
            Dim ca As List(Of JObject) = WGEditorJson.Celle(ra(i))
            Dim cb As List(Of JObject) = WGEditorJson.Celle(rb(i))
            If ca.Count <> cb.Count OrElse ca.Count <> bd.Rows(i).Cells.Count Then Return False
        Next
        Return True
    End Function

    Private Shared Function TabellaDaJson(nj As JObject, bj As JObject, bd As DocTable, stili As Dictionary(Of String, String)) As DocTable
        If bj IsNot Nothing AndAlso bd IsNot Nothing AndAlso StrutturaUguale(nj, bj, bd) Then
            Dim t As DocTable = DirectCast(bd.Clone(), DocTable)
            Dim ra As List(Of JObject) = WGEditorJson.Righe(nj)
            Dim rb As List(Of JObject) = WGEditorJson.Righe(bj)
            For i As Integer = 0 To ra.Count - 1
                Dim ca As List(Of JObject) = WGEditorJson.Celle(ra(i))
                Dim cb As List(Of JObject) = WGEditorJson.Celle(rb(i))
                For c As Integer = 0 To ca.Count - 1
                    t.Rows(i).Cells(c).Paragraphs = ParagrafiDiCellaDaJson(WGEditorJson.ParagrafiDiCella(ca(c)), WGEditorJson.ParagrafiDiCella(cb(c)), bd.Rows(i).Cells(c).Paragraphs, stili)
                Next
            Next
            Return t
        End If
        ' Tabella nuova o con la struttura cambiata: si costruisce da quello che dice l'editor.
        Dim nuova As New DocTable()
        Dim larghezze As New List(Of Integer)
        Dim griglia As JArray = TryCast(nj("tblGrid"), JArray)
        If griglia IsNot Nothing Then
            For Each g As JToken In griglia
                larghezze.Add(If(g("w") IsNot Nothing, CInt(CDbl(g("w"))), 0))
            Next
        End If
        For Each rj As JObject In WGEditorJson.Righe(nj)
            Dim riga As New DocTableRow()
            Dim indiceColonna As Integer = 0
            For Each cj As JObject In WGEditorJson.Celle(rj)
                Dim cella As New DocTableCell()
                Dim tcPr As JObject = TryCast(cj("tcPr"), JObject)
                Dim spanJ As JToken = If(tcPr IsNot Nothing, tcPr("gridSpan"), Nothing)
                If spanJ IsNot Nothing AndAlso (spanJ.Type = JTokenType.Integer OrElse spanJ.Type = JTokenType.Float) AndAlso CDbl(spanJ) > 1 Then cella.ColSpan = CInt(CDbl(spanJ))
                If indiceColonna < larghezze.Count Then cella.WidthTwips = larghezze(indiceColonna)
                indiceColonna += 1
                cella.Paragraphs = ParagrafiDiCellaDaJson(WGEditorJson.ParagrafiDiCella(cj), Nothing, Nothing, stili)
                riga.Cells.Add(cella)
            Next
            nuova.Rows.Add(riga)
        Next
        Return nuova
    End Function

    ' I paragrafi di una cella. precedenti/baseDoc: com'erano (stessi elementi, stesso ordine) all'ultima sincronizzazione, se ci sono.
    Private Shared Function ParagrafiDiCellaDaJson(nuovi As List(Of JToken), precedenti As List(Of JToken), baseDoc As List(Of DocParagraph), stili As Dictionary(Of String, String)) As List(Of DocParagraph)
        Dim lista As New List(Of DocParagraph)
        Dim abbina As Integer() = Nothing
        If precedenti IsNot Nothing AndAlso baseDoc IsNot Nothing Then
            abbina = WGUnioneDocumento.AbbinaConSomiglianza(
                nuovi.Select(Function(x) x.ToString(Newtonsoft.Json.Formatting.None)).ToList(), precedenti.Select(Function(x) x.ToString(Newtonsoft.Json.Formatting.None)).ToList(),
                nuovi.Select(Function(x) WGEditorJson.TestoElemento(x)).ToList(), precedenti.Select(Function(x) WGEditorJson.TestoElemento(x)).ToList())
        End If
        For i As Integer = 0 To nuovi.Count - 1
            Dim nj As JObject = TryCast(nuovi(i), JObject)
            If nj Is Nothing OrElse WGEditorJson.Tipo(nj) <> "paragraph" Then Throw New WGEditorNonSupportato("una cella contiene un elemento che non si può modificare in tempo reale.")
            Dim bj As JObject = Nothing
            Dim bd As DocParagraph = Nothing
            If abbina IsNot Nothing AndAlso abbina(i) >= 0 AndAlso abbina(i) < baseDoc.Count Then
                bj = TryCast(precedenti(abbina(i)), JObject)
                bd = baseDoc(abbina(i))
            End If
            lista.Add(ParagrafoDaJson(nj, bj, bd, stili))
        Next
        If lista.Count = 0 Then lista.Add(New DocParagraph() With {.Runs = New List(Of DocRun) From {New DocRun() With {.Text = ""}}})
        Return lista
    End Function

    ' ---------- Dallo stato unito alle operazioni per l'editor ----------

    ''' <summary>Le operazioni per portare l'editor (remoto) al documento unito. Solleva WGEditorNonSupportato se non si sa come.</summary>
    Public Shared Function Differenza(remoto As WGEditorRemoto, unito As WGEstatoDoc, stili As Dictionary(Of String, String), idPerNome As Func(Of String, String), Optional sicuro As Boolean = False) As WGEditorOperazioni
        Dim res As New WGEditorOperazioni()
        Dim cx As New Contesto() With {.Stili = stili, .IdPerNome = idPerNome, .Ops = res.Operazioni, .Sicuro = sicuro}
        res.JsonDopo = DifferenzaElenco(cx, remoto.Stato.Elementi, remoto.Json, unito.Elementi, remoto.Stato.Media, unito.Media, New List(Of Integer), remoto.Saltati)
        Return res
    End Function

    Private NotInheritable Class Contesto
        Public Stili As Dictionary(Of String, String)
        Public IdPerNome As Func(Of String, String)
        Public Ops As JArray
        Public Sicuro As Boolean
    End Class

    Private Shared Function Percorso(prefisso As List(Of Integer), k As Integer) As JArray
        Dim a As New JArray()
        For Each x As Integer In prefisso
            a.Add(x)
        Next
        a.Add(k)
        Return a
    End Function

    Private Shared Function Op(tipo As String, percorsoElemento As JArray) As JObject
        Dim o As New JObject()
        o("k") = tipo
        o("p") = percorsoElemento
        Return o
    End Function

    ' Dentro un contenitore (il corpo o una cella): da "a" (com'è ora nell'editor) a "b" (come deve essere). offset: gli elementi dell'editor
    ' che stanno prima del primo di "a". Restituisce i JSON degli elementi di b come saranno nell'editor.
    Private Shared Function DifferenzaElenco(cx As Contesto, a As List(Of DocElement), ja As List(Of JToken), b As List(Of DocElement), mediaA As Dictionary(Of String, Byte()), mediaB As Dictionary(Of String, Byte()), prefisso As List(Of Integer), offset As Integer) As List(Of JToken)
        Dim fa As List(Of String) = a.Select(Function(x) WGUnioneDocumento.Firma(x, mediaA)).ToList()
        Dim fb As List(Of String) = b.Select(Function(x) WGUnioneDocumento.Firma(x, mediaB)).ToList()
        Dim ta As List(Of String) = a.Select(Function(x) WGUnioneDocumento.TestoElemento(x)).ToList()
        Dim tb As List(Of String) = b.Select(Function(x) WGUnioneDocumento.TestoElemento(x)).ToList()
        Dim abbina As Integer() = WGUnioneDocumento.AbbinaConSomiglianza(fa, fb, ta, tb)
        For i As Integer = 0 To a.Count - 1
            If abbina(i) >= 0 AndAlso (TypeOf a(i) Is DocTable) <> (TypeOf b(abbina(i)) Is DocTable) Then abbina(i) = -1
        Next
        ' Tra due elementi riconosciuti, se da una parte e dall'altra restano lo stesso numero di elementi dello stesso tipo, sono gli stessi
        ' elementi modificati (si scrive in un paragrafo vuoto: il testo non somiglia più a quello di prima). Altrimenti ogni lettera
        ' toglierebbe e rifarebbe il paragrafo.
        Dim ultimoA As Integer = -1
        Dim ultimoB As Integer = -1
        For i As Integer = 0 To a.Count
            If i = a.Count OrElse abbina(i) >= 0 Then
                Dim fineA As Integer = i
                Dim fineB As Integer = If(i = a.Count, b.Count, abbina(i))
                If fineA - ultimoA = fineB - ultimoB Then
                    For k As Integer = 1 To fineA - ultimoA - 1
                        If abbina(ultimoA + k) < 0 AndAlso (TypeOf a(ultimoA + k) Is DocTable) = (TypeOf b(ultimoB + k) Is DocTable) Then abbina(ultimoA + k) = ultimoB + k
                    Next
                End If
                ultimoA = i
                ultimoB = fineB
            End If
        Next
        Dim abbinatoB As New HashSet(Of Integer)
        For i As Integer = 0 To a.Count - 1
            If abbina(i) >= 0 Then abbinatoB.Add(abbina(i))
        Next
        Dim esito(Math.Max(b.Count - 1, 0)) As JToken

        ' 1. togliere gli elementi che non ci sono più, partendo dal fondo
        For i As Integer = a.Count - 1 To 0 Step -1
            If abbina(i) < 0 Then cx.Ops.Add(Op("d", Percorso(prefisso, offset + i)))
        Next

        ' 2. aggiungere i nuovi, in ordine: ognuno va nella sua posizione finale
        For j As Integer = 0 To b.Count - 1
            If abbinatoB.Contains(j) Then Continue For
            Dim pb As DocParagraph = TryCast(b(j), DocParagraph)
            Dim tbj As DocTable = TryCast(b(j), DocTable)
            Dim nuovo As JObject
            If pb IsNot Nothing Then
                If pb.IsPageBreak Then Throw New WGEditorNonSupportato("è stata aggiunta un'interruzione di pagina.")
                If pb.IsListItem Then Throw New WGEditorNonSupportato("è stato aggiunto un elenco.")
                nuovo = WGEditorJson.ParagrafoAJson(pb, Nothing, Nothing, cx.Stili, cx.IdPerNome)
                Dim operazione As JObject = Op("i", Percorso(prefisso, offset + j))
                operazione("json") = nuovo.ToString(Newtonsoft.Json.Formatting.None)
                cx.Ops.Add(operazione)
                ImpostaStile(cx, pb, Percorso(prefisso, offset + j))
            ElseIf tbj IsNot Nothing Then
                If prefisso.Count > 0 Then Throw New WGEditorNonSupportato("è stata aggiunta una tabella dentro una cella.")
                nuovo = WGEditorJson.TabellaAJson(tbj, cx.Stili, cx.IdPerNome)
                Dim operazione As JObject = Op("i", Percorso(prefisso, offset + j))
                operazione("json") = nuovo.ToString(Newtonsoft.Json.Formatting.None)
                cx.Ops.Add(operazione)
            Else
                Throw New WGEditorNonSupportato("elemento del documento non gestito.")
            End If
            esito(j) = nuovo
        Next

        ' 3. gli elementi che restano: il contenuto
        For i As Integer = 0 To a.Count - 1
            If abbina(i) < 0 Then Continue For
            Dim j As Integer = abbina(i)
            Dim posizione As Integer = offset + j
            Dim pa As DocParagraph = TryCast(a(i), DocParagraph)
            Dim pb As DocParagraph = TryCast(b(j), DocParagraph)
            If pa IsNot Nothing AndAlso pb IsNot Nothing Then
                esito(j) = DifferenzaParagrafo(cx, pa, TryCast(ja(i), JObject), pb, Percorso(prefisso, posizione))
            Else
                esito(j) = DifferenzaTabella(cx, DirectCast(a(i), DocTable), TryCast(ja(i), JObject), DirectCast(b(j), DocTable), mediaA, mediaB, prefisso, posizione)
            End If
        Next
        Return esito.Take(b.Count).ToList()
    End Function

    Private Shared Function NomeStile(p As DocParagraph) As String
        Return If(p.HeadingLevel > 0, "Heading " & p.HeadingLevel.ToString(Globalization.CultureInfo.InvariantCulture), "")
    End Function

    ' Se lo stile titolo non ha un id nel JSON dell'editor (stile mai usato), lo si imposta con il nome dopo aver messo il paragrafo.
    Private Shared Sub ImpostaStile(cx As Contesto, pb As DocParagraph, percorso As JArray)
        Dim nome As String = NomeStile(pb)
        If nome = "" OrElse cx.IdPerNome(nome) <> "" Then Return
        Dim o As JObject = Op("s", percorso)
        o("nome") = nome
        cx.Ops.Add(o)
    End Sub

    Private Shared Function EquivalenteProprieta(pa As DocParagraph, pb As DocParagraph) As Boolean
        Dim da As Dictionary(Of String, Object) = WGEoProp.DaParagrafo(pa)
        Dim db As Dictionary(Of String, Object) = WGEoProp.DaParagrafo(pb)
        da.Remove(WGEoProp.Elenco)
        db.Remove(WGEoProp.Elenco)
        For Each kv As KeyValuePair(Of String, Object) In da
            Dim v As Object = Nothing
            If Not db.TryGetValue(kv.Key, v) OrElse Not WGEoProp.Uguali(kv.Value, v) Then Return False
        Next
        Return True
    End Function

    ' Un paragrafo che c'è da una parte e dall'altra: niente se uguale, la sola parte di testo cambiata se si può, altrimenti tutto il paragrafo.
    Private Shared Function DifferenzaParagrafo(cx As Contesto, pa As DocParagraph, ja As JObject, pb As DocParagraph, percorso As JArray) As JToken
        Dim firmaA As String = WGUnioneDocumento.Firma(pa, Nothing)
        Dim firmaB As String = WGUnioneDocumento.Firma(pb, Nothing)
        If firmaA = firmaB AndAlso ja IsNot Nothing Then Return ja
        If pa.IsPageBreak <> pb.IsPageBreak Then Throw New WGEditorNonSupportato("è stata aggiunta o tolta un'interruzione di pagina.")
        If pa.IsListItem <> pb.IsListItem Then Throw New WGEditorNonSupportato("è stato cambiato un elenco.")
        Dim testoA As String = pa.GetText()
        Dim testoB As String = pb.GetText()
        Dim proprietaUguali As Boolean = EquivalenteProprieta(pa, pb)
        Dim chiaviA As List(Of String) = WGEditorJson.ChiaviCaratteri(pa)
        Dim chiaviB As List(Of String) = WGEditorJson.ChiaviCaratteri(pb)
        Dim generato As JObject = Nothing
        If proprietaUguali Then
            Dim inizio, fineV, fineN As Integer
            WGTestoParagrafo.Differenza(testoA, testoB, inizio, fineV, fineN)
            If testoA = testoB AndAlso chiaviA.SequenceEqual(chiaviB) Then
                ' differenze che l'editor non conosce: niente da mandare
                Return If(ja IsNot Nothing, ja, WGEditorJson.ParagrafoAJson(pb, Nothing, Nothing, cx.Stili, cx.IdPerNome))
            End If
            Dim fattibile As Boolean = chiaviA.Count = testoA.Length AndAlso chiaviB.Count = testoB.Length
            If fattibile Then
                For k As Integer = 0 To inizio - 1
                    If chiaviA(k) <> chiaviB(k) Then fattibile = False
                Next
                For k As Integer = 0 To testoA.Length - fineV - 1
                    If chiaviA(fineV + k) <> chiaviB(fineN + k) Then fattibile = False
                Next
                If fattibile AndAlso fineN > inizio Then
                    Dim rif As String = Nothing
                    If inizio > 0 Then
                        rif = chiaviA(inizio - 1)
                    ElseIf fineV < chiaviA.Count Then
                        rif = chiaviA(fineV)
                    ElseIf chiaviA.Count > 0 Then
                        rif = chiaviA(0)
                    End If
                    If rif IsNot Nothing Then
                        For k As Integer = inizio To fineN - 1
                            If chiaviB(k) <> rif Then fattibile = False
                        Next
                    End If
                End If
            End If
            If fattibile AndAlso ja IsNot Nothing AndAlso WGEditorJson.TestoModificabile(ja) AndAlso Not cx.Sicuro Then
                Dim t As JObject = Op("t", percorso)
                t("da") = inizio
                t("a") = fineV
                t("s") = If(fineN > inizio, testoB.Substring(inizio, fineN - inizio), "")
                cx.Ops.Add(t)
                Return WGEditorJson.ParagrafoAJson(pb, ja, pa, cx.Stili, cx.IdPerNome)
            End If
        End If
        ' Solo la formattazione dei caratteri è cambiata (stesso testo, stesse proprietà del paragrafo): si formatta solo l'intervallo.
        If proprietaUguali AndAlso testoA = testoB AndAlso ja IsNot Nothing AndAlso WGEditorJson.TestoModificabile(ja) AndAlso Not cx.Sicuro AndAlso FormatoMirato(cx, pa, pb, percorso) Then
            Return WGEditorJson.ParagrafoAJson(pb, ja, pa, cx.Stili, cx.IdPerNome)
        End If
        ' Cambiata la formattazione in altri modi: si rimpiazza tutto il paragrafo (non se contiene collegamenti, immagini...: si perderebbero).
        If ja IsNot Nothing AndAlso WGEditorJson.Protetto(ja) Then Throw New WGEditorNonSupportato("è stato cambiato un paragrafo che contiene collegamenti, immagini o altri elementi.")
        generato = WGEditorJson.ParagrafoAJson(pb, ja, pa, cx.Stili, cx.IdPerNome)
        Dim rimpiazzo As JObject = Op("r", percorso)
        rimpiazzo("json") = generato.ToString(Newtonsoft.Json.Formatting.None)
        cx.Ops.Add(rimpiazzo)
        ImpostaStile(cx, pb, percorso)
        Return generato
    End Function

    ' Le proprietà di ogni carattere (come WGEoProp.DaRun) per un paragrafo senza immagini.
    Private Shared Function ProprietaPerCarattere(p As DocParagraph) As List(Of Dictionary(Of String, Object))
        Dim l As New List(Of Dictionary(Of String, Object))
        For Each r As DocRun In p.Runs
            If r Is Nothing OrElse r.IsImage OrElse r.Text Is Nothing Then Continue For
            Dim d As Dictionary(Of String, Object) = WGEoProp.DaRun(r)
            For i As Integer = 1 To r.Text.Length
                l.Add(d)
            Next
        Next
        Return l
    End Function

    Private Shared Function Rgb3(v As Object) As JArray
        Dim n As Integer = CInt(v)
        Return New JArray((n >> 16) And 255, (n >> 8) And 255, n And 255)
    End Function

    ' Aggiunge le operazioni di formattazione per gli intervalli di caratteri che WinGabriel ha cambiato. Falso (e niente aggiunto) se qualche cambio non si può
    ' esprimere così (evidenziatore, collegamenti...): allora si rimpiazza il paragrafo.
    Private Shared Function FormatoMirato(cx As Contesto, pa As DocParagraph, pb As DocParagraph, percorso As JArray) As Boolean
        Dim ca As List(Of Dictionary(Of String, Object)) = ProprietaPerCarattere(pa)
        Dim cb As List(Of Dictionary(Of String, Object)) = ProprietaPerCarattere(pb)
        If ca.Count <> cb.Count OrElse ca.Count = 0 Then Return False
        Dim gestite As String() = {WGEoProp.Grassetto, WGEoProp.Corsivo, WGEoProp.Sottolineato, WGEoProp.Barrato, WGEoProp.Maiuscolo, WGEoProp.MaiuscolettoP, WGEoProp.Grandezza, WGEoProp.Colore, WGEoProp.Carattere, WGEoProp.ApiceDeponente}
        Dim nuove As New List(Of JObject)
        For k As Integer = 0 To ca.Count - 1
            For Each chiave As String In ca(k).Keys
                If chiave = WGEoProp.Collegamento Then Continue For
                Dim vb As Object = Nothing
                If Not cb(k).TryGetValue(chiave, vb) Then Continue For
                If WGEoProp.Uguali(ca(k)(chiave), vb) Then Continue For
                If Not gestite.Contains(chiave) Then Return False
            Next
        Next
        For Each chiave As String In gestite
            Dim i As Integer = 0
            While i < ca.Count
                Dim va As Object = Nothing
                Dim vb As Object = Nothing
                If Not (ca(i).TryGetValue(chiave, va) AndAlso cb(i).TryGetValue(chiave, vb)) OrElse WGEoProp.Uguali(va, vb) Then
                    i += 1
                    Continue While
                End If
                Dim j As Integer = i + 1
                While j < ca.Count
                    Dim va2 As Object = Nothing
                    Dim vb2 As Object = Nothing
                    If Not (ca(j).TryGetValue(chiave, va2) AndAlso cb(j).TryGetValue(chiave, vb2)) OrElse WGEoProp.Uguali(va2, vb2) OrElse Not WGEoProp.Uguali(vb, vb2) Then Exit While
                    j += 1
                End While
                Dim o As JObject = Op("f", percorso)
                o("da") = i
                o("a") = j
                Dim pr As New JObject()
                Select Case chiave
                    Case WGEoProp.Grassetto : pr("b") = CBool(vb)
                    Case WGEoProp.Corsivo : pr("i") = CBool(vb)
                    Case WGEoProp.Sottolineato : pr("u") = CBool(vb)
                    Case WGEoProp.Barrato : pr("strike") = CBool(vb)
                    Case WGEoProp.Maiuscolo : pr("caps") = CBool(vb)
                    Case WGEoProp.MaiuscolettoP : pr("smallcaps") = CBool(vb)
                    Case WGEoProp.Grandezza : pr("sz") = CInt(Math.Round(CDbl(vb) * 2.0))
                    Case WGEoProp.Colore : pr("color") = If(CInt(vb) = 0, JValue.CreateNull(), DirectCast(Rgb3(vb), JToken))
                    Case WGEoProp.Carattere : pr("font") = CStr(vb)
                    Case WGEoProp.ApiceDeponente : pr("va") = If(CInt(vb) = 1, "superscript", If(CInt(vb) = 2, "subscript", "baseline"))
                End Select
                o("pr") = pr
                nuove.Add(o)
                i = j
            End While
        Next
        If nuove.Count = 0 Then Return False
        For Each o As JObject In nuove
            cx.Ops.Add(o)
        Next
        Return True
    End Function

    Private Shared Function ProprietaCella(c As DocTableCell) As String
        Return c.ColSpan & "|" & c.RowSpan & "|" & c.ShadingColorHex & "|" & c.WidthTwips & "|" & c.IsHeader
    End Function

    ' Il testo di una riga e di una colonna, per riconoscerle.
    Private Shared Function TestoRiga(r As DocTableRow) As String
        Return String.Join(ChrW(9), r.Cells.Select(Function(c) String.Join(ChrW(10), c.Paragraphs.Select(Function(p) p.GetText()))))
    End Function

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

    Private Shared Function ParagrafoVuoto() As DocParagraph
        Return New DocParagraph() With {.Runs = New List(Of DocRun) From {New DocRun() With {.Text = ""}}}
    End Function

    ' Una cella vuota (come l'editor ne crea una nuova) fatta a partire da una cella del JSON.
    Private Shared Function CellaVuotaJson(modello As JObject, cx As Contesto) As JObject
        Dim c As JObject = DirectCast(modello.DeepClone(), JObject)
        Dim dc As JObject = TryCast(c("content"), JObject)
        If dc IsNot Nothing Then dc("content") = New JArray(WGEditorJson.ParagrafoAJson(ParagrafoVuoto(), Nothing, Nothing, cx.Stili, cx.IdPerNome))
        c.Remove("id")
        Return c
    End Function

    Private Shared Function RimpiazzaTabella(cx As Contesto, b As DocTable, ja As JObject, prefisso As List(Of Integer), posizione As Integer) As JToken
        Dim nuova As JObject = WGEditorJson.TabellaAJson(b, cx.Stili, cx.IdPerNome, ja)
        Dim o As JObject = Op("r", Percorso(prefisso, posizione))
        o("json") = nuova.ToString(Newtonsoft.Json.Formatting.None)
        cx.Ops.Add(o)
        Return nuova
    End Function

    ' Una tabella che c'è da una parte e dall'altra: righe e colonne aggiunte o tolte si mandano come tali (la tabella resta quella, con la sua
    ' formattazione), poi si confronta il contenuto delle celle; se la forma è cambiata in altri modi si rimpiazza la tabella.
    Private Shared Function DifferenzaTabella(cx As Contesto, a As DocTable, ja As JObject, b As DocTable, mediaA As Dictionary(Of String, Byte()), mediaB As Dictionary(Of String, Byte()), prefisso As List(Of Integer), posizione As Integer) As JToken
        If ja Is Nothing OrElse prefisso.Count > 0 OrElse a.Rows.Count = 0 OrElse b.Rows.Count = 0 Then Return RimpiazzaTabella(cx, b, ja, prefisso, posizione)
        Dim colA As Integer = a.Rows(0).Cells.Count
        Dim colB As Integer = b.Rows(0).Cells.Count
        If cx.Sicuro Then Return RimpiazzaTabella(cx, b, ja, prefisso, posizione)
        Dim conUnite As Boolean = a.Rows.Any(Function(r) r.Cells.Any(Function(c) c.ColSpan <> 1 OrElse c.RowSpan <> 1)) OrElse b.Rows.Any(Function(r) r.Cells.Any(Function(c) c.ColSpan <> 1 OrElse c.RowSpan <> 1))
        Dim formaA As List(Of String) = a.Rows.Select(Function(r) String.Join(",", r.Cells.Select(Function(c) c.ColSpan & "x" & c.RowSpan))).ToList()
        Dim formaB As List(Of String) = b.Rows.Select(Function(r) String.Join(",", r.Cells.Select(Function(c) c.ColSpan & "x" & c.RowSpan))).ToList()
        If conUnite Then
            ' tabella con celle unite: si cambia solo il contenuto delle celle; righe e colonne aggiunte o tolte non si sanno mandare
            If Not formaA.SequenceEqual(formaB) Then Throw New WGEditorNonSupportato("è stata cambiata la forma di una tabella con celle unite.")
        ElseIf a.Rows.Any(Function(r) r.Cells.Count <> colA) OrElse b.Rows.Any(Function(r) r.Cells.Count <> colB) Then
            Return RimpiazzaTabella(cx, b, ja, prefisso, posizione)
        End If
        Dim righeJ As List(Of JObject) = WGEditorJson.Righe(ja)
        If righeJ.Count <> a.Rows.Count Then Return RimpiazzaTabella(cx, b, ja, prefisso, posizione)
        For ri As Integer = 0 To righeJ.Count - 1
            If WGEditorJson.Celle(righeJ(ri)).Count <> a.Rows(ri).Cells.Count Then Return RimpiazzaTabella(cx, b, ja, prefisso, posizione)
        Next
        ' lo sfondo delle celle deve essere lo stesso, altrimenti si rimpiazza
        If colA = colB Then
            For i As Integer = 0 To Math.Min(a.Rows.Count, b.Rows.Count) - 1
                For c As Integer = 0 To colA - 1
                    If a.Rows(i).Cells(c).ShadingColorHex <> b.Rows(i).Cells(c).ShadingColorHex OrElse a.Rows(i).Cells(c).IsHeader <> b.Rows(i).Cells(c).IsHeader Then Return RimpiazzaTabella(cx, b, ja, prefisso, posizione)
                Next
            Next
        End If
        Dim copia As JObject = DirectCast(ja.DeepClone(), JObject)
        Dim contenuto As JArray = DirectCast(copia("content"), JArray)
        Dim attuale As DocTable = DirectCast(a.Clone(), DocTable)

        ' 1. una colonna in più o in meno (le righe restano le stesse)
        If colB <> colA Then
            If Math.Abs(colB - colA) <> 1 OrElse a.Rows.Count <> b.Rows.Count Then Return RimpiazzaTabella(cx, b, ja, prefisso, posizione)
            Dim aggiunta As Boolean = colB > colA
            Dim k As Integer = PosizioneColonnaDiversa(a, b, aggiunta)
            If k < 0 Then Return RimpiazzaTabella(cx, b, ja, prefisso, posizione)
            Dim oc As JObject = Op(If(aggiunta, "ac", "dc"), Percorso(prefisso, posizione))
            oc("c") = If(aggiunta, Math.Max(k - 1, 0), k)
            oc("prima") = (aggiunta AndAlso k = 0)
            cx.Ops.Add(oc)
            Dim griglia As JArray = TryCast(copia("tblGrid"), JArray)
            For Each riga As JObject In WGEditorJson.Righe(copia)
                Dim celle As JArray = DirectCast(riga("content"), JArray)
                If aggiunta Then
                    celle.Insert(k, CellaVuotaJson(DirectCast(celle(Math.Min(Math.Max(k - 1, 0), celle.Count - 1)), JObject), cx))
                Else
                    celle.RemoveAt(k)
                End If
            Next
            If griglia IsNot Nothing AndAlso griglia.Count > 0 Then
                If aggiunta Then
                    griglia.Insert(k, griglia(Math.Min(Math.Max(k - 1, 0), griglia.Count - 1)).DeepClone())
                ElseIf k < griglia.Count Then
                    griglia.RemoveAt(k)
                End If
            End If
            For Each r As DocTableRow In attuale.Rows
                If aggiunta Then
                    Dim nuovaCella As DocTableCell = r.Cells(Math.Min(Math.Max(k - 1, 0), r.Cells.Count - 1)).Clone()
                    nuovaCella.Paragraphs = New List(Of DocParagraph) From {ParagrafoVuoto()}
                    r.Cells.Insert(k, nuovaCella)
                ElseIf k < r.Cells.Count Then
                    r.Cells.RemoveAt(k)
                End If
            Next
        End If

        ' 2. righe tolte o aggiunte
        Dim ra As List(Of String) = attuale.Rows.Select(Function(r) TestoRiga(r)).ToList()
        Dim rb As List(Of String) = b.Rows.Select(Function(r) TestoRiga(r)).ToList()
        Dim abbina As Integer() = If(conUnite, Enumerable.Range(0, attuale.Rows.Count).ToArray(), WGUnioneDocumento.AbbinaConSomiglianza(ra, rb, ra, rb))
        Dim ultimoA As Integer = -1
        Dim ultimoB As Integer = -1
        For i As Integer = 0 To attuale.Rows.Count
            If i = attuale.Rows.Count OrElse abbina(i) >= 0 Then
                Dim fineA As Integer = i
                Dim fineB As Integer = If(i = attuale.Rows.Count, b.Rows.Count, abbina(i))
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
        For i As Integer = 0 To attuale.Rows.Count - 1
            If abbina(i) >= 0 Then abbinatoB.Add(abbina(i))
        Next
        If abbinatoB.Count = 0 Then Return RimpiazzaTabella(cx, b, ja, prefisso, posizione)
        ' le righe che non ci sono più, dal fondo
        Dim restantiJ As New Dictionary(Of Integer, JToken)
        For i As Integer = attuale.Rows.Count - 1 To 0 Step -1
            If abbina(i) >= 0 Then Continue For
            Dim od As JObject = Op("dr", Percorso(prefisso, posizione))
            od("r") = i
            cx.Ops.Add(od)
        Next
        For i As Integer = 0 To attuale.Rows.Count - 1
            If abbina(i) >= 0 Then restantiJ(abbina(i)) = contenuto(i)
        Next
        ' la sequenza finale, nell'ordine di b: le righe che restano e le nuove (una riga nuova si aggiunge dopo la precedente di b)
        Dim seq As New JArray()
        Dim lati As New List(Of DocTableRow)
        For j As Integer = 0 To b.Rows.Count - 1
            If abbinatoB.Contains(j) Then
                seq.Add(restantiJ(j))
                lati.Add(attuale.Rows(Array.IndexOf(abbina, j)))
            Else
                Dim oa As JObject = Op("ar", Percorso(prefisso, posizione))
                oa("r") = Math.Max(j - 1, 0)
                oa("prima") = (j = 0)
                cx.Ops.Add(oa)
                Dim modelloRiga As JObject = DirectCast(If(seq.Count > 0, seq(seq.Count - 1), restantiJ.First().Value), JObject)
                Dim nr As JObject = DirectCast(modelloRiga.DeepClone(), JObject)
                Dim celleNr As JArray = DirectCast(nr("content"), JArray)
                For ci As Integer = 0 To celleNr.Count - 1
                    celleNr(ci) = CellaVuotaJson(DirectCast(celleNr(ci), JObject), cx)
                Next
                seq.Add(nr)
                Dim vuota As New DocTableRow()
                For ci As Integer = 0 To colB - 1
                    vuota.Cells.Add(New DocTableCell() With {.Paragraphs = New List(Of DocParagraph) From {ParagrafoVuoto()}})
                Next
                lati.Add(vuota)
            End If
        Next
        copia("content") = seq
        ' 3. il contenuto delle celle
        Dim righeFinali As List(Of JObject) = WGEditorJson.Righe(copia)
        For j As Integer = 0 To b.Rows.Count - 1
            Dim celleJ As List(Of JObject) = WGEditorJson.Celle(righeFinali(j))
            For c As Integer = 0 To celleJ.Count - 1
                Dim cj As JObject = celleJ(c)
                Dim paragrafiJ As List(Of JToken) = WGEditorJson.ParagrafiDiCella(cj)
                Dim pa As List(Of DocElement) = lati(j).Cells(c).Paragraphs.Cast(Of DocElement).ToList()
                If paragrafiJ.Count <> pa.Count Then Throw New WGEditorNonSupportato("una cella ha un numero di paragrafi diverso da quello dell'editor.")
                Dim nuovoPrefisso As New List(Of Integer)(prefisso)
                nuovoPrefisso.Add(posizione)
                nuovoPrefisso.Add(j)
                nuovoPrefisso.Add(c)
                Dim dopo As List(Of JToken) = DifferenzaElenco(cx, pa, paragrafiJ, b.Rows(j).Cells(c).Paragraphs.Cast(Of DocElement).ToList(), mediaA, mediaB, nuovoPrefisso, 0)
                Dim dc As JObject = TryCast(cj("content"), JObject)
                If dc IsNot Nothing Then dc("content") = New JArray(dopo)
            Next
        Next
        Return copia
    End Function

End Class
