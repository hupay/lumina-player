using MusicPlayer.Core.Models;

namespace MusicPlayer.ViewModels;

/// <summary>媒体库列表展示用歌曲包装。</summary>
public sealed class SongItem(Song song)
{
    public Song Song { get; } = song;
    public long Id => Song.Id;
    public string Title => Song.DisplayTitle;
    public string Artist => Song.DisplayArtist;
    public string Album => Song.DisplayAlbum;
    public string Duration => TimeFormat.Format(Song.DurationMs);
}
