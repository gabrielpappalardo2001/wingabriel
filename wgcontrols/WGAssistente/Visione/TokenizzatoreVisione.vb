Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json.Linq
Imports wgcontrols

''' <summary>
''' Il tokenizzatore BPE a livello di byte (come GPT-2), letto da tokenizer.json: vale per SmolVLM e per Qwen3-VL. Trasforma il testo della
''' richiesta in numeri e i numeri della risposta in testo. I simboli speciali (immagine, inizio e fine del turno) si riconoscono prima di
''' tutto il resto. Se il tokenizer.json di Qwen indica un pretokenizzatore proprio, si usa quello.
''' </summary>
Friend NotInheritable Class TokenizzatoreVisione

    Private Shared ReadOnly log As New Logger()

    Private ReadOnly _vocabolario As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
    Private ReadOnly _inverso As New Dictionary(Of Integer, String)()
    Private ReadOnly _ranghi As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
    Private ReadOnly _speciali As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
    Private ReadOnly _byteInCarattere(255) As Char
    Private ReadOnly _carattereInByte As New Dictionary(Of Char, Byte)()
    Private ReadOnly _divisoreSpeciali As Regex
    ' La divisione in parole prima del BPE: quella di GPT-2, oppure quella scritta nel tokenizer.json (Qwen), che tiene già separate le cifre.
    Private _pretokenizzatore As New Regex("'s|'t|'re|'ve|'m|'ll|'d| ?\p{L}+| ?\p{N}+| ?[^\s\p{L}\p{N}]+|\s+(?!\S)|\s+", RegexOptions.CultureInvariant)
    Private _cifreSeparate As Boolean = True

    Public Sub New(percorsoJson As String)
        Try
            Dim radice As JObject = JObject.Parse(File.ReadAllText(percorsoJson, Encoding.UTF8))
            Dim modello As JObject = CType(radice("model"), JObject)
            Dim schema As JToken = radice.SelectToken("$.pre_tokenizer.pretokenizers[?(@.type == 'Split')].pattern.Regex")
            If schema IsNot Nothing Then
                _pretokenizzatore = New Regex(CStr(schema), RegexOptions.CultureInvariant)
                _cifreSeparate = False
            End If
            For Each voce As JProperty In CType(modello("vocab"), JObject).Properties()
                _vocabolario(voce.Name) = CInt(voce.Value)
                _inverso(CInt(voce.Value)) = voce.Name
            Next
            Dim rango As Integer = 0
            For Each fusione As JToken In CType(modello("merges"), JArray)
                Dim chiave As String
                If fusione.Type = JTokenType.Array Then
                    chiave = CStr(fusione(0)) & " " & CStr(fusione(1))
                Else
                    chiave = CStr(fusione)
                End If
                If Not _ranghi.ContainsKey(chiave) Then _ranghi(chiave) = rango
                rango += 1
            Next
            For Each aggiunto As JToken In CType(radice("added_tokens"), JArray)
                Dim contenuto As String = CStr(aggiunto("content"))
                Dim id As Integer = CInt(aggiunto("id"))
                _speciali(contenuto) = id
                _inverso(id) = contenuto
            Next
            ' La tabella di GPT-2 che fa corrispondere a ogni byte un carattere stampabile.
            Dim stampabili As New List(Of Integer)()
            For b As Integer = AscW("!"c) To AscW("~"c) : stampabili.Add(b) : Next
            For b As Integer = &HA1 To &HAC : stampabili.Add(b) : Next
            For b As Integer = &HAE To &HFF : stampabili.Add(b) : Next
            Dim n As Integer = 0
            For b As Integer = 0 To 255
                Dim c As Char
                If stampabili.Contains(b) Then
                    c = ChrW(b)
                Else
                    c = ChrW(256 + n)
                    n += 1
                End If
                _byteInCarattere(b) = c
                _carattereInByte(c) = CByte(b)
            Next
            Dim ordinati As IEnumerable(Of String) = _speciali.Keys.OrderByDescending(Function(s) s.Length).Select(Function(s) Regex.Escape(s))
            _divisoreSpeciali = New Regex("(" & String.Join("|", ordinati) & ")", RegexOptions.CultureInvariant)
        Catch ex As Exception
            log.ScriviLog("TokenizzatoreVisione.New: " & ex.ToString())
            Throw
        End Try
    End Sub

    Public Function Speciale(nome As String) As Integer
        Dim id As Integer
        If _speciali.TryGetValue(nome, id) Then Return id
        If _vocabolario.TryGetValue(nome, id) Then Return id
        Return -1
    End Function

    Public Function Codifica(testo As String) As List(Of Integer)
        Dim risultato As New List(Of Integer)()
        Try
            For Each pezzo As String In _divisoreSpeciali.Split(testo)
                If pezzo = "" Then Continue For
                Dim id As Integer
                If _speciali.TryGetValue(pezzo, id) Then
                    risultato.Add(id)
                    Continue For
                End If
                ' Le cifre si separano una per una, poi le parole come in GPT-2.
                For Each parte As String In If(_cifreSeparate, Regex.Split(pezzo, "(\p{N})"), New String() {pezzo})
                    If parte = "" Then Continue For
                    For Each parola As Match In _pretokenizzatore.Matches(parte)
                        Dim sb As New StringBuilder()
                        For Each b As Byte In Encoding.UTF8.GetBytes(parola.Value)
                            sb.Append(_byteInCarattere(b))
                        Next
                        For Each simbolo As String In Bpe(sb.ToString())
                            Dim numero As Integer
                            If _vocabolario.TryGetValue(simbolo, numero) Then risultato.Add(numero)
                        Next
                    Next
                Next
            Next
        Catch ex As Exception
            log.ScriviLog("TokenizzatoreVisione.Codifica: " & ex.ToString())
            Throw
        End Try
        Return risultato
    End Function

    Private Function Bpe(parola As String) As List(Of String)
        Dim parti As New List(Of String)()
        For Each c As Char In parola
            parti.Add(c.ToString())
        Next
        While parti.Count > 1
            Dim migliore As Integer = Integer.MaxValue
            Dim posizione As Integer = -1
            For i As Integer = 0 To parti.Count - 2
                Dim r As Integer
                If _ranghi.TryGetValue(parti(i) & " " & parti(i + 1), r) AndAlso r < migliore Then
                    migliore = r
                    posizione = i
                End If
            Next
            If posizione < 0 Then Exit While
            parti(posizione) = parti(posizione) & parti(posizione + 1)
            parti.RemoveAt(posizione + 1)
        End While
        Return parti
    End Function

    Public Function Decodifica(numeri As IEnumerable(Of Integer)) As String
        Try
            Dim byteTesto As New List(Of Byte)()
            For Each numero As Integer In numeri
                Dim simbolo As String = Nothing
                If Not _inverso.TryGetValue(numero, simbolo) Then Continue For
                If _speciali.ContainsKey(simbolo) Then Continue For
                For Each c As Char In simbolo
                    Dim b As Byte
                    If _carattereInByte.TryGetValue(c, b) Then byteTesto.Add(b)
                Next
            Next
            Return Encoding.UTF8.GetString(byteTesto.ToArray())
        Catch ex As Exception
            log.ScriviLog("TokenizzatoreVisione.Decodifica: " & ex.Message)
            Return ""
        End Try
    End Function

End Class
