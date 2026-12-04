Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq

Friend Enum WGEoTipoProp
    Booleano = 0
    Decimale = 1
    Intero = 2
    Testo = 3
    Colore = 4
    Evidenziatore = 5
    ' Elenco: "identificatore dell'oggetto di numerazione|livello".
    Numerazione = 6
End Enum

' Una proprietà di formattazione come la conosce l'editor online: il nome con cui la tiene WinGabriel, i numeri delle modifiche che la
' cambiano e il tipo di valore.
Friend NotInheritable Class WGEoDefProp
    Public ReadOnly Nome As String
    Public ReadOnly Tipo As WGEoTipoProp
    Public ReadOnly Registri As Integer()
    Public ReadOnly DiParagrafo As Boolean
    Public Sub New(nome As String, tipo As WGEoTipoProp, diParagrafo As Boolean, ParamArray registri As Integer())
        Me.Nome = nome
        Me.Tipo = tipo
        Me.DiParagrafo = diParagrafo
        Me.Registri = registri
    End Sub
End Class

' Valori: Boolean, Double (la grandezza in pt, o in millimetri per rientri e spaziature), Integer (un numero o un colore RGB), String.
' Per l'evidenziatore Integer -1 significa "nessuno".
Friend NotInheritable Class WGEoProp
    Public Const Grassetto As String = "b"
    Public Const Corsivo As String = "i"
    Public Const Sottolineato As String = "u"
    Public Const Barrato As String = "strike"
    Public Const Grandezza As String = "sz"
    Public Const Colore As String = "color"
    Public Const Evidenziatore As String = "hl"
    Public Const Carattere As String = "font"
    Public Const ApiceDeponente As String = "va"
    Public Const Maiuscolo As String = "caps"
    Public Const MaiuscolettoP As String = "smallcaps"
    Public Const Allineamento As String = "jc"
    Public Const RientroSinistro As String = "indL"
    Public Const RientroPrimaRiga As String = "indFirst"
    Public Const SpazioPrima As String = "spBefore"
    Public Const SpazioDopo As String = "spAfter"
    Public Const Interlinea As String = "spLine"
    Public Const InterlineaTipo As String = "spLineRule"
    Public Const TieniInsieme As String = "keepLines"
    Public Const TieniConSuccessivo As String = "keepNext"
    Public Const SaltoPaginaPrima As String = "pageBreak"
    Public Const Stile As String = "pstyle"
    Public Const Elenco As String = "num"
    ' L'indirizzo del collegamento a cui appartiene un run (vuoto se non è in un collegamento); non è una proprietà del run nell'editor online.
    Public Const Collegamento As String = "link"

    Public Shared ReadOnly Tutte As New List(Of WGEoDefProp) From {
        New WGEoDefProp(Grassetto, WGEoTipoProp.Booleano, False, &H1C0003),
        New WGEoDefProp(Corsivo, WGEoTipoProp.Booleano, False, &H1C0004),
        New WGEoDefProp(Barrato, WGEoTipoProp.Booleano, False, &H1C0005),
        New WGEoDefProp(Sottolineato, WGEoTipoProp.Booleano, False, &H1C0006),
        New WGEoDefProp(Grandezza, WGEoTipoProp.Decimale, False, &H1C0008),
        New WGEoDefProp(Colore, WGEoTipoProp.Colore, False, &H1C0009),
        New WGEoDefProp(ApiceDeponente, WGEoTipoProp.Intero, False, &H1C000A),
        New WGEoDefProp(Evidenziatore, WGEoTipoProp.Evidenziatore, False, &H1C000B),
        New WGEoDefProp(Maiuscolo, WGEoTipoProp.Booleano, False, &H1C000F),
        New WGEoDefProp(MaiuscolettoP, WGEoTipoProp.Booleano, False, &H1C0010),
        New WGEoDefProp(Carattere, WGEoTipoProp.Testo, False, &H1C0015, &H1C0016, &H1C0017, &H1C0018),
        New WGEoDefProp(Allineamento, WGEoTipoProp.Intero, True, &H30004),
        New WGEoDefProp(RientroPrimaRiga, WGEoTipoProp.Decimale, True, &H30005),
        New WGEoDefProp(RientroSinistro, WGEoTipoProp.Decimale, True, &H30007),
        New WGEoDefProp(TieniInsieme, WGEoTipoProp.Booleano, True, &H30009),
        New WGEoDefProp(TieniConSuccessivo, WGEoTipoProp.Booleano, True, &H3000A),
        New WGEoDefProp(SaltoPaginaPrima, WGEoTipoProp.Booleano, True, &H3000B),
        New WGEoDefProp(Interlinea, WGEoTipoProp.Decimale, True, &H3000C),
        New WGEoDefProp(InterlineaTipo, WGEoTipoProp.Intero, True, &H3000D),
        New WGEoDefProp(SpazioPrima, WGEoTipoProp.Decimale, True, &H3000E),
        New WGEoDefProp(SpazioDopo, WGEoTipoProp.Decimale, True, &H3000F),
        New WGEoDefProp(Stile, WGEoTipoProp.Testo, True, &H30018),
        New WGEoDefProp(Elenco, WGEoTipoProp.Numerazione, True, &H30003)
    }

    Private Shared ReadOnly _perRegistro As Dictionary(Of Integer, WGEoDefProp) = CreaMappaRegistri()
    Private Shared ReadOnly _perNome As Dictionary(Of String, WGEoDefProp) = Tutte.ToDictionary(Function(d) d.Nome)

    Private Shared Function CreaMappaRegistri() As Dictionary(Of Integer, WGEoDefProp)
        Dim d As New Dictionary(Of Integer, WGEoDefProp)
        For Each p As WGEoDefProp In Tutte
            For Each r As Integer In p.Registri
                d(r) = p
            Next
        Next
        Return d
    End Function

    Public Shared Function PerRegistro(tipo As Integer) As WGEoDefProp
        Dim p As WGEoDefProp = Nothing
        _perRegistro.TryGetValue(tipo, p)
        Return p
    End Function

    Public Shared Function PerNome(nome As String) As WGEoDefProp
        Dim p As WGEoDefProp = Nothing
        _perNome.TryGetValue(nome, p)
        Return p
    End Function

    Private Const MmPerPunto As Double = 25.4 / 72.0

    ' ---------- Proprietà di un run di WinGabriel ----------

    Public Shared Function DaRun(r As DocRun) As Dictionary(Of String, Object)
        Dim d As New Dictionary(Of String, Object)
        If r Is Nothing Then Return d
        d(Grassetto) = r.Bold
        d(Corsivo) = r.Italic
        d(Sottolineato) = r.Underline
        d(Barrato) = r.Strikethrough
        d(Grandezza) = Math.Round(CDbl(r.FontSize), 2)
        d(Colore) = ColoreDaNome(r.ColorHex)
        d(Evidenziatore) = If(String.IsNullOrEmpty(r.HighlightColorHex) OrElse r.HighlightColorHex = "Nessuno", -1, ColoreDaNome(r.HighlightColorHex))
        If Not String.IsNullOrEmpty(r.FontFamily) Then d(Carattere) = r.FontFamily
        d(ApiceDeponente) = If(r.IsSuperscript, 1, If(r.IsSubscript, 2, 0))
        d(Maiuscolo) = r.AllCaps
        d(MaiuscolettoP) = r.SmallCaps
        d(Collegamento) = If(r.IsHyperlink AndAlso Not String.IsNullOrEmpty(r.LinkUrl), r.LinkUrl, "")
        Return d
    End Function

    Public Shared Sub ApplicaARun(r As DocRun, p As Dictionary(Of String, Object))
        For Each kv As KeyValuePair(Of String, Object) In p
            If kv.Value Is Nothing Then Continue For
            Select Case kv.Key
                Case Grassetto : r.Bold = CBool(kv.Value)
                Case Corsivo : r.Italic = CBool(kv.Value)
                Case Sottolineato : r.Underline = CBool(kv.Value)
                Case Barrato : r.Strikethrough = CBool(kv.Value)
                Case Grandezza : r.FontSize = CSng(CDbl(kv.Value))
                Case Colore : r.ColorHex = NomeDaColore(CInt(kv.Value))
                Case Evidenziatore : r.HighlightColorHex = If(CInt(kv.Value) < 0, "Nessuno", NomeDaColore(CInt(kv.Value)))
                Case Carattere : r.FontFamily = CStr(kv.Value)
                Case ApiceDeponente
                    r.IsSuperscript = (CInt(kv.Value) = 1)
                    r.IsSubscript = (CInt(kv.Value) = 2)
                Case Collegamento
                    r.IsHyperlink = (CStr(kv.Value) <> "")
                    r.LinkUrl = CStr(kv.Value)
                Case Maiuscolo : r.AllCaps = CBool(kv.Value)
                Case MaiuscolettoP : r.SmallCaps = CBool(kv.Value)
            End Select
        Next
    End Sub

    ' ---------- Proprietà di un paragrafo di WinGabriel ----------

    Public Shared Function DaParagrafo(p As DocParagraph) As Dictionary(Of String, Object)
        Dim d As New Dictionary(Of String, Object)
        If p Is Nothing Then Return d
        d(Allineamento) = NumeroAllineamento(p.Alignment)
        d(RientroSinistro) = Math.Round(p.IndentLevel * 12.7, 3)
        d(SpazioPrima) = Math.Round(p.SpacingBefore * MmPerPunto, 3)
        d(SpazioDopo) = Math.Round(p.SpacingAfter * MmPerPunto, 3)
        d(Interlinea) = Math.Round(CDbl(p.LineSpacing), 3)
        d(InterlineaTipo) = 1
        d(TieniInsieme) = p.KeepLines
        d(TieniConSuccessivo) = p.KeepWithNext
        d(SaltoPaginaPrima) = p.PageBreakBefore
        d(Stile) = If(p.HeadingLevel > 0, "Heading" & p.HeadingLevel.ToString(CultureInfo.InvariantCulture), "")
        d(Elenco) = If(p.IsListItem AndAlso p.NumberingId > 0, p.NumberingId.ToString(CultureInfo.InvariantCulture) & "|" & p.NumberingLevel.ToString(CultureInfo.InvariantCulture), "")
        Return d
    End Function

    Public Shared Sub ApplicaAParagrafo(p As DocParagraph, v As Dictionary(Of String, Object))
        For Each kv As KeyValuePair(Of String, Object) In v
            If kv.Value Is Nothing Then Continue For
            Select Case kv.Key
                Case Allineamento : p.Alignment = NomeAllineamento(CInt(kv.Value))
                Case RientroSinistro : p.IndentLevel = CInt(Math.Round(CDbl(kv.Value) / 12.7))
                Case SpazioPrima : p.SpacingBefore = CDbl(kv.Value) / MmPerPunto
                Case SpazioDopo : p.SpacingAfter = CDbl(kv.Value) / MmPerPunto
                Case Interlinea : p.LineSpacing = CSng(CDbl(kv.Value))
                Case TieniInsieme : p.KeepLines = CBool(kv.Value)
                Case TieniConSuccessivo : p.KeepWithNext = CBool(kv.Value)
                Case SaltoPaginaPrima : p.PageBreakBefore = CBool(kv.Value)
                Case Stile
                    Dim s As String = CStr(kv.Value)
                    If s.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) Then
                        Dim n As Integer
                        If Integer.TryParse(s.Substring(7), n) Then
                            p.HeadingLevel = n
                            p.IsHeader = True
                        End If
                    ElseIf s = "" Then
                        p.HeadingLevel = 0
                    End If
            End Select
        Next
        p.CachedHeight = -1
    End Sub

    ' L'allineamento nell'editor online: destra 0, sinistra 1, centro 2, giustificato 3.
    Private Shared Function NumeroAllineamento(a As String) As Integer
        Select Case If(a, "").ToLowerInvariant()
            Case "center" : Return 2
            Case "right" : Return 0
            Case "justify", "both" : Return 3
        End Select
        Return 1
    End Function

    Private Shared Function NomeAllineamento(n As Integer) As String
        Select Case n
            Case 2 : Return "Center"
            Case 0 : Return "Right"
            Case 3 : Return "Justify"
        End Select
        Return "Left"
    End Function

    Private Shared Function ColoreDaNome(nome As String) As Integer
        Dim hex As String = WGWordUtils.ConvertNameColorToHex(nome)
        If hex = "auto" Then Return 0
        Return Convert.ToInt32(hex, 16)
    End Function

    Private Shared Function NomeDaColore(rgb As Integer) As String
        Return WGWordUtils.ConvertHexToNameColor((rgb And &HFFFFFF).ToString("X6", CultureInfo.InvariantCulture))
    End Function

    ' Due valori sono lo stesso valore?
    Public Shared Function Uguali(a As Object, b As Object) As Boolean
        If a Is Nothing OrElse b Is Nothing Then Return a Is Nothing AndAlso b Is Nothing
        If TypeOf a Is Double AndAlso TypeOf b Is Double Then Return Math.Abs(CDbl(a) - CDbl(b)) < 0.001
        Return a.Equals(b)
    End Function
End Class
