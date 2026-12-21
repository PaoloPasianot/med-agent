# MedAgent: installazione di prova su Windows 10 e 11 (x64), senza WSL.
#
#   doppio clic su INSTALLA.bat             il modello veloce, MedGemma 2 E4B (5,1 GB su disco, ~4 GB di RAM)
#   INSTALLA.bat 26b                        anche il modello clinico, MedGemma 2 26B-A4B (17 GB in più
#                                           su disco; in RAM da 4,5 a 17 GB, secondo la RAM del PC)
#
# I due modelli lavorano insieme: il veloce per la chat e le schede, il clinico per i referti (vedi
# strumenti\router.py). Senza il 26B il veloce fa anche il clinico; un 26B già installato resta.
#
# Mette tutto in %USERPROFILE%\medagent (o in %MEDAGENT_HOME%): Python per Colibri, il
# motore gemma4.exe (precompilato in pacchetto\windows\motore), il modello, goose con un
# profilo suo, i compiti e il comando `medagent`. Rilanciarlo aggiorna; i download già
# fatti e verificati non si ripetono. Alla fine guarda com'è fatto il PC: con una scheda
# video adatta scarica anche llama.cpp e misura come far girare i modelli (MEDAGENT_SCHEDA=no
# per non farlo). Compatibile con Windows PowerShell 5.1.
param([string]$Modello = 'e4b')
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # con la barra Invoke-WebRequest è molto più lento

$Qui = Split-Path -Parent $MyInvocation.MyCommand.Path   # pacchetto\windows
$Pacchetto = Split-Path -Parent $Qui                     # pacchetto
$MedHome = if ($env:MEDAGENT_HOME) { $env:MEDAGENT_HOME } else { Join-Path $env:USERPROFILE 'medagent' }
$ColibriCommit = (Get-Content -Raw (Join-Path $Qui 'motore\COMMIT')).Trim()   # il commit dei motori
$GooseVersione = 'v1.63.0'
$Porta = if ($env:MEDAGENT_PORTA) { $env:MEDAGENT_PORTA } else { '8000' }
$Ctx = '8192'

# Il modello veloce, sempre; il clinico con l'argomento 26b, o se è già installato.
$ModelloId = 'medgemma-2-e4b'
$E4b = @{ Id = 'medgemma-2-e4b'; Repo = 'unsloth/medgemma-2-E4B-it-GGUF'; Gguf = 'medgemma-2-E4B-it-UD-Q4_K_XL.gguf'
          Sha256 = 'a197e29718b3195847f858c85063a519758ecaf4a1e4ecf549843c05c2b4e551'; Byte = 5126245600; Gb = 6 }
$M26b = @{ Id = 'medgemma-2-26b'; Repo = 'unsloth/medgemma-2-26B-A4B-it-GGUF'; Gguf = 'medgemma-2-26B-A4B-it-UD-Q4_K_XL.gguf'
           Sha256 = '9744ed7f62c5e371355a0ffebb990e23d21c2736faa0ee7a5affa9de50c63956'; Byte = 17010980672; Gb = 18 }
switch ($Modello.ToLower()) {
    'e4b' { $Con26b = Test-Path (Join-Path $MedHome 'modelli\medgemma-2-26b\config.json') }
    '26b' { $Con26b = $true }
    default { Write-Host 'Uso: INSTALLA.bat [e4b|26b]'; exit 2 }
}
# gli esperti per strato del 26B tenuti in RAM si scelgono sotto, dalla RAM del PC; MEDAGENT_CAP a mano
$Cap = if ($env:MEDAGENT_CAP) { $env:MEDAGENT_CAP } else { '' }
$RamMinGb = if ($Con26b) { 8 } else { 6 }

function Passo([string]$t) { Write-Host ''; Write-Host "==> $t" -ForegroundColor Cyan }
function Errore([string]$t) { Write-Host ''; Write-Host "ERRORE: $t" -ForegroundColor Red; exit 1 }
# File di testo in UTF-8 senza BOM (goose legge YAML e Markdown; un BOM li rovinerebbe)
function Scrivi-Testo([string]$percorso, [string]$testo) {
    [System.IO.File]::WriteAllText($percorso, $testo, (New-Object System.Text.UTF8Encoding $false))
}
function Leggi-Testo([string]$percorso) { [System.IO.File]::ReadAllText($percorso, [System.Text.Encoding]::UTF8) }
function Scarica([string]$url, [string]$file) {
    # curl.exe c'è da Windows 10 1803: riprende i download interrotti
    $curl = Join-Path $env:SystemRoot 'System32\curl.exe'
    if (Test-Path $curl) {
        & $curl -L --fail --retry 5 --retry-delay 5 -C - -o $file $url
        if ($LASTEXITCODE -ne 0) { Errore "download non riuscito: $url (curl $LASTEXITCODE)" }
    } else {
        Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $file
    }
}
# Un comando esterno che non deve fallire, con l'output in un log
function Esegui([string]$log, [string]$exe, [string[]]$argomenti) {
    $vecchia = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & $exe @argomenti *> $log
    $codice = $LASTEXITCODE; $ErrorActionPreference = $vecchia
    if ($codice -ne 0) { Get-Content $log -Tail 20 | Write-Host; Errore "$exe non riuscito (log: $log)" }
}

# ---------------------------------------------------------------- sistema
Passo 'Controllo il sistema'
if (-not [Environment]::Is64BitOperatingSystem) { Errore 'serve Windows a 64 bit' }
$ProcArch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
if ($ProcArch -eq 'ARM64') {
    Write-Host '  ATTENZIONE: processore ARM64. Il motore è per x64 e girerà in emulazione, molto più lento.' -ForegroundColor Yellow
}
$MemGb = [math]::Floor((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB)
Write-Host "  RAM: $MemGb GB"
if ($MemGb -lt $RamMinGb) {
    Write-Host "  ATTENZIONE: con meno di $RamMinGb GB di RAM i modelli saranno molto lenti o non partiranno." -ForegroundColor Yellow
}
if ($Con26b -and -not $Cap) {
    # Esperti per strato tenuti in RAM (su 128), lasciando spazio agli altri programmi: tutti con
    # 32 GB (il modello ne usa circa 17), 64 con 24 GB (circa 9), 32 con 16 GB (circa 6), 16 sotto
    # (circa 4,5). Gli altri si leggono dal disco quando servono: più ne restano fuori, più è lento.
    $Cap = if ($MemGb -ge 30) { '128' } elseif ($MemGb -ge 22) { '64' } elseif ($MemGb -ge 14) { '32' } else { '16' }
    Write-Host "  esperti del 26B tenuti in RAM: $Cap per strato su 128"
}
foreach ($d in 'bin', 'strumenti', 'strumenti\pagina', 'arrivo', 'compiti', 'modelli', 'log', 'ricette', 'goose\config\skills') {
    New-Item -ItemType Directory -Force -Path (Join-Path $MedHome $d) | Out-Null
}
$Disco = New-Object System.IO.DriveInfo ([System.IO.Path]::GetPathRoot($MedHome))
$LiberiGb = [math]::Floor($Disco.AvailableFreeSpace / 1GB)
Write-Host "  disco libero in ${MedHome}: $LiberiGb GB"
$ServeGb = 0
foreach ($m in @($E4b) + @(if ($Con26b) { $M26b })) {
    if (-not (Test-Path (Join-Path $MedHome "modelli\$($m.Gguf).ok"))) { $ServeGb += $m.Gb }
}
if ($LiberiGb -lt $ServeGb) { Errore "servono circa $ServeGb GB liberi per i modelli" }

# ---------------------------------------------------------------- Python
Passo 'Cerco Python 3.10 o più recente'
# Come START-HERE.bat di Colibri: il launcher py prima, poi python (che può essere l'alias del
# Microsoft Store, che non è Python), poi le installazioni per utente.
function Python-Va([string]$exe, [string[]]$pre) {
    try {
        & $exe @pre -c 'import sys; sys.exit(0 if sys.version_info >= (3, 10) else 1)' 2>$null | Out-Null
        return $LASTEXITCODE -eq 0
    } catch { return $false }
}
function Trova-Python {
    if ((Get-Command py -ErrorAction SilentlyContinue) -and (Python-Va 'py' @('-3'))) {
        return (& py -3 -c 'import sys; print(sys.executable)').Trim()
    }
    if ((Get-Command python -ErrorAction SilentlyContinue) -and (Python-Va 'python' @())) {
        return (& python -c 'import sys; print(sys.executable)').Trim()
    }
    foreach ($v in '314', '313', '312', '311', '310') {
        $p = Join-Path $env:LOCALAPPDATA "Programs\Python\Python$v\python.exe"
        if ((Test-Path $p) -and (Python-Va $p @())) { return $p }
    }
    return $null
}
$PyBase = Trova-Python
if (-not $PyBase) {
    if (Get-Command winget -ErrorAction SilentlyContinue) {
        $r = Read-Host '  Python non c''è. Lo installo ora con winget, solo per questo utente? [S/n]'
        if ($r -eq '' -or $r -match '^[sSyY]') {
            & winget install -e --id Python.Python.3.12 --scope user --accept-source-agreements --accept-package-agreements
            $PyBase = Trova-Python
        }
    }
    if (-not $PyBase) {
        Errore 'installa Python 3.12 da https://www.python.org/downloads/ (spunta "Add python.exe to PATH"), poi rilancia INSTALLA.bat'
    }
}
Write-Host "  Python: $PyBase"
# Un Python tutto per MedAgent (venv), con pypdf per leggere i PDF
$Venv = Join-Path $MedHome 'python'
$Py = Join-Path $Venv 'Scripts\python.exe'
if (-not (Test-Path $Py)) { Esegui (Join-Path $MedHome 'log\venv.log') $PyBase @('-m', 'venv', $Venv) }
Esegui (Join-Path $MedHome 'log\pip.log') $Py @('-m', 'pip', 'install', '--disable-pip-version-check', '-q', '--upgrade', 'pypdf')

# ---------------------------------------------------------------- Colibri
Passo "Scarico Colibri con Gemma 4 (commit $($ColibriCommit.Substring(0, 8)))"
$Colibri = Join-Path $MedHome 'colibri'
# Un modello acceso tiene aperto gemma4.exe, che Windows non lascia sostituire: lo spengo. Prima
# con coli stop, poi chiudendo i processi rimasti che girano da questa cartella: il motore
# (gemma4.exe) e il gateway (python con coli nella riga di comando).
function Ferma-Modello {
    $coliVecchio = Join-Path $Colibri 'c\coli'
    if ((Test-Path $coliVecchio) -and (Test-Path $Py)) {
        $vecchia = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        & $Py $coliVecchio stop --port $Porta *> $null
        $ErrorActionPreference = $vecchia
    }
    $cartella = (Join-Path $Colibri 'c').ToLower()
    $llama = (Join-Path $MedHome 'llama').ToLower()                   # llama.cpp, se è installato
    $router = (Join-Path $MedHome 'strumenti\router.py').ToLower()   # il router dei modelli
    Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
        ($_.Name -eq 'gemma4.exe' -and $_.ExecutablePath -and $_.ExecutablePath.ToLower().StartsWith($cartella)) -or
        ($_.Name -eq 'llama-server.exe' -and $_.ExecutablePath -and $_.ExecutablePath.ToLower().StartsWith($llama)) -or
        ($_.Name -like 'python*' -and $_.CommandLine -and ($_.CommandLine.ToLower().Contains($cartella) -or
                                                           $_.CommandLine.ToLower().Contains($router)))
    } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
}
# Una copia su un file che può essere ancora bloccato qualche istante (un processo appena chiuso,
# l'antivirus che esamina un eseguibile nuovo): riprova per una decina di secondi.
function Copia-Con-Riprova([string]$da, [string]$a) {
    for ($i = 0; $i -lt 10; $i++) {
        try { Copy-Item -Force $da $a; return } catch { Start-Sleep -Seconds 1 }
    }
    Errore "non riesco a scrivere ${a}: è in uso da un altro programma. Chiudi le finestre di medagent, oppure termina gemma4.exe da Gestione attività, poi rilancia INSTALLA.bat"
}
Ferma-Modello
$FattoColibri = Join-Path $Colibri '.commit'
if ((Test-Path $FattoColibri) -and ((Get-Content -Raw $FattoColibri).Trim() -eq $ColibriCommit)) {
    Write-Host '  già presente'
} else {
    $tmp = Join-Path $env:TEMP "medagent-colibri-$PID"
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    $zip = Join-Path $tmp 'colibri.zip'
    Scarica "https://codeload.github.com/PaoloPasianot/colibri-gemma/zip/$ColibriCommit" $zip
    # solo la cartella c (motori, coli, gateway): 36 MB invece di 97, e percorsi corti
    $radice = "colibri-gemma-$ColibriCommit"
    $tar = Join-Path $env:SystemRoot 'System32\tar.exe'
    if (Test-Path $tar) { & $tar -xf $zip -C $tmp "$radice/c"; if ($LASTEXITCODE -ne 0) { Errore 'non riesco a estrarre Colibri' } }
    else { Expand-Archive -Path $zip -DestinationPath $tmp -Force }
    if (Test-Path $Colibri) { Remove-Item -Recurse -Force $Colibri }
    New-Item -ItemType Directory -Force -Path $Colibri | Out-Null
    Move-Item (Join-Path $tmp "$radice\c") (Join-Path $Colibri 'c')
    Remove-Item -Recurse -Force $tmp
    Set-Content -Path $FattoColibri -Value $ColibriCommit
}

# Il motore: la versione AVX2 se il processore la regge (senza un modello esce con 2, l'uso;
# senza le istruzioni che le servono esce con 1 e lo dice), altrimenti quella base.
Passo 'Scelgo il motore per questo processore'
$Motore = Join-Path $Colibri 'c\gemma4.exe'
$scelto = $null
Ferma-Modello
foreach ($v in 'avx2', 'base') {
    Copia-Con-Riprova (Join-Path $Qui "motore\gemma4-$v.exe") $Motore
    Unblock-File $Motore -ErrorAction SilentlyContinue
    $p = Start-Process -FilePath $Motore -NoNewWindow -Wait -PassThru `
        -RedirectStandardError (Join-Path $MedHome 'log\motore.log') -RedirectStandardOutput (Join-Path $MedHome 'log\motore-out.log')
    if ($p.ExitCode -eq 2) { $scelto = $v; break }
}
if (-not $scelto) { Get-Content (Join-Path $MedHome 'log\motore.log') | Write-Host; Errore 'il motore non parte su questo processore' }
Write-Host "  motore: $scelto"

# ---------------------------------------------------------------- modelli
# Un modello: scaricato (riprendendo un download interrotto), verificato con la sua impronta e
# importato in modelli\ID, dove lo cerca il router.
function Installa-Modello($m) {
    Passo "Scarico il modello $($m.Gguf) da Hugging Face"
    $file = Join-Path $MedHome "modelli\$($m.Gguf)"
    if ((Test-Path $file) -and (Test-Path "$file.ok")) {
        Write-Host '  già scaricato e verificato'
    } else {
        $parte = "$file.part"
        if (-not (Test-Path $parte) -or (Get-Item $parte).Length -lt $m.Byte) {
            Scarica "https://huggingface.co/$($m.Repo)/resolve/main/$($m.Gguf)" $parte
        }
        Write-Host "  verifico l'impronta SHA-256..."
        $calcolata = (Get-FileHash -Algorithm SHA256 -Path $parte).Hash.ToLower()
        if ($calcolata -ne $m.Sha256) { Remove-Item -Force $parte; Errore "impronta diversa ($calcolata): file corrotto, rilancia l'installazione" }
        Move-Item -Force $parte $file
        Set-Content -Path "$file.ok" -Value $m.Sha256
    }
    $dir = Join-Path $MedHome "modelli\$($m.Id)"
    Esegui (Join-Path $MedHome "log\import-$($m.Id).log") $Py @((Join-Path $Colibri 'c\coli'), 'import', '--out', $dir, $file)
    Write-Host "  modello pronto: $dir"
}
Installa-Modello $E4b
if ($Con26b) { Installa-Modello $M26b }
$DirModello = Join-Path $MedHome "modelli\$ModelloId"
# I percorsi del consulto clinico, tra apici singoli nello YAML (un apice nel percorso si raddoppia)
function Yaml-Apici([string]$t) { $t.Replace("'", "''") }
$config = (Leggi-Testo (Join-Path $Pacchetto 'goose\config.yaml')).Replace('@PORTA@', $Porta).Replace('@MODELLO_ID@', $ModelloId).
    Replace('@PY@', (Yaml-Apici $Py)).Replace('@CONSULTO@', (Yaml-Apici (Join-Path $MedHome 'strumenti\consulto.py'))).
    Replace('@COMPITO_CONSULTO@', (Yaml-Apici (Join-Path $MedHome 'compiti\consulto.md')))
Scrivi-Testo (Join-Path $MedHome 'goose\config\config.yaml') $config
Scrivi-Testo (Join-Path $MedHome 'goose\sistema.md') (Leggi-Testo (Join-Path $Qui 'sistema.md'))
# Sostituiscono le skill integrate di goose (ricerca web, documentazione di goose)
$skills = Join-Path $MedHome 'goose\config\skills'
Remove-Item -Recurse -Force $skills -ErrorAction SilentlyContinue
Copy-Item -Recurse -Force (Join-Path $Pacchetto 'goose\skills') $skills
Copy-Item -Force (Join-Path $Pacchetto 'ricette\*.yaml') (Join-Path $MedHome 'ricette')
Copy-Item -Force (Join-Path $Pacchetto 'compiti\*.md') (Join-Path $MedHome 'compiti')
foreach ($f in 'chiedi', 'estrai', 'leggi.py', 'scheda.py', 'modello.py', 'finestra.py', 'coda.py', 'tastiera.py', 'router.py', 'consulto.py',
             'hardware.py', 'piano.py', 'motori.py', 'misura.py',
             'pagina\index.html', 'pagina\pagina.css', 'pagina\pagina.js') {
    Copy-Item -Force (Join-Path $Pacchetto $f) (Join-Path $MedHome "strumenti\$f")
}
# I moduli di RAM e le NPU, che hardware.py chiede a Windows con PowerShell
Copy-Item -Force (Join-Path $Qui 'hardware.ps1') (Join-Path $MedHome 'strumenti\hardware.ps1')
Copy-Item -Force (Join-Path $Qui 'leggi.cmd') (Join-Path $MedHome 'strumenti\leggi.cmd')
# L'OCR di Windows per scansioni e foto, chiamato da leggi.py
Copy-Item -Force (Join-Path $Qui 'ocr.ps1') (Join-Path $MedHome 'strumenti\ocr.ps1')
Copy-Item -Force (Join-Path $Qui 'medagent.cmd') (Join-Path $MedHome 'bin\medagent.cmd')
# medagent.ps1 fuori dal PATH: in bin PowerShell lo preferirebbe a medagent.cmd, e la politica di
# esecuzione predefinita lo bloccherebbe (medagent.cmd lo lancia con -ExecutionPolicy Bypass)
Copy-Item -Force (Join-Path $Qui 'medagent.ps1') (Join-Path $MedHome 'strumenti\medagent.ps1')
Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $MedHome 'bin\medagent.ps1')
$conf = [ordered]@{ modello_id = $ModelloId; dir_modello = $DirModello; porta = $Porta; ctx = $Ctx; cap = $Cap; py = $Py }
Scrivi-Testo (Join-Path $MedHome 'medagent.json') ($conf | ConvertTo-Json)

# `medagent` da qualunque terminale: bin nel PATH dell'utente. Dal registro, senza espandere le
# %VARIABILI% che il PATH già contiene; poi una variabile scritta con .NET avvisa le finestre nuove.
$bin = Join-Path $MedHome 'bin'
$chiave = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $true)
$pathUtente = [string]$chiave.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
if (($pathUtente -split ';') -notcontains $bin) {
    $chiave.SetValue('Path', (($pathUtente.TrimEnd(';') + ";$bin").TrimStart(';')), [Microsoft.Win32.RegistryValueKind]::ExpandString)
    Write-Host "  aggiunto $bin al PATH dell'utente"
}
$chiave.Close()
[Environment]::SetEnvironmentVariable('MEDAGENT_HOME', $MedHome, 'User')

# Un'icona sul desktop che apre la finestra di MedAgent, senza terminale: il servizio gira in una
# finestra nascosta finché non si preme Spegni nella pagina (o `medagent ferma`).
try {
    $collegamento = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'MedAgent.lnk'))
    $collegamento.TargetPath = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $collegamento.Arguments = '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + (Join-Path $MedHome 'strumenti\medagent.ps1') + '" finestra'
    $collegamento.WorkingDirectory = $MedHome
    $collegamento.Description = 'MedAgent: i documenti in arrivo e le loro schede'
    $collegamento.WindowStyle = 7   # ridotta a icona
    $collegamento.Save()
    Write-Host '  icona MedAgent creata sul desktop'
} catch {
    Write-Host "  non riesco a creare l'icona sul desktop: usa il comando medagent finestra" -ForegroundColor Yellow
}

# Com'è fatto questo PC e come ci possono girare i modelli. Se c'è una scheda video che vale la
# prova, scarica llama.cpp, il motore che la sa usare, nei soli pacchetti che servono (fino a circa
# 800 MB con una scheda NVIDIA), poi prova i modelli sul processore e sulla scheda e tiene per ognuno
# il modo più veloce che risponde giusto (piano.json): qualche minuto, una volta sola finché il PC
# resta com'è. Senza una scheda adatta non scarica e non misura niente. Con MEDAGENT_SCHEDA=no lo
# salta. Un errore qui non conta: l'installazione è già riuscita, e i modelli girano sul processore.
Passo 'Questo PC'
$vecchia = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
& $Py -I (Join-Path $MedHome 'strumenti\misura.py') --casa $MedHome --porta $Porta --ctx $Ctx --prepara
if ($LASTEXITCODE -ne 0) { Write-Host "  (la scheda video non è stata messa al lavoro: medagent hardware dice com'è fatto il PC)" }
$ErrorActionPreference = $vecchia

Passo 'Fatto'
Write-Host @"

MedAgent è installato in $MedHome (motore $scelto).
Modello veloce (chat, schede): MedGemma 2 E4B. Modello clinico (referti): $(if ($Con26b) { "MedGemma 2 26B-A4B, $Cap esperti per strato in RAM" } else { 'lo stesso E4B; con INSTALLA.bat 26b si aggiunge il 26B' }).

Per lavorare senza terminale: doppio clic sull'icona MedAgent del desktop, poi salva o stampa
in PDF i documenti in $MedHome\arrivo.

Dal terminale, aprendone uno NUOVO (PowerShell o Prompt dei comandi):
  medagent finestra              la finestra con i documenti in arrivo e le loro schede
  medagent                       chat con l'agente (/exit per uscire)
  medagent referto FILE          analisi di un referto con il modello clinico (PDF, Word, scansioni...)
  medagent estrai FILE           la scheda del documento, ricontrollata sul testo
  medagent chiedi "DOMANDA"      apre la chat con questa domanda
  medagent clinico               la chat con il modello clinico
  medagent ferma                 spegne i modelli e libera la RAM
"@
