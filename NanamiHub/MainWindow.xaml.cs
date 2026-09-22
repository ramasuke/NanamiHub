using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.Win32;
using NanamiHub.Services;

namespace NanamiHub;

public partial class MainWindow : Window
{
    private readonly HubSettings    _settings;
    private readonly EngineRegistry _engines;
    private readonly ProjectService _projects;
    private readonly ObservableCollection<ProjectEntry> _projectItems;
    private CancellationTokenSource? _buildCancellation;
    private bool _loadingSettings;

    public MainWindow()
    {
        InitializeComponent();

        _settings = SettingsStore.Load();
        _engines  = new EngineRegistry(_settings);
        _projects = new ProjectService(_settings, _engines);

        foreach (var entry in _settings.Projects)
            _projects.Refresh(entry);
        _projectItems = new ObservableCollection<ProjectEntry>(_settings.Projects);
        ProjectList.ItemsSource = _projectItems;
        var view = CollectionViewSource.GetDefaultView(_projectItems);
        view.SortDescriptions.Add(new SortDescription(nameof(ProjectEntry.LastOpened), ListSortDirection.Descending));
        view.Filter = FilterProject;

        VersionText.Text = "v" + (typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "?");
        RefreshEngines();
        LoadSettingsUi();
        UpdateProjectState();
    }

    // ---- Navigation ----

    private void OnNavChanged(object sender, RoutedEventArgs e)
    {
        if (ProjectsPanel == null)
            return;
        ProjectsPanel.Visibility = NavProjects.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        InstallsPanel.Visibility = NavInstalls.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavInstalls.IsChecked == true)
            RefreshEngines();
        if (NavSettings.IsChecked == true)
            LoadSettingsUi();
    }

    // ---- Projects ----

    private ProjectEntry? SelectedProject => ProjectList.SelectedItem as ProjectEntry;

    private bool FilterProject(object item)
    {
        var query = SearchBox.Text.Trim();
        return query.Length == 0
               || item is ProjectEntry p && (p.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                                             || p.Path.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) =>
        CollectionViewSource.GetDefaultView(_projectItems).Refresh();

    private void OnProjectSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateProjectState();

    private void UpdateProjectState()
    {
        var selected = SelectedProject;
        var busy     = _buildCancellation != null;
        var usable   = selected is { Exists: true } && !busy;
        OpenButton.IsEnabled      = usable;
        BuildOpenButton.IsEnabled = usable;
        ExploreButton.IsEnabled   = selected is { Exists: true };
        EngineButton.IsEnabled    = usable && !ProjectService.IsSourceProject(selected!.Path);
        RemoveButton.IsEnabled    = selected != null && !busy;
        EmptyProjectsText.Visibility = _projectItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SaveSettings() => SettingsStore.Save(_settings);

    private void OnAddProject(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "プロジェクトのフォルダを選択" };
        if (dialog.ShowDialog(this) != true)
            return;
        TryRun(() =>
        {
            var entry = _projects.AddExisting(dialog.FolderName);
            if (!_projectItems.Contains(entry))
                _projectItems.Add(entry);
            ProjectList.SelectedItem = entry;
            SaveSettings();
        });
    }

    private void OnNewProject(object sender, RoutedEventArgs e)
    {
        var engines = _engines.All();
        if (engines.Count == 0)
        {
            MessageBox.Show(this, "エンジンがありません。先に「インストール」からエンジンを追加してください。", "NanamiHub",
                            MessageBoxButton.OK, MessageBoxImage.Information);
            NavInstalls.IsChecked = true;
            return;
        }

        var dialog = new NewProjectWindow(engines) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;
        TryRun(() =>
        {
            var entry = _projects.Create(dialog.ProjectName, dialog.Location, dialog.SelectedEngine!);
            _projectItems.Add(entry);
            ProjectList.SelectedItem = entry;
            SaveSettings();
            if (MessageBox.Show(this, $"{entry.Name} を作成しました。エディタをビルドして開きますか？", "NanamiHub",
                                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                _ = OpenAsync(entry, forceBuild: true);
        });
    }

    private void OnOpenProject(object sender, RoutedEventArgs e)
    {
        if (SelectedProject is { } project)
            _ = OpenAsync(project, forceBuild: false);
    }

    private void OnBuildAndOpenProject(object sender, RoutedEventArgs e)
    {
        if (SelectedProject is { } project)
            _ = OpenAsync(project, forceBuild: true);
    }

    private void OnProjectDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SelectedProject is { Exists: true } project && _buildCancellation == null)
            _ = OpenAsync(project, forceBuild: false);
    }

    private async Task OpenAsync(ProjectEntry project, bool forceBuild)
    {
        try
        {
            _projects.Refresh(project);
            if (!project.Exists)
                throw new InvalidOperationException($"フォルダがありません: {project.Path}");

            if (forceBuild || _projects.FindEditorExe(project.Path) == null)
            {
                if (!await BuildAsync(project))
                    return;
            }
            _projects.LaunchEditor(project);
            CollectionViewSource.GetDefaultView(_projectItems).Refresh();
            SaveSettings();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private async Task<bool> BuildAsync(ProjectEntry project)
    {
        _buildCancellation = new CancellationTokenSource();
        UpdateProjectState();
        LogBox.Clear();
        LogTitle.Text = $"ビルド: {project.Name} ({_settings.EditorConfiguration})";
        LogPanel.Visibility = Visibility.Visible;
        CancelBuildButton.IsEnabled = true;
        try
        {
            var stopwatch = Stopwatch.StartNew();
            var succeeded = await _projects.BuildEditorAsync(project, AppendLog, _buildCancellation.Token);
            AppendLog(succeeded ? $"ビルド成功 ({stopwatch.Elapsed:m\\:ss})" : "ビルド失敗");
            return succeeded;
        }
        finally
        {
            _buildCancellation.Dispose();
            _buildCancellation = null;
            CancelBuildButton.IsEnabled = false;
            UpdateProjectState();
        }
    }

    private void AppendLog(string line)
    {
        Dispatcher.BeginInvoke(() =>
        {
            LogBox.AppendText(line + Environment.NewLine);
            LogBox.ScrollToEnd();
        });
    }

    private void OnCancelBuild(object sender, RoutedEventArgs e) => _buildCancellation?.Cancel();

    private void OnCloseLog(object sender, RoutedEventArgs e)
    {
        if (_buildCancellation == null)
            LogPanel.Visibility = Visibility.Collapsed;
    }

    private void OnExploreProject(object sender, RoutedEventArgs e)
    {
        if (SelectedProject is { Exists: true } project)
            OpenInExplorer(project.Path);
    }

    private void OnChangeEngine(object sender, RoutedEventArgs e)
    {
        if (SelectedProject is not { } project)
            return;
        var dialog = new EnginePickerWindow(_engines.All(), _engines.Resolve(project.Path, ProjectInfo.TryLoad(project.Path))) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.SelectedEngine == null)
            return;
        TryRun(() =>
        {
            ProjectService.WriteEngineDir(project.Path, dialog.SelectedEngine);
            _projects.Refresh(project);
        });
    }

    private void OnRemoveProject(object sender, RoutedEventArgs e)
    {
        if (SelectedProject is not { } project)
            return;
        if (MessageBox.Show(this, $"{project.Name} を一覧から外します (フォルダは消しません)。", "NanamiHub",
                            MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        _settings.Projects.Remove(project);
        _projectItems.Remove(project);
        SaveSettings();
        UpdateProjectState();
    }

    // ---- Engines ----

    private void RefreshEngines()
    {
        var engines = _engines.All();
        EngineList.ItemsSource = engines;
        EmptyEnginesText.Visibility = engines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var project in _projectItems)
            _projects.Refresh(project);
    }

    private void OnAddSourceEngine(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "エンジンのリポジトリ (NanamiEngineLib.vcxproj があるフォルダ) を選択" };
        if (dialog.ShowDialog(this) != true)
            return;
        TryRun(() =>
        {
            _engines.AddSourceEngine(dialog.FolderName);
            SaveSettings();
            RefreshEngines();
        });
    }

    private void OnInstallEngineFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "tools.engine_dist で作ったエンジンのフォルダを選択" };
        if (dialog.ShowDialog(this) == true)
            InstallEngine(dialog.FolderName);
    }

    private void OnInstallEngineZip(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "エンジンの zip を選択", Filter = "zip (*.zip)|*.zip" };
        if (dialog.ShowDialog(this) == true)
            InstallEngine(dialog.FileName);
    }

    private void InstallEngine(string source)
    {
        TryRun(() =>
        {
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                var engine = _engines.Install(source);
                RefreshEngines();
                MessageBox.Show(this, $"エンジン {engine.Version} をインストールしました。", "NanamiHub", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        });
    }

    private void OnExploreEngine(object sender, RoutedEventArgs e)
    {
        if (EngineList.SelectedItem is EngineInstall engine)
            OpenInExplorer(engine.Path);
    }

    private void OnRemoveEngine(object sender, RoutedEventArgs e)
    {
        if (EngineList.SelectedItem is not EngineInstall engine)
            return;
        var message = engine.Kind == EngineKind.Installed
            ? $"エンジン {engine.Version} を削除します。\n{engine.Path}"
            : $"ソースのエンジンを一覧から外します (フォルダは消しません)。\n{engine.Path}";
        if (MessageBox.Show(this, message, "NanamiHub", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        TryRun(() =>
        {
            if (engine.Kind == EngineKind.Installed)
                EngineRegistry.Uninstall(engine);
            else
                _engines.RemoveSourceEngine(engine);
            SaveSettings();
            RefreshEngines();
        });
    }

    // ---- Settings ----

    private void LoadSettingsUi()
    {
        _loadingSettings = true;
        MsBuildBox.Text = _settings.MsBuildPath;
        ConfigurationBox.SelectedIndex = _settings.EditorConfiguration == "Release" ? 1 : 0;
        _loadingSettings = false;
        UpdateMsBuildResolved();
    }

    private void UpdateMsBuildResolved()
    {
        var resolved = MsBuild.Locate(_settings.MsBuildPath);
        MsBuildResolvedText.Text = resolved == null
            ? "MSBuild が見つかりません。Visual Studio (C++ デスクトップ開発) を入れるか、パスを指定してください"
            : (string.IsNullOrWhiteSpace(_settings.MsBuildPath) ? "自動検出: " : "使用: ") + resolved;
    }

    private void OnSettingsChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings || MsBuildBox == null || ConfigurationBox == null)
            return;
        _settings.MsBuildPath = MsBuildBox.Text.Trim();
        _settings.EditorConfiguration = ConfigurationBox.SelectedIndex == 1 ? "Release" : "Debug";
        SaveSettings();
        UpdateMsBuildResolved();
    }

    private void OnBrowseMsBuild(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "MSBuild.exe を選択", Filter = "MSBuild.exe|MSBuild.exe" };
        if (dialog.ShowDialog(this) != true)
            return;
        MsBuildBox.Text = dialog.FileName;
        OnSettingsChanged(sender, e);
    }

    // ---- Helpers ----

    private static void OpenInExplorer(string path)
    {
        if (Directory.Exists(path))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    private void TryRun(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private void ShowError(string message) =>
        MessageBox.Show(this, message, "NanamiHub", MessageBoxButton.OK, MessageBoxImage.Error);
}
