using System.Text.Json.Serialization;

namespace MusicPlayer.Core.Online;

// 局域网同步 DTO（Web API / 对端交换用）
/// <summary>对端设备信息（/hello 或发现后获取，展示"已连接：名称(ip)"）。</summary>
public sealed class LanPeerInfo
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("ip")] public string Ip { get; set; } = "";
    [JsonPropertyName("port")] public int Port { get; set; }
    [JsonPropertyName("platform")] public string Platform { get; set; } = "PC";
}

public sealed class LanSongDto
{
    [JsonPropertyName("audioKey")] public string AudioKey { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("artist")] public string Artist { get; set; } = "";
    [JsonPropertyName("album")] public string Album { get; set; } = "";
    [JsonPropertyName("sizeBytes")] public long SizeBytes { get; set; }
    /// <summary>时长（毫秒）。可空：旧版对端不发该字段时不写库，避免把已知时长覆盖成 0。</summary>
    [JsonPropertyName("durationMs")] public int? DurationMs { get; set; }
    /// <summary>音频格式（如 mp3/flac），用于下载文件名用真实扩展名保存、且可被扫描器识别。</summary>
    [JsonPropertyName("format")] public string Format { get; set; } = "";
    [JsonPropertyName("hasCover")] public bool HasCover { get; set; }
    [JsonPropertyName("hasLyrics")] public bool HasLyrics { get; set; }
}

public sealed class LanPlaylistDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("audioKeys")] public List<string> AudioKeys { get; set; } = [];
}

public sealed class LanStatsDto
{
    [JsonPropertyName("songs")] public List<LanSongStatDto> Songs { get; set; } = [];
}

public sealed class LanSongStatDto
{
    [JsonPropertyName("audioKey")] public string AudioKey { get; set; } = "";
    [JsonPropertyName("playCount")] public int PlayCount { get; set; }
    [JsonPropertyName("playMs")] public long PlayMs { get; set; }
}

public sealed class LanManifestDto
{
    /// <summary>发送方设备名（手机连接时带上，供 PC 展示"已连接：名称(ip)"）。</summary>
    [JsonPropertyName("deviceName")] public string DeviceName { get; set; } = "";
    [JsonPropertyName("songs")] public List<LanSongDto> Songs { get; set; } = [];
    [JsonPropertyName("playlists")] public List<LanPlaylistDto> Playlists { get; set; } = [];
    [JsonPropertyName("stats")] public LanStatsDto Stats { get; set; } = new();
}

/// <summary>Merge 响应：返回本机缺失的 audioKey（对端需上传），并告知本机已有的（对方可拉取）。</summary>
public sealed class LanMergeResult
{
    [JsonPropertyName("missingHere")] public List<string> MissingHere { get; set; } = [];
    [JsonPropertyName("haveHere")] public List<string> HaveHere { get; set; } = [];
}

[JsonSerializable(typeof(LanManifestDto))]
[JsonSerializable(typeof(LanMergeResult))]
[JsonSerializable(typeof(LanSongDto))]
[JsonSerializable(typeof(LanPeerInfo))]
public sealed partial class LanJsonContext : JsonSerializerContext;
