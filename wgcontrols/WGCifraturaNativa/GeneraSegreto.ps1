# Crea (o porta al formato attuale) WGSegreto.h, il segreto incorporato di WGCifratura. Il file NON sta nel repository.
#
# Il segreto di 32 byte non e mai scritto per intero: nel file ci sono 96 byte (32 mascherati, 64 a caso come esca) e le
# 32 posizioni in cui cercare quelli veri. La maschera si ricava a runtime da un HMAC il cui codice sta in WGCifratura.cpp.
# Questo script e quel codice devono restare uguali: ChiaveBase() e la parola "WG.seg.v2".
#
#   - se WGSegreto.h manca: si genera un segreto nuovo a caso;
#   - se esiste nel formato vecchio (PA e PB): si ricava il segreto di prima e lo si riscrive nel formato nuovo, cosi i dati
#     gia cifrati con quel segreto restano leggibili;
#   - se e gia nel formato nuovo: non si fa nulla.
param([Parameter(Mandatory = $true)][string]$Cartella)
$ErrorActionPreference = 'Stop'
$file = Join-Path $Cartella 'WGSegreto.h'
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()

$segreto = New-Object byte[] 32
if (Test-Path $file) {
    $testo = Get-Content -Raw -Path $file
    if ($testo -match 'SEG_BLOB') { exit 0 }
    $ma = [regex]::Match($testo, 'PA\[32\]\s*=\s*\{([^}]*)\}')
    $mb = [regex]::Match($testo, 'PB\[32\]\s*=\s*\{([^}]*)\}')
    if ($ma.Success -and $mb.Success) {
        $a = $ma.Groups[1].Value.Split(',') | ForEach-Object { [Convert]::ToByte($_.Trim().Substring(2), 16) }
        $b = $mb.Groups[1].Value.Split(',') | ForEach-Object { [Convert]::ToByte($_.Trim().Substring(2), 16) }
        if ($a.Count -ne 32 -or $b.Count -ne 32) { throw 'WGSegreto.h nel formato vecchio non e leggibile' }
        for ($i = 0; $i -lt 32; $i++) { $segreto[$i] = [byte]($a[$i] -bxor $b[$i] -bxor (($i * 37 + 11) -band 0xFF)) }
    } else {
        $rng.GetBytes($segreto)
    }
} else {
    $rng.GetBytes($segreto)
}

# ChiaveBase(): stessa formula di WGCifratura.cpp.
$base = New-Object byte[] 32
[uint64]$x = 0x57474B31
for ($i = 0; $i -lt 32; $i++) {
    $x = [uint64](([uint64]$x * [uint64]1664525 + [uint64]1013904223) % [uint64]4294967296)
    $base[$i] = [byte]((($x -shr 24) -bxor ($x -shr 9) -bxor ($i * 53)) -band 0xFF)
}
$hmac = New-Object Security.Cryptography.HMACSHA256 (, $base)
$ks = $hmac.ComputeHash([Text.Encoding]::ASCII.GetBytes('WG.seg.v2'))

# 96 byte a caso; in 32 posizioni distinte, scelte a caso, vanno i byte veri mascherati.
$blob = New-Object byte[] 96
$rng.GetBytes($blob)
$posizioni = 0..95
for ($i = 95; $i -gt 0; $i--) {
    $r = New-Object byte[] 4
    $rng.GetBytes($r)
    $j = [BitConverter]::ToUInt32($r, 0) % ($i + 1)
    $t = $posizioni[$i]; $posizioni[$i] = $posizioni[$j]; $posizioni[$j] = $t
}
$pos = $posizioni[0..31]
for ($i = 0; $i -lt 32; $i++) { $blob[$pos[$i]] = [byte]($segreto[$i] -bxor $ks[$i]) }

$f = { param($v) ($v | ForEach-Object { '0x{0:X2}' -f $_ }) -join ',' }
$righe = @(
    '// Il segreto incorporato di WGCifratura: NON sta nel repository (.gitignore). Lo crea GeneraSegreto.ps1 durante la compilazione.',
    '#pragma once',
    ('static const BYTE SEG_BLOB[96] = {' + (& $f $blob) + '};'),
    ('static const BYTE SEG_POS[32] = {' + (& $f $pos) + '};')
)
Set-Content -Encoding ASCII -Path $file -Value $righe
[Array]::Clear($segreto, 0, 32)
