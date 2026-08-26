using Avalonia.Controls;
using Avalonia.Input;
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

    private void OnArtistDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: Artist artist })
        {
            (DataContext as LibraryViewModel)?.PlayArtist(artist);
        }
    }
}
