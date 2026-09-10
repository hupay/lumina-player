using System.Text.Json;
using System.Text.Json.Serialization;

namespace MusicPlayer.Core.Online;

public sealed class ItunesSearchResponse
{
    [JsonPropertyName("resultCount")]
    public int ResultCount { get; set; }
    [JsonPropertyName("results")]
    public List<ItunesTrack>? Results { get; set; }
}

public sealed class ItunesTrack
{
    [JsonPropertyName("trackName")]
    public string? TrackName { get; set; }
    [JsonPropertyName("artistName")]
    public string? ArtistName { get; set; }
    [JsonPropertyName("collectionName")]
    public string? CollectionName { get; set; }
    [JsonPropertyName("artworkUrl100")]
    public string? ArtworkUrl100 { get; set; }
    [JsonPropertyName("trackTimeMillis")]
    public int? TrackTimeMillis { get; set; }
}

/// <summary>
/// iTunes Search API 客户端（免 key，Apple 中国曲库中文覆盖好）。
/// 按「歌手+歌名」查单曲，取 artworkUrl100 换 600px 高清封面。
/// </summary>
public sealed class ItunesClient(HttpClient http, AsyncRateLimiter? rateLimiter = null)
{
    /// <summary>Apple 文档：Search API 约 20 次/分钟，超限返回 403/响应变慢 → 默认保守 3s/次（=20/min）。</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(3);

    private readonly AsyncRateLimiter _limiter = rateLimiter ?? new AsyncRateLimiter(DefaultInterval);

    public async Task<ItunesTrack?> SearchAsync(string artist, string title, CancellationToken ct = default)
    {
        await _limiter.WaitAsync(ct);   // 自限速：不把限流责任推给调用方
        var query = Uri.EscapeDataString($"{artist} {title}");
        // 地区用 TW：**中国大陆区 iTunes Store 已无音乐内容**，`country=CN` 的单曲搜索恒返回 0 条
        // （歌手图永远拉不到、在线封面 iTunes 主路径也全废，只剩 MusicBrainz 兜底）。
        // 实测 TW 对华语（含周杰伦等默认美国区搜不到的）与欧美内容命中最好；默认不带 country 等于美国区，会漏华语。
        var url = $"https://itunes.apple.com/search?term={query}&entity=song&limit=1&country=TW";

        using var response = await http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var data = await JsonSerializer.DeserializeAsync(stream, OnlineJsonContext.Default.ItunesSearchResponse, ct);
        return data?.Results?.FirstOrDefault();
    }

    /// <summary>把 100x100 封面替换为 600x600 并下载字节。</summary>
    public async Task<byte[]?> DownloadArtworkAsync(string artworkUrl100, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(artworkUrl100))
        {
            return null;
        }

        var highRes = artworkUrl100.Replace("100x100", "600x600");
        using var response = await http.GetAsync(highRes, ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct) : null;
    }
}
