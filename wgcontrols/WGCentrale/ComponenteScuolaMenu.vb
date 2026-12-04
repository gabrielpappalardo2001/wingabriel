Imports System
Imports System.IO
Imports System.Threading.Tasks
Imports wgcontrols

''' <summary>
''' Impostazioni, WinGabriel Scuola: scarica il componente della scuola (materie, diario e ripasso) dal suo rilascio firmato, che ha un canale
''' suo, diverso da quello di WinGabriel. Una volta installato, nel menu principale compare la voce Scuola.
''' </summary>
Friend NotInheritable Class ComponenteScuolaMenu

    ' Il prodotto del rilascio firmato: ha il suo puntatore e il suo manifest, separati da quelli di WinGabriel.
    Private Const Prodotto As String = "wgscuola"

    Private Shared ReadOnly log As New Logger()

    Private Sub New()
    End Sub

    Friend Shared Sub Mostra()
        Try
            Dim m As New WGMenu()
            If ComponenteScuola.Installato Then
                m.aggiungi("Apri WinGabriel Scuola", Sub()
                                                         m.chiudi()
                                                         ApriScuola()
                                                     End Sub)
                m.aggiungi("Aggiorna WinGabriel Scuola", Sub()
                                                             m.chiudi()
                                                             Scarica(True)
                                                         End Sub)
                m.aggiungi("Rimuovi WinGabriel Scuola", Sub()
                                                            m.chiudi()
                                                            Rimuovi()
                                                        End Sub)
            Else
                m.aggiungi("Scarica WinGabriel Scuola", Sub()
                                                            m.chiudi()
                                                            Scarica(False)
                                                        End Sub)
            End If
            m.avvia("WinGabriel Scuola")
        Catch ex As Exception
            log.ScriviLog("ComponenteScuolaMenu.Mostra: " & ex.ToString())
        End Try
    End Sub

    ''' <summary>Il menu delle funzioni della scuola, agganciato ai controlli di WinGabriel come ogni altro menu.</summary>
    Friend Shared Sub ApriScuola()
        Try
            If Not ComponenteScuola.Installato Then
                ConfigurazioneGuidata.Messaggio("WinGabriel Scuola non è installato. Si scarica da Impostazioni, WinGabriel Scuola.")
                Return
            End If
            Dim m As New WGMenu()
            m.aggiungi("Materie", Sub() Esegui("Materie"))
            m.aggiungi("Diario", Sub() Esegui("Diario"))
            m.aggiungi("Calcolatrice", Sub()
                                           Dim c As New MenuCalcolatrice()
                                           c.Avvia()
                                       End Sub)
            m.aggiungi("Matematica", Sub()
                                         Dim x As New MenuMatematica()
                                         x.Avvia()
                                     End Sub)
            If WGAi.AlmenoUnProviderConfigurato() Then m.aggiungi("Ripasso", Sub() Esegui("Ripasso"))
            m.avvia("Scuola")
        Catch ex As Exception
            log.ScriviLog("ComponenteScuolaMenu.ApriScuola: " & ex.ToString())
        End Try
    End Sub

    Private Shared Sub SuInterfaccia(azione As Action)
        Try
            Dim c As WGContenitore = WGContenitore.Istanza
            If c IsNot Nothing AndAlso Not c.IsDisposed AndAlso c.IsHandleCreated Then
                c.BeginInvoke(azione)
            Else
                azione()
            End If
        Catch ex As Exception
            log.ScriviLog("ComponenteScuolaMenu.SuInterfaccia: " & ex.Message)
        End Try
    End Sub

    Private Shared Sub Esegui(nome As String)
        If Not ComponenteScuola.Esegui(nome) Then ConfigurazioneGuidata.Messaggio("WinGabriel Scuola non risponde.")
    End Sub

    Private Shared Sub Scarica(aggiornamento As Boolean)
        Try
            Dim attesa As New WGProcessoInCorso()
            attesa.Avvia(If(aggiornamento, "Aggiorno WinGabriel Scuola, attendere", "Scarico WinGabriel Scuola, attendere"), False)
            Task.Run(Function() ScaricaDalRilascio()).ContinueWith(Sub(t As Task(Of String))
                                                                       Dim esito As String = If(t.IsFaulted, "Non è stato possibile scaricare WinGabriel Scuola.", t.Result)
                                                                       SuInterfaccia(Sub()
                                                                                                          Try
                                                                                                              attesa.Fine()
                                                                                                          Catch
                                                                                                          End Try
                                                                                                          ConfigurazioneGuidata.Messaggio(If(esito = "", If(aggiornamento, "WinGabriel Scuola è aggiornato.", "WinGabriel Scuola è installato. Ora nel menu principale c'è la voce Scuola."), esito))
                                                                                                      End Sub)
                                                                   End Sub)
        Catch ex As Exception
            log.ScriviLog("ComponenteScuolaMenu.Scarica: " & ex.ToString())
        End Try
    End Sub

    Private Shared Function ScaricaDalRilascio() As String
        Return InstallazioneProdotto.Scarica(Prodotto, ComponenteScuola.Cartella(), "WinGabriel Scuola")
    End Function

    Private Shared Sub Rimuovi()
        Try
            WGDomanda.Chiedi("Rimuovere WinGabriel Scuola? Le materie, i documenti e le scadenze restano dove sono.",
                             Sub()
                                 Try
                                     Directory.Delete(ComponenteScuola.Cartella(), True)
                                     ConfigurazioneGuidata.Messaggio("WinGabriel Scuola è rimosso. ")
                                 Catch ex As Exception
                                     log.ScriviLog("ComponenteScuolaMenu.Rimuovi: " & ex.ToString())
                                     ConfigurazioneGuidata.Messaggio("Non è stato possibile rimuovere WinGabriel Scuola adesso: il file è in uso. Chiudi WinGabriel e riprova.")
                                 End Try
                             End Sub, Nothing)
        Catch ex As Exception
            log.ScriviLog("ComponenteScuolaMenu.Rimuovi (domanda): " & ex.ToString())
        End Try
    End Sub

End Class
