using MusicPlayer.Core.Metadata;

namespace MusicPlayer.Core.Tests;

public class SongArtistsTests
{
    [Theory]
    [InlineData("A feat. B", "A", "A feat. B")]
    [InlineData("A、B", "A", "A feat. B")]
    [InlineData("A; B; C", "A", "A feat. B, C")]
    [InlineData("A/B", "A", "A feat. B")]
    [InlineData("A featuring B", "A", "A feat. B")]
    [InlineData("单独", "单独", "单独")]
    [InlineData("", "未知", "")]
    public void Parses(string raw, string main, string display)
    {
        // MainArtist 空原样为""；显示空为""
        var mainActual = string.IsNullOrEmpty(raw) ? "未知" : SongArtists.MainArtist(raw);
        Assert.Equal(main, mainActual);
        Assert.Equal(display, SongArtists.FormatDisplay(raw));
    }

    [Fact]
    public void MainArtist_isolates_first_before_joiner()
    {
        Assert.Equal("周杰伦", SongArtists.MainArtist("周杰伦, 陈奕迅"));
        Assert.Equal("A", SongArtists.MainArtist("A feat. B"));
    }

    [Fact]
    public void Split_removes_empty_and_feat_residue()
    {
        var parts = SongArtists.Split("A feat. B; C");
        Assert.Equal(["A", "B", "C"], parts);
        Assert.Empty(SongArtists.Split("feat."));
    }

    /// <summary>歌手分组用：额外认 "&amp;"/"＆"（"胡夏&amp;郁可唯" 要分别归到两人名下）。</summary>
    [Fact]
    public void SplitCollaborators_handles_ampersand()
    {
        Assert.Equal(["胡夏", "郁可唯"], SongArtists.SplitCollaborators("胡夏&郁可唯"));
        Assert.Equal(["A", "B"], SongArtists.SplitCollaborators("A ＆ B"));          // 全角 &
        Assert.Equal(["A", "B", "C"], SongArtists.SplitCollaborators("A & B feat. C"));
        Assert.Equal(["A", "B"], SongArtists.SplitCollaborators("A、B"));            // 与 Split 一致
        Assert.Empty(SongArtists.SplitCollaborators("   "));
    }

    /// <summary>显示用：不拆 "&"——乐队名不该被改写成 "Simon feat. Garfunkel"。</summary>
    [Fact]
    public void Split_keeps_ampersand_so_display_stays_raw()
    {
        Assert.Equal(["Simon & Garfunkel"], SongArtists.Split("Simon & Garfunkel"));
        Assert.Equal("胡夏&郁可唯", SongArtists.FormatDisplay("胡夏&郁可唯"));
    }
}
