using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using MusicPlayer.Core.Models;

namespace MusicPlayer.ViewModels;

/// <summary>媒体库列表展示用歌曲包装。</summary>
public sealed partial class SongItem : ObservableObject
{
    private readonly CoverLoader? _covers;

    public SongItem(Song song, CoverLoader? covers = null)
    {
        Song = song;
        _covers = covers;
        _cover = covers?.Get(song.Id);
    }

    public Song Song { get; }
    public int Index { get; set; }
    public long Id => Song.Id;
    public string Title => Song.DisplayTitle;
    public string Artist => Song.DisplayArtist;
    public string Album => Song.DisplayAlbum;
    public string Duration => TimeFormat.Format(Song.DurationMs);

    private Bitmap? _cover;
    public Bitmap? Cover
    {
        get => _cover;
        private set => SetProperty(ref _cover, value);
    }

    /// <summary>勾选状态（加入批量操作）。</summary>
    [ObservableProperty]
    private bool _isSelected;
}
