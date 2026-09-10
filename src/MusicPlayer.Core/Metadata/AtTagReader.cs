namespace MusicPlayer.Core.Metadata;

/// <summary>基于 ATL（z440.atl.core）的本地标签读取，覆盖 MP3/WAV/FLAC/M4A 的标签与内嵌封面。</summary>
public sealed class AtTagReader : ITagReader
{
    public ReadTagResult? Read(string filePath)
    {
        try
        {
            var track = new ATL.Track(filePath);
            byte[]? cover = null;
            if (track.EmbeddedPictures is { Count: > 0 } pictures)
            {
                cover = pictures[0].PictureData;
            }

            return new ReadTagResult
            {
                Title = track.Title ?? "",
                Artist = track.Artist ?? "",
                Album = track.Album ?? "",
                AlbumArtist = track.AlbumArtist ?? "",
                Genre = track.Genre ?? "",
                Year = track.Year,
                Track = track.TrackNumber,
                Disc = track.DiscNumber,
                DurationMs = track.Duration > 0 ? (int)(track.Duration * 1000) : null,
                Cover = cover,
                Lyrics = EmbeddedLyrics.From(track.Lyrics) ?? ""
            };
        }
        catch (Exception)
        {
            // 文件损坏 / 格式不可解析：返回 null，由调用方记入 failed
            return null;
        }
    }
}
