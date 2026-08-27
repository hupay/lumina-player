using Avalonia.Media.Imaging;
using MusicPlayer.Core.Data;

namespace MusicPlayer.ViewModels;

/// <summary>封面字节 → Bitmap 的进程内缓存。</summary>
public sealed class CoverLoader(CoverRepo covers)
{
    private readonly Dictionary<long, Bitmap?> _cache = [];

    public Bitmap? Get(long songId)
    {
        if (_cache.TryGetValue(songId, out var bitmap))
        {
            return bitmap;
        }

        var path = covers.Get(songId);
        if (path is null)
        {
            return null; // 不缓存"无封面"，封面后续出现时可读到
        }
        bitmap = new Bitmap(path);
        _cache[songId] = bitmap;
        return bitmap;
    }

    public void Invalidate(long songId) => _cache.Remove(songId);

    public void Clear() => _cache.Clear();
}

public static class TimeFormat
{
    public static string Format(TimeSpan t)
        => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    public static string Format(int? milliseconds)
        => milliseconds is { } ms ? Format(TimeSpan.FromMilliseconds(ms)) : "--:--";
}
