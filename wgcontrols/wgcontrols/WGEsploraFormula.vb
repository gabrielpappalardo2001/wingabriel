Imports System
Imports System.Collections.Generic
Imports System.Windows.Forms

''' <summary>
''' L'esplorazione a pezzi di una formula, come si fa con la matematica in NVDA: un elenco con "Tutto" (il pezzo intero) e le sue parti;
''' Invio entra in una parte che ne ha altre, o la legge; Esc torna al pezzo di prima.
''' </summary>
Public NotInheritable Class WGEsploraFormula

    Private Shared ReadOnly log As New Logger()

    Private Sub New()
    End Sub

    Public Shared Sub Mostra(f As WGFormula)
        Try
            If f Is Nothing OrElse f.Radice Is Nothing Then
                Messaggio("Formula non comprensibile.")
                Return
            End If
            Esplora(f.Radice)
        Catch ex As Exception
            log.ScriviLog("WGEsploraFormula.Mostra: " & ex.ToString())
        End Try
    End Sub

    Private Shared Sub Esplora(nodo As WGFormula.NodoFormula)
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
                                                 log.ScriviLog("WGEsploraFormula.Esplora (chiusura): " & ex.Message)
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
                                                          log.ScriviLog("WGEsploraFormula.Esplora (scelta): " & ex.ToString())
                                                      End Try
                                                  End Sub
            lista.avvia()
        Catch ex As Exception
            log.ScriviLog("WGEsploraFormula.Esplora: " & ex.ToString())
        End Try
    End Sub

    Private Shared Sub Messaggio(testo As String)
        Try
            Dim m As New WGMessaggi()
            m.Messaggio(testo)
            m.ShowDialog()
        Catch ex As Exception
            log.ScriviLog("WGEsploraFormula.Messaggio: " & ex.Message)
        End Try
    End Sub

End Class
