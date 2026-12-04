Imports System
Imports System.Collections.Generic
Imports System.Security
Imports System.Text

''' <summary>
''' La notazione matematica di WinGabriel: si scrive una formula con la tastiera, in una forma lineare (come ASCIIMath, con in più i comandi
''' di LaTeX più comuni), e diventa MathML, che WGFormula legge in italiano e divide in parti da esplorare.
'''
'''   a/b                  frazione (gli operandi sono atomi: numero, lettera, gruppo fra parentesi o scritto con un comando)
'''   x^2   x_1  x_1^2     potenza, pedice, tutti e due
'''   sqrt(x)  root(3)(x)  radice quadrata, radice con indice
'''   frac(a)(b)           frazione con i gruppi
'''   sum_(i=1)^n  prod  int_0^1  lim_(x->0)   operatori grandi con limiti
'''   alpha pi inf         lettere greche e simboli; sin cos tan log ln lim: funzioni
'''   &lt;=  >=  !=  ->  +-  ...   operatori scritti con la tastiera
'''   \frac{a}{b}  \sqrt[3]{x}  \leq  \cdot ...   i comandi di LaTeX più usati
'''
'''   Dim errore As String = ""
'''   Dim mathml As String = NotazioneMatematica.AMathML("x^2 + 3x - 5 = 0", errore)
''' </summary>
Public NotInheritable Class NotazioneMatematica

    Private Enum TipoToken
        Numero
        Parola
        Comando
        Simbolo
    End Enum

    Private Structure Token
        Public Tipo As TipoToken
        Public Testo As String
        Public Sub New(t As TipoToken, s As String)
            Tipo = t
            Testo = s
        End Sub
    End Structure

    Private NotInheritable Class Nodo
        Public Xml As String
        ' Il contenuto senza parentesi, se è un gruppo.
        Public Interno As String = Nothing
        ' 0 normale, 1 operatore con limiti sopra e sotto (somma, produttoria, limite), 2 integrale (limiti di lato).
        Public Grande As Integer = 0
        Public Sub New(xml As String)
            Me.Xml = xml
        End Sub
    End Class

    Private NotInheritable Class ErroreNotazione
        Inherits Exception
        Public Sub New(messaggio As String)
            MyBase.New(messaggio)
        End Sub
    End Class

    Private Shared ReadOnly Greche As New Dictionary(Of String, String)(StringComparer.Ordinal) From {
        {"varpi", "ϖ"}, {"varrho", "ϱ"}, {"varsigma", "ς"}, {"Upsilon", "Υ"}, {"alpha", "α"}, {"beta", "β"}, {"gamma", "γ"}, {"delta", "δ"}, {"epsilon", "ε"}, {"varepsilon", "ε"}, {"zeta", "ζ"}, {"eta", "η"},
        {"theta", "θ"}, {"vartheta", "ϑ"}, {"iota", "ι"}, {"kappa", "κ"}, {"lambda", "λ"}, {"mu", "μ"}, {"nu", "ν"}, {"xi", "ξ"},
        {"pi", "π"}, {"rho", "ρ"}, {"sigma", "σ"}, {"tau", "τ"}, {"upsilon", "υ"}, {"phi", "φ"}, {"varphi", "ϕ"}, {"chi", "χ"},
        {"psi", "ψ"}, {"omega", "ω"}, {"Gamma", "Γ"}, {"Delta", "Δ"}, {"Theta", "Θ"}, {"Lambda", "Λ"}, {"Xi", "Ξ"}, {"Pi", "Π"},
        {"Sigma", "Σ"}, {"Phi", "Φ"}, {"Psi", "Ψ"}, {"Omega", "Ω"}, {"RR", "ℝ"}, {"NN", "ℕ"}, {"ZZ", "ℤ"}, {"QQ", "ℚ"}, {"CC", "ℂ"}
    }

    Private Shared ReadOnly Funzioni As New HashSet(Of String)(StringComparer.Ordinal) From {
        "sin", "cos", "tan", "cot", "sec", "csc", "arcsin", "arccos", "arctan", "sinh", "cosh", "tanh", "log", "ln", "exp", "max", "min",
        "det", "dim", "mod", "gcd", "sup", "inf", "sen", "tg", "cotg", "arcsen", "mcd"
    }

    ' Simboli scritti con una parola (o con un comando di LaTeX).
    ' Simboli che si scrivono solo come comandi di LaTeX (come parole normali si confonderebbero con lettere scritte di seguito).
    Private Shared ReadOnly SimboliComando As New Dictionary(Of String, String)(StringComparer.Ordinal) From {
        {"land", ChrW(&H2227)}, {"wedge", ChrW(&H2227)}, {"lor", ChrW(&H2228)}, {"vee", ChrW(&H2228)}, {"neg", ChrW(&HAC)}, {"lnot", ChrW(&HAC)},
        {"iff", ChrW(&H21D4)}, {"implies", ChrW(&H21D2)}, {"impliedby", ChrW(&H21D0)}, {"leftarrow", ChrW(&H2190)}, {"leftrightarrow", ChrW(&H2194)},
        {"mapsto", ChrW(&H21A6)}, {"cong", ChrW(&H2245)}, {"sim", ChrW(&H223C)}, {"simeq", ChrW(&H2243)}, {"propto", ChrW(&H221D)},
        {"subsetneq", ChrW(&H228A)}, {"supset", ChrW(&H2283)}, {"supseteq", ChrW(&H2287)}, {"setminus", ChrW(&H2216)}, {"triangle", ChrW(&H25B3)},
        {"therefore", ChrW(&H2234)}, {"because", ChrW(&H2235)}, {"ll", ChrW(&H226A)}, {"gg", ChrW(&H226B)}, {"ast", ChrW(&H2217)}, {"oplus", ChrW(&H2295)},
        {"otimes", ChrW(&H2297)}, {"aleph", ChrW(&H2135)}, {"ell", ChrW(&H2113)}, {"hbar", ChrW(&H210F)}, {"degree", ChrW(&HB0)}, {"top", ChrW(&H22A4)},
        {"bot", ChrW(&H22A5)}, {"nmid", ChrW(&H2224)}, {"notsubset", ChrW(&H2284)}, {"mp", ChrW(&H2213)}, {"uparrow", ChrW(&H2191)}, {"downarrow", ChrW(&H2193)}
    }

    Private Shared ReadOnly SimboliParola As New Dictionary(Of String, String)(StringComparer.Ordinal) From {
        {"infty", "∞"}, {"oo", "∞"}, {"xx", "×"}, {"times", "×"}, {"cdot", "⋅"}, {"div", "÷"}, {"pm", "±"}, {"mp", "∓"}, {"leq", "≤"}, {"le", "≤"},
        {"geq", "≥"}, {"ge", "≥"}, {"neq", "≠"}, {"ne", "≠"}, {"approx", "≈"}, {"to", "→"}, {"rightarrow", "→"}, {"Rightarrow", "⇒"},
        {"Leftrightarrow", "⇔"}, {"in", "∈"}, {"notin", "∉"}, {"cup", "∪"}, {"cap", "∩"}, {"subset", "⊂"}, {"subseteq", "⊆"},
        {"forall", "∀"}, {"exists", "∃"}, {"ldots", "…"}, {"cdots", "…"}, {"dots", "…"}, {"partial", "∂"}, {"nabla", "∇"}, {"emptyset", "∅"},
        {"angle", "∠"}, {"perp", "⊥"}, {"parallel", "∥"}, {"circ", "°"}
    }

    Private Shared ReadOnly ParoleChiave As New HashSet(Of String)(StringComparer.Ordinal) From {
        "sqrt", "root", "frac", "dfrac", "tfrac", "sum", "prod", "int", "oint", "lim", "abs", "floor", "ceil"
    }

    ' Le parole che si cercano a inizio di una serie di lettere, dalla più lunga.
    Private Shared _parole As List(Of String)

    Private Shared Function Parole() As List(Of String)
        If _parole Is Nothing Then
            Dim l As New List(Of String)()
            l.AddRange(Greche.Keys)
            l.AddRange(Funzioni)
            l.AddRange(SimboliParola.Keys)
            l.AddRange(ParoleChiave)
            l.Sort(Function(a As String, b As String) b.Length.CompareTo(a.Length))
            _parole = l
        End If
        Return _parole
    End Function

    Private Sub New()
    End Sub

    ' Vero se il nome è una funzione, una lettera greca, un simbolo o una parola chiave che la notazione sa trattare.
    Private Shared Function NomeNoto(nome As String) As Boolean
        Return Greche.ContainsKey(nome) OrElse Funzioni.Contains(nome) OrElse SimboliParola.ContainsKey(nome) OrElse ParoleChiave.Contains(nome)
    End Function

    ''' <summary>Vero se la parola è una funzione, una lettera greca o un simbolo che la notazione conosce (anche più attaccati, come sinx).</summary>
    Public Shared Function ParolaNota(parola As String) As Boolean
        If String.IsNullOrEmpty(parola) Then Return False
        Dim resto As String = parola
        While resto.Length > 0
            Dim trovata As String = Nothing
            For Each p As String In Parole()
                If resto.StartsWith(p, StringComparison.Ordinal) Then
                    trovata = p
                    Exit For
                End If
            Next
            If trovata Is Nothing Then Return False
            resto = resto.Substring(trovata.Length)
        End While
        Return True
    End Function

    ''' <summary>La formula scritta come MathML. Se non si capisce restituisce una stringa vuota e in errore dice cosa manca.</summary>
    Public Shared Function AMathML(testo As String, ByRef errore As String) As String
        errore = ""
        Try
            If String.IsNullOrWhiteSpace(testo) Then
                errore = "Formula vuota."
                Return ""
            End If
            Dim p As New Analizzatore(Dividi(testo))
            Dim corpo As String = p.Formula()
            Return "<math xmlns=""http://www.w3.org/1998/Math/MathML""><mrow>" & corpo & "</mrow></math>"
        Catch ex As ErroreNotazione
            errore = ex.Message
            Return ""
        Catch ex As Exception
            errore = "Formula non comprensibile."
            Try
                Dim registro As New wgcontrols.Logger()
                registro.ScriviLog("NotazioneMatematica.AMathML: " & ex.ToString())
            Catch
            End Try
            Return ""
        End Try
    End Function

#Region "Token"

    Private Shared Function Dividi(testo As String) As List(Of Token)
        Dim r As New List(Of Token)()
        Dim i As Integer = 0
        While i < testo.Length
            Dim c As Char = testo(i)
            If Char.IsWhiteSpace(c) Then
                i += 1
            ElseIf Char.IsDigit(c) Then
                Dim j As Integer = i
                While j < testo.Length AndAlso Char.IsDigit(testo(j))
                    j += 1
                End While
                If j + 1 < testo.Length AndAlso (testo(j) = "."c OrElse testo(j) = ","c) AndAlso Char.IsDigit(testo(j + 1)) Then
                    j += 1
                    While j < testo.Length AndAlso Char.IsDigit(testo(j))
                        j += 1
                    End While
                End If
                r.Add(New Token(TipoToken.Numero, testo.Substring(i, j - i)))
                i = j
            ElseIf Char.IsLetter(c) Then
                Dim j As Integer = i
                While j < testo.Length AndAlso Char.IsLetter(testo(j))
                    j += 1
                End While
                r.Add(New Token(TipoToken.Parola, testo.Substring(i, j - i)))
                i = j
            ElseIf c = "\"c Then
                Dim j As Integer = i + 1
                While j < testo.Length AndAlso Char.IsLetter(testo(j))
                    j += 1
                End While
                If j > i + 1 Then
                    r.Add(New Token(TipoToken.Comando, testo.Substring(i + 1, j - i - 1)))
                    i = j
                ElseIf j < testo.Length Then
                    ' "\," "\;" "\ " sono spazi, "\{" e "\}" sono le graffe vere.
                    Dim e As Char = testo(j)
                    If e = "{"c OrElse e = "}"c Then r.Add(New Token(TipoToken.Simbolo, "\" & e))
                    ' Due barre rovesciate: a capo di riga nelle matrici e nei sistemi.
                    If e = "\"c Then r.Add(New Token(TipoToken.Simbolo, "\\"))
                    i = j + 1
                Else
                    i = j
                End If
            Else
                Dim trovato As String = Nothing
                For Each op As String In New String() {"<=>", "...", "<=", ">=", "!=", "->", "=>", "+-", "-+", "~=", "-:"}
                    If String.CompareOrdinal(testo, i, op, 0, op.Length) = 0 Then
                        trovato = op
                        Exit For
                    End If
                Next
                If trovato Is Nothing Then trovato = c.ToString()
                r.Add(New Token(TipoToken.Simbolo, trovato))
                i += trovato.Length
            End If
        End While
        Return r
    End Function

#End Region

#Region "Analizzatore"

    Private NotInheritable Class Analizzatore

        Private ReadOnly _t As List(Of Token)
        Private _p As Integer

        Public Sub New(t As List(Of Token))
            _t = t
        End Sub

        Public Function Formula() As String
            Dim s As String = Sequenza("")
            If _p < _t.Count Then
                Throw New ErroreNotazione("Parentesi chiusa senza una parentesi aperta.")
            End If
            Return s
        End Function

        Private Function Fine() As Boolean
            Return _p >= _t.Count
        End Function

        Private Function Simbolo(testo As String) As Boolean
            Return _p < _t.Count AndAlso _t(_p).Tipo = TipoToken.Simbolo AndAlso _t(_p).Testo = testo
        End Function

        ' Gli elementi fino alla chiusura indicata ("" per la fine della formula): la chiusura non si consuma.
        Private Function Sequenza(chiusura As String, Optional indiceBarra As Integer = -1) As String
            Dim sb As New StringBuilder()
            While Not Fine()
                ' Per il valore assoluto la barra che chiude è quella trovata in anticipo: le altre aprono valori assoluti dentro.
                If chiusura <> "" AndAlso Simbolo(chiusura) AndAlso (chiusura <> "|" OrElse indiceBarra < 0 OrElse _p = indiceBarra) Then Exit While
                If chiusura = "" AndAlso _t(_p).Tipo = TipoToken.Simbolo AndAlso (_t(_p).Testo = ")" OrElse _t(_p).Testo = "]" OrElse _t(_p).Testo = "}") Then Exit While
                If chiusura <> "" AndAlso _t(_p).Tipo = TipoToken.Simbolo AndAlso (_t(_p).Testo = ")" OrElse _t(_p).Testo = "]" OrElse _t(_p).Testo = "}") Then
                    Throw New ErroreNotazione("Le parentesi non si chiudono come si sono aperte.")
                End If
                sb.Append(Elemento().Xml)
            End While
            If chiusura <> "" AndAlso Fine() Then
                Throw New ErroreNotazione("Manca la parentesi che chiude " & NomeChiusura(chiusura) & ".")
            End If
            Return sb.ToString()
        End Function

        Private Shared Function NomeChiusura(c As String) As String
            Select Case c
                Case ")" : Return "la parentesi tonda"
                Case "]" : Return "la parentesi quadra"
                Case Else : Return "la graffa"
            End Select
        End Function

        ' Un atomo con i suoi apici e pedici, e le frazioni con la barra.
        Private Function Elemento() As Nodo
            Dim n As Nodo = ConApiciPedici(Atomo())
            While Simbolo("/")
                _p += 1
                If Fine() Then Throw New ErroreNotazione("Manca il denominatore dopo la barra.")
                Dim d As Nodo = ConApiciPedici(Atomo())
                n = New Nodo("<mfrac>" & Contenuto(n) & Contenuto(d) & "</mfrac>")
            End While
            Return n
        End Function

        Private Function ConApiciPedici(basePrima As Nodo) As Nodo
            Dim pedice As Nodo = Nothing
            Dim apice As Nodo = Nothing
            While True
                If Simbolo("_") AndAlso pedice Is Nothing Then
                    _p += 1
                    If Fine() Then Throw New ErroreNotazione("Manca il pedice dopo il trattino basso.")
                    pedice = Atomo()
                ElseIf Simbolo("^") AndAlso apice Is Nothing Then
                    _p += 1
                    If Fine() Then Throw New ErroreNotazione("Manca l'esponente dopo l'accento circonflesso.")
                    apice = Atomo()
                ElseIf Simbolo("'") AndAlso apice Is Nothing Then
                    ' f'(x), f''(x): la derivata, uno o più apici.
                    Dim primi As String = ""
                    While Simbolo("'")
                        _p += 1
                        primi &= ChrW(&H2032)
                    End While
                    apice = New Nodo("<mo>" & primi & "</mo>")
                Else
                    Exit While
                End If
            End While
            If pedice Is Nothing AndAlso apice Is Nothing Then Return basePrima
            Dim b As String = basePrima.Xml
            Dim sotto As Boolean = basePrima.Grande = 1
            If pedice IsNot Nothing AndAlso apice IsNot Nothing Then
                Return New Nodo("<" & If(sotto, "munderover", "msubsup") & ">" & b & Contenuto(pedice) & Contenuto(apice) & "</" & If(sotto, "munderover", "msubsup") & ">")
            ElseIf pedice IsNot Nothing Then
                Return New Nodo("<" & If(sotto, "munder", "msub") & ">" & b & Contenuto(pedice) & "</" & If(sotto, "munder", "msub") & ">")
            End If
            Return New Nodo("<" & If(sotto, "mover", "msup") & ">" & b & Contenuto(apice) & "</" & If(sotto, "mover", "msup") & ">")
        End Function

        ' Un gruppo si usa senza le sue parentesi quando è l'argomento di una frazione, di un esponente, di una radice.
        Private Shared Function Contenuto(n As Nodo) As String
            If n.Interno IsNot Nothing Then Return "<mrow>" & n.Interno & "</mrow>"
            Return n.Xml
        End Function

        Private Function Atomo() As Nodo
            If Fine() Then Throw New ErroreNotazione("La formula finisce troppo presto.")
            Dim t As Token = _t(_p)
            Select Case t.Tipo
                Case TipoToken.Numero
                    _p += 1
                    Return New Nodo("<mn>" & Esc(t.Testo) & "</mn>")
                Case TipoToken.Parola
                    Return DaParola()
                Case TipoToken.Comando
                    _p += 1
                    Return DaComando(t.Testo)
                Case Else
                    Return DaSimbolo()
            End Select
        End Function

        Private Function DaSimbolo() As Nodo
            Dim s As String = _t(_p).Testo
            Select Case s
                Case "("
                    _p += 1
                    Return Gruppo("(", ")", True)
                Case "["
                    _p += 1
                    Return Gruppo("[", "]", True)
                Case "{"
                    _p += 1
                    Return Gruppo("", "}", False)
                Case "\{"
                    _p += 1
                    Return New Nodo("<mo>{</mo>")
                Case "\}"
                    _p += 1
                    Return New Nodo("<mo>}</mo>")
                Case "^", "_"
                    Throw New ErroreNotazione("Manca la base prima dell'esponente o del pedice.")
                Case "/"
                    Throw New ErroreNotazione("Manca il numeratore prima della barra.")
                Case "\\"
                    ' A capo fuori da una tabella: si ignora.
                    _p += 1
                    Return New Nodo("")
                Case "|"
                    ' Due barre verticali con qualcosa in mezzo sono un valore assoluto.
                    Dim fine As Integer = TrovaBarraChiusa()
                    If fine > _p + 1 Then
                        _p += 1
                        Dim dentro As String = Sequenza("|", fine)
                        _p += 1
                        Dim valoreAssoluto As New Nodo("<mrow><mo>|</mo>" & dentro & "<mo>|</mo></mrow>")
                        valoreAssoluto.Interno = dentro
                        Return valoreAssoluto
                    End If
            End Select
            _p += 1
            Return New Nodo("<mo>" & Esc(MappaOperatore(s)) & "</mo>")
        End Function

        ' La posizione della barra verticale che chiude un valore assoluto aperto in _p, allo stesso livello di parentesi; -1 se non c'è.
        Private Function TrovaBarraChiusa() As Integer
            Dim livello As Integer = 0
            Dim annidate As Integer = 0
            For i As Integer = _p + 1 To _t.Count - 1
                If _t(i).Tipo <> TipoToken.Simbolo Then Continue For
                Select Case _t(i).Testo
                    Case "(", "[", "{" : livello += 1
                    Case ")", "]", "}"
                        livello -= 1
                        If livello < 0 Then Return -1
                    Case "|"
                        If livello = 0 Then
                            ' Una barra che segue un operando e non ne precede un altro chiude; altrimenti apre un valore assoluto dentro.
                            Dim chiude As Boolean = i > 0 AndAlso FineOperando(_t(i - 1)) AndAlso Not (i + 1 < _t.Count AndAlso InizioOperando(_t(i + 1)))
                            If chiude Then
                                If annidate = 0 Then Return i
                                annidate -= 1
                            Else
                                annidate += 1
                            End If
                        End If
                End Select
            Next
            Return -1
        End Function

        ' Un token che può finire un operando (cifra, lettera, parentesi chiusa) o cominciarne uno.
        Private Shared Function FineOperando(k As Token) As Boolean
            Return k.Tipo = TipoToken.Numero OrElse k.Tipo = TipoToken.Parola OrElse (k.Tipo = TipoToken.Simbolo AndAlso (k.Testo = ")" OrElse k.Testo = "]" OrElse k.Testo = "}"))
        End Function

        Private Shared Function InizioOperando(k As Token) As Boolean
            Return k.Tipo = TipoToken.Numero OrElse k.Tipo = TipoToken.Parola OrElse k.Tipo = TipoToken.Comando OrElse (k.Tipo = TipoToken.Simbolo AndAlso (k.Testo = "(" OrElse k.Testo = "[" OrElse k.Testo = "{"))
        End Function

        ' Un gruppo fra parentesi (visibili o no): dentro c'è una sequenza che finisce con la chiusura.
        Private Function Gruppo(apre As String, chiude As String, visibile As Boolean) As Nodo
            Dim interno As String = Sequenza(chiude)
            _p += 1
            Dim n As Nodo
            If visibile Then
                n = New Nodo("<mrow><mo>" & apre & "</mo>" & interno & "<mo>" & chiude & "</mo></mrow>")
            Else
                n = New Nodo("<mrow>" & interno & "</mrow>")
            End If
            n.Interno = interno
            Return n
        End Function

        ' Una serie di lettere: una parola nota a inizio serie, altrimenti la prima lettera da sola.
        Private Function DaParola() As Nodo
            Dim w As String = _t(_p).Testo
            Dim trovata As String = Nothing
            For Each p As String In Parole()
                ' Le parole di due lettere dei comandi di LaTeX (le, ge, ne, to) scritte semplici sono più spesso due lettere separate.
                If p.Length = 2 AndAlso (p = "le" OrElse p = "ge" OrElse p = "ne" OrElse p = "to") Then Continue For
                If w.StartsWith(p, StringComparison.Ordinal) Then
                    trovata = p
                    Exit For
                End If
            Next
            If trovata Is Nothing Then
                Dim lettera As String = w.Substring(0, 1)
                Consuma(1)
                ' f(x), f'(x), g(x), h(x): una funzione con il suo argomento, che si legge "f di x" (con gli apici, "f primo di x").
                If lettera = "f" OrElse lettera = "g" OrElse lettera = "h" Then
                    Dim salto As Integer = 0
                    While _p + salto < _t.Count AndAlso _t(_p + salto).Tipo = TipoToken.Simbolo AndAlso _t(_p + salto).Testo = "'"
                        salto += 1
                    End While
                    If _p + salto < _t.Count AndAlso _t(_p + salto).Tipo = TipoToken.Simbolo AndAlso _t(_p + salto).Testo = "(" Then
                        Dim primi As String = ""
                        For k As Integer = 1 To salto
                            primi &= ChrW(&H2032)
                        Next
                        _p += salto + 1
                        Dim argomento As Nodo = Gruppo("(", ")", True)
                        Dim testa As String = "<mi>" & lettera & "</mi>"
                        If primi <> "" Then testa = "<msup>" & testa & "<mo>" & primi & "</mo></msup>"
                        Return New Nodo("<mrow>" & testa & "<mo>(</mo>" & argomento.Interno & "<mo>)</mo></mrow>")
                    End If
                End If
                Return New Nodo("<mi>" & Esc(lettera) & "</mi>")
            End If
            Consuma(trovata.Length)
            Return DaNome(trovata)
        End Function

        Private Sub Consuma(quante As Integer)
            Dim w As String = _t(_p).Testo
            If quante >= w.Length Then
                _p += 1
            Else
                _t(_p) = New Token(TipoToken.Parola, w.Substring(quante))
            End If
        End Sub

        Private Function DaComando(nome As String) As Nodo
            Select Case nome
                Case "left", "right"
                    ' Parentesi che si adattano: il delimitatore che segue è una parentesi normale (e chiude il gruppo che apre); il punto non si scrive.
                    If Not Fine() AndAlso Simbolo(".") Then _p += 1
                    Return New Nodo("")
                Case "quad", "qquad", "space", "enspace", "displaystyle", "textstyle", "scriptstyle", "limits", "nolimits",
                     "big", "Big", "bigg", "Bigg", "bigl", "bigr", "Bigl", "Bigr"
                    ' Spazi e comandi di aspetto: non cambiano il significato.
                    Return New Nodo("")
                Case "prime"
                    Return New Nodo("<mo>" & ChrW(&H2032) & "</mo>")
                Case "mid", "vert"
                    Return New Nodo("<mo>:</mo>")
                Case "text", "textbf", "textit", "mathrm", "operatorname"
                    Return TestoLibero()
                Case "mathbf", "mathit"
                    Return Atomo()
                Case "mathbb"
                    Dim lettera As String = LeggiGruppoTesto()
                    Select Case lettera
                        Case "R" : lettera = ChrW(&H211D).ToString()
                        Case "N" : lettera = ChrW(&H2115).ToString()
                        Case "Z" : lettera = ChrW(&H2124).ToString()
                        Case "Q" : lettera = ChrW(&H211A).ToString()
                        Case "C" : lettera = ChrW(&H2102).ToString()
                    End Select
                    Return New Nodo("<mi>" & Esc(lettera) & "</mi>")
                Case "vec", "overrightarrow"
                    Return Accento(ChrW(&H2192).ToString())
                Case "overline", "bar"
                    Return Accento(ChrW(&HAF).ToString())
                Case "hat", "widehat"
                    Return Accento("^")
                Case "tilde", "widetilde"
                    Return Accento("~")
                Case "dot"
                    Return Accento(ChrW(&H2D9).ToString())
                Case "binom"
                    Dim alto As Nodo = Atomo()
                    Dim basso As Nodo = Atomo()
                    Return New Nodo("<mfrac linethickness=""0"">" & Contenuto(alto) & Contenuto(basso) & "</mfrac>")
                Case "begin"
                    Return Ambiente()
            End Select
            Dim simboloComando As String = Nothing
            If SimboliComando.TryGetValue(nome, simboloComando) Then Return New Nodo("<mo>" & simboloComando & "</mo>")
            ' Un comando che non si conosce non fa fallire la formula: si legge come testo.
            If Not NomeNoto(nome) Then Return New Nodo("<mtext>" & Esc(nome) & "</mtext>")
            Return DaNome(nome)
        End Function

        ' Il testo scritto fra graffe (o la parola che segue), senza guardare cosa contiene: parole attaccate da uno spazio.
        Private Function LeggiGruppoTesto() As String
            If Fine() Then Return ""
            If Not Simbolo("{") Then
                Dim t As String = _t(_p).Testo
                _p += 1
                Return t
            End If
            _p += 1
            Dim sb As New StringBuilder()
            Dim livello As Integer = 1
            While Not Fine()
                Dim k As Token = _t(_p)
                _p += 1
                If k.Tipo = TipoToken.Simbolo AndAlso k.Testo = "{" Then livello += 1
                If k.Tipo = TipoToken.Simbolo AndAlso k.Testo = "}" Then
                    livello -= 1
                    If livello = 0 Then Exit While
                End If
                If sb.Length > 0 Then sb.Append(" ")
                sb.Append(k.Testo)
            End While
            Return sb.ToString()
        End Function

        Private Function TestoLibero() As Nodo
            If Not Simbolo("{") Then Return Atomo()
            Return New Nodo("<mtext>" & Esc(LeggiGruppoTesto()) & "</mtext>")
        End Function

        ' Una lettera o un gruppo con un segno sopra: freccia (vettore), linea, cappuccio.
        Private Function Accento(segno As String) As Nodo
            Dim a As Nodo = Atomo()
            Return New Nodo("<mover>" & Contenuto(a) & "<mo>" & Esc(segno) & "</mo></mover>")
        End Function

        ' \begin{matrix} 1 & 2 \\ 3 & 4 \end{matrix} e simili: una tabella, con le parentesi che il nome dell'ambiente dice.
        Private Function Ambiente() As Nodo
            Dim nome As String = LeggiGruppoTesto().Replace(" ", "")
            ' array{cc}: le colonne indicate non servono.
            If nome = "array" AndAlso Simbolo("{") Then LeggiGruppoTesto()
            Dim righe As New StringBuilder()
            Do
                Dim celle As New StringBuilder()
                Do
                    Dim contenuto As New StringBuilder()
                    While Not Fine() AndAlso Not Simbolo("&") AndAlso Not Simbolo("\\") AndAlso Not (_t(_p).Tipo = TipoToken.Comando AndAlso _t(_p).Testo = "end")
                        contenuto.Append(Elemento().Xml)
                    End While
                    celle.Append("<mtd><mrow>").Append(contenuto.ToString()).Append("</mrow></mtd>")
                    If Simbolo("&") Then
                        _p += 1
                        Continue Do
                    End If
                    Exit Do
                Loop
                righe.Append("<mtr>").Append(celle.ToString()).Append("</mtr>")
                If Simbolo("\\") Then
                    _p += 1
                    Continue Do
                End If
                Exit Do
            Loop
            If Fine() OrElse Not (_t(_p).Tipo = TipoToken.Comando AndAlso _t(_p).Testo = "end") Then
                Throw New ErroreNotazione("Manca la fine della tabella.")
            End If
            _p += 1
            LeggiGruppoTesto()
            Dim tabella As String = "<mtable>" & righe.ToString() & "</mtable>"
            Select Case nome
                Case "pmatrix"
                    Return New Nodo("<mrow><mo>(</mo>" & tabella & "<mo>)</mo></mrow>")
                Case "bmatrix"
                    Return New Nodo("<mrow><mo>[</mo>" & tabella & "<mo>]</mo></mrow>")
                Case "vmatrix"
                    Return New Nodo("<mrow><mo>|</mo>" & tabella & "<mo>|</mo></mrow>")
                Case "Bmatrix"
                    Return New Nodo("<mrow><mo>{</mo>" & tabella & "<mo>}</mo></mrow>")
                Case "cases"
                    Return New Nodo("<mrow><mo>{</mo>" & tabella & "</mrow>")
            End Select
            ' Equazioni allineate (aligned, align...): la tabella è un elenco di equazioni, non una matrice.
            Select Case nome
                Case "aligned", "align", "alignat", "eqnarray", "gather", "gathered", "split", "multline"
                    Return New Nodo("<mtable data-env=""allineate"">" & righe.ToString() & "</mtable>")
            End Select
            Return New Nodo(tabella)
        End Function

        ' Un nome (parola o comando) con il suo significato.
        Private Function DaNome(nome As String) As Nodo
            Dim greca As String = Nothing
            If Greche.TryGetValue(nome, greca) Then Return New Nodo("<mi>" & greca & "</mi>")
            ' "inf" da solo è l'infinito; con un pedice (inf_x) è l'estremo inferiore.
            If nome = "inf" AndAlso Not Simbolo("_") Then Return New Nodo("<mo>" & ChrW(&H221E) & "</mo>")
            If Funzioni.Contains(nome) Then
                ' sin(x), cos(x), log(x)...: la funzione con il suo argomento fra parentesi è un solo elemento (così sin(x)/x è una frazione di seno di x).
                If Simbolo("(") Then
                    _p += 1
                    Dim argomentoFunzione As Nodo = Gruppo("(", ")", True)
                    Return New Nodo("<mrow><mi mathvariant=""normal"">" & Esc(nome) & "</mi><mo>(</mo>" & argomentoFunzione.Interno & "<mo>)</mo></mrow>")
                End If
                Return New Nodo("<mi mathvariant=""normal"">" & Esc(nome) & "</mi>")
            End If
            Dim segno As String = Nothing
            If SimboliParola.TryGetValue(nome, segno) Then Return New Nodo("<mo>" & segno & "</mo>")
            Select Case nome
                Case "sqrt"
                    If Simbolo("[") Then
                        _p += 1
                        Dim indice As String = Sequenza("]")
                        _p += 1
                        Dim radicando As Nodo = Atomo()
                        Return New Nodo("<mroot>" & Contenuto(radicando) & "<mrow>" & indice & "</mrow></mroot>")
                    End If
                    Return New Nodo("<msqrt>" & Contenuto(Atomo()) & "</msqrt>")
                Case "root"
                    Dim indice As Nodo = Atomo()
                    Dim radicando As Nodo = Atomo()
                    Return New Nodo("<mroot>" & Contenuto(radicando) & Contenuto(indice) & "</mroot>")
                Case "frac", "dfrac", "tfrac"
                    Dim num As Nodo = Atomo()
                    Dim den As Nodo = Atomo()
                    Return New Nodo("<mfrac>" & Contenuto(num) & Contenuto(den) & "</mfrac>")
                Case "sum"
                    Return Grande("∑", 1)
                Case "prod"
                    Return Grande("∏", 1)
                Case "int"
                    Return Grande("∫", 2)
                Case "oint"
                    Return Grande("∮", 2)
                Case "lim"
                    Dim n As New Nodo("<mi mathvariant=""normal"">lim</mi>")
                    n.Grande = 1
                    Return n
                Case "abs"
                    Return New Nodo("<mrow><mo>|</mo>" & Contenuto(Atomo()) & "<mo>|</mo></mrow>")
                Case "floor"
                    Return New Nodo("<mrow><mo>⌊</mo>" & Contenuto(Atomo()) & "<mo>⌋</mo></mrow>")
                Case "ceil"
                    Return New Nodo("<mrow><mo>⌈</mo>" & Contenuto(Atomo()) & "<mo>⌉</mo></mrow>")
            End Select
            Throw New ErroreNotazione("Parola non conosciuta: " & nome & ".")
        End Function

        Private Shared Function Grande(simbolo As String, tipo As Integer) As Nodo
            Dim n As New Nodo("<mo>" & simbolo & "</mo>")
            n.Grande = tipo
            Return n
        End Function

        Private Shared Function MappaOperatore(s As String) As String
            Select Case s
                Case "*" : Return "⋅"
                Case "<=" : Return "≤"
                Case ">=" : Return "≥"
                Case "!=" : Return "≠"
                Case "->" : Return "→"
                Case "=>" : Return "⇒"
                Case "<=>" : Return "⇔"
                Case "+-" : Return "±"
                Case "-+" : Return "∓"
                Case "..." : Return "…"
                Case "~=" : Return "≈"
                Case "-:" : Return "÷"
                Case "-" : Return "−"
            End Select
            Return s
        End Function

        Private Shared Function Esc(s As String) As String
            Return SecurityElement.Escape(s)
        End Function

    End Class

#End Region

End Class
