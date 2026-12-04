Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Text
Imports Newtonsoft.Json.Linq

' Una cosa che il documento dell'editor online ha e WinGabriel non sa rappresentare (un'immagine, un campo...): la sessione si sospende.
Friend NotInheritable Class WGEditorNonSupportato
    Inherits Exception
    Public Sub New(motivo As String)
        MyBase.New(motivo)
    End Sub
End Class

' Il documento dell'editor online com'è descritto dall'Office JS API (ToJSON) e le traduzioni da e verso i paragrafi di WinGabriel.
' Le proprietà si scambiano con lo stesso dizionario di WGEoProp (grassetto "b", grandezza "sz" in punti, colore RGB intero...).
Friend NotInheritable Class WGEditorJson

    Private Sub New()
    End Sub

    Private Const MmPerTwip As Double = 25.4 / 1440.0

    ' ---------- Lettura del documento ----------

    ''' <summary>Gli elementi del corpo (paragrafi e tabelle) del documento.</summary>
    Public Shared Function Elementi(radice As JObject) As List(Of JToken)
        Dim lista As New List(Of JToken)
        Dim contenuto As JArray = TryCast(radice("content"), JArray)
        If contenuto Is Nothing Then Return lista
        For Each t As JToken In contenuto
            lista.Add(t)
        Next
        Return lista
    End Function

    Public Shared Function Tipo(t As JToken) As String
        Dim o As JObject = TryCast(t, JObject)
        If o Is Nothing Then Return ""
        Dim v As JToken = o("type")
        Return If(v Is Nothing, "", CStr(v))
    End Function

    ' I run di un paragrafo (anche quelli dentro un collegamento); le cose che non si sanno rappresentare fanno sollevare WGEditorNonSupportato
    ' solo se "esigente", altrimenti si ignorano.
    Public Shared Function Run(p As JObject, esigente As Boolean) As List(Of JObject)
        Dim lista As New List(Of JObject)
        Dim contenuto As JArray = TryCast(p("content"), JArray)
        If contenuto Is Nothing Then Return lista
        For Each el As JToken In contenuto
            Dim o As JObject = TryCast(el, JObject)
            If o Is Nothing Then Continue For
            Select Case Tipo(o)
                Case "run"
                    lista.Add(o)
                Case "endRun"
                Case "hyperlink"
                    Dim dentro As JArray = TryCast(o("content"), JArray)
                    If dentro IsNot Nothing Then
                        For Each r2 As JToken In dentro
                            Dim ro As JObject = TryCast(r2, JObject)
                            If ro IsNot Nothing AndAlso Tipo(ro) = "run" Then lista.Add(ro)
                        Next
                    End If
                Case Else
                    ' un elemento che non si sa rappresentare (immagine, campo...): non fa parte del testo
            End Select
        Next
        Return lista
    End Function

    ''' <summary>Vero se il paragrafo contiene qualcosa che non si sa scrivere nell'editor (collegamenti, immagini, interruzioni di pagina, campi...):
    ''' si può leggere e si può cambiare il suo testo da fuori, ma non lo si può rimpiazzare senza perdere quelle cose.</summary>
    ''' <summary>Vero se il testo del paragrafo si può cambiare da fuori: contiene solo run (con testo, tabulazioni, a capo, interruzioni di pagina).</summary>
    Public Shared Function TestoModificabile(p As JObject) As Boolean
        Dim contenuto As JArray = TryCast(p("content"), JArray)
        If contenuto Is Nothing Then Return True
        For Each el As JToken In contenuto
            Dim o As JObject = TryCast(el, JObject)
            If o Is Nothing Then Continue For
            Dim t As String = Tipo(o)
            If t = "endRun" Then Continue For
            If t <> "run" Then Return False
            Dim c As JArray = TryCast(o("content"), JArray)
            If c Is Nothing Then Continue For
            For Each x As JToken In c
                If x.Type = JTokenType.String Then Continue For
                Dim xt As String = Tipo(TryCast(x, JObject))
                If xt <> "tab" AndAlso xt <> "break" Then Return False
            Next
        Next
        Return True
    End Function

    Public Shared Function Protetto(p As JObject) As Boolean
        Dim contenuto As JArray = TryCast(p("content"), JArray)
        If contenuto Is Nothing Then Return False
        For Each el As JToken In contenuto
            Dim o As JObject = TryCast(el, JObject)
            If o Is Nothing Then Continue For
            Dim t As String = Tipo(o)
            If t = "endRun" Then Continue For
            If t <> "run" Then Return True
            Dim c As JArray = TryCast(o("content"), JArray)
            If c Is Nothing Then Continue For
            For Each x As JToken In c
                If x.Type = JTokenType.String Then Continue For
                Dim xo As JObject = TryCast(x, JObject)
                Dim xt As String = Tipo(xo)
                If xt = "tab" Then Continue For
                If xt = "break" AndAlso xo("breakType") IsNot Nothing AndAlso CStr(xo("breakType")) = "textWrapping" Then Continue For
                Return True
            Next
        Next
        Return False
    End Function

    ' Il testo di un run: tabulazioni e a capo diventano i caratteri di WinGabriel.
    Public Shared Function TestoRun(r As JObject, esigente As Boolean) As String
        Dim sb As New StringBuilder()
        Dim contenuto As JArray = TryCast(r("content"), JArray)
        If contenuto Is Nothing Then Return ""
        For Each c As JToken In contenuto
            If c.Type = JTokenType.String Then
                sb.Append(CStr(c))
            Else
                Dim o As JObject = TryCast(c, JObject)
                Select Case Tipo(o)
                    Case "tab"
                        sb.Append(vbTab)
                    Case "break"
                        Dim bt As JToken = o("breakType")
                        If bt Is Nothing OrElse CStr(bt) = "textWrapping" Then sb.Append(ControlChars.Lf)
                    Case Else
                        ' non fa parte del testo
                End Select
            End If
        Next
        Return sb.ToString()
    End Function

    Public Shared Function TestoParagrafo(p As JObject, esigente As Boolean) As String
        Dim sb As New StringBuilder()
        For Each r As JObject In Run(p, esigente)
            sb.Append(TestoRun(r, esigente))
        Next
        Return sb.ToString()
    End Function

    ''' <summary>Il testo semplice di un elemento (paragrafo o tabella), per abbinare gli elementi.</summary>
    Public Shared Function TestoElemento(t As JToken) As String
        Dim o As JObject = TryCast(t, JObject)
        If o Is Nothing Then Return ""
        If Tipo(o) = "paragraph" Then Return TestoParagrafo(o, False).Trim()
        If Tipo(o) = "table" Then
            Dim sb As New StringBuilder()
            For Each p As JObject In ParagrafiDiTabella(o)
                sb.Append(TestoParagrafo(p, False))
                sb.Append(ChrW(9))
            Next
            Return sb.ToString().Trim()
        End If
        Return ""
    End Function

    Public Shared Function Righe(tab As JObject) As List(Of JObject)
        Dim l As New List(Of JObject)
        Dim c As JArray = TryCast(tab("content"), JArray)
        If c IsNot Nothing Then
            For Each r As JToken In c
                Dim ro As JObject = TryCast(r, JObject)
                If ro IsNot Nothing AndAlso Tipo(ro) = "tblRow" Then l.Add(ro)
            Next
        End If
        Return l
    End Function

    Public Shared Function Celle(riga As JObject) As List(Of JObject)
        Dim l As New List(Of JObject)
        Dim c As JArray = TryCast(riga("content"), JArray)
        If c IsNot Nothing Then
            For Each x As JToken In c
                Dim co As JObject = TryCast(x, JObject)
                If co IsNot Nothing AndAlso Tipo(co) = "tblCell" Then l.Add(co)
            Next
        End If
        Return l
    End Function

    ''' <summary>I paragrafi di una cella (l'elemento "docContent" dentro la cella).</summary>
    ''' <summary>Vero se la cella è unita ad altre (più colonne o più righe).</summary>
    Public Shared Function CellaUnita(cella As JObject) As Boolean
        Dim tcPr As JObject = TryCast(cella("tcPr"), JObject)
        If tcPr Is Nothing Then Return False
        Dim span As JToken = tcPr("gridSpan")
        If span IsNot Nothing AndAlso (span.Type = JTokenType.Integer OrElse span.Type = JTokenType.Float) AndAlso CDbl(span) > 1 Then Return True
        Dim vm As JToken = tcPr("vMerge")
        Return vm IsNot Nothing AndAlso vm.Type <> JTokenType.Null AndAlso String.Equals(CStr(vm), "continue", StringComparison.OrdinalIgnoreCase)
    End Function

    Public Shared Function ParagrafiDiCella(cella As JObject) As List(Of JToken)
        Dim l As New List(Of JToken)
        Dim dc As JObject = TryCast(cella("content"), JObject)
        If dc Is Nothing Then Return l
        Dim c As JArray = TryCast(dc("content"), JArray)
        If c IsNot Nothing Then
            For Each x As JToken In c
                l.Add(x)
            Next
        End If
        Return l
    End Function

    Public Shared Function ParagrafiDiTabella(tab As JObject) As List(Of JObject)
        Dim l As New List(Of JObject)
        For Each r As JObject In Righe(tab)
            For Each c As JObject In Celle(r)
                For Each p As JToken In ParagrafiDiCella(c)
                    Dim po As JObject = TryCast(p, JObject)
                    If po IsNot Nothing AndAlso Tipo(po) = "paragraph" Then l.Add(po)
                Next
            Next
        Next
        Return l
    End Function

    ' ---------- Proprietà ----------

    Private Shared Function Bool(o As JObject, nome As String) As Boolean
        Dim v As JToken = o(nome)
        If v Is Nothing OrElse v.Type = JTokenType.Null Then Return False
        If v.Type = JTokenType.Boolean Then Return CBool(v)
        Return True
    End Function

    Private Shared Function Rgb(o As JToken) As Integer
        Dim c As JObject = TryCast(o, JObject)
        If c Is Nothing Then Return -1
        Dim a As JToken = c("auto")
        If a IsNot Nothing AndAlso a.Type = JTokenType.Boolean AndAlso CBool(a) Then Return -1
        Return ((Intero(c, "r") And 255) << 16) Or ((Intero(c, "g") And 255) << 8) Or (Intero(c, "b") And 255)
    End Function

    Private Shared Function Intero(o As JObject, nome As String) As Integer
        Dim v As JToken = o(nome)
        If v Is Nothing OrElse v.Type = JTokenType.Null Then Return 0
        Return CInt(CDbl(v))
    End Function

    ''' <summary>Le proprietà di un run (rPr dell'API) nel dizionario di WinGabriel. Solo quelle presenti, più il "spento" delle booleane.</summary>
    Public Shared Function ProprietaRun(rPr As JObject) As Dictionary(Of String, Object)
        Dim d As New Dictionary(Of String, Object)
        d(WGEoProp.Grassetto) = (rPr IsNot Nothing AndAlso Bool(rPr, "b"))
        d(WGEoProp.Corsivo) = (rPr IsNot Nothing AndAlso Bool(rPr, "i"))
        d(WGEoProp.Sottolineato) = (rPr IsNot Nothing AndAlso Bool(rPr, "u"))
        d(WGEoProp.Barrato) = (rPr IsNot Nothing AndAlso Bool(rPr, "strike"))
        d(WGEoProp.Maiuscolo) = (rPr IsNot Nothing AndAlso Bool(rPr, "caps"))
        d(WGEoProp.MaiuscolettoP) = (rPr IsNot Nothing AndAlso Bool(rPr, "smallCaps"))
        Dim va As Integer = 0
        Dim evidenz As Integer = -1
        d(WGEoProp.Colore) = 0
        If rPr IsNot Nothing Then
            Dim v As JToken = rPr("vertAlign")
            If v IsNot Nothing Then
                If CStr(v) = "superscript" Then va = 1
                If CStr(v) = "subscript" Then va = 2
            End If
            If rPr("highlight") IsNot Nothing AndAlso rPr("highlight").Type = JTokenType.Object Then evidenz = Rgb(rPr("highlight"))
            Dim sz As JToken = rPr("sz")
            If sz IsNot Nothing AndAlso (sz.Type = JTokenType.Integer OrElse sz.Type = JTokenType.Float) Then d(WGEoProp.Grandezza) = CDbl(sz) / 2.0
            If rPr("color") IsNot Nothing Then
                Dim col As Integer = Rgb(rPr("color"))
                d(WGEoProp.Colore) = If(col < 0, 0, col)
            End If
            Dim rf As JObject = TryCast(rPr("rFonts"), JObject)
            If rf IsNot Nothing AndAlso rf("ascii") IsNot Nothing Then d(WGEoProp.Carattere) = CStr(rf("ascii"))
        End If
        d(WGEoProp.ApiceDeponente) = va
        d(WGEoProp.Evidenziatore) = evidenz
        Return d
    End Function

    Private Shared Function NumeroAllineamento(jc As String) As Integer
        Select Case If(jc, "").ToLowerInvariant()
            Case "center" : Return 2
            Case "end", "right" : Return 0
            Case "both", "justify" : Return 3
        End Select
        Return 1
    End Function

    ''' <summary>Le proprietà di un paragrafo (pPr dell'API) nel dizionario di WinGabriel.</summary>
    Public Shared Function ProprietaParagrafo(pPr As JObject, stili As Dictionary(Of String, String)) As Dictionary(Of String, Object)
        Dim d As New Dictionary(Of String, Object)
        Dim jc As String = ""
        Dim sinistro As Double = 0
        Dim prima As Double = 0
        Dim dopo As Double = 0
        Dim interlinea As Double = 1.0
        Dim stile As String = ""
        If pPr IsNot Nothing Then
            If pPr("jc") IsNot Nothing Then jc = CStr(pPr("jc"))
            Dim ind As JObject = TryCast(pPr("ind"), JObject)
            If ind IsNot Nothing AndAlso ind("left") IsNot Nothing Then sinistro = CDbl(ind("left")) * MmPerTwip
            Dim sp As JObject = TryCast(pPr("spacing"), JObject)
            If sp IsNot Nothing Then
                If sp("before") IsNot Nothing Then prima = CDbl(sp("before")) * MmPerTwip
                If sp("after") IsNot Nothing Then dopo = CDbl(sp("after")) * MmPerTwip
                Dim regola As String = If(sp("lineRule") IsNot Nothing, CStr(sp("lineRule")), "auto")
                If sp("line") IsNot Nothing AndAlso regola = "auto" Then interlinea = CDbl(sp("line")) / 240.0
            End If
            If pPr("pStyle") IsNot Nothing AndAlso stili IsNot Nothing Then
                Dim nome As String = Nothing
                If stili.TryGetValue(CStr(pPr("pStyle")), nome) AndAlso nome.StartsWith("Heading ", StringComparison.OrdinalIgnoreCase) Then stile = "Heading" & nome.Substring(8).Trim()
            End If
        End If
        d(WGEoProp.Allineamento) = NumeroAllineamento(jc)
        d(WGEoProp.RientroSinistro) = Math.Round(sinistro, 3)
        d(WGEoProp.SpazioPrima) = Math.Round(prima, 3)
        d(WGEoProp.SpazioDopo) = Math.Round(dopo, 3)
        d(WGEoProp.Interlinea) = Math.Round(interlinea, 3)
        d(WGEoProp.TieniInsieme) = (pPr IsNot Nothing AndAlso Bool(pPr, "keepLines"))
        d(WGEoProp.TieniConSuccessivo) = (pPr IsNot Nothing AndAlso Bool(pPr, "keepNext"))
        d(WGEoProp.SaltoPaginaPrima) = (pPr IsNot Nothing AndAlso Bool(pPr, "pageBreakBefore"))
        d(WGEoProp.Stile) = stile
        Return d
    End Function

    Public Shared Function Firma(d As Dictionary(Of String, Object)) As String
        Dim sb As New StringBuilder()
        For Each k As String In d.Keys.OrderBy(Function(x) x, StringComparer.Ordinal)
            sb.Append(k).Append("=").Append(Convert.ToString(d(k), CultureInfo.InvariantCulture)).Append(";")
        Next
        Return sb.ToString()
    End Function

    ''' <summary>Per ogni carattere del paragrafo le proprietà del suo run.</summary>
    Public Shared Function ProprietaCaratteri(p As JObject) As List(Of Dictionary(Of String, Object))
        Dim l As New List(Of Dictionary(Of String, Object))
        For Each r As JObject In Run(p, False)
            Dim n As Integer = TestoRun(r, False).Length
            If n = 0 Then Continue For
            Dim pr As Dictionary(Of String, Object) = ProprietaRun(TryCast(r("rPr"), JObject))
            For i As Integer = 1 To n
                l.Add(pr)
            Next
        Next
        Return l
    End Function

    ' ---------- Dall'editor ai paragrafi di WinGabriel ----------

    ' Il paragrafo di WinGabriel che corrisponde a un paragrafo dell'editor: quello dell'ultima versione sincronizzata (bd) con il testo e le
    ' proprietà cambiate dall'ultima volta (bj -> nj). Senza paragrafo di partenza si costruisce da zero. primoGiro: il precedente (bj) è lo stesso
    ' paragrafo e si prende soltanto il testo.
    Public Shared Function ParagrafoDaJson(nj As JObject, bj As JObject, bd As DocParagraph, stili As Dictionary(Of String, String)) As DocParagraph
        Dim testo As String = TestoParagrafo(nj, True)
        Dim propsN As List(Of Dictionary(Of String, Object)) = ProprietaCaratteri(nj)
        Dim parN As Dictionary(Of String, Object) = ProprietaParagrafo(TryCast(nj("pPr"), JObject), stili)
        Dim p As DocParagraph
        If bd Is Nothing Then
            p = New DocParagraph()
            p.Runs.Add(New DocRun() With {.Text = ""})
            WGTestoParagrafo.Applica(p, testo)
            WGEoProp.ApplicaAParagrafo(p, parN)
            ApplicaFormatoCaratteri(p, propsN, Nothing)
            Return p
        End If
        p = DirectCast(bd.Clone(), DocParagraph)
        If p.GetText() <> testo Then WGTestoParagrafo.Applica(p, testo)
        If bj Is Nothing Then Return p
        Dim parB As Dictionary(Of String, Object) = ProprietaParagrafo(TryCast(bj("pPr"), JObject), stili)
        Dim cambiate As New Dictionary(Of String, Object)
        For Each kv As KeyValuePair(Of String, Object) In parN
            Dim vecchio As Object = Nothing
            If Not parB.TryGetValue(kv.Key, vecchio) OrElse Not WGEoProp.Uguali(vecchio, kv.Value) Then cambiate(kv.Key) = kv.Value
        Next
        If cambiate.Count > 0 Then WGEoProp.ApplicaAParagrafo(p, cambiate)
        Dim testoB As String = TestoParagrafo(bj, False)
        Dim propsB As List(Of Dictionary(Of String, Object)) = ProprietaCaratteri(bj)
        ApplicaFormatoCaratteri(p, propsN, New Tuple(Of String, String, List(Of Dictionary(Of String, Object)))(testoB, testo, propsB))
        Return p
    End Function

    ' Applica ai caratteri di p le proprietà che sono cambiate rispetto alla versione precedente (propsB). Senza versione precedente, tutte.
    Private Shared Sub ApplicaFormatoCaratteri(p As DocParagraph, propsN As List(Of Dictionary(Of String, Object)), prec As Tuple(Of String, String, List(Of Dictionary(Of String, Object))))
        Dim n As Integer = propsN.Count
        If n = 0 Then Return
        Dim inizio, fineV, fineN As Integer
        If prec IsNot Nothing Then WGTestoParagrafo.Differenza(prec.Item1, prec.Item2, inizio, fineV, fineN)
        Dim k As Integer = 0
        While k < n
            Dim delta As Dictionary(Of String, Object) = DeltaCarattere(k, propsN, prec, inizio, fineV, fineN)
            Dim sigla As String = If(delta Is Nothing, "", Firma(delta))
            Dim j As Integer = k + 1
            While j < n
                Dim d2 As Dictionary(Of String, Object) = DeltaCarattere(j, propsN, prec, inizio, fineV, fineN)
                If (If(d2 Is Nothing, "", Firma(d2))) <> sigla Then Exit While
                j += 1
            End While
            If delta IsNot Nothing AndAlso delta.Count > 0 Then WGTestoParagrafo.ApplicaFormato(p, k, j, delta)
            k = j
        End While
    End Sub

    ' Le proprietà da applicare al carattere k (nuovo testo): tutte se non c'è una versione precedente, altrimenti quelle diverse dal carattere
    ' corrispondente della versione precedente (o, per un carattere scritto adesso, dal carattere che lo precede).
    Private Shared Function DeltaCarattere(k As Integer, propsN As List(Of Dictionary(Of String, Object)), prec As Tuple(Of String, String, List(Of Dictionary(Of String, Object))), inizio As Integer, fineV As Integer, fineN As Integer) As Dictionary(Of String, Object)
        Dim attuale As Dictionary(Of String, Object) = propsN(k)
        If prec Is Nothing Then Return attuale
        Dim propsB As List(Of Dictionary(Of String, Object)) = prec.Item3
        If propsB.Count = 0 Then Return attuale
        Dim rif As Integer
        If k < inizio Then
            rif = k
        ElseIf k >= fineN Then
            rif = k + (fineV - fineN)
        Else
            rif = Math.Max(inizio - 1, 0)
        End If
        If rif >= propsB.Count Then rif = propsB.Count - 1
        If rif < 0 Then Return attuale
        Dim prima As Dictionary(Of String, Object) = propsB(rif)
        Dim cambiate As New Dictionary(Of String, Object)
        For Each kv As KeyValuePair(Of String, Object) In attuale
            Dim v As Object = Nothing
            If Not prima.TryGetValue(kv.Key, v) OrElse Not WGEoProp.Uguali(v, kv.Value) Then cambiate(kv.Key) = kv.Value
        Next
        Return cambiate
    End Function

    ' ---------- Dai paragrafi di WinGabriel all'editor ----------

    Private Shared Function NuovoParagrafoJson() As JObject
        Return JObject.Parse("{""bFromDocument"":true,""pPr"":{""bFromDocument"":true,""type"":""paraPr""},""rPr"":{""bFromDocument"":true,""type"":""textPr""},""content"":[],""changes"":[],""type"":""paragraph""}")
    End Function

    Private Shared Function RunJson(rPr As JObject, testo As String) As JObject
        Dim r As JObject = JObject.Parse("{""bFromDocument"":true,""rPr"":{},""content"":[],""footnotes"":[],""endnotes"":[],""reviewType"":""common"",""type"":""run""}")
        Dim pr As JObject = If(rPr IsNot Nothing, DirectCast(rPr.DeepClone(), JObject), New JObject())
        pr("bFromDocument") = True
        pr("type") = "textPr"
        r("rPr") = pr
        Dim c As JArray = DirectCast(r("content"), JArray)
        Dim sb As New StringBuilder()
        For Each ch As Char In testo
            If ch = vbTab OrElse ch = ControlChars.Lf OrElse ch = ControlChars.Cr Then
                If sb.Length > 0 Then
                    c.Add(sb.ToString())
                    sb.Clear()
                End If
                If ch = vbTab Then
                    c.Add(New JObject(New JProperty("type", "tab")))
                ElseIf ch = ControlChars.Lf Then
                    c.Add(New JObject(New JProperty("type", "break"), New JProperty("breakType", "textWrapping")))
                End If
            Else
                sb.Append(ch)
            End If
        Next
        If sb.Length > 0 Then c.Add(sb.ToString())
        Return r
    End Function

    Private Shared Function RprDaRun(r As DocRun) As JObject
        Dim o As New JObject()
        If r.Bold Then o("b") = True
        If r.Italic Then o("i") = True
        If r.Underline Then o("u") = True
        If r.Strikethrough Then o("strike") = True
        If r.AllCaps Then o("caps") = True
        If r.SmallCaps Then o("smallCaps") = True
        If r.IsSuperscript Then o("vertAlign") = "superscript"
        If r.IsSubscript Then o("vertAlign") = "subscript"
        o("sz") = CInt(Math.Round(r.FontSize * 2.0F))
        Dim colore As String = WGWordUtils.ConvertNameColorToHex(r.ColorHex)
        If colore <> "auto" AndAlso colore <> "000000" Then o("color") = ColoreJson(colore)
        If Not String.IsNullOrEmpty(r.HighlightColorHex) AndAlso r.HighlightColorHex <> "Nessuno" Then
            Dim hl As String = WGWordUtils.ConvertNameColorToHex(r.HighlightColorHex)
            If hl <> "auto" Then o("highlight") = ColoreJson(hl)
        End If
        If Not String.IsNullOrEmpty(r.FontFamily) Then
            o("rFonts") = New JObject(New JProperty("ascii", r.FontFamily), New JProperty("cs", r.FontFamily), New JProperty("eastAsia", r.FontFamily), New JProperty("hAnsi", r.FontFamily))
        End If
        Return o
    End Function

    Private Shared Function ColoreJson(hex As String) As JObject
        Dim v As Integer = Convert.ToInt32(hex, 16)
        Return New JObject(New JProperty("auto", False), New JProperty("r", (v >> 16) And 255), New JProperty("g", (v >> 8) And 255), New JProperty("b", v And 255))
    End Function

    ''' <summary>
    ''' Il paragrafo di WinGabriel come lo vuole l'API (FromJSON). modello: il paragrafo com'è ora nell'editor (se c'è), di cui si tengono le proprietà
    ''' di paragrafo non gestite da WinGabriel e quelle dei caratteri che WinGabriel non ha cambiato; remoto: lo stesso paragrafo com'è ora nell'editor
    ''' visto da WinGabriel (per riconoscere i caratteri che non sono cambiati).
    ''' </summary>
    Public Shared Function ParagrafoAJson(p As DocParagraph, modello As JObject, remoto As DocParagraph, Optional stili As Dictionary(Of String, String) = Nothing, Optional idPerNome As Func(Of String, String) = Nothing) As JObject
        Dim j As JObject = If(modello IsNot Nothing, DirectCast(modello.DeepClone(), JObject), NuovoParagrafoJson())
        Dim pPr As JObject = TryCast(j("pPr"), JObject)
        If pPr Is Nothing Then
            pPr = New JObject(New JProperty("bFromDocument", True), New JProperty("type", "paraPr"))
            j("pPr") = pPr
        End If
        ImpostaProprietaParagrafo(pPr, p, If(modello IsNot Nothing, remoto, Nothing))
        ' lo stile titolo: l'editor lo chiama con un numero, che si ricava dal nome
        If idPerNome IsNot Nothing Then
            Dim attuale As String = ""
            Dim nomeAttuale As String = Nothing
            If pPr("pStyle") IsNot Nothing AndAlso stili IsNot Nothing AndAlso stili.TryGetValue(CStr(pPr("pStyle")), nomeAttuale) Then attuale = nomeAttuale
            If p.HeadingLevel > 0 Then
                Dim id As String = idPerNome("Heading " & p.HeadingLevel.ToString(CultureInfo.InvariantCulture))
                If id <> "" Then pPr("pStyle") = id
            ElseIf attuale.StartsWith("Heading ", StringComparison.OrdinalIgnoreCase) Then
                pPr.Remove("pStyle")
            End If
        End If
        ' i caratteri: ognuno prende le proprietà del carattere corrispondente dell'editor se per WinGabriel non è cambiato, altrimenti quelle di WinGabriel
        Dim testo As String = p.GetText()
        Dim rprModello As New List(Of JObject)
        Dim chiaviRemoto As New List(Of String)
        Dim testoRemoto As String = ""
        If modello IsNot Nothing AndAlso remoto IsNot Nothing Then
            testoRemoto = remoto.GetText()
            For Each r As JObject In Run(modello, False)
                Dim n As Integer = TestoRun(r, False).Length
                Dim pr As JObject = TryCast(r("rPr"), JObject)
                For i As Integer = 1 To n
                    rprModello.Add(pr)
                Next
            Next
            chiaviRemoto = ChiaviCaratteri(remoto)
            If rprModello.Count <> chiaviRemoto.Count Then
                rprModello.Clear()
                chiaviRemoto.Clear()
            End If
        End If
        Dim chiaviP As List(Of String) = ChiaviCaratteri(p)
        Dim runDoc As List(Of DocRun) = RunPerCarattere(p)
        Dim inizio, fineV, fineN As Integer
        If rprModello.Count > 0 Then WGTestoParagrafo.Differenza(testoRemoto, testo, inizio, fineV, fineN)
        Dim nuovi As New JArray()
        Dim corrente As JObject = Nothing
        Dim correnteTesto As New StringBuilder()
        Dim correnteChiave As String = Nothing
        For k As Integer = 0 To testo.Length - 1
            Dim rpr As JObject = Nothing
            If rprModello.Count > 0 Then
                Dim rif As Integer
                If k < inizio Then
                    rif = k
                ElseIf k >= fineN Then
                    rif = k + (fineV - fineN)
                Else
                    rif = Math.Max(inizio - 1, 0)
                End If
                If rif >= 0 AndAlso rif < chiaviRemoto.Count AndAlso chiaviRemoto(rif) = chiaviP(k) Then rpr = rprModello(rif)
            End If
            If rpr Is Nothing Then rpr = RprDaRun(runDoc(k))
            Dim chiave As String = If(rpr Is Nothing, "", rpr.ToString(Newtonsoft.Json.Formatting.None))
            If correnteChiave IsNot Nothing AndAlso chiave <> correnteChiave Then
                nuovi.Add(RunJson(corrente, correnteTesto.ToString()))
                correnteTesto.Clear()
            End If
            If correnteChiave Is Nothing OrElse chiave <> correnteChiave Then
                corrente = rpr
                correnteChiave = chiave
            End If
            correnteTesto.Append(testo(k))
        Next
        If correnteChiave IsNot Nothing Then nuovi.Add(RunJson(corrente, correnteTesto.ToString()))
        If nuovi.Count = 0 Then nuovi.Add(RunJson(Nothing, ""))
        Dim fine As JObject = JObject.Parse("{""bFromDocument"":true,""rPr"":{""bFromDocument"":true,""type"":""textPr""},""content"":[],""footnotes"":[],""endnotes"":[],""reviewType"":""common"",""type"":""endRun""}")
        nuovi.Add(fine)
        j("content") = nuovi
        Return j
    End Function

    ' Un run di WinGabriel per ogni carattere del testo (le immagini e i collegamenti nuovi non si sanno mandare).
    Private Shared Function RunPerCarattere(p As DocParagraph) As List(Of DocRun)
        Dim l As New List(Of DocRun)
        For Each r As DocRun In p.Runs
            If r Is Nothing Then Continue For
            If r.IsImage Then Throw New WGEditorNonSupportato("è stata aggiunta o cambiata un'immagine.")
            If r.IsHyperlink AndAlso Not String.IsNullOrEmpty(r.LinkUrl) Then Throw New WGEditorNonSupportato("è stato aggiunto o cambiato un collegamento.")
            If r.Text Is Nothing Then Continue For
            For i As Integer = 1 To r.Text.Length
                l.Add(r)
            Next
        Next
        Return l
    End Function

    Public Shared Function ChiaviCaratteri(p As DocParagraph) As List(Of String)
        Dim l As New List(Of String)
        For Each r As DocRun In p.Runs
            If r Is Nothing OrElse r.IsImage OrElse r.Text Is Nothing Then Continue For
            Dim d As Dictionary(Of String, Object) = WGEoProp.DaRun(r)
            d.Remove(WGEoProp.Collegamento)
            Dim k As String = Firma(d)
            For i As Integer = 1 To r.Text.Length
                l.Add(k)
            Next
        Next
        Return l
    End Function

    ' Scrive nel JSON le proprietà del paragrafo di WinGabriel. Con "remoto" (il paragrafo com'è ora nell'editor) si toccano solo quelle che WinGabriel ha
    ' cambiato, il resto resta come l'editor lo ha; senza, si scrivono tutte in modo esplicito (anche gli zeri: l'editor, se non gli si dice niente,
    ' applica le spaziature predefinite del documento, e il paragrafo risulterebbe diverso da quelli vicini).
    Private Shared Sub ImpostaProprietaParagrafo(pPr As JObject, p As DocParagraph, remoto As DocParagraph)
        Dim cambiate As Dictionary(Of String, Object) = WGEoProp.DaParagrafo(p)
        If remoto IsNot Nothing Then
            Dim prima As Dictionary(Of String, Object) = WGEoProp.DaParagrafo(remoto)
            For Each k As String In New List(Of String)(cambiate.Keys)
                Dim v As Object = Nothing
                If prima.TryGetValue(k, v) AndAlso WGEoProp.Uguali(v, cambiate(k)) Then cambiate.Remove(k)
            Next
        End If
        If cambiate.ContainsKey(WGEoProp.Allineamento) Then
            Select Case If(p.Alignment, "").ToLowerInvariant()
                Case "center" : pPr("jc") = "center"
                Case "right" : pPr("jc") = "end"
                Case "justify", "both" : pPr("jc") = "both"
                Case Else : pPr("jc") = "start"
            End Select
        End If
        If cambiate.ContainsKey(WGEoProp.RientroSinistro) Then
            Dim ind As JObject = TryCast(pPr("ind"), JObject)
            If ind Is Nothing Then ind = New JObject()
            If p.IndentLevel > 0 Then ind("left") = p.IndentLevel * 720 Else ind.Remove("left")
            If ind.Count = 0 Then pPr.Remove("ind") Else pPr("ind") = ind
        End If
        Dim sp As JObject = TryCast(pPr("spacing"), JObject)
        If sp Is Nothing Then sp = New JObject()
        If cambiate.ContainsKey(WGEoProp.SpazioPrima) Then sp("before") = CInt(Math.Round(p.SpacingBefore * 20.0))
        If cambiate.ContainsKey(WGEoProp.SpazioDopo) Then sp("after") = CInt(Math.Round(p.SpacingAfter * 20.0))
        If cambiate.ContainsKey(WGEoProp.Interlinea) Then
            sp("line") = CInt(Math.Round(Math.Max(p.LineSpacing, 0.1F) * 240.0))
            sp("lineRule") = "auto"
        End If
        If sp.Count > 0 Then pPr("spacing") = sp
        If cambiate.ContainsKey(WGEoProp.TieniInsieme) Then
            If p.KeepLines Then pPr("keepLines") = True Else pPr.Remove("keepLines")
        End If
        If cambiate.ContainsKey(WGEoProp.TieniConSuccessivo) Then
            If p.KeepWithNext Then pPr("keepNext") = True Else pPr.Remove("keepNext")
        End If
        If cambiate.ContainsKey(WGEoProp.SaltoPaginaPrima) Then
            If p.PageBreakBefore Then pPr("pageBreakBefore") = True Else pPr.Remove("pageBreakBefore")
        End If
    End Sub

    ' ---------- Tabelle ----------

    Private Const CellaVuotaJson As String = "{""content"":{""bPresentation"":false,""content"":[],""type"":""docContent""},""tcPr"":{""tcBorders"":{},""type"":""tableCellPr""},""type"":""tblCell""}"
    Private Const RigaVuotaJson As String = "{""content"":[],""reviewInfo"":{""userId"":"""",""author"":"""",""date"":"""",""moveType"":""noMove"",""prevType"":-1},""reviewType"":""common"",""trPr"":{""type"":""tableRowPr""},""type"":""tblRow""}"
    Private Const TabellaVuotaJson As String = "{""bPresentation"":false,""tblGrid"":[],""tblPr"":{""tblBorders"":{},""tblCellMar"":{},""tblLook"":{""firstColumn"":true,""firstRow"":true,""lastColumn"":false,""lastRow"":false,""noHBand"":false,""noVBand"":true},""tblOverlap"":""overlap"",""tblpPr"":{""horzAnchor"":""page"",""vertAnchor"":""page"",""tblpXSpec"":""center"",""tblpYSpec"":""center"",""tblpX"":0,""tblpY"":57,""bottomFromText"":0,""leftFromText"":0,""rightFromText"":0,""topFromText"":0},""inline"":true,""type"":""tablePr""},""content"":[],""changes"":[],""type"":""table""}"

    ''' <summary>Una tabella di WinGabriel come la vuole l'API. Le celle unite non si sanno mandare.</summary>
    Public Shared Function TabellaAJson(t As DocTable, Optional stili As Dictionary(Of String, String) = Nothing, Optional idPerNome As Func(Of String, String) = Nothing, Optional modello As JObject = Nothing) As JObject
        Dim j As JObject = If(modello IsNot Nothing, DirectCast(modello.DeepClone(), JObject), JObject.Parse(TabellaVuotaJson))
        Dim colonne As Integer = If(t.Rows.Count > 0, t.Rows(0).Cells.Count, 0)
        If colonne = 0 Then Throw New WGEditorNonSupportato("la tabella è vuota.")
        Dim griglia As JArray = DirectCast(j("tblGrid"), JArray)
        ' con una tabella già nell'editor si tiene la sua forma (bordi, larghezze, stile): le colonne cambiano solo se è cambiato il loro numero
        Dim righeModello As List(Of JObject) = If(modello IsNot Nothing, Righe(modello), New List(Of JObject))
        If modello Is Nothing OrElse griglia.Count <> colonne Then
            Dim totale As Integer = 0
            For Each g As JToken In griglia
                If g("w") IsNot Nothing Then totale += CInt(CDbl(g("w")))
            Next
            griglia.Clear()
            For Each c As DocTableCell In t.Rows(0).Cells
                Dim tw As Integer = If(c.WidthTwips > 0, c.WidthTwips, If(totale > 0, totale \ colonne, 9000 \ colonne))
                griglia.Add(New JObject(New JProperty("w", tw), New JProperty("type", "gridCol")))
            Next
        End If
        Dim righeJ As JArray = DirectCast(j("content"), JArray)
        righeJ.Clear()
        Dim indiceRiga As Integer = 0
        For Each r As DocTableRow In t.Rows
            If r.Cells.Count <> colonne Then Throw New WGEditorNonSupportato("una tabella ha le righe con un numero diverso di celle.")
            Dim modelloRiga As JObject = If(righeModello.Count > 0, righeModello(Math.Min(indiceRiga, righeModello.Count - 1)), Nothing)
            indiceRiga += 1
            Dim rj As JObject = If(modelloRiga IsNot Nothing, DirectCast(modelloRiga.DeepClone(), JObject), JObject.Parse(RigaVuotaJson))
            Dim celleModello As List(Of JObject) = If(modelloRiga IsNot Nothing, Celle(modelloRiga), New List(Of JObject))
            Dim celleJ As JArray = DirectCast(rj("content"), JArray)
            celleJ.Clear()
            Dim indiceCella As Integer = 0
            For Each c As DocTableCell In r.Cells
                If c.ColSpan <> 1 OrElse c.RowSpan <> 1 Then Throw New WGEditorNonSupportato("una tabella ha delle celle unite.")
                Dim modelloCella As JObject = If(celleModello.Count > 0, celleModello(Math.Min(indiceCella, celleModello.Count - 1)), Nothing)
                indiceCella += 1
                Dim cj As JObject = If(modelloCella IsNot Nothing, DirectCast(modelloCella.DeepClone(), JObject), JObject.Parse(CellaVuotaJson))
                cj.Remove("id")
                DirectCast(DirectCast(cj("content"), JObject)("content"), JArray).Clear()
                Dim dc As JArray = DirectCast(DirectCast(cj("content"), JObject)("content"), JArray)
                If c.Paragraphs.Count = 0 Then
                    dc.Add(ParagrafoAJson(New DocParagraph() With {.Runs = New List(Of DocRun) From {New DocRun() With {.Text = ""}}}, Nothing, Nothing, stili, idPerNome))
                Else
                    For Each p As DocParagraph In c.Paragraphs
                        dc.Add(ParagrafoAJson(p, Nothing, Nothing, stili, idPerNome))
                    Next
                End If
                celleJ.Add(cj)
            Next
            righeJ.Add(rj)
        Next
        Return j
    End Function

End Class
