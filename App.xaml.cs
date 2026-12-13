using ChaTex.Services;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace ChaTex;

public partial class App : Application
{
    /// <summary>%AppData%\ChaTex\logs</summary>
    public static string LogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChaTex", "logs");

    /// <summary>Errores inesperados de la propia app (con stack trace completo).</summary>
    public static string CrashLogPath { get; } = Path.Combine(LogDirectory, "errores.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            WriteCrash("AppDomain", args.ExceptionObject as Exception
                                    ?? new Exception(args.ExceptionObject?.ToString()));

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WriteCrash("Task", args.Exception);
            args.SetObserved();
        };

        base.OnStartup(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        string details = WriteCrash("UI", e.Exception);
        bool copied = ClipboardService.TrySetText(details);

        MessageBox.Show(
            $"Ocurrió un error inesperado:\n\n{e.Exception.GetBaseException().Message}\n\n" +
            (copied ? "El detalle completo se copió al portapapeles y se guardó en:\n"
                    : "El detalle completo se guardó en:\n") +
            CrashLogPath,
            "ChaTex", MessageBoxButton.OK, MessageBoxImage.Error);

        e.Handled = true;

        // Si truena antes de que la ventana cargue, no hay nada que mostrar: se cierra.
        if (MainWindow is not { IsLoaded: true })
            Shutdown(1);
    }

    /// <summary>Guarda la excepción en errores.log y devuelve el texto guardado.</summary>
    public static string WriteCrash(string source, Exception exception)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} · {source} =====");
        sb.AppendLine($"ChaTex · .NET {Environment.Version} · {RuntimeInformation.OSDescription}");
        sb.AppendLine(exception.ToString());
        sb.AppendLine();
        string text = sb.ToString();

        try
        {
            Directory.CreateDirectory(LogDirectory);
            File.AppendAllText(CrashLogPath, text);
        }
        catch
        {
            // Si ni siquiera se puede escribir el log, no hay mucho más que hacer.
        }

        return text;
    }
}
