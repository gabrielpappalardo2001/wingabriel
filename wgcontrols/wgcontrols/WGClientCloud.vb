Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks
Imports GabrielSync.Filen

''' <summary>
''' Un servizio cloud visto dalla sincronizzazione dei dati e dai backup: una cartella piatta di file con un nome, un identificativo e una data.
''' Lo realizzano Filen (la sua cartella principale) e Nextcloud (la cartella "WinGabriel" dell'account).
''' </summary>
Public Interface IClientCloud
    Function ElencaAsync(Optional ct As CancellationToken = Nothing) As Task(Of List(Of FilenClient.FilenFile))
    Function LeggiTestoAsync(file As FilenClient.FilenFile, Optional ct As CancellationToken = Nothing) As Task(Of String)
    Function ScriviAsync(nome As String, json As String, Optional ct As CancellationToken = Nothing) As Task
    Function CaricaFileAsync(nome As String, percorsoFile As String, modificatoUnix As Long, Optional ct As CancellationToken = Nothing) As Task(Of String)
    Function ScaricaFileAsync(file As FilenClient.FilenFile, percorsoDestinazione As String, Optional ct As CancellationToken = Nothing) As Task
    Function CestinaFileAsync(uuid As String, Optional ct As CancellationToken = Nothing) As Task
    Function CestinaAsync(nome As String, Optional ct As CancellationToken = Nothing) As Task
End Interface

''' <summary>Un servizio cloud collegato (Filen oppure un account di Nextcloud) usato per sincronizzare e per i backup.</summary>
Public NotInheritable Class ServizioCloud
    Public Const IdFilen As String = "filen"
    Public Property Id As String = ""
    Public Property Descrizione As String = ""
    Public Property Client As IClientCloud
    Public ReadOnly Property EFilen As Boolean
        Get
            Return Id = IdFilen
        End Get
    End Property
End Class

''' <summary>I file dei dati e dei backup su un account di Nextcloud, nella cartella "WinGabriel".</summary>
Public NotInheritable Class ClientNextcloudCloud
    Implements IClientCloud

    Public Const CartellaNextcloud As String = "WinGabriel"
    Private Shared ReadOnly _epoca As New DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)
    Private ReadOnly _dav As WGNextcloudDav
    Private _cartellaPronta As Boolean = False

    Public Sub New(dav As WGNextcloudDav)
        _dav = dav
    End Sub

    Public ReadOnly Property Dav As WGNextcloudDav
        Get
            Return _dav
        End Get
    End Property

    ' Nextcloud rifiuta alcuni caratteri nei nomi (| * ? : " < > \): nei nomi di Nextcloud diventano %XX e tornano come erano.
    Friend Shared Function CodificaNome(nome As String) As String
        Dim r As New StringBuilder()
        For Each c As Char In nome
            If "%|*?:""<>\".IndexOf(c) >= 0 Then
                r.Append("%"c).Append(AscW(c).ToString("X2"))
            Else
                r.Append(c)
            End If
        Next
        Return r.ToString()
    End Function

    Friend Shared Function DecodificaNome(nome As String) As String
        Dim r As New StringBuilder()
        Dim i As Integer = 0
        While i < nome.Length
            If nome(i) = "%"c AndAlso i + 2 < nome.Length + 0 AndAlso Uri.IsHexDigit(nome(i + 1)) AndAlso Uri.IsHexDigit(nome(i + 2)) Then
                r.Append(ChrW(Convert.ToInt32(nome.Substring(i + 1, 2), 16)))
                i += 3
            Else
                r.Append(nome(i))
                i += 1
            End If
        End While
        Return r.ToString()
    End Function

    Public Function PercorsoDi(nome As String) As String
        Return CartellaNextcloud & "/" & CodificaNome(nome)
    End Function

    Public Async Function AssicuraCartellaAsync(ct As CancellationToken) As Task
        If _cartellaPronta Then Return
        Await _dav.CreaCartellaAsync(CartellaNextcloud, ct).ConfigureAwait(False)
        _cartellaPronta = True
    End Function

    Private Shared Function InUnix(data As DateTime) As Long
        If data = DateTime.MinValue Then Return 0
        Return CLng(Math.Floor((data.ToUniversalTime() - _epoca).TotalSeconds))
    End Function

    Public Async Function ElencaAsync(Optional ct As CancellationToken = Nothing) As Task(Of List(Of FilenClient.FilenFile)) Implements IClientCloud.ElencaAsync
        Await AssicuraCartellaAsync(ct).ConfigureAwait(False)
        Dim elenco As List(Of WGNextcloudDav.ElementoNc) = Await _dav.ElencoDettagliatoAsync(CartellaNextcloud, ct).ConfigureAwait(False)
        If elenco Is Nothing Then Throw New IOException("Nextcloud non ha risposto.")
        Dim risultato As New List(Of FilenClient.FilenFile)()
        For Each e As WGNextcloudDav.ElementoNc In elenco
            If e.EraCartella Then Continue For
            Dim f As New FilenClient.FilenFile()
            f.Nome = DecodificaNome(e.Nome)
            f.Uuid = e.Percorso
            f.Dimensione = e.Dimensione
            f.Modificato = InUnix(e.Modificato)
            f.Timestamp = f.Modificato
            risultato.Add(f)
        Next
        Return risultato
    End Function

    Public Async Function LeggiTestoAsync(file As FilenClient.FilenFile, Optional ct As CancellationToken = Nothing) As Task(Of String) Implements IClientCloud.LeggiTestoAsync
        Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.LeggiAsync(file.Uuid, ct).ConfigureAwait(False)
        If Not esito.Riuscito Then Throw New IOException("Nextcloud ha risposto " & esito.Stato.ToString() & ".")
        Dim inizio As Integer = 0
        Dim dati As Byte() = esito.Dati
        If dati.Length >= 3 AndAlso dati(0) = &HEF AndAlso dati(1) = &HBB AndAlso dati(2) = &HBF Then inizio = 3
        Return Encoding.UTF8.GetString(dati, inizio, dati.Length - inizio)
    End Function

    Public Async Function ScriviAsync(nome As String, json As String, Optional ct As CancellationToken = Nothing) As Task Implements IClientCloud.ScriviAsync
        Await AssicuraCartellaAsync(ct).ConfigureAwait(False)
        Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.ScriviAsync(PercorsoDi(nome), New UTF8Encoding(False).GetBytes(json), ct).ConfigureAwait(False)
        If Not esito.Riuscito Then Throw New IOException("Nextcloud ha risposto " & esito.Stato.ToString() & ".")
    End Function

    Public Async Function CaricaFileAsync(nome As String, percorsoFile As String, modificatoUnix As Long, Optional ct As CancellationToken = Nothing) As Task(Of String) Implements IClientCloud.CaricaFileAsync
        Await AssicuraCartellaAsync(ct).ConfigureAwait(False)
        Dim percorso As String = PercorsoDi(nome)
        Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.CaricaDaFileAsync(percorsoFile, percorso, ct, False, modificatoUnix).ConfigureAwait(False)
        If Not esito.Riuscito Then Throw New IOException("Nextcloud ha risposto " & esito.Stato.ToString() & ".")
        Return percorso
    End Function

    Public Async Function ScaricaFileAsync(file As FilenClient.FilenFile, percorsoDestinazione As String, Optional ct As CancellationToken = Nothing) As Task Implements IClientCloud.ScaricaFileAsync
        Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.ScaricaSuFileAsync(file.Uuid, percorsoDestinazione, ct).ConfigureAwait(False)
        If Not esito.Riuscito Then Throw New IOException("Nextcloud ha risposto " & esito.Stato.ToString() & ".")
    End Function

    Public Async Function CestinaFileAsync(uuid As String, Optional ct As CancellationToken = Nothing) As Task Implements IClientCloud.CestinaFileAsync
        Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.EliminaAsync(uuid, ct).ConfigureAwait(False)
        If Not esito.Riuscito AndAlso esito.Stato <> 404 Then Throw New IOException("Nextcloud ha risposto " & esito.Stato.ToString() & ".")
    End Function

    Public Async Function CestinaAsync(nome As String, Optional ct As CancellationToken = Nothing) As Task Implements IClientCloud.CestinaAsync
        Await CestinaFileAsync(PercorsoDi(nome), ct).ConfigureAwait(False)
    End Function

End Class
