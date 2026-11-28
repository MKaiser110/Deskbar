using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using Deskbar.Platform.Windows;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class CalDavCredentialStoreTests
{
    [Fact]
    public void StoresReadsAndDeletesOnlyTheSelectedAccount()
    {
        var native = new FakeNative();
        var store = new CalDavCredentialStore(native);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        store.Save(first, new NetworkCredential("alice", "test-\u00e4-\U0001F510"));
        store.Save(second, new NetworkCredential("bob", ""));
        Assert.Equal("alice", store.Read(first)!.UserName);
        Assert.Equal("test-\u00e4-\U0001F510", store.Read(first)!.Password);
        Assert.Equal("", store.Read(second)!.Password);
        store.Save(first, new NetworkCredential("alice", new string('x', 1280)));
        Assert.Equal(1280, store.Read(first)!.Password.Length);
        Assert.True(store.Delete(first));
        Assert.False(store.Delete(first));
        Assert.Null(store.Read(first));
        Assert.Equal("bob", store.Read(second)!.UserName);
        Assert.Equal(5, native.Freed);
    }

    [Fact]
    public void RejectsInvalidAccountsAndCredentialsBeforeCallingWindows()
    {
        var native = new FakeNative();
        var store = new CalDavCredentialStore(native);
        var id = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => store.Read(Guid.Empty));
        Assert.Throws<ArgumentException>(() => store.Save(id, new NetworkCredential("", "password")));
        Assert.Throws<ArgumentException>(() => store.Save(id, new NetworkCredential("a\0b", "password")));
        Assert.Throws<ArgumentException>(() => store.Save(id, new NetworkCredential("alice", "password", "DOMAIN")));
        Assert.Throws<ArgumentException>(() => store.Save(id, new NetworkCredential("alice", new string('x', 1281))));
        Assert.Empty(native.Entries);
    }

    [Fact]
    public void ReportsNativeErrorsInsteadOfTreatingThemAsMissing()
    {
        var native = new FakeNative { Error = 5 };
        var store = new CalDavCredentialStore(native);
        var id = Guid.NewGuid();
        Assert.Equal(5, Assert.Throws<Win32Exception>(() => store.Save(id, new NetworkCredential("a", "b"))).NativeErrorCode);
        Assert.Equal(5, Assert.Throws<Win32Exception>(() => store.Read(id)).NativeErrorCode);
        Assert.Equal(5, Assert.Throws<Win32Exception>(() => store.Delete(id)).NativeErrorCode);
    }

    [Theory]
    [InlineData(new byte[] { 1 })]
    [InlineData(new byte[] { 0x00, 0xD8 })]
    public void RejectsCorruptedPasswordBlobsAndFreesNativeMemory(byte[] blob)
    {
        var native = new FakeNative();
        var store = new CalDavCredentialStore(native);
        var id = Guid.NewGuid();
        store.Save(id, new NetworkCredential("alice", "test"));
        var entry = Assert.Single(native.Entries);
        native.Entries[entry.Key] = (entry.Value.User, blob);

        Assert.Throws<InvalidDataException>(() => store.Read(id));
        Assert.Equal(1, native.Freed);
    }

    [Fact]
    public void UsesExpectedX64CredentialLayout()
    {
        Assert.Equal(80, Marshal.SizeOf<NativeCredential>());
        Assert.Equal(40, Marshal.OffsetOf<NativeCredential>(nameof(NativeCredential.CredentialBlob)).ToInt32());
        Assert.Equal(72, Marshal.OffsetOf<NativeCredential>(nameof(NativeCredential.UserName)).ToInt32());
    }

    [Fact]
    public void WindowsReadOfAnUnknownTargetDoesNotCreateACredential()
    {
        var store = new CalDavCredentialStore();
        Assert.Null(store.Read(Guid.NewGuid()));
    }

    private sealed class FakeNative : ICredentialNative
    {
        public Dictionary<string, (string User, byte[] Blob)> Entries { get; } = new();
        public int Error { get; init; }
        public int Freed { get; private set; }

        public bool Write(ref NativeCredential credential, out int error)
        {
            error = Error;
            if (error != 0) return false;
            Assert.Equal(1u, credential.Type);
            Assert.Equal(2u, credential.Persist);
            var bytes = new byte[(int)credential.CredentialBlobSize];
            if (bytes.Length != 0) Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
            Entries[credential.TargetName!] = (credential.UserName!, bytes);
            return true;
        }

        public bool Read(string target, out IntPtr credential, out int error)
        {
            credential = IntPtr.Zero;
            error = Error;
            if (error != 0) return false;
            if (!Entries.TryGetValue(target, out var entry))
            {
                error = 1168;
                return false;
            }
            var blob = entry.Blob.Length == 0 ? IntPtr.Zero : Marshal.AllocHGlobal(entry.Blob.Length);
            if (entry.Blob.Length != 0) Marshal.Copy(entry.Blob, 0, blob, entry.Blob.Length);
            var native = new NativeCredential
            {
                Type = 1, UserName = entry.User, CredentialBlob = blob, CredentialBlobSize = (uint)entry.Blob.Length
            };
            credential = Marshal.AllocHGlobal(Marshal.SizeOf<NativeCredential>());
            Marshal.StructureToPtr(native, credential, false);
            return true;
        }

        public bool Delete(string target, out int error)
        {
            error = Error;
            if (error != 0) return false;
            if (Entries.Remove(target)) return true;
            error = 1168;
            return false;
        }

        public void Free(IntPtr credential)
        {
            var native = Marshal.PtrToStructure<NativeCredential>(credential);
            if (native.CredentialBlob != IntPtr.Zero) Marshal.FreeHGlobal(native.CredentialBlob);
            Marshal.DestroyStructure<NativeCredential>(credential);
            Marshal.FreeHGlobal(credential);
            Freed++;
        }
    }
}
