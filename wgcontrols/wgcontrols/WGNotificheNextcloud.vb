Imports System.Collections.Generic
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>
''' Le notifiche di Nextcloud (una condivisione ricevuta, un file cambiato da un altro, un commento...) arrivano nel centro notifiche di WinGabriel:
''' ogni due minuti si guardano gli account e si annuncia solo quello che è nuovo. La prima volta si parte da quello che c'è già, senza annunciarlo.
''' </summary>
Public NotInheritable Class NotificheNextcloud

    Private Const ChiaveAttive As String = "nc_notifiche_attive"
    Private Const ChiaveUltime As String = "nc_notifiche_ultime"
    Private Const IntervalloMs As Integer = 2 * 60 * 1000
    Private Shared ReadOnly _log As New Logger()
    Private Shared _timer As System.Threading.Timer
    Private Shared _inCorso As Integer = 0

    Private Sub New()
    End Sub

    ''' <summary>Vero se gli avvisi sono attivi (lo sono, finché non si disattivano).</summary>
    Public Shared Property Attive As Boolean
        Get
            Try
                Return LeggiValoreConfigurazione(ChiaveAttive) <> "0"
            Catch
                Return True
            End Try
        End Get
        Set(value As Boolean)
            Try
                ScriviValoreConfigurazione(ChiaveAttive, If(value, "1", "0"))
            Catch ex As Exception
                _log.ScriviLog("NotificheNextcloud.Attive: " & ex.Message)
            End Try
        End Set
    End Property

    Public Shared Sub Avvia()
        Try
            If _timer IsNot Nothing Then Return
            _timer = New System.Threading.Timer(AddressOf Controlla, Nothing, 45000, IntervalloMs)
        Catch ex As Exception
            _log.ScriviLog("NotificheNextcloud.Avvia: " & ex.Message)
        End Try
    End Sub

    Private Shared Function LeggiUltime() As Dictionary(Of String, Long)
        Try
            Dim testo As String = LeggiValoreConfigurazione(ChiaveUltime)
            If String.IsNullOrWhiteSpace(testo) Then Return New Dictionary(Of String, Long)()
            Return JsonConvert.DeserializeObject(Of Dictionary(Of String, Long))(testo)
        Catch
            Return New Dictionary(Of String, Long)()
        End Try
    End Function

    Private Shared Sub Controlla(stato As Object)
        Try
            If Not Attive Then Return
            If Interlocked.Exchange(_inCorso, 1) = 1 Then Return
            Try
                Dim ultime As Dictionary(Of String, Long) = LeggiUltime()
                Dim cambiate As Boolean = False
                For Each account As WGAccountNextcloud.AccountNc In WGAccountNextcloud.Tutti()
                    Dim dav As WGNextcloudDav = WGAccountNextcloud.Dav(account)
                    If dav Is Nothing Then Continue For
                    Dim elenco As List(Of WGNextcloudDav.NotificaNc) = Task.Run(Function() dav.NotificheAsync(CancellationToken.None)).GetAwaiter().GetResult()
                    If elenco Is Nothing Then Continue For
                    Dim numeri As New List(Of Tuple(Of Long, WGNextcloudDav.NotificaNc))
                    For Each n As WGNextcloudDav.NotificaNc In elenco
                        Dim numero As Long = 0
                        If Long.TryParse(n.Id, numero) Then numeri.Add(Tuple.Create(numero, n))
                    Next
                    Dim massimo As Long = If(numeri.Count = 0, 0, numeri.Max(Function(t) t.Item1))
                    Dim ultima As Long = -1
                    If Not ultime.TryGetValue(account.Chiave, ultima) Then
                        ultime(account.Chiave) = massimo
                        cambiate = True
                        Continue For
                    End If
                    For Each t As Tuple(Of Long, WGNextcloudDav.NotificaNc) In numeri.Where(Function(x) x.Item1 > ultima).OrderBy(Function(x) x.Item1)
                        Dim n As WGNextcloudDav.NotificaNc = t.Item2
                        WGCentroDiControllo.GetInstance().AvvisaUtente("Nextcloud, " & account.Utente & ": " & n.Soggetto & If(n.Messaggio <> "", ". " & n.Messaggio, ""))
                    Next
                    If massimo > ultima Then
                        ultime(account.Chiave) = massimo
                        cambiate = True
                    End If
                Next
                If cambiate Then ScriviValoreConfigurazione(ChiaveUltime, JsonConvert.SerializeObject(ultime))
            Finally
                Interlocked.Exchange(_inCorso, 0)
            End Try
        Catch ex As Exception
            _log.ScriviLog("NotificheNextcloud.Controlla: " & ex.Message)
        End Try
    End Sub

End Class
