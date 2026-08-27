using Android.Content;
using Android.Media;
using MusicPlayer.Core.Metadata;

namespace MusicPlayer.Android.Media;

/// <summary>
/// Android 标签读取：MediaMetadataRetriever（content:// 直读标签 + 内嵌封面）。
/// 年份/音轨/时长解析复用 <see cref="MetaFieldParser"/>（纯逻辑，可单测）。
/// </summary>
public sealed class AndroidTagReader : ITagReader
{
    private readonly Context _context;

    public AndroidTagReader(Context context) => _context = context;

    public ReadTagResult? Read(string filePath)
    {
        try
        {
            using var retriever = new MediaMetadataRetriever();
            var uri = global::Android.Net.Uri.Parse(filePath);
            retriever.SetDataSource(_context, uri);
            return new ReadTagResult
            {
                Title = Get(retriever, MetadataKey.Title),
                Artist = Get(retriever, MetadataKey.Artist),
                Album = Get(retriever, MetadataKey.Album),
                AlbumArtist = Get(retriever, MetadataKey.Albumartist),
                Genre = Get(retriever, MetadataKey.Genre),
                Year = MetaFieldParser.ParseYear(Get(retriever, MetadataKey.Date)),
                Track = MetaFieldParser.ParseTrack(Get(retriever, MetadataKey.CdTrackNumber)),
                Disc = null,
                DurationMs = MetaFieldParser.ParseDurationMs(Get(retriever, MetadataKey.Duration)),
                Cover = retriever.GetEmbeddedPicture()
            };
        }
        catch
        {
            return null; // 无法读取（权限/损坏）：扫描时计为失败
        }
    }

    private static string Get(MediaMetadataRetriever retriever, MetadataKey key)
        => retriever.ExtractMetadata(key)?.Trim() ?? "";
}
