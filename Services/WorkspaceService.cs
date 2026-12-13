using System.IO;

namespace ChaTex.Services;

public sealed class WorkspaceService
{
    /// <summary>Prefijo de las copias temporales que se crean al ejecutar un script con cambios sin guardar.</summary>
    public const string RunCopyPrefix = ".chatex-run-";

    public string ScriptsDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                     "ChaTex", "Scripts");

    public WorkspaceService()
    {
        Directory.CreateDirectory(ScriptsDirectory);
    }

    public IEnumerable<string> GetScriptFiles() =>
        Directory.EnumerateFiles(ScriptsDirectory, "*.*", SearchOption.TopDirectoryOnly)
                 .Where(path => path.EndsWith(".luau", StringComparison.OrdinalIgnoreCase)
                             || path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase))
                 .Where(path => !Path.GetFileName(path).StartsWith(RunCopyPrefix, StringComparison.OrdinalIgnoreCase))
                 .OrderBy(Path.GetFileName);
}
