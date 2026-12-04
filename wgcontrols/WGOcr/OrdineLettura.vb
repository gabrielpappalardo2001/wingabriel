Imports System.Drawing
Imports System.Text

''' <summary>
''' Mette le righe riconosciute nell'ordine in cui si leggono: le assegna ai blocchi dell'impaginazione, ordina i blocchi (colonne affiancate
''' una dopo l'altra) e forma titoli, paragrafi e tabelle. Senza impaginazione divide il testo in paragrafi guardando gli spazi tra le righe.
''' </summary>
Friend NotInheritable Class OrdineLettura

    Private Shared ReadOnly log As New wgcontrols.Logger()

    Private Shared ReadOnly TipiTitolo As String() = {"doc_title", "paragraph_title"}
    ' I caratteri con cui finisce un periodo (le virgolette tipografiche scritte con il codice: VB le prenderebbe per virgolette di stringa).
    Private Shared ReadOnly CaratteriFinePeriodo As String = ".!?:;" & ChrW(187) & ChrW(8221) & ChrW(34)
    ' In questi blocchi ogni riga è a sé (indici, bibliografie, formule).
    Private Shared ReadOnly TipiRigaPerRiga As String() = {"content", "reference", "reference_content", "algorithm", "formula", "formula_number"}

    Private Sub New()
    End Sub

    ''' <summary>Una riga come si vede sulla pagina: i pezzi rilevati alla stessa altezza, da sinistra a destra.</summary>
    Public Class RigaVisiva
        Public Testo As String = ""
        Public Riquadro As RectangleF
    End Class

    Public Shared Function Componi(righe As List(Of RigaOcr), blocchi As List(Of BloccoOcr), larghezzaPagina As Integer, altezzaPagina As Integer) As List(Of ElementoOcr)
        Dim risultato As New List(Of ElementoOcr)()
        Try
            For Each b As BloccoOcr In blocchi
                b.Righe.Clear()
            Next
            Dim orfane As New List(Of RigaOcr)()
            For Each riga As RigaOcr In righe
                Dim scelto As BloccoOcr = Nothing
                For Each b As BloccoOcr In blocchi
                    If Not RectangleF.Inflate(b.Riquadro, 3, 3).Contains(riga.CentroX, riga.CentroY) Then Continue For
                    If scelto Is Nothing Then
                        scelto = b
                    ElseIf b.ETabella AndAlso Not scelto.ETabella Then
                        scelto = b
                    ElseIf b.ETabella = scelto.ETabella AndAlso b.Riquadro.Width * b.Riquadro.Height < scelto.Riquadro.Width * scelto.Riquadro.Height Then
                        scelto = b
                    End If
                Next
                If scelto Is Nothing Then
                    orfane.Add(riga)
                Else
                    scelto.Righe.Add(riga)
                End If
            Next
            Dim tutti As New List(Of BloccoOcr)(blocchi.Where(Function(b) b.Righe.Count > 0 OrElse b.HtmlTabella <> ""))
            tutti.AddRange(BlocchiDaOrfane(orfane))
            For Each b As BloccoOcr In Ordina(tutti, larghezzaPagina)
                risultato.AddRange(ElementiDelBlocco(b))
            Next
        Catch ex As Exception
            log.ScriviLog("OrdineLettura.Componi: " & ex.ToString())
            ' Come ultima risorsa, le righe nell'ordine del rilevamento.
            risultato.Clear()
            For Each riga As RigaOcr In righe
                risultato.Add(ElementoOcr.Paragrafo(riga.Testo))
            Next
        End Try
        Return risultato
    End Function

    ''' <summary>Le righe fuori da ogni blocco (o tutte, senza impaginazione) si raggruppano in blocchi di testo vicini.</summary>
    Private Shared Function BlocchiDaOrfane(orfane As List(Of RigaOcr)) As List(Of BloccoOcr)
        Dim gruppi As New List(Of BloccoOcr)()
        Try
            If orfane.Count = 0 Then Return gruppi
            Dim altezzaTipica As Double = Mediana(orfane.Select(Function(r) CDbl(r.Riquadro.Height)).ToList())
            For Each riga As RigaOcr In orfane.OrderBy(Function(r) r.Riquadro.Top)
                Dim scelto As BloccoOcr = Nothing
                For Each g As BloccoOcr In gruppi
                    Dim distanzaVerticale As Double = riga.Riquadro.Top - g.Riquadro.Bottom
                    Dim sovrapposizioneOrizzontale As Double = Math.Min(riga.Riquadro.Right, g.Riquadro.Right) - Math.Max(riga.Riquadro.Left, g.Riquadro.Left)
                    If distanzaVerticale < altezzaTipica * 1.5 AndAlso sovrapposizioneOrizzontale > Math.Min(riga.Riquadro.Width, g.Riquadro.Width) * 0.3 Then
                        scelto = g
                        Exit For
                    End If
                Next
                If scelto Is Nothing Then
                    scelto = New BloccoOcr With {.Tipo = "text", .Riquadro = riga.Riquadro}
                    gruppi.Add(scelto)
                Else
                    scelto.Riquadro = RectangleF.Union(scelto.Riquadro, riga.Riquadro)
                End If
                scelto.Righe.Add(riga)
            Next
        Catch ex As Exception
            log.ScriviLog("OrdineLettura.BlocchiDaOrfane: " & ex.ToString())
        End Try
        Return gruppi
    End Function

    ''' <summary>
    ''' Ordine dei blocchi: dall'alto in basso; i blocchi stretti affiancati (colonne) si leggono prima tutta la colonna di sinistra e poi quella
    ''' di destra, fino al successivo blocco largo quanto la pagina.
    ''' </summary>
    Private Shared Function Ordina(blocchi As List(Of BloccoOcr), larghezzaPagina As Integer) As List(Of BloccoOcr)
        Dim risultato As New List(Of BloccoOcr)()
        Try
            Dim meta As Single = larghezzaPagina / 2.0F
            Dim sospesi As New List(Of BloccoOcr)()
            Dim svuota As Action = Sub()
                                       If sospesi.Count = 0 Then Return
                                       Dim sinistra As List(Of BloccoOcr) = sospesi.Where(Function(b) b.Riquadro.Left + b.Riquadro.Width / 2 < meta).OrderBy(Function(b) b.Riquadro.Top).ToList()
                                       Dim destra As List(Of BloccoOcr) = sospesi.Where(Function(b) b.Riquadro.Left + b.Riquadro.Width / 2 >= meta).OrderBy(Function(b) b.Riquadro.Top).ToList()
                                       Dim colonne As Boolean = sinistra.Any(Function(s) destra.Any(Function(d) Math.Min(s.Riquadro.Bottom, d.Riquadro.Bottom) - Math.Max(s.Riquadro.Top, d.Riquadro.Top) > 0))
                                       If colonne Then
                                           risultato.AddRange(sinistra)
                                           risultato.AddRange(destra)
                                       Else
                                           risultato.AddRange(sospesi.OrderBy(Function(b) b.Riquadro.Top).ThenBy(Function(b) b.Riquadro.Left))
                                       End If
                                       sospesi.Clear()
                                   End Sub
            For Each b As BloccoOcr In blocchi.OrderBy(Function(x) x.Riquadro.Top).ThenBy(Function(x) x.Riquadro.Left)
                If b.Riquadro.Width >= larghezzaPagina * 0.55 Then
                    svuota()
                    risultato.Add(b)
                Else
                    sospesi.Add(b)
                End If
            Next
            svuota()
        Catch ex As Exception
            log.ScriviLog("OrdineLettura.Ordina: " & ex.ToString())
            Return blocchi
        End Try
        Return risultato
    End Function

    Private Shared Function ElementiDelBlocco(blocco As BloccoOcr) As List(Of ElementoOcr)
        Dim risultato As New List(Of ElementoOcr)()
        Try
            If blocco.ETabella AndAlso blocco.HtmlTabella <> "" Then
                risultato.Add(New ElementoOcr With {.Tipo = ElementoOcr.TipoElemento.Tabella, .Html = blocco.HtmlTabella, .Testo = blocco.TestoTabella})
                Return risultato
            End If
            Dim visive As List(Of RigaVisiva) = RigheVisive(blocco.Righe)
            If visive.Count = 0 Then Return risultato
            If TipiTitolo.Contains(blocco.Tipo) Then
                risultato.Add(ElementoOcr.Titolo(Unisci(visive.Select(Function(v) v.Testo))))
                Return risultato
            End If
            If TipiRigaPerRiga.Contains(blocco.Tipo) OrElse blocco.ETabella Then
                For Each v As RigaVisiva In visive
                    risultato.Add(ElementoOcr.Paragrafo(v.Testo))
                Next
                Return risultato
            End If
            ' Paragrafi: si va a capo dove lo spazio tra le righe è più grande del solito, o dopo una riga corta che finisce con un punto.
            Dim altezzaTipica As Double = Mediana(visive.Select(Function(v) CDbl(v.Riquadro.Height)).ToList())
            Dim destraBlocco As Single = visive.Max(Function(v) v.Riquadro.Right)
            Dim sinistraBlocco As Single = visive.Min(Function(v) v.Riquadro.Left)
            Dim larghezzaBlocco As Single = Math.Max(1, destraBlocco - sinistraBlocco)
            Dim corrente As New List(Of String)()
            For i As Integer = 0 To visive.Count - 1
                If i > 0 Then
                    Dim precedente As RigaVisiva = visive(i - 1)
                    Dim spazio As Double = visive(i).Riquadro.Top - precedente.Riquadro.Bottom
                    Dim rigaCorta As Boolean = (destraBlocco - precedente.Riquadro.Right) > larghezzaBlocco * 0.25
                    Dim finePeriodo As Boolean = precedente.Testo.Length > 0 AndAlso CaratteriFinePeriodo.IndexOf(precedente.Testo(precedente.Testo.Length - 1)) >= 0
                    If spazio > altezzaTipica * 0.9 OrElse (rigaCorta AndAlso finePeriodo) Then
                        risultato.Add(ElementoOcr.Paragrafo(Unisci(corrente)))
                        corrente.Clear()
                    End If
                End If
                corrente.Add(visive(i).Testo)
            Next
            If corrente.Count > 0 Then risultato.Add(ElementoOcr.Paragrafo(Unisci(corrente)))
        Catch ex As Exception
            log.ScriviLog("OrdineLettura.ElementiDelBlocco: " & ex.ToString())
        End Try
        Return risultato
    End Function

    ''' <summary>Raggruppa i pezzi alla stessa altezza in righe visive, dall'alto in basso, ognuna da sinistra a destra.</summary>
    Public Shared Function RigheVisive(righe As List(Of RigaOcr)) As List(Of RigaVisiva)
        Dim risultato As New List(Of RigaVisiva)()
        Try
            Dim gruppi As New List(Of List(Of RigaOcr))()
            Dim fasce As New List(Of RectangleF)()
            For Each riga As RigaOcr In righe.OrderBy(Function(r) r.CentroY)
                Dim aggiunta As Boolean = False
                If gruppi.Count > 0 Then
                    Dim fascia As RectangleF = fasce(fasce.Count - 1)
                    Dim sovrapposta As Double = Math.Min(fascia.Bottom, riga.Riquadro.Bottom) - Math.Max(fascia.Top, riga.Riquadro.Top)
                    If sovrapposta >= Math.Min(fascia.Height, riga.Riquadro.Height) * 0.5 Then
                        gruppi(gruppi.Count - 1).Add(riga)
                        fasce(fasce.Count - 1) = RectangleF.Union(fascia, riga.Riquadro)
                        aggiunta = True
                    End If
                End If
                If Not aggiunta Then
                    gruppi.Add(New List(Of RigaOcr) From {riga})
                    fasce.Add(riga.Riquadro)
                End If
            Next
            For i As Integer = 0 To gruppi.Count - 1
                Dim testo As String = String.Join(" ", gruppi(i).OrderBy(Function(r) r.Riquadro.Left).Select(Function(r) r.Testo)).Trim()
                If testo <> "" Then risultato.Add(New RigaVisiva With {.Testo = testo, .Riquadro = fasce(i)})
            Next
        Catch ex As Exception
            log.ScriviLog("OrdineLettura.RigheVisive: " & ex.ToString())
        End Try
        Return risultato
    End Function

    ''' <summary>Unisce le righe di un paragrafo, ricongiungendo le parole divise dal trattino a fine riga.</summary>
    Private Shared Function Unisci(righe As IEnumerable(Of String)) As String
        Dim sb As New StringBuilder()
        For Each riga As String In righe
            Dim pezzo As String = riga.Trim()
            If pezzo = "" Then Continue For
            If sb.Length = 0 Then
                sb.Append(pezzo)
            ElseIf sb.Length > 1 AndAlso sb(sb.Length - 1) = "-"c AndAlso Char.IsLetter(sb(sb.Length - 2)) AndAlso Char.IsLower(pezzo(0)) Then
                sb.Length -= 1
                sb.Append(pezzo)
            Else
                sb.Append(" "c).Append(pezzo)
            End If
        Next
        Return sb.ToString()
    End Function

    Private Shared Function Mediana(valori As List(Of Double)) As Double
        If valori Is Nothing OrElse valori.Count = 0 Then Return 1
        Dim ordinati As List(Of Double) = valori.OrderBy(Function(v) v).ToList()
        Return Math.Max(1, ordinati(ordinati.Count \ 2))
    End Function

End Class
