namespace WpfApp1.Models;

public sealed class LogEntry
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;

    public string Level { get; init; } = "Info";

    public string Source { get; init; } = "App";

    public string Title { get; init; } = string.Empty;

    public string Message { get; init; } = string.Empty;

    public string TimestampDisplay => Timestamp.ToLocalTime().ToString("HH:mm:ss");
}
