using ChaTex.Models;
using ChaTex.Services;
using ChaTex.Syntax;
using ICSharpCode.AvalonEdit;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ChaTex;

public partial class MainWindow : Window
{
    private sealed class OpenScriptTab
    {
        public required ScriptDocument Document { get; init; }
        public required TextEditor Editor { get; init; }
        public required TabItem Tab { get; init; }
        public required TextBlock TitleText { get; init; }
        public required TextBlock DirtyMark { get; init; }
        public bool IsDirty { get; set; }
    }

    private const int ExecutionTimeoutSeconds = 10;

    private readonly ObservableCollection<ScriptDocument> _workspaceScripts = new();
    private readonly ObservableCollection<LogEntry> _log = new();
    private readonly List<OpenScriptTab> _openTabs = new();
    private readonly WorkspaceService _workspace = new();
    private readonly LuauRuntimeService _runtime = new();
    private readonly string _settingsDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChaTex");

    /// <summary>Copia en disco de todo lo que aparece en SALIDA: %AppData%\ChaTex\logs\salida.log</summary>
    private readonly string _logFilePath = Path.Combine(App.LogDirectory, "salida.log");
    private const long MaxLogFileBytes = 2 * 1024 * 1024;

    private readonly DispatcherTimer _bridgeTimer;

    private RobloxBridge? _bridge;
    private string _runtimePath = "";
    private bool _isRunning;
    private int _newScriptCounter;

    public MainWindow()
    {
        InitializeComponent();
        WorkspaceList.ItemsSource = _workspaceScripts;
        OutputList.ItemsSource = _log;

        _bridgeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _bridgeTimer.Tick += (_, _) => UpdateBridgeUi();

        InitLogFile();
        LoadRuntimePath();
        RefreshWorkspace();
        UpdateEmptyState();
        UpdateBridgeUi();

        AddLog("ChaTex listo.", LogKind.Success);
        AddLog("Los scripts se ejecutan con el Luau CLI oficial, en un proceso aparte.", LogKind.Muted);
        AddLog(RuntimeIsReady ? $"Runtime: {_runtimePath}" : "Sin luau.exe configurado: elígelo con el botón Runtime.",
               RuntimeIsReady ? LogKind.Muted : LogKind.Warning);
        AddLog("Tip: selecciona líneas y usa Ctrl+C, o clic derecho para más opciones de copiado.", LogKind.Muted);
    }

    // ───────────────────────── Ventana ─────────────────────────

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Barra de título oscura del mismo color que el encabezado (Windows 10/11).
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int dark = 1;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));      // DWMWA_USE_IMMERSIVE_DARK_MODE
            int caption = 0x00211815;                                     // #151821 en formato 0x00BBGGRR
            DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));   // DWMWA_CAPTION_COLOR (Windows 11)
            int text = 0x00F0E9E6;                                        // #E6E9F0
            DwmSetWindowAttribute(hwnd, 36, ref text, sizeof(int));      // DWMWA_TEXT_COLOR (Windows 11)
        }
        catch
        {
            // Versiones de Windows sin soporte: se queda la barra por defecto.
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        foreach (var tab in _openTabs.Where(t => t.IsDirty).ToList())
        {
            EditorTabs.SelectedItem = tab.Tab;
            if (!CloseTab(tab))
            {
                e.Cancel = true;
                return;
            }
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _bridgeTimer.Stop();
        _bridge?.Dispose();
        _bridge = null;
        base.OnClosed(e);
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        ModifierKeys mods = Keyboard.Modifiers;

        if (e.Key == Key.F5 && mods == ModifierKeys.None)
        {
            e.Handled = true;
            await RunActiveAsync();
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.S)
        {
            e.Handled = true;
            SaveActive(saveAs: false);
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
        {
            e.Handled = true;
            SaveActive(saveAs: true);
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.N)
        {
            e.Handled = true;
            NewScript();
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.O)
        {
            e.Handled = true;
            OpenScriptWithDialog();
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.W)
        {
            e.Handled = true;
            if (ActiveTab is { } tab) CloseTab(tab);
        }
    }

    // ───────────────────────── Utilidades de UI ─────────────────────────

    private OpenScriptTab? ActiveTab =>
        EditorTabs.SelectedItem is TabItem selected
            ? _openTabs.FirstOrDefault(tab => ReferenceEquals(tab.Tab, selected))
            : null;

    private Brush Res(string key) => (Brush)FindResource(key);

    private void SetStatus(string message) => StatusText.Text = message;

    private void AddLog(string message, LogKind kind = LogKind.Info)
    {
        Brush brush = kind switch
        {
            LogKind.Success => Res("SuccessBrush"),
            LogKind.Warning => Res("WarningBrush"),
            LogKind.Error => Res("ErrorBrush"),
            LogKind.Muted => Res("MutedBrush"),
            LogKind.Output => Res("TextBrush"),
            _ => Res("SoftTextBrush")
        };

        string time = DateTime.Now.ToString("HH:mm:ss");
        string[] lines = message.Replace("\r\n", "\n").Split('\n');
        foreach (string line in lines)
            _log.Add(new LogEntry { Time = time, Message = line, Brush = brush, Kind = kind });

        while (_log.Count > 2000)
            _log.RemoveAt(0);

        if (_log.Count > 0)
            OutputList.ScrollIntoView(_log[^1]);

        string tag = kind switch
        {
            LogKind.Error => "ERROR ",
            LogKind.Warning => "AVISO ",
            _ => ""
        };
        AppendToLogFile(string.Concat(lines.Select(line => $"[{time}] {tag}{line}{Environment.NewLine}")));
    }

    // ───────────────────────── Log en archivo ─────────────────────────

    private void InitLogFile()
    {
        try
        {
            Directory.CreateDirectory(App.LogDirectory);

            // Rotación simple: si crece mucho, se guarda como salida.old.log y se empieza de nuevo.
            var info = new FileInfo(_logFilePath);
            if (info.Exists && info.Length > MaxLogFileBytes)
                File.Move(_logFilePath, Path.Combine(App.LogDirectory, "salida.old.log"), overwrite: true);

            AppendToLogFile($"{Environment.NewLine}===== ChaTex iniciado {DateTime.Now:yyyy-MM-dd HH:mm:ss} =====" +
                            $"{Environment.NewLine}.NET {Environment.Version} · {RuntimeInformation.OSDescription}" +
                            Environment.NewLine);
        }
        catch
        {
            // Sin log en disco la app sigue funcionando igual.
        }
    }

    private void AppendToLogFile(string text)
    {
        try { File.AppendAllText(_logFilePath, text); }
        catch { /* El log en disco es opcional. */ }
    }

    /// <summary>Escribe detalles largos (stack traces) solo en salida.log, sin llenar el panel.</summary>
    private void LogDetail(string text) =>
        AppendToLogFile(text.TrimEnd() + Environment.NewLine);

    // ───────────────────────── Copiar salida ─────────────────────────

    private List<LogEntry> SelectedLogEntries()
    {
        var selected = new HashSet<LogEntry>(OutputList.SelectedItems.Cast<LogEntry>());
        // En el orden en que aparecen, no en el orden en que se hizo clic.
        return _log.Where(selected.Contains).ToList();
    }

    private void CopyEntries(IReadOnlyCollection<LogEntry> entries, string description)
    {
        if (entries.Count == 0)
        {
            SetStatus("No hay nada que copiar");
            return;
        }

        string text = string.Join(Environment.NewLine, entries.Select(entry => entry.ToString()));
        SetStatus(ClipboardService.TrySetText(text)
            ? $"Copiado al portapapeles: {entries.Count} línea(s) {description}"
            : "No se pudo copiar: el portapapeles está ocupado, intenta de nuevo");
    }

    /// <summary>Botón Copiar: la selección si hay, si no, toda la salida.</summary>
    private void CopyOutput_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedLogEntries();
        if (selected.Count > 0) CopyEntries(selected, "seleccionadas");
        else CopyEntries(_log.ToList(), "(toda la salida)");
    }

    private void CopyOutputSelection_Executed(object sender, ExecutedRoutedEventArgs e) =>
        CopyEntries(SelectedLogEntries(), "seleccionadas");

    private void CopySelectedOutput_Click(object sender, RoutedEventArgs e) =>
        CopyEntries(SelectedLogEntries(), "seleccionadas");

    private void CopyAllOutput_Click(object sender, RoutedEventArgs e) =>
        CopyEntries(_log.ToList(), "(toda la salida)");

    private void CopyErrorOutput_Click(object sender, RoutedEventArgs e) =>
        CopyEntries(_log.Where(entry => entry.Kind is LogKind.Error or LogKind.Warning).ToList(), "de errores");

    private void SelectAllOutput_Click(object sender, RoutedEventArgs e)
    {
        OutputList.SelectAll();
        OutputList.Focus();
    }

    private void SaveOutput_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Guardar salida",
            Filter = "Texto (*.txt)|*.txt|Log (*.log)|*.log",
            DefaultExt = ".txt",
            FileName = $"chatex-salida-{DateTime.Now:yyyyMMdd-HHmmss}.txt"
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            File.WriteAllLines(dialog.FileName, _log.Select(entry => entry.ToString()));
            SetStatus($"Salida guardada: {Path.GetFileName(dialog.FileName)}");
        }
        catch (Exception ex)
        {
            AddLog($"No se pudo guardar la salida: {ex.Message}", LogKind.Error);
        }
    }

    private void OpenLogFile_Click(object sender, RoutedEventArgs e) => OpenInDefaultApp(_logFilePath);

    private void OpenCrashLog_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(App.CrashLogPath))
        {
            SetStatus("No hay errores inesperados registrados (errores.log no existe)");
            return;
        }
        OpenInDefaultApp(App.CrashLogPath);
    }

    private void OpenInDefaultApp(string path)
    {
        try
        {
            if (!File.Exists(path)) File.WriteAllText(path, "");
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AddLog($"No se pudo abrir {Path.GetFileName(path)}: {ex.Message}", LogKind.Error);
        }
    }

    private void UpdateEmptyState()
    {
        bool hasTabs = _openTabs.Count > 0;
        EmptyState.Visibility = hasTabs ? Visibility.Collapsed : Visibility.Visible;
        EditorTabs.Visibility = hasTabs ? Visibility.Visible : Visibility.Collapsed;
        if (!hasTabs) CaretText.Text = "";
    }

    private void UpdateCaretText(OpenScriptTab? tab)
    {
        if (tab is null || !ReferenceEquals(tab, ActiveTab))
        {
            if (tab is null) CaretText.Text = "";
            return;
        }
        var caret = tab.Editor.TextArea.Caret;
        CaretText.Text = $"Ln {caret.Line}, Col {caret.Column}";
    }

    // ───────────────────────── Puente Roblox ─────────────────────────

    private void BridgeToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_bridge is not null) StopBridge();
        else StartBridge();
    }

    private void StartBridge()
    {
        var bridge = new RobloxBridge();
        bridge.LogReceived += message => Dispatcher.Invoke(() => AddLog(message, LogKind.Output));

        try
        {
            bridge.Start();
        }
        catch (Exception ex)
        {
            bridge.Dispose();
            AddLog($"No se pudo abrir el puerto {RobloxBridge.DefaultPort}: {ex.Message}", LogKind.Error);
            AddLog("¿Otra instancia de ChaTex ya está corriendo?", LogKind.Muted);
            SetStatus("Puente no disponible");
            return;
        }

        _bridge = bridge;
        _bridgeTimer.Start();
        AddLog($"Puente Roblox escuchando en http://localhost:{bridge.Port}/", LogKind.Success);
        AddLog("Pegá el loader en la consola del executor: con el puente activo, F5 ejecuta dentro de Roblox.", LogKind.Muted);
        SetStatus("Puente Roblox activo");
        UpdateBridgeUi();
    }

    private void StopBridge()
    {
        _bridgeTimer.Stop();
        _bridge?.Dispose();
        _bridge = null;
        AddLog("Puente Roblox desactivado.", LogKind.Muted);
        SetStatus("Puente Roblox desactivado");
        UpdateBridgeUi();
    }

    private void UpdateBridgeUi()
    {
        if (_bridge is null)
        {
            BridgeDot.Fill = Res("SubtleBrush");
            BridgeText.Text = "Roblox";
            if (!_isRunning) RunButtonText.Text = "Ejecutar";
            return;
        }

        bool connected = DateTime.UtcNow - _bridge.LastPollUtc < TimeSpan.FromSeconds(5);
        BridgeDot.Fill = Res(connected ? "SuccessBrush" : "WarningBrush");
        BridgeText.Text = connected ? "Roblox: conectado" : "Roblox: esperando";
        if (!_isRunning) RunButtonText.Text = "Enviar a Roblox";
    }

    // ───────────────────────── Runtime de Luau ─────────────────────────

    private void LoadRuntimePath()
    {
        Directory.CreateDirectory(_settingsDirectory);
        string pathFile = Path.Combine(_settingsDirectory, "runtime-path.txt");
        if (File.Exists(pathFile))
            _runtimePath = File.ReadAllText(pathFile).Trim();

        if (string.IsNullOrWhiteSpace(_runtimePath) || !File.Exists(_runtimePath))
        {
            string? detected = FindDefaultRuntime();
            _runtimePath = detected ?? "";
            if (detected is not null) SaveRuntimePath();
        }

        UpdateRuntimeUi();
    }

    private static string? FindDefaultRuntime()
    {
        string[] candidates =
        {
            // Ubicación estable que no se borra con dotnet clean ni al volver a publicar.
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChaTex", "runtime", "luau.exe"),
            Path.Combine(AppContext.BaseDirectory, "luau.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Luau", "luau.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents", "Luau", "luau.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private void SaveRuntimePath()
    {
        Directory.CreateDirectory(_settingsDirectory);
        File.WriteAllText(Path.Combine(_settingsDirectory, "runtime-path.txt"), _runtimePath);
    }

    private bool RuntimeIsReady => !string.IsNullOrWhiteSpace(_runtimePath) && File.Exists(_runtimePath);

    private void UpdateRuntimeUi()
    {
        bool ok = RuntimeIsReady;
        RuntimeDot.Fill = Res(ok ? "SuccessBrush" : "WarningBrush");
        RuntimeStateText.Text = ok ? "Luau listo" : "Luau no configurado";
        RuntimePill.ToolTip = ok ? _runtimePath : "Elige luau.exe con el botón Runtime";
        RuntimePathText.Text = ok ? _runtimePath : "Sin luau.exe: elígelo con el botón Runtime";
    }

    private void SelectRuntime_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Elige el ejecutable de Luau (luau.exe)",
            Filter = "Luau (luau.exe)|luau.exe|Ejecutables (*.exe)|*.exe"
        };
        if (dialog.ShowDialog(this) != true) return;

        _runtimePath = dialog.FileName;
        SaveRuntimePath();
        UpdateRuntimeUi();
        SetStatus("Runtime configurado");
        AddLog($"Runtime: {_runtimePath}", LogKind.Success);
    }

    // ───────────────────────── Pestañas ─────────────────────────

    private void CreateTab(ScriptDocument document)
    {
        var existing = _openTabs.FirstOrDefault(t =>
            document.FilePath is not null &&
            string.Equals(t.Document.FilePath, document.FilePath, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            EditorTabs.SelectedItem = existing.Tab;
            return;
        }

        var editor = new TextEditor
        {
            Text = document.Text,
            ShowLineNumbers = true,
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Code, Consolas"),
            FontSize = 14,
            Background = Res("EditorBrush"),
            Foreground = Res("TextBrush"),
            LineNumbersForeground = Res("SubtleBrush"),
            Padding = new Thickness(4, 8, 4, 8),
            WordWrap = false,
            SyntaxHighlighting = LuauSyntax.Definition,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        editor.Options.HighlightCurrentLine = true;
        editor.Options.ConvertTabsToSpaces = true;
        editor.Options.IndentationSize = 4;
        editor.Options.EnableHyperlinks = false;
        editor.Options.EnableEmailHyperlinks = false;
        editor.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
        editor.TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent, 0);
        editor.TextArea.SelectionBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x7C, 0x9C, 0xF5));
        editor.TextArea.SelectionBorder = null;
        editor.TextArea.SelectionForeground = null;
        editor.TextArea.Caret.CaretBrush = Res("AccentBrush");

        var titleText = new TextBlock
        {
            Text = document.Title,
            VerticalAlignment = VerticalAlignment.Center
        };
        var dirtyMark = new TextBlock
        {
            Text = "●",
            FontSize = 9,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Res("AccentBrush"),
            Visibility = Visibility.Collapsed,
            ToolTip = "Cambios sin guardar"
        };
        var closeButton = new Button
        {
            Style = (Style)FindResource("TabCloseButton"),
            Content = "\uE711",
            ToolTip = "Cerrar (Ctrl+W)",
            Margin = new Thickness(8, 0, 0, 0)
        };

        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(titleText);
        header.Children.Add(dirtyMark);
        header.Children.Add(closeButton);

        var tab = new TabItem { Header = header, Content = editor, Tag = document };
        var openTab = new OpenScriptTab
        {
            Document = document,
            Editor = editor,
            Tab = tab,
            TitleText = titleText,
            DirtyMark = dirtyMark
        };

        closeButton.Click += (_, _) => CloseTab(openTab);
        editor.TextChanged += (_, _) => SetDirty(openTab, true);
        editor.TextArea.Caret.PositionChanged += (_, _) => UpdateCaretText(openTab);
        editor.Loaded += (_, _) => editor.TextArea.Focus();

        _openTabs.Add(openTab);
        EditorTabs.Items.Add(tab);
        EditorTabs.SelectedItem = tab;
        UpdateEmptyState();
        UpdateCaretText(openTab);
    }

    private static void SetDirty(OpenScriptTab tab, bool dirty)
    {
        if (tab.IsDirty == dirty) return;
        tab.IsDirty = dirty;
        tab.DirtyMark.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool CloseTab(OpenScriptTab tab)
    {
        if (tab.IsDirty)
        {
            EditorTabs.SelectedItem = tab.Tab;
            var answer = MessageBox.Show(this,
                $"¿Quieres guardar los cambios de {tab.Document.Title}?",
                "ChaTex", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

            if (answer == MessageBoxResult.Cancel) return false;
            if (answer == MessageBoxResult.Yes && !SaveTab(tab, saveAs: false)) return false;
        }

        _openTabs.Remove(tab);
        EditorTabs.Items.Remove(tab.Tab);
        UpdateEmptyState();
        return true;
    }

    private void EditorTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != EditorTabs) return;

        var active = ActiveTab;
        SetStatus(active is null ? "Listo" : $"Editando {active.Document.Title}");
        UpdateCaretText(active);
    }

    // ───────────────────────── Archivos ─────────────────────────

    private void NewScript_Click(object sender, RoutedEventArgs e) => NewScript();

    private void NewScript()
    {
        _newScriptCounter++;
        var document = new ScriptDocument
        {
            Title = _newScriptCounter == 1 ? "nuevo.luau" : $"nuevo-{_newScriptCounter}.luau"
        };
        CreateTab(document);
        SetStatus("Script nuevo");
    }

    private void OpenScript_Click(object sender, RoutedEventArgs e) => OpenScriptWithDialog();

    private void OpenScriptWithDialog()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Abrir script",
            Filter = "Scripts Luau (*.luau;*.lua)|*.luau;*.lua|Todos los archivos (*.*)|*.*",
            InitialDirectory = _workspace.ScriptsDirectory
        };

        if (dialog.ShowDialog(this) != true) return;
        OpenPath(dialog.FileName);
    }

    private void OpenPath(string path)
    {
        try
        {
            var document = new ScriptDocument
            {
                FilePath = path,
                Title = Path.GetFileName(path),
                Text = File.ReadAllText(path)
            };
            CreateTab(document);
            SetStatus($"Abierto: {document.Title}");
        }
        catch (Exception ex)
        {
            AddLog($"No se pudo abrir el archivo: {ex.Message}", LogKind.Error);
            MessageBox.Show(this, ex.Message, "Error al abrir", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenScriptsFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _workspace.ScriptsDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AddLog($"No se pudo abrir la carpeta: {ex.Message}", LogKind.Error);
        }
    }

    private void RefreshWorkspace_Click(object sender, RoutedEventArgs e) => RefreshWorkspace();

    private void RefreshWorkspace()
    {
        _workspaceScripts.Clear();
        foreach (string path in _workspace.GetScriptFiles())
        {
            _workspaceScripts.Add(new ScriptDocument
            {
                FilePath = path,
                Title = Path.GetFileName(path)
            });
        }

        WorkspaceEmptyText.Visibility = _workspaceScripts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void WorkspaceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WorkspaceList.SelectedItem is ScriptDocument document && document.FilePath is not null)
        {
            OpenPath(document.FilePath);
            // Se limpia la selección para que se pueda volver a abrir el mismo archivo con otro clic.
            WorkspaceList.SelectedItem = null;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e) => SaveActive(saveAs: false);
    private void SaveAs_Click(object sender, RoutedEventArgs e) => SaveActive(saveAs: true);

    private bool SaveActive(bool saveAs)
    {
        var active = ActiveTab;
        if (active is null)
        {
            AddLog("No hay ningún script abierto.", LogKind.Warning);
            return false;
        }
        return SaveTab(active, saveAs);
    }

    private bool SaveTab(OpenScriptTab tab, bool saveAs)
    {
        string? path = tab.Document.FilePath;
        if (saveAs || string.IsNullOrWhiteSpace(path))
        {
            var dialog = new SaveFileDialog
            {
                Title = "Guardar script",
                Filter = "Script Luau (*.luau)|*.luau|Script Lua (*.lua)|*.lua",
                DefaultExt = ".luau",
                FileName = tab.Document.Title,
                InitialDirectory = _workspace.ScriptsDirectory
            };
            if (dialog.ShowDialog(this) != true) return false;
            path = dialog.FileName;
        }

        try
        {
            File.WriteAllText(path, tab.Editor.Text);
            tab.Document.FilePath = path;
            tab.Document.Title = Path.GetFileName(path);
            tab.TitleText.Text = tab.Document.Title;
            SetDirty(tab, false);
            RefreshWorkspace();
            AddLog($"Guardado: {path}", LogKind.Success);
            SetStatus($"Guardado: {tab.Document.Title}");
            return true;
        }
        catch (Exception ex)
        {
            AddLog($"No se pudo guardar: {ex.Message}", LogKind.Error);
            MessageBox.Show(this, ex.Message, "Error al guardar", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTab is not { } tab) return;
        if (tab.Editor.Document.TextLength == 0) return; // Ya está vacío: no hay nada que marcar como cambiado.
        // Document.Remove conserva el historial, así que Ctrl+Z lo recupera.
        tab.Editor.Document.Remove(0, tab.Editor.Document.TextLength);
        tab.Editor.TextArea.Focus();
    }

    private void ClearOutput_Click(object sender, RoutedEventArgs e) => _log.Clear();

    // ───────────────────────── Ejecución ─────────────────────────

    private async void Execute_Click(object sender, RoutedEventArgs e) => await RunActiveAsync();

    private async Task RunActiveAsync()
    {
        if (_isRunning) return;

        var active = ActiveTab;
        if (active is null)
        {
            AddLog("Abre o crea un script primero.", LogKind.Warning);
            return;
        }

        // Puente activo: el script va al cliente de Roblox, no a luau.exe.
        if (_bridge is { } bridge)
        {
            bridge.Push(active.Editor.Text);
            AddLog($"▶ {active.Document.Title} → Roblox", LogKind.Info);
            SetStatus("Enviado a Roblox");
            return;
        }

        if (!RuntimeIsReady)
        {
            AddLog("No hay luau.exe configurado. Elígelo con el botón Runtime.", LogKind.Error);
            UpdateRuntimeUi();
            return;
        }

        string? tempPath = null;
        _isRunning = true;
        RunButton.IsEnabled = false;
        RunButtonText.Text = "Ejecutando…";
        var stopwatch = Stopwatch.StartNew();

        try
        {
            string scriptPath;
            string? savedPath = active.Document.FilePath;

            if (savedPath is not null && !active.IsDirty && File.Exists(savedPath))
            {
                // Guardado y sin cambios: se ejecuta el archivo real, así require("./modulo") resuelve normal.
                scriptPath = savedPath;
            }
            else
            {
                tempPath = await WriteRunCopyAsync(active.Editor.Text, savedPath);
                scriptPath = tempPath;

                if (savedPath is null && active.Editor.Text.Contains("require"))
                    AddLog("Este script no está guardado: require(\"./...\") no encontrará tus módulos hasta que lo guardes " +
                           "en la misma carpeta que ellos.", LogKind.Warning);
            }

            SetStatus($"Ejecutando {active.Document.Title}…");
            AddLog($"▶ {active.Document.Title}", LogKind.Info);

            var result = await _runtime.ExecuteFileAsync(_runtimePath, scriptPath, ExecutionTimeoutSeconds);
            stopwatch.Stop();

            if (!string.IsNullOrWhiteSpace(result.StandardOutput))
                AddLog(HideTempPath(result.StandardOutput.TrimEnd(), scriptPath, active.Document.Title), LogKind.Output);

            if (!string.IsNullOrWhiteSpace(result.StandardError))
                AddLog(HideTempPath(result.StandardError.TrimEnd(), scriptPath, active.Document.Title), LogKind.Error);

            string elapsed = $"{stopwatch.Elapsed.TotalSeconds:0.00} s";
            if (result.TimedOut)
            {
                AddLog($"Detenido: superó el límite de {ExecutionTimeoutSeconds} s.", LogKind.Warning);
                AddLog("Lo último que imprimió el script antes del corte puede no aparecer: luau.exe guarda la salida " +
                       "en búfer y se pierde al detenerlo a la fuerza.", LogKind.Muted);
                SetStatus("Tiempo agotado");
            }
            else if (result.ExitCode == 0)
            {
                AddLog($"✓ Terminado en {elapsed}", LogKind.Success);
                SetStatus($"Ejecutado en {elapsed}");
            }
            else
            {
                AddLog($"✗ Falló con código {FormatExitCode(result.ExitCode)} ({elapsed})", LogKind.Error);

                if (DescribeExitCode(result.ExitCode) is { } hint)
                    AddLog(hint, LogKind.Warning);
                else if (string.IsNullOrWhiteSpace(result.StandardOutput) &&
                         string.IsNullOrWhiteSpace(result.StandardError))
                    AddLog("luau.exe terminó con error sin escribir nada en la salida.", LogKind.Warning);

                SetStatus("Error al ejecutar");
            }
        }
        catch (Win32Exception ex)
        {
            // Falla al *iniciar* luau.exe (bloqueado por Windows, no existe, etc.).
            AddLog($"No se pudo iniciar luau.exe: {ex.Message} (código Win32 {ex.NativeErrorCode})", LogKind.Error);
            if (DescribeStartFailure(ex.NativeErrorCode) is { } hint)
                AddLog(hint, LogKind.Warning);
            AddLog($"Runtime: {_runtimePath}", LogKind.Muted);
            LogDetail(ex.ToString());
            SetStatus("No se pudo iniciar luau.exe");
        }
        catch (Exception ex)
        {
            AddLog($"Error al ejecutar ({ex.GetType().Name}): {ex.Message}", LogKind.Error);
            LogDetail(ex.ToString());
            SetStatus("Error del runtime");
        }
        finally
        {
            _isRunning = false;
            RunButton.IsEnabled = true;
            RunButtonText.Text = _bridge is null ? "Ejecutar" : "Enviar a Roblox";
            try { if (tempPath is not null && File.Exists(tempPath)) File.Delete(tempPath); } catch { /* limpieza opcional */ }
        }
    }

    /// <summary>
    /// Escribe el texto del editor en un archivo temporal para ejecutarlo.
    /// Si el script tiene carpeta, la copia va ahí mismo (oculta) para que require y .luaurc
    /// se resuelvan igual que con el archivo real; si no se puede, va a %TEMP%.
    /// </summary>
    private async Task<string> WriteRunCopyAsync(string text, string? savedPath)
    {
        string fileName = $"{WorkspaceService.RunCopyPrefix}{Guid.NewGuid():N}.luau";

        if (Path.GetDirectoryName(savedPath ?? "") is { Length: > 0 } scriptDirectory)
        {
            string besideOriginal = Path.Combine(scriptDirectory, fileName);
            try
            {
                await File.WriteAllTextAsync(besideOriginal, text);
                try { File.SetAttributes(besideOriginal, File.GetAttributes(besideOriginal) | FileAttributes.Hidden); }
                catch { /* Que no quede oculto no es grave. */ }
                return besideOriginal;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AddLog($"No se pudo crear la copia junto al script ({ex.Message}); se usa %TEMP% y require(\"./...\") puede fallar.",
                       LogKind.Warning);
            }
        }

        string inTemp = Path.Combine(Path.GetTempPath(), fileName);
        await File.WriteAllTextAsync(inTemp, text);
        return inTemp;
    }

    // ───────────────────────── Diagnóstico ─────────────────────────

    /// <summary>
    /// Cambia la ruta del archivo temporal por el nombre de la pestaña.
    /// Luau escribe la ruta con "/" (C:/Users/...), así que se reemplazan ambas formas.
    /// </summary>
    private static string HideTempPath(string text, string tempPath, string title) =>
        text.Replace(tempPath, title, StringComparison.OrdinalIgnoreCase)
            .Replace(tempPath.Replace('\\', '/'), title, StringComparison.OrdinalIgnoreCase);

    /// <summary>Códigos negativos son NTSTATUS de Windows: se muestran también en hexadecimal.</summary>
    private static string FormatExitCode(int exitCode) =>
        exitCode < 0 ? $"{exitCode} (0x{unchecked((uint)exitCode):X8})" : exitCode.ToString();

    /// <summary>Explica en español los códigos de salida típicos cuando luau.exe muere antes de correr el script.</summary>
    private static string? DescribeExitCode(int exitCode) => unchecked((uint)exitCode) switch
    {
        0xC0000135 =>
            "Falta una DLL que luau.exe necesita (MSVCP140.dll / VCRUNTIME140.dll). " +
            "Instala \"Microsoft Visual C++ Redistributable 2015-2022 (x64)\" y vuelve a intentar.",
        0xC000007B =>
            "Hay una DLL de 32 bits o dañada en lugar de la de 64 bits. " +
            "Reinstala \"Microsoft Visual C++ Redistributable 2015-2022 (x64)\".",
        0xC0000005 => "luau.exe se cerró por una violación de acceso.",
        0xC00000FD => "Desbordamiento de pila: probablemente hay una recursión infinita en el script.",
        0xC0000409 => "luau.exe se cerró de golpe (fallo interno o del sistema).",
        0xC0000142 => "luau.exe no pudo inicializarse (error al cargar DLLs del sistema).",
        _ => null
    };

    /// <summary>Explica por qué Windows no dejó arrancar luau.exe.</summary>
    private static string? DescribeStartFailure(int win32Error) => win32Error switch
    {
        // 4550-4599: Code Integrity / Control de aplicaciones (Smart App Control, WDAC).
        >= 4550 and <= 4599 =>
            "Windows bloqueó luau.exe con Smart App Control / Control de aplicaciones, porque no tiene firma digital. " +
            "Revisa Seguridad de Windows → Control de aplicaciones y navegador → Smart App Control.",
        225 => "Seguridad de Windows marcó luau.exe como amenaza y lo bloqueó. Revisa el historial de protección.",
        1260 => "Una directiva de Windows (grupo o empresa) impide ejecutar luau.exe.",
        5 => "Acceso denegado al iniciar luau.exe. Puede ser el antivirus o permisos de la carpeta.",
        2 or 3 => "No se encontró luau.exe en la ruta configurada. Elígelo otra vez con el botón Runtime.",
        193 or 216 => "luau.exe no es un ejecutable válido para este Windows (¿descarga incompleta o de otra arquitectura?).",
        _ => null
    };
}