using Avalonia.Media.Imaging;
using MusicPlayer.Core.Common;
using MusicPlayer.Core.Data;

namespace MusicPlayer.ViewModels;

/// <summary>
/// 封面字节 → Bitmap 的进程内缓存。
/// <para>两条约束（都是内存实测出来的）：</para>
/// <list type="bullet">
/// <item><b>有容量上限（LRU）</b>：封面曾被无限缓存，专辑墙一铺开就把整库封面原图永久留在内存里
/// （实测 60 张 1200×1200 常驻 +332MB，GC 回收不掉）。</item>
/// <item><b>按显示宽度降采样解码</b>：卡片/唱片位最大也只用得到几百像素，按原图解码纯属浪费
/// （1200×1200 解码后 5.5MB/张，降到 512px 只要约 1MB）。</item>
/// </list>
/// 被淘汰的条目不主动 <c>Dispose</c>：它可能仍被某个控件/绑定引用着，交由 GC 在无人引用时回收更安全。
/// </summary>
public sealed class CoverLoader(CoverRepo covers, int capacity = 48, int decodeWidth = 512)
{
    private readonly LruCache<long, Bitmap> _cache = new(capacity);

    public Bitmap? Get(long songId)
    {
        if (_cache.TryGet(songId, out var cached))
        {
            return cached;
        }

        var path = covers.Get(songId);
        if (path is null)
        {
            return null; // 不缓存"无封面"，封面后续出现时可读到
        }

        var bitmap = BitmapDecoding.Load(path, decodeWidth);
        _cache.Set(songId, bitmap);
        return bitmap;
    }

    public void Invalidate(long songId) => _cache.Remove(songId);

    public void Clear() => _cache.Clear();
}

/// <summary>位图解码辅助：按最大宽度解码，避免大图整张进内存。</summary>
internal static class BitmapDecoding
{
    public static Bitmap Load(string path, int maxWidth)
    {
        using var stream = File.OpenRead(path);
        return Bitmap.DecodeToWidth(stream, maxWidth);
    }
}

public static class TimeFormat
{
    public static string Format(TimeSpan t)
        => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    public static string Format(int? milliseconds)
        => milliseconds is { } ms ? Format(TimeSpan.FromMilliseconds(ms)) : "--:--";
}
