using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace ChaTex.Services;

/// <summary>
/// Copia texto al portapapeles reintentando unas cuantas veces,
/// porque Windows lo bloquea por momentos si otra app lo está usando.
/// </summary>
public static class ClipboardService
{
    public static bool TrySetText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;

        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                return true;
            }
            catch (ExternalException)
            {
                Thread.Sleep(60);
            }
        }
        return false;
    }
}