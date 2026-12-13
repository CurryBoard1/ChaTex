using ChaTex.Models;
using ChaTex.Services;
using ChaTex.Syntax;
using ICSharpCode.AvalonEdit;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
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

        LoadRuntimePath();
        RefreshWorkspace();
        UpdateEmptyState();
        UpdateBridgeUi();

        AddLog("ChaTex listo.", LogKind.Success);
        AddLog("Los scripts se ejecutan con el Luau CLI oficial, en un proceso aparte.", LogKind.Muted);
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
        foreach (string line in message.Replace("\r\n", "\n").Split('\n'))
            _log.Add(new LogEntry { Time = time, Message = line, Brush = brush });

        while (_log.Count > 2000)
            _log.RemoveAt(0);

        if (_log.Count > 0)
            OutputList.ScrollIntoView(_log[^1]);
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
            Content = "",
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

        string tempPath = Path.Combine(Path.GetTempPath(), $"ChaTex-{Guid.NewGuid():N}.luau");
        _isRunning = true;
        RunButton.IsEnabled = false;
        RunButtonText.Text = "Ejecutando…";
        var stopwatch = Stopwatch.StartNew();

        try
        {
            await File.WriteAllTextAsync(tempPath, active.Editor.Text);
            SetStatus($"Ejecutando {active.Document.Title}…");
            AddLog($"▶ {active.Document.Title}", LogKind.Info);

            var result = await _runtime.ExecuteFileAsync(_runtimePath, tempPath, ExecutionTimeoutSeconds);
            stopwatch.Stop();

            if (!string.IsNullOrWhiteSpace(result.StandardOutput))
                AddLog(result.StandardOutput.TrimEnd(), LogKind.Output);

            if (!string.IsNullOrWhiteSpace(result.StandardError))
                AddLog(result.StandardError.TrimEnd().Replace(tempPath, active.Document.Title), LogKind.Error);

            string elapsed = $"{stopwatch.Elapsed.TotalSeconds:0.00} s";
            if (result.TimedOut)
            {
                AddLog($"Detenido: superó el límite de {ExecutionTimeoutSeconds} s.", LogKind.Warning);
                SetStatus("Tiempo agotado");
            }
            else if (result.ExitCode == 0)
            {
                AddLog($"✓ Terminado en {elapsed}", LogKind.Success);
                SetStatus($"Ejecutado en {elapsed}");
            }
            else
            {
                AddLog($"✗ Falló con código {result.ExitCode} ({elapsed})", LogKind.Error);
                SetStatus("Error al ejecutar");
            }
        }
        catch (Exception ex)
        {
            AddLog($"Error al ejecutar: {ex.Message}", LogKind.Error);
            SetStatus("Error del runtime");
        }
        finally
        {
            _isRunning = false;
            RunButton.IsEnabled = true;
            RunButtonText.Text = _bridge is null ? "Ejecutar" : "Enviar a Roblox";
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* limpieza opcional */ }
        }
    }
}