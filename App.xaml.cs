using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace ChaTex;

public partial class App : Application
{
    /// <summary>Carpeta de datos de la app: %AppData%\ChaTex</summary>
    public static string DataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChaTex");

    /// <summary>Carpeta donde se guarda salida.log.</summary>
    public static string LogDirectory { get; } = Path.Combine(DataDirectory, "logs");

    /// <summary>Archivo donde van los errores inesperados de la propia app.</summary>
    public static string CrashLogPath { get; } = Path.Combine(DataDirectory, "errores.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        base.OnStartup(e);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            File.AppendAllText(CrashLogPath,
                $"{Environment.NewLine}===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} =====" +
                $"{Environment.NewLine}{e.Exception}{Environment.NewLine}");
        }
        catch
        {
            // Si ni así se puede escribir, no hay mucho más que hacer.
        }

        MessageBox.Show(
            $"ChaTex encontró un error inesperado:{Environment.NewLine}{Environment.NewLine}{e.Exception.Message}" +
            $"{Environment.NewLine}{Environment.NewLine}Detalle en: {CrashLogPath}",
            "ChaTex", MessageBoxButton.OK, MessageBoxImage.Error);

        e.Handled = true;
    }
}