namespace Secretary.Core;

/// <summary>Abstracts "now" so note-writing is deterministically testable.</summary>
public interface IClock
{
    DateTimeOffset Now { get; }
}

public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();
    public DateTimeOffset Now => DateTimeOffset.Now;
}

/// <summary>Test double: a clock frozen at, or advanced from, a fixed instant.</summary>
public sealed class FixedClock : IClock
{
    public FixedClock(DateTimeOffset now) => Now = now;
    public DateTimeOffset Now { get; set; }
    public void Advance(TimeSpan by) => Now = Now.Add(by);
}
