using System.IO.Pipes;
using System.Text;
using Deskbar.Diagnostics;

namespace Deskbar.Activation;

public sealed class SingleInstance : IDisposable
{
    private const string MutexName = "Deskbar.Desktop.SingleInstance";
    private const string PipeName = "Deskbar.Desktop.Activation";
    private readonly Mutex _mutex;
    private readonly bool _isPrimary;
    private int _disposed;

    public SingleInstance()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        _isPrimary = createdNew;
    }

    public event Action? ActivateRequested;

    public async Task<bool> TryStartAsync(CancellationToken cancellationToken)
    {
        if (_isPrimary)
        {
            return true;
        }

        try
        {
            await using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.Asynchronous);
            await client.ConnectAsync(1000, cancellationToken);
            var message = Encoding.UTF8.GetBytes("activate");
            await client.WriteAsync(message, cancellationToken);
            await client.FlushAsync(cancellationToken);
        }
        catch (TimeoutException)
        {
            throw new IOException("A Deskbar instance exists but did not accept the activation request.");
        }

        return false;
    }

    public void StartActivationListener(CancellationToken cancellationToken)
    {
        if (!_isPrimary)
        {
            throw new InvalidOperationException("Only the primary instance can listen for activation.");
        }

        _ = ListenAsync(cancellationToken);
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await using var server = new NamedPipeServerStream(
                PipeName,
                PipeDirection.In,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await server.WaitForConnectionAsync(cancellationToken);
                using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                readTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                if (await IsActivationMessageAsync(server, readTimeout.Token))
                {
                    ActivateRequested?.Invoke();
                }
                else
                {
                    FileLog.Write("WARN", "Activation pipe received an invalid message.");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (OperationCanceledException)
            {
                FileLog.Write("WARN", "Activation pipe client did not finish its message within five seconds.");
            }
            catch (IOException exception)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    FileLog.Write("WARN", "Activation pipe communication failed.", exception);
                    try
                    {
                        await Task.Delay(250, cancellationToken);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }
                }
            }
        }
    }

    internal static async Task<bool> IsActivationMessageAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[9];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken);
            if (read == 0)
            {
                break;
            }

            length += read;
        }

        return buffer.AsSpan(0, length).SequenceEqual("activate"u8);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_isPrimary)
        {
            _mutex.ReleaseMutex();
        }

        _mutex.Dispose();
    }
}
