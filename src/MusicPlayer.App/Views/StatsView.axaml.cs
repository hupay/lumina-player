using Avalonia.Controls;
using Avalonia.Input;
using MusicPlayer.ViewModels;

namespace MusicPlayer.Views;

public partial class StatsView : UserControl
{
    public StatsView()
    {
        InitializeComponent();
    }

    private void OnSongDoubleTapped(object? sender, TappedEventArgs e)
    {
        // 优先取 e.Source 所在项的 DataContext（双击时 SelectedItem 可能未设置）
        var item = (e.Source as Avalonia.Controls.Control)?.DataContext as SongItem
                   ?? (sender as ListBox)?.SelectedItem as SongItem;
        if (item is not null && DataContext is StatsViewModel vm)
        {
            vm.PlaySongCommand.Execute(item);
        }
    }

    private void OnDayClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { CommandParameter: CalendarDay day } && DataContext is StatsViewModel vm)
        {
            vm.SelectDay(day.DayKey);
        }
    }
}
