Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports System.Windows.Forms
Imports wgcontrols

' Altre funzioni della gestione file di Nextcloud: ricerca, preferiti, versioni dei file, notifiche, attività e informazioni sull'account.
Partial Public Class MenuNextcloud

    Private Const IdPreferiti As String = "R:preferiti"
    Private Const IdNotifiche As String = "R:notifiche"
    Private Const IdAttivita As String = "R:attivita"

    Private ReadOnly _notifiche As New Dictionary(Of String, WGNextcloudDav.NotificaNc)
    Private ReadOnly _attivita As New Dictionary(Of String, WGNextcloudDav.AttivitaNc)
    Private _etichettaPreferito As String = "Aggiungi ai preferiti"

    ' ---------- Risultati: ricerca e preferiti ----------

    Private Shared Function CartellaSuperiore(percorso As String) As String
        Dim i As Integer = percorso.TrimEnd("/"c).LastIndexOf("/"c)
        Return If(i < 0, "", percorso.Substring(0, i))
    End Function

    Private Async Sub CaricaRisultati(chiave As String, Optional idDaEvidenziare As String = "", Optional ingresso As Boolean = False)
        Try
            Dim preferiti As Boolean = (chiave = "preferiti")
            InizioAttesa(If(preferiti, "Lettura dei preferiti in corso...", "Ricerca in corso..."))
            Dim elenco As List(Of WGNextcloudDav.ElementoNc) = If(preferiti, Await _dav.PreferitiAsync(CancellationToken.None), Await _dav.CercaAsync(chiave.Substring(6), CancellationToken.None))
            FineAttesa()
            If elenco Is Nothing Then
                NienteDaMostrare("Nextcloud non ha risposto: " & If(preferiti, "i preferiti non si possono leggere.", "la ricerca non è riuscita."), ingresso, False)
                Return
            End If
            If elenco.Count = 0 Then
                NienteDaMostrare(If(preferiti, "Non ci sono preferiti.", "Nessun risultato per """ & chiave.Substring(6) & """."), ingresso, True)
                Return
            End If
            _vista = Vista.Risultati
            _cartella = chiave
            _elementi.Clear()
            Prepara(If(preferiti, "Nextcloud, Preferiti", "Nextcloud, Risultati per """ & chiave.Substring(6) & """"))
            _lista.multiselezioneConsentita = True
            For Each el As WGNextcloudDav.ElementoNc In elenco.OrderByDescending(Function(x) x.EraCartella).ThenBy(Function(x) x.Nome, StringComparer.CurrentCultureIgnoreCase)
                Dim id As String = If(el.EraCartella, "d:", "f:") & el.Percorso
                _elementi(id) = el
                Dim dove As String = CartellaSuperiore(el.Percorso)
                _lista.aggiungiElemento(el.Nome & If(el.EraCartella, ", cartella", ", " & Dimensione(el.Dimensione)) & ", in " & If(dove = "", "I miei file", dove), id)
            Next
            _etichettaCondividi = "Condividi"
            _etichettaPreferito = "Aggiungi ai preferiti"
            _lista.aggiungiOpzione("Vai alla cartella", Sub(s As Object, e As EventArgs) VaiAllaCartella())
            _lista.aggiungiOpzione("Condividi", Sub(s As Object, e As EventArgs) Condividi())
            _lista.aggiungiOpzione("Aggiungi ai preferiti", Sub(s As Object, e As EventArgs) PreferitoAttivaDisattiva())
            _lista.aggiungiOpzione("Versioni", Sub(s As Object, e As EventArgs) Versioni())
            _lista.aggiungiOpzione("Proprietà", Sub(s As Object, e As EventArgs) Proprieta())
            _lista.aggiungiOpzione("Aggiorna", Sub(s As Object, e As EventArgs) CaricaRisultati(_cartella, ""))
            _lista.avvia()
            If idDaEvidenziare <> "" Then
                Try
                    _lista.posiziona(idDaEvidenziare)
                Catch
                End Try
            End If
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuNextcloud.CaricaRisultati: " & ex.Message)
        End Try
    End Sub

    Private Sub Cerca()
        Try
            AiutoRevisione.ChiediTesto("Cosa cercare nei file di Nextcloud (il nome, o una parte)", "", Sub(testo As String)
                                                                                                             Try
                                                                                                                 If String.IsNullOrWhiteSpace(testo) Then Return
                                                                                                                 Memorizza()
                                                                                                                 CaricaRisultati("cerca:" & testo.Trim(), "", True)
                                                                                                             Catch exCerca As Exception
                                                                                                                 _log.ScriviLog("MenuNextcloud.Cerca: " & exCerca.Message)
                                                                                                             End Try
                                                                                                         End Sub)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.Cerca: " & ex.Message)
        End Try
    End Sub

    Private Sub VaiAllaCartella()
        Try
            Dim scelti As List(Of WGNextcloudDav.ElementoNc) = ElementiScelti()
            If scelti.Count <> 1 Then
                Messaggio("Si sceglie un elemento solo.")
                Return
            End If
            Dim el As WGNextcloudDav.ElementoNc = scelti(0)
            Memorizza()
            CaricaCartella(CartellaSuperiore(el.Percorso), If(el.EraCartella, "d:", "f:") & el.Percorso, True)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.VaiAllaCartella: " & ex.Message)
        End Try
    End Sub

    ' ---------- Preferiti ----------

    ' La voce dice se aggiungere ai preferiti o togliere: cambia da sola spostandosi sugli elementi.
    Private Sub AggiornaVocePreferito(el As WGNextcloudDav.ElementoNc)
        Try
            Dim voluta As String = If(el.Preferito, "Togli dai preferiti", "Aggiungi ai preferiti")
            If voluta = _etichettaPreferito Then Return
            _lista.sostituisciOpzione(_etichettaPreferito, voluta, Sub(s As Object, ev As EventArgs) PreferitoAttivaDisattiva())
            _etichettaPreferito = voluta
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.AggiornaVocePreferito: " & ex.Message)
        End Try
    End Sub

    Private Async Sub PreferitoAttivaDisattiva()
        Try
            Dim scelti As List(Of WGNextcloudDav.ElementoNc) = ElementiScelti()
            If scelti.Count = 0 Then
                Messaggio("Prima si scelgono uno o più elementi.")
                Return
            End If
            Dim nuovo As Boolean = Not scelti(0).Preferito
            InizioAttesa("Un attimo...")
            Dim errori As Integer = 0
            For Each el As WGNextcloudDav.ElementoNc In scelti
                Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.ImpostaPreferitoAsync(el.Percorso, nuovo, CancellationToken.None)
                If esito.Riuscito Then el.Preferito = nuovo Else errori += 1
            Next
            FineAttesa()
            AggiornaVocePreferito(scelti(0))
            Messaggio(If(errori = 0, If(scelti.Count = 1, scelti(0).Nome, scelti.Count.ToString() & " elementi") & If(nuovo, " è tra i preferiti.", " non è più tra i preferiti."), errori.ToString() & " elementi non si sono potuti cambiare."))
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuNextcloud.PreferitoAttivaDisattiva: " & ex.Message)
        End Try
    End Sub

    ' ---------- Versioni ----------

    Private Async Sub Versioni()
        Try
            Dim scelti As List(Of WGNextcloudDav.ElementoNc) = ElementiScelti()
            If scelti.Count <> 1 OrElse scelti(0).EraCartella OrElse scelti(0).IdFile <= 0 Then
                Messaggio("Le versioni ci sono per un file alla volta: se ne sceglie uno solo.")
                Return
            End If
            Dim el As WGNextcloudDav.ElementoNc = scelti(0)
            InizioAttesa("Lettura delle versioni in corso...")
            Dim elenco As List(Of WGNextcloudDav.VersioneNc) = Await _dav.VersioniAsync(el.IdFile, CancellationToken.None)
            FineAttesa()
            If elenco Is Nothing Then
                Messaggio("Nextcloud non ha risposto: le versioni non si possono leggere.")
                Return
            End If
            If elenco.Count = 0 Then
                Messaggio("Non ci sono versioni precedenti di " & el.Nome & ".")
                Return
            End If
            Dim m As New WGMenu()
            For Each v As WGNextcloudDav.VersioneNc In elenco
                Dim scelta As WGNextcloudDav.VersioneNc = v
                m.aggiungi(Data(v.Quando) & ", " & Dimensione(v.Dimensione), Sub() MenuVersione(el, scelta))
            Next
            m.avvia("Versioni di " & el.Nome, True)
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuNextcloud.Versioni: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuVersione(el As WGNextcloudDav.ElementoNc, v As WGNextcloudDav.VersioneNc)
        Try
            Dim m As New WGMenu()
            m.aggiungi("Apri questa versione", Sub() ApriVersione(el, v))
            m.aggiungi("Ripristina questa versione", Sub() WGDomanda.Chiedi("Vuoi ripristinare la versione del " & Data(v.Quando) & " di " & el.Nome & "? Quella attuale resta tra le versioni precedenti.", Async Sub()
                                                                                                                                                                                                              Try
                                                                                                                                                                                                                  InizioAttesa("Ripristino in corso...")
                                                                                                                                                                                                                  Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.RipristinaVersioneAsync(el.IdFile, v.Nome, CancellationToken.None)
                                                                                                                                                                                                                  FineAttesa()
                                                                                                                                                                                                                  Messaggio(If(esito.Riuscito, "La versione del " & Data(v.Quando) & " è stata ripristinata.", "Il ripristino non è riuscito" & If(esito.Stato > 0, " (Nextcloud ha risposto " & esito.Stato.ToString() & ").", ".")))
                                                                                                                                                                                                              Catch exRip As Exception
                                                                                                                                                                                                                  FineAttesa()
                                                                                                                                                                                                                  _log.ScriviLog("MenuNextcloud.MenuVersione: " & exRip.Message)
                                                                                                                                                                                                              End Try
                                                                                                                                                                                                          End Sub))
            m.avvia(Data(v.Quando) & ", " & Dimensione(v.Dimensione), True)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.MenuVersione: " & ex.Message)
        End Try
    End Sub

    ' Una versione precedente si apre in sola lettura, come copia a parte: non torna su Nextcloud.
    Private Async Sub ApriVersione(el As WGNextcloudDav.ElementoNc, v As WGNextcloudDav.VersioneNc)
        Try
            InizioAttesa("Apertura della versione in corso...")
            Dim estensione As String = Path.GetExtension(el.Nome)
            Dim nome As String = Path.GetFileNameWithoutExtension(el.Nome) & " (versione del " & v.Quando.ToLocalTime().ToString("dd-MM-yyyy HH-mm") & ")" & estensione
            Dim locale As String = Path.Combine(Path.GetTempPath(), "WinGabriel_Nextcloud_Temp", "versioni", el.IdFile.ToString() & "_" & v.Nome, nome)
            Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.ScaricaVersioneAsync(el.IdFile, v.Nome, locale, CancellationToken.None)
            FineAttesa()
            If Not esito.Riuscito Then
                Messaggio("La versione non si è aperta" & If(esito.Stato > 0, " (Nextcloud ha risposto " & esito.Stato.ToString() & ").", "."))
                Return
            End If
            If _apriFileLocale IsNot Nothing Then _apriFileLocale(locale)
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuNextcloud.ApriVersione: " & ex.Message)
        End Try
    End Sub

    ' ---------- Notifiche ----------

    Private Async Sub CaricaNotifiche(Optional ingresso As Boolean = False)
        Try
            InizioAttesa("Lettura delle notifiche in corso...")
            Dim elenco As List(Of WGNextcloudDav.NotificaNc) = Await _dav.NotificheAsync(CancellationToken.None)
            FineAttesa()
            If elenco Is Nothing Then
                NienteDaMostrare("Nextcloud non ha risposto: le notifiche non si possono leggere.", ingresso, False)
                Return
            End If
            If elenco.Count = 0 Then
                NienteDaMostrare("Non ci sono notifiche.", ingresso, True)
                Return
            End If
            _vista = Vista.Notifiche
            _cartella = ""
            _notifiche.Clear()
            Prepara("Nextcloud, Notifiche")
            For Each n As WGNextcloudDav.NotificaNc In elenco.OrderByDescending(Function(x) x.Quando)
                Dim id As String = "n:" & n.Id
                _notifiche(id) = n
                _lista.aggiungiElemento(n.Soggetto & If(n.Messaggio <> "", ". " & n.Messaggio, "") & If(n.Quando <> DateTime.MinValue, ", " & Data(n.Quando), ""), id)
            Next
            _lista.aggiungiOpzione("Elimina la notifica", Sub(s As Object, e As EventArgs)
                                                              Dim n As WGNextcloudDav.NotificaNc = Nothing
                                                              If _notifiche.TryGetValue(_lista.ottieniElemento(), n) Then EliminaNotifica(n)
                                                          End Sub)
            _lista.aggiungiOpzione("Elimina tutte le notifiche", Sub(s As Object, e As EventArgs) WGDomanda.Chiedi("Vuoi eliminare tutte le notifiche?", AddressOf EliminaTutteLeNotifiche))
            _lista.aggiungiOpzione("Aggiorna", Sub(s As Object, e As EventArgs) CaricaNotifiche())
            _lista.avvia()
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuNextcloud.CaricaNotifiche: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuNotifica(id As String)
        Try
            Dim n As WGNextcloudDav.NotificaNc = Nothing
            If Not _notifiche.TryGetValue(id, n) Then Return
            Dim m As New WGMenu()
            If n.Link <> "" Then m.aggiungi("Apri nel browser", Sub() WGImpostazioniComuni.ApriLinkConBrowserPreferito(n.Link))
            m.aggiungi("Elimina la notifica", Sub() EliminaNotifica(n))
            m.avvia(n.Soggetto, True)
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.MenuNotifica: " & ex.Message)
        End Try
    End Sub

    Private Async Sub EliminaNotifica(n As WGNextcloudDav.NotificaNc)
        Try
            Dim esito As WGNextcloudDav.RisultatoDav = Await _dav.EliminaNotificaAsync(n.Id, CancellationToken.None)
            If Not esito.Riuscito Then
                Messaggio("La notifica non si è eliminata.")
                Return
            End If
            CaricaNotifiche()
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.EliminaNotifica: " & ex.Message)
        End Try
    End Sub

    Private Async Sub EliminaTutteLeNotifiche()
        Try
            InizioAttesa("Eliminazione in corso...")
            For Each n As WGNextcloudDav.NotificaNc In _notifiche.Values.ToList()
                Await _dav.EliminaNotificaAsync(n.Id, CancellationToken.None)
            Next
            FineAttesa()
            CaricaNotifiche()
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuNextcloud.EliminaTutteLeNotifiche: " & ex.Message)
        End Try
    End Sub

    ' ---------- Attività ----------

    Private Async Sub CaricaAttivita(Optional ingresso As Boolean = False)
        Try
            InizioAttesa("Lettura delle attività in corso...")
            Dim elenco As List(Of WGNextcloudDav.AttivitaNc) = Await _dav.AttivitaAsync(60, CancellationToken.None)
            FineAttesa()
            If elenco Is Nothing Then
                NienteDaMostrare("Nextcloud non ha risposto: le attività non si possono leggere.", ingresso, False)
                Return
            End If
            ' quelle eliminate o svuotate non si mostrano più
            elenco = elenco.Where(Function(x) AttivitaNextcloudNascoste.Visibile(_account.Chiave, x.Id, x.Quando)).ToList()
            If elenco.Count = 0 Then
                NienteDaMostrare("Non ci sono attività recenti.", ingresso, True)
                Return
            End If
            _vista = Vista.Attivita
            _cartella = ""
            _attivita.Clear()
            Prepara("Nextcloud, Attività")
            Dim numero As Integer = 0
            For Each a As WGNextcloudDav.AttivitaNc In elenco
                numero += 1
                Dim id As String = "a:" & numero.ToString()
                _attivita(id) = a
                _lista.aggiungiElemento(Data(a.Quando) & ", " & a.Soggetto & If(a.Messaggio <> "", ". " & a.Messaggio, ""), id)
            Next
            _lista.aggiungiOpzione("Elimina l'attività", Sub(s As Object, e As EventArgs) EliminaAttivita())
            _lista.aggiungiOpzione("Svuota le attività", Sub(s As Object, e As EventArgs) WGDomanda.Chiedi("Vuoi svuotare l'elenco delle attività? Sul server di Nextcloud restano, ma qui non si vedono più.", Sub() SvuotaAttivita()))
            _lista.aggiungiOpzione("Aggiorna", Sub(s As Object, e As EventArgs) CaricaAttivita())
            _lista.avvia()
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuNextcloud.CaricaAttivita: " & ex.Message)
        End Try
    End Sub

    Private Sub EliminaAttivita()
        Try
            Dim a As WGNextcloudDav.AttivitaNc = Nothing
            Dim id As String = _lista.ottieniElemento()
            If id Is Nothing OrElse Not _attivita.TryGetValue(id, a) Then Return
            AttivitaNextcloudNascoste.Nascondi(_account.Chiave, a.Id)
            CaricaAttivita()
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.EliminaAttivita: " & ex.Message)
        End Try
    End Sub

    Private Sub SvuotaAttivita()
        Try
            Dim ultima As DateTime = If(_attivita.Count = 0, DateTime.UtcNow, _attivita.Values.Max(Function(x) x.Quando))
            AttivitaNextcloudNascoste.SvuotaFinoA(_account.Chiave, ultima)
            CaricaAttivita()
        Catch ex As Exception
            _log.ScriviLog("MenuNextcloud.SvuotaAttivita: " & ex.Message)
        End Try
    End Sub

    ' ---------- Informazioni sull'account ----------

    Private Async Sub InformazioniAccount()
        Try
            InizioAttesa("Lettura delle informazioni in corso...")
            Dim info As WGNextcloudDav.InfoAccountNc = Await _dav.InfoAccountAsync(CancellationToken.None)
            FineAttesa()
            If info Is Nothing Then
                Messaggio("Nextcloud non ha risposto: le informazioni dell'account non si possono leggere.")
                Return
            End If
            Dim testo As String = "Account " & info.Nome & If(info.Nome <> info.Utente, ", utente " & info.Utente, "") & " su " & _account.Indirizzo.TrimEnd("/"c) & "."
            If info.Email <> "" Then testo &= " Email " & info.Email & "."
            If info.SenzaLimite Then
                testo &= " Spazio usato " & Dimensione(info.Usato) & ", senza limite."
            ElseIf info.Totale > 0 Then
                testo &= " Spazio usato " & Dimensione(info.Usato) & " su " & Dimensione(info.Totale) & ", cioè il " & Math.Round(info.Usato * 100.0 / info.Totale, 1).ToString() & " per cento. Liberi " & Dimensione(info.Libero) & "."
            Else
                testo &= " Spazio usato " & Dimensione(info.Usato) & "."
            End If
            If info.Gruppi.Count > 0 Then testo &= " Gruppi: " & String.Join(", ", info.Gruppi) & "."
            Messaggio(testo)
        Catch ex As Exception
            FineAttesa()
            _log.ScriviLog("MenuNextcloud.InformazioniAccount: " & ex.Message)
        End Try
    End Sub

End Class
