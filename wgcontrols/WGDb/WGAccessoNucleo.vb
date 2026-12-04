Imports System
Imports System.ComponentModel
Imports System.Reflection

''' <summary>
''' Le librerie di WinGabriel si possono usare anche da altri programmi (basta distribuirle accanto al programma): le classi
''' delle librerie, i dati, la posta, la musica e il resto si creano e si chiamano senza vincoli. Fanno eccezione due parti, che
''' esistono solo per far funzionare WinGabriel e si rifiutano di partire dentro un altro programma:
'''   - il nucleo di menu e campi di wgcontrols (WGMenu, WGMenuLista, WGMenuOpzioni, WGCampo, WGCampi, WGCampoTesto,
'''     WGCampoMovimento, WGContenitore);
'''   - il sistema dei plugin (WGPlugin e il gestore in WGCentrale).
''' Chi le crea chiama Richiedi() per prima cosa. Il programma in esecuzione deve essere WinGabriel; dentro Visual Studio
''' (progettazione dei form) il controllo non scatta. Non protegge da chi modifica le librerie: dice solo "qui no".
''' </summary>
Public NotInheritable Class WGAccessoNucleo

    Private Shared _esito As Integer = 0 ' 0 da controllare, 1 consentito, 2 negato
    Private Shared _avvisato As Integer = 0

    Private Sub New()
    End Sub

    ''' <summary>Se il programma in esecuzione non e WinGabriel registra il rifiuto e lancia UnauthorizedAccessException.</summary>
    Public Shared Sub Richiedi()
        Try
            If _esito = 1 Then Return
            If _esito = 0 Then
                _esito = If(Valuta(), 1, 2)
            End If
            If _esito = 1 Then Return
        Catch ex As Exception
            RegistroErrori.Registra("WGAccessoNucleo.Richiedi", ex)
            Return
        End Try
        Try
            If System.Threading.Interlocked.Exchange(_avvisato, 1) = 0 Then
                Dim registro As New LoggerWGDb()
                registro.ScriviLog("WGAccessoNucleo: il nucleo di menu e campi e il sistema dei plugin non si usano fuori da WinGabriel.")
            End If
        Catch exLog As Exception
            RegistroErrori.Registra("WGAccessoNucleo.Richiedi", exLog)
        End Try
        Throw New UnauthorizedAccessException("Questa parte delle librerie di WinGabriel funziona solo dentro WinGabriel.")
    End Sub

    Private Shared Function Valuta() As Boolean
        Try
            If LicenseManager.UsageMode = LicenseUsageMode.Designtime Then Return True
            Dim ingresso As Assembly = Assembly.GetEntryAssembly()
            If ingresso Is Nothing OrElse ingresso.IsDynamic Then Return False
            Dim nome As String = ingresso.GetName().Name
            Return Not String.IsNullOrEmpty(nome) AndAlso nome.StartsWith("WinGabriel", StringComparison.OrdinalIgnoreCase)
        Catch ex As Exception
            RegistroErrori.Registra("WGAccessoNucleo.Valuta", ex)
            Return False
        End Try
    End Function

End Class
