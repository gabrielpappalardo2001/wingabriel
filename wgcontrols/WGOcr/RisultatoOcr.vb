Imports System.Drawing
Imports System.Net
Imports System.Text

''' <summary>Il sistema che legge il testo nelle immagini, scelto nelle impostazioni (voce Riconoscimento caratteri).</summary>
Public Enum SistemaOcr
    PaddleOcr
    Tesseract
    Gemini
End Enum

''' <summary>
''' Il risultato del riconoscimento di una o più pagine: il testo semplice, lo stesso testo in HTML (paragrafi, titoli e tabelle) e se ci
''' sono tabelle, nel qual caso conviene salvarlo come documento Word.
''' </summary>
Public Class RisultatoOcr
    ''' <summary>Il testo, un paragrafo per riga; le celle delle tabelle sono separate da tabulazioni.</summary>
    Public Property Testo As String = ""
    ''' <summary>Il corpo HTML con paragrafi, titoli e tabelle.</summary>
    Public Property Html As String = ""
    Public Property HaTabelle As Boolean
    ''' <summary>Il motivo per cui il riconoscimento non è riuscito, da mostrare all'utente; vuoto se è riuscito.</summary>
    Public Property Errore As String = ""
    ''' <summary>Vero se mancano i modelli e il centro di controllo li sta scaricando (l'utente è già avvisato).</summary>
    Public Property ModelliInScaricamento As Boolean
    ''' <summary>Il sistema che ha letto davvero il testo.</summary>
    Public Property SistemaUsato As SistemaOcr

    Public ReadOnly Property HaTesto As Boolean
        Get
            Return Not String.IsNullOrWhiteSpace(Testo)
        End Get
    End Property
End Class

''' <summary>Una riga di testo riconosciuta, con il suo quadrilatero nella pagina.</summary>
Friend Class RigaOcr
    Public Punti As PointF()
    Public Riquadro As RectangleF
    Public Testo As String = ""
    Public Fiducia As Double

    Public ReadOnly Property CentroX As Single
        Get
            Return Riquadro.Left + Riquadro.Width / 2
        End Get
    End Property

    Public ReadOnly Property CentroY As Single
        Get
            Return Riquadro.Top + Riquadro.Height / 2
        End Get
    End Property
End Class

''' <summary>Una zona della pagina trovata dal modello dell'impaginazione (titolo, testo, tabella, immagine...).</summary>
Friend Class BloccoOcr
    Public Tipo As String = "text"
    Public Riquadro As RectangleF
    Public Punteggio As Double
    Public Righe As New List(Of RigaOcr)()
    ''' <summary>Per le tabelle: il codice HTML della tabella già riempita.</summary>
    Public HtmlTabella As String = ""
    ''' <summary>Per le tabelle: il testo, una riga della tabella per riga, celle separate da tabulazione.</summary>
    Public TestoTabella As String = ""

    Public ReadOnly Property ETabella As Boolean
        Get
            Return String.Equals(Tipo, "table", StringComparison.OrdinalIgnoreCase)
        End Get
    End Property
End Class

''' <summary>Un pezzo del documento finale nell'ordine di lettura.</summary>
Friend Class ElementoOcr
    Public Enum TipoElemento
        Titolo
        Paragrafo
        Tabella
        ''' <summary>Una pagina già in HTML (quella restituita da Gemini).</summary>
        HtmlLibero
    End Enum

    Public Tipo As TipoElemento
    Public Testo As String = ""
    Public Html As String = ""

    Public Shared Function Paragrafo(testo As String) As ElementoOcr
        Return New ElementoOcr With {.Tipo = TipoElemento.Paragrafo, .Testo = testo}
    End Function

    Public Shared Function Titolo(testo As String) As ElementoOcr
        Return New ElementoOcr With {.Tipo = TipoElemento.Titolo, .Testo = testo}
    End Function
End Class

''' <summary>Trasforma gli elementi riconosciuti in testo semplice e in HTML.</summary>
Friend NotInheritable Class ComposizioneOcr

    Private Shared ReadOnly log As New wgcontrols.Logger()

    Private Sub New()
    End Sub

    Public Shared Function Componi(pagine As List(Of List(Of ElementoOcr))) As RisultatoOcr
        Dim risultato As New RisultatoOcr()
        Try
            Dim testo As New StringBuilder()
            Dim html As New StringBuilder()
            Dim piuPagine As Boolean = pagine.Count > 1
            For indice As Integer = 0 To pagine.Count - 1
                Dim elementi As List(Of ElementoOcr) = pagine(indice)
                If piuPagine Then
                    Dim intestazione As String = TestiOcr.Componi(TestiOcr.IntestazionePagina, "numero", (indice + 1).ToString())
                    If testo.Length > 0 Then testo.AppendLine()
                    testo.AppendLine(intestazione)
                    html.Append("<h2>").Append(WebUtility.HtmlEncode(intestazione)).Append("</h2>")
                End If
                For Each elemento As ElementoOcr In elementi
                    Select Case elemento.Tipo
                        Case ElementoOcr.TipoElemento.Tabella
                            risultato.HaTabelle = True
                            testo.AppendLine(elemento.Testo.TrimEnd())
                            html.Append(elemento.Html)
                        Case ElementoOcr.TipoElemento.HtmlLibero
                            If elemento.Html.IndexOf("<table", StringComparison.OrdinalIgnoreCase) >= 0 Then risultato.HaTabelle = True
                            testo.AppendLine(elemento.Testo.Trim())
                            html.Append(elemento.Html)
                        Case ElementoOcr.TipoElemento.Titolo
                            testo.AppendLine(elemento.Testo)
                            html.Append(If(piuPagine, "<h3>", "<h2>")).Append(WebUtility.HtmlEncode(elemento.Testo)).Append(If(piuPagine, "</h3>", "</h2>"))
                        Case Else
                            testo.AppendLine(elemento.Testo)
                            html.Append("<p>").Append(WebUtility.HtmlEncode(elemento.Testo)).Append("</p>")
                    End Select
                Next
            Next
            risultato.Testo = testo.ToString().Trim()
            risultato.Html = html.ToString()
        Catch ex As Exception
            log.ScriviLog("ComposizioneOcr.Componi: " & ex.ToString())
            risultato.Errore = TestiOcr.ErrComposizione
        End Try
        Return risultato
    End Function

    ''' <summary>Un documento HTML completo da salvare in Word.</summary>
    Public Shared Function DocumentoHtml(corpo As String, titolo As String) As String
        Return "<html><head><meta charset=""utf-8""><title>" & WebUtility.HtmlEncode(If(titolo, "")) & "</title></head><body>" & corpo & "</body></html>"
    End Function

End Class
