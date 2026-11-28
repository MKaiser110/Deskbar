$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

if (Get-Process Deskbar -ErrorAction SilentlyContinue) { throw 'Close any running Deskbar instance before this test.' }
$exe = Join-Path $PSScriptRoot '..\..\src\Deskbar.App\bin\x64\Release\net10.0-windows10.0.26100.0\Deskbar.exe'
$primary = Start-Process -FilePath $exe -PassThru
$second = $null
try {
    Start-Sleep -Seconds 4
    if ($primary.HasExited) { throw 'Primary Deskbar instance exited during startup.' }

    $second = Start-Process -FilePath $exe -PassThru
    if (-not $second.WaitForExit(5000)) {
        throw 'Second Deskbar process did not exit after activation.'
    }
    if ($second.ExitCode -ne 0) {
        throw "Second instance exit code: $($second.ExitCode)"
    }
    if ($primary.HasExited) { throw 'Primary Deskbar instance exited after a second start.' }

    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $primary.Id)
    $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)
    $docks = @($windows | Where-Object {
        $_.Current.Name -eq 'Deskbar' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane
    })
    if ($docks.Count -ne 1) { throw "Expected one Deskbar Dock, found $($docks.Count)." }
    $islands = @($windows | Where-Object {
        $_.Current.Name -eq 'Deskbar Island' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane
    })
    if ($islands.Count -ne 1) { throw "Expected one Deskbar Island, found $($islands.Count)." }
    Write-Output 'PASS second launch activates existing instance without duplicate overlays'

    $quitCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'Deskbar beenden')
    $quit = $docks[0].FindFirst([System.Windows.Automation.TreeScope]::Descendants, $quitCondition)
    if (-not $quit) { throw 'Deskbar quit button not found.' }
    $quit.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    if (-not $primary.WaitForExit(5000)) { throw 'Primary instance did not exit normally.' }
    if ($primary.ExitCode -ne 0) { throw "Primary instance exit code: $($primary.ExitCode)" }
    Write-Output 'PASS normal primary-instance shutdown'
}
finally {
    if ($second -and -not $second.HasExited) { Stop-Process -Id $second.Id }
    if (-not $primary.HasExited) { Stop-Process -Id $primary.Id }
}
