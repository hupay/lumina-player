using System.Text.Json.Serialization;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Data;

/// <summary>System.Text.Json 源生成上下文（AOT 安全）。新增需要序列化的类型在此登记。</summary>
[JsonSerializable(typeof(PlaybackSettings))]
public sealed partial class AppJsonContext : JsonSerializerContext;

/// <summary>播放相关设置，持久化到 settings 表 "playback" 键。</summary>
public sealed class PlaybackSettings
{
    public float Volume { get; set; } = 0.8f;
    public RepeatMode RepeatMode { get; set; } = RepeatMode.All;
    public ShuffleMode ShuffleMode { get; set; } = ShuffleMode.Off;
    public bool EnableOnlineEnrichment { get; set; } = true;
    public string? LastPlaylistName { get; set; }

    /// <summary>5 段均衡器增益（dB），对应 60/230/910/3600/14000 Hz。</summary>
    public float[] EqGains { get; set; } = new float[5];

    /// <summary>主题点缀色（hex）。</summary>
    public string AccentColor { get; set; } = "#C9A96A";

    /// <summary>背景模式：none / cover（跟随当前歌曲封面）/ custom（自定义图片）。</summary>
    public string BackgroundMode { get; set; } = "cover";

    /// <summary>自定义背景图路径（BackgroundMode=custom 时使用）。</summary>
    public string? BackgroundPath { get; set; }

    // ============ 播放历史（重开接续） ============
    /// <summary>上次播放队列来源：all / album / artist / playlist。</summary>
    public string LastQueueKind { get; set; } = "all";
    public string? LastQueueArg { get; set; }
    public long LastSongId { get; set; }
    public long LastPositionMs { get; set; }
}
