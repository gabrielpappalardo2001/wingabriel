Imports System.IO
Imports System.Net
Imports System.Security.Policy
Imports System.Runtime.InteropServices
Imports System.Runtime.CompilerServices
Imports System.Text
Imports wgcontrols
Imports WGFileManager
Imports WGDati
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports System.Xml
Imports System.ComponentModel
Imports System.Security
Imports System.Diagnostics
Imports WGYoutube
Imports System.Linq
Imports System.Collections.Concurrent
Imports System.Security.Principal
Imports System.Management
Imports WGRadioTv
Imports WGSalute
Imports WGOpenStrictMap
Imports Newtonsoft.Json.Linq
Imports HtmlAgilityPack
Imports System.Text.RegularExpressions
Imports System.Data.SQLite
Imports WGLibriTesto
Imports WGInternetArchive
Imports WGMediaPlayer
Imports WGIA
Imports WGMail
Imports WGStampante
Imports WGContatti
Imports WGConnessioni

' Elenco dei tipi di comandi vocali supportati dall'assistente.
Public Enum TipoComandoVocale
    Sconosciuto
    RiproduciVideo
    CercaVideo
    AscoltaRadio
    InviaEmail
    LeggiPosta
    LeggiUltimaEmail
    NuovoAppuntamento
    AppuntamentiGiorno
    Meteo
    OraData
    ApriSezione
    ControlloRiproduzione
    ChiamaTelefono
    RiproduciMixYoutube
    DescriviAmbiente
End Enum
