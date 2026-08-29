using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using MusicPlayer.Core.Models;
using MusicPlayer.ViewModels;
using AppType = MusicPlayer.App.App;

namespace MusicPlayer.Views;

public partial class LibraryView : UserControl
{
    public LibraryView()
    {
        InitializeComponent();
    }

    private void OnSongsDoubleTapped(object? sender, TappedEventArgs e)
        => (DataContext as LibraryViewModel)?.PlayFromIndex(SongsList.SelectedIndex);

    /// <summary>移动端单击行播放；点复选框不播放（它只管选中）。桌面仍用双击。</summary>
    private void OnSongsTapped(object? sender, TappedEventArgs e)
    {
        if (!AppType.IsMobile) return;
        if (e.Source is CheckBox) return; // 复选框单独选中，不触发播放
        (DataContext as LibraryViewModel)?.PlayFromIndex(SongsList.SelectedIndex);
    }

    private void OnAlbumClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AlbumItem album })
        {
            (DataContext as LibraryViewModel)?.PlayAlbum(album);
        }
    }

    private void OnArtistClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ArtistItem artist })
        {
            (DataContext as LibraryViewModel)?.PlayArtist(artist);
        }
    }

    private void OnRenameMenuClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: PlaylistItem item } && DataContext is LibraryViewModel vm)
        {
            vm.SelectedPlaylist = item;
            vm.BeginRenameCommand.Execute(null);
        }
    }

    private void OnDeleteMenuClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: PlaylistItem item } && DataContext is LibraryViewModel vm)
        {
            vm.SelectedPlaylist = item;
            vm.DeleteSelectedPlaylistCommand.Execute(null);
        }
    }
}
