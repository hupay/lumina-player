namespace MusicPlayer.Core.Metadata;

/// <summary>从本地音频文件读取的标签与内嵌封面。</summary>
public sealed record ReadTagResult
{
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public string AlbumArtist { get; init; } = "";
    public string Genre { get; init; } = "";
    public int? Year { get; init; }
    public int? Track { get; init; }
    public int? Disc { get; init; }
    public int? DurationMs { get; init; }
    public byte[]? Cover { get; init; }

    /// <summary>内嵌歌词文本（MP3 USLT/Lyrics3、FLAC Vorbis LYRICS、M4A ©lyr 等）。空串=无。</summary>
    public string Lyrics { get; init; } = "";
}

/// <summary>本地标签读取抽象。Windows 端由 ATL 实现；未来 Android 端可由 MediaMetadataRetriever 实现。</summary>
public interface ITagReader
{
    ReadTagResult? Read(string filePath);
}
