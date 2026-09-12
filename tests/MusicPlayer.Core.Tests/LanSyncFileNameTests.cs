using MusicPlayer.Core.Online;

namespace MusicPlayer.Core.Tests;

/// <summary>
/// 同步落盘文件名的安全性：audio_key 形如 "c:&lt;64 位十六进制&gt;"，冒号在 Windows 上会被当成盘符分隔符——
/// <c>Path.Combine(dir, "c:AB….mp3")</c> 因第二段 IsPathRooted 为真而**丢弃 dir**，文件会写到进程当前工作目录。
/// </summary>
public class LanSyncFileNameTests
{
    [Fact]
    public void ToFileName_with_content_key_is_not_rooted_and_keeps_directory()
    {
        var name = LanSyncProtocol.ToFileName("c:" + new string('A', 64), "mp3");

        Assert.False(Path.IsPathRooted(name)); // 关键：带 "c:" 的原始 key 会被判为 rooted（drive-relative）
        Assert.DoesNotContain(':', name);
        Assert.EndsWith(".mp3", name);

        var full = Path.Combine(@"C:\data\sync", name);
        Assert.StartsWith(@"C:\data\sync", full); // 目录没被丢弃
    }

    [Fact]
    public void ToFileName_sanitizes_peer_supplied_segments()
    {
        // 对端下发的 key / format 不可信：分隔符必须去掉，防 "../" 目录穿越
        var name = LanSyncProtocol.ToFileName("a/b\\c", "fl/ac");

        Assert.DoesNotContain('/', name);
        Assert.DoesNotContain('\\', name);
        Assert.Equal("abc.flac", name);
        Assert.Equal("audio.audio", LanSyncProtocol.ToFileName("", "")); // 空 → 兜底
    }
}
