# medagent: avvia il modello locale (Colibri) e goose con il profilo MedAgent. Windows.
# Sta in strumenti, fuori dal PATH; lo lancia bin\medagent.cmd, che è quello che si scrive nel terminale.
$ErrorActionPreference = 'Stop'
$MedHome = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$conf = [System.IO.File]::ReadAllText((Join-Path $MedHome 'medagent.json')) | ConvertFrom-Json
$Py = $conf.py
$Goose = Join-Path $MedHome 'bin\goose.exe'
$Strumenti = Join-Path $MedHome 'strumenti'
$Router = Join-Path $Strumenti 'router.py'

# I modelli passano da un router (strumenti\router.py) su 127.0.0.1:porta: "veloce" (MedGemma 2 E4B)
# per la chat e le schede, "clinico" (MedGemma 2 26B-A4B, se installato) per l'analisi clinica. Il
# router accende il modello che serve e spegne l'altro solo se la RAM non basta per entrambi.
# (--cap=VALORE in un pezzo solo: PowerShell 5.1 non passa gli argomenti vuoti ai programmi.)
function Avvia([string]$profilo = 'veloce') {
    & $Py -I $Router avvia --casa $MedHome --porta $conf.porta --ctx $conf.ctx "--cap=$($conf.cap)" --profilo $profilo
    if ($LASTEXITCODE -ne 0) { exit 1 }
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
    # goose non manda una temperatura e il gateway userebbe 0,7: per scegliere gli strumenti (il
    # consulto clinico, prima di tutto) il modello veloce è più costante con 0,2.
    if (-not $env:GOOSE_TEMPERATURE) { $env:GOOSE_TEMPERATURE = '0.2' }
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

# Il modello lo sceglie il medico: la chat usa il veloce; `medagent clinico`, o --clinico prima del
# comando o subito dopo, la apre con il clinico.
$argomentiTutti = @($args)
$Profilo = if ($argomentiTutti -contains '--clinico') { 'clinico' } else { 'veloce' }
$argomentiTutti = @($argomentiTutti | Where-Object { $_ -ne '--clinico' })
$comando = if ($argomentiTutti.Count -gt 0) { $argomentiTutti[0] } else { 'chat' }
$resto = @($argomentiTutti | Select-Object -Skip 1)   # sempre un array, anche con un solo argomento
if ($comando -eq 'clinico') { $comando = 'chat'; $Profilo = 'clinico' }
switch ($comando) {
    'chat' {
        Avvia $Profilo; Prepara-Goose
        if ($Profilo -eq 'clinico') {
            $env:GOOSE_MODEL = 'clinico'
            Write-Host 'Chat con il modello clinico (MedGemma 2 26B-A4B, se installato): più accurato, più lento.'
        } else {
            Write-Host 'Chat con il modello veloce. Per le domande cliniche: medagent clinico'
        }
        Goose-E-Pulisci (@('session') + $resto)
    }
    'chiedi' {
        if ($resto.Count -lt 1) { Write-Host 'Uso: medagent chiedi [--clinico] "DOMANDA"'; exit 2 }
        Avvia $Profilo; Prepara-Goose
        if ($Profilo -eq 'clinico') { $env:GOOSE_MODEL = 'clinico' }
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
        # Un compito clinico: il modello clinico, con una chiamata diretta senza agente (vedi chiedi);
        # il testo lo estrae chiedi stesso (leggi.py), senza passare dalle conversioni di PowerShell.
        Avvia 'clinico'
        & $Py -I (Join-Path $Strumenti 'chiedi') --file $file --porta $conf.porta --modello clinico `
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
        & $Py -I $Router ferma --casa $MedHome --porta $conf.porta
        $ErrorActionPreference = $vecchia
        # quello che fosse rimasto acceso: motori e gateway che girano da questa cartella, il router
        $cartella = (Join-Path $MedHome 'colibri\c').ToLower()
        $llama = (Join-Path $MedHome 'llama').ToLower()
        $router = $Router.ToLower()
        Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
            ($_.Name -eq 'gemma4.exe' -and $_.ExecutablePath -and $_.ExecutablePath.ToLower().StartsWith($cartella)) -or
            ($_.Name -eq 'llama-server.exe' -and $_.ExecutablePath -and $_.ExecutablePath.ToLower().StartsWith($llama)) -or
            ($_.Name -like 'python*' -and $_.CommandLine -and ($_.CommandLine.ToLower().Contains($cartella) -or
                                                               $_.CommandLine.ToLower().Contains($router)))
        } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    }
    'pulisci' {
        Pulisci-Log
        Remove-Item -Recurse -Force -ErrorAction SilentlyContinue (Join-Path $MedHome 'goose\data\sessions')
        Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $MedHome 'cache\*.g4kv*')
        Write-Host 'Cancellati lo storico delle chat, i log delle richieste di goose e il prompt di sistema salvato.'
    }
    'stato' {
        & $Py -I $Router stato --casa $MedHome --porta $conf.porta
        & $Py -I (Join-Path $Strumenti 'finestra.py') --casa $MedHome --stato
    }
    'hardware' {
        # Com'è fatto questo PC (processore, RAM, schede video, disco) e in quali modi ci possono
        # girare i modelli; se la misura è già stata fatta, cosa ha scelto e se va rifatta.
        & $Py -I (Join-Path $Strumenti 'piano.py') --casa $MedHome --misura @resto
        exit $LASTEXITCODE
    }
    'motore' {
        # llama.cpp, il secondo motore, per le schede video: `medagent motore installa` scarica i
        # pacchetti che servono a questo PC (o quelli indicati: vulkan, cuda-12.4, cuda-13.5, cpu).
        $azione = if ($resto.Count -gt 0) { $resto[0] } else { 'stato' }
        if ($azione -eq 'installa') {
            # un modello acceso tiene aperte le librerie di llama.cpp, che Windows non lascia sostituire
            $vecchia = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            & $Py -I $Router ferma --casa $MedHome --porta $conf.porta | Out-Null
            $ErrorActionPreference = $vecchia
            $argomenti = @('installa', '--casa', $MedHome)
            if ($resto.Count -gt 1) { $argomenti += @('--varianti', $resto[1]) }
        } elseif ($azione -eq 'stato') {
            $argomenti = @('stato', '--casa', $MedHome)
        } else {
            Write-Host 'Uso: medagent motore [installa [VARIANTI] | stato]'; exit 2
        }
        & $Py -I (Join-Path $Strumenti 'motori.py') @argomenti
        exit $LASTEXITCODE
    }
    'misura' {
        # Prova i modelli su questo PC in ogni modo possibile (il nostro motore, llama.cpp sulla
        # scheda) e scrive in piano.json quale usare: qualche minuto, con i modelli spenti.
        & $Py -I (Join-Path $Strumenti 'misura.py') --casa $MedHome --porta $conf.porta --ctx $conf.ctx @resto
        exit $LASTEXITCODE
    }
    default {
        Write-Host @"
Uso: medagent [comando]
  finestra             la finestra con i documenti in arrivo e le loro schede, nel browser
  chat                 chat con l'agente, con il modello veloce (predefinito; /exit per uscire)
  clinico              chat con il modello clinico (anche --clinico prima di un comando)
  chiedi "DOMANDA"     apre la chat con questa domanda; anche --clinico
  referto FILE         analisi di un referto con il modello clinico: valori fuori norma, criticità
  estrai FILE          la scheda di un documento (paziente, esami, diagnosi, terapie),
                       con ogni voce ricontrollata sul testo; --json FILE la salva
  ricetta NOME [k=v]   esegue una ricetta di $MedHome\ricette
  pulisci              cancella lo storico delle chat e il prompt di sistema salvato
  avvia | ferma | stato  i modelli: "veloce" per la chat e le schede, "clinico" per i referti
  hardware             com'è fatto questo PC e come ci possono girare i modelli
  motore installa      scarica llama.cpp, il motore per le schede video, se a questo PC serve
  misura               prova i modelli su questo PC e sceglie il modo più veloce per ognuno
I documenti: .pdf (anche scansionati), .docx, .doc, .rtf, .odt, .txt, .html, immagini, .p7m.
"@
    }
}
