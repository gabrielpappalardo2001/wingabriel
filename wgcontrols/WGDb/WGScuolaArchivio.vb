Imports System
Imports System.IO
Imports System.Security.Cryptography
Imports System.Text
Imports System.Xml

''' <summary>
''' L'archivio cifrato della modalità scuola: un solo file, in un percorso casuale, con lo stato della scuola e tutte le impostazioni
''' tranne quelle della voce e dell'avvio (che restano nel config.xml della scuola perché servono prima di tutto il resto).
'''   - Il file è cifrato con la chiave dell'account di Windows (DPAPI) e con il percorso del programma: un altro account, o WinGabriel
'''     spostato in un'altra cartella, non riesce a leggerlo e la modalità riparte normale.
'''   - Il percorso del file lo tiene una sola chiave del config.xml personale ("scuola_archivio"). Se la chiave o il file vengono
'''     cancellati, la modalità riparte normale.
'''   - Dentro il file c'è un documento delle impostazioni con lo stesso formato del config.xml: WGConfig lo usa per le impostazioni della
'''     scuola, WGScuolaNucleo per lo stato.
''' </summary>
Public NotInheritable Class WGScuolaArchivio

    Private Const ChiavePuntatore As String = "scuola_archivio"

    Public Shared ReadOnly Blocco As New Object()
    Private Shared ReadOnly _doc As New XmlDocument()
    Private Shared _percorso As String = ""
    Private Shared _ultimaModifica As DateTime = DateTime.MinValue
    Private Shared _caricato As Boolean

    Private Sub New()
    End Sub

    ''' <summary>Il documento delle impostazioni della scuola (sempre con la radice); da usare sotto Blocco.</summary>
    Public Shared Function Documento() As XmlDocument
        AssicuraRadice()
        Return _doc
    End Function

    Private Shared Sub AssicuraRadice()
        If _doc.DocumentElement Is Nothing Then
            _doc.XmlResolver = Nothing
            _doc.RemoveAll()
            _doc.AppendChild(_doc.CreateXmlDeclaration("1.0", "UTF-8", Nothing))
            _doc.AppendChild(_doc.CreateElement("Configurazioni"))
        End If
    End Sub

    ''' <summary>Legge l'archivio dal suo posto. Vero se c'è, si decifra e ha il formato giusto; altrimenti il documento resta vuoto.</summary>
    Public Shared Function Carica() As Boolean
        SyncLock Blocco
            Try
                _caricato = True
                _doc.RemoveAll()
                AssicuraRadice()
                Dim percorso As String = LeggiPuntatore()
                If percorso = "" OrElse Not File.Exists(percorso) Then Return False
                _percorso = percorso
                Dim dati As Byte() = Decifra(File.ReadAllBytes(percorso))
                If dati Is Nothing Then Return False
                Dim temporaneo As New XmlDocument()
                temporaneo.XmlResolver = Nothing
                temporaneo.LoadXml(Encoding.UTF8.GetString(dati))
                If temporaneo.DocumentElement Is Nothing Then Return False
                _doc.RemoveAll()
                For Each n As XmlNode In temporaneo.ChildNodes
                    _doc.AppendChild(_doc.ImportNode(n, True))
                Next
                AssicuraRadice()
                _ultimaModifica = File.GetLastWriteTimeUtc(percorso)
                Return True
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaArchivio.Carica", ex)
                Return False
            End Try
        End SyncLock
    End Function

    ''' <summary>Un altro programma di WinGabriel può avere cambiato il file: se è più recente di quello caricato lo si rilegge.</summary>
    Public Shared Sub RicaricaSeCambiato()
        SyncLock Blocco
            Try
                If Not _caricato OrElse _percorso = "" OrElse Not File.Exists(_percorso) Then Return
                If File.GetLastWriteTimeUtc(_percorso) = _ultimaModifica Then Return
                Carica()
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaArchivio.RicaricaSeCambiato", ex)
            End Try
        End SyncLock
    End Sub

    ''' <summary>Scrive l'archivio cifrato; se non ha ancora un posto ne sceglie uno casuale e lo annota nel config.xml personale.</summary>
    Public Shared Sub Salva()
        SyncLock Blocco
            Try
                AssicuraRadice()
                If _percorso = "" Then _percorso = LeggiPuntatore()
                If _percorso = "" Then
                    _percorso = NuovoPercorso()
                    ScriviPuntatore(_percorso)
                End If
                Dim cartella As String = Path.GetDirectoryName(_percorso)
                If Not Directory.Exists(cartella) Then Directory.CreateDirectory(cartella)
                Dim cifrati As Byte() = Cifra(Encoding.UTF8.GetBytes(_doc.OuterXml))
                Dim temporaneo As String = _percorso & ".t"
                File.WriteAllBytes(temporaneo, cifrati)
                If File.Exists(_percorso) Then
                    File.Delete(_percorso)
                End If
                File.Move(temporaneo, _percorso)
                _ultimaModifica = File.GetLastWriteTimeUtc(_percorso)
                _caricato = True
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaArchivio.Salva", ex)
            End Try
        End SyncLock
    End Sub

#Region "Cifratura"

    ' L'entropia lega l'archivio al programma: spostato in un'altra cartella, non si decifra più.
    Private Shared Function Entropia() As Byte()
        Return Encoding.UTF8.GetBytes(AppDomain.CurrentDomain.BaseDirectory.TrimEnd("\"c).ToLowerInvariant())
    End Function

    Private Shared Function Cifra(dati As Byte()) As Byte()
        Return ProtectedData.Protect(dati, Entropia(), DataProtectionScope.CurrentUser)
    End Function

    ' Nothing se non si decifra (altro account, programma spostato, file alterato).
    Private Shared Function Decifra(dati As Byte()) As Byte()
        Try
            Return ProtectedData.Unprotect(dati, Entropia(), DataProtectionScope.CurrentUser)
        Catch ex As CryptographicException
            Return Nothing
        End Try
    End Function

#End Region

#Region "Percorso casuale"

    Private Shared Function Casuale(lunghezza As Integer) As String
        Dim b(lunghezza \ 2) As Byte
        Using g As RandomNumberGenerator = RandomNumberGenerator.Create()
            g.GetBytes(b)
        End Using
        Return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant().Substring(0, lunghezza)
    End Function

    Private Shared Function NuovoPercorso() As String
        Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Casuale(14), Casuale(12))
    End Function

    ' Il percorso annotato nel config.xml personale, vuoto se non c'è.
    Private Shared Function LeggiPuntatore() As String
        Try
            Dim file As String = WGScuolaNucleo.PercorsoConfigPersonale()
            If file = "" OrElse Not System.IO.File.Exists(file) Then Return ""
            Dim doc As New XmlDocument()
            doc.XmlResolver = Nothing
            doc.Load(file)
            If doc.DocumentElement Is Nothing Then Return ""
            For Each n As XmlNode In doc.DocumentElement.ChildNodes
                Dim e As XmlElement = TryCast(n, XmlElement)
                If e IsNot Nothing AndAlso e.GetAttribute("id") = ChiavePuntatore Then Return e.InnerText.Trim()
            Next
            Return ""
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaArchivio.LeggiPuntatore", ex)
            Return ""
        End Try
    End Function

    Private Shared Sub ScriviPuntatore(percorso As String)
        Try
            Dim file As String = WGScuolaNucleo.PercorsoConfigPersonale()
            If file = "" Then Return
            Dim cartella As String = Path.GetDirectoryName(file)
            If Not Directory.Exists(cartella) Then Directory.CreateDirectory(cartella)
            Dim doc As New XmlDocument()
            doc.XmlResolver = Nothing
            If System.IO.File.Exists(file) Then doc.Load(file)
            If doc.DocumentElement Is Nothing Then doc.LoadXml("<?xml version=""1.0"" encoding=""UTF-8""?><Configurazioni />")
            WGScuolaNucleo.ImpostaValoreConfig(doc, ChiavePuntatore, percorso)
            Dim temporaneo As String = file & ".scuola.tmp"
            doc.Save(temporaneo)
            If System.IO.File.Exists(file) Then System.IO.File.Delete(file)
            System.IO.File.Move(temporaneo, file)
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaArchivio.ScriviPuntatore", ex)
        End Try
    End Sub

#End Region

End Class
