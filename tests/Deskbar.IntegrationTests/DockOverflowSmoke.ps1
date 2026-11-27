$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DeskbarDockOverflowTest {
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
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
    $dock = $windows | Where-Object { $_.Current.Name -eq 'Deskbar' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane } | Select-Object -First 1
    if (-not $dock) { throw 'Deskbar Dock window not found.' }
    $handle = [IntPtr]$dock.Current.NativeWindowHandle
    $dpi = [DeskbarDockOverflowTest]::GetDpiForWindow($handle)
    if ($dpi -eq 0) { throw 'Could not read Dock DPI.' }
    $width = [int][Math]::Round(360 * $dpi / 96)
    if (-not [DeskbarDockOverflowTest]::SetWindowPos($handle, [IntPtr]::Zero, 0, 0, $width, [int]$dock.Current.BoundingRectangle.Height, 0x0016)) {
        throw 'Could not resize the Dock for the overflow test.'
    }
    Start-Sleep -Seconds 1
    $nameCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'Dock-Inhalt')
    $viewport = $dock.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $nameCondition)
    if (-not $viewport) { throw 'Scrollable Dock viewport not found.' }
    $scroll = $viewport.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    if (-not $scroll.Current.HorizontallyScrollable) { throw 'Narrow Dock is not horizontally scrollable.' }
    $scroll.SetScrollPercent(100, [System.Windows.Automation.ScrollPattern]::NoScroll)
    Start-Sleep -Seconds 1
    $quitCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, [string][char]0x00d7)
    $quit = $dock.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $quitCondition)
    if (-not $quit) { throw 'Deskbar quit button not found.' }
    $buttonBounds = $quit.Current.BoundingRectangle
    $viewportBounds = $viewport.Current.BoundingRectangle
    if ($buttonBounds.Width -le 0 -or $buttonBounds.Height -lt 30 * $dpi / 96 -or
        $buttonBounds.Left -lt $viewportBounds.Left -or $buttonBounds.Right -gt $viewportBounds.Right) {
        throw "Quit button is clipped after scrolling: $buttonBounds; viewport: $viewportBounds."
    }
    Write-Output "PASS narrow Dock scrolls to the visible quit button at $dpi DPI"
    $quit.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    if (-not $process.WaitForExit(5000)) { throw 'Deskbar did not exit normally.' }
    if ($process.ExitCode -ne 0) { throw "Deskbar exit code: $($process.ExitCode)" }
    Write-Output 'PASS normal shutdown'
}
finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id }
}
