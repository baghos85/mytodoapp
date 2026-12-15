namespace MyTodoApp.Domain.Common;

/// <summary>
/// A value that an update may or may not give: <see cref="IsSet"/> is <c>false</c> for "not given, keep what is
/// stored" (the <c>default</c>), and <c>true</c> with a <see cref="Value"/> (which may itself be <c>null</c>, "clear")
/// otherwise. Used where a request tells a missing property apart from an explicit <c>null</c> (SPEC 4.6 (13)).
/// </summary>
public readonly record struct Optional<T>
{
    private readonly T _value;

    private Optional(T value)
    {
        _value = value;
        IsSet = true;
    }

    /// <summary>"Not given": keep the stored value. Same as <c>default</c>.</summary>
    public static Optional<T> Missing => default;

    /// <summary><c>true</c> when a value (possibly <c>null</c>) was given.</summary>
    public bool IsSet { get; }

    /// <summary>The given value.</summary>
    /// <exception cref="InvalidOperationException">No value was given (<see cref="IsSet"/> is <c>false</c>).</exception>
    public T Value => IsSet ? _value : throw new InvalidOperationException("No value was given.");

    /// <summary>A given value (possibly <c>null</c>, which clears).</summary>
    public static Optional<T> Of(T value) => new(value);

    /// <summary>The given value, or <paramref name="fallback"/> when none was given.</summary>
    public T GetValueOrDefault(T fallback) => IsSet ? _value : fallback;
}
