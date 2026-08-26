using MusicPlayer.Core.Lyrics;

namespace MusicPlayer.Core.Tests;

public class LrcParserTests
{
    [Fact]
    public void Parse_single_timestamp_line()
    {
        var lines = LrcParser.Parse("[00:12.34]第一句");

        var line = Assert.Single(lines);
        Assert.Equal(TimeSpan.FromSeconds(12.34), line.Time);
        Assert.Equal("第一句", line.Text);
    }

    [Fact]
    public void Parse_minute_second_and_fraction_variants()
    {
        // LRC 标准格式 [mm:ss.xx]：xx 为秒的小数部分（百分位/千分位均可）
        var lines = LrcParser.Parse("[01:50.00]one分五十秒" + "\n" + "[00:02.5]二点五秒" + "\n" + "[00:02:50]二点五零秒");

        Assert.Equal(3, lines.Count);
        var times = lines.Select(l => l.Time).OrderBy(t => t).ToList();
        Assert.Equal(TimeSpan.FromSeconds(2.5), times[0]);   // [00:02.5] 与 [00:02:50] 均解析为 2.5 秒
        Assert.Equal(TimeSpan.FromSeconds(2.5), times[1]);
        Assert.Equal(TimeSpan.FromSeconds(110), times[2]);   // [01:50.00] = 110 秒
    }

    [Fact]
    public void Parse_multiple_timestamps_on_one_line()
    {
        var lines = LrcParser.Parse("[00:10.00][00:20.00]重复");

        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Equal("重复", l.Text));
    }

    [Fact]
    public void Parse_sorts_lines_by_time()
    {
        var lines = LrcParser.Parse("[00:30.00]later" + "\n" + "[00:10.00]earlier");

        Assert.Equal(TimeSpan.FromSeconds(10), lines[0].Time);
        Assert.Equal(TimeSpan.FromSeconds(30), lines[1].Time);
    }

    [Fact]
    public void Parse_ignores_non_timestamp_lines()
    {
        var lines = LrcParser.Parse("[ti:标题]" + "\n" + "[ar:歌手]" + "\n" + "[00:12.00]正文");

        Assert.Single(lines);
        Assert.Equal("正文", lines[0].Text);
    }

    [Fact]
    public void Parse_empty_or_null_returns_empty()
    {
        Assert.Empty(LrcParser.Parse(""));
        Assert.Empty(LrcParser.Parse("   "));
    }

    [Fact]
    public void FindLineAt_returns_last_line_not_after_position()
    {
        var lines = LrcParser.Parse("[00:10.00]a" + "\n" + "[00:20.00]b" + "\n" + "[00:30.00]c");

        Assert.Equal(-1, LrcParser.FindLineAt(lines, TimeSpan.Zero));
        Assert.Equal(0, LrcParser.FindLineAt(lines, TimeSpan.FromSeconds(15)));
        Assert.Equal(1, LrcParser.FindLineAt(lines, TimeSpan.FromSeconds(25)));
        Assert.Equal(2, LrcParser.FindLineAt(lines, TimeSpan.FromSeconds(99)));
    }
}
