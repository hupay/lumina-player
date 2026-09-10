using System.Security.Cryptography;
using System.Text;

namespace MusicPlayer.Core.Online;

/// <summary>
/// 歌手图片：按歌手名缓存到 {artistsFolder}/{hash}.jpg（hash 规避文件名非法字符）。
/// 缺失时用 iTunes 搜索该歌手的首条结果封面作为歌手图兜底（近似方案，中文歌手覆盖好；限速由 <see cref="ItunesClient"/> 自带）。
/// </summary>
public sealed class ArtistImageService(ItunesClient itunes, string artistsFolder, TimeSpan? failureCooldown = null)
{
    private static readonly TimeSpan DefaultFailureCooldown = TimeSpan.FromMinutes(2);

    private readonly Dictionary<string, string?> _cache = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>上次失败时刻：冷却期内不重试（避免撞对端限流），冷却后允许再试。</summary>
    private readonly Dictionary<string, DateTime> _failedAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan _failureCooldown = failureCooldown ?? DefaultFailureCooldown;

    public string Folder => artistsFolder;

    /// <summary>清空进程内路径缓存（「完全清空媒体库」删掉歌手图文件后调用，否则会一直返回已失效的路径）。</summary>
    public void ClearCache()
    {
        _cache.Clear();
        _failedAt.Clear();
    }

    /// <summary>返回本地已缓存的歌手图路径；无则 null。</summary>
    public string? GetLocalPath(string artist)
    {
        if (_cache.TryGetValue(artist, out var cached))
        {
            return cached;
        }
        var path = BuildPath(artist);
        var exists = File.Exists(path);
        _cache[artist] = exists ? path : null;
        return exists ? path : null;
    }

    /// <summary>本地没有则在线拉取并缓存；返回路径（失败 null）。失败只记冷却时间，**不永久缓存"无图"**，冷却后可再试。</summary>
    public async Task<string?> FetchAsync(string artist, CancellationToken ct = default)
    {
        if (GetLocalPath(artist) is { } existing)
        {
            return existing;
        }

        if (_failedAt.TryGetValue(artist, out var failedAt) && DateTime.UtcNow - failedAt < _failureCooldown)
        {
            return null;   // 冷却中：避免同一歌手反复请求（曾经永久缓存失败，导致"图永远不出现"）
        }

        try
        {
            var track = await itunes.SearchAsync(artist, "", ct);
            if (track?.ArtworkUrl100 is { } url)
            {
                var bytes = await itunes.DownloadArtworkAsync(url, ct);
                if (bytes is { Length: > 0 })
                {
                    Directory.CreateDirectory(artistsFolder);
                    var path = BuildPath(artist);
                    File.WriteAllBytes(path, bytes);
                    _cache[artist] = path;
                    _failedAt.Remove(artist);
                    return path;
                }
            }
        }
        catch
        {
            // 网络失败：落到下面记冷却时间
        }

        _failedAt[artist] = DateTime.UtcNow;
        return null;
    }

    private string BuildPath(string artist)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(artist)))[..16];
        return Path.Combine(artistsFolder, $"{hash}.jpg");
    }
}
