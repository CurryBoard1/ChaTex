using System.Windows.Media;

namespace ChaTex.Models;

public enum LogKind
{
    Info,
    Success,
    Warning,
    Error,
    Output,
    Muted
}

/// <summary>Una línea de la consola de salida.</summary>
public sealed class LogEntry
{
    public required string Time { get; init; }
    public required string Message { get; init; }
    public required Brush Brush { get; init; }
    public required LogKind Kind { get; init; }

    public override string ToString() => $"[{Time}] {Message}";
}