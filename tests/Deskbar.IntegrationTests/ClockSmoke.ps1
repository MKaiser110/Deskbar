$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DeskbarClockTest {
    [DllImport("user32.dll", SetLastError=true)]
    public static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, UIntPtr wparam, IntPtr lparam, uint flags, uint timeout, out UIntPtr result);
}
'@

if (Get-Process Deskbar -ErrorAction SilentlyContinue) { throw 'Close any running Deskbar instance before this test.' }
$settingsPath = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Deskbar\settings.json'
if (Test-Path -LiteralPath $settingsPath) {
    $settings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
    if ($settings.EnabledWidgets -notcontains 'clock') { throw 'Enable the clock widget before this test.' }
}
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

    function Assert-CurrentClock {
        for ($i = 0; $i -lt 6; $i++) {
            $currentTime = [DateTime]::Now.ToString('HH:mm')
            $all = $dock.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
            $label = $all | Where-Object { $_.Current.Name -eq 'Uhr' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Text } | Select-Object -First 1
            $value = $all | Where-Object { $_.Current.Name -like "$currentTime  *" -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Text } | Select-Object -First 1
            if ($label -and $value) { return }
            Start-Sleep -Milliseconds 500
        }
        throw 'Clock widget did not show the current local minute.'
    }

    Assert-CurrentClock
    $result = [UIntPtr]::Zero
    $handle = [IntPtr]$dock.Current.NativeWindowHandle
    foreach ($message in @(0x001E, 0x001A)) {
        if ([DeskbarClockTest]::SendMessageTimeout($handle, $message, [UIntPtr]::Zero, [IntPtr]::Zero, 2, 5000, [ref]$result) -eq [IntPtr]::Zero) {
            throw "Could not send Windows notification $message."
        }
        Assert-CurrentClock
    }
    Write-Output 'PASS current clock after synthetic time and settings notifications'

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
    if (-not $process.HasExited) { Stop-Process -Id $process.Id }
}
