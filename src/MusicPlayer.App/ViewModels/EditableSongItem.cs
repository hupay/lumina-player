using CommunityToolkit.Mvvm.ComponentModel;
using MusicPlayer.Core.Models;

namespace MusicPlayer.ViewModels;

/// <summary>歌单编辑器中的歌曲项：勾选状态即歌单内/外。</summary>
public sealed partial class EditableSongItem : ObservableObject
{
    public EditableSongItem(Song song, bool inPlaylist)
    {
        Song = song;
        _inPlaylist = inPlaylist;
    }

    public Song Song { get; }
    public long Id => Song.Id;
    public string Title => Song.DisplayTitle;
    public string Artist => Song.DisplayArtist;
    public string Album => Song.DisplayAlbum;
    public string Duration => TimeFormat.Format(Song.DurationMs);

    [ObservableProperty]
    private bool _inPlaylist;
}
