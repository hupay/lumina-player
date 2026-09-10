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
                // 内嵌歌词：MediaMetadataRetriever 无歌词元数据键（无 METADATA_KEY_LYRICS），Android 直扫暂读不到；
                // 桌面(ATL)读到的内嵌歌词经 LAN 同步 lyrics 表带过来后 Android 即可展示（见 产品一致性/功能说明 备注）。
                // 将来 Android 直读内嵌歌词需自解析 SAF 流中的标签（ID3 USLT / Vorbis LYRICS / M4A ©lyr）。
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
