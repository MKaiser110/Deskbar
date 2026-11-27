using Deskbar.Platform.Windows;
using System.Runtime.InteropServices;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class AudioVolumeStatusTests
{
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int NativeNotify(nint instance, nint data);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int NativeDeviceChanged(nint instance, int dataFlow, int role, nint deviceId);

    [Theory]
    [InlineData(0f, false, "0%")]
    [InlineData(0.5f, false, "50%")]
    [InlineData(1f, true, "Stumm (100%)")]
    public void DescribesWindowsEndpointVolume(float scalar, bool muted, string expected)
    {
        Assert.Equal(expected, AudioVolumeStatus.FromScalar(scalar, muted).Describe());
    }

    [Theory]
    [InlineData(-0.1f)]
    [InlineData(1.1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void RejectsInvalidVolumeValues(float scalar)
    {
        Assert.Throws<InvalidDataException>(() => AudioVolumeStatus.FromScalar(scalar, false));
    }

    [Fact]
    public void CallbackReadsNativeVolumeNotificationBeforeReturning()
    {
        AudioVolumeStatus? observed = null;
        var callback = new AudioVolumeCallback(data => observed = AudioVolumeService.ReadNotification(data));
        var pointer = Marshal.AllocHGlobal(Marshal.SizeOf<AudioVolumeNotification>());
        try
        {
            Marshal.StructureToPtr(new AudioVolumeNotification
            {
                EventContext = Guid.NewGuid(),
                MasterVolume = 0.5f,
                Muted = true,
                Channels = 2
            }, pointer, false);

            var callbackInterface = Marshal.GetComInterfaceForObject(callback, typeof(IAudioEndpointVolumeCallback));
            try
            {
                var vtable = Marshal.ReadIntPtr(callbackInterface);
                var method = Marshal.ReadIntPtr(vtable, 3 * nint.Size);
                var notify = Marshal.GetDelegateForFunctionPointer<NativeNotify>(method);
                Assert.Equal(0, notify(callbackInterface, pointer));
                Assert.Equal(new AudioVolumeStatus(50, true), observed);
            }
            finally
            {
                Marshal.Release(callbackInterface);
            }

        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    [Fact]
    public void DeviceCallbackReceivesDefaultDeviceRoleFromCom()
    {
        (int Flow, int Role)? observed = null;
        var callback = new AudioDeviceCallback((flow, role) => observed = (flow, role));
        var callbackInterface = Marshal.GetComInterfaceForObject(callback, typeof(IMMNotificationClient));
        try
        {
            var vtable = Marshal.ReadIntPtr(callbackInterface);
            var method = Marshal.ReadIntPtr(vtable, 6 * nint.Size);
            var notify = Marshal.GetDelegateForFunctionPointer<NativeDeviceChanged>(method);
            Assert.Equal(0, notify(callbackInterface, 0, 1, nint.Zero));
            Assert.Equal((0, 1), observed);
        }
        finally
        {
            Marshal.Release(callbackInterface);
        }
    }
}
