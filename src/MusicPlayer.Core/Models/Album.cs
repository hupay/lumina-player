namespace MusicPlayer.Core.Models;

/// <summary>媒体库「专辑」视图的聚合模型。</summary>
public sealed class Album
{
    public string Name { get; set; } = "";
    public string AlbumArtist { get; set; } = "";
    public int SongCount { get; set; }
    public long TotalDurationMs { get; set; }
    /// <summary>取专辑内任一首带封面的歌的 Id，用于封面展示。</summary>
    public long? CoverSongId { get; set; }
}
