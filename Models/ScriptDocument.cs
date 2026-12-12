namespace ChaTex.Models;

public sealed class ScriptDocument
{
    public string Title { get; set; } = "Untitled.luau";
    public string? FilePath { get; set; }
    public string Text { get; set; } = "-- Write Luau here\n\nprint(\"Hello from ChaTex!\")";

    public override string ToString() => Title;
}
