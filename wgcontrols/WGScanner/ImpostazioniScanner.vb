Imports WGOcr
Imports System.IO

''' <summary>Il protocollo con cui WinGabriel parla con lo scanner.</summary>
Public Enum ProtocolloScanner
    ''' <summary>Windows Image Acquisition: gli scanner collegati con il cavo e quelli in rete installati in Windows.</summary>
    Wia
    ''' <summary>TWAIN: i driver dei produttori.</summary>
    Twain
    ''' <summary>eSCL (AirScan): gli scanner e le multifunzione in rete, senza driver.</summary>
    Rete
End Enum

''' <summary>Uno scanner trovato o salvato: il nome da leggere e l'identificativo con cui ritrovarlo.</summary>
Public Class DispositivoScanner
    Public Property Nome As String = ""
    Public Property Protocollo As ProtocolloScanner
    ''' <summary>Per WIA l'identificativo del dispositivo, per TWAIN il nome della sorgente, per la rete l'indirizzo eSCL (http://.../eSCL).</summary>
    Public Property Indirizzo As String = ""

    ''' <summary>Il codice salvato nella configurazione: protocollo e indirizzo.</summary>
    Public ReadOnly Property Codice As String
        Get
            Select Case Protocollo
                Case ProtocolloScanner.Twain : Return "twain:" & Indirizzo
                Case ProtocolloScanner.Rete : Return "escl:" & Indirizzo
                Case Else : Return "wia:" & Indirizzo
            End Select
        End Get
    End Property

    ''' <summary>Il nome con il tipo di collegamento, come compare negli elenchi.</summary>
    Public ReadOnly Property NomeCompleto As String
        Get
            Select Case Protocollo
                Case ProtocolloScanner.Twain : Return TestiOcr.Componi(TestiOcr.NomeTwain, "nome", Nome)
                Case ProtocolloScanner.Rete : Return TestiOcr.Componi(TestiOcr.NomeRete, "nome", Nome)
                Case Else : Return TestiOcr.Componi(TestiOcr.NomeWia, "nome", Nome)
            End Select
        End Get
    End Property

    Public Shared Function DaCodice(codice As String, nome As String) As DispositivoScanner
        Try
            If String.IsNullOrWhiteSpace(codice) Then Return Nothing
            Dim d As New DispositivoScanner With {.Nome = If(nome, "")}
            If codice.StartsWith("twain:", StringComparison.Ordinal) Then
                d.Protocollo = ProtocolloScanner.Twain
                d.Indirizzo = codice.Substring(6)
            ElseIf codice.StartsWith("escl:", StringComparison.Ordinal) Then
                d.Protocollo = ProtocolloScanner.Rete
                d.Indirizzo = codice.Substring(5)
            ElseIf codice.StartsWith("wia:", StringComparison.Ordinal) Then
                d.Protocollo = ProtocolloScanner.Wia
                d.Indirizzo = codice.Substring(4)
            Else
                Return Nothing
            End If
            If d.Nome = "" Then d.Nome = d.Indirizzo
            Return d
        Catch ex As Exception
            Call New wgcontrols.Logger().ScriviLog("DispositivoScanner.DaCodice: " & ex.Message)
            Return Nothing
        End Try
    End Function
End Class

''' <summary>Le impostazioni della scansione (menu Scanner, voce Configurazione), salvate nella configurazione di WinGabriel.</summary>
Public NotInheritable Class ImpostazioniScanner

    Private Shared ReadOnly log As New wgcontrols.Logger()

    Private Const ChiaveScanner As String = "scanner_predefinito"
    Private Const ChiaveNomeScanner As String = "scanner_nome_predefinito"
    Private Const ChiaveRisoluzione As String = "scanner_risoluzione"
    Private Const ChiaveColore As String = "scanner_colore"
    Private Const ChiaveOrigine As String = "scanner_origine"
    Private Const ChiaveFormato As String = "scanner_formato"
    Private Const ChiaveCartella As String = "scanner_cartella"
    Private Const ChiaveScannerRete As String = "scanner_rete_aggiunti"
    Private Const ChiaveCapacita As String = "scanner_capacita"



    Private Sub New()
    End Sub

    Private Shared Function Leggi(chiave As String, predefinito As String) As String
        Try
            Dim valore As String = New wgcontrols.WGConfig().LeggiValore(chiave)
            Return If(String.IsNullOrWhiteSpace(valore), predefinito, valore)
        Catch ex As Exception
            log.ScriviLog("ImpostazioniScanner.Leggi " & chiave & ": " & ex.Message)
            Return predefinito
        End Try
    End Function

    Private Shared Sub Scrivi(chiave As String, valore As String)
        Try
            Call New wgcontrols.WGConfig().SalvaValore(chiave, If(valore, ""))
        Catch ex As Exception
            log.ScriviLog("ImpostazioniScanner.Scrivi " & chiave & ": " & ex.Message)
        End Try
    End Sub

    Public Shared Function ScannerPredefinito() As DispositivoScanner
        Return DispositivoScanner.DaCodice(Leggi(ChiaveScanner, ""), Leggi(ChiaveNomeScanner, ""))
    End Function

    Public Shared Sub ImpostaScannerPredefinito(d As DispositivoScanner, Optional capacita As CapacitaScanner = Nothing)
        If d Is Nothing Then
            Scrivi(ChiaveScanner, "")
            Scrivi(ChiaveNomeScanner, "")
            Scrivi(ChiaveCapacita, "")
        Else
            Scrivi(ChiaveScanner, d.Codice)
            Scrivi(ChiaveNomeScanner, d.Nome)
            Scrivi(ChiaveCapacita, If(capacita IsNot Nothing, capacita.Serializza(), ""))
        End If
    End Sub

    ''' <summary>Quello che sa fare lo scanner scelto, letto quando lo si è scelto; Nothing se non si è ancora letto.</summary>
    Public Shared Function CapacitaSalvate() As CapacitaScanner
        Return CapacitaScanner.Deserializza(Leggi(ChiaveCapacita, ""))
    End Function

    Public Shared Sub SalvaCapacita(capacita As CapacitaScanner)
        If capacita IsNot Nothing Then Scrivi(ChiaveCapacita, capacita.Serializza())
    End Sub

    Private Shared Function CapacitaAttuali() As CapacitaScanner
        Dim c As CapacitaScanner = CapacitaSalvate()
        Return If(c, CapacitaScanner.Comuni())
    End Function

    ''' <summary>La risoluzione scelta, o la più vicina tra quelle che lo scanner ha (300 se non si è scelto niente).</summary>
    Public Shared Property Risoluzione As Integer
        Get
            Try
                Dim valore As Integer
                If Not Integer.TryParse(Leggi(ChiaveRisoluzione, "300"), valore) Then valore = 300
                Dim possibili As List(Of Integer) = CapacitaAttuali().Risoluzioni
                If possibili.Count = 0 OrElse possibili.Contains(valore) Then Return valore
                Return possibili.OrderBy(Function(r) Math.Abs(r - valore)).First()
            Catch ex As Exception
                log.ScriviLog("ImpostazioniScanner.Risoluzione: " & ex.Message)
                Return 300
            End Try
        End Get
        Set(value As Integer)
            Scrivi(ChiaveRisoluzione, value.ToString())
        End Set
    End Property

    ''' <summary>"colori", "grigi" o "biancoenero": quello scelto se lo scanner lo sa fare, altrimenti il primo che sa fare.</summary>
    Public Shared Property Colore As String
        Get
            Try
                Dim v As String = Leggi(ChiaveColore, "colori")
                Dim possibili As List(Of String) = CapacitaAttuali().Colori
                If possibili.Count = 0 OrElse possibili.Contains(v) Then Return v
                Return possibili(0)
            Catch ex As Exception
                log.ScriviLog("ImpostazioniScanner.Colore: " & ex.Message)
                Return "colori"
            End Try
        End Get
        Set(value As String)
            Scrivi(ChiaveColore, value)
        End Set
    End Property

    ''' <summary>Vero se i fogli si prendono dall'alimentatore: solo se è attivato e lo scanner ce l'ha.</summary>
    Public Shared Property DaAlimentatore As Boolean
        Get
            Return Leggi(ChiaveOrigine, "piano") = "alimentatore" AndAlso CapacitaAttuali().Alimentatore
        End Get
        Set(value As Boolean)
            Scrivi(ChiaveOrigine, If(value, "alimentatore", "piano"))
        End Set
    End Property

    ''' <summary>"pdf", "png" o "jpg": il formato con cui si salva l'immagine della scansione.</summary>
    Public Shared Property Formato As String
        Get
            Dim v As String = Leggi(ChiaveFormato, "pdf")
            If v <> "png" AndAlso v <> "jpg" Then v = "pdf"
            Return v
        End Get
        Set(value As String)
            Scrivi(ChiaveFormato, value)
        End Set
    End Property

    Public Shared Function NomeFormato(valore As String) As String
        Select Case valore
            Case "png" : Return "PNG"
            Case "jpg" : Return "JPEG"
            Case Else : Return "PDF"
        End Select
    End Function

    ''' <summary>La cartella dove si salvano le scansioni: Documenti\Scansioni, se non se ne è scelta un'altra.</summary>
    Public Shared Property Cartella As String
        Get
            Dim predefinita As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Scansioni")
            Dim v As String = Leggi(ChiaveCartella, "")
            If v = "" Then Return predefinita
            Return v
        End Get
        Set(value As String)
            Scrivi(ChiaveCartella, value)
        End Set
    End Property

    ''' <summary>Gli scanner in rete aggiunti a mano con il loro indirizzo.</summary>
    Public Shared Function ScannerReteAggiunti() As List(Of DispositivoScanner)
        Dim elenco As New List(Of DispositivoScanner)()
        Try
            For Each valore As String In New wgcontrols.WGConfig().LeggiValoriMultipli(ChiaveScannerRete)
                Dim parti As String() = valore.Split(New Char() {"|"c}, 2)
                If parti.Length = 2 Then elenco.Add(New DispositivoScanner With {.Nome = parti(0), .Indirizzo = parti(1), .Protocollo = ProtocolloScanner.Rete})
            Next
        Catch ex As Exception
            log.ScriviLog("ImpostazioniScanner.ScannerReteAggiunti: " & ex.Message)
        End Try
        Return elenco
    End Function

    Public Shared Sub AggiungiScannerRete(d As DispositivoScanner)
        Try
            If ScannerReteAggiunti().Any(Function(s) String.Equals(s.Indirizzo, d.Indirizzo, StringComparison.OrdinalIgnoreCase)) Then Return
            Call New wgcontrols.WGConfig().AggiungiValoreMultiplo(ChiaveScannerRete, d.Nome.Replace("|", " ") & "|" & d.Indirizzo)
        Catch ex As Exception
            log.ScriviLog("ImpostazioniScanner.AggiungiScannerRete: " & ex.Message)
        End Try
    End Sub

    Public Shared Sub TogliScannerRete(d As DispositivoScanner)
        Try
            Dim cfg As New wgcontrols.WGConfig()
            For Each valore As String In cfg.LeggiValoriMultipli(ChiaveScannerRete)
                If valore.EndsWith("|" & d.Indirizzo, StringComparison.OrdinalIgnoreCase) Then cfg.EliminaValoreMultiplo(ChiaveScannerRete, valore)
            Next
        Catch ex As Exception
            log.ScriviLog("ImpostazioniScanner.TogliScannerRete: " & ex.Message)
        End Try
    End Sub

End Class
