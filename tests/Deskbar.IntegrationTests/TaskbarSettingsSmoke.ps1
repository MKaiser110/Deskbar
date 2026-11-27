$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DeskbarTaskbarSettingsTest {
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extraInfo);
}
'@

if (Get-Process Deskbar -ErrorAction SilentlyContinue) { throw 'Close any running Deskbar instance before this test.' }
$root = [System.Windows.Automation.AutomationElement]::RootElement
function Get-SettingsWindows {
    $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
    $settingsProcesses = @(Get-Process SystemSettings -ErrorAction SilentlyContinue)
    foreach ($window in $windows) {
        $process = Get-Process -Id $window.Current.ProcessId -ErrorAction SilentlyContinue
        if (-not $process -or $window.Current.ControlType -ne [System.Windows.Automation.ControlType]::Window) { continue }
        if ($process.ProcessName -eq 'SystemSettings') { $window; continue }
        if ($process.ProcessName -ne 'ApplicationFrameHost') { continue }
        foreach ($settingsProcess in $settingsProcesses) {
            $condition = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $settingsProcess.Id)
            if ($window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)) {
                $window
                break
            }
        }
    }
}
$existingSettingsHandles = @(Get-SettingsWindows | ForEach-Object { $_.Current.NativeWindowHandle })
$exe = Join-Path $PSScriptRoot '..\..\src\Deskbar.App\bin\x64\Release\net10.0-windows10.0.26100.0\Deskbar.exe'
$process = Start-Process -FilePath $exe -PassThru
$settingsWindow = $null
$openedSettingsWindow = $false
$cursor = New-Object DeskbarTaskbarSettingsTest+Point
$hasCursor = [DeskbarTaskbarSettingsTest]::GetCursorPos([ref]$cursor)
try {
    Start-Sleep -Seconds 4
    if ($process.HasExited) { throw 'Deskbar did not remain running.' }
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
    $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)
    $dock = $windows | Where-Object { $_.Current.Name -eq 'Deskbar' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane } | Select-Object -First 1
    if (-not $dock) { throw 'Deskbar Dock window not found.' }
    $bounds = $dock.Current.BoundingRectangle
    if (-not [DeskbarTaskbarSettingsTest]::SetCursorPos([int]($bounds.Left + 20), [int]($bounds.Top + $bounds.Height / 2))) { throw 'Could not position cursor.' }
    [DeskbarTaskbarSettingsTest]::mouse_event(0x0008, 0, 0, 0, [UIntPtr]::Zero)
    [DeskbarTaskbarSettingsTest]::mouse_event(0x0010, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Seconds 1
    $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
    $item = $all | Where-Object {
        $_.Current.Name -eq 'Windows-Taskleisteneinstellungen...' -and
        $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::MenuItem
    } | Select-Object -First 1
    if (-not $item) { throw 'Taskbar settings menu item not found.' }
    $item.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    for ($i = 0; $i -lt 20 -and -not $settingsWindow; $i++) {
        Start-Sleep -Seconds 1
        $settingsWindow = @(Get-SettingsWindows) | Select-Object -First 1
    }
    if (-not $settingsWindow) { throw 'Windows Settings did not open.' }
    $openedSettingsWindow = $settingsWindow.Current.NativeWindowHandle -notin $existingSettingsHandles
    for ($i = 0; $i -lt 20; $i++) {
        $elements = $settingsWindow.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
        $taskbar = $elements | Where-Object { $_.Current.Name -in @('Taskleiste', 'Taskbar') } | Select-Object -First 1
        if ($taskbar) { break }
        Start-Sleep -Seconds 1
    }
    if (-not $taskbar) { throw 'Windows Settings did not show the taskbar page.' }
    Write-Output 'PASS Windows taskbar settings opened without changing settings'
    if ($openedSettingsWindow) { $settingsWindow.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() }
    $settingsWindow = $null

    $quitCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, [string][char]0x00d7)
    $quit = $dock.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $quitCondition)
    if (-not $quit) { throw 'Deskbar quit button not found.' }
    $quit.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    if (-not $process.WaitForExit(5000)) { throw 'Deskbar did not exit normally.' }
    if ($process.ExitCode -ne 0) { throw "Deskbar exit code: $($process.ExitCode)" }
    Write-Output 'PASS normal shutdown'
}
finally {
    if ($settingsWindow -and $openedSettingsWindow) { $settingsWindow.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() }
    if ($hasCursor) { [void][DeskbarTaskbarSettingsTest]::SetCursorPos($cursor.X, $cursor.Y) }
    if (-not $process.HasExited) { Stop-Process -Id $process.Id }
}
