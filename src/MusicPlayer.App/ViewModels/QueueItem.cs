using MusicPlayer.Core.Models;

namespace MusicPlayer.ViewModels;

/// <summary>播放队列面板项：序号 / 标题 / 歌手 / 时长 / 是否当前播放。</summary>
public sealed class QueueItem(Song song, int index)
{
    public Song Song { get; } = song;
    public long Id => Song.Id;
    public int Index { get; set; } = index;
    public string Title => Song.DisplayTitle;
    public string Artist => Song.DisplayArtist;
    public string Duration => TimeFormat.Format(Song.DurationMs);
    /// <summary>当前播放高亮（随切歌重建集合刷新）。</summary>
    public bool IsCurrent { get; set; }
}
