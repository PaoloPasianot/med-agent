# comune.ps1: quello che serve alle prove della finestra (prova-finestra.ps1, prova-lavori.ps1): leggere
# la finestra attraverso l'accessibilità di Windows, aspettare, premere, fotografare. Chi lo include
# deve avere $OutDir e, dopo averla avviata, l'applicazione in $app.
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing
$Automation = [System.Windows.Automation.AutomationElement]

# Un'annotazione di GitHub Actions; fuori da GitHub è una riga qualunque.
function Annotate([string]$kind, [string]$title, [string]$text) {
    $line = $text -replace '\s+', ' '
    if ($line.Length -gt 1800) { $line = $line.Substring(0, 1800) + '…' }
    Write-Host "::$kind title=$title::$line"
}

# Si percorre l'albero passo per passo, come un lettore di schermo: una ricerca sola su tutta la
# finestra si ferma davanti alla pagina web e perde quello che viene dopo.
$Cache = New-Object System.Windows.Automation.CacheRequest
foreach ($property in $Automation::ControlTypeProperty, $Automation::NameProperty, $Automation::AutomationIdProperty, $Automation::FrameworkIdProperty, $Automation::IsEnabledProperty) {
    $Cache.Add($property)
}

function Get-Branch($parent, [int]$depth) {
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    for ($element = $walker.GetFirstChild($parent, $Cache); $element; $element = $walker.GetNextSibling($element, $Cache)) {
        [pscustomobject]@{
            Element   = $element
            Type      = $element.Cached.ControlType.ProgrammaticName -replace 'ControlType\.', ''
            Name      = $element.Cached.Name
            Id        = $element.Cached.AutomationId
            Framework = $element.Cached.FrameworkId
            Enabled   = $element.Cached.IsEnabled
        }
        if ($depth -lt 60) { Get-Branch $element ($depth + 1) }
    }
}

function Get-Tree {
    # Mentre la finestra si compone la lettura dell'albero può fallire: si riprova.
    for ($attempt = 0; $attempt -lt 6; $attempt++) {
        try { return @(Get-Branch $Automation::FromHandle($script:app.MainWindowHandle) 0) } catch { Start-Sleep -Milliseconds 300 }
    }
}

function Get-Visible { (Get-Tree | Where-Object { $_.Name } | ForEach-Object { "$($_.Type):$($_.Name)" } | Select-Object -Unique) -join ' | ' }

function Wait-For([string]$what, [scriptblock]$test, [int]$seconds = 30) {
    for ($i = 0; $i -lt $seconds * 2; $i++) {
        $script:app.Refresh()
        if ($script:app.HasExited) { throw "L'applicazione si è chiusa mentre aspettavo: $what" }
        $found = & $test
        if ($found) { return $found }
        Start-Sleep -Milliseconds 500
    }
    throw "Non trovato dopo $seconds secondi: $what. Nella finestra: $(Get-Visible)"
}

function Wait-Name([string]$name, [int]$seconds = 30) {
    Wait-For "'$name'" { Get-Tree | Where-Object { $_.Name -eq $name } | Select-Object -First 1 } $seconds
}

# Sceglie una voce del menu o preme un pulsante, come fa una tecnologia assistiva.
function Invoke-Element($item) {
    $pattern = $null
    if ($item.Element.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern)) { $pattern.Select(); return }
    if ($item.Element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) { $pattern.Invoke(); return }
    throw "'$($item.Name)' non si può né scegliere né premere"
}

function Open-Page([scriptblock]$match, [string]$what) {
    $item = Wait-For "la voce di menu $what" {
        Get-Tree | Where-Object $match | Where-Object {
            $p = $null
            $_.Element.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p) -or
            $_.Element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$p)
        } | Select-Object -First 1
    }
    Invoke-Element $item
}

# Apre una riga che si espande (per esempio le impostazioni avanzate).
function Open-Expander([string]$name) {
    $item = Wait-For "la riga '$name'" {
        Get-Tree | Where-Object { $_.Name -eq $name } | Where-Object {
            $p = $null
            $_.Element.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$p)
        } | Select-Object -First 1
    }
    $item.Element.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
}

# Mouse e tastiera veri, per la scrittura guidata: il clic dà il fuoco, il tasto globale lo preme "il medico".
Add-Type -Namespace MedAgentProva -Name Ingresso -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, System.UIntPtr extra);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, System.UIntPtr extra);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool PrintWindow(System.IntPtr window, System.IntPtr context, uint flags);
'@

function Click-Element($element) {
    $r = $element.Current.BoundingRectangle
    [MedAgentProva.Ingresso]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null
    [MedAgentProva.Ingresso]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
    [MedAgentProva.Ingresso]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
}

# Preme insieme i tasti (codici di Windows) e li rilascia in ordine inverso.
function Press-Keys([byte[]]$keys) {
    foreach ($key in $keys) { [MedAgentProva.Ingresso]::keybd_event($key, 0, 0, [UIntPtr]::Zero) }
    [array]::Reverse($keys)
    foreach ($key in $keys) { [MedAgentProva.Ingresso]::keybd_event($key, 0, 2, [UIntPtr]::Zero) }
}

function Find-Named([string]$type, [string]$name) {
    Wait-For "$type '$name'" { Get-Tree | Where-Object { $_.Type -eq $type -and $_.Name -eq $name } | Select-Object -First 1 }
}

# L'immagine è della sola finestra di MedAgent: se il medico ne ha un'altra davanti, quella non si fotografa.
function Save-Shot([string]$name) {
    Start-Sleep -Milliseconds 500        # l'albero cambia un attimo prima dell'immagine
    try {
        $r = $Automation::FromHandle($script:app.MainWindowHandle).Current.BoundingRectangle
        $bitmap = New-Object System.Drawing.Bitmap ([int]$r.Width), ([int]$r.Height)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $context = $graphics.GetHdc()
        [MedAgentProva.Ingresso]::PrintWindow($script:app.MainWindowHandle, $context, 2) | Out-Null
        $graphics.ReleaseHdc($context)
        $bitmap.Save((Join-Path $OutDir "$name.png"))
        $graphics.Dispose(); $bitmap.Dispose()
    } catch { Write-Host "Immagine $name non salvata: $($_.Exception.Message)" }
}

# I controlli senza nome non li può usare chi adopera un lettore di schermo.
function Assert-Named([string]$where) {
    $unnamed = @(Get-Tree | Where-Object { $_.Type -in 'Button', 'Edit', 'ComboBox', 'List', 'CheckBox', 'ProgressBar', 'Spinner' -and $_.Framework -eq 'XAML' -and -not $_.Name })
    if ($unnamed.Count -gt 0) { throw "Controlli senza nome per le tecnologie assistive in ${where}: " + (($unnamed | ForEach-Object { "$($_.Type)#$($_.Id)" }) -join ', ') }
}

function Select-Choice([string]$box, [string]$choice) {
    $combo = Find-Named 'ComboBox' $box
    $combo.Element.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Invoke-Element (Wait-For "la scelta '$choice'" { Get-Tree | Where-Object { $_.Type -eq 'ListItem' -and $_.Name -eq $choice } | Select-Object -First 1 })
    $combo.Element.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse()
}

# Sceglie un'ora come la sceglie il medico: apre il controllo e gira le due ruote.
function Set-Time([string]$name, [datetime]$time) {
    Invoke-Element (Wait-For "il controllo '$name'" { Get-Tree | Where-Object { $_.Type -eq 'Button' -and $_.Name -like "*$name*" -and $_.Id -eq 'FlyoutButton' } | Select-Object -First 1 })
    foreach ($wheel in @(@('HourLoopingSelector', $time.Hour), @('MinuteLoopingSelector', $time.Minute))) {
        $selector = Wait-For $wheel[0] { Get-Tree | Where-Object { $_.Id -eq $wheel[0] } | Select-Object -First 1 }
        $wanted = [int]$wheel[1]
        for ($turn = 0; $turn -lt 60; $turn++) {
            $items = $selector.Element.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
            $item = $items | Where-Object { $_.Current.Name -match '^\d+' -and [int]($_.Current.Name -replace '\D.*$', '') -eq $wanted } | Select-Object -First 1
            if ($item) { $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); break }
            $selector.Element.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern).ScrollVertical([System.Windows.Automation.ScrollAmount]::LargeIncrement)
            Start-Sleep -Milliseconds 100
        }
        Start-Sleep -Milliseconds 300
    }
    Invoke-Element (Wait-For 'il pulsante che accetta l''ora' { Get-Tree | Where-Object { $_.Id -eq 'AcceptButton' } | Select-Object -First 1 })
}
