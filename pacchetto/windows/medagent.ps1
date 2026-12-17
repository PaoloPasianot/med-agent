# medagent: avvia il modello locale (Colibri) e goose con il profilo MedAgent. Windows.
# Sta in strumenti, fuori dal PATH; lo lancia bin\medagent.cmd, che è quello che si scrive nel terminale.
$ErrorActionPreference = 'Stop'
$MedHome = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$conf = [System.IO.File]::ReadAllText((Join-Path $MedHome 'medagent.json')) | ConvertFrom-Json
$Py = $conf.py
$Coli = Join-Path $MedHome 'colibri\c\coli'
$Goose = Join-Path $MedHome 'bin\goose.exe'
$Strumenti = Join-Path $MedHome 'strumenti'
$Url = "http://127.0.0.1:$($conf.porta)"
$Log = Join-Path $MedHome 'log\server.log'

function Attivo {
    try {   # senza proxy: il modello è su questo PC
        $r = [System.Net.WebRequest]::Create("$Url/v1/models"); $r.Proxy = $null; $r.Timeout = 3000
        $risposta = $r.GetResponse(); $risposta.Close(); return $true
    } catch { return $false }
}
# Un argomento per la riga di comando di Start-Process (PowerShell 5.1 non mette le virgolette)
function Q([string]$a) { if ($a -match '[\s"]') { '"' + ($a -replace '"', '\"') + '"' } else { $a } }

function Avvia {
    if (Attivo) { return }
    Write-Host "Avvio il modello $($conf.modello_id) (dopo l'accensione del PC la prima volta può volerci qualche minuto)..."
    # Il server ascolta solo su 127.0.0.1: dall'esterno del PC non è raggiungibile.
    $argomenti = @($Coli, 'serve', '--model', $conf.dir_modello, '--ctx', $conf.ctx, '--port', $conf.porta, '--model-id', $conf.modello_id)
    if ($conf.cap) { $argomenti += @('--cap', $conf.cap) }
    # Il motore salva qui lo stato già letto del prompt di sistema (istruzioni e strumenti, mai il
    # testo dei messaggi), così una nuova sessione non lo rilegge: `medagent pulisci` lo cancella.
    $cache = Join-Path $MedHome 'cache'
    New-Item -ItemType Directory -Force -Path $cache | Out-Null
    $env:GEMMA4_KV_DIR = $cache
    $p = Start-Process -FilePath $Py -ArgumentList (($argomenti | ForEach-Object { Q $_ }) -join ' ') `
        -WindowStyle Hidden -RedirectStandardOutput "$Log.out" -RedirectStandardError $Log -PassThru
    for ($i = 0; $i -lt 600; $i++) {
        if (Attivo) { Write-Host 'Modello pronto.'; return }
        if ($p.HasExited) {
            Get-Content $Log -Tail 20 -ErrorAction SilentlyContinue | Write-Host
            Write-Host "Il modello non è partito (log: $Log)"; exit 1
        }
        Start-Sleep -Seconds 1
    }
    Write-Host "Il modello non risponde dopo 10 minuti (log: $Log)"; exit 1
}

# L'ambiente di goose: lo prepara solo per goose, il server parte con quello normale.
function Prepara-Goose {
    # Profilo suo (non tocca un goose già installato), niente portachiavi, niente telemetria,
    # niente titolo di sessione (una chiamata in più al modello), prompt di sistema italiano.
    $env:GOOSE_PATH_ROOT = Join-Path $MedHome 'goose'
    $env:GOOSE_DISABLE_KEYRING = '1'
    $env:GOOSE_TELEMETRY_ENABLED = 'false'
    $env:GOOSE_DISABLE_SESSION_NAMING = 'true'
    $env:GOOSE_SYSTEM_PROMPT_FILE_PATH = Join-Path $MedHome 'goose\sistema.md'
    $env:GOOSE_CONTEXT_LIMIT = $conf.ctx
    if (-not $env:GOOSE_MAX_TOKENS) { $env:GOOSE_MAX_TOKENS = '2048' }
    $env:OPENAI_API_KEY = 'locale'
    # Il ragionamento del modello (in inglese, sotto "Thinking:") mentre si forma: prima di una
    # risposta ne scrive qualche centinaio di token, e senza vederlo sembra fermo.
    if ($env:MEDAGENT_PENSIERO -ne 'no') { $env:GOOSE_CLI_SHOW_THINKING = '1' }
    # I comandi di goose (cmd.exe) trovano leggi; leggi.cmd usa il Python di MedAgent.
    $env:PATH = "$Strumenti;$env:PATH"
    $env:MEDAGENT_PY = $Py
    # Rete: goose e i comandi che lancia passano da un proxy inesistente, quindi non raggiungono
    # internet; il modello su 127.0.0.1 resta raggiungibile. Vale per i programmi che rispettano
    # le variabili di proxy (quasi tutti): un firewall è la protezione vera. MEDAGENT_RETE=si la riapre.
    if ($env:MEDAGENT_RETE -ne 'si') {
        foreach ($v in 'HTTPS_PROXY', 'HTTP_PROXY', 'ALL_PROXY') { Set-Item "env:$v" 'http://127.0.0.1:9' }
        $env:NO_PROXY = '127.0.0.1,localhost'
    }
}

# goose tiene una copia delle ultime richieste al modello (testo dei documenti compreso) in
# goose\state\logs: a medagent non servono, le cancella all'uscita.
function Pulisci-Log {
    Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $MedHome 'goose\state\logs\llm_request.*.jsonl')
}
function Goose-E-Pulisci([string[]]$argomenti) {
    & $Goose @argomenti
    $codice = $LASTEXITCODE
    Pulisci-Log
    exit $codice
}

$comando = if ($args.Count -gt 0) { $args[0] } else { 'chat' }
$resto = @($args | Select-Object -Skip 1)   # sempre un array, anche con un solo argomento
switch ($comando) {
    'chat' {
        Avvia; Prepara-Goose
        Goose-E-Pulisci (@('session') + $resto)
    }
    'chiedi' {
        if ($resto.Count -lt 1) { Write-Host 'Uso: medagent chiedi "DOMANDA"'; exit 2 }
        Avvia; Prepara-Goose
        # -s: la domanda in modalità interattiva, così goose può chiedere conferma prima dei
        # comandi; poi la chat resta aperta (/exit per uscire).
        Goose-E-Pulisci @('run', '--no-session', '-s', '-t', ($resto -join ' '))
    }
    'referto' {
        if ($resto.Count -lt 1) { Write-Host 'Uso: medagent referto FILE'; exit 2 }
        # %USERPROFILE% e simili anche da PowerShell, dove non si espandono da soli
        $percorso = [Environment]::ExpandEnvironmentVariables($resto[0])
        if (-not (Test-Path -LiteralPath $percorso -PathType Leaf)) { Write-Host "File non trovato: $percorso"; exit 2 }
        $file = (Resolve-Path -LiteralPath $percorso).Path
        Avvia
        # Un compito fisso: una chiamata diretta al modello, senza agente (vedi chiedi); il testo
        # lo estrae chiedi stesso (leggi.py), senza passare dalle conversioni di PowerShell.
        & $Py -I (Join-Path $Strumenti 'chiedi') --file $file --porta $conf.porta --modello $conf.modello_id `
            --sistema (Join-Path $MedHome 'compiti\sistema.md') --compito (Join-Path $MedHome 'compiti\referto.md')
        exit $LASTEXITCODE
    }
    'estrai' {
        if ($resto.Count -lt 1) { Write-Host 'Uso: medagent estrai FILE [--json USCITA]'; exit 2 }
        $percorso = [Environment]::ExpandEnvironmentVariables($resto[0])
        if (-not (Test-Path -LiteralPath $percorso -PathType Leaf)) { Write-Host "File non trovato: $percorso"; exit 2 }
        $file = (Resolve-Path -LiteralPath $percorso).Path
        $altri = @($resto | Select-Object -Skip 1)
        Avvia
        # Come referto, una chiamata diretta al modello; poi ogni voce trascritta viene ricercata nel
        # testo del documento, senza modello (vedi estrai e scheda.py).
        & $Py -I (Join-Path $Strumenti 'estrai') $file --porta $conf.porta --modello $conf.modello_id `
            --sistema (Join-Path $MedHome 'compiti\scheda-sistema.md') --compito (Join-Path $MedHome 'compiti\scheda.md') @altri
        exit $LASTEXITCODE
    }
    'finestra' {
        # Al posto del terminale: una pagina nel browser con i documenti della cartella di arrivo e le
        # loro schede. Il servizio accende da sé il modello, se è spento (--avvia), e su Windows
        # ascolta i tasti della scrittura guidata.
        & $Py -I (Join-Path $Strumenti 'finestra.py') --casa $MedHome --modello $conf.modello_id `
            --porta-modello $conf.porta --avvia (Join-Path $MedHome 'bin\medagent.cmd') @resto
        exit $LASTEXITCODE
    }
    'ricetta' {
        if ($resto.Count -lt 1) { Write-Host 'Uso: medagent ricetta NOME [chiave=valore ...]'; Get-ChildItem (Join-Path $MedHome 'ricette'); exit 2 }
        $argomenti = @('run', '--no-session', '--recipe', (Join-Path $MedHome "ricette\$($resto[0]).yaml"))
        foreach ($p in ($resto | Select-Object -Skip 1)) { $argomenti += @('--params', $p) }
        Avvia; Prepara-Goose
        $env:GOOSE_MODE = 'auto'
        Goose-E-Pulisci $argomenti
    }
    'avvia' { Avvia }
    'ferma' {
        $vecchia = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        & $Py -I (Join-Path $Strumenti 'finestra.py') --casa $MedHome --spegni
        & $Py $Coli stop --port $conf.porta
        $ErrorActionPreference = $vecchia
        # quello che coli stop avesse lasciato acceso: motore e gateway che girano da questa cartella
        $cartella = (Join-Path $MedHome 'colibri\c').ToLower()
        Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
            ($_.Name -eq 'gemma4.exe' -and $_.ExecutablePath -and $_.ExecutablePath.ToLower().StartsWith($cartella)) -or
            ($_.Name -like 'python*' -and $_.CommandLine -and $_.CommandLine.ToLower().Contains($cartella))
        } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    }
    'pulisci' {
        Pulisci-Log
        Remove-Item -Recurse -Force -ErrorAction SilentlyContinue (Join-Path $MedHome 'goose\data\sessions')
        Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $MedHome 'cache\*.g4kv*')
        Write-Host 'Cancellati lo storico delle chat, i log delle richieste di goose e il prompt di sistema salvato.'
    }
    'stato' {
        if (Attivo) { Write-Host "Modello $($conf.modello_id) attivo su $Url" } else { Write-Host 'Modello spento' }
        & $Py -I (Join-Path $Strumenti 'finestra.py') --casa $MedHome --stato
    }
    default {
        Write-Host @"
Uso: medagent [comando]
  finestra             la finestra con i documenti in arrivo e le loro schede, nel browser
  chat                 chat con l'agente (predefinito; /exit per uscire)
  chiedi "DOMANDA"     apre la chat con questa domanda
  referto FILE         analisi di un referto: valori fuori norma, criticità
  estrai FILE          la scheda di un documento (paziente, esami, diagnosi, terapie),
                       con ogni voce ricontrollata sul testo; --json FILE la salva
  ricetta NOME [k=v]   esegue una ricetta di $MedHome\ricette
  pulisci              cancella lo storico delle chat e il prompt di sistema salvato
  avvia | ferma | stato
I documenti: .pdf (anche scansionati), .docx, .doc, .rtf, .odt, .txt, .html, immagini, .p7m.
"@
    }
}
