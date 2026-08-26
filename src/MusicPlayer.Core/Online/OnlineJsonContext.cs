using System.Text.Json.Serialization;

namespace MusicPlayer.Core.Online;

/// <summary>在线接口响应的 System.Text.Json 源生成上下文（AOT 安全）。</summary>
[JsonSerializable(typeof(ItunesSearchResponse))]
[JsonSerializable(typeof(ItunesTrack))]
[JsonSerializable(typeof(MbRecordingSearch))]
[JsonSerializable(typeof(MbRecording))]
[JsonSerializable(typeof(MbRelease))]
[JsonSerializable(typeof(LrclibResponse))]
public sealed partial class OnlineJsonContext : JsonSerializerContext;
