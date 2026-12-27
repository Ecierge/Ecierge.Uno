namespace Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.Logging;

/// <summary>
/// Keeps what is logged.
/// </summary>
internal sealed class RecordingLogger : ILogger
{
    /// <summary>
    /// Gets the logged messages, in order, without their exceptions.
    /// </summary>
    public List<string> Messages { get; } = new();

    /// <inheritdoc/>
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    /// <inheritdoc/>
    public bool IsEnabled(LogLevel logLevel) => true;

    /// <inheritdoc/>
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
     => Messages.Add(formatter(state, exception));
}
