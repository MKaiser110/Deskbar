using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Deskbar.Core;

namespace Deskbar.Platform.Windows;

internal sealed class CalDavCredentialStore
{
    private const int NotFound = 1168;
    private const int MaxBlobBytes = 2560;
    private static readonly UnicodeEncoding PasswordEncoding = new(false, false, true);
    private readonly ICredentialNative _native;

    public CalDavCredentialStore() : this(new CredentialNative()) { }

    internal CalDavCredentialStore(ICredentialNative native)
    {
        ArgumentNullException.ThrowIfNull(native);
        _native = native;
    }

    public void Save(Guid accountId, Uri collection, NetworkCredential credential)
    {
        var target = Target(accountId, collection);
        ArgumentNullException.ThrowIfNull(credential);
        if (string.IsNullOrWhiteSpace(credential.UserName) || credential.UserName.Length > 513 ||
            credential.UserName.Contains('\0') || credential.Domain.Length != 0)
        {
            throw new ArgumentException("A CalDAV credential requires a valid user name without a separate domain.", nameof(credential));
        }

        if (PasswordEncoding.GetByteCount(credential.Password) > MaxBlobBytes)
        {
            throw new ArgumentException("The CalDAV password exceeds the Windows credential size limit.", nameof(credential));
        }
        var password = PasswordEncoding.GetBytes(credential.Password);
        try
        {
            var blob = password.Length == 0 ? IntPtr.Zero : Marshal.AllocHGlobal(password.Length);
            try
            {
                if (password.Length != 0)
                {
                    Marshal.Copy(password, 0, blob, password.Length);
                }
                var native = new NativeCredential
                {
                    Type = 1,
                    TargetName = target,
                    CredentialBlobSize = (uint)password.Length,
                    CredentialBlob = blob,
                    Persist = 2,
                    UserName = credential.UserName
                };
                if (!_native.Write(ref native, out var error))
                {
                    throw new Win32Exception(error, "Unable to save the CalDAV credential.");
                }
            }
            finally
            {
                ClearAndFree(blob, password.Length);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
        }
    }

    public NetworkCredential? Read(Guid accountId, Uri collection)
    {
        if (!_native.Read(Target(accountId, collection), out var pointer, out var error))
        {
            if (error == NotFound)
            {
                return null;
            }
            throw new Win32Exception(error, "Unable to read the CalDAV credential.");
        }
        if (pointer == IntPtr.Zero)
        {
            throw new InvalidDataException("Windows returned an invalid CalDAV credential.");
        }

        try
        {
            var native = Marshal.PtrToStructure<NativeCredential>(pointer);
            if (native.Type != 1 || string.IsNullOrWhiteSpace(native.UserName) || native.UserName.Length > 513 ||
                native.CredentialBlobSize > MaxBlobBytes || native.CredentialBlobSize % 2 != 0 ||
                (native.CredentialBlobSize != 0 && native.CredentialBlob == IntPtr.Zero))
            {
                throw new InvalidDataException("Windows returned an invalid CalDAV credential.");
            }
            var password = new byte[(int)native.CredentialBlobSize];
            try
            {
                if (password.Length != 0)
                {
                    Marshal.Copy(native.CredentialBlob, password, 0, password.Length);
                }
                return new NetworkCredential(native.UserName, PasswordEncoding.GetString(password));
            }
            catch (DecoderFallbackException exception)
            {
                throw new InvalidDataException("Windows returned an invalid CalDAV password encoding.", exception);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(password);
            }
        }
        finally
        {
            _native.Free(pointer);
        }
    }

    public bool Delete(Guid accountId, Uri collection)
    {
        if (_native.Delete(Target(accountId, collection), out var error))
        {
            return true;
        }
        if (error == NotFound)
        {
            return false;
        }
        throw new Win32Exception(error, "Unable to delete the CalDAV credential.");
    }

    private static string Target(Guid accountId, Uri collection)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("The CalDAV account ID cannot be empty.", nameof(accountId));
        }
        CalDavCollectionUri.Validate(collection);
        var host = collection.HostNameType == UriHostNameType.IPv6
            ? collection.IdnHost
            : collection.IdnHost.ToLowerInvariant();
        var origin = host + "\n" + collection.Port.ToString(CultureInfo.InvariantCulture);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(origin)));
        return $"MKaiser110.Deskbar.CalDAV.{accountId:N}.{fingerprint}";
    }

    private static void ClearAndFree(IntPtr pointer, int length)
    {
        if (pointer == IntPtr.Zero)
        {
            return;
        }
        for (var index = 0; index < length; index++)
        {
            Marshal.WriteByte(pointer, index, 0);
        }
        Marshal.FreeHGlobal(pointer);
    }
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct NativeCredential
{
    public uint Flags;
    public uint Type;
    [MarshalAs(UnmanagedType.LPWStr)] public string? TargetName;
    [MarshalAs(UnmanagedType.LPWStr)] public string? Comment;
    public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
    public uint CredentialBlobSize;
    public IntPtr CredentialBlob;
    public uint Persist;
    public uint AttributeCount;
    public IntPtr Attributes;
    [MarshalAs(UnmanagedType.LPWStr)] public string? TargetAlias;
    [MarshalAs(UnmanagedType.LPWStr)] public string? UserName;
}

internal interface ICredentialNative
{
    bool Write(ref NativeCredential credential, out int error);
    bool Read(string target, out IntPtr credential, out int error);
    bool Delete(string target, out int error);
    void Free(IntPtr credential);
}

internal sealed class CredentialNative : ICredentialNative
{
    public bool Write(ref NativeCredential credential, out int error)
    {
        var success = CredWrite(ref credential, 0);
        error = success ? 0 : Marshal.GetLastWin32Error();
        return success;
    }

    public bool Read(string target, out IntPtr credential, out int error)
    {
        var success = CredRead(target, 1, 0, out credential);
        error = success ? 0 : Marshal.GetLastWin32Error();
        return success;
    }

    public bool Delete(string target, out int error)
    {
        var success = CredDelete(target, 1, 0);
        error = success ? 0 : Marshal.GetLastWin32Error();
        return success;
    }

    public void Free(IntPtr credential) => CredFree(credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);
}
