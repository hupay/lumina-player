using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using MusicPlayer.Core.Lyrics;
using MusicPlayer.ViewModels;

namespace MusicPlayer.Views;

public partial class NowPlayingView : UserControl
{
    private readonly DispatcherTimer _discTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly RotateTransform _rotation = new();

    public NowPlayingView()
    {
        InitializeComponent();
        DiscImage.RenderTransform = _rotation;
        _discTimer.Tick += (_, _) => _rotation.Angle = (_rotation.Angle + 1.1) % 360;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is NowPlayingViewModel vm)
        {
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(vm.IsPlaying))
                {
                    if (vm.IsPlaying)
                    {
                        _discTimer.Start();
                    }
                    else
                    {
                        _discTimer.Stop();
                    }
                }
            };
            if (vm.IsPlaying)
            {
                _discTimer.Start();
            }
        }
    }

    private void OnLyricsSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox list && list.SelectedIndex >= 0)
        {
            list.ScrollIntoView(list.SelectedIndex);
        }
    }

    private void OnLyricLineTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: LrcLine line } && DataContext is NowPlayingViewModel vm)
        {
            vm.SeekToLyric(line);
        }
    }
}
