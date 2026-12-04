Imports System.Collections.Generic
Imports System.Linq
Imports System.Text

Friend Enum WGEoTipoNodo
    Documento = 0
    Paragrafo = 1
    Run = 2
    Tabella = 3
    Riga = 4
    Cella = 5
    Proprieta = 6
    Collegamento = 7
    Segnalibro = 8
End Enum

' Un oggetto del documento dell'editor online.
Friend NotInheritable Class WGEoNodo
    Public Property Id As String = ""
    Public Property Tipo As WGEoTipoNodo = WGEoTipoNodo.Paragrafo
    ' Documento: le voci del corpo (paragrafi e tabelle). Paragrafo: i suoi run. Tabella: le righe. Riga: le celle. Cella: i paragrafi.
    Public ReadOnly Contenuto As New List(Of String)
    ' Run: gli elementi.
    Public ReadOnly Elementi As New List(Of WGEoElemento)
    ' Le proprietà di formattazione che il server ha scritto esplicitamente (nome -> valore).
    Public ReadOnly Props As New Dictionary(Of String, Object)
    ' Cella: l'identificatore del contenitore dei suoi paragrafi (è quello che compare nelle modifiche).
    Public Property IdContenitore As String = ""
    Public Property Padre As String = ""
    ' Run: quanti disegni contiene e se contiene un riferimento a un commento (usati solo per contare gli oggetti all'apertura).
    Public Property Disegni As Integer = 0
    Public Property RiferimentoCommento As Boolean = False
End Class

' Modifiche pronte da mandare: le stringhe nel formato dell'editor e, da eseguire solo dopo che il server le ha accolte, il loro effetto sul
' documento tenuto qui.
Friend NotInheritable Class WGEoModifichePronte
    Public ReadOnly Cambi As New List(Of String)
    Friend ReadOnly Azioni As New List(Of Action)
    ' Esegue subito un cambiamento del documento tenuto qui: serve a costruire le modifiche che seguono. Se l'invio poi non riesce
    ' la sessione si chiude, quindi non serve annullarlo.
    Public Sub Esegui(a As Action)
        a()
    End Sub
End Class

' Una modifica locale che non si sa trasmettere.
Friend NotInheritable Class WGEoNonSupportato
    Inherits Exception
    Public Sub New(motivo As String)
        MyBase.New(motivo)
    End Sub
End Class

Friend Enum WGEoEsito
    ' Non cambia niente di quello che interessa a WinGabriel.
    Ignorata = 0
    Applicata = 1
    NonGestita = 2
End Enum

' Copia dello stato del modello a un certo momento (per tornarci se l'invio delle modifiche non può andare a buon fine).
Friend NotInheritable Class WGEoIstantanea
    Public ReadOnly Nodi As New Dictionary(Of String, WGEoNodo)
    Public ReadOnly CellaDelContenitore As New Dictionary(Of String, String)
    Public ReadOnly Numerazioni As New Dictionary(Of Integer, String)
End Class

' Il documento come lo ha l'editor online: gli oggetti con i loro numeri. Si aggiorna con le modifiche degli altri utenti e serve a costruire
' quelle di WinGabriel. È la copia di riferimento del server: WinGabriel non la cambia finché il server non ha accolto le sue modifiche.
Friend NotInheritable Class WGEoModello
    Public ReadOnly Blocco As New Object()
    Private ReadOnly _nodi As New Dictionary(Of String, WGEoNodo)
    Private ReadOnly _cellaDelContenitore As New Dictionary(Of String, String)
    ' Le numerazioni (elenchi) del documento: identificatore di WinGabriel -> identificatore dell'oggetto nell'editor online.
    Public ReadOnly Numerazioni As New Dictionary(Of Integer, String)
    Private _prefisso As String = "wg"
    ' Creazioni di tabelle di altri utenti: il contenitore dei paragrafi di una cella e la cella possono arrivare in uno dei due ordini.
    Private ReadOnly _contenutiInAttesa As New Dictionary(Of String, List(Of String))
    Private ReadOnly _celleInAttesa As New Dictionary(Of String, WGEoNodo)
    Private _contatore As Integer = 0
    Private ReadOnly _caso As New Random()

    Public Sub New()
        Dim d As New WGEoNodo()
        d.Id = WGEuroOfficeCodec.IdDocumento
        d.Tipo = WGEoTipoNodo.Documento
        _nodi(d.Id) = d
    End Sub

    ''' <summary>Copia dello stato attuale: oggetti, contenuto, proprietà e numerazioni.</summary>
    Public Function Istantanea() As WGEoIstantanea
        Dim i As New WGEoIstantanea()
        For Each kv As KeyValuePair(Of String, WGEoNodo) In _nodi
            Dim n As WGEoNodo = kv.Value
            Dim c As New WGEoNodo()
            c.Id = n.Id
            c.Tipo = n.Tipo
            c.IdContenitore = n.IdContenitore
            c.Padre = n.Padre
            c.Disegni = n.Disegni
            c.RiferimentoCommento = n.RiferimentoCommento
            c.Contenuto.AddRange(n.Contenuto)
            c.Elementi.AddRange(n.Elementi)
            For Each p As KeyValuePair(Of String, Object) In n.Props
                c.Props(p.Key) = p.Value
            Next
            i.Nodi(kv.Key) = c
        Next
        For Each kv As KeyValuePair(Of String, String) In _cellaDelContenitore
            i.CellaDelContenitore(kv.Key) = kv.Value
        Next
        For Each kv As KeyValuePair(Of Integer, String) In Numerazioni
            i.Numerazioni(kv.Key) = kv.Value
        Next
        Return i
    End Function

    ''' <summary>Riporta il modello a com'era nella copia (che da qui in poi non va più usata). Il contatore degli identificatori non torna indietro.</summary>
    Public Sub Ripristina(i As WGEoIstantanea)
        _nodi.Clear()
        For Each kv As KeyValuePair(Of String, WGEoNodo) In i.Nodi
            _nodi(kv.Key) = kv.Value
        Next
        _cellaDelContenitore.Clear()
        For Each kv As KeyValuePair(Of String, String) In i.CellaDelContenitore
            _cellaDelContenitore(kv.Key) = kv.Value
        Next
        Numerazioni.Clear()
        For Each kv As KeyValuePair(Of Integer, String) In i.Numerazioni
            Numerazioni(kv.Key) = kv.Value
        Next
    End Sub

    ' L'identificatore con cui questo programma firma gli oggetti nuovi (quello della sua connessione).
    Public Sub ImpostaPrefisso(prefisso As String)
        _prefisso = prefisso
    End Sub

    Public Function NuovoId() As String
        _contatore += 1
        Return _prefisso & "_" & _contatore.ToString(Globalization.CultureInfo.InvariantCulture)
    End Function

    Public ReadOnly Property Documento As WGEoNodo
        Get
            Return _nodi(WGEuroOfficeCodec.IdDocumento)
        End Get
    End Property

    Public Function Nodo(id As String) As WGEoNodo
        Dim n As WGEoNodo = Nothing
        If id IsNot Nothing AndAlso _nodi.TryGetValue(id, n) Then Return n
        Return Nothing
    End Function

    Public Sub Aggiungi(n As WGEoNodo)
        _nodi(n.Id) = n
        If n.Tipo = WGEoTipoNodo.Cella AndAlso n.IdContenitore <> "" Then _cellaDelContenitore(n.IdContenitore) = n.Id
    End Sub

    ' Il nodo che contiene l'elenco indicato nelle modifiche: il documento, una cella (dal suo contenitore) o un paragrafo.
    Private Function ElencoDi(idClasse As String) As WGEoNodo
        If idClasse = WGEuroOfficeCodec.IdDocumento Then Return Documento
        Dim cella As String = Nothing
        If _cellaDelContenitore.TryGetValue(idClasse, cella) Then Return Nodo(cella)
        Dim n As WGEoNodo = Nodo(idClasse)
        If n IsNot Nothing AndAlso (n.Tipo = WGEoTipoNodo.Paragrafo OrElse n.Tipo = WGEoTipoNodo.Cella OrElse n.Tipo = WGEoTipoNodo.Collegamento OrElse n.Tipo = WGEoTipoNodo.Tabella OrElse n.Tipo = WGEoTipoNodo.Riga) Then Return n
        Return Nothing
    End Function

    ' I run di un paragrafo nell'ordine del testo, compresi quelli dentro i collegamenti.
    Public Function RunDelParagrafo(p As WGEoNodo) As List(Of WGEoNodo)
        Dim res As New List(Of WGEoNodo)
        For Each id As String In p.Contenuto
            Dim n As WGEoNodo = Nodo(id)
            If n Is Nothing Then Continue For
            If n.Tipo = WGEoTipoNodo.Run Then
                res.Add(n)
            ElseIf n.Tipo = WGEoTipoNodo.Collegamento Then
                For Each idr As String In n.Contenuto
                    Dim r As WGEoNodo = Nodo(idr)
                    If r IsNot Nothing AndAlso r.Tipo = WGEoTipoNodo.Run Then res.Add(r)
                Next
            End If
        Next
        Return res
    End Function

    Public Function TestoParagrafo(id As String) As String
        Dim p As WGEoNodo = Nodo(id)
        If p Is Nothing Then Return ""
        Dim sb As New StringBuilder()
        For Each r As WGEoNodo In RunDelParagrafo(p)
            For Each e As WGEoElemento In r.Elementi
                sb.Append(e.Carattere())
            Next
        Next
        Return sb.ToString()
    End Function

    ' ---------- Modifiche degli altri ----------

    Public Function Applica(c As WGEoCambio) As WGEoEsito
        Select Case c.Categoria
            Case WGEoCategoria.Aspetto
                Return WGEoEsito.Ignorata
            Case WGEoCategoria.TestoRun
                Return ApplicaTesto(c)
            Case WGEoCategoria.Elenco
                Return ApplicaElenco(c)
            Case WGEoCategoria.Creazione
                Return ApplicaCreazione(c)
            Case WGEoCategoria.Formato
                Return ApplicaFormato(c)
            Case WGEoCategoria.Griglia
                Dim tg As WGEoNodo = Nodo(c.IdClasse)
                If tg IsNot Nothing AndAlso TypeOf c.Valore Is List(Of Integer) Then tg.Props("grid") = c.Valore
                Return WGEoEsito.Ignorata
        End Select
        Return WGEoEsito.NonGestita
    End Function

    Private Function ApplicaTesto(c As WGEoCambio) As WGEoEsito
        Dim run As WGEoNodo = Nodo(c.IdClasse)
        If run Is Nothing OrElse run.Tipo <> WGEoTipoNodo.Run Then Return WGEoEsito.NonGestita
        If c.Aggiunta Then
            For i As Integer = 0 To c.Elementi.Count - 1
                Dim pos As Integer = Math.Min(Math.Max(c.Posizioni(i), 0), run.Elementi.Count)
                run.Elementi.Insert(pos, c.Elementi(i))
            Next
        Else
            For i As Integer = 0 To c.Elementi.Count - 1
                Dim pos As Integer = c.Posizioni(i)
                If pos >= 0 AndAlso pos < run.Elementi.Count Then run.Elementi.RemoveAt(pos)
            Next
        End If
        Return WGEoEsito.Applicata
    End Function

    Private Function ApplicaElenco(c As WGEoCambio) As WGEoEsito
        Dim el As WGEoNodo = ElencoDi(c.IdClasse)
        If el Is Nothing Then Return WGEoEsito.NonGestita
        For i As Integer = 0 To c.Ids.Count - 1
            If c.Aggiunta Then
                el.Contenuto.Insert(Math.Min(Math.Max(c.Posizioni(i), 0), el.Contenuto.Count), c.Ids(i))
                Dim figlio As WGEoNodo = Nodo(c.Ids(i))
                If figlio IsNot Nothing Then figlio.Padre = el.Id
            Else
                Dim pos As Integer = c.Posizioni(i)
                If pos < 0 OrElse pos >= el.Contenuto.Count OrElse el.Contenuto(pos) <> c.Ids(i) Then pos = el.Contenuto.IndexOf(c.Ids(i))
                If pos >= 0 Then el.Contenuto.RemoveAt(pos)
            End If
        Next
        Return WGEoEsito.Applicata
    End Function

    Private Function ApplicaFormato(c As WGEoCambio) As WGEoEsito
        Dim n As WGEoNodo = Nodo(c.IdClasse)
        If n Is Nothing Then Return WGEoEsito.NonGestita
        If n.Tipo <> WGEoTipoNodo.Run AndAlso n.Tipo <> WGEoTipoNodo.Paragrafo AndAlso n.Tipo <> WGEoTipoNodo.Collegamento Then Return WGEoEsito.Ignorata
        If c.Prop = "*" Then
            Dim d As Dictionary(Of String, Object) = TryCast(c.Valore, Dictionary(Of String, Object))
            n.Props.Clear()
            If d IsNot Nothing Then
                For Each kv As KeyValuePair(Of String, Object) In d
                    n.Props(kv.Key) = kv.Value
                Next
            End If
            Return WGEoEsito.Applicata
        End If
        If c.Valore Is Nothing Then
            n.Props.Remove(c.Prop)
        Else
            n.Props(c.Prop) = c.Valore
        End If
        Return WGEoEsito.Applicata
    End Function

    Private Function ApplicaCreazione(c As WGEoCambio) As WGEoEsito
        Select Case c.TipoOggetto
            Case WGEuroOfficeCodec.OggettoProprieta
                Dim n As New WGEoNodo()
                n.Id = c.NuovoId
                n.Tipo = WGEoTipoNodo.Proprieta
                Aggiungi(n)
                Return WGEoEsito.Ignorata
            Case WGEuroOfficeCodec.OggettoParagrafo
                Dim ids As List(Of String) = WGEuroOfficeCodec.LeggiParagrafoCreato(c.Dati)
                If ids Is Nothing Then Return WGEoEsito.NonGestita
                Dim n As New WGEoNodo()
                n.Id = c.NuovoId
                n.Tipo = WGEoTipoNodo.Paragrafo
                n.Contenuto.AddRange(ids)
                Aggiungi(n)
                Return WGEoEsito.Applicata
            Case WGEuroOfficeCodec.OggettoContenutoCella
                Dim parag As List(Of String) = WGEuroOfficeCodec.LeggiContenutoCellaCreato(c.Dati)
                If parag Is Nothing Then Return WGEoEsito.NonGestita
                Dim cella As WGEoNodo = Nothing
                If _celleInAttesa.TryGetValue(c.NuovoId, cella) Then
                    cella.Contenuto.AddRange(parag)
                    _celleInAttesa.Remove(c.NuovoId)
                Else
                    _contenutiInAttesa(c.NuovoId) = parag
                End If
                Return WGEoEsito.Applicata
            Case WGEuroOfficeCodec.OggettoCella
                Dim larghezza As Double = 0
                Dim idContenitore As String = WGEuroOfficeCodec.LeggiCellaCreata(c.Dati, larghezza)
                If idContenitore Is Nothing Then Return WGEoEsito.NonGestita
                Dim n As New WGEoNodo()
                n.Id = c.NuovoId
                n.Tipo = WGEoTipoNodo.Cella
                n.IdContenitore = idContenitore
                If larghezza > 0 Then n.Props("cellW") = larghezza
                Dim parag As List(Of String) = Nothing
                If _contenutiInAttesa.TryGetValue(idContenitore, parag) Then
                    n.Contenuto.AddRange(parag)
                    _contenutiInAttesa.Remove(idContenitore)
                Else
                    _celleInAttesa(idContenitore) = n
                End If
                Aggiungi(n)
                Return WGEoEsito.Applicata
            Case WGEuroOfficeCodec.OggettoRiga
                Dim celle As List(Of String) = WGEuroOfficeCodec.LeggiRigaCreata(c.Dati)
                If celle Is Nothing Then Return WGEoEsito.NonGestita
                Dim n As New WGEoNodo()
                n.Id = c.NuovoId
                n.Tipo = WGEoTipoNodo.Riga
                n.Contenuto.AddRange(celle)
                Aggiungi(n)
                Return WGEoEsito.Applicata
            Case WGEuroOfficeCodec.OggettoTabella
                Dim griglia As List(Of Integer) = Nothing
                Dim righe As List(Of String) = Nothing
                righe = WGEuroOfficeCodec.LeggiTabellaCreata(c.Dati, griglia)
                If righe Is Nothing Then Return WGEoEsito.NonGestita
                Dim n As New WGEoNodo()
                n.Id = c.NuovoId
                n.Tipo = WGEoTipoNodo.Tabella
                If griglia IsNot Nothing Then n.Props("grid") = griglia
                n.Contenuto.AddRange(righe)
                Aggiungi(n)
                Return WGEoEsito.Applicata
            Case WGEuroOfficeCodec.OggettoRun
                Dim lista As List(Of WGEoElemento) = WGEuroOfficeCodec.LeggiRunCreato(c.Dati)
                If lista Is Nothing Then Return WGEoEsito.NonGestita
                Dim n As New WGEoNodo()
                n.Id = c.NuovoId
                n.Tipo = WGEoTipoNodo.Run
                n.Elementi.AddRange(lista)
                Aggiungi(n)
                Return WGEoEsito.Applicata
        End Select
        Return WGEoEsito.NonGestita
    End Function

    ' ---------- Modifiche di WinGabriel ----------

    ' Cambi di testo per portare il paragrafo al testo indicato: toglie la parte che differisce e inserisce la nuova.
    Public Sub CambiTesto(idParagrafo As String, nuovoTesto As String, res As WGEoModifichePronte)
        Dim p As WGEoNodo = Nodo(idParagrafo)
        If p Is Nothing Then Return
        Dim vecchi As New List(Of WGEoElemento)
        Dim posRun As New List(Of KeyValuePair(Of WGEoNodo, Integer))
        For Each r As WGEoNodo In RunDelParagrafo(p)
            For i As Integer = 0 To r.Elementi.Count - 1
                If r.Elementi(i).Tipo = WGEuroOfficeCodec.ElFineParagrafo OrElse r.Elementi(i).Tipo = WGEuroOfficeCodec.ElDisegno OrElse (r.Elementi(i).Tipo = WGEuroOfficeCodec.ElACapo AndAlso r.Elementi(i).Valore <> 1) Then Continue For
                vecchi.Add(r.Elementi(i))
                posRun.Add(New KeyValuePair(Of WGEoNodo, Integer)(r, i))
            Next
        Next
        Dim nuovi As List(Of WGEoElemento) = WGEuroOfficeCodec.ElementiDaTesto(nuovoTesto)
        Dim inizio As Integer = 0
        While inizio < vecchi.Count AndAlso inizio < nuovi.Count AndAlso Uguali(vecchi(inizio), nuovi(inizio))
            inizio += 1
        End While
        Dim fineV As Integer = vecchi.Count
        Dim fineN As Integer = nuovi.Count
        While fineV > inizio AndAlso fineN > inizio AndAlso Uguali(vecchi(fineV - 1), nuovi(fineN - 1))
            fineV -= 1
            fineN -= 1
        End While
        ' togliere vecchi(inizio .. fineV-1), un run alla volta partendo dal fondo (le posizioni dei precedenti non cambiano)
        If fineV > inizio Then
            Dim i As Integer = fineV - 1
            While i >= inizio
                Dim run As WGEoNodo = posRun(i).Key
                Dim j As Integer = i
                While j - 1 >= inizio AndAlso posRun(j - 1).Key Is run
                    j -= 1
                End While
                Dim lista As New List(Of WGEoElemento)
                For k As Integer = j To i
                    lista.Add(vecchi(k))
                Next
                res.Cambi.Add(WGEuroOfficeCodec.RimuoviDaRun(run.Id, posRun(j).Value, lista))
                Dim runR As WGEoNodo = run
                Dim daPos As Integer = posRun(j).Value
                Dim quanti As Integer = i - j + 1
                res.Esegui(Sub()
                                   For k As Integer = 1 To quanti
                                       If daPos < runR.Elementi.Count Then runR.Elementi.RemoveAt(daPos)
                                   Next
                               End Sub)
                i = j - 1
            End While
        End If
        ' inserire nuovi(inizio .. fineN-1) subito dopo l'elemento che precede la parte cambiata
        If fineN > inizio Then
            Dim run As WGEoNodo = Nothing
            Dim posNelRun As Integer = 0
            If inizio > 0 AndAlso inizio - 1 < posRun.Count Then
                run = posRun(inizio - 1).Key
                posNelRun = posRun(inizio - 1).Value + 1
            Else
                ' all'inizio: nel primo run di testo (o, se non ce n'è, prima del segno di paragrafo, nel primo run)
                run = PrimoRunDiTesto(p)
                posNelRun = 0
            End If
            If run Is Nothing Then Return
            If run.Elementi.Any(Function(e) e.Tipo = WGEuroOfficeCodec.ElFineParagrafo) Then
                Dim cont As WGEoNodo = Nodo(run.Padre)
                If cont Is Nothing Then cont = p
                Dim idNuovo As String = NuovoId()
                res.Cambi.Add(WGEuroOfficeCodec.CreaRun(idNuovo, cont.Id))
                Dim posNelCont As Integer = cont.Contenuto.IndexOf(run.Id)
                If posNelCont < 0 Then posNelCont = Math.Max(0, cont.Contenuto.Count - 1)
                Dim tipoElenco As Integer = If(cont.Tipo = WGEoTipoNodo.Collegamento, WGEuroOfficeCodec.TipoCollegamentoAggiungi, WGEuroOfficeCodec.TipoParagrafoAggiungi)
                res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(cont.Id, True, tipoElenco, posNelCont, idNuovo))
                Dim nr As New WGEoNodo()
                nr.Id = idNuovo
                nr.Tipo = WGEoTipoNodo.Run
                nr.Padre = cont.Id
                Aggiungi(nr)
                cont.Contenuto.Insert(posNelCont, idNuovo)
                run = nr
                posNelRun = 0
            End If
            Dim lista As New List(Of WGEoElemento)
            For k As Integer = inizio To fineN - 1
                lista.Add(nuovi(k))
            Next
            res.Cambi.Add(WGEuroOfficeCodec.InserisciInRun(run.Id, posNelRun, lista))
            Dim runI As WGEoNodo = run
            Dim posI As Integer = posNelRun
            res.Esegui(Sub()
                               For k As Integer = 0 To lista.Count - 1
                                   runI.Elementi.Insert(Math.Min(posI + k, runI.Elementi.Count), lista(k))
                               Next
                           End Sub)
        End If
    End Sub

    ' Il primo run che non è solo quello del segno di paragrafo; nessuno se il paragrafo è vuoto.
    Private Function PrimoRunDiTesto(p As WGEoNodo) As WGEoNodo
        Dim ultimo As WGEoNodo = Nothing
        For Each r As WGEoNodo In RunDelParagrafo(p)
            If r.Elementi.Any(Function(e) e.Tipo <> WGEuroOfficeCodec.ElFineParagrafo) OrElse Not r.Elementi.Any(Function(e) e.Tipo = WGEuroOfficeCodec.ElFineParagrafo) Then Return r
            ultimo = r
        Next
        Return ultimo
    End Function

    Private Shared Function Uguali(a As WGEoElemento, b As WGEoElemento) As Boolean
        Return a.Tipo = b.Tipo AndAlso a.Valore = b.Valore
    End Function

    ' ---------- Formattazione ----------

    Private Shared Function LunghezzaTesto(e As WGEoElemento) As Integer
        Dim c As String = e.Carattere()
        Return c.Length
    End Function

    ' Quanti caratteri di testo ha un run (il segno di paragrafo non conta).
    Private Function CaratteriRun(r As WGEoNodo) As Integer
        Dim n As Integer = 0
        For Each e As WGEoElemento In r.Elementi
            If e.Tipo <> WGEuroOfficeCodec.ElFineParagrafo Then n += LunghezzaTesto(e)
        Next
        Return n
    End Function

    ' Divide un run di testo in due: gli elementi da "posElemento" in poi passano in un run nuovo, che segue subito il primo e ha le stesse
    ' proprietà. Restituisce il run nuovo.
    Private Function DividiRun(par As WGEoNodo, run As WGEoNodo, posElemento As Integer, res As WGEoModifichePronte) As WGEoNodo
        Dim spostati As List(Of WGEoElemento) = run.Elementi.GetRange(posElemento, run.Elementi.Count - posElemento)
        Dim idNuovo As String = NuovoId()
        res.Cambi.Add(WGEuroOfficeCodec.CreaRun(idNuovo, par.Id))
        res.Cambi.Add(WGEuroOfficeCodec.RimuoviDaRun(run.Id, posElemento, spostati))
        res.Cambi.Add(WGEuroOfficeCodec.InserisciInRun(idNuovo, 0, spostati))
        Dim cont As WGEoNodo = Nodo(run.Padre)
        If cont Is Nothing Then cont = par
        Dim posRun As Integer = cont.Contenuto.IndexOf(run.Id)
        Dim tipoElenco As Integer = If(cont.Tipo = WGEoTipoNodo.Collegamento, WGEuroOfficeCodec.TipoCollegamentoAggiungi, WGEuroOfficeCodec.TipoParagrafoAggiungi)
        res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(cont.Id, True, tipoElenco, posRun + 1, idNuovo))
        For Each kv As KeyValuePair(Of String, Object) In run.Props
            res.Cambi.AddRange(WGEuroOfficeCodec.Proprieta(idNuovo, WGEoProp.PerNome(kv.Key), kv.Value, Nothing))
        Next
        Dim nr As New WGEoNodo()
        nr.Id = idNuovo
        nr.Tipo = WGEoTipoNodo.Run
        nr.Padre = cont.Id
        nr.Elementi.AddRange(spostati)
        For Each kv As KeyValuePair(Of String, Object) In run.Props
            nr.Props(kv.Key) = kv.Value
        Next
        Aggiungi(nr)
        run.Elementi.RemoveRange(posElemento, run.Elementi.Count - posElemento)
        cont.Contenuto.Insert(posRun + 1, idNuovo)
        Return nr
    End Function

    ' Porta la formattazione del paragrafo del server a quella del paragrafo di WinGabriel "voluto" (il testo deve già coincidere).
    ' "prima" è lo stesso paragrafo nell'ultima versione sincronizzata (Nothing se è nuovo): serve a sapere quali valori il server ha già
    ' senza che siano scritti.
    Public Sub Formatta(idParagrafo As String, voluto As DocParagraph, prima As DocParagraph, res As WGEoModifichePronte)
        Dim par As WGEoNodo = Nodo(idParagrafo)
        If par Is Nothing OrElse voluto Is Nothing Then Return

        ' proprietà del paragrafo
        Dim vp As Dictionary(Of String, Object) = WGEoProp.DaParagrafo(voluto)
        Dim bp As Dictionary(Of String, Object) = WGEoProp.DaParagrafo(If(prima, New DocParagraph()))
        vp(WGEoProp.Elenco) = ConvertiElenco(vp(WGEoProp.Elenco))
        bp(WGEoProp.Elenco) = ConvertiElenco(bp(WGEoProp.Elenco))
        For Each kv As KeyValuePair(Of String, Object) In vp
            Dim def As WGEoDefProp = WGEoProp.PerNome(kv.Key)
            If def Is Nothing Then Continue For
            Dim attuale As Object = Nothing
            Dim presente As Boolean = par.Props.TryGetValue(kv.Key, attuale)
            Dim base As Object = Nothing
            bp.TryGetValue(kv.Key, base)
            If presente Then
                If WGEoProp.Uguali(attuale, kv.Value) Then Continue For
            ElseIf WGEoProp.Uguali(base, kv.Value) Then
                Continue For
            End If
            res.Cambi.AddRange(WGEuroOfficeCodec.Proprieta(par.Id, def, kv.Value, If(presente, attuale, Nothing)))
            par.Props(kv.Key) = kv.Value
        Next

        ' i run di testo: segmenti voluti
        Dim segmenti As New List(Of Tuple(Of Integer, Integer, Dictionary(Of String, Object)))
        Dim pos As Integer = 0
        For Each r As DocRun In voluto.Runs
            If r Is Nothing OrElse r.IsImage OrElse String.IsNullOrEmpty(r.Text) Then Continue For
            Dim props As Dictionary(Of String, Object) = WGEoProp.DaRun(r)
            Dim lung As Integer = r.Text.Length
            If segmenti.Count > 0 AndAlso StessiValori(segmenti(segmenti.Count - 1).Item3, props) Then
                Dim ult As Tuple(Of Integer, Integer, Dictionary(Of String, Object)) = segmenti(segmenti.Count - 1)
                segmenti(segmenti.Count - 1) = Tuple.Create(ult.Item1, pos + lung, ult.Item3)
            Else
                segmenti.Add(Tuple.Create(pos, pos + lung, props))
            End If
            pos += lung
        Next
        If segmenti.Count = 0 Then Return

        ' confini dei segmenti, in caratteri
        Dim confini As New SortedSet(Of Integer)
        For Each s In segmenti
            If s.Item1 > 0 Then confini.Add(s.Item1)
            confini.Add(s.Item2)
        Next

        ' 1. dividere i run che attraversano un confine
        Dim i As Integer = 0
        While True
            Dim tutti As List(Of WGEoNodo) = RunDelParagrafo(par)
            If i >= tutti.Count Then Exit While
            Dim run As WGEoNodo = tutti(i)
            If run.Elementi.Any(Function(e) e.Tipo = WGEuroOfficeCodec.ElFineParagrafo) Then
                i += 1
                Continue While
            End If
            Dim inizioRun As Integer = PosInizioRun(par, i)
            Dim fineRun As Integer = inizioRun + CaratteriRun(run)
            Dim taglio As Integer = -1
            For Each c As Integer In confini
                If c > inizioRun AndAlso c < fineRun Then
                    taglio = c
                    Exit For
                End If
            Next
            If taglio >= 0 Then
                ' posizione dell'elemento corrispondente al carattere "taglio"
                Dim vistiChar As Integer = inizioRun
                Dim posEl As Integer = 0
                While posEl < run.Elementi.Count AndAlso vistiChar < taglio
                    vistiChar += LunghezzaTesto(run.Elementi(posEl))
                    posEl += 1
                End While
                If posEl > 0 AndAlso posEl < run.Elementi.Count Then
                    DividiRun(par, run, posEl, res)
                End If
            End If
            i += 1
        End While

        ' 2. impostare le proprietà dei run
        Dim offset As Integer = 0
        For Each run As WGEoNodo In RunDelParagrafo(par)
            If run.Elementi.Any(Function(e) e.Tipo = WGEuroOfficeCodec.ElFineParagrafo) Then Continue For
            Dim lung As Integer = CaratteriRun(run)
            If lung = 0 Then Continue For
            Dim inizioOffset As Integer = offset
            Dim seg = segmenti.FirstOrDefault(Function(s) s.Item1 <= inizioOffset AndAlso inizioOffset < s.Item2)
            If seg IsNot Nothing Then
                Dim baseRun As Dictionary(Of String, Object) = ProprietaPrima(prima, voluto, offset)
                For Each kv As KeyValuePair(Of String, Object) In seg.Item3
                    Dim def As WGEoDefProp = WGEoProp.PerNome(kv.Key)
                    If def Is Nothing Then Continue For
                    Dim attuale As Object = Nothing
                    Dim presente As Boolean = run.Props.TryGetValue(kv.Key, attuale)
                    Dim b As Object = Nothing
                    If baseRun IsNot Nothing Then baseRun.TryGetValue(kv.Key, b)
                    If presente Then
                        If WGEoProp.Uguali(attuale, kv.Value) Then Continue For
                    ElseIf baseRun IsNot Nothing AndAlso WGEoProp.Uguali(b, kv.Value) Then
                        Continue For
                    End If
                    res.Cambi.AddRange(WGEuroOfficeCodec.Proprieta(run.Id, def, kv.Value, If(presente, attuale, Nothing)))
                    run.Props(kv.Key) = kv.Value
                Next
            End If
            offset += lung
        Next

        ' 3. i collegamenti
        ImpostaCollegamenti(par, segmenti, res)
    End Sub

    ' Porta i collegamenti del paragrafo del server a quelli voluti. segmenti: intervalli di testo con le proprietà del run (compreso "link").
    Private Sub ImpostaCollegamenti(par As WGEoNodo, segmenti As List(Of Tuple(Of Integer, Integer, Dictionary(Of String, Object))), res As WGEoModifichePronte)
        Dim offset As Integer = 0
        Dim ultimoNuovo As WGEoNodo = Nothing
        Dim ultimoUrl As String = ""
        For Each run As WGEoNodo In RunDelParagrafo(par)
            If run.Elementi.Any(Function(e) e.Tipo = WGEuroOfficeCodec.ElFineParagrafo) Then Continue For
            Dim lung As Integer = CaratteriRun(run)
            If lung = 0 Then Continue For
            Dim inizioOffset As Integer = offset
            offset += lung
            Dim seg = segmenti.FirstOrDefault(Function(s) s.Item1 <= inizioOffset AndAlso inizioOffset < s.Item2)
            If seg Is Nothing Then Continue For
            Dim voluto As Object = Nothing
            seg.Item3.TryGetValue(WGEoProp.Collegamento, voluto)
            Dim url As String = If(voluto Is Nothing, "", CStr(voluto))
            Dim cont As WGEoNodo = Nodo(run.Padre)
            Dim attuale As String = ""
            If cont IsNot Nothing AndAlso cont.Tipo = WGEoTipoNodo.Collegamento Then
                Dim h As Object = Nothing
                cont.Props.TryGetValue("href", h)
                attuale = If(h Is Nothing, "", CStr(h))
            End If
            If url = attuale Then
                ultimoNuovo = Nothing
                Continue For
            End If
            If attuale <> "" AndAlso url <> "" Then
                ' cambia l'indirizzo: possibile solo se tutti i run del collegamento lo vogliono
                Dim tuttiIgual As Boolean = cont.Contenuto.Count = 1
                If Not tuttiIgual Then Throw New WGEoNonSupportato("è stato cambiato l'indirizzo di una parte di un collegamento.")
                res.Cambi.Add(WGEuroOfficeCodec.ValoreCollegamento(cont.Id, url, attuale))
                cont.Props("href") = url
                Continue For
            End If
            If attuale <> "" AndAlso url = "" Then
                ' un run esce dal collegamento: solo se è il primo o l'ultimo
                Dim idx As Integer = cont.Contenuto.IndexOf(run.Id)
                Dim posLink As Integer = par.Contenuto.IndexOf(cont.Id)
                If idx = cont.Contenuto.Count - 1 Then
                    res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(cont.Id, False, WGEuroOfficeCodec.TipoCollegamentoRimuovi, idx, run.Id))
                    res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(par.Id, True, WGEuroOfficeCodec.TipoParagrafoAggiungi, posLink + 1, run.Id))
                    cont.Contenuto.RemoveAt(idx)
                    par.Contenuto.Insert(posLink + 1, run.Id)
                ElseIf idx = 0 Then
                    res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(cont.Id, False, WGEuroOfficeCodec.TipoCollegamentoRimuovi, 0, run.Id))
                    res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(par.Id, True, WGEuroOfficeCodec.TipoParagrafoAggiungi, posLink, run.Id))
                    cont.Contenuto.RemoveAt(0)
                    par.Contenuto.Insert(posLink, run.Id)
                Else
                    Throw New WGEoNonSupportato("è stato tolto un collegamento da una parte in mezzo a un collegamento.")
                End If
                run.Padre = par.Id
                If cont.Contenuto.Count = 0 Then
                    Dim pl As Integer = par.Contenuto.IndexOf(cont.Id)
                    If pl >= 0 Then
                        res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(par.Id, False, WGEuroOfficeCodec.TipoParagrafoRimuovi, pl, cont.Id))
                        par.Contenuto.RemoveAt(pl)
                    End If
                End If
                Continue For
            End If
            If attuale = "" AndAlso url <> "" Then
                Dim posRun As Integer = par.Contenuto.IndexOf(run.Id)
                If posRun < 0 Then Throw New WGEoNonSupportato("un collegamento nuovo cade dentro un altro oggetto.")
                If ultimoNuovo Is Nothing OrElse ultimoUrl <> url Then
                    Dim idLink As String = NuovoId()
                    res.Cambi.Add(WGEuroOfficeCodec.CreaCollegamento(idLink))
                    res.Cambi.Add(WGEuroOfficeCodec.ValoreCollegamento(idLink, url, ""))
                    Dim nl As New WGEoNodo()
                    nl.Id = idLink
                    nl.Tipo = WGEoTipoNodo.Collegamento
                    nl.Padre = par.Id
                    nl.Props("href") = url
                    Aggiungi(nl)
                    ' il collegamento prende il posto del run
                    res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(par.Id, False, WGEuroOfficeCodec.TipoParagrafoRimuovi, posRun, run.Id))
                    res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(idLink, True, WGEuroOfficeCodec.TipoCollegamentoAggiungi, 0, run.Id))
                    res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(par.Id, True, WGEuroOfficeCodec.TipoParagrafoAggiungi, posRun, idLink))
                    par.Contenuto.RemoveAt(posRun)
                    par.Contenuto.Insert(posRun, idLink)
                    nl.Contenuto.Add(run.Id)
                    run.Padre = idLink
                    ultimoNuovo = nl
                    ultimoUrl = url
                Else
                    ' stesso collegamento del run precedente: il run lo segue
                    Dim idx As Integer = ultimoNuovo.Contenuto.Count
                    res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(par.Id, False, WGEuroOfficeCodec.TipoParagrafoRimuovi, posRun, run.Id))
                    res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(ultimoNuovo.Id, True, WGEuroOfficeCodec.TipoCollegamentoAggiungi, idx, run.Id))
                    par.Contenuto.RemoveAt(posRun)
                    ultimoNuovo.Contenuto.Add(run.Id)
                    run.Padre = ultimoNuovo.Id
                End If
            End If
        Next
    End Sub

    ' Da "numId|livello" di WinGabriel a "oggetto|livello" dell'editor online (vuoto se la numerazione non si conosce).
    Private Function ConvertiElenco(v As Object) As Object
        Dim s As String = TryCast(v, String)
        If String.IsNullOrEmpty(s) Then Return ""
        Dim parti As String() = s.Split("|"c)
        Dim idw As Integer
        Dim oggetto As String = Nothing
        If Integer.TryParse(parti(0), idw) AndAlso Numerazioni.TryGetValue(idw, oggetto) Then Return oggetto & "|" & parti(1)
        Return ""
    End Function

    ' Da "oggetto|livello" dell'editor online a "numId|livello" di WinGabriel.
    Public Function ElencoPerWinGabriel(v As String) As String
        If String.IsNullOrEmpty(v) Then Return ""
        Dim parti As String() = v.Split("|"c)
        For Each kv As KeyValuePair(Of Integer, String) In Numerazioni
            If kv.Value = parti(0) Then Return kv.Key.ToString(Globalization.CultureInfo.InvariantCulture) & "|" & parti(1)
        Next
        Return ""
    End Function

    Private Shared Function StessiValori(a As Dictionary(Of String, Object), b As Dictionary(Of String, Object)) As Boolean
        If a.Count <> b.Count Then Return False
        For Each kv As KeyValuePair(Of String, Object) In a
            Dim v As Object = Nothing
            If Not b.TryGetValue(kv.Key, v) OrElse Not WGEoProp.Uguali(kv.Value, v) Then Return False
        Next
        Return True
    End Function

    ' Dove comincia (in caratteri) il run in posizione "indice" del paragrafo.
    Private Function PosInizioRun(par As WGEoNodo, indice As Integer) As Integer
        Dim n As Integer = 0
        Dim tutti As List(Of WGEoNodo) = RunDelParagrafo(par)
        For k As Integer = 0 To Math.Min(indice, tutti.Count) - 1
            n += CaratteriRun(tutti(k))
        Next
        Return n
    End Function

    ' Le proprietà che aveva nell'ultima versione sincronizzata il testo che ora sta alla posizione "pos" del paragrafo voluto. Nothing se il
    ' testo è nuovo; le proprietà standard se il paragrafo è nuovo.
    Private Shared Function ProprietaPrima(prima As DocParagraph, voluto As DocParagraph, pos As Integer) As Dictionary(Of String, Object)
        If prima Is Nothing Then Return WGEoProp.DaRun(New DocRun())
        Dim tv As String = voluto.GetText()
        Dim tp As String = prima.GetText()
        Dim inizio, fineP, fineV As Integer
        WGTestoParagrafo.Differenza(tp, tv, inizio, fineP, fineV)
        Dim posPrima As Integer
        If pos < inizio Then
            posPrima = pos
        ElseIf pos >= fineV Then
            posPrima = pos - (fineV - fineP)
        Else
            Return Nothing
        End If
        Dim p As Integer = 0
        For Each r As DocRun In prima.Runs
            If r Is Nothing OrElse r.IsImage OrElse r.Text Is Nothing Then Continue For
            If posPrima >= p AndAlso posPrima < p + r.Text.Length Then Return WGEoProp.DaRun(r)
            p += r.Text.Length
        Next
        Return Nothing
    End Function

    ' Il tipo di modifica da usare per aggiungere o togliere voci nel contenitore indicato.
    Private Function TipoVoce(idContenitore As String, aggiungi As Boolean) As Integer
        If idContenitore = WGEuroOfficeCodec.IdDocumento Then Return WGEuroOfficeCodec.TipoElencoDocumento(aggiungi)
        Return WGEuroOfficeCodec.TipoElencoContenuto(aggiungi)
    End Function

    ' Un paragrafo nuovo con il testo indicato, in posizione "posizione" del contenitore (il corpo del documento o il contenuto di una cella).
    Public Function NuovoParagrafo(idContenitore As String, posizione As Integer, testo As String, res As WGEoModifichePronte) As String
        Dim el As WGEoNodo = ElencoDi(idContenitore)
        If el Is Nothing Then Return ""
        Dim idPr As String = NuovoId()
        Dim idFinale As String = NuovoId()
        Dim idPar As String = NuovoId()
        res.Cambi.Add(WGEuroOfficeCodec.CreaProprieta(idPr))
        res.Cambi.Add(WGEuroOfficeCodec.CreaRun(idFinale, ""))
        res.Cambi.Add(WGEuroOfficeCodec.SegnoDiParagrafo(idFinale))
        res.Cambi.Add(WGEuroOfficeCodec.CreaParagrafo(idPar, idPr, New List(Of String) From {idFinale}, _caso.Next(1, Integer.MaxValue)))
        Dim idTesto As String = NuovoId()
        Dim elementi As List(Of WGEoElemento) = WGEuroOfficeCodec.ElementiDaTesto(testo)
        res.Cambi.Add(WGEuroOfficeCodec.CreaRun(idTesto, idPar))
        If elementi.Count > 0 Then
            res.Cambi.Add(WGEuroOfficeCodec.InserisciInRun(idTesto, 0, elementi))
        End If
        res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(idPar, True, WGEuroOfficeCodec.TipoParagrafoAggiungi, 0, idTesto))
        res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(idContenitore, True, TipoVoce(idContenitore, True), posizione, idPar))
        Dim idElenco As String = el.Id
        res.Esegui(Sub()
                           Dim nf As New WGEoNodo()
                           nf.Id = idFinale
                           nf.Tipo = WGEoTipoNodo.Run
                           nf.Padre = idPar
                           nf.Elementi.Add(New WGEoElemento(WGEuroOfficeCodec.ElFineParagrafo, 0))
                           Aggiungi(nf)
                           Dim np As New WGEoNodo()
                           np.Id = idPar
                           np.Tipo = WGEoTipoNodo.Paragrafo
                           np.Padre = idElenco
                           Dim nt As New WGEoNodo()
                           nt.Id = idTesto
                           nt.Tipo = WGEoTipoNodo.Run
                           nt.Padre = idPar
                           If elementi.Count > 0 Then nt.Elementi.AddRange(elementi)
                           Aggiungi(nt)
                           np.Contenuto.Add(idTesto)
                           np.Contenuto.Add(idFinale)
                           Aggiungi(np)
                           Dim contenitore As WGEoNodo = Nodo(idElenco)
                           contenitore.Contenuto.Insert(Math.Min(posizione, contenitore.Contenuto.Count), idPar)
                       End Sub)
        Return idPar
    End Function

    ' Crea gli oggetti di una cella vuota (con un paragrafo vuoto); larghezza in millimetri (0 = non impostata). Restituisce l'identificatore della cella.
    Private Function CreaOggettiCella(idRiga As String, larghezzaMm As Double, res As WGEoModifichePronte, nuoviNodi As List(Of WGEoNodo)) As String
        Dim idPr As String = NuovoId()
        Dim idFinale As String = NuovoId()
        Dim idPar As String = NuovoId()
        Dim idVuoto As String = NuovoId()
        Dim idDc As String = NuovoId()
        Dim idCella As String = NuovoId()
        res.Cambi.Add(WGEuroOfficeCodec.CreaProprieta(idPr))
        res.Cambi.Add(WGEuroOfficeCodec.CreaRun(idFinale, ""))
        res.Cambi.Add(WGEuroOfficeCodec.SegnoDiParagrafo(idFinale))
        res.Cambi.Add(WGEuroOfficeCodec.CreaParagrafo(idPar, idPr, New List(Of String) From {idFinale}, _caso.Next(1, Integer.MaxValue)))
        res.Cambi.Add(WGEuroOfficeCodec.CreaRun(idVuoto, idPar))
        res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(idPar, True, WGEuroOfficeCodec.TipoParagrafoAggiungi, 0, idVuoto))
        res.Cambi.Add(WGEuroOfficeCodec.CreaContenutoCella(idDc, idCella, New List(Of String) From {idPar}))
        res.Cambi.Add(WGEuroOfficeCodec.CreaCella(idCella, idDc, larghezzaMm))
        Dim nf As New WGEoNodo()
        nf.Id = idFinale
        nf.Tipo = WGEoTipoNodo.Run
        nf.Padre = idPar
        nf.Elementi.Add(New WGEoElemento(WGEuroOfficeCodec.ElFineParagrafo, 0))
        Dim nv As New WGEoNodo()
        nv.Id = idVuoto
        nv.Tipo = WGEoTipoNodo.Run
        nv.Padre = idPar
        Dim np As New WGEoNodo()
        np.Id = idPar
        np.Tipo = WGEoTipoNodo.Paragrafo
        np.Padre = idCella
        np.Contenuto.Add(idVuoto)
        np.Contenuto.Add(idFinale)
        Dim nc As New WGEoNodo()
        nc.Id = idCella
        nc.Tipo = WGEoTipoNodo.Cella
        nc.IdContenitore = idDc
        nc.Padre = idRiga
        nc.Contenuto.Add(idPar)
        nuoviNodi.AddRange({nf, nv, np, nc})
        Return idCella
    End Function

    ' Crea gli oggetti di una riga con "celle" celle vuote (un paragrafo vuoto in ognuna); larghezze in millimetri (0 = non impostata).
    Private Function CreaOggettiRiga(idTabella As String, celle As Integer, larghezze As List(Of Double), res As WGEoModifichePronte) As WGEoNodo
        Dim idRiga As String = NuovoId()
        Dim riga As New WGEoNodo()
        riga.Id = idRiga
        riga.Tipo = WGEoTipoNodo.Riga
        riga.Padre = idTabella
        Dim idCelle As New List(Of String)
        Dim nuoviNodi As New List(Of WGEoNodo)
        For c As Integer = 0 To celle - 1
            Dim idCella As String = CreaOggettiCella(idRiga, If(larghezze IsNot Nothing AndAlso c < larghezze.Count, larghezze(c), 0), res, nuoviNodi)
            idCelle.Add(idCella)
            riga.Contenuto.Add(idCella)
        Next
        res.Cambi.Add(WGEuroOfficeCodec.CreaRiga(idRiga, idCelle))
        For Each n As WGEoNodo In nuoviNodi
            Aggiungi(n)
        Next
        Aggiungi(riga)
        Return riga
    End Function

    ' La griglia delle colonne della tabella (centomillesimi di millimetro), se si conosce.
    Private Shared Function GrigliaDi(tab As WGEoNodo) As List(Of Integer)
        Dim o As Object = Nothing
        If tab.Props.TryGetValue("grid", o) AndAlso TypeOf o Is List(Of Integer) Then Return DirectCast(o, List(Of Integer))
        Return Nothing
    End Function

    ''' <summary>Una colonna nuova nella tabella, in posizione "posizione": una cella vuota in ogni riga. Restituisce falso se la tabella non c'è.</summary>
    Public Function NuovaColonna(idTabella As String, posizione As Integer, res As WGEoModifichePronte) As Boolean
        Dim tab As WGEoNodo = Nodo(idTabella)
        If tab Is Nothing OrElse tab.Tipo <> WGEoTipoNodo.Tabella Then Return False
        Dim vecchia As List(Of Integer) = GrigliaDi(tab)
        Dim larg As Integer = 5291666
        If vecchia IsNot Nothing AndAlso vecchia.Count > 0 Then larg = vecchia(Math.Min(Math.Max(posizione - 1, 0), vecchia.Count - 1))
        For Each idRiga As String In tab.Contenuto.ToList()
            Dim riga As WGEoNodo = Nodo(idRiga)
            If riga Is Nothing Then Continue For
            Dim nuovi As New List(Of WGEoNodo)
            Dim idCella As String = CreaOggettiCella(idRiga, 0, res, nuovi)
            Dim pos As Integer = Math.Min(Math.Max(posizione, 0), riga.Contenuto.Count)
            res.Cambi.Add(WGEuroOfficeCodec.CellaDiRiga(idRiga, True, pos, idCella))
            res.Cambi.Add(WGEuroOfficeCodec.LarghezzaCella(idCella, larg))
            For Each n As WGEoNodo In nuovi
                Aggiungi(n)
            Next
            riga.Contenuto.Insert(pos, idCella)
        Next
        If vecchia IsNot Nothing Then
            Dim nuova As New List(Of Integer)(vecchia)
            nuova.Insert(Math.Min(Math.Max(posizione, 0), nuova.Count), larg)
            res.Cambi.Add(WGEuroOfficeCodec.GrigliaTabella(idTabella, nuova, vecchia))
            tab.Props("grid") = nuova
        End If
        Return True
    End Function

    ''' <summary>Toglie la colonna in posizione "posizione" dalla tabella: la cella di ogni riga.</summary>
    Public Function RimuoviColonna(idTabella As String, posizione As Integer, res As WGEoModifichePronte) As Boolean
        Dim tab As WGEoNodo = Nodo(idTabella)
        If tab Is Nothing OrElse tab.Tipo <> WGEoTipoNodo.Tabella Then Return False
        Dim vecchia As List(Of Integer) = GrigliaDi(tab)
        For Each idRiga As String In tab.Contenuto.ToList()
            Dim riga As WGEoNodo = Nodo(idRiga)
            If riga Is Nothing OrElse posizione < 0 OrElse posizione >= riga.Contenuto.Count Then Continue For
            res.Cambi.Add(WGEuroOfficeCodec.CellaDiRiga(idRiga, False, posizione, riga.Contenuto(posizione)))
            riga.Contenuto.RemoveAt(posizione)
        Next
        If vecchia IsNot Nothing AndAlso posizione >= 0 AndAlso posizione < vecchia.Count Then
            Dim nuova As New List(Of Integer)(vecchia)
            nuova.RemoveAt(posizione)
            res.Cambi.Add(WGEuroOfficeCodec.GrigliaTabella(idTabella, nuova, vecchia))
            tab.Props("grid") = nuova
        End If
        Return True
    End Function

    ' Una riga nuova nella tabella, con "celle" celle vuote, in posizione "posizione". Restituisce la riga.
    Public Function NuovaRiga(idTabella As String, posizione As Integer, celle As Integer, res As WGEoModifichePronte) As WGEoNodo
        Dim tab As WGEoNodo = Nodo(idTabella)
        If tab Is Nothing OrElse tab.Tipo <> WGEoTipoNodo.Tabella Then Return Nothing
        Dim riga As WGEoNodo = CreaOggettiRiga(idTabella, celle, Nothing, res)
        res.Cambi.Add(WGEuroOfficeCodec.RigaTabella(idTabella, True, posizione, riga.Id))
        tab.Contenuto.Insert(Math.Min(posizione, tab.Contenuto.Count), riga.Id)
        Return riga
    End Function

    ' Una tabella nuova con "righe" righe di "larghezze.Count" celle vuote, nel contenitore indicato (il corpo del documento), in posizione
    ' "posizione". Restituisce la tabella.
    Public Function NuovaTabella(idContenitore As String, posizione As Integer, righe As Integer, larghezze As List(Of Double), res As WGEoModifichePronte) As WGEoNodo
        Dim el As WGEoNodo = ElencoDi(idContenitore)
        If el Is Nothing Then Return Nothing
        Dim idTabella As String = NuovoId()
        Dim tab As New WGEoNodo()
        tab.Id = idTabella
        tab.Tipo = WGEoTipoNodo.Tabella
        tab.Padre = idContenitore
        Dim idRighe As New List(Of String)
        For r As Integer = 0 To righe - 1
            Dim riga As WGEoNodo = CreaOggettiRiga(idTabella, larghezze.Count, larghezze, res)
            riga.Padre = idTabella
            idRighe.Add(riga.Id)
            tab.Contenuto.Add(riga.Id)
        Next
        res.Cambi.Add(WGEuroOfficeCodec.CreaTabella(idTabella, larghezze, idRighe))
        tab.Props("grid") = larghezze.Select(Function(g) WGEuroOfficeCodec.MmInUnita(g)).ToList()
        res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(idContenitore, True, TipoVoce(idContenitore, True), posizione, idTabella))
        Aggiungi(tab)
        el.Contenuto.Insert(Math.Min(posizione, el.Contenuto.Count), idTabella)
        Return tab
    End Function

    ' Toglie una riga dalla tabella.
    Public Sub RimuoviRiga(idTabella As String, posizione As Integer, idRiga As String, res As WGEoModifichePronte)
        Dim tab As WGEoNodo = Nodo(idTabella)
        If tab Is Nothing Then Return
        res.Cambi.Add(WGEuroOfficeCodec.RigaTabella(idTabella, False, posizione, idRiga))
        tab.Contenuto.Remove(idRiga)
    End Sub

    ' Toglie un paragrafo (o un'altra voce) dal contenitore.
    Public Sub RimuoviVoce(idContenitore As String, posizione As Integer, idVoce As String, res As WGEoModifichePronte)
        Dim el As WGEoNodo = ElencoDi(idContenitore)
        If el Is Nothing Then Return
        res.Cambi.Add(WGEuroOfficeCodec.VoceElenco(idContenitore, False, TipoVoce(idContenitore, False), posizione, idVoce))
        Dim idElenco As String = el.Id
        res.Esegui(Sub()
                           Dim contenitore As WGEoNodo = Nodo(idElenco)
                           Dim p As Integer = contenitore.Contenuto.IndexOf(idVoce)
                           If p >= 0 Then contenitore.Contenuto.RemoveAt(p)
                       End Sub)
    End Sub

    ' Il contenitore da usare nelle modifiche per l'elenco dei paragrafi di una cella.
    Public Function IdContenitoreCella(idCella As String) As String
        Dim c As WGEoNodo = Nodo(idCella)
        If c Is Nothing Then Return ""
        Return c.IdContenitore
    End Function
End Class
