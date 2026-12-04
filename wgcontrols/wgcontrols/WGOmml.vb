Imports System
Imports System.Collections.Generic
Imports System.Security
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Xml.Linq

''' <summary>
''' Le formule dei documenti Word (OMML, l'elemento m:oMath) e la notazione di WinGabriel (NotazioneMatematica), nei due sensi:
'''   - ANotazione: una formula di Word diventa il testo da leggere e modificare nell'editor (frac(a)(b), x^(2), sqrt(x), sum_(i=1)^(n)...).
'''   - DaNotazione: il testo scritto nell'editor diventa una formula di Word, quando il documento si salva.
''' Le costruzioni più usate sono tutte coperte: frazioni, apici e pedici, radici, somme, prodotti e integrali con i limiti, parentesi, funzioni,
''' limiti. Quello che non si conosce si legge come testo.
''' </summary>
Public NotInheritable Class WGOmml

    Public Shared ReadOnly NsM As XNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/math"
    Private Shared ReadOnly NsW As XNamespace = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
    Private Shared ReadOnly log As New Logger()

    Private Sub New()
    End Sub

#Region "Da Word alla notazione"

    ''' <summary>La notazione di una formula di Word (m:oMath), o una stringa vuota se non si riesce.</summary>
    Public Shared Function ANotazione(oMath As XElement) As String
        Try
            If oMath Is Nothing Then Return ""
            Dim t As String = Contenuto(oMath)
            Return Regex.Replace(t, "\s{2,}", " ").Trim()
        Catch ex As Exception
            log.ScriviLog("WGOmml.ANotazione: " & ex.Message)
            Return ""
        End Try
    End Function

    Private Shared Function Contenuto(e As XElement) As String
        Dim sb As New StringBuilder()
        For Each c As XElement In e.Elements()
            sb.Append(Nodo(c))
        Next
        Return sb.ToString()
    End Function

    Private Shared Function Figlio(e As XElement, nome As String) As String
        Dim c As XElement = e.Element(NsM + nome)
        Return If(c Is Nothing, "", Contenuto(c))
    End Function

    Private Shared Function Valore(pr As XElement, nome As String, predefinito As String) As String
        If pr Is Nothing Then Return predefinito
        Dim el As XElement = pr.Element(NsM + nome)
        If el Is Nothing Then Return predefinito
        Dim a As XAttribute = el.Attribute(NsM + "val")
        If a Is Nothing Then Return predefinito
        Return a.Value
    End Function

    Private Shared Function EVero(valore As String) As Boolean
        Return valore = "1" OrElse String.Equals(valore, "on", StringComparison.OrdinalIgnoreCase) OrElse String.Equals(valore, "true", StringComparison.OrdinalIgnoreCase)
    End Function

    ' Un operando di apice o pedice: da solo se è una cifra o una lettera, altrimenti fra parentesi.
    Private Shared Function Atomo(t As String) As String
        If t.Length = 0 Then Return "()"
        If t.Length = 1 OrElse Regex.IsMatch(t, "^\d+$") Then Return t
        If t.StartsWith("(", StringComparison.Ordinal) AndAlso t.EndsWith(")", StringComparison.Ordinal) AndAlso Bilanciato(t.Substring(1, t.Length - 2)) Then Return t
        Return "(" & t & ")"
    End Function

    Private Shared Function Bilanciato(t As String) As Boolean
        Dim livello As Integer = 0
        For Each c As Char In t
            If c = "("c Then livello += 1
            If c = ")"c Then
                livello -= 1
                If livello < 0 Then Return False
            End If
        Next
        Return livello = 0
    End Function

    Private Shared Function Nodo(c As XElement) As String
        If c.Name.Namespace <> NsM Then Return TestoWord(c)
        Dim nome As String = c.Name.LocalName
        If nome.EndsWith("Pr", StringComparison.Ordinal) Then Return ""
        Select Case nome
            Case "r"
                ' Un testo normale dentro la formula (non lettere da moltiplicare): si scrive come testo.
                Dim parole As String = TestoRun(c)
                If parole.Length > 1 AndAlso c.Element(NsM + "rPr") IsNot Nothing AndAlso c.Element(NsM + "rPr").Element(NsM + "nor") IsNot Nothing Then Return "\text{" & parole & "}"
                Return parole
            Case "f"
                If Valore(c.Element(NsM + "fPr"), "type", "bar") = "noBar" Then Return "\binom{" & Figlio(c, "num") & "}{" & Figlio(c, "den") & "}"
                Return "frac(" & Figlio(c, "num") & ")(" & Figlio(c, "den") & ")"
            Case "sSup"
                Return Atomo(Figlio(c, "e")) & "^(" & Figlio(c, "sup") & ")"
            Case "sSub"
                Return Atomo(Figlio(c, "e")) & "_(" & Figlio(c, "sub") & ")"
            Case "sSubSup"
                Return Atomo(Figlio(c, "e")) & "_(" & Figlio(c, "sub") & ")^(" & Figlio(c, "sup") & ")"
            Case "rad"
                Dim nascosto As Boolean = EVero(Valore(c.Element(NsM + "radPr"), "degHide", "0"))
                Dim grado As String = Figlio(c, "deg")
                If nascosto OrElse grado = "" Then Return "sqrt(" & Figlio(c, "e") & ")"
                Return "root(" & grado & ")(" & Figlio(c, "e") & ")"
            Case "nary"
                Return Grande(c)
            Case "d"
                Return Parentesi(c)
            Case "func"
                Return Figlio(c, "fName") & "(" & Figlio(c, "e") & ")"
            Case "limLow"
                Return Figlio(c, "e") & "_(" & Figlio(c, "lim") & ")"
            Case "limUpp"
                Return Figlio(c, "e") & "^(" & Figlio(c, "lim") & ")"
            Case "m"
                Dim righe As New List(Of String)()
                For Each mr As XElement In c.Elements(NsM + "mr")
                    Dim celle As New List(Of String)()
                    For Each e As XElement In mr.Elements(NsM + "e")
                        celle.Add(Contenuto(e))
                    Next
                    righe.Add(String.Join(" & ", celle))
                Next
                Return "\begin{matrix} " & String.Join(" \\ ", righe) & " \end{matrix}"
            Case "eqArr"
                Dim voci As New List(Of String)()
                For Each e As XElement In c.Elements(NsM + "e")
                    voci.Add(Contenuto(e))
                Next
                Return String.Join("; ", voci)
            Case Else
                Return Contenuto(c)
        End Select
    End Function

    Private Shared Function TestoRun(r As XElement) As String
        Dim sb As New StringBuilder()
        For Each t As XElement In r.Elements()
            If t.Name = NsM + "t" OrElse t.Name = NsW + "t" Then sb.Append(t.Value)
        Next
        Return sb.ToString()
    End Function

    Private Shared Function TestoWord(e As XElement) As String
        Dim sb As New StringBuilder()
        For Each t As XElement In e.Descendants(NsW + "t")
            sb.Append(t.Value)
        Next
        Return sb.ToString()
    End Function

    Private Shared Function Grande(c As XElement) As String
        Dim pr As XElement = c.Element(NsM + "naryPr")
        Dim simbolo As String = Valore(pr, "chr", ChrW(&H222B).ToString())
        Dim nome As String
        Select Case simbolo
            Case ChrW(&H2211) : nome = "sum"
            Case ChrW(&H220F) : nome = "prod"
            Case ChrW(&H222E) : nome = "oint"
            Case Else : nome = "int"
        End Select
        Dim sotto As String = Figlio(c, "sub")
        Dim sopra As String = Figlio(c, "sup")
        Dim r As String = nome
        If Not EVero(Valore(pr, "subHide", "0")) AndAlso sotto <> "" Then r &= "_(" & sotto & ")"
        If Not EVero(Valore(pr, "supHide", "0")) AndAlso sopra <> "" Then r &= "^(" & sopra & ")"
        Dim corpo As String = Figlio(c, "e")
        If corpo <> "" Then r &= " " & corpo
        Return r
    End Function

    Private Shared Function Parentesi(c As XElement) As String
        Dim pr As XElement = c.Element(NsM + "dPr")
        Dim apre As String = Valore(pr, "begChr", "(")
        Dim chiude As String = Valore(pr, "endChr", ")")
        Dim separatore As String = Valore(pr, "sepChr", ",")
        If separatore = "|" Then separatore = ","
        Dim voci As New List(Of String)()
        For Each e As XElement In c.Elements(NsM + "e")
            voci.Add(Contenuto(e))
        Next
        Dim dentro As String = String.Join(separatore, voci)
        If apre = "|" AndAlso chiude = "|" Then Return "abs(" & dentro & ")"
        If apre = ChrW(&H230A) AndAlso chiude = ChrW(&H230B) Then Return "floor(" & dentro & ")"
        If apre = ChrW(&H2308) AndAlso chiude = ChrW(&H2309) Then Return "ceil(" & dentro & ")"
        ' Un coefficiente binomiale: le parentesi le disegna già \binom.
        If voci.Count = 1 AndAlso voci(0).StartsWith("\binom{", StringComparison.Ordinal) AndAlso apre = "(" AndAlso chiude = ")" Then Return voci(0)
        If apre = "{" AndAlso chiude = "" Then Return "\begin{cases} " & dentro.Replace("\begin{matrix}", "").Replace("\end{matrix}", "").Trim() & " \end{cases}"
        If apre = "{" Then apre = "\{"
        If chiude = "}" Then chiude = "\}"
        Return apre & dentro & chiude
    End Function

#End Region

#Region "Dalla notazione a Word"

    ''' <summary>La formula di Word (un elemento m:oMath con il suo spazio dei nomi) per la notazione scritta, o una stringa vuota se non si capisce.</summary>
    Public Shared Function DaNotazione(notazione As String) As String
        Try
            If String.IsNullOrWhiteSpace(notazione) Then Return ""
            Dim errore As String = ""
            Dim mathml As String = NotazioneMatematica.AMathML(notazione, errore)
            If mathml = "" Then Return ""
            Dim radice As XElement = XElement.Parse(mathml)
            Dim sb As New StringBuilder()
            sb.Append("<m:oMath xmlns:m=""").Append(NsM.NamespaceName).Append(""">")
            sb.Append(Converti(radice))
            sb.Append("</m:oMath>")
            Return sb.ToString()
        Catch ex As Exception
            log.ScriviLog("WGOmml.DaNotazione: " & ex.Message)
            Return ""
        End Try
    End Function

    Private Shared Function Figli(e As XElement) As List(Of XElement)
        Return New List(Of XElement)(e.Elements())
    End Function

    Private Shared Function Testo(e As XElement) As String
        Return e.Value
    End Function

    Private Shared Function Escape(t As String) As String
        Return SecurityElement.Escape(t)
    End Function

    Private Shared Function Corsa(t As String, normale As Boolean) As String
        If String.IsNullOrEmpty(t) Then Return ""
        Dim spazi As String = If(t.StartsWith(" ", StringComparison.Ordinal) OrElse t.EndsWith(" ", StringComparison.Ordinal), " xml:space=""preserve""", "")
        Return "<m:r>" & If(normale, "<m:rPr><m:sty m:val=""p""/></m:rPr>", "") & "<m:t" & spazi & ">" & Escape(t) & "</m:t></m:r>"
    End Function

    Private Shared Function EGrande(e As XElement) As Boolean
        If e Is Nothing OrElse e.Name.LocalName <> "mo" Then Return False
        Dim t As String = e.Value
        Return t = ChrW(&H2211) OrElse t = ChrW(&H220F) OrElse t = ChrW(&H222B) OrElse t = ChrW(&H222E)
    End Function

    Private Shared Function Nary(simbolo As String, sotto As XElement, sopra As XElement, posizione As String) As String
        Dim sb As New StringBuilder()
        sb.Append("<m:nary><m:naryPr><m:chr m:val=""").Append(Escape(simbolo)).Append("""/><m:limLoc m:val=""").Append(posizione).Append("""/>")
        If sotto Is Nothing Then sb.Append("<m:subHide m:val=""1""/>")
        If sopra Is Nothing Then sb.Append("<m:supHide m:val=""1""/>")
        sb.Append("</m:naryPr><m:sub>")
        If sotto IsNot Nothing Then sb.Append(Converti(sotto))
        sb.Append("</m:sub><m:sup>")
        If sopra IsNot Nothing Then sb.Append(Converti(sopra))
        sb.Append("</m:sup><m:e></m:e></m:nary>")
        Return sb.ToString()
    End Function

    Private Shared Function Converti(e As XElement) As String
        Dim nome As String = e.Name.LocalName
        Dim k As List(Of XElement) = Figli(e)
        Select Case nome
            Case "math"
                Dim sb As New StringBuilder()
                For Each c As XElement In k
                    sb.Append(Converti(c))
                Next
                Return sb.ToString()
            Case "mrow"
                Dim parentesi As String = ParentesiMrow(k)
                If parentesi <> "" Then Return parentesi
                Dim sb As New StringBuilder()
                For Each c As XElement In k
                    sb.Append(Converti(c))
                Next
                Return sb.ToString()
            Case "mn", "mo"
                Return Corsa(Testo(e), False)
            Case "mtext", "ms"
                Return Corsa(Testo(e), True)
            Case "mi"
                Dim normale As Boolean = e.Attribute("mathvariant") IsNot Nothing AndAlso e.Attribute("mathvariant").Value = "normal"
                Return Corsa(Testo(e), normale)
            Case "mfrac"
                If k.Count < 2 Then Return ""
                If e.Attribute("linethickness") IsNot Nothing AndAlso e.Attribute("linethickness").Value = "0" Then
                    Return "<m:d><m:dPr><m:begChr m:val=""(""/><m:endChr m:val="")""/></m:dPr><m:e><m:f><m:fPr><m:type m:val=""noBar""/></m:fPr><m:num>" & Converti(k(0)) & "</m:num><m:den>" & Converti(k(1)) & "</m:den></m:f></m:e></m:d>"
                End If
                Return "<m:f><m:num>" & Converti(k(0)) & "</m:num><m:den>" & Converti(k(1)) & "</m:den></m:f>"
            Case "mtable"
                Dim sbT As New StringBuilder()
                sbT.Append("<m:m>")
                For Each mtr As XElement In k
                    sbT.Append("<m:mr>")
                    For Each mtd As XElement In mtr.Elements()
                        sbT.Append("<m:e>")
                        For Each cc As XElement In mtd.Elements()
                            sbT.Append(Converti(cc))
                        Next
                        sbT.Append("</m:e>")
                    Next
                    sbT.Append("</m:mr>")
                Next
                sbT.Append("</m:m>")
                Return sbT.ToString()
            Case "msup"
                If k.Count < 2 Then Return ""
                If EGrande(k(0)) Then Return Nary(k(0).Value, Nothing, k(1), "subSup")
                Return "<m:sSup><m:e>" & Converti(k(0)) & "</m:e><m:sup>" & Converti(k(1)) & "</m:sup></m:sSup>"
            Case "msub"
                If k.Count < 2 Then Return ""
                If EGrande(k(0)) Then Return Nary(k(0).Value, k(1), Nothing, "subSup")
                Return "<m:sSub><m:e>" & Converti(k(0)) & "</m:e><m:sub>" & Converti(k(1)) & "</m:sub></m:sSub>"
            Case "msubsup"
                If k.Count < 3 Then Return ""
                If EGrande(k(0)) Then Return Nary(k(0).Value, k(1), k(2), "subSup")
                Return "<m:sSubSup><m:e>" & Converti(k(0)) & "</m:e><m:sub>" & Converti(k(1)) & "</m:sub><m:sup>" & Converti(k(2)) & "</m:sup></m:sSubSup>"
            Case "munder", "mover"
                If k.Count < 2 Then Return ""
                If EGrande(k(0)) Then
                    If nome = "munder" Then Return Nary(k(0).Value, k(1), Nothing, "undOvr")
                    Return Nary(k(0).Value, Nothing, k(1), "undOvr")
                End If
                If nome = "munder" Then Return "<m:limLow><m:e>" & Converti(k(0)) & "</m:e><m:lim>" & Converti(k(1)) & "</m:lim></m:limLow>"
                Return "<m:limUpp><m:e>" & Converti(k(0)) & "</m:e><m:lim>" & Converti(k(1)) & "</m:lim></m:limUpp>"
            Case "munderover"
                If k.Count < 3 Then Return ""
                If EGrande(k(0)) Then Return Nary(k(0).Value, k(1), k(2), "undOvr")
                Return "<m:sSubSup><m:e>" & Converti(k(0)) & "</m:e><m:sub>" & Converti(k(1)) & "</m:sub><m:sup>" & Converti(k(2)) & "</m:sup></m:sSubSup>"
            Case "msqrt"
                Dim sb As New StringBuilder()
                For Each c As XElement In k
                    sb.Append(Converti(c))
                Next
                Return "<m:rad><m:radPr><m:degHide m:val=""1""/></m:radPr><m:deg></m:deg><m:e>" & sb.ToString() & "</m:e></m:rad>"
            Case "mroot"
                If k.Count < 2 Then Return ""
                Return "<m:rad><m:deg>" & Converti(k(1)) & "</m:deg><m:e>" & Converti(k(0)) & "</m:e></m:rad>"
            Case Else
                Dim sb As New StringBuilder()
                For Each c As XElement In k
                    sb.Append(Converti(c))
                Next
                Return sb.ToString()
        End Select
    End Function

    ' Un gruppo che comincia e finisce con le parentesi si scrive come parentesi di Word, che si adattano all'altezza del contenuto.
    Private Shared Function ParentesiMrow(k As List(Of XElement)) As String
        If k.Count < 2 Then Return ""
        ' Un sistema (cases): la graffa a sinistra e la tabella, senza chiusura.
        If k.Count = 2 AndAlso k(0).Name.LocalName = "mo" AndAlso k(0).Value = "{" AndAlso k(1).Name.LocalName = "mtable" Then
            Return "<m:d><m:dPr><m:begChr m:val=""{""/><m:endChr m:val=""""/></m:dPr><m:e>" & Converti(k(1)) & "</m:e></m:d>"
        End If
        Dim primo As XElement = k(0)
        Dim ultimo As XElement = k(k.Count - 1)
        If primo.Name.LocalName <> "mo" OrElse ultimo.Name.LocalName <> "mo" Then Return ""
        Dim apre As String = primo.Value
        Dim chiude As String = ultimo.Value
        Dim ok As Boolean = (apre = "(" AndAlso chiude = ")") OrElse (apre = "[" AndAlso chiude = "]") OrElse (apre = "|" AndAlso chiude = "|") OrElse
                            (apre = ChrW(&H230A) AndAlso chiude = ChrW(&H230B)) OrElse (apre = ChrW(&H2308) AndAlso chiude = ChrW(&H2309))
        If Not ok Then Return ""
        Dim sb As New StringBuilder()
        For i As Integer = 1 To k.Count - 2
            sb.Append(Converti(k(i)))
        Next
        Return "<m:d><m:dPr><m:begChr m:val=""" & Escape(apre) & """/><m:endChr m:val=""" & Escape(chiude) & """/></m:dPr><m:e>" & sb.ToString() & "</m:e></m:d>"
    End Function

#End Region

End Class
