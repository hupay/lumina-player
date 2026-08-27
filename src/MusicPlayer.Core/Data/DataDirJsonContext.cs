using System.Text.Json.Serialization;

namespace MusicPlayer.Core.Data;

[JsonSerializable(typeof(DataDirConfig))]
public sealed partial class DataDirJsonContext : JsonSerializerContext;
