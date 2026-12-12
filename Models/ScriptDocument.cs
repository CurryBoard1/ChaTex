namespace ChaTex.Models;

public sealed class ScriptDocument
{
    public string Title { get; set; } = "nuevo.luau";
    public string? FilePath { get; set; }
    public string Text { get; set; } =
        "-- Escribe tu código Luau aquí\n\nlocal nombre = \"ChaTex\"\nprint(`¡Hola desde {nombre}!`)\n";

    public override string ToString() => Title;
}
