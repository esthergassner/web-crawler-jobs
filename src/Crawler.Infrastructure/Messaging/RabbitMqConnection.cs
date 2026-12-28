using RabbitMQ.Client;

namespace Crawler.Infrastructure.Messaging;

/// <summary>Keeps one connection open for the whole process and replaces it if it is lost.</summary>
public sealed class RabbitMqConnection(string address) : IAsyncDisposable
{
    private readonly ConnectionFactory _factory = new()
    {
        Uri = new Uri(address),
        RequestedConnectionTimeout = TimeSpan.FromSeconds(5),

        // How long to wait for RabbitMQ's answers, such as when closing a channel. The default is 20 seconds.
        ContinuationTimeout = TimeSpan.FromSeconds(3),

        // GetAsync replaces a lost connection, so the library shouldn't do it as well.
        AutomaticRecoveryEnabled = false,
    };

    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;

    public async Task<IConnection> GetAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is { IsOpen: true })
            {
                return _connection;
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
                _connection = null;
            }

            _connection = await _factory.CreateConnectionAsync(cancellationToken);
            return _connection;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _lock.Dispose();
    }
}
