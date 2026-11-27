$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

if (Get-Process Deskbar -ErrorAction SilentlyContinue) { throw 'Close any running Deskbar instance before this test.' }
$exe = Join-Path $PSScriptRoot '..\..\src\Deskbar.App\bin\x64\Release\net10.0-windows10.0.26100.0\Deskbar.exe'
$process = Start-Process -FilePath $exe -PassThru
try {
    Start-Sleep -Seconds 4
    if ($process.HasExited) { throw 'Deskbar did not remain running.' }
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)

    function Find-Control([string]$name, $type) {
        $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)
        $control = @(foreach ($window in $windows) {
            $all = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
            $all | Where-Object { $_.Current.Name -like $name -and $_.Current.ControlType -eq $type }
        }) | Select-Object -First 1
        if (-not $control) { throw "Control not found: $name" }
        return $control
    }

    function Invoke-Button([string]$name) {
        (Find-Control $name ([System.Windows.Automation.ControlType]::Button)).GetCurrentPattern(
            [System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    }

    $expand = [string][char]0x2304
    Invoke-Button $expand
    Start-Sleep -Seconds 1
    Invoke-Button 'Timer'
    $minutes = Find-Control 'Minuten' ([System.Windows.Automation.ControlType]::Edit)
    $minutes.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('61')
    Invoke-Button 'Timer starten'
    Start-Sleep -Seconds 2
    $longTimer = Find-Control 'Timer: 60:*' ([System.Windows.Automation.ControlType]::Text)
    Write-Output "PASS long countdown: $($longTimer.Current.Name)"
    Invoke-Button 'Shelf'
    Start-Sleep -Seconds 2
    [void](Find-Control 'Tempor* Dateiablage' ([System.Windows.Automation.ControlType]::Text))
    Invoke-Button 'Timer'
    [void](Find-Control 'Timer: 60:*' ([System.Windows.Automation.ControlType]::Text))
    Write-Output 'PASS Shelf status survives running timer'
    Invoke-Button 'Timer stoppen'

    $minutes.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('1')
    Invoke-Button 'Timer starten'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    Invoke-Button $expand
    Start-Sleep -Seconds 65
    Invoke-Button $expand
    Start-Sleep -Seconds 1
    [void](Find-Control 'Timer beendet.' ([System.Windows.Automation.ControlType]::Text))
    [void](Find-Control 'Timer starten' ([System.Windows.Automation.ControlType]::Button))
    if ($watch.Elapsed.TotalSeconds -lt 60) { throw 'Countdown completed too early.' }
    Write-Output 'PASS collapsed countdown completed'

    Invoke-Button ([string][char]0x00d7)
    if (-not $process.WaitForExit(5000)) { throw 'Deskbar did not exit normally.' }
    if ($process.ExitCode -ne 0) { throw "Deskbar exit code: $($process.ExitCode)" }
    Write-Output 'PASS normal shutdown'
}
finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id }
}
