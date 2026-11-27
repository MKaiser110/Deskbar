using Deskbar.Platform.Windows;
using Windows.Networking.Connectivity;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class NetworkStatusServiceTests
{
    [Theory]
    [InlineData(null, "Kein Profil")]
    [InlineData(NetworkConnectivityLevel.None, "Keine Verbindung")]
    [InlineData(NetworkConnectivityLevel.LocalAccess, "Lokales Netz")]
    [InlineData(NetworkConnectivityLevel.ConstrainedInternetAccess, "Eingeschränkt")]
    [InlineData(NetworkConnectivityLevel.InternetAccess, "Internet erkannt")]
    public void DescribesWindowsConnectivityWithoutInventingReachability(NetworkConnectivityLevel? level, string expected)
    {
        Assert.Equal(expected, NetworkStatusService.Describe(level));
    }

    [Fact]
    public void UnknownConnectivityIsReportedAsAnError()
    {
        Assert.Throws<InvalidDataException>(() => NetworkStatusService.Describe((NetworkConnectivityLevel)999));
    }
}
