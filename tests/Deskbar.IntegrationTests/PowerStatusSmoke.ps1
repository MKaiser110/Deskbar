$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DeskbarPowerTest {
    [StructLayout(LayoutKind.Sequential)] public struct Status {
        public byte Ac, Flags, Percent, Saver;
        public uint Lifetime, FullLifetime;
    }
    [DllImport("kernel32.dll", SetLastError=true)] public static extern bool GetSystemPowerStatus(out Status status);
    [DllImport("user32.dll", SetLastError=true)] public static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, UIntPtr wparam, IntPtr lparam, uint flags, uint timeout, out UIntPtr result);
}
[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] public class AudioEnumerator {}
[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioEnumerator {
    [PreserveSig] int EnumAudioEndpoints(int flow, uint mask, out IntPtr devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IAudioDevice device);
}
[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioDevice {
    [PreserveSig] int Activate(ref Guid iid, uint clsctx, IntPtr args, [MarshalAs(UnmanagedType.IUnknown)] out object result);
}
[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioVolume {
    [PreserveSig] int RegisterControlChangeNotify(IntPtr callback);
    [PreserveSig] int UnregisterControlChangeNotify(IntPtr callback);
    [PreserveSig] int GetChannelCount(out uint channels);
    [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid context);
    [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
    [PreserveSig] int GetMasterVolumeLevel(out float level);
    [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, ref Guid context);
    [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
    [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
    [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid context);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
}
public static class DeskbarAudioTest {
    public static string Read() {
        var enumerator = (IAudioEnumerator)new AudioEnumerator();
        IAudioDevice device = null;
        IAudioVolume volume = null;
        try {
            int hr = enumerator.GetDefaultAudioEndpoint(0, 1, out device);
            if (hr == unchecked((int)0x80070490)) return "nicht verf\u00fcgbar";
            Marshal.ThrowExceptionForHR(hr);
            var id = typeof(IAudioVolume).GUID;
            object activated;
            Marshal.ThrowExceptionForHR(device.Activate(ref id, 23, IntPtr.Zero, out activated));
            volume = (IAudioVolume)activated;
            float scalar;
            bool muted;
            Marshal.ThrowExceptionForHR(volume.GetMasterVolumeLevelScalar(out scalar));
            Marshal.ThrowExceptionForHR(volume.GetMute(out muted));
            var percent = (int)Math.Round(scalar * 100, MidpointRounding.AwayFromZero);
            return muted ? "Stumm (" + percent + "%)" : percent + "%";
        } finally {
            if (volume != null) Marshal.ReleaseComObject(volume);
            if (device != null) Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(enumerator);
        }
    }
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
        $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)
        $control = @(foreach ($window in $windows) {
            $all = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
            $all | Where-Object { $_.Current.Name -like $name -and $_.Current.ControlType -eq $type }
        }) | Select-Object -First 1
        if (-not $control) { throw "Control not found: $name" }
        return $control
    }

    function Invoke-Button([string]$name) {
        (Find-Control $name ([System.Windows.Automation.ControlType]::Button)).GetCurrentPattern(
            [System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    }

    $status = New-Object DeskbarPowerTest+Status
    if (-not [DeskbarPowerTest]::GetSystemPowerStatus([ref]$status)) { throw 'GetSystemPowerStatus failed.' }
    if ($status.Flags -ne 255 -and ($status.Flags -band 128) -ne 0) {
        $expected = 'Kein Akku'
    }
    else {
        $expected = if ($status.Percent -le 100) { "$($status.Percent)%" } else { 'unbekannt' }
        if ($status.Flags -ne 255 -and ($status.Flags -band 8) -ne 0) {
            $expected += ' (l' + [char]0x00e4 + 'dt)'
        }
    }
    $network = [Windows.Networking.Connectivity.NetworkInformation,Windows,ContentType=WindowsRuntime]
    $profile = $network::GetInternetConnectionProfile()
    if ($null -eq $profile) {
        $networkExpected = 'Kein Profil'
    }
    else {
        $networkExpected = switch ($profile.GetNetworkConnectivityLevel().ToString()) {
            'None' { 'Keine Verbindung' }
            'LocalAccess' { 'Lokales Netz' }
            'ConstrainedInternetAccess' { 'Eingeschr' + [char]0x00e4 + 'nkt' }
            'InternetAccess' { 'Internet erkannt' }
            default { throw 'Windows reported an unexpected connectivity level.' }
        }
    }

    Invoke-Button 'Island umschalten'
    Start-Sleep -Seconds 1
    Invoke-Button 'Stats'
    [void](Find-Control "Akku: $expected" ([System.Windows.Automation.ControlType]::Text))
    Write-Output 'PASS Windows battery status shown in Island'
    $networkText = Find-Control "Netzwerk: $networkExpected" ([System.Windows.Automation.ControlType]::Text)
    if ($networkText.Current.BoundingRectangle.Height -lt 12) { throw 'Island network status is clipped.' }
    Write-Output 'PASS Windows network status shown in Island'
    $volumeExpected = [DeskbarAudioTest]::Read()
    $volumeText = Find-Control ("Lautst" + [char]0x00e4 + "rke: $volumeExpected") ([System.Windows.Automation.ControlType]::Text)
    if ($volumeText.Current.BoundingRectangle.Height -lt 12) { throw 'Island audio status is clipped.' }
    Write-Output 'PASS Windows endpoint volume shown in Island'
    $brightness = Get-CimInstance -Namespace root\WMI -ClassName WmiMonitorBrightness -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty CurrentBrightness
    if ($null -ne $brightness) {
        $brightnessText = Find-Control ("Helligkeit: $([Math]::Clamp([int]$brightness,0,100))%") ([System.Windows.Automation.ControlType]::Text)
        if ($brightnessText.Current.BoundingRectangle.Height -lt 12) { throw 'Island brightness status is clipped.' }
        Write-Output 'PASS Windows WMI brightness shown in Island'
    }
    else {
        [void](Find-Control ('Helligkeit: nicht verf' + [char]0x00fc + 'gbar') ([System.Windows.Automation.ControlType]::Text))
        Write-Output 'PASS unavailable brightness shown explicitly'
    }
    Start-Sleep -Seconds 3
    $cpu = Find-Control 'CPU: *%' ([System.Windows.Automation.ControlType]::Text)
    if ($cpu.Current.Name -notmatch '^CPU: ([0-9]+)%$' -or
        [int]$Matches[1] -lt 0 -or [int]$Matches[1] -gt 100) {
        throw 'CPU measurement is not a valid percentage.'
    }
    Write-Output 'PASS CPU value becomes available after sampling'

    Invoke-Button 'Widgets'
    Start-Sleep -Seconds 1
    [void](Find-Control 'Akku * Akkustand und Ladezustand' ([System.Windows.Automation.ControlType]::CheckBox))
    [void](Find-Control 'Netzwerk * Windows-Verbindungsstatus' ([System.Windows.Automation.ControlType]::CheckBox))
    Invoke-Button 'Abbrechen'
    Write-Output 'PASS battery and network widgets available without saving settings'

    $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)
    $dock = $windows | Where-Object { $_.Current.Name -eq 'Deskbar' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane } | Select-Object -First 1
    if (-not $dock) { throw 'Dock window not found.' }
    $result = [UIntPtr]::Zero
    if ([DeskbarPowerTest]::SendMessageTimeout([IntPtr]$dock.Current.NativeWindowHandle, 0x218, [UIntPtr]::new([uint32]10), [IntPtr]::Zero, 2, 5000, [ref]$result) -eq [IntPtr]::Zero) {
        throw 'Power status message failed.'
    }
    Start-Sleep -Seconds 1
    [void](Find-Control "Akku: $expected" ([System.Windows.Automation.ControlType]::Text))
    Write-Output 'PASS synthetic power status notification'

    Invoke-Button 'Deskbar beenden'
    if (-not $process.WaitForExit(5000)) { throw 'Deskbar did not exit normally.' }
    if ($process.ExitCode -ne 0) { throw "Deskbar exit code: $($process.ExitCode)" }
    Write-Output 'PASS normal shutdown'
}
finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id }
}
