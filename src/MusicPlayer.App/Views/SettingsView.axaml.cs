using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using MusicPlayer.ViewModels;

namespace MusicPlayer.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    private void OnAccentSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: SolidColorBrush brush } && DataContext is SettingsViewModel vm)
        {
            vm.AccentColor = brush.Color.ToString();
        }
    }
}
