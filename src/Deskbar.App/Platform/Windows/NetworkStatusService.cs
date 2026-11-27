using Deskbar.Diagnostics;
using Windows.Networking.Connectivity;

namespace Deskbar.Platform.Windows;

public sealed class NetworkStatusService : IDisposable
{
    private bool _disposed;

    public event Action? Changed;

    public NetworkStatusService()
    {
        NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged;
    }

    public static string Read() =>
        Describe(NetworkInformation.GetInternetConnectionProfile()?.GetNetworkConnectivityLevel());

    public static string Describe(NetworkConnectivityLevel? level) => level switch
    {
        null => "Kein Profil",
        NetworkConnectivityLevel.None => "Keine Verbindung",
        NetworkConnectivityLevel.LocalAccess => "Lokales Netz",
        NetworkConnectivityLevel.ConstrainedInternetAccess => "Eingeschränkt",
        NetworkConnectivityLevel.InternetAccess => "Internet erkannt",
        _ => throw new InvalidDataException("Windows returned an unknown network connectivity level.")
    };

    private void OnNetworkStatusChanged(object sender)
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not schedule a network status update.", exception);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        NetworkInformation.NetworkStatusChanged -= OnNetworkStatusChanged;
    }
}
