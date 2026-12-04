''' <summary>
''' Quello che lo scanner scelto sa fare davvero: le risoluzioni, i colori e se ha l'alimentatore dei fogli. Si chiede allo scanner quando
''' lo si sceglie e si salva nella configurazione, così la configurazione mostra solo le scelte possibili.
''' </summary>
Public Class CapacitaScanner

    Private Shared ReadOnly log As New wgcontrols.Logger()

    ''' <summary>Le risoluzioni che si mostrano, se lo scanner le ha: le più usate.</summary>
    Public Shared ReadOnly RisoluzioniComuni As Integer() = {75, 100, 150, 200, 300, 400, 600, 1200}

    Public Property Risoluzioni As New List(Of Integer)()
    ''' <summary>"colori", "grigi", "biancoenero".</summary>
    Public Property Colori As New List(Of String)()
    Public Property Alimentatore As Boolean
    ''' <summary>Vero se lo scanner ha risposto; falso se si usano le scelte più comuni.</summary>
    Public Property Lette As Boolean

    ''' <summary>Le scelte più comuni, per uno scanner che non dice cosa sa fare.</summary>
    Public Shared Function Comuni() As CapacitaScanner
        Return New CapacitaScanner With {
            .Risoluzioni = New List(Of Integer) From {150, 200, 300, 600},
            .Colori = New List(Of String) From {"colori", "grigi", "biancoenero"},
            .Alimentatore = False,
            .Lette = False}
    End Function

    ''' <summary>Tiene, tra le risoluzioni dichiarate, quelle più usate; se nessuna lo è, le dichiarate (al massimo dieci).</summary>
    Public Shared Function FiltraRisoluzioni(dichiarate As IEnumerable(Of Integer)) As List(Of Integer)
        Try
            Dim tutte As List(Of Integer) = dichiarate.Where(Function(r) r > 0).Distinct().OrderBy(Function(r) r).ToList()
            Dim comuni As List(Of Integer) = tutte.Where(Function(r) RisoluzioniComuni.Contains(r)).ToList()
            If comuni.Count > 0 Then Return comuni
            If tutte.Count <= 10 Then Return tutte
            ' Un intervallo continuo: le risoluzioni comuni che ci stanno dentro.
            Dim minimo As Integer = tutte.First()
            Dim massimo As Integer = tutte.Last()
            Dim dentro As List(Of Integer) = RisoluzioniComuni.Where(Function(r) r >= minimo AndAlso r <= massimo).ToList()
            Return If(dentro.Count > 0, dentro, tutte.Take(10).ToList())
        Catch ex As Exception
            log.ScriviLog("CapacitaScanner.FiltraRisoluzioni: " & ex.Message)
            Return New List(Of Integer) From {300}
        End Try
    End Function

    Public Function Serializza() As String
        Return String.Join(",", Risoluzioni) & "|" & String.Join(",", Colori) & "|" & If(Alimentatore, "1", "0") & "|" & If(Lette, "1", "0")
    End Function

    Public Shared Function Deserializza(testo As String) As CapacitaScanner
        Try
            If String.IsNullOrWhiteSpace(testo) Then Return Nothing
            Dim parti As String() = testo.Split("|"c)
            If parti.Length < 4 Then Return Nothing
            Dim c As New CapacitaScanner()
            For Each r As String In parti(0).Split(","c)
                Dim n As Integer
                If Integer.TryParse(r, n) AndAlso n > 0 Then c.Risoluzioni.Add(n)
            Next
            c.Colori = parti(1).Split(","c).Where(Function(x) x <> "").ToList()
            c.Alimentatore = parti(2) = "1"
            c.Lette = parti(3) = "1"
            If c.Risoluzioni.Count = 0 OrElse c.Colori.Count = 0 Then Return Nothing
            Return c
        Catch ex As Exception
            log.ScriviLog("CapacitaScanner.Deserializza: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Chiede allo scanner cosa sa fare, con il suo protocollo; se non risponde, le scelte più comuni.</summary>
    Public Shared Async Function LeggiAsync(scanner As DispositivoScanner) As Task(Of CapacitaScanner)
        Try
            Dim lette As CapacitaScanner = Nothing
            Select Case scanner.Protocollo
                Case ProtocolloScanner.Rete : lette = Await ScannerRete.Capacita(scanner)
                Case ProtocolloScanner.Twain : lette = Await ScannerTwain.Capacita(scanner)
                Case Else : lette = Await ScannerWia.Capacita(scanner)
            End Select
            If lette Is Nothing OrElse lette.Risoluzioni.Count = 0 OrElse lette.Colori.Count = 0 Then Return Comuni()
            lette.Lette = True
            Return lette
        Catch ex As Exception
            log.ScriviLog("CapacitaScanner.LeggiAsync: " & ex.ToString())
            Return Comuni()
        End Try
    End Function

End Class
