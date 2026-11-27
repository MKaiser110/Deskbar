using Deskbar.Platform.Windows;
using Microsoft.Win32;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class RegistryStartupTests
{
    [Fact]
    public void EnableAndDisableOnlyChangeDeskbarEntry()
    {
        var path = $@"Software\DeskbarStartupTest-{Guid.NewGuid():N}";
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path, writable: true);
            key.SetValue("AnotherApp", "unchanged");
            const string executable = @"C:\Program Files\Deskbar\Deskbar.exe";

            Assert.Equal(StartupStatus.Disabled, RegistryStartup.GetStatus(key, executable));
            RegistryStartup.SetEnabled(key, executable, true);
            Assert.Equal(StartupStatus.Enabled, RegistryStartup.GetStatus(key, executable));
            Assert.Equal($"\"{executable}\"", key.GetValue("MKaiser110.Deskbar"));

            RegistryStartup.SetEnabled(key, executable, false);
            Assert.Equal(StartupStatus.Disabled, RegistryStartup.GetStatus(key, executable));
            Assert.Equal("unchanged", key.GetValue("AnotherApp"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKey(path, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void DisableDoesNotRemoveAnotherInstallation()
    {
        var path = $@"Software\DeskbarStartupTest-{Guid.NewGuid():N}";
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path, writable: true);
            const string other = @"C:\Other\Deskbar.exe";
            const string current = @"C:\Current\Deskbar.exe";
            RegistryStartup.SetEnabled(key, other, true);

            Assert.Equal(StartupStatus.OtherInstallation, RegistryStartup.GetStatus(key, current));
            Assert.Throws<InvalidOperationException>(() => RegistryStartup.SetEnabled(key, current, false));
            Assert.Equal(StartupStatus.Enabled, RegistryStartup.GetStatus(key, other));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKey(path, throwOnMissingSubKey: false);
        }
    }
}
