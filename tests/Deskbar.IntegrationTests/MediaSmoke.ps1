param(
    [string]$FirefoxPath = (Join-Path $env:ProgramFiles 'Mozilla Firefox\firefox.exe')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
if (Get-Process Deskbar -ErrorAction SilentlyContinue) { throw 'Close any running Deskbar instance before this test.' }
if (-not (Test-Path -LiteralPath $FirefoxPath)) { throw "Firefox not found: $FirefoxPath" }
$profile = Join-Path $env:TEMP "DeskbarMediaSmoke-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $profile | Out-Null
$firefox = $null
$deskbar = $null
try {
    @(
        'user_pref("media.autoplay.default", 0);'
        'user_pref("media.autoplay.blocking_policy", 0);'
        'user_pref("media.hardwaremediakeys.enabled", true);'
    ) | Set-Content -LiteralPath (Join-Path $profile 'user.js') -Encoding Ascii
    $html = Join-Path $PSScriptRoot 'MediaSmoke.html'
    [void](Start-Process $FirefoxPath -ArgumentList @('-no-remote', '-profile', "`"$profile`"", "`"$html`"") -PassThru)
    $root = [System.Windows.Automation.AutomationElement]::RootElement

    function Find-Control([int]$processId, [string]$name, $type) {
        $condition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $processId)
        $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)
        foreach ($window in $windows) {
            $all = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
            $control = $all | Where-Object { $_.Current.Name -eq $name -and $_.Current.ControlType -eq $type } | Select-Object -First 1
            if ($control) { return $control }
        }
        return $null
    }

    function Wait-Control([int]$processId, [string]$name, $type) {
        for ($i = 0; $i -lt 30; $i++) {
            $control = Find-Control $processId $name $type
            if ($control) { return $control }
            Start-Sleep -Seconds 1
        }
        throw "Control not found: $name"
    }

    function Invoke-Button([int]$processId, [string]$name) {
        $button = Wait-Control $processId $name ([System.Windows.Automation.ControlType]::Button)
        if (-not $button.Current.IsEnabled) { throw "Button disabled: $name" }
        $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    }

    for ($i = 0; $i -lt 30 -and -not $firefox; $i++) {
        $candidates = Get-CimInstance Win32_Process -Filter "Name = 'firefox.exe'" |
            Where-Object { $_.CommandLine -and $_.CommandLine.Contains($profile) }
        foreach ($candidate in $candidates) {
            $candidateProcess = Get-Process -Id $candidate.ProcessId -ErrorAction SilentlyContinue
            if ($candidateProcess -and $candidateProcess.MainWindowTitle -like 'Deskbar media playing*') {
                $firefox = $candidateProcess
                break
            }
        }
        if (-not $firefox) { Start-Sleep -Seconds 1 }
    }
    if (-not $firefox) { throw 'The isolated Firefox media test did not start playing.' }
    $exe = Join-Path $PSScriptRoot '..\..\src\Deskbar.App\bin\x64\Release\net10.0-windows10.0.26100.0\Deskbar.exe'
    $deskbar = Start-Process $exe -PassThru
    [void](Wait-Control $deskbar.Id 'Deskbar test initial' ([System.Windows.Automation.ControlType]::Text))
    Write-Output 'PASS current media session'
    Invoke-Button $deskbar.Id ([string][char]0x2304)
    Invoke-Button $deskbar.Id ('N' + [char]0x00e4 + 'chster Titel')
    [void](Wait-Control $deskbar.Id 'Deskbar test next' ([System.Windows.Automation.ControlType]::Text))
    Write-Output 'PASS next track'
    Invoke-Button $deskbar.Id 'Vorheriger Titel'
    [void](Wait-Control $deskbar.Id 'Deskbar test previous' ([System.Windows.Automation.ControlType]::Text))
    Write-Output 'PASS previous track'
    $nextName = 'N' + [char]0x00e4 + 'chster Titel'
    for ($i = 0; $i -lt 15; $i++) {
        $next = Wait-Control $deskbar.Id $nextName ([System.Windows.Automation.ControlType]::Button)
        if (-not $next.Current.IsEnabled) { break }
        Start-Sleep -Seconds 1
    }
    if ($next.Current.IsEnabled) { throw 'Unsupported next-track command remained enabled.' }
    $previous = Wait-Control $deskbar.Id 'Vorheriger Titel' ([System.Windows.Automation.ControlType]::Button)
    if ($previous.Current.IsEnabled) { throw 'Unsupported previous-track command remained enabled.' }
    Write-Output 'PASS unavailable track commands are disabled'
    Invoke-Button $deskbar.Id ([string][char]0x2161)
    [void](Wait-Control $deskbar.Id ([string][char]0x25b6) ([System.Windows.Automation.ControlType]::Button))
    Write-Output 'PASS pause'
    Invoke-Button $deskbar.Id ([string][char]0x25b6)
    [void](Wait-Control $deskbar.Id ([string][char]0x2161) ([System.Windows.Automation.ControlType]::Button))
    Write-Output 'PASS play'
    Invoke-Button $deskbar.Id ([string][char]0x00d7)
    if (-not $deskbar.WaitForExit(5000)) { throw 'Deskbar did not exit normally.' }
    if ($deskbar.ExitCode -ne 0) { throw "Deskbar exit code: $($deskbar.ExitCode)" }
    Write-Output 'PASS normal shutdown'
}
finally {
    if ($deskbar -and -not $deskbar.HasExited) { Stop-Process -Id $deskbar.Id }
    if (-not $firefox) {
        $candidate = Get-CimInstance Win32_Process -Filter "Name = 'firefox.exe'" |
            Where-Object { $_.CommandLine -and $_.CommandLine.Contains($profile) } | Select-Object -First 1
        if ($candidate) { $firefox = Get-Process -Id $candidate.ProcessId -ErrorAction SilentlyContinue }
    }
    if ($firefox -and -not $firefox.HasExited) {
        [void]$firefox.CloseMainWindow()
        if (-not $firefox.WaitForExit(10000)) { Stop-Process -Id $firefox.Id; $firefox.WaitForExit() }
    }
    Start-Sleep -Seconds 4
    Remove-Item -LiteralPath $profile -Recurse -Force
}
