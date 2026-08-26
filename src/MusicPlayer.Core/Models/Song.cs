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

    public string DisplayTitle =>
        string.IsNullOrWhiteSpace(Title) ? System.IO.Path.GetFileNameWithoutExtension(FilePath) : Title;

    public string DisplayArtist => string.IsNullOrWhiteSpace(Artist) ? "未知歌手" : Artist;

    public string DisplayAlbum => string.IsNullOrWhiteSpace(Album) ? "未知专辑" : Album;
}
