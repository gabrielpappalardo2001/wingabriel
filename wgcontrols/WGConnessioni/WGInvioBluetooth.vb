Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Net.Sockets
Imports System.Text
Imports System.Threading.Tasks
Imports InTheHand.Net
Imports InTheHand.Net.Sockets
Imports Windows.Devices.Bluetooth
Imports wgcontrols

' ============================================================================================
' Invio di file a un dispositivo Bluetooth (telefono, tablet, altro computer) con il profilo OBEX Object Push (OPP):
' è lo stesso che usano "Invia tramite Bluetooth" di Windows e la condivisione dei telefoni.
'
' Il dispositivo deve essere associato. Chi riceve di solito deve accettare il file sul suo schermo: per questo la prima risposta
' si aspetta fino a un minuto. Il file parte a pezzi, uno dopo l'altro, e dopo ogni pezzo si controlla se bisogna fermarsi.
' ============================================================================================
Public NotInheritable Class WGInvioBluetooth

    Private Shared ReadOnly log As New Logger()
    Private Shared ReadOnly ServizioObjectPush As Guid = New Guid("00001105-0000-1000-8000-00805F9B34FB")

    Private Const AttesaAccettazioneMs As Integer = 60000
    Private Const AttesaPezzoMs As Integer = 20000
    Private Const LunghezzaMassimaPacchetto As Integer = 4096

    Private Sub New()
    End Sub

    ''' <summary>L'indirizzo Bluetooth classico di un dispositivo dall'identificativo di Windows (Nothing se non si trova).</summary>
    Public Shared Async Function RisolviIndirizzoAsync(idDispositivo As String) As Task(Of BluetoothAddress)
        Try
            If String.IsNullOrWhiteSpace(idDispositivo) Then Return Nothing
            Using dispositivo As BluetoothDevice = Await BluetoothDevice.FromIdAsync(idDispositivo)
                If dispositivo Is Nothing Then Return Nothing
                Dim numerico As ULong = dispositivo.BluetoothAddress
                Return BluetoothAddress.Parse(numerico.ToString("X12", CultureInfo.InvariantCulture))
            End Using
        Catch ex As Exception
            log.ScriviLog("WGInvioBluetooth.RisolviIndirizzoAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>
    ''' Invia un file. Restituisce "" se è arrivato, altrimenti il motivo (da mostrare così com'è).
    ''' progresso riceve la percentuale (0-100); annulla, se restituisce vero, ferma l'invio.
    ''' </summary>
    Public Shared Function InviaFile(addr As BluetoothAddress, percorso As String, progresso As Action(Of Integer), annulla As Func(Of Boolean)) As String
        Dim client As BluetoothClient = Nothing
        Dim stream As NetworkStream = Nothing
        Try
            If addr Is Nothing Then Return "Non trovo il dispositivo."
            If String.IsNullOrWhiteSpace(percorso) OrElse Not File.Exists(percorso) Then Return "Il file non esiste più."
            Dim nome As String = Path.GetFileName(percorso)
            Dim info As New FileInfo(percorso)
            If info.Length > UInteger.MaxValue Then Return "Il file è troppo grande per il Bluetooth."

            Try
                client = New BluetoothClient()
                client.Connect(addr, ServizioObjectPush)
            Catch exConnessione As Exception
                log.ScriviLog("WGInvioBluetooth.InviaFile (connessione): " & exConnessione.Message)
                Return "Non riesco a collegarmi al dispositivo. Controlla che sia acceso, vicino e con il Bluetooth attivo."
            End Try
            stream = client.GetStream()

            Dim massimoRemoto As Integer = ConnettiObex(stream)
            If massimoRemoto <= 0 Then Return "Il dispositivo non accetta file via Bluetooth."
            Dim pacchettoMax As Integer = Math.Min(LunghezzaMassimaPacchetto, massimoRemoto)

            Dim esito As String = Trasmetti(stream, percorso, nome, CUInt(info.Length), pacchettoMax, progresso, annulla)
            DisconnettiObex(stream)
            Return esito
        Catch ex As Exception
            log.ScriviLog("WGInvioBluetooth.InviaFile: " & ex.Message)
            Return "L'invio non è riuscito."
        Finally
            Try
                If stream IsNot Nothing Then stream.Close()
            Catch
            End Try
            Try
                If client IsNot Nothing Then client.Close()
            Catch
            End Try
        End Try
    End Function

    ' OBEX Connect senza target: restituisce la lunghezza massima dei pacchetti accettata dal dispositivo (0 se rifiuta).
    Private Shared Function ConnettiObex(stream As NetworkStream) As Integer
        Try
            Dim richiesta As Byte() = {&H80, &H0, &H7, &H10, &H0, &H10, &H0}
            stream.Write(richiesta, 0, richiesta.Length)
            stream.Flush()
            Dim risposta As Byte() = LeggiPacchetto(stream, AttesaPezzoMs)
            If risposta Is Nothing OrElse risposta.Length < 7 OrElse risposta(0) <> &HA0 Then Return 0
            Return (CInt(risposta(5)) << 8) Or CInt(risposta(6))
        Catch ex As Exception
            log.ScriviLog("WGInvioBluetooth.ConnettiObex: " & ex.Message)
            Return 0
        End Try
    End Function

    Private Shared Sub DisconnettiObex(stream As NetworkStream)
        Try
            Dim richiesta As Byte() = {&H81, &H0, &H3}
            stream.Write(richiesta, 0, richiesta.Length)
            stream.Flush()
            LeggiPacchetto(stream, 3000)
        Catch
        End Try
    End Sub

    Private Shared Function Trasmetti(stream As NetworkStream, percorso As String, nome As String, lunghezza As UInteger, pacchettoMax As Integer, progresso As Action(Of Integer), annulla As Func(Of Boolean)) As String
        Using lettore As New FileStream(percorso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
            ' intestazioni della prima richiesta: nome (UTF-16 grande-endian terminato da zero) e lunghezza
            Dim intestazioni As New List(Of Byte)()
            Dim nomeBytes As Byte() = Encoding.BigEndianUnicode.GetBytes(nome)
            Dim lungNome As Integer = 3 + nomeBytes.Length + 2
            intestazioni.Add(&H1)
            intestazioni.Add(CByte((lungNome >> 8) And &HFF))
            intestazioni.Add(CByte(lungNome And &HFF))
            intestazioni.AddRange(nomeBytes)
            intestazioni.Add(&H0)
            intestazioni.Add(&H0)
            intestazioni.Add(&HC3)
            intestazioni.Add(CByte((lunghezza >> 24) And &HFF))
            intestazioni.Add(CByte((lunghezza >> 16) And &HFF))
            intestazioni.Add(CByte((lunghezza >> 8) And &HFF))
            intestazioni.Add(CByte(lunghezza And &HFF))

            Dim buffer(pacchettoMax) As Byte
            Dim inviati As Long = 0
            Dim primo As Boolean = True
            If progresso IsNot Nothing Then progresso(0)
            Do
                If annulla IsNot Nothing AndAlso annulla() Then
                    Abbandona(stream)
                    Return "Invio annullato."
                End If
                ' nel pacchetto: 3 byte di testa, le intestazioni (solo la prima volta) e 3 byte di intestazione del corpo
                Dim spazio As Integer = pacchettoMax - 3 - 3 - If(primo, intestazioni.Count, 0)
                If spazio < 16 Then Return "Il dispositivo accetta pacchetti troppo piccoli."
                Dim letti As Integer = lettore.Read(buffer, 0, Math.Min(spazio, buffer.Length))
                Dim ultimo As Boolean = (letti = 0) OrElse (inviati + letti >= lettore.Length)

                Dim pacchetto As New List(Of Byte)()
                pacchetto.Add(If(ultimo, CByte(&H82), CByte(&H2)))
                pacchetto.Add(0)
                pacchetto.Add(0)
                If primo Then pacchetto.AddRange(intestazioni)
                pacchetto.Add(If(ultimo, CByte(&H49), CByte(&H48)))
                Dim lungCorpo As Integer = 3 + letti
                pacchetto.Add(CByte((lungCorpo >> 8) And &HFF))
                pacchetto.Add(CByte(lungCorpo And &HFF))
                For i As Integer = 0 To letti - 1
                    pacchetto.Add(buffer(i))
                Next
                pacchetto(1) = CByte((pacchetto.Count >> 8) And &HFF)
                pacchetto(2) = CByte(pacchetto.Count And &HFF)
                stream.Write(pacchetto.ToArray(), 0, pacchetto.Count)
                stream.Flush()

                ' alla prima risposta chi riceve può dover accettare il file: si aspetta di più
                Dim risposta As Byte() = LeggiPacchetto(stream, If(primo, AttesaAccettazioneMs, AttesaPezzoMs))
                primo = False
                If risposta Is Nothing Then Return "Il dispositivo non ha risposto."
                Dim codice As Byte = risposta(0)
                inviati += letti
                If progresso IsNot Nothing Then progresso(If(lettore.Length = 0, 100, CInt(Math.Min(100L, inviati * 100L \ lettore.Length))))
                If ultimo Then
                    If codice = &HA0 Then Return ""
                    Return MotivoRifiuto(codice)
                End If
                If codice <> &H90 Then Return MotivoRifiuto(codice)
            Loop
        End Using
    End Function

    Private Shared Sub Abbandona(stream As NetworkStream)
        Try
            Dim richiesta As Byte() = {&HFF, &H0, &H3}
            stream.Write(richiesta, 0, richiesta.Length)
            stream.Flush()
            LeggiPacchetto(stream, 3000)
        Catch
        End Try
    End Sub

    Private Shared Function MotivoRifiuto(codice As Byte) As String
        Select Case codice
            Case &HC3, &HC1, &HC0
                Return "Il dispositivo ha rifiutato il file."
            Case &HCF, &HCE
                Return "Il dispositivo non accetta questo tipo di file."
            Case &HCD, &HCC
                Return "Il file è troppo grande per il dispositivo."
            Case &HD3, &HD1
                Return "Il dispositivo non ha spazio o non è pronto a ricevere."
            Case Else
                Return "L'invio non è riuscito (codice " & codice.ToString("X2", CultureInfo.InvariantCulture) & ")."
        End Select
    End Function

    Private Shared Function LeggiPacchetto(stream As NetworkStream, attesaMs As Integer) As Byte()
        Try
            stream.ReadTimeout = attesaMs
            Dim testa(2) As Byte
            If Not LeggiEsatto(stream, testa, 3) Then Return Nothing
            Dim lunghezza As Integer = (CInt(testa(1)) << 8) Or CInt(testa(2))
            If lunghezza < 3 Then Return Nothing
            Dim pacchetto(lunghezza - 1) As Byte
            pacchetto(0) = testa(0)
            pacchetto(1) = testa(1)
            pacchetto(2) = testa(2)
            If lunghezza > 3 Then
                Dim resto(lunghezza - 4) As Byte
                If Not LeggiEsatto(stream, resto, lunghezza - 3) Then Return Nothing
                Array.Copy(resto, 0, pacchetto, 3, lunghezza - 3)
            End If
            Return pacchetto
        Catch ex As Exception
            log.ScriviLog("WGInvioBluetooth.LeggiPacchetto: " & ex.Message)
            Return Nothing
        End Try
    End Function

    Private Shared Function LeggiEsatto(stream As NetworkStream, buffer As Byte(), quantita As Integer) As Boolean
        Dim totali As Integer = 0
        While totali < quantita
            Dim letti As Integer = stream.Read(buffer, totali, quantita - totali)
            If letti <= 0 Then Return False
            totali += letti
        End While
        Return True
    End Function

End Class
