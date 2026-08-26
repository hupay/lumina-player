namespace MusicPlayer.Core.Models;

/// <summary>媒体库「歌手」视图的聚合模型。</summary>
public sealed class Artist
{
    public string Name { get; set; } = "";
    public int SongCount { get; set; }
    public int AlbumCount { get; set; }
}
