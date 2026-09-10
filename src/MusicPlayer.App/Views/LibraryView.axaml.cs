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
            (DataContext as LibraryViewModel)?.OpenAlbumDetail(album);
        }
    }

    private void OnArtistClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ArtistItem artist })
        {
            (DataContext as LibraryViewModel)?.OpenArtistDetail(artist);
        }
    }

    // ============ 专辑/歌手详情页歌曲列表 ============
    private void OnDetailSongDoubleTapped(object? sender, TappedEventArgs e)
        => (DataContext as LibraryViewModel)?.PlayDetailFromIndex((sender as ListBox)?.SelectedIndex ?? -1);

    /// <summary>移动端单击详情歌曲行播放（点击复选框只选中，不播放）。</summary>
    private void OnDetailSongTapped(object? sender, TappedEventArgs e)
    {
        if (!AppType.IsMobile) return;
        if (e.Source is CheckBox) return;
        (DataContext as LibraryViewModel)?.PlayDetailFromIndex((sender as ListBox)?.SelectedIndex ?? -1);
    }

    // ============ 歌单编辑器：点成员行 = 从该曲起播整个歌单（沿用当前播放模式） ============
    private void OnPlaylistSongDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as Control)?.DataContext is EditableSongItem item)
        {
            (DataContext as LibraryViewModel)?.PlayCurrentPlaylistFrom(item);
        }
    }

    /// <summary>移动端单击歌单成员行播放；点复选框不播放（它只管加入/移出歌单）。</summary>
    private void OnPlaylistSongTapped(object? sender, TappedEventArgs e)
    {
        if (!AppType.IsMobile) return;
        if (e.Source is CheckBox) return;
        if ((sender as Control)?.DataContext is EditableSongItem item)
        {
            (DataContext as LibraryViewModel)?.PlayCurrentPlaylistFrom(item);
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
