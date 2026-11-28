using System.IO.Pipes;
using System.Text;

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
                var buffer = new byte[32];
                var read = await server.ReadAsync(buffer, cancellationToken);
                if (Encoding.UTF8.GetString(buffer, 0, read) == "activate")
                {
                    ActivateRequested?.Invoke();
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (IOException)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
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
