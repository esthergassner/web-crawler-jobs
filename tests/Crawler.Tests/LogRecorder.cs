using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Crawler.Tests;

/// <summary>Keeps each log line together with the details that were attached to it, such as the job id.</summary>
public sealed class LogRecorder : ILoggerProvider, ISupportExternalScope, ILogger
{
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

    public ConcurrentQueue<(string Message, string Scope)> Lines { get; } = new();

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => _scopes.Push(state);

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var scopes = new List<string?>();
        _scopes.ForEachScope((scope, list) => list.Add(scope?.ToString()), scopes);
        Lines.Enqueue((formatter(state, exception), string.Join(" | ", scopes)));
    }

    public void Dispose()
    {
    }
}
