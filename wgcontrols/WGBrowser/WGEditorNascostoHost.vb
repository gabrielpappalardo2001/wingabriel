' ============================================================================================
' WGEditorNascostoHost - la scheda nascosta del browser che ospita l'editor online (Euro-Office) per il tempo reale
' ============================================================================================
'
' È quello che sta dietro a WGEditorNascosto (in wgcontrols): una pagina del motore del browser che non viene mai mostrata, con lo stesso
' profilo delle schede normali. Apre il documento con un editor vero, come farebbe una persona, ma la pagina che lo contiene è quella di
' WinGabriel (WGEditorMotore.js): il browser la serve da sé all'indirizzo del Document Server (così l'editor, che sta nella stessa origine,
' si raggiunge senza altri permessi) e fa lo stesso per il plugin di sistema (WGEditorPlugin.html) con cui si comanda l'editor.
' Niente passa dal server: le due pagine non esistono lì, il browser risponde da solo alle richieste di quegli indirizzi.
'
' Come in WGPagineNascoste: la pagina è una sola e resta aperta; non si distrugge mai la finestra che la ospita (chiudere il controller
' e distruggere subito la finestra faceva cadere il programma). Se il motore si ferma si rifà una pagina nuova, la vecchia resta messa da parte.
' Un editor alla volta; i comandi si eseguono uno alla volta.
' ============================================================================================
Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Reflection
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports Microsoft.Web.WebView2.Core
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq
Imports wgcontrols

Public NotInheritable Class WGEditorNascostoHost

    Private Shared ReadOnly log As New Logger()
    Private Const AttesaApertura As Integer = 90000
    Private Const AttesaComando As Integer = 60000
    Private Const GuidPlugin As String = "asc.{4F2E6B1C-7A3D-4E58-9C21-0D8B5A6E3F47}"

    Private Sub New()
    End Sub

    Private Class Pagina
        Public Ospite As Form
        Public Controller As CoreWebView2Controller
        Public Ambiente As CoreWebView2Environment
        Public Guasta As Boolean
        Public Radice As String = ""
        Public Host As String = ""
        Public Plugin As String = ""
    End Class

    Private Shared _pagina As Pagina
    ' Le pagine messe da parte: le loro finestre non si distruggono mai, nemmeno da garbage collector.
    Private Shared ReadOnly _messeDaParte As New List(Of Pagina)()
    Private Shared ReadOnly _turno As New SemaphoreSlim(1, 1)
    Private Shared _motore As String = Nothing
    Private Shared _pluginHtml As String = Nothing

    Private Shared Function SulThreadInterfaccia(Of T)(lavoro As Func(Of Task(Of T))) As Task(Of T)
        Dim contenitore As WGContenitore = WGContenitore.Istanza
        If contenitore IsNot Nothing AndAlso contenitore.InvokeRequired Then Return CType(contenitore.Invoke(lavoro), Task(Of T))
        Return lavoro()
    End Function

    Private Shared Function LeggiRisorsa(nome As String) As String
        Using s As Stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(nome)
            If s Is Nothing Then Return Nothing
            Using r As New StreamReader(s, Encoding.UTF8)
                Return r.ReadToEnd()
            End Using
        End Using
    End Function

    Private Shared Sub MettiDaParte(pagina As Pagina)
        Try
            If pagina Is Nothing Then Return
            pagina.Guasta = True
            Try
                If pagina.Controller IsNot Nothing Then WGPaginaWeb.ChiudiController(pagina.Controller)
            Catch ex As Exception
                log.ScriviLog("WGEditorNascostoHost.MettiDaParte: " & ex.Message)
            End Try
            pagina.Controller = Nothing
            SyncLock _messeDaParte
                _messeDaParte.Add(pagina)
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("WGEditorNascostoHost.MettiDaParte: " & ex.Message)
        End Try
    End Sub

    Private Shared Async Function CreaPaginaAsync(ambiente As CoreWebView2Environment) As Task(Of Pagina)
        Dim pagina As New Pagina() With {.Ambiente = ambiente}
        Try
            pagina.Ospite = New Form() With {.ShowInTaskbar = False, .FormBorderStyle = FormBorderStyle.None,
                                             .StartPosition = FormStartPosition.Manual, .Size = New Size(1280, 900)}
            Dim finestra As IntPtr = pagina.Ospite.Handle
            Dim opzioni As CoreWebView2ControllerOptions = WGMotoreBrowser.OpzioniController(ambiente, False)
            If opzioni IsNot Nothing Then
                pagina.Controller = Await ambiente.CreateCoreWebView2ControllerAsync(finestra, opzioni)
            Else
                pagina.Controller = Await ambiente.CreateCoreWebView2ControllerAsync(finestra)
            End If
            If pagina.Controller Is Nothing Then
                MettiDaParte(pagina)
                Return Nothing
            End If
            pagina.Controller.Bounds = New Rectangle(0, 0, 1280, 900)
            ' Per il motore la pagina deve risultare visibile (la finestra che la ospita non si mostra mai): in una pagina nascosta il browser rallenta
            ' i timer e ferma l'aggiornamento, e l'editor riceverebbe con ritardo le modifiche degli altri e applicherebbe lentamente le nostre.
            pagina.Controller.IsVisible = True
            Dim core As CoreWebView2 = pagina.Controller.CoreWebView2
            core.IsMuted = True
            core.Settings.AreDevToolsEnabled = False
            core.Settings.AreDefaultContextMenusEnabled = False
            core.Settings.AreDefaultScriptDialogsEnabled = False
            AddHandler core.NewWindowRequested, Sub(s As Object, e As CoreWebView2NewWindowRequestedEventArgs) e.Handled = True
            AddHandler core.DownloadStarting, Sub(s As Object, e As CoreWebView2DownloadStartingEventArgs) e.Cancel = True
            AddHandler core.PermissionRequested, Sub(s As Object, e As CoreWebView2PermissionRequestedEventArgs) e.State = CoreWebView2PermissionState.Deny
            AddHandler core.ProcessFailed, Sub(s As Object, e As CoreWebView2ProcessFailedEventArgs)
                                               pagina.Guasta = True
                                               log.ScriviLog("WGEditorNascostoHost: processo del browser fermato (" & e.ProcessFailedKind.ToString() & ", " & e.Reason.ToString() & ")")
                                           End Sub
            Try
                Await core.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled", "{""enabled"":true}")
            Catch ex As Exception
                log.ScriviLog("WGEditorNascostoHost.CreaPaginaAsync (focus): " & ex.Message)
            End Try
            ' Il server accende di serie il supporto per i lettori di schermo dell'editor (accessibilita.js nel proxy): in questa pagina, che nessuno
            ' legge, farebbe solo lavorare di più l'editor a ogni modifica. Si spegne solo qui, senza toccare quello che il browser ha salvato.
            Try
                Await core.AddScriptToExecuteOnDocumentCreatedAsync("(function(){try{var g=Storage.prototype.getItem;Storage.prototype.getItem=function(k){if(k==='app-settings-screen-reader'||/show-alt-hints$/.test(String(k)))return 'false';return g.call(this,k);};}catch(e){}})();")
            Catch ex As Exception
                log.ScriviLog("WGEditorNascostoHost.CreaPaginaAsync (accessibilità): " & ex.Message)
            End Try
            AddHandler core.WebResourceRequested, Sub(s As Object, e As CoreWebView2WebResourceRequestedEventArgs) Risponde(pagina, e)
            Return pagina
        Catch ex As Exception
            log.ScriviLog("WGEditorNascostoHost.CreaPaginaAsync: " & ex.Message)
            MettiDaParte(pagina)
            Return Nothing
        End Try
    End Function

    ' Le due pagine di WinGabriel (quella che ospita l'editor e il plugin) e il file di configurazione del plugin si servono qui,
    ' senza che le richieste escano dal browser.
    Private Shared Sub Risponde(pagina As Pagina, e As CoreWebView2WebResourceRequestedEventArgs)
        Try
            If pagina.Radice = "" Then Return
            Dim uri As String = e.Request.Uri
            Dim senzaQuery As String = uri
            Dim q As Integer = senzaQuery.IndexOf("?"c)
            If q >= 0 Then senzaQuery = senzaQuery.Substring(0, q)
            Dim contenuto As String = Nothing
            Dim tipo As String = "text/html; charset=utf-8"
            If senzaQuery = pagina.Radice & "wg-host.html" Then
                contenuto = pagina.Host
            ElseIf senzaQuery = pagina.Radice & "wg-plugin/index.html" Then
                contenuto = pagina.Plugin
            ElseIf senzaQuery = pagina.Radice & "wg-plugin/config.json" Then
                contenuto = ConfigurazionePlugin()
                tipo = "application/json; charset=utf-8"
            End If
            If contenuto Is Nothing Then Return
            Dim dati As Byte() = Encoding.UTF8.GetBytes(contenuto)
            e.Response = pagina.Controller.CoreWebView2.Environment.CreateWebResourceResponse(New MemoryStream(dati), 200, "OK", "Content-Type: " & tipo & vbCrLf & "Cache-Control: no-store")
        Catch ex As Exception
            log.ScriviLog("WGEditorNascostoHost.Risponde: " & ex.Message)
        End Try
    End Sub

    Private Shared Function ConfigurazionePlugin() As String
        Dim variazione As New JObject()
        variazione("description") = "WinGabriel"
        variazione("url") = "index.html"
        variazione("icons") = New JArray()
        variazione("isViewer") = False
        variazione("EditorsSupport") = New JArray("word")
        variazione("isVisual") = False
        variazione("isModal") = False
        variazione("isInsideMode") = False
        variazione("isSystem") = True
        variazione("initDataType") = "none"
        variazione("initData") = ""
        variazione("buttons") = New JArray()
        variazione("events") = New JArray()
        Dim o As New JObject()
        o("name") = "WinGabriel"
        o("guid") = GuidPlugin
        o("version") = "1.0.0"
        o("variations") = New JArray(variazione)
        Return o.ToString(Formatting.None)
    End Function

    ' Un uso alla volta, con la pagina rifatta se il motore è cambiato o si è fermato.
    Private Shared Async Function UsaPaginaAsync(Of T)(lavoro As Func(Of Pagina, Task(Of T))) As Task(Of T)
        Await _turno.WaitAsync()
        Try
            Dim ambiente As CoreWebView2Environment = Await WGMotoreBrowser.AssicuraAmbienteAsync()
            If ambiente Is Nothing Then Return Nothing
            If _pagina IsNot Nothing AndAlso (_pagina.Guasta OrElse Not ReferenceEquals(_pagina.Ambiente, ambiente)) Then
                MettiDaParte(_pagina)
                _pagina = Nothing
            End If
            If _pagina Is Nothing Then _pagina = Await CreaPaginaAsync(ambiente)
            If _pagina Is Nothing Then Return Nothing
            Dim inUso As Pagina = _pagina
            Try
                Return Await lavoro(inUso)
            Catch ex As Exception
                log.ScriviLog("WGEditorNascostoHost.UsaPaginaAsync: " & ex.Message)
                MettiDaParte(inUso)
                If ReferenceEquals(_pagina, inUso) Then _pagina = Nothing
                Return Nothing
            End Try
        Finally
            _turno.Release()
        End Try
    End Function

    ''' <summary>
    ''' Apre il documento con la configurazione dell'editor (quella di Nextcloud) e aspetta che l'editor sia pronto e il plugin risponda.
    ''' Restituisce "" se va tutto bene, altrimenti il motivo.
    ''' </summary>
    Public Shared Function ApriAsync(configurazione As String) As Task(Of String)
        Return SulThreadInterfaccia(Function() ApriSulThreadAsync(configurazione))
    End Function

    Private Shared Async Function ApriSulThreadAsync(configurazione As String) As Task(Of String)
        Dim motivo As String = "l'editor nascosto non è partito."
        Dim esito As String = Await UsaPaginaAsync(Of String)(Function(pagina As Pagina) ApriNellaPaginaAsync(pagina, configurazione))
        If esito Is Nothing Then Return motivo
        Return esito
    End Function

    Private Shared Async Function ApriNellaPaginaAsync(pagina As Pagina, configurazione As String) As Task(Of String)
        Dim core As CoreWebView2 = pagina.Controller.CoreWebView2
        If _motore Is Nothing Then _motore = LeggiRisorsa("WGBrowser.WGEditorMotore.js")
        If _pluginHtml Is Nothing Then _pluginHtml = LeggiRisorsa("WGBrowser.WGEditorPlugin.html")
        If _motore Is Nothing OrElse _pluginHtml Is Nothing Then Return "mancano i file dell'editor nascosto."
        Dim cfg As JObject = JObject.Parse(configurazione)
        Dim radice As String = CStr(cfg("documentServerUrl"))
        If String.IsNullOrEmpty(radice) Then Return "indirizzo dell'editor online mancante."
        If Not radice.EndsWith("/") Then radice &= "/"
        Dim configEditor As New JObject()
        For Each p As JProperty In cfg.Properties()
            If p.Name <> "documentServerUrl" Then configEditor(p.Name) = p.Value
        Next
        Dim json As String = configEditor.ToString(Formatting.None).Replace("</", "<\/")
        pagina.Radice = radice
        pagina.Plugin = _pluginHtml
        pagina.Host = "<!doctype html><html><head><meta charset=""utf-8""><style>html,body,#wged{height:100%;margin:0}</style></head><body><div id=""wged""></div>" &
                      "<script src=""" & radice & "web-apps/apps/api/documents/api.js""></script>" &
                      "<script>" & _motore.Replace("</", "<\/") & "</script>" &
                      "<script>window.wg.avvia(" & json & "," & JsonConvert.ToString(radice) & ");</script></body></html>"
        Try
            core.RemoveWebResourceRequestedFilter(radice & "wg-*", CoreWebView2WebResourceContext.All)
        Catch
        End Try
        core.AddWebResourceRequestedFilter(radice & "wg-*", CoreWebView2WebResourceContext.All)

        Dim caricata As New TaskCompletionSource(Of Boolean)(TaskCreationOptions.RunContinuationsAsynchronously)
        Dim alCaricamento As EventHandler(Of CoreWebView2NavigationCompletedEventArgs) = Sub(s As Object, e As CoreWebView2NavigationCompletedEventArgs) caricata.TrySetResult(e.IsSuccess)
        AddHandler core.NavigationCompleted, alCaricamento
        Try
            core.Navigate(radice & "wg-host.html")
            Dim primo As Task = Await Task.WhenAny(caricata.Task, Task.Delay(30000))
            If primo IsNot caricata.Task OrElse Not caricata.Task.Result Then Return "la pagina dell'editor non si è caricata."
        Finally
            RemoveHandler core.NavigationCompleted, alCaricamento
        End Try

        ' L'editor ci mette un po' ad aprire il documento: si aspetta che sia pronto e che il plugin risponda alla prova di funzionamento.
        Dim scadenza As DateTime = DateTime.UtcNow.AddMilliseconds(AttesaApertura)
        While DateTime.UtcNow < scadenza
            Dim stato As String = Await ValutaAsync(core, "window.wg ? window.wg.stato() : ''")
            If Not String.IsNullOrEmpty(stato) Then
                Dim o As JObject = Nothing
                Try
                    o = JObject.Parse(stato)
                Catch
                End Try
                If o IsNot Nothing Then
                    If CStr(o("errore")) <> "" Then Return "l'editor online ha dato errore: " & CStr(o("errore"))
                    If CBool(o("pronto")) AndAlso CBool(o("plugin")) Then
                        Dim prova As String = Await ValutaAsync(core, "window.wg.prova()")
                        If prova = "ok" Then Return ""
                        Return "l'editor online non risponde ai comandi (" & If(prova, "nessuna risposta") & ")."
                    End If
                End If
            End If
            Await Task.Delay(500)
        End While
        Return "l'editor online non si è aperto in tempo."
    End Function

    ' Valuta un'espressione sulla pagina (anche una promessa) e ne restituisce il risultato come testo; Nothing se c'è un errore.
    Private Shared Async Function ValutaAsync(core As CoreWebView2, espressione As String) As Task(Of String)
        Dim parametri As New JObject()
        parametri("expression") = espressione
        parametri("awaitPromise") = True
        parametri("returnByValue") = True
        Dim valutazione As Task(Of String) = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", parametri.ToString(Formatting.None))
        Dim primo As Task = Await Task.WhenAny(valutazione, Task.Delay(AttesaComando))
        If primo IsNot valutazione Then
            log.ScriviLog("WGEditorNascostoHost.ValutaAsync: nessuna risposta in tempo")
            Return Nothing
        End If
        Dim risposta As JObject = JObject.Parse(Await valutazione)
        If risposta("exceptionDetails") IsNot Nothing Then
            log.ScriviLog("WGEditorNascostoHost.ValutaAsync: errore dello script, " & risposta("exceptionDetails").ToString(Formatting.None))
            Return Nothing
        End If
        Dim valore As JToken = risposta.SelectToken("result.value")
        If valore Is Nothing Then log.ScriviLog("WGEditorNascostoHost.ValutaAsync: risultato senza valore, " & risposta.ToString(Formatting.None).Substring(0, Math.Min(300, risposta.ToString(Formatting.None).Length)))
        Return If(valore Is Nothing, Nothing, valore.ToString())
    End Function

    ''' <summary>Esegue un'espressione JavaScript sulla pagina che ospita l'editor (anche una promessa) e ne dà il risultato come testo.</summary>
    Public Shared Function EseguiAsync(script As String) As Task(Of String)
        Return SulThreadInterfaccia(Function() EseguiSulThreadAsync(script))
    End Function

    Private Shared Async Function EseguiSulThreadAsync(script As String) As Task(Of String)
        Await _turno.WaitAsync()
        Try
            Dim pagina As Pagina = _pagina
            If pagina Is Nothing OrElse pagina.Guasta OrElse pagina.Controller Is Nothing OrElse pagina.Radice = "" Then
                log.ScriviLog("WGEditorNascostoHost.EseguiSulThreadAsync: pagina non disponibile (" & If(pagina Is Nothing, "assente", If(pagina.Guasta, "guasta", If(pagina.Controller Is Nothing, "senza controller", "chiusa"))) & ")")
                Return Nothing
            End If
            Try
                Return Await ValutaAsync(pagina.Controller.CoreWebView2, script)
            Catch ex As Exception
                log.ScriviLog("WGEditorNascostoHost.EseguiSulThreadAsync: " & ex.Message)
                pagina.Guasta = True
                Return Nothing
            End Try
        Finally
            _turno.Release()
        End Try
    End Function

    ''' <summary>Lascia il documento: la pagina torna vuota (e l'editor si scollega) ma resta aperta per la prossima volta.</summary>
    Public Shared Function ChiudiAsync() As Task
        Return SulThreadInterfaccia(Function() ChiudiSulThreadAsync())
    End Function

    Private Shared Async Function ChiudiSulThreadAsync() As Task(Of Boolean)
        Await _turno.WaitAsync()
        Try
            Dim pagina As Pagina = _pagina
            If pagina Is Nothing OrElse pagina.Controller Is Nothing Then Return True
            Try
                Dim core As CoreWebView2 = pagina.Controller.CoreWebView2
                Dim vuota As New TaskCompletionSource(Of Boolean)(TaskCreationOptions.RunContinuationsAsynchronously)
                Dim alCaricamento As EventHandler(Of CoreWebView2NavigationCompletedEventArgs) = Sub(s As Object, e As CoreWebView2NavigationCompletedEventArgs) vuota.TrySetResult(True)
                AddHandler core.NavigationCompleted, alCaricamento
                Try
                    pagina.Radice = ""
                    core.Navigate("about:blank")
                    Dim dopo As Task = Await Task.WhenAny(vuota.Task, Task.Delay(5000))
                Finally
                    RemoveHandler core.NavigationCompleted, alCaricamento
                End Try
            Catch ex As Exception
                log.ScriviLog("WGEditorNascostoHost.ChiudiSulThreadAsync: " & ex.Message)
            End Try
            Return True
        Finally
            _turno.Release()
        End Try
    End Function

End Class
