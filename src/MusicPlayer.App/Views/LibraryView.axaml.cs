using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using MusicPlayer.Core.Models;
using MusicPlayer.ViewModels;

namespace MusicPlayer.Views;

public partial class LibraryView : UserControl
{
    public LibraryView()
    {
        InitializeComponent();
    }

    private void OnSongsDoubleTapped(object? sender, TappedEventArgs e)
        => (DataContext as LibraryViewModel)?.PlayFromIndex(SongsList.SelectedIndex);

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
