Imports System.Collections.Generic
Imports System.Linq
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>
''' Nextcloud non permette di eliminare le attività dal server: l'elenco si pulisce solo da qui. Le attività eliminate o svuotate non si mostrano più
''' in WinGabriel, per ogni account; sul server restano e le vedono gli altri programmi.
''' </summary>
Public NotInheritable Class AttivitaNextcloudNascoste

    Private Const Chiave As String = "nc_attivita_nascoste"
    Private Shared ReadOnly _log As New Logger()
    Private Shared ReadOnly _blocco As New Object()

    Private NotInheritable Class Voce
        Public Property Fino As Long = 0
        Public Property Ids As New List(Of String)
    End Class

    Private Sub New()
    End Sub

    Private Shared Function Leggi() As Dictionary(Of String, Voce)
        Try
            Dim testo As String = LeggiValoreConfigurazione(Chiave)
            If String.IsNullOrWhiteSpace(testo) Then Return New Dictionary(Of String, Voce)()
            Return JsonConvert.DeserializeObject(Of Dictionary(Of String, Voce))(testo)
        Catch
            Return New Dictionary(Of String, Voce)()
        End Try
    End Function

    Private Shared Sub Scrivi(d As Dictionary(Of String, Voce))
        Try
            ScriviValoreConfigurazione(Chiave, JsonConvert.SerializeObject(d))
        Catch ex As Exception
            _log.ScriviLog("AttivitaNextcloudNascoste.Scrivi: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Vero se l'attività si deve mostrare (non è stata eliminata e non è precedente all'ultimo svuotamento).</summary>
    Public Shared Function Visibile(chiaveAccount As String, id As String, quando As DateTime) As Boolean
        SyncLock _blocco
            Dim v As Voce = Nothing
            If Not Leggi().TryGetValue(chiaveAccount, v) Then Return True
            If v.Fino > 0 AndAlso quando <> DateTime.MinValue AndAlso quando.Ticks <= v.Fino Then Return False
            Return String.IsNullOrEmpty(id) OrElse Not v.Ids.Contains(id)
        End SyncLock
    End Function

    Public Shared Sub Nascondi(chiaveAccount As String, id As String)
        If String.IsNullOrEmpty(id) Then Return
        SyncLock _blocco
            Dim d As Dictionary(Of String, Voce) = Leggi()
            Dim v As Voce = Nothing
            If Not d.TryGetValue(chiaveAccount, v) Then
                v = New Voce()
                d(chiaveAccount) = v
            End If
            If Not v.Ids.Contains(id) Then v.Ids.Add(id)
            If v.Ids.Count > 1000 Then v.Ids.RemoveRange(0, v.Ids.Count - 1000)
            Scrivi(d)
        End SyncLock
    End Sub

    ''' <summary>Non si mostrano più le attività fino alla più recente tra quelle indicate (di solito tutte quelle dell'elenco).</summary>
    Public Shared Sub SvuotaFinoA(chiaveAccount As String, finoA As DateTime)
        SyncLock _blocco
            Dim d As Dictionary(Of String, Voce) = Leggi()
            Dim v As Voce = Nothing
            If Not d.TryGetValue(chiaveAccount, v) Then
                v = New Voce()
                d(chiaveAccount) = v
            End If
            v.Fino = Math.Max(v.Fino, finoA.Ticks)
            v.Ids.Clear()
            Scrivi(d)
        End SyncLock
    End Sub

End Class
