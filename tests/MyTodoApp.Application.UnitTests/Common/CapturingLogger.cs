using Microsoft.Extensions.Logging;

namespace MyTodoApp.Application.UnitTests.Common;

/// <summary>Hand-written <see cref="ILogger{TCategoryName}"/> that records entries so tests can assert on them.</summary>
public sealed class CapturingLogger<T> : ILogger<T>
{
    public List<Entry> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var properties = (state as IEnumerable<KeyValuePair<string, object?>>)?.ToList() ?? [];
        Entries.Add(new Entry(logLevel, formatter(state, exception), properties));
    }

    public sealed record Entry(LogLevel Level, string Message, IReadOnlyList<KeyValuePair<string, object?>> Properties)
    {
        public object? Property(string name) => Properties.FirstOrDefault(p => p.Key == name).Value;
    }
}
