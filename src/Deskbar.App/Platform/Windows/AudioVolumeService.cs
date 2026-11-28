using System.Runtime.InteropServices;
using Deskbar.Diagnostics;
using Microsoft.UI.Dispatching;

namespace Deskbar.Platform.Windows;

public readonly record struct AudioVolumeStatus(int Percent, bool Muted)
{
    public static AudioVolumeStatus FromScalar(float scalar, bool muted)
    {
        if (!float.IsFinite(scalar) || scalar is < 0 or > 1)
        {
            throw new InvalidDataException("Windows returned an invalid endpoint volume.");
        }

        return new AudioVolumeStatus((int)Math.Round(scalar * 100, MidpointRounding.AwayFromZero), muted);
    }

    public string Describe() => Muted ? $"Stumm ({Percent}%)" : $"{Percent}%";
}

public sealed class AudioVolumeService : IDisposable
{
    private const int NotFound = unchecked((int)0x80070490);
    private const int RenderFlow = 0;
    private const int MultimediaRole = 1;
    private const uint AllClassContexts = 23;
    private readonly DispatcherQueue _dispatcher;
    private readonly Action<AudioVolumeStatus?, bool> _update;
    private readonly IMMDeviceEnumerator _enumerator;
    private readonly AudioDeviceCallback _deviceCallback;
    private IAudioEndpointVolume? _endpoint;
    private AudioVolumeCallback? _callback;
    private bool _registered;
    private bool _deviceRegistered;
    private bool _disposed;
    private int _generation;

    public AudioVolumeService(DispatcherQueue dispatcher, Action<AudioVolumeStatus?, bool> update)
    {
        _dispatcher = dispatcher;
        _update = update;
        _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        _deviceCallback = new AudioDeviceCallback(OnDefaultDeviceChanged);
        try
        {
            Marshal.ThrowExceptionForHR(_enumerator.RegisterEndpointNotificationCallback(_deviceCallback));
            _deviceRegistered = true;
            RefreshEndpoint();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void OnDefaultDeviceChanged(int dataFlow, int role)
    {
        if (dataFlow != RenderFlow || role != MultimediaRole)
        {
            return;
        }

        if (!_dispatcher.TryEnqueue(() =>
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                RefreshEndpoint();
            }
            catch (Exception exception)
            {
                FileLog.Write("ERROR", "Could not follow the default audio output device.", exception);
                _update(null, false);
            }
        }))
        {
            FileLog.Write("ERROR", "Could not dispatch the audio device change.");
        }
    }

    public void Refresh()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RefreshEndpoint();
    }

    private void RefreshEndpoint()
    {
        _generation++;
        ReleaseEndpoint();
        IMMDevice? device = null;
        try
        {
            var result = _enumerator.GetDefaultAudioEndpoint(RenderFlow, MultimediaRole, out device);
            if (result == NotFound)
            {
                _update(null, false);
                return;
            }

            Marshal.ThrowExceptionForHR(result);
            var id = typeof(IAudioEndpointVolume).GUID;
            Marshal.ThrowExceptionForHR(device!.Activate(ref id, AllClassContexts, nint.Zero, out var activated));
            _endpoint = (IAudioEndpointVolume)activated;
            var generation = _generation;
            _callback = new AudioVolumeCallback(data => OnVolumeNotification(generation, data));
            Marshal.ThrowExceptionForHR(_endpoint.RegisterControlChangeNotify(_callback));
            _registered = true;
            Marshal.ThrowExceptionForHR(_endpoint.GetMasterVolumeLevelScalar(out var scalar));
            Marshal.ThrowExceptionForHR(_endpoint.GetMute(out var muted));
            _update(AudioVolumeStatus.FromScalar(scalar, muted), false);
        }
        catch
        {
            _generation++;
            ReleaseEndpoint();
            throw;
        }
        finally
        {
            if (device is not null)
            {
                Marshal.ReleaseComObject(device);
            }
        }
    }

    internal void OnVolumeNotification(int generation, nint data)
    {
        try
        {
            var status = ReadNotification(data);
            if (!_dispatcher.TryEnqueue(() =>
            {
                if (!_disposed && generation == _generation)
                {
                    _update(status, true);
                }
            }))
            {
                FileLog.Write("ERROR", "Could not dispatch the audio volume change.");
            }
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not process an audio volume notification.", exception);
        }
    }

    internal static AudioVolumeStatus ReadNotification(nint data)
    {
        var notification = Marshal.PtrToStructure<AudioVolumeNotification>(data);
        return AudioVolumeStatus.FromScalar(notification.MasterVolume, notification.Muted);
    }

    private void ReleaseEndpoint()
    {
        if (_endpoint is null)
        {
            return;
        }

        if (_registered && _callback is not null)
        {
            var result = _endpoint.UnregisterControlChangeNotify(_callback);
            if (result < 0)
            {
                FileLog.Write("ERROR", "Could not unregister the audio volume callback.", Marshal.GetExceptionForHR(result));
            }
        }

        _registered = false;
        _callback = null;
        Marshal.ReleaseComObject(_endpoint);
        _endpoint = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _generation++;
        if (_deviceRegistered)
        {
            var result = _enumerator.UnregisterEndpointNotificationCallback(_deviceCallback);
            if (result < 0)
            {
                FileLog.Write("ERROR", "Could not unregister the audio device callback.", Marshal.GetExceptionForHR(result));
            }
            _deviceRegistered = false;
        }
        ReleaseEndpoint();
        Marshal.ReleaseComObject(_enumerator);
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct AudioVolumeNotification
{
    public Guid EventContext;
    [MarshalAs(UnmanagedType.Bool)] public bool Muted;
    public float MasterVolume;
    public uint Channels;
}

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
internal sealed class AudioVolumeCallback(Action<nint> notify) : IAudioEndpointVolumeCallback
{
    public int OnNotify(nint data)
    {
        if (data != nint.Zero)
        {
            notify(data);
        }
        else
        {
            FileLog.Write("ERROR", "Windows sent an empty audio volume notification.");
        }

        return 0;
    }
}

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
internal sealed class AudioDeviceCallback(Action<int, int> changed) : IMMNotificationClient
{
    public int OnDeviceStateChanged(string deviceId, uint newState) => 0;
    public int OnDeviceAdded(string deviceId) => 0;
    public int OnDeviceRemoved(string deviceId) => 0;
    public int OnDefaultDeviceChanged(int dataFlow, int role, string? deviceId)
    {
        changed(dataFlow, role);
        return 0;
    }
    public int OnPropertyValueChanged(string deviceId, AudioPropertyKey key) => 0;
}

[StructLayout(LayoutKind.Sequential)]
public struct AudioPropertyKey
{
    public Guid FormatId;
    public uint PropertyId;
}

[ComImport]
[Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumerator;

[ComImport]
[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out nint devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice? device);
    [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient callback);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient callback);
}

[ComImport]
[Guid("D666063F-1587-4E43-81F1-B948E807363F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, uint clsctx, nint activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object result);
}

[ComImport]
[Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
    [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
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

[ComVisible(true)]
[Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioEndpointVolumeCallback
{
    [PreserveSig] int OnNotify(nint data);
}

[ComVisible(true)]
[Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMMNotificationClient
{
    [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, uint newState);
    [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
    [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
    [PreserveSig] int OnDefaultDeviceChanged(int dataFlow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? deviceId);
    [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, AudioPropertyKey key);
}
