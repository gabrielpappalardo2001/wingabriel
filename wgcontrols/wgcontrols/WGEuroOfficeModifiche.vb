Imports System.Collections.Generic
Imports System.IO
Imports System.Text

' Un elemento dentro un run di testo (un carattere, uno spazio, una tabulazione, un a capo forzato).
Friend Structure WGEoElemento
    Public Tipo As Integer
    Public Valore As Integer
    Public Sub New(tipo As Integer, valore As Integer)
        Me.Tipo = tipo
        Me.Valore = valore
    End Sub

    ' Il carattere che rappresenta nel testo di WinGabriel.
    Public Function Carattere() As String
        Select Case Tipo
            Case WGEuroOfficeCodec.ElTesto, WGEuroOfficeCodec.ElSpazio
                Return Char.ConvertFromUtf32(Valore)
            Case WGEuroOfficeCodec.ElTabulazione
                Return vbTab
            Case WGEuroOfficeCodec.ElACapo
                Return If(Valore = 1, ControlChars.Lf, "")
        End Select
        Return ""
    End Function
End Structure

Friend Enum WGEoCategoria
    ' Non si sa cosa sia: la sessione non è più allineata.
    Sconosciuta = 0
    ' Elementi aggiunti o tolti in un run.
    TestoRun = 1
    ' Voci aggiunte o tolte in un elenco (corpo del documento, cella, paragrafo).
    Elenco = 2
    ' Creazione di un oggetto (paragrafo, run, proprietà).
    Creazione = 3
    ' Cambia solo l'aspetto: si ignora.
    Aspetto = 4
    ' Cambia una proprietà di formattazione di un run o di un paragrafo.
    Formato = 5
    ' Nuova griglia delle colonne di una tabella (si tiene a mente per le colonne aggiunte o tolte da WinGabriel).
    Griglia = 6
End Enum

' Una modifica del documento come la manda il server.
Friend NotInheritable Class WGEoCambio
    ' Identificatore dell'oggetto a cui si applica.
    Public Property IdClasse As String = ""
    Public Property Tipo As Integer = 0
    Public Property Categoria As WGEoCategoria = WGEoCategoria.Sconosciuta
    Public Property Aggiunta As Boolean = False
    Public ReadOnly Posizioni As New List(Of Integer)
    ' TestoRun: gli elementi.
    Public ReadOnly Elementi As New List(Of WGEoElemento)
    ' Elenco: gli identificatori aggiunti o tolti.
    Public ReadOnly Ids As New List(Of String)
    ' Creazione: identificatore, tipo di oggetto e dati ancora da leggere.
    Public Property NuovoId As String = ""
    Public Property TipoOggetto As Integer = 0
    Public Property Dati As Byte() = Nothing
    ' Formato: la proprietà e il suo nuovo valore (Nothing = non impostata).
    Public Property Prop As String = ""
    Public Property Valore As Object = Nothing
End Class

' Scrittura e lettura delle modifiche nel formato dell'editor online: ogni modifica è una stringa "lunghezza;dati in base64" e i dati sono
' numeri a 32 bit (little endian), valori sì/no di un byte e testi in UTF-16 preceduti dalla lunghezza in byte.
Friend NotInheritable Class WGEuroOfficeCodec
    Public Const TipoRegistroAggiungi As Integer = &H10001
    Public Const TipoDocumentoAggiungi As Integer = &H20001
    Public Const TipoDocumentoRimuovi As Integer = &H20002
    Public Const TipoParagrafoAggiungi As Integer = &H30001
    Public Const TipoParagrafoRimuovi As Integer = &H30002
    Public Const TipoContenutoAggiungi As Integer = &HC0001
    Public Const TipoContenutoRimuovi As Integer = &HC0002
    Public Const TipoCollegamentoValore As Integer = &H150001
    Public Const TipoCollegamentoAggiungi As Integer = &H150003
    Public Const TipoCollegamentoRimuovi As Integer = &H150004
    Public Const TipoCollegamentoAncora As Integer = &H150005
    Public Const OggettoCollegamento As Integer = &H150000
    Public Const TipoRunAggiungi As Integer = &H1C0001
    Public Const TipoRunRimuovi As Integer = &H1C0002

    Public Const OggettoParagrafo As Integer = &H30000
    Public Const OggettoRun As Integer = &H1C0000
    Public Const OggettoProprieta As Integer = &H40000
    Public Const OggettoContenutoCella As Integer = &HC0000
    Public Const OggettoCella As Integer = &HB0000
    Public Const OggettoRiga As Integer = &HA0000
    Public Const OggettoTabella As Integer = &H90000
    Public Const TipoTabellaAggiungiRiga As Integer = &H9000D
    Public Const TipoTabellaRimuoviRiga As Integer = &H9000E
    Public Const TipoGrigliaTabella As Integer = &H9000F
    Public Const TipoRigaAggiungiCella As Integer = &HA0005
    Public Const TipoRigaRimuoviCella As Integer = &HA0006
    Public Const TipoLarghezzaCella As Integer = &HB000A

    Public Const ElTesto As Integer = &H1
    Public Const ElSpazio As Integer = &H2
    Public Const ElFineParagrafo As Integer = &H4
    Public Const ElACapo As Integer = &H10
    Public Const ElTabulazione As Integer = &H15
    ' Un disegno (immagine) dentro un run: per il testo non conta.
    Public Const ElDisegno As Integer = &H16

    Public Const IdDocumento As String = "2"
    ' Lo stile di tabella dell'editor online (un oggetto creato all'apertura: lo stesso nei documenti di questa versione del server).
    Public Const StileTabellaPredefinito As String = "12"
    Private Const IdRegistro As String = "1"
    Private Const AcapoRiga As Integer = 1
    Public Const AcapoPagina As Integer = 2
    Private Const TipoRunInterno As Integer = &H27
    Private Const ColoreAltri As Integer = 3

    ' Proprietà di testo e di paragrafo vuote, come le scrive l'editor per un paragrafo nuovo.
    Private Shared ReadOnly ProprietaTesto As Byte() = {&H0, &H80, &H20, &H0, &H0, &H0, &H0, &H0, &H0, &H0, &H0, &H0}
    Private Shared ReadOnly ProprietaParagrafo As Byte() = {&H42, &H0, &H0, &H0, &H0, &H0, &H0, &H0, &H0, &H0, &H0, &H0}

    ' I caratteri che l'editor considera spazi (il resto è testo).
    Public Shared Function EUnoSpazio(punto As Integer) As Boolean
        Select Case punto
            Case &HA, &H20, &H2002, &H2003, &H2005, &H3000, &HFEFF
                Return True
        End Select
        Return False
    End Function

    ' Gli elementi che corrispondono a un testo di WinGabriel (Tab e Lf diventano tabulazione e a capo forzato).
    Public Shared Function ElementiDaTesto(testo As String) As List(Of WGEoElemento)
        Dim res As New List(Of WGEoElemento)
        Dim i As Integer = 0
        While i < testo.Length
            Dim punto As Integer
            If Char.IsHighSurrogate(testo(i)) AndAlso i + 1 < testo.Length AndAlso Char.IsLowSurrogate(testo(i + 1)) Then
                punto = Char.ConvertToUtf32(testo(i), testo(i + 1))
                i += 2
            Else
                punto = AscW(testo(i))
                i += 1
            End If
            If punto = 9 Then
                res.Add(New WGEoElemento(ElTabulazione, 0))
            ElseIf punto = 10 Then
                res.Add(New WGEoElemento(ElACapo, AcapoRiga))
            ElseIf EUnoSpazio(punto) Then
                res.Add(New WGEoElemento(ElSpazio, punto))
            Else
                res.Add(New WGEoElemento(ElTesto, punto))
            End If
        End While
        Return res
    End Function

    Private NotInheritable Class Scrittore
        Private ReadOnly _b As New List(Of Byte)
        Public Sub Lungo(v As Integer)
            _b.Add(CByte(v And &HFF))
            _b.Add(CByte((v >> 8) And &HFF))
            _b.Add(CByte((v >> 16) And &HFF))
            _b.Add(CByte((v >> 24) And &HFF))
        End Sub
        Public Sub Vero(v As Boolean)
            _b.Add(If(v, CByte(1), CByte(0)))
        End Sub
        Public Sub Testo(t As String)
            Lungo(t.Length * 2)
            For Each c As Char In t
                Dim v As Integer = AscW(c) And &HFFFF
                _b.Add(CByte(v And &HFF))
                _b.Add(CByte((v >> 8) And &HFF))
            Next
        End Sub
        Public Sub Byte_(d As Byte())
            _b.AddRange(d)
        End Sub
        Public Function Dati() As Byte()
            Return _b.ToArray()
        End Function
    End Class

    Friend NotInheritable Class Lettore
        Private ReadOnly _d As Byte()
        Public Posizione As Integer = 0
        Public Sub New(dati As Byte(), Optional da As Integer = 0)
            _d = dati
            Posizione = da
        End Sub
        Public ReadOnly Property Resto As Integer
            Get
                Return _d.Length - Posizione
            End Get
        End Property
        Public Function Lungo() As Integer
            If Posizione + 4 > _d.Length Then Throw New InvalidDataException("dati finiti")
            Dim v As Integer = _d(Posizione) Or (CInt(_d(Posizione + 1)) << 8) Or (CInt(_d(Posizione + 2)) << 16) Or (CInt(_d(Posizione + 3)) << 24)
            Posizione += 4
            Return v
        End Function
        Public Function Byte_() As Integer
            If Posizione + 1 > _d.Length Then Throw New InvalidDataException("dati finiti")
            Dim v As Integer = _d(Posizione)
            Posizione += 1
            Return v
        End Function
        Public Function Vero() As Boolean
            If Posizione + 1 > _d.Length Then Throw New InvalidDataException("dati finiti")
            Dim v As Boolean = _d(Posizione) <> 0
            Posizione += 1
            Return v
        End Function
        Public Function Testo() As String
            Dim n As Integer = Lungo()
            If n < 0 OrElse n Mod 2 <> 0 OrElse Posizione + n > _d.Length Then Throw New InvalidDataException("testo non valido")
            Dim s As String = Encoding.Unicode.GetString(_d, Posizione, n)
            Posizione += n
            Return s
        End Function
        Public Function DaPosizione() As Byte()
            Dim r(_d.Length - Posizione - 1) As Byte
            Array.Copy(_d, Posizione, r, 0, r.Length)
            Return r
        End Function
    End Class

    Private Shared Sub ScriviElemento(w As Scrittore, e As WGEoElemento)
        w.Lungo(e.Tipo)
        Select Case e.Tipo
            Case ElTesto
                w.Lungo(e.Valore)
                w.Vero(e.Valore = &H2D OrElse e.Valore = &H2014)
            Case ElSpazio
                w.Lungo(e.Valore)
            Case ElTabulazione, ElFineParagrafo
                ' solo il tipo
            Case ElACapo
                w.Lungo(e.Valore)
                If e.Valore <> AcapoRiga Then w.Vero(True)
        End Select
    End Sub

    Private Shared Function Impacchetta(w As Scrittore) As String
        Dim dati As Byte() = w.Dati()
        Return dati.Length.ToString(Globalization.CultureInfo.InvariantCulture) & ";" & Convert.ToBase64String(dati)
    End Function

    ' ---------- Modifiche che l'editor online accetta ----------

    ' Aggiunge degli elementi in un run, a partire dalla posizione indicata.
    Public Shared Function InserisciInRun(idRun As String, posizione As Integer, elementi As List(Of WGEoElemento)) As String
        Dim w As New Scrittore()
        w.Testo(idRun)
        w.Lungo(TipoRunAggiungi)
        w.Lungo(elementi.Count)
        For i As Integer = 0 To elementi.Count - 1
            w.Lungo(posizione + i)
            ScriviElemento(w, elementi(i))
        Next
        w.Lungo(ColoreAltri)
        Return Impacchetta(w)
    End Function

    ' Toglie degli elementi da un run: l'editor scrive la stessa posizione per ogni elemento tolto perché li toglie uno alla volta da sinistra.
    Public Shared Function RimuoviDaRun(idRun As String, posizione As Integer, elementi As List(Of WGEoElemento)) As String
        Dim w As New Scrittore()
        w.Testo(idRun)
        w.Lungo(TipoRunRimuovi)
        w.Lungo(elementi.Count)
        For i As Integer = 0 To elementi.Count - 1
            w.Lungo(posizione)
            ScriviElemento(w, elementi(i))
        Next
        w.Lungo(ColoreAltri)
        Return Impacchetta(w)
    End Function

    ' Crea l'oggetto delle proprietà di testo di un paragrafo.
    Public Shared Function CreaProprieta(id As String) As String
        Dim w As New Scrittore()
        w.Testo(IdRegistro)
        w.Lungo(TipoRegistroAggiungi)
        w.Testo(id)
        w.Lungo(OggettoProprieta)
        w.Lungo(3)
        w.Testo(id)
        w.Byte_(ProprietaTesto)
        Return Impacchetta(w)
    End Function

    ' Crea un run vuoto dentro il paragrafo indicato ("" se il paragrafo non esiste ancora).
    Public Shared Function CreaRun(id As String, idParagrafo As String) As String
        Dim w As New Scrittore()
        w.Testo(IdRegistro)
        w.Lungo(TipoRegistroAggiungi)
        w.Testo(id)
        w.Lungo(OggettoRun)
        w.Lungo(TipoRunInterno)
        w.Testo(id)
        w.Testo(idParagrafo)
        w.Byte_(ProprietaTesto)
        w.Vero(True)
        w.Lungo(0)
        Return Impacchetta(w)
    End Function

    ' Aggiunge a un run il segno di fine paragrafo.
    Public Shared Function SegnoDiParagrafo(idRun As String) As String
        Return InserisciInRun(idRun, 0, New List(Of WGEoElemento) From {New WGEoElemento(ElFineParagrafo, 0)})
    End Function

    ' Crea un paragrafo con i run indicati (l'ultimo è quello del segno di paragrafo).
    Public Shared Function CreaParagrafo(id As String, idProprieta As String, idRun As List(Of String), idCasuale As Integer) As String
        Dim w As New Scrittore()
        w.Testo(IdRegistro)
        w.Lungo(TipoRegistroAggiungi)
        w.Testo(id)
        w.Lungo(OggettoParagrafo)
        w.Testo(id)
        w.Byte_(ProprietaParagrafo)
        w.Testo(idProprieta)
        w.Lungo(idRun.Count)
        For Each r As String In idRun
            w.Testo(r)
        Next
        w.Lungo(3)
        w.Lungo(idCasuale)
        Return Impacchetta(w)
    End Function

    ' Il contenitore dei paragrafi di una cella, con i paragrafi indicati.
    Public Shared Function CreaContenutoCella(id As String, idCella As String, idParagrafi As List(Of String)) As String
        Dim w As New Scrittore()
        w.Testo(IdRegistro)
        w.Lungo(TipoRegistroAggiungi)
        w.Testo(id)
        w.Lungo(OggettoContenutoCella)
        w.Testo(id)
        w.Lungo(0)
        w.Testo(idCella)
        w.Vero(False)
        w.Vero(False)
        w.Vero(True)
        w.Vero(False)
        w.Lungo(idParagrafi.Count)
        For Each p As String In idParagrafi
            w.Testo(p)
        Next
        Return Impacchetta(w)
    End Function

    Public Shared Function CreaCella(id As String, idContenuto As String, Optional larghezzaMm As Double = 0) As String
        Dim w As New Scrittore()
        w.Testo(IdRegistro)
        w.Lungo(TipoRegistroAggiungi)
        w.Testo(id)
        w.Lungo(OggettoCella)
        w.Testo(id)
        If larghezzaMm > 0 Then
            w.Lungo(&H1000)
            w.Lungo(CInt(Math.Round(larghezzaMm * 100000.0)))
            w.Lungo(1)
        Else
            w.Lungo(0)
        End If
        w.Testo(idContenuto)
        Return Impacchetta(w)
    End Function

    ' Una tabella con le righe indicate; griglia: le larghezze delle colonne in millimetri.
    Public Shared Function CreaTabella(id As String, griglia As List(Of Double), idRighe As List(Of String)) As String
        Dim w As New Scrittore()
        w.Testo(IdRegistro)
        w.Lungo(TipoRegistroAggiungi)
        w.Testo(id)
        w.Lungo(OggettoTabella)
        w.Lungo(2)
        w.Testo(id)
        w.Testo(StileTabellaPredefinito)
        w.Vero(True)
        w.Lungo(griglia.Count)
        For Each g As Double In griglia
            w.Lungo(CInt(Math.Round(g * 100000.0)))
        Next
        ' Come la registra l'editor per una tabella con stile: ventidue byte a zero, uno, nove a zero.
        w.Byte_(New Byte(20) {})
        w.Byte_(New Byte() {0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0})
        w.Lungo(idRighe.Count)
        For Each r As String In idRighe
            w.Testo(r)
        Next
        w.Vero(False)
        w.Vero(False)
        Return Impacchetta(w)
    End Function

    Public Shared Function CreaRiga(id As String, idCelle As List(Of String)) As String
        Dim w As New Scrittore()
        w.Testo(IdRegistro)
        w.Lungo(TipoRegistroAggiungi)
        w.Testo(id)
        w.Lungo(OggettoRiga)
        w.Testo(id)
        w.Lungo(0)
        w.Lungo(idCelle.Count)
        For Each c As String In idCelle
            w.Testo(c)
        Next
        w.Byte_(New Byte(24) {})
        Return Impacchetta(w)
    End Function

    ' Crea un collegamento vuoto.
    Public Shared Function CreaCollegamento(id As String) As String
        Dim w As New Scrittore()
        w.Testo(IdRegistro)
        w.Lungo(TipoRegistroAggiungi)
        w.Testo(id)
        w.Lungo(OggettoCollegamento)
        w.Testo(id)
        w.Testo("")
        w.Testo("")
        w.Lungo(0)
        w.Testo("")
        Return Impacchetta(w)
    End Function

    ' Imposta l'indirizzo di un collegamento.
    Public Shared Function ValoreCollegamento(id As String, nuovo As String, vecchio As String) As String
        Dim w As New Scrittore()
        w.Testo(id)
        w.Lungo(TipoCollegamentoValore)
        w.Testo(nuovo)
        w.Testo(vecchio)
        Return Impacchetta(w)
    End Function

    ' Aggiunge o toglie una cella di una riga (una colonna nuova o tolta in una tabella).
    Public Shared Function CellaDiRiga(idRiga As String, aggiungi As Boolean, posizione As Integer, idCella As String) As String
        Return VoceElenco(idRiga, aggiungi, If(aggiungi, TipoRigaAggiungiCella, TipoRigaRimuoviCella), posizione, idCella)
    End Function

    ' La larghezza di una cella nuova (in centomillesimi di millimetro), come la scrive l'editor: nessun valore prima, quello nuovo dopo.
    Public Shared Function LarghezzaCella(idCella As String, unita As Integer) As String
        Dim w As New Scrittore()
        w.Testo(idCella)
        w.Lungo(TipoLarghezzaCella)
        w.Lungo(4)
        w.Lungo(unita)
        w.Lungo(1)
        Return Impacchetta(w)
    End Function

    ' Le colonne di una tabella: la griglia nuova e, di seguito, quella di prima.
    Public Shared Function GrigliaTabella(idTabella As String, nuova As List(Of Integer), vecchia As List(Of Integer)) As String
        Dim w As New Scrittore()
        w.Testo(idTabella)
        w.Lungo(TipoGrigliaTabella)
        w.Lungo(nuova.Count)
        For Each g As Integer In nuova
            w.Lungo(g)
        Next
        w.Lungo(vecchia.Count)
        For Each g As Integer In vecchia
            w.Lungo(g)
        Next
        Return Impacchetta(w)
    End Function

    ' Millimetri nell'unità dell'editor (centomillesimi di millimetro).
    Public Shared Function MmInUnita(mm As Double) As Integer
        Return CInt(Math.Round(mm * 100000.0))
    End Function

    ' Aggiunge o toglie una riga di una tabella.
    Public Shared Function RigaTabella(idTabella As String, aggiungi As Boolean, posizione As Integer, idRiga As String) As String
        Return VoceElenco(idTabella, aggiungi, If(aggiungi, TipoTabellaAggiungiRiga, TipoTabellaRimuoviRiga), posizione, idRiga)
    End Function

    Private Shared Function TipoElenco(idContenitore As String, aggiungi As Boolean, contenitoreDocumento As Boolean, contenitoreParagrafo As Boolean) As Integer
        If contenitoreParagrafo Then Return If(aggiungi, TipoParagrafoAggiungi, TipoParagrafoRimuovi)
        If contenitoreDocumento Then Return If(aggiungi, TipoDocumentoAggiungi, TipoDocumentoRimuovi)
        Return If(aggiungi, TipoContenutoAggiungi, TipoContenutoRimuovi)
    End Function

    ' Aggiunge o toglie una voce in un elenco: il corpo del documento, il contenuto di una cella o i run di un paragrafo.
    Public Shared Function VoceElenco(idContenitore As String, aggiungi As Boolean, tipoContenitore As Integer, posizione As Integer, idVoce As String) As String
        Dim w As New Scrittore()
        w.Testo(idContenitore)
        w.Lungo(tipoContenitore)
        w.Lungo(1)
        w.Lungo(posizione)
        w.Testo(idVoce)
        w.Lungo(0)
        Return Impacchetta(w)
    End Function

    Public Shared Function TipoElencoDocumento(aggiungi As Boolean) As Integer
        Return If(aggiungi, TipoDocumentoAggiungi, TipoDocumentoRimuovi)
    End Function

    Public Shared Function TipoElencoContenuto(aggiungi As Boolean) As Integer
        Return If(aggiungi, TipoContenutoAggiungi, TipoContenutoRimuovi)
    End Function

    Public Shared Function TipoElencoParagrafo(aggiungi As Boolean) As Integer
        Return If(aggiungi, TipoParagrafoAggiungi, TipoParagrafoRimuovi)
    End Function

    ' ---------- Modifiche degli altri ----------

    ' Interpreta una modifica ("lunghezza;base64").
    Public Shared Function Decodifica(cambio As String) As WGEoCambio
        Dim res As New WGEoCambio()
        Try
            Dim sep As Integer = cambio.IndexOf(";"c)
            If sep < 0 Then Return res
            Dim dati As Byte() = Convert.FromBase64String(cambio.Substring(sep + 1))
            Dim r As New Lettore(dati)
            res.IdClasse = r.Testo()
            res.Tipo = r.Lungo()
            Select Case res.Tipo
                Case TipoRunAggiungi, TipoRunRimuovi
                    LeggiTestoRun(r, res)
                Case TipoDocumentoAggiungi, TipoDocumentoRimuovi, TipoContenutoAggiungi, TipoContenutoRimuovi, TipoParagrafoAggiungi, TipoParagrafoRimuovi, TipoCollegamentoAggiungi, TipoCollegamentoRimuovi, TipoTabellaAggiungiRiga, TipoTabellaRimuoviRiga, TipoRigaAggiungiCella, TipoRigaRimuoviCella
                    LeggiElenco(r, res)
                Case TipoRegistroAggiungi
                    res.NuovoId = r.Testo()
                    res.TipoOggetto = r.Lungo()
                    res.Dati = r.DaPosizione()
                    res.Categoria = WGEoCategoria.Creazione
                Case &H1C001D
                    LeggiTextPrCompleto(r, res)
                Case TipoGrigliaTabella
                    Dim nuova As New List(Of Integer)
                    Dim nn As Integer = r.Lungo()
                    If nn < 0 OrElse nn > 10000 Then
                        res.Categoria = WGEoCategoria.Sconosciuta
                    Else
                        For i As Integer = 1 To nn
                            nuova.Add(r.Lungo())
                        Next
                        res.Valore = nuova
                        res.Categoria = WGEoCategoria.Griglia
                    End If
                Case TipoCollegamentoValore
                    res.Prop = "href"
                    res.Valore = r.Testo()
                    res.Categoria = WGEoCategoria.Formato
                Case TipoCollegamentoAncora
                    Dim ancora As String = r.Testo()
                    res.Prop = "href"
                    res.Valore = If(ancora = "", "", "#" & ancora)
                    res.Categoria = WGEoCategoria.Formato
                Case Else
                    Dim def As WGEoDefProp = WGEoProp.PerRegistro(res.Tipo)
                    If def IsNot Nothing Then
                        LeggiProprieta(r, res, def)
                    Else
                        res.Categoria = If(SoloAspetto(res.Tipo), WGEoCategoria.Aspetto, WGEoCategoria.Sconosciuta)
                    End If
            End Select
        Catch ex As Exception
            Dim l As New Logger()
            l.ScriviLog("WGEuroOfficeCodec.Decodifica: " & ex.Message)
            res.Categoria = WGEoCategoria.Sconosciuta
        End Try
        Return res
    End Function

    ' Tipi di modifica che non toccano né il testo né la struttura: proprietà di paragrafi e run, segni per le modifiche in parallelo,
    ' descrizione del punto di annullamento.
    Private Shared Function SoloAspetto(tipo As Integer) As Boolean
        Dim classe As Integer = (tipo >> 16) And &HFFFF
        Dim numero As Integer = tipo And &HFFFF
        Select Case classe
            Case 28, 3, 2, 12
                Return numero <> 1 AndAlso numero <> 2
            Case 4, 23, 24
                Return True
            Case 9, 10, 11
                ' Tabella, riga e cella: le proprietà (larghezze, bordi, sfondo, altezza) non cambiano il testo né la struttura. Aggiungere o togliere
                ' righe si riconosce a parte (elenco delle righe); le altre modifiche strutturali (celle di una riga, colonne) restano sconosciute.
                Return True
            Case 1
                Return numero <> 1
        End Select
        Return False
    End Function

    ' ---------- Proprietà di formattazione ----------

    ' Le modifiche che portano una proprietà di un run o di un paragrafo a un nuovo valore (Nothing = non impostata); vecchio è il valore
    ' di prima (serve solo ad annullare). Per il carattere sono quattro, una per ogni gruppo di caratteri.
    Public Shared Function Proprieta(idClasse As String, def As WGEoDefProp, nuovo As Object, vecchio As Object) As List(Of String)
        Dim res As New List(Of String)
        For Each registro As Integer In def.Registri
            Dim w As New Scrittore()
            w.Testo(idClasse)
            w.Lungo(registro)
            Select Case def.Tipo
                Case WGEoTipoProp.Booleano
                    Dim f As Integer = 1
                    If nuovo Is Nothing Then
                        f = f Or 2
                    ElseIf CBool(nuovo) Then
                        f = f Or 4
                    End If
                    If vecchio Is Nothing Then
                        f = f Or 8
                    ElseIf CBool(vecchio) Then
                        f = f Or 16
                    End If
                    w.Lungo(f)
                Case WGEoTipoProp.Decimale
                    w.Lungo(1 Or If(nuovo Is Nothing, 2, 0) Or If(vecchio Is Nothing, 4, 0))
                    If nuovo IsNot Nothing Then w.Lungo(CInt(Math.Round(CDbl(nuovo) * 100000.0)))
                    If vecchio IsNot Nothing Then w.Lungo(CInt(Math.Round(CDbl(vecchio) * 100000.0)))
                Case WGEoTipoProp.Intero
                    w.Lungo(1 Or If(nuovo Is Nothing, 2, 0) Or If(vecchio Is Nothing, 4, 0))
                    If nuovo IsNot Nothing Then w.Lungo(CInt(nuovo))
                    If vecchio IsNot Nothing Then w.Lungo(CInt(vecchio))
                Case WGEoTipoProp.Testo
                    w.Lungo(1 Or If(nuovo Is Nothing, 2, 0) Or If(vecchio Is Nothing, 4, 0))
                    If nuovo IsNot Nothing Then w.Testo(CStr(nuovo))
                    If vecchio IsNot Nothing Then w.Testo(CStr(vecchio))
                Case WGEoTipoProp.Colore
                    w.Lungo(1 Or If(nuovo Is Nothing, 2, 0) Or If(vecchio Is Nothing, 4, 0))
                    If nuovo IsNot Nothing Then ScriviColore(w, CInt(nuovo))
                    If vecchio IsNot Nothing Then ScriviColore(w, CInt(vecchio))
                Case WGEoTipoProp.Numerazione
                    Dim n As String = If(nuovo Is Nothing, "", CStr(nuovo))
                    Dim v As String = If(vecchio Is Nothing, "", CStr(vecchio))
                    w.Lungo(If(n = "", 2, 0) Or If(v = "", 4, 0))
                    If n <> "" Then ScriviNumerazione(w, n)
                    If v <> "" Then ScriviNumerazione(w, v)
                Case WGEoTipoProp.Evidenziatore
                    Dim f As Integer = 1
                    If nuovo Is Nothing Then
                        f = f Or 2
                    ElseIf CInt(nuovo) < 0 Then
                        f = f Or 4
                    End If
                    If vecchio Is Nothing Then
                        f = f Or 8
                    ElseIf CInt(vecchio) < 0 Then
                        f = f Or 16
                    End If
                    w.Lungo(f)
                    If nuovo IsNot Nothing AndAlso CInt(nuovo) >= 0 Then ScriviColore(w, CInt(nuovo))
                    If vecchio IsNot Nothing AndAlso CInt(vecchio) >= 0 Then ScriviColore(w, CInt(vecchio))
            End Select
            res.Add(Impacchetta(w))
        Next
        Return res
    End Function

    ' "identificatore|livello" come lo scrive l'editor: un byte a zero, l'identificatore, un byte a zero e il livello.
    Private Shared Sub ScriviNumerazione(w As Scrittore, valore As String)
        Dim parti As String() = valore.Split("|"c)
        w.Byte_(New Byte() {0})
        w.Testo(parti(0))
        w.Byte_(New Byte() {0, CByte(If(parti.Length > 1, Integer.Parse(parti(1), Globalization.CultureInfo.InvariantCulture), 0))})
    End Sub

    Private Shared Function LeggiNumerazione(r As Lettore) As String
        r.Byte_()
        Dim id As String = r.Testo()
        r.Byte_()
        Dim livello As Integer = r.Byte_()
        Return id & "|" & livello.ToString(Globalization.CultureInfo.InvariantCulture)
    End Function

    Private Shared Sub ScriviColore(w As Scrittore, rgb As Integer)
        w.Byte_(New Byte() {CByte((rgb >> 16) And &HFF), CByte((rgb >> 8) And &HFF), CByte(rgb And &HFF), CByte(0)})
    End Sub

    Private Shared Function LeggiColore(r As Lettore) As Integer
        Dim rr As Integer = r.Byte_()
        Dim g As Integer = r.Byte_()
        Dim b As Integer = r.Byte_()
        r.Vero()
        Return (rr << 16) Or (g << 8) Or b
    End Function

    Private Shared Sub LeggiProprieta(r As Lettore, res As WGEoCambio, def As WGEoDefProp)
        Dim f As Integer = r.Lungo()
        Dim nuovo As Object = Nothing
        Select Case def.Tipo
            Case WGEoTipoProp.Booleano
                If (f And 2) = 0 Then nuovo = ((f And 4) <> 0)
            Case WGEoTipoProp.Decimale
                If (f And 2) = 0 Then nuovo = r.Lungo() / 100000.0
            Case WGEoTipoProp.Intero
                If (f And 2) = 0 Then nuovo = r.Lungo()
            Case WGEoTipoProp.Testo
                If (f And 2) = 0 Then nuovo = r.Testo()
            Case WGEoTipoProp.Colore
                If (f And 2) = 0 Then nuovo = LeggiColore(r)
            Case WGEoTipoProp.Numerazione
                nuovo = ""
                If (f And 2) = 0 Then nuovo = LeggiNumerazione(r)
            Case WGEoTipoProp.Evidenziatore
                If (f And 2) = 0 Then
                    If (f And 4) <> 0 Then
                        nuovo = -1
                    Else
                        nuovo = LeggiColore(r)
                    End If
                End If
        End Select
        res.Prop = def.Nome
        res.Valore = nuovo
        res.Categoria = WGEoCategoria.Formato
    End Sub

    ' Sostituzione di tutte le proprietà di testo di un run: si leggono quelle che WinGabriel conosce, nell'ordine in cui le scrive l'editor,
    ' fino alla prima che non si sa leggere.
    Private Shared Sub LeggiTextPrCompleto(r As Lettore, res As WGEoCambio)
        Dim f As Integer = r.Lungo()
        Dim d As New Dictionary(Of String, Object)
        If (f And 2) = 0 Then
            Dim fl As Integer = r.Lungo()
            If (fl And 1) <> 0 Then d(WGEoProp.Grassetto) = r.Vero()
            If (fl And 2) <> 0 Then d(WGEoProp.Corsivo) = r.Vero()
            If (fl And 4) <> 0 Then d(WGEoProp.Sottolineato) = r.Vero()
            If (fl And 8) <> 0 Then d(WGEoProp.Barrato) = r.Vero()
            If (fl And 16) <> 0 Then d(WGEoProp.Carattere) = r.Testo()
            If (fl And 32) <> 0 Then d(WGEoProp.Grandezza) = r.Lungo() / 100000.0
            If (fl And 64) <> 0 Then d(WGEoProp.Colore) = LeggiColore(r)
            If (fl And 128) <> 0 Then d(WGEoProp.ApiceDeponente) = r.Lungo()
            If (fl And 256) = 0 Then
                If (fl And 512) <> 0 Then r.Testo()
                If (fl And 1024) <> 0 Then r.Lungo()
                If (fl And 2048) <> 0 Then r.Vero()
                If (fl And 4096) <> 0 Then d(WGEoProp.Maiuscolo) = r.Vero()
                If (fl And 8192) <> 0 Then d(WGEoProp.MaiuscolettoP) = r.Vero()
            End If
        End If
        res.Prop = "*"
        res.Valore = d
        res.Categoria = WGEoCategoria.Formato
    End Sub

    Private Shared Sub LeggiTestoRun(r As Lettore, res As WGEoCambio)
        res.Aggiunta = (res.Tipo = TipoRunAggiungi)
        Dim n As Integer = r.Lungo()
        If n < 0 OrElse n > 1000000 Then Return
        For i As Integer = 0 To n - 1
            Dim pos As Integer = r.Lungo()
            Dim e As WGEoElemento
            If Not LeggiElemento(r, e) Then Return
            res.Posizioni.Add(pos)
            res.Elementi.Add(e)
        Next
        res.Categoria = WGEoCategoria.TestoRun
    End Sub

    ' Legge un elemento di run. Falso se è di un tipo non gestito (immagini, campi...).
    Friend Shared Function LeggiElemento(r As Lettore, ByRef e As WGEoElemento) As Boolean
        Dim tipo As Integer = r.Lungo()
        Select Case tipo
            Case ElTesto
                Dim v As Integer = r.Lungo()
                r.Vero()
                e = New WGEoElemento(ElTesto, v)
            Case ElSpazio
                e = New WGEoElemento(ElSpazio, r.Lungo())
            Case ElTabulazione
                e = New WGEoElemento(ElTabulazione, 0)
            Case ElFineParagrafo
                e = New WGEoElemento(ElFineParagrafo, 0)
            Case ElACapo
                Dim t As Integer = r.Lungo()
                If t = AcapoPagina Then
                    r.Vero()
                ElseIf t <> AcapoRiga Then
                    Return False
                End If
                e = New WGEoElemento(ElACapo, t)
            Case Else
                Return False
        End Select
        Return True
    End Function

    Private Shared Sub LeggiElenco(r As Lettore, res As WGEoCambio)
        res.Aggiunta = (res.Tipo = TipoDocumentoAggiungi OrElse res.Tipo = TipoContenutoAggiungi OrElse res.Tipo = TipoParagrafoAggiungi OrElse res.Tipo = TipoCollegamentoAggiungi OrElse res.Tipo = TipoTabellaAggiungiRiga OrElse res.Tipo = TipoRigaAggiungiCella)
        Dim n As Integer = r.Lungo()
        If n < 0 OrElse n > 1000000 Then Return
        For i As Integer = 0 To n - 1
            res.Posizioni.Add(r.Lungo())
            res.Ids.Add(r.Testo())
        Next
        res.Categoria = WGEoCategoria.Elenco
    End Sub

    ' Legge i dati di un paragrafo creato da un altro utente: l'elenco dei suoi run. Le proprietà hanno lunghezza variabile, quindi si cerca il
    ' punto da cui il resto si legge esattamente fino alla fine come "id proprietà di testo, numero di run, id dei run, flag".
    Public Shared Function LeggiParagrafoCreato(dati As Byte()) As List(Of String)
        Try
            Dim r0 As New Lettore(dati)
            r0.Testo() ' identificatore del paragrafo
            Dim inizio As Integer = r0.Posizione
            For k As Integer = inizio To dati.Length - 12
                Dim r As New Lettore(dati, k)
                Try
                    Dim idPr As String = r.Testo()
                    If Not SembraId(idPr) Then Continue For
                    Dim n As Integer = r.Lungo()
                    If n < 0 OrElse n > 100000 Then Continue For
                    Dim ids As New List(Of String)
                    Dim ok As Boolean = True
                    For i As Integer = 0 To n - 1
                        Dim s As String = r.Testo()
                        If Not SembraId(s) Then
                            ok = False
                            Exit For
                        End If
                        ids.Add(s)
                    Next
                    If Not ok Then Continue For
                    Dim flag As Integer = r.Lungo()
                    If flag < 0 OrElse flag > 7 Then Continue For
                    If (flag And 2) <> 0 Then r.Lungo()
                    If (flag And 4) <> 0 Then r.Lungo()
                    If r.Resto = 0 Then Return ids
                Catch ex As InvalidDataException
                End Try
            Next
        Catch ex As Exception
            Dim l As New Logger()
            l.ScriviLog("WGEuroOfficeCodec.LeggiParagrafoCreato: " & ex.Message)
        End Try
        Return Nothing
    End Function

    ' Legge i dati di un run creato da un altro utente: i suoi elementi. Stesso metodo: si cerca il punto da cui
    ' "sì/no sulle informazioni di revisione, numero di elementi, elementi" si legge esattamente fino alla fine.
    Public Shared Function LeggiRunCreato(dati As Byte()) As List(Of WGEoElemento)
        Try
            Dim r0 As New Lettore(dati)
            r0.Lungo() ' tipo interno
            r0.Testo() ' identificatore
            r0.Testo() ' paragrafo
            Dim inizio As Integer = r0.Posizione
            For k As Integer = inizio To dati.Length - 5
                Dim r As New Lettore(dati, k)
                Try
                    If Not r.Vero() Then Continue For
                    Dim n As Integer = r.Lungo()
                    If n < 0 OrElse n > 1000000 Then Continue For
                    Dim lista As New List(Of WGEoElemento)
                    Dim ok As Boolean = True
                    For i As Integer = 0 To n - 1
                        Dim e As WGEoElemento
                        If Not LeggiElemento(r, e) Then
                            ok = False
                            Exit For
                        End If
                        lista.Add(e)
                    Next
                    If ok AndAlso r.Resto = 0 Then Return lista
                Catch ex As InvalidDataException
                End Try
            Next
        Catch ex As Exception
            Dim l As New Logger()
            l.ScriviLog("WGEuroOfficeCodec.LeggiRunCreato: " & ex.Message)
        End Try
        Return Nothing
    End Function

    ' Cerca nei dati, dalla posizione indicata, un elenco di identificatori ("numero, id, id, ...") che finisce a non più di restoMassimo byte dalla
    ' fine. Come per paragrafi e run, le proprietà hanno lunghezza variabile e il punto giusto si trova provando.
    Private Shared Function CercaElencoId(dati As Byte(), da As Integer, restoMassimo As Integer) As List(Of String)
        For k As Integer = da To dati.Length - 4
            Try
                Dim r As New Lettore(dati, k)
                Dim n As Integer = r.Lungo()
                If n < 1 OrElse n > 100000 Then Continue For
                Dim ids As New List(Of String)
                Dim ok As Boolean = True
                For i As Integer = 0 To n - 1
                    Dim s As String = r.Testo()
                    If Not SembraId(s) Then
                        ok = False
                        Exit For
                    End If
                    ids.Add(s)
                Next
                If ok AndAlso r.Resto <= restoMassimo Then Return ids
            Catch ex As Exception
                ' non è questo il punto
            End Try
        Next
        Return Nothing
    End Function

    ''' <summary>I paragrafi del contenitore di una cella creato da un altro utente.</summary>
    Public Shared Function LeggiContenutoCellaCreato(dati As Byte()) As List(Of String)
        Try
            Dim r0 As New Lettore(dati)
            r0.Testo() ' identificatore del contenitore
            Return CercaElencoId(dati, r0.Posizione, 0)
        Catch ex As Exception
            Dim l As New Logger()
            l.ScriviLog("WGEuroOfficeCodec.LeggiContenutoCellaCreato: " & ex.Message)
        End Try
        Return Nothing
    End Function

    ''' <summary>L'identificatore del contenitore dei paragrafi di una cella creata da un altro utente e la sua larghezza in millimetri (0 se non c'è).</summary>
    Public Shared Function LeggiCellaCreata(dati As Byte(), ByRef larghezzaMm As Double) As String
        larghezzaMm = 0
        Try
            Dim r0 As New Lettore(dati)
            r0.Testo() ' identificatore della cella
            Dim inizio As Integer = r0.Posizione
            ' Forma nota: flag (0, oppure 0x1000 seguito da larghezza e un numero), identificatore del contenitore.
            Try
                Dim r As New Lettore(dati, inizio)
                Dim flag As Integer = r.Lungo()
                Dim larg As Double = 0
                Dim conosciuto As Boolean = True
                If flag = &H1000 Then
                    larg = r.Lungo() / 100000.0
                    r.Lungo()
                ElseIf flag <> 0 Then
                    conosciuto = False
                End If
                If conosciuto Then
                    Dim id As String = r.Testo()
                    If SembraId(id) AndAlso r.Resto = 0 Then
                        larghezzaMm = larg
                        Return id
                    End If
                End If
            Catch ex As Exception
                ' si prova in un altro modo
            End Try
            ' Altrimenti l'ultimo testo dei dati è l'identificatore del contenitore.
            For k As Integer = inizio To dati.Length - 4
                Try
                    Dim r As New Lettore(dati, k)
                    Dim id As String = r.Testo()
                    If SembraId(id) AndAlso r.Resto = 0 Then Return id
                Catch ex As Exception
                    ' non è questo il punto
                End Try
            Next
        Catch ex As Exception
            Dim l As New Logger()
            l.ScriviLog("WGEuroOfficeCodec.LeggiCellaCreata: " & ex.Message)
        End Try
        Return Nothing
    End Function

    ''' <summary>Le celle di una riga creata da un altro utente.</summary>
    Public Shared Function LeggiRigaCreata(dati As Byte()) As List(Of String)
        Try
            Dim r0 As New Lettore(dati)
            r0.Testo() ' identificatore della riga
            Return CercaElencoId(dati, r0.Posizione, 64)
        Catch ex As Exception
            Dim l As New Logger()
            l.ScriviLog("WGEuroOfficeCodec.LeggiRigaCreata: " & ex.Message)
        End Try
        Return Nothing
    End Function

    ''' <summary>Le righe di una tabella creata da un altro utente (e la sua griglia di colonne).</summary>
    Public Shared Function LeggiTabellaCreata(dati As Byte(), ByRef griglia As List(Of Integer)) As List(Of String)
        griglia = Nothing
        Try
            Dim r0 As New Lettore(dati)
            r0.Lungo()
            r0.Testo() ' identificatore della tabella
            r0.Testo()
            r0.Vero()
            Dim colonne As Integer = r0.Lungo()
            If colonne < 0 OrElse colonne > 10000 Then Return Nothing
            Dim g As New List(Of Integer)
            For i As Integer = 1 To colonne
                g.Add(r0.Lungo())
            Next
            griglia = g
            Return CercaElencoId(dati, r0.Posizione, 16)
        Catch ex As Exception
            Dim l As New Logger()
            l.ScriviLog("WGEuroOfficeCodec.LeggiTabellaCreata: " & ex.Message)
        End Try
        Return Nothing
    End Function

    Private Shared Function SembraId(s As String) As Boolean
        If String.IsNullOrEmpty(s) OrElse s.Length > 200 Then Return False
        For Each c As Char In s
            If Not (Char.IsLetterOrDigit(c) OrElse c = "_"c OrElse c = "-"c) Then Return False
        Next
        Return True
    End Function
End Class
