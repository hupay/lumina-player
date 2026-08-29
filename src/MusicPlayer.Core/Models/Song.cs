namespace MusicPlayer.Core.Models;

public sealed class Song
{
    public long Id { get; set; }
    public string FilePath { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public string AlbumArtist { get; set; } = "";
    public string Genre { get; set; } = "";
    public int? Year { get; set; }
    public int? Track { get; set; }
    public int? Disc { get; set; }
    public int? DurationMs { get; set; }
    public string Format { get; set; } = "";
    public long? SizeBytes { get; set; }
    public DateTime? FileModifiedAt { get; set; }
    public DateTime AddedAt { get; set; }
    public bool HasCover { get; set; }
    public SongCoverSource CoverSource { get; set; }
    public int PlayCount { get; set; }
    public long TotalPlayMs { get; set; }
    public DateTime? LastPlayedAt { get; set; }

    /// <summary>跨端内容标识：由 path+size+mtime 哈希得到，用于歌单/同步在两端可靠关联同一首歌（即使本地 id 不同）。</summary>
    public string AudioKey { get; set; } = "";

    public string DisplayTitle =>
        string.IsNullOrWhiteSpace(Title) ? System.IO.Path.GetFileNameWithoutExtension(FilePath) : Title;

    /// <summary>显示歌手：无标签为"未知歌手"；多人按主歌手+其余分隔显示（入库 Artist 保持原样，见 SongArtists）。</summary>
    public string DisplayArtist =>
        string.IsNullOrWhiteSpace(Artist)
            ? "未知歌手"
            : MusicPlayer.Core.Metadata.SongArtists.FormatDisplay(Artist);

    public string DisplayAlbum => string.IsNullOrWhiteSpace(Album) ? "未知专辑" : Album;
}
