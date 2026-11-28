$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class DeskbarCountdownFullscreenTest {
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint message, UIntPtr wparam, IntPtr lparam);
}
'@

if (Get-Process Deskbar -ErrorAction SilentlyContinue) { throw 'Close any running Deskbar instance before this test.' }
$exe = Join-Path $PSScriptRoot '..\..\src\Deskbar.App\bin\x64\Release\net10.0-windows10.0.26100.0\Deskbar.exe'
$process = Start-Process -FilePath $exe -PassThru
$windowProcess = $null
try {
    Start-Sleep -Seconds 4
    if ($process.HasExited) { throw 'Deskbar did not remain running.' }
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)

    function Find-Control([string]$name, $type) {
        for ($attempt = 0; $attempt -lt 3; $attempt++) {
            $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)
            $control = @(foreach ($window in $windows) {
                try {
                    $all = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
                    $all | Where-Object { $_.Current.Name -like $name -and $_.Current.ControlType -eq $type }
                }
                catch [System.Management.Automation.MethodInvocationException] {
                    if ($_.Exception.InnerException -isnot [System.Windows.Automation.ElementNotAvailableException]) { throw }
                }
            }) | Select-Object -First 1
            if ($control) { return $control }
            Start-Sleep -Milliseconds 250
        }
        throw "Control not found: $name"
    }

    function Invoke-Button([string]$name) {
        (Find-Control $name ([System.Windows.Automation.ControlType]::Button)).GetCurrentPattern(
            [System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    }

    $expand = 'Island umschalten'
    Invoke-Button $expand
    Start-Sleep -Seconds 1
    Invoke-Button 'Timer'
    $minutes = Find-Control 'Minuten' ([System.Windows.Automation.ControlType]::Edit)
    $seconds = Find-Control 'Sekunden' ([System.Windows.Automation.ControlType]::Edit)
    $minutes.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('0')
    $seconds.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('3')
    Invoke-Button 'Timer starten'
    Start-Sleep -Seconds 5
    [void](Find-Control 'Timer beendet.' ([System.Windows.Automation.ControlType]::Text))
    Write-Output 'PASS seconds-only countdown'
    $seconds.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('0')
    $minutes.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('61')
    Invoke-Button 'Timer starten'
    Start-Sleep -Seconds 2
    $longTimer = Find-Control 'Timer: 60:*' ([System.Windows.Automation.ControlType]::Text)
    Write-Output "PASS long countdown: $($longTimer.Current.Name)"
    Invoke-Button 'Pausieren'
    $paused = (Find-Control 'Timer pausiert: 60:*' ([System.Windows.Automation.ControlType]::Text)).Current.Name
    Start-Sleep -Seconds 2
    [void](Find-Control $paused ([System.Windows.Automation.ControlType]::Text))
    Invoke-Button 'Fortsetzen'
    [void](Find-Control 'Timer: 60:*' ([System.Windows.Automation.ControlType]::Text))
    Write-Output 'PASS pause preserves remaining time and resumes'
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
    Start-Sleep -Seconds 62
    [void](Find-Control 'Timer beendet' ([System.Windows.Automation.ControlType]::Text))
    Write-Output 'PASS collapsed timer completion peek'
    Start-Sleep -Seconds 5
    $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)
    foreach ($window in $windows) {
        $all = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
        if (@($all | Where-Object { $_.Current.Name -eq 'Timer beendet' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Text }).Count -ne 0) {
            throw 'Timer completion peek did not disappear.'
        }
    }
    Write-Output 'PASS timer completion peek expires'
    Invoke-Button $expand
    Start-Sleep -Seconds 1
    [void](Find-Control 'Timer beendet.' ([System.Windows.Automation.ControlType]::Text))
    [void](Find-Control 'Timer starten' ([System.Windows.Automation.ControlType]::Button))
    if ($watch.Elapsed.TotalSeconds -lt 60) { throw 'Countdown completed too early.' }
    Write-Output 'PASS collapsed countdown completed'

    $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)
    $dock = $windows | Where-Object { $_.Current.Name -eq 'Deskbar' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane } | Select-Object -First 1
    $island = $windows | Where-Object { $_.Current.Name -eq 'Deskbar Island' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane } | Select-Object -First 1
    if (-not $dock -or -not $island) { throw 'Deskbar overlay windows not found.' }
    $dockHandle = [IntPtr]$dock.Current.NativeWindowHandle
    $islandHandle = [IntPtr]$island.Current.NativeWindowHandle
    $bounds = [System.Windows.Forms.Screen]::FromHandle($islandHandle).Bounds

    $minutes = Find-Control 'Minuten' ([System.Windows.Automation.ControlType]::Edit)
    $minutes.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('1')
    Invoke-Button 'Timer starten'
    $watch.Restart()
    $code = "Add-Type -AssemblyName System.Windows.Forms; Add-Type -AssemblyName System.Drawing; `$form = [System.Windows.Forms.Form]::new(); `$form.Text = 'Deskbar Countdown Fullscreen Test'; `$form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::None; `$form.Bounds = [System.Drawing.Rectangle]::new($($bounds.X), $($bounds.Y), $($bounds.Width), $($bounds.Height)); [void]`$form.ShowDialog()"
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($code))
    $windowProcess = Start-Process -FilePath 'powershell.exe' -ArgumentList @('-NoProfile', '-STA', '-EncodedCommand', $encoded) -PassThru
    Start-Sleep -Seconds 3
    $windowProcess.Refresh()
    if ($windowProcess.HasExited -or $windowProcess.MainWindowHandle -eq [IntPtr]::Zero) { throw 'Fullscreen test window did not open.' }
    [void][DeskbarCountdownFullscreenTest]::SetForegroundWindow($windowProcess.MainWindowHandle)
    Start-Sleep -Seconds 2
    if ([DeskbarCountdownFullscreenTest]::GetForegroundWindow() -ne $windowProcess.MainWindowHandle) { throw 'Fullscreen test window could not become foreground.' }
    if ([DeskbarCountdownFullscreenTest]::IsWindowVisible($islandHandle)) { throw 'Fullscreen did not hide the Island.' }
    while ($watch.Elapsed.TotalSeconds -lt 65) {
        Start-Sleep -Seconds 1
        $foreground = [DeskbarCountdownFullscreenTest]::GetForegroundWindow()
        if ($foreground -ne $windowProcess.MainWindowHandle) {
            $foregroundPid = 0
            [void][DeskbarCountdownFullscreenTest]::GetWindowThreadProcessId($foreground, [ref]$foregroundPid)
            $foregroundTitle = [Text.StringBuilder]::new(512)
            [void][DeskbarCountdownFullscreenTest]::GetWindowText($foreground, $foregroundTitle, $foregroundTitle.Capacity)
            throw "Fullscreen test lost foreground after $([int]$watch.Elapsed.TotalSeconds)s to PID $foregroundPid ('$foregroundTitle')."
        }
        if ([DeskbarCountdownFullscreenTest]::IsWindowVisible($islandHandle)) {
            throw "Island became visible during fullscreen after $([int]$watch.Elapsed.TotalSeconds)s."
        }
    }
    if (-not [DeskbarCountdownFullscreenTest]::PostMessage($windowProcess.MainWindowHandle, 0x10, [UIntPtr]::Zero, [IntPtr]::Zero)) { throw 'Could not close fullscreen test window.' }
    if (-not $windowProcess.WaitForExit(5000)) { throw 'Fullscreen test window did not exit.' }
    $windowProcess = $null
    Start-Sleep -Seconds 3
    if (-not [DeskbarCountdownFullscreenTest]::IsWindowVisible($dockHandle) -or
        -not [DeskbarCountdownFullscreenTest]::IsWindowVisible($islandHandle)) { throw 'Overlays did not return after fullscreen.' }
    [void](Find-Control 'Timer beendet' ([System.Windows.Automation.ControlType]::Text))
    Write-Output 'PASS deferred fullscreen timer completion peek'
    [void](Find-Control 'Timer beendet.' ([System.Windows.Automation.ControlType]::Text))
    [void](Find-Control 'Timer starten' ([System.Windows.Automation.ControlType]::Button))
    Write-Output 'PASS fullscreen-suppressed countdown completed and overlays returned'

    Invoke-Button 'Deskbar beenden'
    if (-not $process.WaitForExit(5000)) { throw 'Deskbar did not exit normally.' }
    if ($process.ExitCode -ne 0) { throw "Deskbar exit code: $($process.ExitCode)" }
    Write-Output 'PASS normal shutdown'
}
finally {
    if ($windowProcess -and -not $windowProcess.HasExited) { Stop-Process -Id $windowProcess.Id }
    if (-not $process.HasExited) { Stop-Process -Id $process.Id }
}
