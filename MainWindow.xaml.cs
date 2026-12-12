using ICSharpCode.AvalonEdit;
using ChaTex.Models;
using ChaTex.Services;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace ChaTex;

public partial class MainWindow : Window
{
    private sealed class OpenScriptTab
    {
        public required ScriptDocument Document { get; init; }
        public required TextEditor Editor { get; init; }
        public required TabItem Tab { get; init; }
    }

    private readonly ObservableCollection<ScriptDocument> _workspaceScripts = new();
    private readonly List<OpenScriptTab> _openTabs = new();
    private readonly WorkspaceService _workspace = new();
    private readonly LuauRuntimeService _runtime = new();
    private readonly string _settingsDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChaTex");
    private string _runtimePath = "";

    public MainWindow()
    {
        InitializeComponent();
        WorkspaceList.ItemsSource = _workspaceScripts;
        LoadRuntimePath();
        RefreshWorkspace();
        AddLog("[ChaTex] Workspace initialized.");
        AddLog("[Info] Scripts run through the standalone Luau CLI, as a separate process.");
    }

    private OpenScriptTab? ActiveTab =>
        EditorTabs.SelectedItem is TabItem selected
            ? _openTabs.FirstOrDefault(tab => ReferenceEquals(tab.Tab, selected))
            : null;

    private void AddLog(string message)
    {
        ConsoleOutput.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        ConsoleOutput.ScrollToEnd();
    }

    private void SetStatus(string message) => StatusText.Text = message;

    private void LoadRuntimePath()
    {
        Directory.CreateDirectory(_settingsDirectory);
        string pathFile = Path.Combine(_settingsDirectory, "runtime-path.txt");
        if (File.Exists(pathFile))
            _runtimePath = File.ReadAllText(pathFile).Trim();

        if (string.IsNullOrWhiteSpace(_runtimePath) || !File.Exists(_runtimePath))
        {
            string? detected = FindDefaultRuntime();
            if (detected is not null)
            {
                _runtimePath = detected;
                SaveRuntimePath();
            }
            else
            {
                _runtimePath = "";
            }
        }

        RuntimePathText.Text = string.IsNullOrWhiteSpace(_runtimePath) ? "Not configured" : _runtimePath;
        SetStatus(string.IsNullOrWhiteSpace(_runtimePath) ? "Ready | Runtime not configured" : "Ready | Runtime configured");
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
        RuntimePathText.Text = _runtimePath;
    }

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
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 14,
            Background = System.Windows.Media.Brushes.Transparent,
            Foreground = System.Windows.Media.Brushes.WhiteSmoke,
            LineNumbersForeground = System.Windows.Media.Brushes.Gray,
            Padding = new Thickness(8),
            WordWrap = false
        };

        var tab = new TabItem { Header = document.Title, Content = editor, Tag = document };
        var openTab = new OpenScriptTab { Document = document, Editor = editor, Tab = tab };
        _openTabs.Add(openTab);
        EditorTabs.Items.Add(tab);
        EditorTabs.SelectedItem = tab;
    }

    private void NewScript_Click(object sender, RoutedEventArgs e)
    {
        var document = new ScriptDocument();
        CreateTab(document);
        SetStatus("New script created");
    }

    private void OpenScript_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Luau scripts (*.luau;*.lua)|*.luau;*.lua|All files (*.*)|*.*",
            InitialDirectory = _workspace.ScriptsDirectory
        };

        if (dialog.ShowDialog() != true) return;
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
            AddLog($"Opened: {path}");
        }
        catch (Exception ex)
        {
            AddLog($"[Error] Could not open file: {ex.Message}");
            MessageBox.Show(ex.Message, "Open error", MessageBoxButton.OK, MessageBoxImage.Error);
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
    }

    private void WorkspaceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WorkspaceList.SelectedItem is ScriptDocument document && document.FilePath is not null)
            OpenPath(document.FilePath);
    }

    private void EditorTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != EditorTabs) return;
        if (ActiveTab is { } tab)
            SetStatus($"Editing: {tab.Document.Title}");
    }

    private bool SaveActive(bool saveAs)
    {
        var active = ActiveTab;
        if (active is null)
        {
            AddLog("[Warning] No open script.");
            return false;
        }

        string? path = active.Document.FilePath;
        if (saveAs || string.IsNullOrWhiteSpace(path))
        {
            var dialog = new SaveFileDialog
            {
                Filter = "Luau script (*.luau)|*.luau|Lua script (*.lua)|*.lua",
                DefaultExt = ".luau",
                FileName = active.Document.Title,
                InitialDirectory = _workspace.ScriptsDirectory
            };
            if (dialog.ShowDialog() != true) return false;
            path = dialog.FileName;
        }

        try
        {
            File.WriteAllText(path!, active.Editor.Text);
            active.Document.FilePath = path;
            active.Document.Title = Path.GetFileName(path);
            active.Tab.Header = active.Document.Title;
            AddLog($"Saved: {path}");
            RefreshWorkspace();
            SetStatus($"Saved: {active.Document.Title}");
            return true;
        }
        catch (Exception ex)
        {
            AddLog($"[Error] Save failed: {ex.Message}");
            MessageBox.Show(ex.Message, "Save error", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e) => SaveActive(false);
    private void SaveAs_Click(object sender, RoutedEventArgs e) => SaveActive(true);

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTab is { } tab) tab.Editor.Clear();
    }

    private void ClearOutput_Click(object sender, RoutedEventArgs e) => ConsoleOutput.Clear();

    private void SelectRuntime_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select the standalone Luau CLI executable",
            Filter = "Luau executable (luau.exe)|luau.exe|Executable files (*.exe)|*.exe"
        };
        if (dialog.ShowDialog() != true) return;

        _runtimePath = dialog.FileName;
        SaveRuntimePath();
        SetStatus("Runtime configured");
        AddLog($"Runtime selected: {_runtimePath}");
    }

    private async void Execute_Click(object sender, RoutedEventArgs e)
    {
        var active = ActiveTab;
        if (active is null)
        {
            AddLog("[Warning] Open or create a script first.");
            return;
        }

        if (string.IsNullOrWhiteSpace(_runtimePath) || !File.Exists(_runtimePath))
        {
            AddLog("[Error] Configure a valid luau.exe first using 'Select luau.exe...'.");
            return;
        }

        string tempPath = Path.Combine(Path.GetTempPath(), $"ChaTex-{Guid.NewGuid():N}.luau");
        try
        {
            await File.WriteAllTextAsync(tempPath, active.Editor.Text);
            SetStatus("Running standalone Luau process...");
            AddLog($"Executing {active.Document.Title}");

            var result = await _runtime.ExecuteFileAsync(_runtimePath, tempPath, timeoutSeconds: 10);

            if (!string.IsNullOrWhiteSpace(result.StandardOutput))
                AddLog(result.StandardOutput.TrimEnd());
            if (!string.IsNullOrWhiteSpace(result.StandardError))
                AddLog("[stderr] " + result.StandardError.TrimEnd());

            AddLog(result.TimedOut
                ? "[Warning] Execution stopped after the time limit."
                : $"Process finished with exit code {result.ExitCode}.");

            SetStatus(result.TimedOut ? "Execution timed out" :
                result.ExitCode == 0 ? "Execution completed" : $"Execution failed ({result.ExitCode})");
        }
        catch (Exception ex)
        {
            AddLog($"[Error] Runtime error: {ex.Message}");
            SetStatus("Runtime error");
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* Best-effort cleanup. */ }
        }
    }
}
