param(
    [ValidateRange(1, 3600)][int]$WarmupSeconds = 300,
    [ValidateRange(1, 3600)][int]$SampleSeconds = 300
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
if (Get-Process Deskbar -ErrorAction SilentlyContinue) { throw 'Close any running Deskbar instance before this measurement.' }
$exe = Join-Path $PSScriptRoot '..\src\Deskbar.App\bin\x64\Release\net10.0-windows10.0.26100.0\Deskbar.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw 'Build the Release x64 app before measuring.' }
$stopwatch = [Diagnostics.Stopwatch]::StartNew()
$process = Start-Process -FilePath $exe -PassThru
Write-Output "Deskbar process ID: $($process.Id)"
try {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
    $dock = $null
    while ($stopwatch.Elapsed.TotalSeconds -lt 30 -and -not $dock) {
        if ($process.HasExited) { throw 'Deskbar exited during startup.' }
        $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)
        $dock = $windows | Where-Object {
            $_.Current.Name -eq 'Deskbar' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane -and
            -not $_.Current.IsOffscreen
        } | Select-Object -First 1
        if (-not $dock) { Start-Sleep -Milliseconds 100 }
    }
    if (-not $dock) { throw 'Visible Dock not found within 30 seconds.' }
    $visibleSeconds = $stopwatch.Elapsed.TotalSeconds
    $os = Get-CimInstance Win32_OperatingSystem
    $cpu = Get-CimInstance Win32_Processor | Select-Object -First 1 -ExpandProperty Name
    Write-Output "Windows: $($os.Caption), build $($os.BuildNumber); CPU: $cpu"
    Write-Output ("One startup observation to visible Dock: {0:F2} s" -f $visibleSeconds)
    Write-Output "Warming up for $WarmupSeconds seconds; leave Deskbar idle."
    if ($process.WaitForExit($WarmupSeconds * 1000)) { throw 'Deskbar exited during warmup.' }
    $process.Refresh()
    $cpuStart = $process.TotalProcessorTime.TotalSeconds
    $sampleWatch = [Diagnostics.Stopwatch]::StartNew()
    Write-Output "Sampling idle CPU for $SampleSeconds seconds."
    if ($process.WaitForExit($SampleSeconds * 1000)) { throw 'Deskbar exited during sampling.' }
    $sampleWatch.Stop()
    $process.Refresh()
    $cpuSeconds = $process.TotalProcessorTime.TotalSeconds - $cpuStart
    $cpuPercent = 100 * $cpuSeconds / $sampleWatch.Elapsed.TotalSeconds
    $privateMb = $process.PrivateMemorySize64 / 1MB
    $workingMb = $process.WorkingSet64 / 1MB
    Write-Output ("Elapsed: {0:F1} s; CPU sample: {1:F1} s; CPU time: {2:F3} s" -f $stopwatch.Elapsed.TotalSeconds, $sampleWatch.Elapsed.TotalSeconds, $cpuSeconds)
    Write-Output ("CPU mean (one logical core = 100%): {0:F2}%; private bytes: {1:F1} MiB; working set: {2:F1} MiB" -f $cpuPercent, $privateMb, $workingMb)
    $dock = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$dock.Current.NativeWindowHandle)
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
