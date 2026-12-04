Imports WGOcr
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Threading

''' <summary>
''' Gli scanner WIA (Windows Image Acquisition) con la libreria di automazione di Windows, senza le sue finestre: quelli collegati con il cavo
''' e quelli in rete che Windows ha installato (WSD). Gli oggetti COM di WIA vogliono un filo STA, che si crea per ogni operazione.
''' </summary>
Friend NotInheritable Class ScannerWia

    Private Shared ReadOnly log As New wgcontrols.Logger()

    Private Const TipoScanner As Integer = 1
    Private Const FormatoPng As String = "{B96B3CAF-0728-11D3-9D7B-0000F81EF32E}"
    ' Proprietà WIA.
    Private Const ProprietaOrigine As Integer = 3088
    Private Const ProprietaCapacitaFogli As Integer = 3086
    Private Const ProprietaPagine As Integer = 3096
    Private Const ProprietaIntento As Integer = 6146
    Private Const ProprietaRisoluzioneX As Integer = 6147
    Private Const ProprietaRisoluzioneY As Integer = 6148
    Private Const ProprietaInizioX As Integer = 6149
    Private Const ProprietaInizioY As Integer = 6150
    Private Const ProprietaLarghezza As Integer = 6151
    Private Const ProprietaAltezza As Integer = 6152
    ' Errori WIA.
    Private Const ErroreCartaFinita As Integer = &H80210003
    Private Const ErroreCartaInceppata As Integer = &H80210002
    Private Const ErroreSpento As Integer = &H80210005
    Private Const ErroreOccupato As Integer = &H80210006
    Private Const ErroreCoperchioAperto As Integer = &H80210016
    Private Const ErroreScollegato As Integer = &H80210015
    Private Const ErroreRiscaldamento As Integer = &H80210007
    Private Const ErroreBloccato As Integer = &H8021000D
    Private Const ErroreLampadaSpenta As Integer = &H80210017
    Private Const ErroreComunicazione As Integer = &H8021000A
    ' Stato dell'alimentatore (proprietà 3087): foglio inceppato.
    Private Const ProprietaStatoFogli As Integer = 3087
    Private Const StatoInceppato As Integer = &H20
    ' Quanto si aspetta uno scanner in riscaldamento o occupato, come fanno i programmi di scansione.
    Private Const SecondiAttesaPronto As Integer = 120

    Private Sub New()
    End Sub

    ''' <summary>Esegue il lavoro su un filo STA nuovo e ne restituisce il risultato.</summary>
    Friend Shared Function SuFiloSta(Of T)(lavoro As Func(Of T)) As Task(Of T)
        Dim completamento As New TaskCompletionSource(Of T)()
        Dim filo As New Thread(Sub()
                                   Try
                                       completamento.SetResult(lavoro())
                                   Catch ex As Exception
                                       completamento.SetException(ex)
                                   End Try
                               End Sub)
        filo.IsBackground = True
        filo.SetApartmentState(ApartmentState.STA)
        filo.Start()
        Return completamento.Task
    End Function

    Public Shared Function Elenca() As Task(Of List(Of DispositivoScanner))
        Return SuFiloSta(Function()
                             Dim elenco As New List(Of DispositivoScanner)()
                             Try
                                 Dim gestore As Object = CreateObject("WIA.DeviceManager")
                                 Dim informazioni As Object = gestore.DeviceInfos
                                 For i As Integer = 1 To CInt(informazioni.Count)
                                     Try
                                         Dim info As Object = informazioni.Item(i)
                                         If CInt(info.Type) <> TipoScanner Then Continue For
                                         Dim nome As String = CStr(info.Properties.Item("Name").Value)
                                         elenco.Add(New DispositivoScanner With {.Nome = nome, .Indirizzo = CStr(info.DeviceID), .Protocollo = ProtocolloScanner.Wia})
                                     Catch exDispositivo As Exception
                                         log.ScriviLog("ScannerWia.Elenca (dispositivo): " & exDispositivo.Message)
                                     End Try
                                 Next
                             Catch ex As Exception
                                 log.ScriviLog("ScannerWia.Elenca: " & ex.Message)
                             End Try
                             Return elenco
                         End Function)
    End Function

    ''' <summary>
    ''' Scansiona con le impostazioni scelte e restituisce le immagini (una per pagina) salvate nella cartella indicata. Con l'alimentatore
    ''' prende fogli finché ce ne sono. Se non riesce lancia un'eccezione con un messaggio da leggere all'utente.
    ''' </summary>
    Public Shared Function Scansiona(scanner As DispositivoScanner, cartella As String, fase As Action(Of String)) As Task(Of List(Of String))
        Return SuFiloSta(Function()
                             Dim pagine As New List(Of String)()
                             Dim dispositivo As Object = Nothing
                             Try
                                 fase(TestiOcr.Componi(TestiOcr.FaseMiCollego, "nome", scanner.Nome))
                                 Dim gestore As Object = CreateObject("WIA.DeviceManager")
                                 Dim informazioni As Object = gestore.DeviceInfos
                                 For i As Integer = 1 To CInt(informazioni.Count)
                                     Dim info As Object = informazioni.Item(i)
                                     If String.Equals(CStr(info.DeviceID), scanner.Indirizzo, StringComparison.OrdinalIgnoreCase) Then
                                         Dim trovato As Object = info
                                         dispositivo = ConAttesa(Function() trovato.Connect(), fase)
                                         Exit For
                                     End If
                                 Next
                                 If dispositivo Is Nothing Then Throw New ErroreScansione(TestiOcr.Componi(TestiOcr.ErrNonTrovoScanner, "nome", scanner.Nome))

                                 fase(TestiOcr.FasePreparoScanner)
                                 If (LeggiProprieta(dispositivo.Properties, ProprietaStatoFogli, 0) And StatoInceppato) <> 0 Then Throw New ErroreScansione(TestiOcr.ErrFoglioInceppato)
                                 Dim alimentatore As Boolean = ImpostazioniScanner.DaAlimentatore
                                 ImpostaProprieta(dispositivo.Properties, ProprietaOrigine, If(alimentatore, 1, 2))
                                 If alimentatore Then ImpostaProprieta(dispositivo.Properties, ProprietaPagine, 0)
                                 Dim elemento As Object = dispositivo.Items.Item(1)
                                 Dim risoluzione As Integer = ImpostazioniScanner.Risoluzione
                                 Dim intento As Integer
                                 Select Case ImpostazioniScanner.Colore
                                     Case "grigi" : intento = 2
                                     Case "biancoenero" : intento = 4
                                     Case Else : intento = 1
                                 End Select
                                 ImpostaProprieta(elemento.Properties, ProprietaIntento, intento)
                                 ImpostaProprieta(elemento.Properties, ProprietaRisoluzioneX, risoluzione)
                                 ImpostaProprieta(elemento.Properties, ProprietaRisoluzioneY, risoluzione)
                                 ImpostaProprieta(elemento.Properties, ProprietaInizioX, 0)
                                 ImpostaProprieta(elemento.Properties, ProprietaInizioY, 0)
                                 ' Un foglio A4 intero (21 x 29,7 centimetri), o quello che lo scanner permette.
                                 ImpostaProprieta(elemento.Properties, ProprietaLarghezza, CInt(risoluzione * 8.27))
                                 ImpostaProprieta(elemento.Properties, ProprietaAltezza, CInt(risoluzione * 11.69))

                                 Do
                                     Dim numero As Integer = pagine.Count + 1
                                     fase(If(alimentatore, TestiOcr.Componi(TestiOcr.FaseScansioneFoglio, "numero", numero.ToString()), TestiOcr.FaseScansione))
                                     Dim immagine As Object
                                     Try
                                         Dim daTrasferire As Object = elemento
                                         immagine = ConAttesa(Function() daTrasferire.Transfer(FormatoPng), fase)
                                     Catch exCom As COMException When exCom.ErrorCode = ErroreCartaFinita
                                         If pagine.Count = 0 Then Throw New ErroreScansione(TestiOcr.ErrAlimentatoreVuoto)
                                         Exit Do
                                     End Try
                                     fase(If(alimentatore, TestiOcr.Componi(TestiOcr.FaseFoglioAcquisito, "numero", numero.ToString()), TestiOcr.FaseRicevoImmagine))
                                     pagine.Add(SalvaImmagineWia(immagine, cartella, numero))
                                     If Not alimentatore Then Exit Do
                                 Loop
                                 Return pagine
                             Catch exScansione As ErroreScansione
                                 Throw
                             Catch exCom As COMException
                                 log.ScriviLog("ScannerWia.Scansiona: " & exCom.ToString())
                                 Throw New ErroreScansione(MessaggioErrore(exCom.ErrorCode))
                             Catch ex As Exception
                                 log.ScriviLog("ScannerWia.Scansiona: " & ex.ToString())
                                 Throw New ErroreScansione(TestiOcr.Componi(TestiOcr.MsgScansioneNonRiuscita, "errore", ex.Message))
                             Finally
                                 Try
                                     If dispositivo IsNot Nothing Then Marshal.FinalReleaseComObject(dispositivo)
                                 Catch exRilascio As Exception
                                     log.ScriviLog("ScannerWia.Scansiona (rilascio): " & exRilascio.Message)
                                 End Try
                             End Try
                         End Function)
    End Function

    ''' <summary>
    ''' Risoluzioni (dai limiti della proprietà 6147), alimentatore (proprietà 3086, bit dell'alimentatore) e colori dello scanner WIA;
    ''' Nothing se non si collega.
    ''' </summary>
    Public Shared Function Capacita(scanner As DispositivoScanner) As Task(Of CapacitaScanner)
        Return SuFiloSta(Function()
                             Dim dispositivo As Object = Nothing
                             Try
                                 Dim gestore As Object = CreateObject("WIA.DeviceManager")
                                 Dim informazioni As Object = gestore.DeviceInfos
                                 For i As Integer = 1 To CInt(informazioni.Count)
                                     Dim info As Object = informazioni.Item(i)
                                     If String.Equals(CStr(info.DeviceID), scanner.Indirizzo, StringComparison.OrdinalIgnoreCase) Then
                                         dispositivo = info.Connect()
                                         Exit For
                                     End If
                                 Next
                                 If dispositivo Is Nothing Then Return CType(Nothing, CapacitaScanner)
                                 Dim risultato As New CapacitaScanner()
                                 Dim gestioneFogli As Integer = 0
                                 For Each p As Object In dispositivo.Properties
                                     If CInt(p.PropertyID) = ProprietaCapacitaFogli Then gestioneFogli = CInt(p.Value)
                                 Next
                                 risultato.Alimentatore = (gestioneFogli And 1) <> 0
                                 Dim elemento As Object = dispositivo.Items.Item(1)
                                 Dim dichiarate As New List(Of Integer)()
                                 For Each p As Object In elemento.Properties
                                     If CInt(p.PropertyID) <> ProprietaRisoluzioneX Then Continue For
                                     Select Case CInt(p.SubType)
                                         Case 1 ' intervallo
                                             Dim minimo As Integer = CInt(p.SubTypeMin)
                                             Dim massimo As Integer = CInt(p.SubTypeMax)
                                             dichiarate.AddRange(CapacitaScanner.RisoluzioniComuni.Where(Function(r) r >= minimo AndAlso r <= massimo))
                                         Case 2 ' elenco
                                             For Each v As Object In p.SubTypeValues
                                                 dichiarate.Add(CInt(v))
                                             Next
                                         Case Else
                                             dichiarate.Add(CInt(p.Value))
                                     End Select
                                 Next
                                 risultato.Risoluzioni = CapacitaScanner.FiltraRisoluzioni(dichiarate)
                                 ' WIA converte da solo tra colori, grigi e bianco e nero: lo sanno fare tutti.
                                 risultato.Colori = New List(Of String) From {"colori", "grigi", "biancoenero"}
                                 Return risultato
                             Catch ex As Exception
                                 log.ScriviLog("ScannerWia.Capacita: " & ex.ToString())
                                 Return CType(Nothing, CapacitaScanner)
                             Finally
                                 Try
                                     If dispositivo IsNot Nothing Then Marshal.FinalReleaseComObject(dispositivo)
                                 Catch exRilascio As Exception
                                     log.ScriviLog("ScannerWia.Capacita (rilascio): " & exRilascio.Message)
                                 End Try
                             End Try
                         End Function)
    End Function

    ''' <summary>
    ''' Esegue un'operazione WIA e, se lo scanner risponde che si sta riscaldando, che la lampada è spenta (si sta accendendo) o che è occupato,
    ''' aspetta e riprova per due minuti al massimo, dicendo cosa sta succedendo. Un errore di comunicazione si riprova tre volte.
    ''' </summary>
    Private Shared Function ConAttesa(Of T)(operazione As Func(Of T), fase As Action(Of String)) As T
        Dim limite As DateTime = DateTime.Now.AddSeconds(SecondiAttesaPronto)
        Dim erroriComunicazione As Integer = 0
        Do
            Dim codice As Integer
            Try
                Return operazione()
            Catch exCom As COMException
                codice = exCom.ErrorCode
                Dim daRiprovare As Boolean = codice = ErroreRiscaldamento OrElse codice = ErroreLampadaSpenta OrElse codice = ErroreOccupato OrElse codice = ErroreBloccato
                If codice = ErroreComunicazione Then
                    erroriComunicazione += 1
                    daRiprovare = erroriComunicazione <= 3
                End If
                If Not daRiprovare OrElse DateTime.Now > limite Then Throw
            End Try
            If codice = ErroreRiscaldamento OrElse codice = ErroreLampadaSpenta Then
                fase(TestiOcr.FaseRiscaldamento)
            ElseIf codice = ErroreComunicazione Then
                fase(TestiOcr.FaseAttesaPronto)
            Else
                fase(TestiOcr.FaseScannerOccupato)
            End If
            Thread.Sleep(2000)
        Loop
    End Function

    Private Shared Function LeggiProprieta(proprieta As Object, id As Integer, predefinito As Integer) As Integer
        Try
            For Each p As Object In proprieta
                If CInt(p.PropertyID) = id Then Return CInt(p.Value)
            Next
        Catch ex As Exception
            log.ScriviLog("ScannerWia.LeggiProprieta " & id.ToString() & ": " & ex.Message)
        End Try
        Return predefinito
    End Function

    Private Shared Function MessaggioErrore(codice As Integer) As String
        Select Case codice
            Case ErroreCartaInceppata : Return TestiOcr.ErrFoglioInceppato
            Case ErroreSpento, ErroreScollegato : Return TestiOcr.ErrSpento
            Case ErroreOccupato, ErroreBloccato : Return TestiOcr.ErrOccupato
            Case ErroreRiscaldamento, ErroreLampadaSpenta : Return TestiOcr.ErrTempoScaduto
            Case ErroreCoperchioAperto : Return TestiOcr.ErrCoperchio
            Case ErroreCartaFinita : Return TestiOcr.ErrAlimentatoreVuoto
            Case Else : Return TestiOcr.Componi(TestiOcr.ErrCodice, "errore", Hex(codice))
        End Select
    End Function

    ''' <summary>Imposta una proprietà WIA se esiste e si può scrivere, restando dentro i limiti che lo scanner accetta.</summary>
    Private Shared Sub ImpostaProprieta(proprieta As Object, id As Integer, valore As Integer)
        Try
            For Each p As Object In proprieta
                If CInt(p.PropertyID) <> id Then Continue For
                If CBool(p.IsReadOnly) Then Return
                Dim v As Integer = valore
                Try
                    ' SubType 1 = intervallo: si resta tra il minimo e il massimo
                    If CInt(p.SubType) = 1 Then v = Math.Max(CInt(p.SubTypeMin), Math.Min(CInt(p.SubTypeMax), v))
                Catch exLimiti As Exception
                    log.ScriviLog("ScannerWia.ImpostaProprieta (limiti " & id.ToString() & "): " & exLimiti.Message)
                End Try
                p.Value = v
                Return
            Next
        Catch ex As Exception
            log.ScriviLog("ScannerWia.ImpostaProprieta " & id.ToString() & ": " & ex.Message)
        End Try
    End Sub

    Private Shared Function SalvaImmagineWia(immagine As Object, cartella As String, numero As Integer) As String
        Dim estensione As String = "png"
        Try
            estensione = CStr(immagine.FileExtension)
        Catch exEstensione As Exception
            log.ScriviLog("ScannerWia.SalvaImmagineWia (estensione): " & exEstensione.Message)
        End Try
        Dim grezzo As String = Path.Combine(cartella, "pagina-" & numero.ToString() & "-wia." & estensione)
        If File.Exists(grezzo) Then File.Delete(grezzo)
        immagine.SaveFile(grezzo)
        If String.Equals(estensione, "png", StringComparison.OrdinalIgnoreCase) Then Return grezzo
        ' Alcuni scanner danno sempre BMP: si converte in PNG, che occupa molto meno.
        Dim png As String = Path.Combine(cartella, "pagina-" & numero.ToString() & ".png")
        Using bmp As New Bitmap(grezzo)
            bmp.Save(png, ImageFormat.Png)
        End Using
        File.Delete(grezzo)
        Return png
    End Function

End Class

''' <summary>Un errore della scansione con il messaggio da leggere all'utente.</summary>
Public Class ErroreScansione
    Inherits Exception

    Public Sub New(messaggio As String)
        MyBase.New(messaggio)
    End Sub
End Class
