$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DeskbarResumeTest {
    [DllImport("user32.dll", SetLastError=true)]
    public static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, UIntPtr wparam, IntPtr lparam, uint flags, uint timeout, out UIntPtr result);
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

    function Find-Control([string]$name, $type) {
        for ($attempt = 0; $attempt -lt 5; $attempt++) {
            $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)
            $control = @(foreach ($window in $windows) {
                $all = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
                $all | Where-Object { $_.Current.Name -like $name -and $_.Current.ControlType -eq $type }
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

    $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)
    $dock = $windows | Where-Object {
        $_.Current.Name -eq 'Deskbar' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane
    } | Select-Object -First 1
    if (-not $dock) { throw 'Dock window not found.' }

    function Send-Resume([uint32]$kind) {
        $result = [UIntPtr]::Zero
        if ([DeskbarResumeTest]::SendMessageTimeout(
                [IntPtr]$dock.Current.NativeWindowHandle, 0x218, [UIntPtr]::new($kind),
                [IntPtr]::Zero, 2, 5000, [ref]$result) -eq [IntPtr]::Zero) {
            throw 'Synthetic resume message failed.'
        }
    }

    Send-Resume 0x12
    Invoke-Button 'Island umschalten'
    Invoke-Button 'Timer'
    $minutes = Find-Control 'Minuten' ([System.Windows.Automation.ControlType]::Edit)
    $minutes.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('1')
    Invoke-Button 'Timer starten'
    Start-Sleep -Seconds 1
    Send-Resume 0x12
    Send-Resume 0x07
    Start-Sleep -Seconds 2
    [void](Find-Control 'Timer stoppen' ([System.Windows.Automation.ControlType]::Button))
    $timer = Find-Control 'Timer: 00:*' ([System.Windows.Automation.ControlType]::Text)
    if ($timer.Current.Name -notmatch '^Timer: 00:([0-9]{2})$' -or
        [int]$Matches[1] -lt 45 -or [int]$Matches[1] -gt 59) {
        throw "Unexpected timer after synthetic resume: $($timer.Current.Name)"
    }
    Write-Output 'PASS synthetic resume preserves and refreshes the running countdown'
    Invoke-Button 'Timer stoppen'
    Invoke-Button 'Deskbar beenden'
    if (-not $process.WaitForExit(5000)) { throw 'Deskbar did not exit normally.' }
    if ($process.ExitCode -ne 0) { throw "Deskbar exit code: $($process.ExitCode)" }
    Write-Output 'PASS normal shutdown'
}
finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id }
}
