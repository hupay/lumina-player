using Avalonia.Controls;
using Avalonia.Input;
using MusicPlayer.ViewModels;

namespace MusicPlayer.Views;

public partial class PlayerBarView : UserControl
{
    public PlayerBarView()
    {
        InitializeComponent();
    }

    private void OnSeekPressed(object? sender, PointerPressedEventArgs e)
        => (DataContext as PlayerBarViewModel)?.BeginSeek();

    private void OnSeekReleased(object? sender, PointerReleasedEventArgs e)
        => (DataContext as PlayerBarViewModel)?.EndSeek();

    private void OnVolumeReleased(object? sender, PointerReleasedEventArgs e)
        => (DataContext as PlayerBarViewModel)?.PersistSettings();
}
