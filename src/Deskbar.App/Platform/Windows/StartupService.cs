using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.ApplicationModel;

namespace Deskbar.Platform.Windows;

public enum StartupStatus
{
    Disabled,
    Enabled,
    OtherInstallation,
    DisabledByUser,
    DisabledByPolicy,
    EnabledByPolicy
}

public sealed class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string TaskId = "DeskbarStartup";
    private const int NoPackage = 15700;
    private const int InsufficientBuffer = 122;

    public async Task<StartupStatus> GetStatusAsync()
    {
        if (HasPackageIdentity())
        {
            return FromTaskState((await StartupTask.GetAsync(TaskId)).State);
        }

        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return RegistryStartup.GetStatus(key, GetExecutablePath());
    }

    public async Task<StartupStatus> SetEnabledAsync(bool enabled, StartupStatus expectedStatus)
    {
        if (HasPackageIdentity())
        {
            var task = await StartupTask.GetAsync(TaskId);
            EnsureUnchanged(expectedStatus, FromTaskState(task.State));
            if (enabled)
            {
                return FromTaskState(await task.RequestEnableAsync());
            }

            task.Disable();
            return FromTaskState(task.State);
        }

        using var key = enabled
            ? Registry.CurrentUser.CreateSubKey(RunKey, writable: true)
            : Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null)
        {
            if (enabled)
            {
                throw new InvalidOperationException("Could not open the Windows startup registry key.");
            }

            EnsureUnchanged(expectedStatus, StartupStatus.Disabled);
            return StartupStatus.Disabled;
        }

        var executable = GetExecutablePath();
        EnsureUnchanged(expectedStatus, RegistryStartup.GetStatus(key, executable));
        RegistryStartup.SetEnabled(key, executable, enabled);
        return RegistryStartup.GetStatus(key, executable);
    }

    private static void EnsureUnchanged(StartupStatus expected, StartupStatus current)
    {
        if (expected != current)
        {
            throw new InvalidOperationException("The startup setting changed while the settings dialog was open.");
        }
    }

    private static string GetExecutablePath()
    {
        var executable = Path.Combine(AppContext.BaseDirectory, "Deskbar.exe");
        if (!File.Exists(executable))
        {
            throw new FileNotFoundException("Deskbar.exe is required to enable startup.", executable);
        }

        return Path.GetFullPath(executable);
    }

    private static bool HasPackageIdentity()
    {
        uint length = 0;
        var result = GetCurrentPackageFullName(ref length, nint.Zero);
        return result switch
        {
            NoPackage => false,
            InsufficientBuffer => true,
            _ => throw new Win32Exception(result, "Could not determine package identity.")
        };
    }

    private static StartupStatus FromTaskState(StartupTaskState state) => state switch
    {
        StartupTaskState.Disabled => StartupStatus.Disabled,
        StartupTaskState.Enabled => StartupStatus.Enabled,
        StartupTaskState.DisabledByUser => StartupStatus.DisabledByUser,
        StartupTaskState.DisabledByPolicy => StartupStatus.DisabledByPolicy,
        StartupTaskState.EnabledByPolicy => StartupStatus.EnabledByPolicy,
        _ => throw new InvalidOperationException($"Unknown startup task state: {state}.")
    };

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, nint packageFullName);
}

public static class RegistryStartup
{
    private const string ValueName = "MKaiser110.Deskbar";

    public static StartupStatus GetStatus(RegistryKey? key, string executable)
    {
        var value = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return value switch
        {
            null => StartupStatus.Disabled,
            string command when string.Equals(command, Quote(executable), StringComparison.OrdinalIgnoreCase) =>
                StartupStatus.Enabled,
            _ => StartupStatus.OtherInstallation
        };
    }

    public static void SetEnabled(RegistryKey key, string executable, bool enabled)
    {
        if (enabled)
        {
            key.SetValue(ValueName, Quote(executable), RegistryValueKind.String);
        }
        else
        {
            if (GetStatus(key, executable) == StartupStatus.OtherInstallation)
            {
                throw new InvalidOperationException("The startup entry now points to another installation.");
            }

            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    private static string Quote(string executable) => $"\"{executable}\"";
}
