$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DeskbarIslandSizingTest {
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
}
'@

if (Get-Process Deskbar -ErrorAction SilentlyContinue) { throw 'Close any running Deskbar instance before this test.' }
$exe = Join-Path $PSScriptRoot '..\..\src\Deskbar.App\bin\x64\Release\net10.0-windows10.0.26100.0\Deskbar.exe'
$process = Start-Process -FilePath $exe -PassThru
try {
    Start-Sleep -Seconds 4
    if ($process.HasExited) { throw 'Deskbar did not remain running.' }
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
    $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)
    $island = $windows | Where-Object { $_.Current.Name -eq 'Deskbar Island' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane } | Select-Object -First 1
    $dock = $windows | Where-Object { $_.Current.Name -eq 'Deskbar' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane } | Select-Object -First 1
    if (-not $island -or -not $dock) { throw 'Deskbar overlay windows not found.' }
    $dpi = [DeskbarIslandSizingTest]::GetDpiForWindow([IntPtr]$island.Current.NativeWindowHandle)
    if ($dpi -eq 0) { throw 'Could not read Island DPI.' }
    $controls = $island.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    $buttons = @($controls | Where-Object {
        $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and
        $_.Current.Name -in @('Island umschalten', 'Wiedergabe umschalten', 'Wiedergabe starten', 'Wiedergabe pausieren')
    })
    if ($buttons.Count -ne 2 -or
        @($buttons | Where-Object { $_.Current.Name -eq 'Island umschalten' }).Count -ne 1 -or
        @($buttons | Where-Object { $_.Current.Name -in @('Wiedergabe umschalten', 'Wiedergabe starten', 'Wiedergabe pausieren') }).Count -ne 1) {
        throw 'Expected both named compact Island buttons.'
    }
    $windowBounds = $island.Current.BoundingRectangle
    $minimumHeight = 36 * $dpi / 96 - 1
    foreach ($button in $buttons) {
        $bounds = $button.Current.BoundingRectangle
        if ($bounds.Height -lt $minimumHeight -or $bounds.Top -lt $windowBounds.Top -or $bounds.Bottom -gt $windowBounds.Bottom) {
            throw "Compact Island button '$($button.Current.Name)' is clipped: $bounds; window: $windowBounds; DPI: $dpi."
        }
    }
    Write-Output "PASS named compact Island buttons fit at $dpi DPI"

    $addCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, ('App hinzuf' + [char]0x00fc + 'gen'))
    $add = $dock.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $addCondition)
    if (-not $add -or $add.Current.ControlType -ne [System.Windows.Automation.ControlType]::Button) {
        throw 'Named add-app button not found.'
    }
    Write-Output 'PASS add-app button has an accessible name'

    $quitCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'Deskbar beenden')
    $quit = $dock.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $quitCondition)
    if (-not $quit) { throw 'Deskbar quit button not found.' }
    $quit.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    if (-not $process.WaitForExit(5000)) { throw 'Deskbar did not exit normally.' }
    if ($process.ExitCode -ne 0) { throw "Deskbar exit code: $($process.ExitCode)" }
    Write-Output 'PASS normal shutdown'
}
finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id }
}
