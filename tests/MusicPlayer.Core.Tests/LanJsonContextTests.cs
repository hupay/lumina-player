using System.Text.Json;
using MusicPlayer.Core.Online;

namespace MusicPlayer.Core.Tests;

public class LanJsonContextTests
{
    [Fact]
    public void LanSongDto_duration_roundtrips_and_legacy_json_yields_null()
    {
        var dto = new LanSongDto { AudioKey = "c:A", Title = "T", DurationMs = 1234 };

        var json = JsonSerializer.Serialize(dto, LanJsonContext.Default.LanSongDto);
        Assert.Contains("durationMs", json);
        Assert.Equal(1234, JsonSerializer.Deserialize(json, LanJsonContext.Default.LanSongDto)!.DurationMs);

        // 旧版对端发的 JSON 没有该字段 → null（缺字段不能被当成 0 去覆盖本地已知时长）
        var legacy = JsonSerializer.Deserialize("""{"audioKey":"c:A","title":"T"}""", LanJsonContext.Default.LanSongDto);
        Assert.Null(legacy!.DurationMs);
    }
}
