using System.IO.Pipes;
using System.Text;
using Deskbar.Activation;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class SingleInstanceMessageTests
{
    [Theory]
    [InlineData("activate", true)]
    [InlineData("", false)]
    [InlineData("activat", false)]
    [InlineData("activatex", false)]
    [InlineData("activatE", false)]
    public async Task ReadsFragmentedMessagesAndRejectsOtherInput(string message, bool expected)
    {
        await using var stream = new FragmentedStream(Encoding.UTF8.GetBytes(message));

        Assert.Equal(expected, await SingleInstance.IsActivationMessageAsync(stream, CancellationToken.None));
    }

    [Fact]
    public async Task ReadsActivationAcrossRealPipeWrites()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var pipeName = $"Deskbar.Test.{Guid.NewGuid():N}";
        await using var server = new NamedPipeServerStream(
            pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var connection = server.WaitForConnectionAsync(timeout.Token);
        Task<bool> read;
        await using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.Asynchronous))
        {
            await client.ConnectAsync(timeout.Token);
            await connection;
            read = SingleInstance.IsActivationMessageAsync(server, timeout.Token);
            await client.WriteAsync("act"u8.ToArray(), timeout.Token);
            await client.WriteAsync("ivate"u8.ToArray(), timeout.Token);
            await client.FlushAsync(timeout.Token);
        }

        Assert.True(await read);
    }

    [Fact]
    public async Task WaitingForMessageCanBeCancelled()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var pipeName = $"Deskbar.Test.{Guid.NewGuid():N}";
        await using var server = new NamedPipeServerStream(
            pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var connection = server.WaitForConnectionAsync(timeout.Token);
        await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.Asynchronous);
        await client.ConnectAsync(timeout.Token);
        await connection;
        using var cancellation = new CancellationTokenSource();
        var read = SingleInstance.IsActivationMessageAsync(server, cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
    }

    private sealed class FragmentedStream(byte[] content) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 1)], cancellationToken);
    }
}
