using System.Text.Json;
using System.Text.Json.Serialization;

namespace MusicPlayer.Core.Online;

public sealed class LrclibResponse
{
    [JsonPropertyName("syncedLyrics")]
    public string? SyncedLyrics { get; set; }
    [JsonPropertyName("plainLyrics")]
    public string? PlainLyrics { get; set; }
    [JsonPropertyName("trackName")]
    public string? TrackName { get; set; }
    [JsonPropertyName("artistName")]
    public string? ArtistName { get; set; }
}

/// <summary>LRCLib（lrclib.net，免 key）同步歌词客户端。无硬性限流，按 1 请求/秒克制使用。</summary>
public sealed class LrclibClient(HttpClient http, AsyncRateLimiter? rateLimiter = null)
{
    /// <summary>礼貌间隔：1 请求/秒。</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(1);

    private readonly AsyncRateLimiter _limiter = rateLimiter ?? new AsyncRateLimiter(DefaultInterval);

    public async Task<string?> GetSyncedLyricsAsync(string artist, string title, CancellationToken ct = default)
    {
        await _limiter.WaitAsync(ct);
        var a = Uri.EscapeDataString(artist);
        var t = Uri.EscapeDataString(title);
        var url = $"https://lrclib.net/api/get?artist_name={a}&track_name={t}";

        using var response = await http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null; // 404 = 无该曲歌词
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var data = await JsonSerializer.DeserializeAsync(stream, OnlineJsonContext.Default.LrclibResponse, ct);
        if (!string.IsNullOrWhiteSpace(data?.SyncedLyrics))
        {
            return data.SyncedLyrics;
        }
        return string.IsNullOrWhiteSpace(data?.PlainLyrics) ? null : data.PlainLyrics;
    }
}
