# Checks in the UI-test build that a device opens on its drawing with nothing over it, however it's chosen, and that a setting opens only when it is.
# Build first: dotnet build src/RigControl -c Release -p:UiTest=true. Uses made-up devices and a folder of its own; no mouse or keyboard input.
param([string]$Exe = "$PSScriptRoot\..\src\RigControl\bin-uitest\Release\net10.0-windows10.0.26100.0\win-x64\RigControl.exe")
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$A = [System.Windows.Automation.AutomationElement]; $folder = Join-Path ([IO.Path]::GetTempPath()) "RigControl-landing-$PID"; New-Item -ItemType Directory $folder | Out-Null
$env:RIGCONTROL_DEMO = '1'; $env:RIGCONTROL_FOLDER = $folder; $p = Start-Process $Exe -PassThru; $bad = 0
function Find($name) { $all = @($script:root.FindAll('Descendants', (New-Object System.Windows.Automation.PropertyCondition $A::NameProperty, $name)) | Where-Object { @($_.GetSupportedPatterns() | Where-Object ProgrammaticName -match '^(SelectionItem|Invoke|Value)').Count }); $all | Select-Object -First 1 }
function Wait-For($name, $seconds = 8) { $end = (Get-Date).AddSeconds($seconds); do { $e = Find $name; if ($e) { return $e }; Start-Sleep -Milliseconds 150 } while ((Get-Date) -lt $end) }
function Click($name) { $e = Wait-For $name; if (-not $e) { throw "not found: $name" }; $q = $null; if ($e.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$q)) { $q.Select() } else { $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }; Start-Sleep -Milliseconds 700 }
function Chosen($name) { $e = Find $name; $q = $null; $e -and $e.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$q) -and $q.Current.IsSelected }
function Check($ok, $what) { if (-not $ok) { $script:bad++ }; "$(if ($ok) { 'ok  ' } else { 'FAIL' }) $what" }
function Model($name, $how) { Start-Sleep -Milliseconds 500; Check ((Chosen $name) -and (Find 'All settings') -and -not (Find 'Close the settings')) "$name, $how`: its drawing, nothing over it" }
function Search($text, $pick) {
    $box = $script:root.FindFirst('Descendants', (New-Object System.Windows.Automation.AndCondition (New-Object System.Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([System.Windows.Automation.ControlType]::Edit)), (New-Object System.Windows.Automation.PropertyCondition $A::NameProperty, 'Search settings and devices')))
    if (-not $box) { throw 'no search box' }; $box.SetFocus(); $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text); Start-Sleep -Milliseconds 700
    $hit = $script:root.FindAll('Descendants', (New-Object System.Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([System.Windows.Automation.ControlType]::ListItem))) | Where-Object { $_.Current.Name -like $pick } | Select-Object -First 1
    if (-not $hit) { return $false }; $hit.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 1200; $true
}
try {
    $end = (Get-Date).AddSeconds(20); do { Start-Sleep -Milliseconds 200; $p.Refresh() } while ($p.MainWindowHandle -eq 0 -and (Get-Date) -lt $end); $root = $A::FromHandle($p.MainWindowHandle); Start-Sleep 2
    $devices = 'Wireless gaming mouse', 'Wireless headset', 'Hall-effect keyboard', 'Gaming laptop', 'Streaming microphone', '27-inch monitor', 'Wireless gamepad'
    Click 'Devices'; foreach ($d in $devices) { Click $d; Model $d 'from the list' }
    Click 'Hall-effect keyboard'; Click 'All settings'; Check ([bool](Find 'Close the settings')) 'All settings opens them'
    Click 'Keys'; Click 'Wireless headset'; Model 'Wireless headset' 'after settings were open'; Click 'Hall-effect keyboard'; Model 'Hall-effect keyboard' 'whose keys were open before'
    foreach ($d in 'Hall-effect keyboard', 'Wireless headset') {
        Set-Content "$folder\unplugged.txt" $d; Click $d; Click 'Rescan'; Start-Sleep 3; Check (-not (Find $d)) "$d is gone while unplugged"
        Remove-Item "$folder\unplugged.txt"; [void](Wait-For 'Rescan'); Click 'Rescan'; [void](Wait-For $d); Start-Sleep 1; Model $d 'plugged back in'
    }
    foreach ($d in 'Hall-effect keyboard', 'Wireless gaming mouse') { Click 'Cooling'; $hit = Search $d "$d*"; Check $hit "search finds $d"; if ($hit) { Model $d 'from search' } }
    Click 'Cooling'; [void](Search 'Actuation' '*'); Check ([bool](Find 'Close the settings')) 'a setting from search opens the settings'
    foreach ($d in 'Hall-effect keyboard', 'Wireless headset') { Click 'Overview'; Click (@($root.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition).Current.Name) -like 'Devices: *')[0]; Click $d; Model $d 'from Overview' }
}
catch { $bad++; "FAIL $_" }
finally { $p.Kill(); $p.WaitForExit(); Remove-Item $folder -Recurse -ErrorAction SilentlyContinue }
if ($bad) { "$bad FAILED"; exit 1 } else { 'all checks passed' }
