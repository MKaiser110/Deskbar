$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DeskbarWindowTest {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint message, UIntPtr wparam, IntPtr lparam);
    [DllImport("user32.dll", SetLastError=true)] public static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, UIntPtr wparam, IntPtr lparam, uint flags, uint timeout, out UIntPtr result);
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
        $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
        $control = $all | Where-Object { $_.Current.Name -eq $name -and $_.Current.ControlType -eq $type } | Select-Object -First 1
        if (-not $control) { throw "Control not found: $name" }
        return $control
    }

    function Get-WindowRect($hwnd) {
        $rect = New-Object DeskbarWindowTest+Rect
        if (-not [DeskbarWindowTest]::GetWindowRect($hwnd, [ref]$rect)) { throw 'GetWindowRect failed.' }
        return $rect
    }

    function Move-TestWindow($hwnd) {
        if (-not [DeskbarWindowTest]::SetWindowPos($hwnd, [IntPtr]::Zero, 50, 100, 0, 0, 0x0015)) { throw 'SetWindowPos failed.' }
    }

    function Assert-WindowRect($hwnd, $expected, [string]$label) {
        $actual = Get-WindowRect $hwnd
        if ($actual.Left -ne $expected.Left -or $actual.Top -ne $expected.Top -or
            $actual.Right -ne $expected.Right -or $actual.Bottom -ne $expected.Bottom) {
            throw "$label did not return to its original bounds."
        }
        Write-Output "PASS $label"
    }

    $dock = [IntPtr](Find-Control 'Deskbar' ([System.Windows.Automation.ControlType]::Pane)).Current.NativeWindowHandle
    $island = [IntPtr](Find-Control 'Deskbar Island' ([System.Windows.Automation.ControlType]::Pane)).Current.NativeWindowHandle
    $expand = Find-Control ([string][char]0x2304) ([System.Windows.Automation.ControlType]::Button)
    $expand.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 1
    $dockExpected = Get-WindowRect $dock
    $islandExpected = Get-WindowRect $island
    if ($islandExpected.Right - $islandExpected.Left -lt 400) { throw 'Island was not expanded.' }

    Move-TestWindow $dock
    Move-TestWindow $island
    if (-not [DeskbarWindowTest]::PostMessage($dock, 0x7e, [UIntPtr]::Zero, [IntPtr]::Zero)) { throw 'PostMessage failed.' }
    Start-Sleep -Seconds 2
    Assert-WindowRect $dock $dockExpected 'display change restores dock'
    Assert-WindowRect $island $islandExpected 'display change preserves expanded island'

    Move-TestWindow $dock
    Move-TestWindow $island
    $result = [UIntPtr]::Zero
    if ([DeskbarWindowTest]::SendMessageTimeout($island, 0x1a, [UIntPtr]::new([uint32]47), [IntPtr]::Zero, 2, 5000, [ref]$result) -eq [IntPtr]::Zero) {
        throw 'SendMessageTimeout failed.'
    }
    Start-Sleep -Seconds 2
    Assert-WindowRect $dock $dockExpected 'work-area change restores dock'
    Assert-WindowRect $island $islandExpected 'work-area change restores island'

    (Find-Control ([string][char]0x00d7) ([System.Windows.Automation.ControlType]::Button)).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    if (-not $process.WaitForExit(5000)) { throw 'Deskbar did not exit normally.' }
    if ($process.ExitCode -ne 0) { throw "Deskbar exit code: $($process.ExitCode)" }
    Write-Output 'PASS normal shutdown'
}
finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id }
}
