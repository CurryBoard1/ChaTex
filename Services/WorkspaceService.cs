using System.IO;

namespace ChaTex.Services;

public sealed class WorkspaceService
{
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
                 .OrderBy(Path.GetFileName);

    public string CreateUntitledPath() =>
        Path.Combine(Path.GetTempPath(), $"ChaTex-{Guid.NewGuid():N}.luau");
}
