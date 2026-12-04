Imports System
Imports System.Collections.Generic
Imports System.Text
Imports System.Text.RegularExpressions

''' <summary>
''' La matematica detta a voce, con le parole della matematica: fratto, elevato a, per, più, meno, uguale, radice quadrata.
'''   - NomeSimbolo: il nome di un segno scritto da solo (quando si scrive o ci si sposta lettera per lettera).
'''   - Parla: una formula scritta con la notazione, detta per intero (con le frazioni, gli esponenti e le radici spiegati come fa WGFormula);
'''     se non si capisce (per esempio perché è scritta a metà) si dicono i segni uno per uno.
'''   - Trasforma: un testo letto dall'editor in un paragrafo con formule: se è fatto di segni matematici lo si dice con le parole
'''     della matematica, se è una frase si lascia com'è.
''' </summary>
Public NotInheritable Class WGMatematicaParlato

    Private Shared ReadOnly Nomi As New Dictionary(Of Char, String) From {
        {"+"c, "più"}, {"-"c, "meno"}, {ChrW(&H2212), "meno"}, {"*"c, "per"}, {ChrW(&HD7), "per"}, {ChrW(&H22C5), "per"}, {ChrW(&HB7), "per"},
        {"/"c, "fratto"}, {ChrW(&HF7), "diviso"}, {"^"c, "elevato a"}, {"_"c, "pedice"}, {"="c, "uguale"}, {"<"c, "minore di"}, {">"c, "maggiore di"},
        {ChrW(&H2264), "minore o uguale a"}, {ChrW(&H2265), "maggiore o uguale a"}, {ChrW(&H2260), "diverso da"}, {ChrW(&H2248), "circa uguale a"},
        {ChrW(&HB1), "più o meno"}, {"("c, "aperta tonda"}, {")"c, "chiusa tonda"}, {"["c, "aperta quadra"}, {"]"c, "chiusa quadra"},
        {"{"c, "aperta graffa"}, {"}"c, "chiusa graffa"}, {"|"c, "barra verticale"}, {"!"c, "fattoriale"}, {"%"c, "per cento"},
        {ChrW(&HB0), "gradi"}, {ChrW(&H221A), "radice quadrata di"}, {ChrW(&H3C0), "pi greco"}, {ChrW(&H221E), "infinito"},
        {ChrW(&HB2), "al quadrato"}, {ChrW(&HB3), "al cubo"}, {","c, "virgola"}, {";"c, "punto e virgola"}, {":"c, "due punti"}, {"."c, "punto"},
        {ChrW(&H2211), "sommatoria"}, {ChrW(&H222B), "integrale"}, {ChrW(&H220F), "produttoria"}, {ChrW(&H2202), "derivata parziale"},
        {ChrW(&H2192), "tende a"}, {ChrW(&H21D2), "implica"}, {ChrW(&H2208), "appartiene a"}, {ChrW(&H3B1), "alfa"}, {ChrW(&H3B2), "beta"},
        {ChrW(&H3B3), "gamma"}, {ChrW(&H3B4), "delta"}, {ChrW(&H3B8), "theta"}, {ChrW(&H3BB), "lambda"}, {ChrW(&H3BC), "mu"}, {ChrW(&H3C3), "sigma"},
        {ChrW(&H3C6), "fi"}, {ChrW(&H3C9), "omega"}
    }

    Private Shared ReadOnly SegniMatematici As String = "+-" & ChrW(&H2212) & "*/^=<>" & ChrW(&H2264) & ChrW(&H2265) & ChrW(&H2260) & ChrW(&HB1) & "()[]_" &
        ChrW(&H221A) & ChrW(&H3C0) & ChrW(&H221E) & ChrW(&HB2) & ChrW(&HB3) & ChrW(&HD7) & ChrW(&HF7) & ChrW(&H22C5)

    Private Sub New()
    End Sub

    ''' <summary>Il nome parlato di un segno, o una stringa vuota se non è un segno matematico.</summary>
    Public Shared Function NomeSimbolo(c As Char) As String
        Dim n As String = Nothing
        If Nomi.TryGetValue(c, n) Then Return n
        Return ""
    End Function

    ''' <summary>Una formula scritta con la notazione, detta con le parole della matematica.</summary>
    Public Shared Function Parla(notazione As String) As String
        Try
            If String.IsNullOrWhiteSpace(notazione) Then Return ""
            Dim errore As String = ""
            Dim mathml As String = NotazioneMatematica.AMathML(notazione, errore)
            If mathml <> "" Then
                Dim f As WGFormula = WGFormula.DaMathML(mathml)
                If f IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(f.Parlato) Then Return f.Parlato
            End If
        Catch ex As Exception
            Try
                Dim registro As New Logger()
                registro.ScriviLog("WGMatematicaParlato.Parla: " & ex.Message)
            Catch
            End Try
        End Try
        Return SegniAParole(notazione)
    End Function

    ''' <summary>Un testo letto dall'editor: se è fatto di segni matematici lo dice con le parole della matematica, altrimenti lo lascia.</summary>
    Public Shared Function Trasforma(testo As String) As String
        Try
            If String.IsNullOrWhiteSpace(testo) Then Return testo
            If testo.IndexOfAny(SegniMatematici.ToCharArray()) < 0 Then Return testo
            If HaParolaDiFrase(testo) Then Return testo
            Return Parla(testo)
        Catch ex As Exception
            Try
                Dim registro As New Logger()
                registro.ScriviLog("WGMatematicaParlato.Trasforma: " & ex.Message)
            Catch
            End Try
            Return testo
        End Try
    End Function

    ' Una parola di quattro lettere o più che non è una funzione o una lettera greca: è una frase, non una formula.
    Private Shared Function HaParolaDiFrase(testo As String) As Boolean
        For Each m As Match In Regex.Matches(testo, "[A-Za-zÀ-ÿ]{4,}")
            If Not NotazioneMatematica.ParolaNota(m.Value) Then Return True
        Next
        Return False
    End Function

    ' Ogni segno con il suo nome, il resto com'è.
    Private Shared Function SegniAParole(testo As String) As String
        Dim sb As New StringBuilder()
        For Each c As Char In testo
            Dim n As String = NomeSimbolo(c)
            If n <> "" Then
                sb.Append(" ").Append(n).Append(" ")
            Else
                sb.Append(c)
            End If
        Next
        Return Regex.Replace(sb.ToString(), "\s{2,}", " ").Trim()
    End Function

End Class
