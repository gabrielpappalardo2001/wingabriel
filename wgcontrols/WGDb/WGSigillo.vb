Imports System
Imports System.Collections.Concurrent
Imports System.IO
Imports System.Reflection

''' <summary>
''' Vincolo d'uso delle librerie di WinGabriel: le funzioni delicate (cifratura, derivazione delle chiavi) rispondono solo a chi
''' fa parte di WinGabriel. Chi chiama deve essere un assembly di WinGabriel (nome che inizia per "WG" o "WinGabriel") caricato
''' dalla stessa cartella di questa libreria, e il programma in esecuzione deve stare in quella cartella: un'altra applicazione,
''' uno script o un plugin che carichi le dll di WinGabriel da fuori, o che le chiami con codice proprio, riceve un rifiuto.
''' La libreria nativa di cifratura fa un controllo parallelo (WGCifratura32.dll e WGCifratura64.dll, funzione OspiteAutorizzato).
''' Non protegge da chi modifica o smonta le librerie: toglie l'uso comodo, non l'attacco con il codice in mano.
''' </summary>
Friend NotInheritable Class WGSigillo

    Private Shared ReadOnly _esiti As New ConcurrentDictionary(Of Assembly, Boolean)()
    Private Shared ReadOnly _registro As New LoggerWGDb()
    Private Shared _cartellaProgramma As String = Nothing
    Private Shared _cartellaProgrammaLetta As Boolean = False
    Private Shared ReadOnly _blocco As New Object()

    Private Sub New()
    End Sub

    ' Vero se l'assembly che ha chiamato puo usare le funzioni delicate. Ogni esito si ricorda: il controllo vero si fa una volta per assembly.
    Friend Shared Function Autorizzato(chiamante As Assembly) As Boolean
        Try
            If chiamante Is Nothing Then Return False
            Dim propria As Assembly = GetType(WGSigillo).Assembly
            If chiamante Is propria Then Return True
            Dim esito As Boolean
            If _esiti.TryGetValue(chiamante, esito) Then Return esito
            esito = Verifica(chiamante, propria)
            _esiti(chiamante) = esito
            If Not esito Then Registra("WGSigillo: richiesta rifiutata, " & Descrivi(chiamante) & " non e un assembly di WinGabriel caricato dalla cartella del programma.")
            Return esito
        Catch ex As Exception
            RegistroErrori.Registra("WGSigillo.Autorizzato", ex)
            Return False
        End Try
    End Function

    Private Shared Function Verifica(chiamante As Assembly, propria As Assembly) As Boolean
        Try
            If chiamante.IsDynamic Then Return False
            Dim nome As String = chiamante.GetName().Name
            If String.IsNullOrEmpty(nome) Then Return False
            If Not (nome.StartsWith("WG", StringComparison.OrdinalIgnoreCase) OrElse nome.StartsWith("WinGabriel", StringComparison.OrdinalIgnoreCase)) Then Return False

            Dim cartellaLibreria As String = CartellaDi(propria.Location)
            Dim cartellaChiamante As String = CartellaDi(chiamante.Location)
            If cartellaLibreria.Length = 0 OrElse cartellaChiamante.Length = 0 Then Return False
            If Not String.Equals(cartellaLibreria, cartellaChiamante, StringComparison.OrdinalIgnoreCase) Then Return False

            Dim cartellaProgramma As String = CartellaDelProgramma()
            If cartellaProgramma.Length = 0 Then Return False
            Return String.Equals(cartellaLibreria, cartellaProgramma, StringComparison.OrdinalIgnoreCase)
        Catch ex As Exception
            RegistroErrori.Registra("WGSigillo.Verifica", ex)
            Return False
        End Try
    End Function

    ' Cartella del programma in esecuzione (l'exe che ha avviato il processo), "" se non si sa.
    Private Shared Function CartellaDelProgramma() As String
        Try
            If _cartellaProgrammaLetta Then Return _cartellaProgramma
            SyncLock _blocco
                If _cartellaProgrammaLetta Then Return _cartellaProgramma
                Dim cartella As String = ""
                Dim ingresso As Assembly = Assembly.GetEntryAssembly()
                If ingresso IsNot Nothing AndAlso Not ingresso.IsDynamic Then cartella = CartellaDi(ingresso.Location)
                If cartella.Length = 0 Then
                    Using p As Process = Process.GetCurrentProcess()
                        cartella = CartellaDi(p.MainModule.FileName)
                    End Using
                End If
                _cartellaProgramma = cartella
                _cartellaProgrammaLetta = True
                Return cartella
            End SyncLock
        Catch ex As Exception
            RegistroErrori.Registra("WGSigillo.CartellaDelProgramma", ex)
            Return ""
        End Try
    End Function

    Private Shared Function CartellaDi(percorso As String) As String
        Try
            If String.IsNullOrEmpty(percorso) Then Return ""
            Dim cartella As String = Path.GetDirectoryName(percorso)
            If String.IsNullOrEmpty(cartella) Then Return ""
            Return cartella.TrimEnd("\"c)
        Catch ex As Exception
            RegistroErrori.Registra("WGSigillo.CartellaDi", ex)
            Return ""
        End Try
    End Function

    Private Shared Function Descrivi(chiamante As Assembly) As String
        Try
            Return "l'assembly " & chiamante.GetName().Name
        Catch ex As Exception
            RegistroErrori.Registra("WGSigillo.Descrivi", ex)
            Return "un assembly sconosciuto"
        End Try
    End Function

    Private Shared Sub Registra(messaggio As String)
        Try
            _registro.ScriviLog(messaggio)
        Catch exLog As Exception
            RegistroErrori.Registra("WGSigillo.Registra", exLog)
        End Try
    End Sub

End Class
