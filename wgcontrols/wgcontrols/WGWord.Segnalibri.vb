Imports System.Windows.Forms
Imports System.Drawing
Imports System.Collections.Generic
Imports System.Text
Imports System.IO
Imports System.Text.RegularExpressions
Imports System.Runtime.InteropServices
Imports System.Linq

' Gestione dei segnalibri, inserimento di data e ora, e divisione del testo in frasi per la navigazione.
Partial Public Class WGWord

    Private Sub AzioneVaiASegnalibro()
        Try

            If _menuSegnalibri IsNot Nothing Then
                Dim ids = _menuSegnalibri.ottieniElementi()
                If ids IsNot Nothing AndAlso ids.Count > 0 Then
                    VaiABookmark(ids(0))
                End If

                _menuSegnalibri.abbandona()
                _menuSegnalibri = Nothing
            End If
        Catch ex As Exception
            logger.ScriviLog("AzioneVaiASegnalibro: " & ex.ToString())
        End Try
    End Sub

    Private Sub AzioneEliminaSegnalibro()
        Try
            If _menuSegnalibri IsNot Nothing Then

                Dim ids = _menuSegnalibri.ottieniElementi()
                If ids IsNot Nothing AndAlso ids.Count > 0 Then
                    EliminaSegnalibroInterno(ids(0))
                End If
                _menuSegnalibri.abbandona()

                _menuSegnalibri = Nothing
            End If
        Catch ex As Exception
            logger.ScriviLog("AzioneEliminaSegnalibro: " & ex.ToString())
        End Try
    End Sub

    Private Sub EliminaSegnalibroInterno(idSegnalibro As String)
        Try
            If SolaLettura Then Return
            Dim trovato As Boolean = False

            SyncLock _elementsLock
                If _elements IsNot Nothing Then
                    For Each el In _elements
                        If TypeOf el Is DocParagraph Then

                            Dim p = DirectCast(el, DocParagraph)
                            If p.BookmarkId = idSegnalibro Then
                                p.BookmarkId = ""

                                trovato = True
                            End If
                        End If
                    Next

                End If
            End SyncLock

            If trovato Then
                _isModified = True
                TriggerLayout()
                MostraMessaggioStato("Segnalibro eliminato.")
            End If
        Catch ex As Exception
            logger.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Function TrovaIndiceFraseCorrente(testo As String, posCursore As Integer) As Integer
        Try
            If String.IsNullOrEmpty(testo) Then Return -1
            Dim posizione As Integer = 0
            Dim indiceFrase As Integer = 0
            Dim sb As New StringBuilder()
            For i As Integer = 0 To testo.Length - 1
                Dim c As Char = testo(i)
                sb.Append(c)
                If c = "."c OrElse c = "!"c OrElse c = "?"c Then
                    If i = testo.Length - 1 OrElse Char.IsWhiteSpace(testo(i + 1)) Then
                        Dim lunghezzaConSpazio As Integer = sb.Length
                        Dim j As Integer = i + 1
                        While j < testo.Length AndAlso Char.IsWhiteSpace(testo(j))
                            lunghezzaConSpazio += 1
                            j += 1
                        End While
                        If posCursore >= posizione AndAlso posCursore < posizione + lunghezzaConSpazio Then
                            Return indiceFrase
                        End If
                        posizione += lunghezzaConSpazio
                        indiceFrase += 1
                        sb.Clear()
                    End If
                End If
            Next
            If sb.Length > 0 Then
                If posCursore >= posizione Then Return indiceFrase
            End If
            Return Math.Max(0, indiceFrase - 1)
        Catch ex As Exception
            logger.ScriviLog(ex.Message)
            Return -1
        End Try
    End Function

    Private Function TrovaInizioFrase(testo As String, indiceFrase As Integer) As Integer
        Try
            If String.IsNullOrEmpty(testo) OrElse indiceFrase < 0 Then Return 0
            Dim posizione As Integer = 0
            Dim contatore As Integer = 0
            Dim sb As New StringBuilder()
            For i As Integer = 0 To testo.Length - 1
                Dim c As Char = testo(i)
                sb.Append(c)
                If c = "."c OrElse c = "!"c OrElse c = "?"c Then
                    If i = testo.Length - 1 OrElse Char.IsWhiteSpace(testo(i + 1)) Then
                        Dim lunghezzaConSpazio As Integer = sb.Length
                        Dim j As Integer = i + 1
                        While j < testo.Length AndAlso Char.IsWhiteSpace(testo(j))
                            lunghezzaConSpazio += 1
                            j += 1
                        End While
                        contatore += 1
                        If contatore = indiceFrase Then Return posizione + lunghezzaConSpazio
                        posizione += lunghezzaConSpazio
                        sb.Clear()
                    End If
                End If
            Next
            Return posizione
        Catch ex As Exception
            logger.ScriviLog(ex.Message)
            Return 0
        End Try
    End Function

End Class