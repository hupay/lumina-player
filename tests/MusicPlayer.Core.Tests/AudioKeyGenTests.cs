using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Tests;

public class AudioKeyGenTests
{
    [Fact]
    public void FromContent_is_path_independent_and_stable()
    {
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        var a = AudioKeyGen.FromContent(bytes);
        var b = AudioKeyGen.FromContent(bytes);

        Assert.Equal(a, b);
        Assert.StartsWith("c:", a);         // 内容 key 前缀
        Assert.Equal(2 + 64, a.Length);     // c: + 64 位 hex
    }

    [Fact]
    public void Different_content_different_key()
    {
        Assert.NotEqual(AudioKeyGen.FromContent(new byte[] { 1, 2, 3 }), AudioKeyGen.FromContent(new byte[] { 1, 2, 4 }));
    }
}
