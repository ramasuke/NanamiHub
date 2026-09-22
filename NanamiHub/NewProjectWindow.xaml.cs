using System.IO;
using System.Windows;
using Microsoft.Win32;
using NanamiHub.Services;

namespace NanamiHub;

public partial class NewProjectWindow : Window
{
    public NewProjectWindow(IReadOnlyList<EngineInstall> engines)
    {
        InitializeComponent();
        EngineBox.ItemsSource   = engines;
        EngineBox.SelectedIndex = 0;
        LocationBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NanamiProjects");
        NameBox.Text     = "NewGame";
        NameBox.SelectAll();
        NameBox.Focus();
        Validate();
    }

    public string         ProjectName    => NameBox.Text.Trim();
    public string         Location       => LocationBox.Text.Trim();
    public EngineInstall? SelectedEngine => EngineBox.SelectedItem as EngineInstall;

    private void OnInputChanged(object sender, RoutedEventArgs e) => Validate();

    private void Validate()
    {
        if (CreateButton == null)
            return;

        string error = "";
        if (!ProjectService.IsValidProjectName(ProjectName))
            error = "プロジェクト名は英字か _ で始まる英数字と _ だけにしてください";
        else if (string.IsNullOrWhiteSpace(Location) || !Path.IsPathFullyQualified(Location))
            error = "保存先を絶対パスで指定してください";
        else if (SelectedEngine == null)
            error = "エンジンを選んでください";
        else if (Directory.Exists(Path.Combine(Location, ProjectName)) && Directory.EnumerateFileSystemEntries(Path.Combine(Location, ProjectName)).Any())
            error = "同じ名前のフォルダが既にあります";

        TargetText.Text        = error.Length == 0 || Path.IsPathFullyQualified(Location) ? "作成先: " + Path.Combine(Location, ProjectName) : "";
        ErrorText.Text         = error;
        CreateButton.IsEnabled = error.Length == 0;
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "保存先を選択" };
        if (Directory.Exists(Location))
            dialog.InitialDirectory = Location;
        if (dialog.ShowDialog(this) == true)
            LocationBox.Text = dialog.FolderName;
    }

    private void OnCreate(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Location);
        DialogResult = true;
    }
}
