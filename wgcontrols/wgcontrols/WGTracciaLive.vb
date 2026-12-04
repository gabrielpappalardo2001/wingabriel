Imports System.Collections.Generic

' Registro degli errori della collaborazione in tempo reale: sul registro del programma vanno solo i problemi (collegamento perso, sospensione, modifiche
' non accolte...), mai il testo dei documenti e mai i messaggi di funzionamento normale.
Friend NotInheritable Class WGTracciaLive

    ''' <summary>Se vero ogni modifica ricevuta viene descritta nel registro (per le prove).</summary>
    Friend Shared Property Dettaglio As Boolean = False
    Private Shared ReadOnly _log As New Logger()

    Private Sub New()
    End Sub

    Friend Shared Sub Aggiungi(testo As String)
        Try
            If EUnErrore(testo) Then _log.ScriviLog("Tempo reale: " & testo)
        Catch
        End Try
    End Sub

    Private Shared Function EUnErrore(testo As String) As Boolean
        Dim t As String = testo.ToLowerInvariant()
        If t.Contains("modifiche dell'editor online=") OrElse t.Contains("operazioni da mandare=") OrElse t.Contains("giro: ") OrElse t.Contains("niente da fare") Then Return False
        Return t.Contains("persa") OrElse t.Contains("sospes") OrElse t.Contains("non gestita") OrElse t.Contains("non riuscit") OrElse t.Contains("errore") OrElse
               t.Contains("non attiva") OrElse t.Contains("sempre bloccato") OrElse t.Contains("chiuso") OrElse t.Contains("nessuna risposta") OrElse
               t.Contains("non applicate") OrElse t.Contains("non accett") OrElse t.Contains("non usato") OrElse t.Contains("non coincide") OrElse t.Contains("internet")
    End Function

End Class
