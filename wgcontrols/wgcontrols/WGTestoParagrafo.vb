Imports System.Collections.Generic
Imports System.Text

' Modifiche al testo di un paragrafo che conservano i run (e quindi la formattazione) dove il testo non cambia.
Friend NotInheritable Class WGTestoParagrafo

    ' La parte che differisce tra due testi: da "inizio" fino a fineVecchio nel vecchio e fino a fineNuovo nel nuovo.
    Public Shared Sub Differenza(vecchio As String, nuovo As String, ByRef inizio As Integer, ByRef fineVecchio As Integer, ByRef fineNuovo As Integer)
        inizio = 0
        Dim massimo As Integer = Math.Min(vecchio.Length, nuovo.Length)
        While inizio < massimo AndAlso vecchio(inizio) = nuovo(inizio)
            inizio += 1
        End While
        fineVecchio = vecchio.Length
        fineNuovo = nuovo.Length
        While fineVecchio > inizio AndAlso fineNuovo > inizio AndAlso vecchio(fineVecchio - 1) = nuovo(fineNuovo - 1)
            fineVecchio -= 1
            fineNuovo -= 1
        End While
    End Sub

    ' Porta il testo del paragrafo a "nuovo": toglie la parte che cambia dai run che la contengono e inserisce quella nuova nel run in cui cade.
    Public Shared Sub Applica(p As DocParagraph, nuovo As String)
        Try
            If p Is Nothing Then Return
            If p.Runs Is Nothing Then p.Runs = New List(Of DocRun)()
            Dim vecchio As String = p.GetText()
            If vecchio = nuovo Then Return
            Dim inizio, fineV, fineN As Integer
            Differenza(vecchio, nuovo, inizio, fineV, fineN)

            ' 1. togliere vecchio[inizio..fineV)
            If fineV > inizio Then
                Dim pos As Integer = 0
                For Each r As DocRun In p.Runs
                    If r Is Nothing OrElse r.IsImage OrElse r.Text Is Nothing Then Continue For
                    Dim da As Integer = pos
                    Dim a As Integer = pos + r.Text.Length
                    Dim t1 As Integer = Math.Max(da, inizio)
                    Dim t2 As Integer = Math.Min(a, fineV)
                    If t2 > t1 Then
                        r.Text = r.Text.Remove(t1 - da, t2 - t1)
                    End If
                    pos = a
                Next
            End If

            ' 2. inserire nuovo[inizio..fineN) dove cade "inizio" nel testo rimasto
            If fineN > inizio Then
                Dim aggiunta As String = nuovo.Substring(inizio, fineN - inizio)
                Dim bersaglio As DocRun = Nothing
                Dim posNelRun As Integer = 0
                Dim pos As Integer = 0
                Dim primo As DocRun = Nothing
                For Each r As DocRun In p.Runs
                    If r Is Nothing OrElse r.IsImage OrElse r.Text Is Nothing Then Continue For
                    If primo Is Nothing Then primo = r
                    Dim a As Integer = pos + r.Text.Length
                    If inizio > pos AndAlso inizio <= a Then
                        bersaglio = r
                        posNelRun = inizio - pos
                        Exit For
                    End If
                    pos = a
                Next
                If bersaglio Is Nothing Then
                    If primo IsNot Nothing Then
                        bersaglio = primo
                        posNelRun = 0
                    Else
                        bersaglio = New DocRun()
                        bersaglio.Text = ""
                        p.Runs.Add(bersaglio)
                        posNelRun = 0
                    End If
                End If
                bersaglio.Text = bersaglio.Text.Insert(posNelRun, aggiunta)
            End If
            p.CachedHeight = -1
        Catch ex As Exception
            Dim l As New Logger()
            l.ScriviLog("WGTestoParagrafo.Applica: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    ' Applica le proprietà indicate ai caratteri da "da" a "a" (esclusa), dividendo i run ai confini.
    Public Shared Sub ApplicaFormato(p As DocParagraph, da As Integer, a As Integer, props As Dictionary(Of String, Object))
        Try
            If p Is Nothing OrElse a <= da OrElse props.Count = 0 Then Return
            Dim nuovi As New List(Of DocRun)
            Dim pos As Integer = 0
            For Each r As DocRun In p.Runs
                If r Is Nothing Then Continue For
                If r.IsImage OrElse r.Text Is Nothing Then
                    nuovi.Add(r)
                    Continue For
                End If
                Dim inizio As Integer = pos
                Dim fine As Integer = pos + r.Text.Length
                pos = fine
                Dim t1 As Integer = Math.Max(inizio, da)
                Dim t2 As Integer = Math.Min(fine, a)
                If t2 <= t1 Then
                    nuovi.Add(r)
                    Continue For
                End If
                If t1 > inizio Then
                    Dim prima As DocRun = r.Clone()
                    prima.Text = r.Text.Substring(0, t1 - inizio)
                    nuovi.Add(prima)
                End If
                Dim dentro As DocRun = r.Clone()
                dentro.Text = r.Text.Substring(t1 - inizio, t2 - t1)
                WGEoProp.ApplicaARun(dentro, props)
                nuovi.Add(dentro)
                If t2 < fine Then
                    Dim dopo As DocRun = r.Clone()
                    dopo.Text = r.Text.Substring(t2 - inizio)
                    nuovi.Add(dopo)
                End If
            Next
            p.Runs = nuovi
            p.CachedHeight = -1
        Catch ex As Exception
            Dim l As New Logger()
            l.ScriviLog("WGTestoParagrafo.ApplicaFormato: " & ex.Message)
        End Try
    End Sub

    ' Dove va il cursore (posizione di carattere nel paragrafo) dopo che il testo è passato da "vecchio" a "nuovo".
    Public Shared Function AdattaCursore(cursore As Integer, vecchio As String, nuovo As String) As Integer
        Dim inizio, fineV, fineN As Integer
        Differenza(vecchio, nuovo, inizio, fineV, fineN)
        If cursore <= inizio Then Return cursore
        If cursore >= fineV Then Return cursore + (fineN - fineV)
        Return Math.Min(inizio + (fineN - inizio), nuovo.Length)
    End Function
End Class
