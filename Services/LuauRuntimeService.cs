using System.IO;
using System.Diagnostics;
using System.Text;

namespace ChaTex.Services;

public sealed record LuauExecutionResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut);

/// <summary>
/// Runs the official standalone Luau CLI as a separate process.
/// This does NOT attach to, inject into, or control the Roblox client.
/// </summary>
public sealed class LuauRuntimeService
{
    public async Task<LuauExecutionResult> ExecuteFileAsync(
        string executablePath,
        string scriptPath,
        int timeoutSeconds = 10,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(executablePath))
            throw new FileNotFoundException("No se encontró el ejecutable de Luau.", executablePath);

        if (!File.Exists(scriptPath))
            throw new FileNotFoundException("No se encontró el archivo de script.", scriptPath);

        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = Path.GetDirectoryName(scriptPath) ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };

        startInfo.ArgumentList.Add(scriptPath);

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        // stdin vacío y cerrado: si algo llegara a leer de la entrada, recibe fin de archivo en vez de esperar.
        process.StandardInput.Close();

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, 120)));

        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* Process may have exited. */ }
            await process.WaitForExitAsync(CancellationToken.None);
            // El aviso de tiempo agotado lo muestra la ventana; aquí solo se devuelve lo que alcanzó a imprimir.
            return new LuauExecutionResult(
                -1,
                await stdoutTask,
                await stderrTask,
                true);
        }

        return new LuauExecutionResult(
            process.ExitCode,
            await stdoutTask,
            await stderrTask,
            false);
    }
}
