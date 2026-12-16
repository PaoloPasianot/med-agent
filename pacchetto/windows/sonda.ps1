# sonda: descrive com'è fatta la finestra di un programma (Millewin, Chrome con il portale,
# Doctolib), per capire se MedAgent può leggerla e scriverci attraverso l'accessibilità di Windows.
#
#   doppio clic su SONDA.bat      poi, entro 8 secondi, clic sulla finestra e sul campo da esaminare
#   SONDA.bat -Chiaro             senza mascherare i testi: SOLO con un paziente di prova
#   SONDA.bat -Secondi 15         più tempo per arrivare alla finestra
#
# Non modifica niente, non scrive nei programmi e non usa la rete: legge l'albero di UI Automation
# (lo stesso che usano i lettori di schermo) e salva un file di testo accanto a questo script.
# I testi che possono contenere dati di un paziente sono mascherati: le lettere diventano x, le
# cifre 9. Restano in chiaro solo i nomi di pulsanti, menu, schede e le etichette che finiscono
# con i due punti, se non contengono date o codici. La mascheratura è una precauzione, non una
# garanzia: il file va guardato prima di darlo a qualcuno, e la sonda va lanciata di preferenza
# su un paziente di prova. Non serve MedAgent installato. Windows PowerShell 5.1 (Windows 10 e 11).
param(
    [int]$Secondi = 8,
    [switch]$Chiaro,
    [int]$Profondita = 40,
    [int]$Massimo = 5000,
    [string]$Uscita = ''
)
$ErrorActionPreference = 'Stop'
$Qui = Split-Path -Parent $MyInvocation.MyCommand.Path

# Lettere in x, cifre in 9: resta la forma del testo (lunghezza, spazi, punteggiatura), non il contenuto.
function Maschera([string]$testo) {
    if (-not $testo) { return '' }
    $t = [regex]::Replace($testo, '[\p{Ll}\p{Lo}\p{Lm}]', 'x')
    $t = [regex]::Replace($t, '[\p{Lu}\p{Lt}]', 'X')
    $t = [regex]::Replace($t, '\d', '9')
    $t = [regex]::Replace($t, '[\r\n\t]+', ' ')
    if ($t.Length -gt 80) { $t = $t.Substring(0, 80) + '...' }
    return $t
}
# I tipi di controllo il cui nome è un'etichetta del programma, non un dato del paziente.
$TipiInChiaro = @('Button', 'MenuItem', 'Menu', 'MenuBar', 'Tab', 'TabItem', 'CheckBox', 'RadioButton',
    'ToolBar', 'Header', 'HeaderItem', 'Group', 'SplitButton')
function Nome-Da-Mostrare([string]$tipo, [string]$nome) {
    if (-not $nome) { return '' }
    $pulito = [regex]::Replace($nome, '[\r\n\t]+', ' ')
    if ($pulito.Length -gt 80) { $pulito = $pulito.Substring(0, 80) + '...' }
    if ($Chiaro) { return $pulito }
    # Anche un menu può contenere un dato: l'elenco delle finestre aperte ("1 Cartella di ..."),
    # una data, un codice. In quei casi si maschera comunque.
    if ($pulito -match '^&?\d+\s' -or $pulito -match '\d{2}[/.\-]\d{2}|\d{4,}') { return (Maschera $nome) }
    if ($TipiInChiaro -contains $tipo) { return $pulito }
    if ($pulito.TrimEnd().EndsWith(':') -and $pulito.Length -le 40) { return $pulito }   # un'etichetta: "Cognome:"
    return (Maschera $nome)
}
# Da quale ambiente di sviluppo viene una finestra, dal nome della sua classe.
function Ambiente([string]$classe) {
    if (-not $classe) { return $null }
    if ($classe -match '^(FNWN[DS]|pbdw|PBTabControl|PowerBuilder)') { return 'PowerBuilder' }
    if ($classe -match '^Thunder(RT6|Form|TextBox|CommandButton)') { return 'Visual Basic 6' }
    if ($classe -match '^WindowsForms10\.') { return '.NET Windows Forms' }
    if ($classe -match '^HwndWrapper\[') { return '.NET WPF' }
    if ($classe -match '^(TForm|TEdit|TMemo|TPanel|TButton|TDBGrid|TStringGrid|TPageControl|TcxGrid|TApplication)') { return 'Delphi / C++Builder' }
    if ($classe -match '^Chrome_(WidgetWin|RenderWidgetHostHWND)') { return 'Chromium (Chrome, Edge, Electron)' }
    if ($classe -match '^Mozilla') { return 'Firefox' }
    if ($classe -match '^SunAwt') { return 'Java' }
    if ($classe -match '^Qt\d*\w*Window') { return 'Qt' }
    if ($classe -match '^Afx:') { return 'MFC (Visual C++)' }
    if ($classe -match '^(VFP|vfp)\w*') { return 'Visual FoxPro' }
    if ($classe -match '^(OpusApp|XLMAIN|_Ww[A-Z])') { return 'Microsoft Office' }
    return $null
}

# Se lo script è stato solo caricato (con il punto, per provarne le funzioni), si ferma qui.
if ($MyInvocation.InvocationName -eq '.') { return }

Write-Host ''
Write-Host 'SONDA DI MEDAGENT' -ForegroundColor Cyan
Write-Host 'Descrive com''è fatta una finestra (pulsanti, campi, menu). Non modifica niente e non usa la rete.'
if ($Chiaro) {
    Write-Host 'ATTENZIONE: modalità -Chiaro, i testi NON sono mascherati. Usala solo con un paziente di prova.' -ForegroundColor Yellow
} else {
    Write-Host 'I testi che possono contenere dati di un paziente vengono mascherati (lettere in x, cifre in 9).'
}
try {
    Add-Type -AssemblyName UIAutomationClient
    Add-Type -AssemblyName UIAutomationTypes
} catch {
    Write-Host "ERRORE: su questo PC manca UI Automation (.NET Framework 3.0 o più recente): $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
$AE = [System.Windows.Automation.AutomationElement]
$Camminatore = [System.Windows.Automation.TreeWalker]::ControlViewWalker

Write-Host ''
Write-Host "Ora hai $Secondi secondi: clicca sulla finestra da esaminare e, dentro, sul campo in cui scriveresti." -ForegroundColor Green
for ($i = $Secondi; $i -gt 0; $i--) { Write-Host -NoNewline "$i "; Start-Sleep -Seconds 1 }
Write-Host ''

# Il controllo che ha il cursore, e da lì su fino alla finestra principale.
try { $fuoco = $AE::FocusedElement } catch { $fuoco = $null }
if (-not $fuoco) { Write-Host 'ERRORE: nessun controllo ha il cursore. Riprova cliccando dentro la finestra.' -ForegroundColor Red; exit 1 }
$finestra = $fuoco
try {
    while ($true) {
        $genitore = $Camminatore.GetParent($finestra)
        if (-not $genitore -or $genitore -eq $AE::RootElement) { break }
        $finestra = $genitore
    }
} catch { }

$idProcesso = 0
try { $idProcesso = $finestra.Current.ProcessId } catch { }
if ($idProcesso -eq $PID) { Write-Host 'ERRORE: il cursore è rimasto in questa finestra. Riprova e clicca sul programma da esaminare.' -ForegroundColor Red; exit 1 }
$processo = $null; $eseguibile = ''; $versione = ''; $prodotto = ''; $ditta = ''
try {
    $processo = Get-Process -Id $idProcesso
    $eseguibile = $processo.Path
    if ($eseguibile) {
        $info = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($eseguibile)
        $versione = $info.FileVersion; $prodotto = $info.ProductName; $ditta = $info.CompanyName
    }
} catch { }
$nomeProcesso = if ($processo) { $processo.ProcessName } else { "processo-$idProcesso" }

# Una riga per controllo.
$righe = New-Object System.Collections.Generic.List[string]
$stat = @{ totale = 0; conNome = 0; campi = 0; campiConNome = 0; scrivibili = 0; pulsanti = 0; errori = 0 }
$classi = @{}; $ambienti = @{}; $tipi = @{}
$script:troncato = $false

function Descrivi($el, [int]$livello) {
    $c = $el.Current
    $tipo = $c.ControlType.ProgrammaticName -replace '^ControlType\.', ''
    $nome = $c.Name; $classe = $c.ClassName
    $motivi = @()
    foreach ($p in $el.GetSupportedPatterns()) { $motivi += ($p.ProgrammaticName -replace 'PatternIdentifiers\.Pattern$', '' -replace 'Pattern$', '') }
    $valore = $null; $solaLettura = $null
    if ($motivi -contains 'Value') {
        try {
            $v = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
            $valore = $v.Current.Value; $solaLettura = $v.Current.IsReadOnly
        } catch { }
    }
    $stat.totale++
    if ($nome) { $stat.conNome++ }
    $tipi[$tipo] = 1 + [int]$tipi[$tipo]
    if ($classe) {
        $classi[$classe] = 1 + [int]$classi[$classe]
        $a = Ambiente $classe
        if ($a) { $ambienti[$a] = 1 + [int]$ambienti[$a] }
    }
    $eCampo = @('Edit', 'Document', 'ComboBox', 'Spinner') -contains $tipo
    if ($eCampo) { $stat.campi++; if ($nome) { $stat.campiConNome++ } }
    if ($solaLettura -eq $false) { $stat.scrivibili++ }
    if ($tipo -eq 'Button' -and $nome) { $stat.pulsanti++ }

    $riga = ('  ' * $livello) + $tipo
    if ($nome) { $riga += ' "' + (Nome-Da-Mostrare $tipo $nome) + '"' }
    if ($c.AutomationId) { $riga += " id=$($c.AutomationId)" }
    if ($classe) { $riga += " classe=$classe" }
    if ($c.FrameworkId) { $riga += " fw=$($c.FrameworkId)" }
    if ($motivi.Count) { $riga += ' {' + ($motivi -join ',') + '}' }
    if ($null -ne $valore) {
        $mostrato = if ($Chiaro) { [regex]::Replace($valore, '[\r\n\t]+', ' ') } else { Maschera $valore }
        if ($mostrato.Length -gt 80) { $mostrato = $mostrato.Substring(0, 80) + '...' }
        $riga += ' valore="' + $mostrato + '"' + $(if ($solaLettura) { ' (sola lettura)' } else { ' (scrivibile)' })
    }
    if (-not $c.IsEnabled) { $riga += ' [disattivato]' }
    if ($c.IsKeyboardFocusable) { $riga += ' [tastiera]' }
    if ($c.HasKeyboardFocus) { $riga += ' <== IL CURSORE E'' QUI' }
    $r = $c.BoundingRectangle
    if (-not $r.IsEmpty) { $riga += (' @{0},{1} {2}x{3}' -f [int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height) }
    return $riga
}

function Visita($el, [int]$livello) {
    if ($stat.totale -ge $Massimo) { $script:troncato = $true; return }
    try { $righe.Add((Descrivi $el $livello)) } catch { $stat.errori++; $righe.Add(('  ' * $livello) + '(controllo non leggibile)') }
    if ($livello -ge $Profondita) { return }
    if ($stat.totale % 200 -eq 0) { Write-Host -NoNewline '.' }
    try { $figlio = $Camminatore.GetFirstChild($el) } catch { $stat.errori++; return }
    while ($figlio) {
        Visita $figlio ($livello + 1)
        if ($script:troncato) { return }
        try { $figlio = $Camminatore.GetNextSibling($figlio) } catch { $stat.errori++; return }
    }
}

Write-Host "Esamino la finestra di $nomeProcesso..."
$inizio = Get-Date
Visita $finestra 0
Write-Host ''
$durata = [int]((Get-Date) - $inizio).TotalSeconds

# Il controllo con il cursore, descritto a parte: è quello in cui MedAgent dovrebbe scrivere.
$rigaFuoco = ''
try { $rigaFuoco = (Descrivi $fuoco 0) } catch { $rigaFuoco = '(non leggibile)' }
$stat.totale--   # Descrivi lo ha contato due volte

# Il giudizio, con tre soglie semplici.
$giudizio = 'OPACA'
$spiegazione = 'l''accessibilità non mostra i controlli della finestra: per scriverci serviranno la tastiera (tasti e tabulazioni in sequenza fissa) e, per leggere, l''immagine dello schermo.'
if ($stat.totale -ge 15 -and $stat.conNome -ge 8) {
    if ($stat.scrivibili -ge 1 -and $stat.campiConNome -ge 1) {
        $giudizio = 'LEGGIBILE'
        $spiegazione = 'i campi hanno un nome e si possono scrivere attraverso l''accessibilità: è la strada più affidabile.'
    } else {
        $giudizio = 'PARZIALE'
        $spiegazione = 'menu e pulsanti si vedono, ma i campi non hanno un nome o non si possono scrivere direttamente: si potrà navigare con l''accessibilità e scrivere con la tastiera.'
    }
}
$ambiente = ($ambienti.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 1).Key
if (-not $ambiente) { $ambiente = 'non riconosciuto (vedi le classi qui sotto)' }

$testa = New-Object System.Collections.Generic.List[string]
$testa.Add('SONDA DI MEDAGENT - ' + (Get-Date -Format 'yyyy-MM-dd HH:mm'))
$testa.Add($(if ($Chiaro) { 'TESTI IN CHIARO: questo file può contenere dati di un paziente.' } else { 'Testi mascherati: lettere in x, cifre in 9. In chiaro solo pulsanti, menu, schede ed etichette con i due punti.' }))
$testa.Add('')
$testa.Add("Programma:   $nomeProcesso" + $(if ($prodotto) { " ($prodotto" + $(if ($ditta) { ", $ditta" }) + ')' }))
$testa.Add("Versione:    $versione")
$testa.Add("Eseguibile:  " + $(if ($eseguibile) { Split-Path -Leaf $eseguibile } else { 'non leggibile: se il programma gira come amministratore, rilancia la sonda come amministratore' }))
$testa.Add("Windows:     $([Environment]::OSVersion.Version)  PowerShell $($PSVersionTable.PSVersion)")
$testa.Add("Ambiente:    $ambiente")
$testa.Add('')
$testa.Add("GIUDIZIO:    $giudizio - $spiegazione")
$testa.Add('')
$testa.Add("Controlli:   $($stat.totale) in $durata s" + $(if ($script:troncato) { " (elenco troncato a $Massimo)" }) + $(if ($stat.errori) { ", $($stat.errori) non leggibili" }))
$testa.Add("  con un nome:              $($stat.conNome)")
$testa.Add("  campi (testo, elenchi):   $($stat.campi), di cui $($stat.campiConNome) con un nome")
$testa.Add("  scrivibili direttamente:  $($stat.scrivibili)")
$testa.Add("  pulsanti con un nome:     $($stat.pulsanti)")
$testa.Add('')
$testa.Add('Il controllo con il cursore:')
$testa.Add("  $rigaFuoco")
$testa.Add('')
$testa.Add('Tipi di controllo:  ' + (($tipi.GetEnumerator() | Sort-Object Value -Descending | ForEach-Object { "$($_.Key) $($_.Value)" }) -join ', '))
$testa.Add('Classi più frequenti:')
foreach ($v in ($classi.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 20)) { $testa.Add(('  {0,5}  {1}' -f $v.Value, $v.Key)) }
$testa.Add('')
$testa.Add('ALBERO DEI CONTROLLI (un livello di rientro per ogni contenitore)')
$testa.Add('  tipo "nome" id=... classe=... fw=ambiente {cosa sa fare} valore="..." [tastiera] @x,y larghezza x altezza')
$testa.Add('')

if (-not $Uscita) {
    $sicuro = [regex]::Replace($nomeProcesso, '[^\w.-]', '_')
    $Uscita = Join-Path $Qui ("sonda-$sicuro-" + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.txt')
}
[System.IO.File]::WriteAllLines($Uscita, [string[]](@($testa) + @($righe)), (New-Object System.Text.UTF8Encoding $true))

Write-Host ''
Write-Host "Programma:  $nomeProcesso $versione"
Write-Host "Ambiente:   $ambiente"
Write-Host "Controlli:  $($stat.totale), con un nome $($stat.conNome), campi $($stat.campi), scrivibili $($stat.scrivibili)"
$colore = if ($giudizio -eq 'LEGGIBILE') { 'Green' } elseif ($giudizio -eq 'PARZIALE') { 'Yellow' } else { 'Red' }
Write-Host "GIUDIZIO:   $giudizio" -ForegroundColor $colore
Write-Host "            $spiegazione"
Write-Host ''
Write-Host "Risultato salvato in: $Uscita"
if ($Chiaro) { Write-Host 'Il file è in chiaro: aprilo e controlla che non ci siano dati di pazienti veri prima di darlo a qualcuno.' -ForegroundColor Yellow }
else { Write-Host 'Il file è mascherato, ma aprilo e dagli un''occhiata prima di darlo a qualcuno.' }
Write-Host 'Ripeti la sonda su ogni finestra che conta: la scheda del paziente, gli accertamenti, la ricetta, il portale in Chrome.'
