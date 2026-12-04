Imports System
Imports System.Collections.Generic
Imports System.Windows.Forms
Imports wgcontrols

''' <summary>
''' La modalità matematica di WinGabriel: si scrive una formula (o si prende dagli appunti, in MathML o nella stessa notazione) e si legge
''' in italiano, tutta insieme o a pezzi, come fa NVDA con la matematica: si entra in una parte (numeratore, esponente, radicando...) e si
''' esce, si passa alla parte accanto. La lettura è quella di WGFormula (la stessa del browser).
'''   - Nuova formula: un campo in cui scrivere con la notazione di NotazioneMatematica.
'''   - Formule recenti: le ultime venti.
'''   - Da appunti: legge quello che c'è negli appunti.
''' Sulla formula: Leggi, Esplora, LaTeX, Copia LaTeX, Modifica.
''' </summary>
Public NotInheritable Class MenuMatematica

    Private Const ChiaveRecenti As String = "matematica_recenti"
    Private Const Separatore As Char = "¶"c
    Private Const MassimoRecenti As Integer = 20

    Private Shared ReadOnly log As New Logger()

    Public Sub Avvia()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Nuova formula", Sub()
                                            m.chiudi()
                                            ChiediFormula("")
                                        End Sub)
            If Recenti().Count > 0 Then
                m.aggiungi("Formule recenti", Sub() MostraRecenti())
            End If
            m.aggiungi("Da appunti", Sub()
                                         m.chiudi()
                                         DaAppunti()
                                     End Sub)
            m.avvia("Matematica")
        Catch ex As Exception
            log.ScriviLog("MenuMatematica.Avvia: " & ex.ToString())
        End Try
    End Sub

#Region "Formula"


    ' L'ultima riga con qualcosa dentro: l'ultimo passaggio di una risoluzione.
    Private Shared Function UltimaRiga(editor As WGWord) As String
        Try
            If editor Is Nothing OrElse editor.IsDisposed Then Return ""
            Dim righe As String() = If(editor.TestoDocumento(), "").Split(New String() {vbCrLf, vbLf, vbCr}, StringSplitOptions.None)
            For i As Integer = righe.Length - 1 To 0 Step -1
                If righe(i).Trim() <> "" Then Return righe(i).Trim()
            Next
        Catch ex As Exception
            log.ScriviLog("MenuMatematica.UltimaRiga: " & ex.Message)
        End Try
        Return ""
    End Function

    Private Sub ChiediFormula(predefinita As String)
        Try
            Dim campi As New Campi()
            ' Un campo come quello di Word, a più righe e con la modalità matematica accesa: si naviga e si risolve come nell'editor
            ' (Control D copia la riga sotto per il passo successivo). Alla conferma conta l'ultima riga scritta.
            campi.AggiungiWord("Formula", "matematica.formula", False)
            Try
                Dim editor As WGWord = campi.RecuperaControlloWord("matematica.formula")
                If editor IsNot Nothing Then
                    editor.ModalitaMatematica = True
                    If Not String.IsNullOrWhiteSpace(predefinita) Then editor.InserisciFormula(predefinita)
                    ' Le stesse voci dell'editor: la modalità matematica e il menu Matematica (inserire, leggere, esplorare).
                    campi.AggiungiOpzione("Modalità matematica", Sub(s As Object, ev As EventArgs) editor.ScegliModalitaMatematica())
                    campi.AggiungiOpzione("Matematica", Sub(s As Object, ev As EventArgs) editor.VoceMenuMatematica(s, ev))
                End If
            Catch exEditor As Exception
                log.ScriviLog("MenuMatematica.ChiediFormula (editor): " & exEditor.Message)
            End Try
            Dim risposto As Boolean = False
            AddHandler campi.Fine, Sub()
                                       Try
                                           risposto = True
                                           Dim testo As String = UltimaRiga(campi.RecuperaControlloWord("matematica.formula"))
                                           Apri(testo, True)
                                       Catch ex As Exception
                                           log.ScriviLog("MenuMatematica.ChiediFormula: " & ex.ToString())
                                       End Try
                                   End Sub
            campi.Avvia()
        Catch ex As Exception
            log.ScriviLog("MenuMatematica.ChiediFormula (apertura): " & ex.ToString())
        End Try
    End Sub

    ' Capisce il testo (MathML o notazione) e apre il menu della formula. In caso di errore lo dice e riapre il campo con lo stesso testo.
    Private Sub Apri(testo As String, perModifica As Boolean)
        Try
            Dim mathml As String = ""
            Dim errore As String = ""
            If testo.TrimStart().StartsWith("<", StringComparison.Ordinal) AndAlso testo.IndexOf("math", StringComparison.OrdinalIgnoreCase) >= 0 Then
                mathml = testo
            Else
                mathml = NotazioneMatematica.AMathML(testo, errore)
            End If
            If mathml = "" Then
                Messaggio(If(errore <> "", errore, "Formula non comprensibile."))
                If perModifica Then ChiediFormula(testo)
                Return
            End If
            Dim f As WGFormula = WGFormula.DaMathML(mathml)
            If f Is Nothing OrElse String.IsNullOrWhiteSpace(f.Parlato) Then
                Messaggio("Formula non comprensibile.")
                If perModifica Then ChiediFormula(testo)
                Return
            End If
            Ricorda(testo)
            MostraFormula(testo, f)
        Catch ex As Exception
            log.ScriviLog("MenuMatematica.Apri: " & ex.ToString())
            Messaggio("Formula non comprensibile.")
        End Try
    End Sub

    Private Sub MostraFormula(testo As String, f As WGFormula)
        Try
            Dim m As New WGMenu()
            m.aggiungi("Esplora", Sub() Esplora(f.Radice))
            If Not String.IsNullOrWhiteSpace(f.LaTeX) Then
                m.aggiungi("LaTeX", Sub() Messaggio(f.LaTeX))
                m.aggiungi("Copia LaTeX", Sub()
                                              Try
                                                  Clipboard.SetText(f.LaTeX)
                                                  Messaggio("LaTeX copiato negli appunti.")
                                              Catch ex As Exception
                                                  log.ScriviLog("MenuMatematica.CopiaLaTeX: " & ex.Message)
                                                  Messaggio("Copia non riuscita.")
                                              End Try
                                          End Sub)
            End If
            m.aggiungi("Modifica", Sub()
                                       m.chiudi()
                                       ChiediFormula(testo)
                                   End Sub)
            m.avvia("Formula")
        Catch ex As Exception
            log.ScriviLog("MenuMatematica.MostraFormula: " & ex.ToString())
        End Try
    End Sub

    ' L'albero della formula a pezzi: in ogni elenco "Tutto" legge il pezzo intero, le altre voci sono le sue parti. Invio entra in una parte
    ' che ne ha altre, o la legge; Esc torna al pezzo di prima.
    Private Sub Esplora(nodo As WGFormula.NodoFormula)
        Try
            If nodo Is Nothing Then Return
            Dim lista As New WGMenuLista()
            lista.multiselezioneConsentita = False
            lista.impostaTitolo(If(nodo.Etichetta <> "", nodo.Etichetta, "Formula"))
            lista.aggiungiElemento("Tutto: " & nodo.Parlato, "tutto")
            For i As Integer = 0 To nodo.Figli.Count - 1
                lista.aggiungiElemento(nodo.Figli(i).Descrizione, i.ToString())
            Next
            AddHandler lista.escPremuto, Sub(s As Object, e As EventArgs)
                                             Try
                                                 lista.abbandona()
                                             Catch ex As Exception
                                                 log.ScriviLog("MenuMatematica.Esplora (chiusura): " & ex.Message)
                                             End Try
                                         End Sub
            AddHandler lista.ElementoSelezionato, Sub(id As String)
                                                      Try
                                                          If id = "tutto" Then
                                                              Messaggio(nodo.Parlato)
                                                              Return
                                                          End If
                                                          Dim indice As Integer
                                                          If Not Integer.TryParse(id, indice) OrElse indice < 0 OrElse indice >= nodo.Figli.Count Then Return
                                                          Dim figlio As WGFormula.NodoFormula = nodo.Figli(indice)
                                                          If figlio.Figli.Count > 0 Then
                                                              Esplora(figlio)
                                                          Else
                                                              Messaggio(figlio.Parlato)
                                                          End If
                                                      Catch ex As Exception
                                                          log.ScriviLog("MenuMatematica.Esplora (scelta): " & ex.ToString())
                                                      End Try
                                                  End Sub
            lista.avvia()
        Catch ex As Exception
            log.ScriviLog("MenuMatematica.Esplora: " & ex.ToString())
        End Try
    End Sub

#End Region

#Region "Appunti e recenti"

    Private Sub DaAppunti()
        Try
            Dim testo As String = ""
            Try
                If Clipboard.ContainsText() Then testo = Clipboard.GetText().Trim()
            Catch exAppunti As Exception
                log.ScriviLog("MenuMatematica.DaAppunti: " & exAppunti.Message)
            End Try
            If testo = "" Then
                Messaggio("Negli appunti non c'è niente.")
                Return
            End If
            Apri(testo, False)
        Catch ex As Exception
            log.ScriviLog("MenuMatematica.DaAppunti: " & ex.ToString())
        End Try
    End Sub

    Private Sub MostraRecenti()
        Try
            Dim elenco As List(Of String) = Recenti()
            If elenco.Count = 0 Then
                Messaggio("Nessuna formula recente.")
                Return
            End If
            Dim m As New WGMenu()
            For Each r As String In elenco
                Dim formula As String = r
                m.aggiungi(formula, Sub()
                                        m.chiudi()
                                        Apri(formula, False)
                                    End Sub)
            Next
            m.avvia("Formule recenti")
        Catch ex As Exception
            log.ScriviLog("MenuMatematica.MostraRecenti: " & ex.ToString())
        End Try
    End Sub

    Private Shared Function Recenti() As List(Of String)
        Dim r As New List(Of String)()
        Try
            Dim c As New WGConfig()
            If Not c.EsisteId(ChiaveRecenti) Then Return r
            For Each parte As String In If(c.LeggiValore(ChiaveRecenti), "").Split(Separatore)
                If parte.Trim() <> "" Then r.Add(parte.Trim())
            Next
        Catch ex As Exception
            log.ScriviLog("MenuMatematica.Recenti: " & ex.Message)
        End Try
        Return r
    End Function

    Private Shared Sub Ricorda(testo As String)
        Try
            Dim pulito As String = testo.Replace(Separatore, " "c).Trim()
            If pulito = "" Then Return
            Dim r As List(Of String) = Recenti()
            r.RemoveAll(Function(x As String) String.Equals(x, pulito, StringComparison.Ordinal))
            r.Insert(0, pulito)
            While r.Count > MassimoRecenti
                r.RemoveAt(r.Count - 1)
            End While
            Dim c As New WGConfig()
            Dim valore As String = String.Join(Separatore.ToString(), r)
            If c.EsisteId(ChiaveRecenti) Then
                c.ModificaValore(ChiaveRecenti, valore)
            Else
                c.AggiungiValore(ChiaveRecenti, valore)
            End If
        Catch ex As Exception
            log.ScriviLog("MenuMatematica.Ricorda: " & ex.Message)
        End Try
    End Sub

#End Region

    Private Shared Sub Messaggio(testo As String)
        Dim m As New WGMessaggi() : m.Messaggio(testo) : m.ShowDialog()
    End Sub

End Class
