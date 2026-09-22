using System.Windows;
using NanamiHub.Services;

namespace NanamiHub;

public partial class EnginePickerWindow : Window
{
    public EnginePickerWindow(IReadOnlyList<EngineInstall> engines, EngineInstall? current)
    {
        InitializeComponent();
        EngineBox.ItemsSource = engines;
        EngineBox.SelectedItem = current == null ? engines.FirstOrDefault()
                                                 : engines.FirstOrDefault(e => HubPaths.SamePath(e.Path, current.Path)) ?? engines.FirstOrDefault();
        CurrentText.Text = "現在: " + (current?.Label ?? "(不明)");
    }

    public EngineInstall? SelectedEngine => EngineBox.SelectedItem as EngineInstall;

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = SelectedEngine != null;
}
