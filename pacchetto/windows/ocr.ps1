# ocr.ps1 FILE: il testo di un'immagine (.jpg, .png, .tif, .bmp) o di un PDF scansionato, con
# l'OCR che Windows 10 e 11 hanno già dentro (Windows.Media.Ocr): niente da installare e niente
# rete. Lo chiama leggi.py quando un documento non contiene testo. Stampa il testo in UTF-8, una
# pagina dopo l'altra, separate da un salto pagina. Serve la lingua italiana tra le lingue di
# Windows (su un PC in italiano c'è già). Solo Windows PowerShell 5.1: PowerShell 7 non vede
# queste funzioni di Windows.
param([Parameter(Mandatory = $true)][string]$File)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false

Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
$null = [Windows.Storage.Streams.InMemoryRandomAccessStream, Windows.Storage.Streams, ContentType = WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics, ContentType = WindowsRuntime]
$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
$null = [Windows.Globalization.Language, Windows.Globalization, ContentType = WindowsRuntime]
$null = [Windows.Data.Pdf.PdfDocument, Windows.Data.Pdf, ContentType = WindowsRuntime]

# Le funzioni di Windows sono asincrone: queste due aspettano che finiscano.
$metodi = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 }
$comeCompito = $metodi | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' } | Select-Object -First 1
$comeAzione = $metodi | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' } | Select-Object -First 1
function Aspetta($operazione, [Type]$tipo) {
    $compito = $comeCompito.MakeGenericMethod($tipo).Invoke($null, @($operazione))
    $compito.Wait() | Out-Null
    return $compito.Result
}
function Aspetta-Azione($azione) {
    $comeAzione.Invoke($null, @($azione)).Wait() | Out-Null
}

$motore = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage((New-Object Windows.Globalization.Language 'it'))
if (-not $motore) { $motore = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages() }
if (-not $motore) {
    [Console]::Error.WriteLine('a Windows manca una lingua per l''OCR: aggiungi l''italiano in Impostazioni, Data/ora e lingua, Lingua')
    exit 1
}
$latoMassimo = [Windows.Media.Ocr.OcrEngine]::MaxImageDimension

# Il testo di un'immagine già aperta. L'OCR restituisce le parole con la loro posizione: si
# rimettono in righe per altezza, da sinistra a destra, così una riga di tabella (nome, valore,
# unità) resta una riga anche quando le colonne sono lontane.
function Testo-Di($flusso) {
    $decodificatore = Aspetta ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($flusso)) ([Windows.Graphics.Imaging.BitmapDecoder])
    $immagine = Aspetta ($decodificatore.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
    if ($immagine.PixelWidth -gt $latoMassimo -or $immagine.PixelHeight -gt $latoMassimo) {
        throw "immagine troppo grande per l'OCR di Windows (più di $latoMassimo punti di lato)"
    }
    $risultato = Aspetta ($motore.RecognizeAsync($immagine)) ([Windows.Media.Ocr.OcrResult])
    $parole = @()
    foreach ($riga in $risultato.Lines) {
        foreach ($parola in $riga.Words) {
            $r = $parola.BoundingRect
            $parole += [pscustomobject]@{ Testo = $parola.Text; X = $r.X; Centro = $r.Y + $r.Height / 2; Altezza = $r.Height; Fine = $r.X + $r.Width }
        }
    }
    if (-not $parole.Count) { return '' }
    $righe = @(); $corrente = @(); $centro = 0.0
    foreach ($p in ($parole | Sort-Object Centro)) {
        if ($corrente.Count -and [math]::Abs($p.Centro - $centro) -gt 0.6 * $p.Altezza) {
            $righe += , $corrente; $corrente = @()
        }
        if (-not $corrente.Count) { $centro = $p.Centro }
        $corrente += $p
    }
    $righe += , $corrente
    $testo = foreach ($r in $righe) {
        $pezzi = ''; $fine = $null
        foreach ($p in ($r | Sort-Object X)) {
            # uno spazio tra le parole, due dove c'è un vuoto largo (un cambio di colonna)
            if ($null -ne $fine) { $pezzi += $(if ($p.X - $fine -gt 1.5 * $p.Altezza) { '  ' } else { ' ' }) }
            $pezzi += $p.Testo; $fine = $p.Fine
        }
        $pezzi
    }
    return ($testo -join "`n")
}

try {
    $percorso = (Resolve-Path -LiteralPath $File).Path
    $documento = Aspetta ([Windows.Storage.StorageFile]::GetFileFromPathAsync($percorso)) ([Windows.Storage.StorageFile])
    $pagine = @()
    if ([System.IO.Path]::GetExtension($percorso) -eq '.pdf') {
        $pdf = Aspetta ([Windows.Data.Pdf.PdfDocument]::LoadFromFileAsync($documento)) ([Windows.Data.Pdf.PdfDocument])
        for ($i = 0; $i -lt $pdf.PageCount; $i++) {
            $pagina = $pdf.GetPage($i)
            # circa 300 punti per pollice: la pagina è misurata in 96esimi di pollice
            $opzioni = New-Object Windows.Data.Pdf.PdfPageRenderOptions
            $scala = [math]::Min(300 / 96, ($latoMassimo - 1) / [math]::Max($pagina.Size.Width, $pagina.Size.Height))
            $opzioni.DestinationWidth = [uint32]($pagina.Size.Width * $scala)
            $opzioni.DestinationHeight = [uint32]($pagina.Size.Height * $scala)
            $flusso = New-Object Windows.Storage.Streams.InMemoryRandomAccessStream
            Aspetta-Azione ($pagina.RenderToStreamAsync($flusso, $opzioni))
            $pagine += (Testo-Di $flusso)
            $flusso.Dispose(); $pagina.Dispose()
        }
    } else {
        $flusso = Aspetta ($documento.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
        $pagine += (Testo-Di $flusso)
        $flusso.Dispose()
    }
    [Console]::Out.Write(($pagine -join "`f"))
} catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
