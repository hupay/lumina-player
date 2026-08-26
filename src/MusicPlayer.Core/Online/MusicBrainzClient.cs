using System.Text.Json;
using System.Text.Json.Serialization;

namespace MusicPlayer.Core.Online;

public sealed class MbRecordingSearch
{
    [JsonPropertyName("recordings")]
    public List<MbRecording>? Recordings { get; set; }
}

public sealed class MbRecording
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }
    [JsonPropertyName("releases")]
    public List<MbRelease>? Releases { get; set; }
}

public sealed class MbRelease
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }
}

/// <summary>
/// MusicBrainz + Cover Art Archive 兜底客户端（iTunes 无结果时使用）。
/// 注意：MusicBrainz 要求设置 User-Agent（已在 HttpClient 工厂配置）。
/// </summary>
public sealed class MusicBrainzClient(HttpClient http)
{
    public async Task<string?> FindCoverUrlAsync(string artist, string title, CancellationToken ct = default)
    {
        var query = Uri.EscapeDataString($"recording:\"{title}\" AND artist:\"{artist}\"");
        var searchUrl = $"https://musicbrainz.org/ws/2/recording/?query={query}&fmt=json&limit=1";

        using var response = await http.GetAsync(searchUrl, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var data = await JsonSerializer.DeserializeAsync(stream, OnlineJsonContext.Default.MbRecordingSearch, ct);
        var releaseId = data?.Recordings?.FirstOrDefault()?.Releases?.FirstOrDefault()?.Id;
        return releaseId is null ? null : $"https://coverartarchive.org/release/{releaseId}/front-500";
    }
}
