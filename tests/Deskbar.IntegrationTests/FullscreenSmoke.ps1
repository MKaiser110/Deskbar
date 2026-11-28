$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DeskbarFullscreenTest {
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint message, UIntPtr wparam, IntPtr lparam);
    [DllImport("user32.dll", SetLastError=true)] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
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
    $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)
    $dockElement = $windows | Where-Object { $_.Current.Name -eq 'Deskbar' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane } | Select-Object -First 1
    $islandElement = $windows | Where-Object { $_.Current.Name -eq 'Deskbar Island' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane } | Select-Object -First 1
    if (-not $dockElement -or -not $islandElement) { throw 'Deskbar overlay windows not found.' }
    $dock = [IntPtr]$dockElement.Current.NativeWindowHandle
    $island = [IntPtr]$islandElement.Current.NativeWindowHandle
    $screen = [System.Windows.Forms.Screen]::FromHandle($dock)
    $bounds = $screen.Bounds

    function Start-TestWindow([bool]$fullscreen) {
        if ($fullscreen) {
            $mode = "`$form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::None; `$form.Bounds = [System.Drawing.Rectangle]::new($($bounds.X), $($bounds.Y), $($bounds.Width), $($bounds.Height));"
        }
        else {
            $mode = "`$form.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual; `$form.Location = [System.Drawing.Point]::new($($bounds.X + 50), $($bounds.Y + 50)); `$form.WindowState = [System.Windows.Forms.FormWindowState]::Maximized;"
        }
        $code = "Add-Type -AssemblyName System.Windows.Forms; Add-Type -AssemblyName System.Drawing; `$form = [System.Windows.Forms.Form]::new(); `$form.Text = 'Deskbar Fullscreen Test'; $mode [void]`$form.ShowDialog()"
        $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($code))
        $window = Start-Process -FilePath 'powershell.exe' -ArgumentList @('-NoProfile', '-STA', '-EncodedCommand', $encoded) -PassThru
        try {
            Start-Sleep -Seconds 3
            $window.Refresh()
            if ($window.HasExited -or $window.MainWindowHandle -eq [IntPtr]::Zero) { throw 'Test window did not open.' }
            [void][DeskbarFullscreenTest]::SetForegroundWindow($window.MainWindowHandle)
            Start-Sleep -Seconds 2
            if ([DeskbarFullscreenTest]::GetForegroundWindow() -ne $window.MainWindowHandle) { throw 'Test window could not become foreground.' }
            return $window
        }
        catch {
            if (-not $window.HasExited) { Stop-Process -Id $window.Id }
            throw
        }
    }

    function Close-TestWindow($window) {
        if (-not [DeskbarFullscreenTest]::PostMessage($window.MainWindowHandle, 0x10, [UIntPtr]::Zero, [IntPtr]::Zero)) { throw 'Could not close test window.' }
        if (-not $window.WaitForExit(5000)) { throw 'Test window did not exit.' }
    }

    $windowProcess = Start-TestWindow $false
    if (-not [DeskbarFullscreenTest]::IsWindowVisible($dock) -or -not [DeskbarFullscreenTest]::IsWindowVisible($island)) {
        throw 'A maximized window incorrectly hid the overlays.'
    }
    Write-Output 'PASS maximized window leaves overlays visible'
    Close-TestWindow $windowProcess
    $windowProcess = $null

    $windowProcess = Start-TestWindow $true
    if ([DeskbarFullscreenTest]::IsWindowVisible($dock) -or [DeskbarFullscreenTest]::IsWindowVisible($island)) {
        throw 'A fullscreen window did not hide both overlays.'
    }
    Write-Output 'PASS fullscreen window hides overlays'
    if (-not [DeskbarFullscreenTest]::PostMessage($dock, 0x0312, [UIntPtr]::new([uint32]1), [IntPtr]::Zero)) {
        throw 'Could not send synthetic hotkey activation.'
    }
    Start-Sleep -Seconds 2
    if ([DeskbarFullscreenTest]::GetForegroundWindow() -ne $windowProcess.MainWindowHandle -or
        [DeskbarFullscreenTest]::IsWindowVisible($dock) -or [DeskbarFullscreenTest]::IsWindowVisible($island)) {
        throw 'Synthetic hotkey activation disrupted fullscreen suppression.'
    }
    Write-Output 'PASS overlays remain hidden after synthetic hotkey message (handling not confirmed)'
    $second = Start-Process -FilePath $exe -PassThru
    try {
        if (-not $second.WaitForExit(5000) -or $second.ExitCode -ne 0) {
            throw 'Second instance did not forward activation and exit normally.'
        }
        Start-Sleep -Seconds 2
        if ([DeskbarFullscreenTest]::GetForegroundWindow() -ne $windowProcess.MainWindowHandle -or
            [DeskbarFullscreenTest]::IsWindowVisible($dock) -or [DeskbarFullscreenTest]::IsWindowVisible($island)) {
            throw 'Second-instance activation disrupted fullscreen suppression.'
        }
        Write-Output 'PASS overlays remain hidden after second launch (activation handling not confirmed)'
    }
    finally {
        if (-not $second.HasExited) { Stop-Process -Id $second.Id }
    }
    if (-not [DeskbarFullscreenTest]::SetWindowPos($windowProcess.MainWindowHandle, [IntPtr]::Zero,
            $bounds.X, $bounds.Y, $bounds.Width, $bounds.Height, 0x14) -or
        -not [DeskbarFullscreenTest]::SetWindowPos($windowProcess.MainWindowHandle, [IntPtr]::Zero,
            ($bounds.X + 50), ($bounds.Y + 50), 500, 300, 0x14)) {
        throw 'Could not resize the fullscreen test window.'
    }
    Start-Sleep -Seconds 2
    if ([DeskbarFullscreenTest]::GetForegroundWindow() -ne $windowProcess.MainWindowHandle) {
        throw 'Test window lost foreground during resize.'
    }
    if (-not [DeskbarFullscreenTest]::IsWindowVisible($dock) -or -not [DeskbarFullscreenTest]::IsWindowVisible($island)) {
        throw 'Overlays did not return after foreground window resize.'
    }
    Write-Output 'PASS foreground resize restores overlays without foreground change'
    if (-not [DeskbarFullscreenTest]::SetWindowPos($windowProcess.MainWindowHandle, [IntPtr]::Zero,
            $bounds.X, $bounds.Y, $bounds.Width, $bounds.Height, 0x14)) {
        throw 'Could not restore the fullscreen test window.'
    }
    Start-Sleep -Seconds 2
    if ([DeskbarFullscreenTest]::GetForegroundWindow() -ne $windowProcess.MainWindowHandle) {
        throw 'Test window lost foreground while restoring fullscreen.'
    }
    if ([DeskbarFullscreenTest]::IsWindowVisible($dock) -or [DeskbarFullscreenTest]::IsWindowVisible($island)) {
        throw 'Overlays did not hide after the foreground window returned to fullscreen.'
    }
    Write-Output 'PASS foreground resize hides overlays without foreground change'
    Close-TestWindow $windowProcess
    $windowProcess = $null
    Start-Sleep -Seconds 3
    if (-not [DeskbarFullscreenTest]::IsWindowVisible($dock) -or -not [DeskbarFullscreenTest]::IsWindowVisible($island)) {
        throw 'Overlays did not return after fullscreen ended.'
    }
    Write-Output 'PASS overlays return after fullscreen'

    $dockElement = [System.Windows.Automation.AutomationElement]::FromHandle($dock)
    $quitCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'Deskbar beenden')
    $quit = $dockElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $quitCondition)
    if (-not $quit) { throw 'Deskbar quit button not found.' }
    $quit.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    if (-not $process.WaitForExit(5000)) { throw 'Deskbar did not exit normally.' }
    if ($process.ExitCode -ne 0) { throw "Deskbar exit code: $($process.ExitCode)" }
    Write-Output 'PASS normal shutdown'
}
finally {
    if ($windowProcess -and -not $windowProcess.HasExited) { Stop-Process -Id $windowProcess.Id }
    if (-not $process.HasExited) { Stop-Process -Id $process.Id }
}
