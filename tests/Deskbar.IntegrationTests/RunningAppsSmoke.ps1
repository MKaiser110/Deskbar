$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DeskbarRunningAppsSmokeNative
{
    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();
}
'@

if ([Threading.Thread]::CurrentThread.ApartmentState -ne [Threading.ApartmentState]::STA) {
    throw 'Run this smoke test from an STA PowerShell process.'
}
if (Get-Process Deskbar -ErrorAction SilentlyContinue) {
    throw 'Close any running Deskbar instance before this test.'
}

$exe = Join-Path $PSScriptRoot '..\..\src\Deskbar.App\bin\x64\Release\net10.0-windows10.0.26100.0\Deskbar.exe'
if (-not (Test-Path $exe)) { throw "Release executable not found: $exe" }
$deskbar = $null
$root = [System.Windows.Automation.AutomationElement]::RootElement
$testProcessName = (Get-Process -Id $PID).ProcessName
$pinnedAppNames = @()
$settingsPath = Join-Path $env:LOCALAPPDATA 'Deskbar\settings.json'
if (Test-Path $settingsPath) {
    $settings = Get-Content -Path $settingsPath -Raw | ConvertFrom-Json
    foreach ($app in @($settings.PinnedApps)) {
        if ($null -eq $app) { continue }
        $executableName = [IO.Path]::GetFileNameWithoutExtension([string]$app.Path)
        if ([string]::Equals($executableName, $testProcessName, [StringComparison]::OrdinalIgnoreCase) -or
            [string]::Equals([string]$app.Name, $testProcessName, [StringComparison]::OrdinalIgnoreCase)) {
            $pinnedAppNames += [string]$app.Name
        }
    }
}

function Get-Dock {
    $processCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $deskbar.Id)
    $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $processCondition)
    return $windows | Where-Object {
        $_.Current.Name -eq 'Deskbar' -and
        $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane
    } | Select-Object -First 1
}

function Get-RunningAppState {
    param([System.Windows.Automation.AutomationElement]$Dock)

    $buttonCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Button)
    $buttons = $Dock.FindAll([System.Windows.Automation.TreeScope]::Descendants, $buttonCondition)
    foreach ($button in $buttons) {
        $name = $button.Current.Name
        foreach ($pinnedName in $pinnedAppNames) {
            if ($name -eq "App starten: $pinnedName") {
                return [pscustomobject]@{ Count = 0; Button = $button }
            }
            $prefix = "App aktivieren: $pinnedName, "
            $suffix = ' offene Fenster'
            if ($name.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) -and $name.EndsWith($suffix)) {
                $countText = $name.Substring($prefix.Length, $name.Length - $prefix.Length - $suffix.Length)
                $count = 0
                if ([int]::TryParse($countText, [ref]$count)) {
                    return [pscustomobject]@{ Count = $count; Button = $button }
                }
            }
        }

        $singleWindowName = "Laufende App $testProcessName"
        if ($name -eq $singleWindowName) {
            return [pscustomobject]@{ Count = 1; Button = $button }
        }
        $prefix = "$singleWindowName, "
        $suffix = ' Fenster'
        if ($name.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) -and $name.EndsWith($suffix)) {
            $countText = $name.Substring($prefix.Length, $name.Length - $prefix.Length - $suffix.Length)
            $count = 0
            if ([int]::TryParse($countText, [ref]$count)) {
                return [pscustomobject]@{ Count = $count; Button = $button }
            }
        }
    }

    return [pscustomobject]@{ Count = 0; Button = $null }
}

function Wait-ForRunningWindowCount {
    param([int]$ExpectedCount, [string]$Description)

    $deadline = [DateTime]::UtcNow.AddSeconds(8)
    do {
        [System.Windows.Forms.Application]::DoEvents()
        $dock = Get-Dock
        if ($dock -and (Get-RunningAppState -Dock $dock).Count -eq $ExpectedCount) {
            return $dock
        }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline -and -not $deskbar.HasExited)

    $buttonNames = @()
    if ($dock) {
        $buttonCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Button)
        $buttonNames = @($dock.FindAll([System.Windows.Automation.TreeScope]::Descendants, $buttonCondition) |
            ForEach-Object { $_.Current.Name })
    }
    $testProcessCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $PID)
    $testWindows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $testProcessCondition)
    $testWindowNames = @($testWindows | ForEach-Object { $_.Current.Name })
    throw "Timed out waiting for $Description (expected $ExpectedCount windows). Process '$testProcessName'; test windows: [$($testWindowNames -join ', ')]; Dock buttons: [$($buttonNames -join ', ')]."
}

$forms = [Collections.Generic.List[System.Windows.Forms.Form]]::new()
$foregroundAnchor = $null
try {
    $foregroundAnchor = [System.Windows.Forms.Form]::new()
    $foregroundAnchor.Text = 'Deskbar Running Apps Smoke Foreground'
    $foregroundAnchor.ShowInTaskbar = $false
    $foregroundAnchor.Width = 360
    $foregroundAnchor.Height = 180
    $foregroundAnchor.StartPosition = [System.Windows.Forms.FormStartPosition]::CenterScreen
    $foregroundAnchor.Show()
    $foregroundAnchor.Activate()
    [System.Windows.Forms.Application]::DoEvents()
    if ([DeskbarRunningAppsSmokeNative]::GetForegroundWindow() -ne $foregroundAnchor.Handle) {
        throw 'Could not activate the smoke-test foreground anchor. Switch to an unlocked, non-fullscreen desktop and retry.'
    }
    $deskbar = Start-Process -FilePath $exe -PassThru

    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    do {
        $dock = Get-Dock
        if ($dock) { break }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline -and -not $deskbar.HasExited)
    if ($deskbar.HasExited) { throw 'Deskbar exited during startup.' }
    if (-not $dock) {
        $deskbarCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $deskbar.Id)
        $deskbarWindows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $deskbarCondition)
        $windowNames = @($deskbarWindows | ForEach-Object {
            "$($_.Current.Name) [$($_.Current.ControlType)]"
        })
        throw "Deskbar Dock window was not found for process $($deskbar.Id); top-level UIA windows: [$($windowNames -join ', ')]."
    }

    $baseline = (Get-RunningAppState -Dock $dock).Count
    foreach ($suffix in @('One', 'Two')) {
        $form = [System.Windows.Forms.Form]::new()
        $form.Text = "Deskbar Running Apps Smoke $suffix"
        $form.Width = 360
        $form.Height = 180
        $form.StartPosition = [System.Windows.Forms.FormStartPosition]::CenterScreen
        $form.Show()
        $forms.Add($form)
        [System.Windows.Forms.Application]::DoEvents()
        $dock = Wait-ForRunningWindowCount -ExpectedCount ($baseline + $forms.Count) `
            -Description "the $($forms.Count)-window process group"
    }
    Write-Output 'PASS live window events update the grouped Dock button'

    $state = Get-RunningAppState -Dock $dock
    if (-not $state.Button) { throw 'Running-app button was not exposed to UI Automation.' }
    $state.Button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $menuItemCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::MenuItem)
    $deskbarProcessCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $deskbar.Id)
    $deadline = [DateTime]::UtcNow.AddSeconds(5)
    $foundTitles = @{}
    do {
        [System.Windows.Forms.Application]::DoEvents()
        $deskbarWindows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $deskbarProcessCondition)
        foreach ($window in $deskbarWindows) {
            $menuItems = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $menuItemCondition)
            foreach ($item in $menuItems) {
                if ($item.Current.Name -in @('Deskbar Running Apps Smoke One', 'Deskbar Running Apps Smoke Two')) {
                    $foundTitles[$item.Current.Name] = $true
                }
            }
        }
        if ($foundTitles.Count -eq 2) { break }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($foundTitles.Count -ne 2) { throw 'The multiple-window menu did not expose both test windows.' }
    [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
    Write-Output 'PASS multiple-window menu exposes both window titles'

    $forms[1].Close()
    [System.Windows.Forms.Application]::DoEvents()
    $dock = Wait-ForRunningWindowCount -ExpectedCount ($baseline + 1) -Description 'the remaining test window'
    $forms[0].Close()
    [System.Windows.Forms.Application]::DoEvents()
    $dock = Wait-ForRunningWindowCount -ExpectedCount $baseline -Description 'the original process-group count'
    Write-Output 'PASS closing windows removes their live Dock entries'

    $quitCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'Deskbar beenden')
    $quit = $dock.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $quitCondition)
    if (-not $quit) { throw 'Deskbar quit button not found.' }
    $quit.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    if (-not $deskbar.WaitForExit(5000)) { throw 'Deskbar did not exit normally.' }
    if ($deskbar.ExitCode -ne 0) { throw "Deskbar exit code: $($deskbar.ExitCode)" }
    Write-Output 'PASS normal Deskbar shutdown'
}
finally {
    foreach ($form in $forms) {
        if (-not $form.IsDisposed) {
            $form.Close()
            $form.Dispose()
        }
    }
    if ($foregroundAnchor -and -not $foregroundAnchor.IsDisposed) {
        $foregroundAnchor.Close()
        $foregroundAnchor.Dispose()
    }
    [System.Windows.Forms.Application]::DoEvents()
    if ($deskbar -and -not $deskbar.HasExited) { Stop-Process -Id $deskbar.Id }
}
