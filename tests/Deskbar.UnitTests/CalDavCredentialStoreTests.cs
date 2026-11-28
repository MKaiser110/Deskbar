using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Deskbar.Platform.Windows;
using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class CalDavCredentialStoreTests
{
    private static readonly Uri Collection = new("https://calendar.example.test/calendars/personal/");

    [Fact]
    public void StoresReadsAndDeletesOnlyTheSelectedAccount()
    {
        var native = new FakeNative();
        var store = new CalDavCredentialStore(native);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        store.Save(first, Collection, new NetworkCredential("alice", "test-\u00e4-\U0001F510"));
        store.Save(second, Collection, new NetworkCredential("bob", ""));
        Assert.Equal("alice", store.Read(first, Collection)!.UserName);
        Assert.Equal("test-\u00e4-\U0001F510", store.Read(first, Collection)!.Password);
        Assert.Equal("", store.Read(second, Collection)!.Password);
        store.Save(first, Collection, new NetworkCredential("alice", new string('x', 1280)));
        Assert.Equal(1280, store.Read(first, Collection)!.Password.Length);
        Assert.True(store.Delete(first, Collection));
        Assert.False(store.Delete(first, Collection));
        Assert.Null(store.Read(first, Collection));
        Assert.Equal("bob", store.Read(second, Collection)!.UserName);
        Assert.Equal(5, native.Freed);
    }

    [Theory]
    [InlineData("https://CALENDAR.EXAMPLE.TEST:443/another/")]
    [InlineData("https://calendar.example.test/")]
    public void SameOriginWithDifferentPathsAndEquivalentAuthorityUsesTheSameCredential(string uri)
    {
        var store = new CalDavCredentialStore(new FakeNative());
        var id = Guid.NewGuid();
        store.Save(id, Collection, new NetworkCredential("alice", "test"));

        Assert.Equal("alice", store.Read(id, new Uri(uri))!.UserName);
    }

    [Theory]
    [InlineData("https://other.example.test/calendars/personal/")]
    [InlineData("https://calendar.example.test:8443/calendars/personal/")]
    [InlineData("https://calendar.example.test.evil.test/calendars/personal/")]
    public void AChangedOriginCannotReadOrDeleteAnotherOriginsCredential(string uri)
    {
        var store = new CalDavCredentialStore(new FakeNative());
        var id = Guid.NewGuid();
        var other = new Uri(uri);
        store.Save(id, Collection, new NetworkCredential("alice", "test"));

        Assert.Null(store.Read(id, other));
        Assert.False(store.Delete(id, other));
        store.Save(id, other, new NetworkCredential("bob", "other"));
        Assert.Equal("alice", store.Read(id, Collection)!.UserName);
        Assert.Equal("bob", store.Read(id, other)!.UserName);
        Assert.True(store.Delete(id, Collection));
        Assert.Equal("bob", store.Read(id, other)!.UserName);
    }

    [Fact]
    public void InternationalizedHostAndItsAsciiFormHaveTheSameOrigin()
    {
        var store = new CalDavCredentialStore(new FakeNative());
        var id = Guid.NewGuid();
        store.Save(id, new Uri("https://b\u00fccher.example/calendar/"), new NetworkCredential("alice", "test"));

        Assert.Equal("alice", store.Read(id, new Uri("https://xn--bcher-kva.example/calendar/"))!.UserName);
    }

    [Fact]
    public void Ipv6AddressesNormalizeButScopeIdentifiersRemainDistinct()
    {
        var store = new CalDavCredentialStore(new FakeNative());
        var id = Guid.NewGuid();
        store.Save(id, new Uri("https://[fe80::a%25Eth0]/calendar/"), new NetworkCredential("alice", "test"));

        Assert.Equal("alice", store.Read(id, new Uri("https://[FE80:0:0:0:0:0:0:A%25Eth0]:443/other/"))!.UserName);
        Assert.Null(store.Read(id, new Uri("https://[fe80::a%25eth0]/calendar/")));
        Assert.Null(store.Read(id, new Uri("https://[fe80::a%25Eth1]/calendar/")));
    }

    [Fact]
    public async Task AccountClientUsesCredentialsAndCollectionFromTheSameOrigin()
    {
        var store = new CalDavCredentialStore(new FakeNative());
        var id = Guid.NewGuid();
        store.Save(id, Collection, new NetworkCredential("alice", "test"));
        store.Save(id, new Uri("https://other.example.test/"), new NetworkCredential("bob", "other"));
        var handler = new RecordingHandler();
        using (var client = CalDavCalendarClient.CreateForAccount(id, Collection, store, credentials =>
        {
            Assert.Equal("alice", credentials.UserName);
            Assert.Equal("test", credentials.Password);
            return handler;
        }))
        {
            var start = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);
            Assert.Empty(await client.QueryAsync(start, start.AddDays(1)));
            Assert.Equal(Collection, handler.RequestUri);
        }
        Assert.True(handler.Disposed);
    }

    [Fact]
    public void AccountClientRejectsMissingCredentialsInsteadOfCreatingAnAnonymousClient()
    {
        var store = new CalDavCredentialStore(new FakeNative());
        var id = Guid.NewGuid();
        store.Save(id, Collection, new NetworkCredential("alice", "test"));
        var factoryCalled = false;
        var other = new Uri("https://other.example.test/");

        Assert.Throws<CalDavCredentialMissingException>(() => CalDavCalendarClient.CreateForAccount(id, other, store, _ =>
        {
            factoryCalled = true;
            return new RecordingHandler();
        }));
        Assert.False(factoryCalled);
    }

    [Fact]
    public void AccountClientPropagatesCredentialStoreErrors()
    {
        var store = new CalDavCredentialStore(new FakeNative { Error = 5 });
        var error = Assert.Throws<Win32Exception>(() => CalDavCalendarClient.CreateForAccount(Guid.NewGuid(), Collection, store));
        Assert.Equal(5, error.NativeErrorCode);
    }

    [Theory]
    [InlineData("http://calendar.example.test/calendar/")]
    [InlineData("https://user:password@calendar.example.test/calendar/")]
    [InlineData("https://calendar.example.test/calendar/?token=secret")]
    [InlineData("https://calendar.example.test/calendar/#fragment")]
    [InlineData("/relative/calendar/")]
    public void RejectsUnsafeCollectionsBeforeAccessingCredentialManager(string uri)
    {
        var store = new CalDavCredentialStore(new FakeNative { Error = 5 });
        var collection = new Uri(uri, UriKind.RelativeOrAbsolute);
        var id = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => store.Save(id, collection, new NetworkCredential("alice", "test")));
        Assert.Throws<ArgumentException>(() => store.Read(id, collection));
        Assert.Throws<ArgumentException>(() => store.Delete(id, collection));
    }

    [Fact]
    public void RejectsInvalidAccountsAndCredentialsBeforeCallingWindows()
    {
        var native = new FakeNative();
        var store = new CalDavCredentialStore(native);
        var id = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => store.Read(Guid.Empty, Collection));
        Assert.Throws<ArgumentException>(() => store.Save(id, Collection, new NetworkCredential("", "password")));
        Assert.Throws<ArgumentException>(() => store.Save(id, Collection, new NetworkCredential("a\0b", "password")));
        Assert.Throws<ArgumentException>(() => store.Save(id, Collection, new NetworkCredential("alice", "password", "DOMAIN")));
        Assert.Throws<ArgumentException>(() => store.Save(id, Collection, new NetworkCredential("alice", new string('x', 1281))));
        Assert.Empty(native.Entries);
    }

    [Fact]
    public void ReportsNativeErrorsInsteadOfTreatingThemAsMissing()
    {
        var native = new FakeNative { Error = 5 };
        var store = new CalDavCredentialStore(native);
        var id = Guid.NewGuid();
        Assert.Equal(5, Assert.Throws<Win32Exception>(() => store.Save(id, Collection, new NetworkCredential("a", "b"))).NativeErrorCode);
        Assert.Equal(5, Assert.Throws<Win32Exception>(() => store.Read(id, Collection)).NativeErrorCode);
        Assert.Equal(5, Assert.Throws<Win32Exception>(() => store.Delete(id, Collection)).NativeErrorCode);
    }

    [Theory]
    [InlineData(new byte[] { 1 })]
    [InlineData(new byte[] { 0x00, 0xD8 })]
    public void RejectsCorruptedPasswordBlobsAndFreesNativeMemory(byte[] blob)
    {
        var native = new FakeNative();
        var store = new CalDavCredentialStore(native);
        var id = Guid.NewGuid();
        store.Save(id, Collection, new NetworkCredential("alice", "test"));
        var entry = Assert.Single(native.Entries);
        native.Entries[entry.Key] = (entry.Value.User, blob);

        Assert.Throws<InvalidDataException>(() => store.Read(id, Collection));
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
        Assert.Null(store.Read(Guid.NewGuid(), Collection));
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }
        public bool Disposed { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.MultiStatus)
            {
                Content = new StringContent("<multistatus xmlns=\"DAV:\" />", Encoding.UTF8, "application/xml")
            });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Disposed = true;
            base.Dispose(disposing);
        }
    }

    internal sealed class FakeNative : ICredentialNative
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
