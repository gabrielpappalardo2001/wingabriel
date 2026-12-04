Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Reflection
Imports System.Threading.Tasks

''' <summary>
''' I componenti che non fanno parte del programma di base e si scaricano a parte (YouTube, posta, browser): ognuno è un prodotto del
''' rilascio firmato, con il suo puntatore e il suo manifest, e si installa in una cartella sua accanto al programma. Quando c'è, il
''' programma lo carica per nome e lo aggancia ai suoi controlli come ogni altro menu. Lo usano WinGabriel e WinGabriel Scuola.
''' </summary>
Public NotInheritable Class ComponentiOpzionali

    Public NotInheritable Class Componente
        ''' <summary>Il nome che si sente nei menu.</summary>
        Public Nome As String
        ''' <summary>Il prodotto del rilascio firmato (cartella sul sito, puntatore e manifest).</summary>
        Public Prodotto As String
        ''' <summary>La libreria principale del componente.</summary>
        Public Libreria As String
        ''' <summary>Il tipo, con i suoi namespace, che ha il metodo statico Apri da chiamare.</summary>
        Public Tipo As String
    End Class

    Private Shared ReadOnly log As New Logger()
    Private Shared ReadOnly _caricati As New Dictionary(Of String, Type)(StringComparer.OrdinalIgnoreCase)

    Private Sub New()
    End Sub

    ''' <summary>I componenti che esistono.</summary>
    Public Shared ReadOnly Property Elenco As List(Of Componente)
        Get
            Dim l As New List(Of Componente)()
            l.Add(New Componente With {.Nome = "YouTube", .Prodotto = "wgyoutube", .Libreria = "WGYoutube.dll", .Tipo = "WGYoutube.IngressoComponente"})
            l.Add(New Componente With {.Nome = "Posta", .Prodotto = "wgmail", .Libreria = "WGMail.dll", .Tipo = "WGMail.IngressoComponente"})
            l.Add(New Componente With {.Nome = "Browser", .Prodotto = "wgbrowser", .Libreria = "WGBrowser.dll", .Tipo = "WGBrowser.IngressoComponente"})
            l.Add(New Componente With {.Nome = "Giochi", .Prodotto = "wggiochi", .Libreria = "WGGiochi.dll", .Tipo = "WGGiochi.IngressoComponente"})
            l.Add(New Componente With {.Nome = "Chat", .Prodotto = "wgchat", .Libreria = "WGChat.dll", .Tipo = "WGChat.IngressoComponente"})
            l.Add(New Componente With {.Nome = "Radio e WebTV", .Prodotto = "wgradiotv", .Libreria = "WGRadioTv.dll", .Tipo = "WGRadioTv.IngressoComponente"})
            l.Add(New Componente With {.Nome = "Nel Quotidiano", .Prodotto = "wgnelquotidiano", .Libreria = "WGNelQuotidiano.dll", .Tipo = "WGNelQuotidiano.IngressoComponente"})
            l.Add(New Componente With {.Nome = "Salute", .Prodotto = "wgsalute", .Libreria = "WGSalute.dll", .Tipo = "WGSalute.IngressoComponente"})
            l.Add(New Componente With {.Nome = "Telefono", .Prodotto = "wgconnessioni", .Libreria = "WGConnessioni.dll", .Tipo = "WGConnessioni.IngressoComponente"})
            l.Add(New Componente With {.Nome = "Media player", .Prodotto = "wgmediaplayer", .Libreria = "WGMediaPlayer.dll", .Tipo = "WGMediaPlayer.IngressoComponente"})
            Return l
        End Get
    End Property

    Public Shared Function Cartella(c As Componente) As String
        Return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Componenti", c.Prodotto)
    End Function

    Public Shared Function Installato(c As Componente) As Boolean
        Try
            Return File.Exists(Path.Combine(Cartella(c), c.Libreria))
        Catch
            Return False
        End Try
    End Function

    ''' <summary>Chiama il metodo statico Apri del componente. Falso se non c'è o non risponde.</summary>
    Public Shared Function Apri(c As Componente) As Boolean
        Try
            If Not Installato(c) Then Return False
            Dim t As Type = Nothing
            If Not _caricati.TryGetValue(c.Prodotto, t) Then
                AddHandler AppDomain.CurrentDomain.AssemblyResolve, AddressOf CercaNellaCartella
                Dim a As Assembly = Assembly.LoadFrom(Path.Combine(Cartella(c), c.Libreria))
                t = a.GetType(c.Tipo, False)
                _caricati(c.Prodotto) = t
            End If
            If t Is Nothing Then Return False
            Dim m As MethodInfo = t.GetMethod("Apri", BindingFlags.Public Or BindingFlags.Static)
            If m Is Nothing Then Return False
            m.Invoke(Nothing, Nothing)
            Return True
        Catch ex As Exception
            log.ScriviLog("ComponentiOpzionali.Apri " & c.Nome & ": " & ex.ToString())
            Return False
        End Try
    End Function

    ' Le librerie che servono a un componente le si cerca prima nella sua cartella.
    Private Shared Function CercaNellaCartella(sender As Object, e As ResolveEventArgs) As Assembly
        Try
            Dim nome As String = New AssemblyName(e.Name).Name & ".dll"
            For Each c As Componente In Elenco
                Dim p As String = Path.Combine(Cartella(c), nome)
                If File.Exists(p) Then Return Assembly.LoadFrom(p)
            Next
        Catch
        End Try
        Return Nothing
    End Function

    ''' <summary>Il menu dei componenti: per ognuno si scarica, si aggiorna, si apre o si toglie.</summary>
    Public Shared Sub MostraMenu()
        Try
            Dim m As New WGMenu()
            For Each c As Componente In Elenco
                Dim comp As Componente = c
                m.aggiungi(comp.Nome & If(Installato(comp), ", installato", ", da scaricare"), Sub() MenuComponente(comp))
            Next
            m.avvia("Componenti")
        Catch ex As Exception
            log.ScriviLog("ComponentiOpzionali.MostraMenu: " & ex.ToString())
        End Try
    End Sub

    Private Shared Sub MenuComponente(c As Componente)
        Try
            Dim m As New WGMenu()
            If Installato(c) Then
                m.aggiungi("Apri " & c.Nome, Sub()
                                                 m.chiudi()
                                                 If Not Apri(c) Then Messaggio(c.Nome & " non risponde.")
                                             End Sub)
                m.aggiungi("Aggiorna " & c.Nome, Sub()
                                                     m.chiudi()
                                                     Scarica(c, True)
                                                 End Sub)
                m.aggiungi("Rimuovi " & c.Nome, Sub()
                                                    m.chiudi()
                                                    Rimuovi(c)
                                                End Sub)
            Else
                m.aggiungi("Scarica " & c.Nome, Sub()
                                                    m.chiudi()
                                                    Scarica(c, False)
                                                End Sub)
            End If
            m.avvia(c.Nome)
        Catch ex As Exception
            log.ScriviLog("ComponentiOpzionali.MenuComponente: " & ex.ToString())
        End Try
    End Sub

    Private Shared Sub Messaggio(testo As String)
        Dim m As New WGMessaggi()
        m.Messaggio(testo)
        m.ShowDialog()
    End Sub

    Private Shared Sub SuInterfaccia(azione As Action)
        Try
            Dim k As WGContenitore = WGContenitore.Istanza
            If k IsNot Nothing AndAlso Not k.IsDisposed AndAlso k.IsHandleCreated Then
                k.BeginInvoke(azione)
            Else
                azione()
            End If
        Catch ex As Exception
            log.ScriviLog("ComponentiOpzionali.SuInterfaccia: " & ex.Message)
        End Try
    End Sub

    Private Shared Sub Scarica(c As Componente, aggiornamento As Boolean)
        Try
            Dim attesa As New WGProcessoInCorso()
            attesa.Avvia(If(aggiornamento, "Aggiorno ", "Scarico ") & c.Nome & ", attendere", False)
            Dim cartella As String = ComponentiOpzionali.Cartella(c)
            Task.Run(Function() InstallazioneProdotto.Scarica(c.Prodotto, cartella, c.Nome)).ContinueWith(
                Sub(t As Task(Of String))
                    Dim esito As String = If(t.IsFaulted, "Non è stato possibile scaricare " & c.Nome & ".", t.Result)
                    SuInterfaccia(Sub()
                                      Try
                                          attesa.Fine()
                                      Catch
                                      End Try
                                      Messaggio(If(esito = "", If(aggiornamento, c.Nome & " è aggiornato. Le novità si usano dal prossimo avvio.", c.Nome & " è installato."), esito))
                                  End Sub)
                End Sub)
        Catch ex As Exception
            log.ScriviLog("ComponentiOpzionali.Scarica: " & ex.ToString())
        End Try
    End Sub

    Private Shared Sub Rimuovi(c As Componente)
        Try
            WGDomanda.Chiedi("Rimuovere " & c.Nome & "?",
                             Sub()
                                 Try
                                     Directory.Delete(Cartella(c), True)
                                     Messaggio(c.Nome & " è rimosso.")
                                 Catch ex As Exception
                                     log.ScriviLog("ComponentiOpzionali.Rimuovi: " & ex.ToString())
                                     Messaggio("Non è stato possibile rimuovere " & c.Nome & " adesso: è in uso. Chiudi il programma e riprova.")
                                 End Try
                             End Sub, Nothing)
        Catch ex As Exception
            log.ScriviLog("ComponentiOpzionali.Rimuovi (domanda): " & ex.ToString())
        End Try
    End Sub

End Class
