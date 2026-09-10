using ATL;
using MusicPlayer.Core.Lyrics;
using MusicPlayer.Core.Metadata;

namespace MusicPlayer.Core.Tests;

public class EmbeddedLyricsTests
{
    [Fact]
    public void From_prefers_unsynchronized_text()
    {
        var entries = new[]
        {
            new LyricsInfo { UnsynchronizedLyrics = "第一行\n第二行" },
            new LyricsInfo { SynchronizedLyrics = [new LyricsInfo.LyricsPhrase(100, "带时间")] }
        };

        Assert.Equal("第一行\n第二行", EmbeddedLyrics.From(entries));
    }

    [Fact]
    public void From_generates_lrc_lines_from_synced_phrases()
    {
        var entries = new[]
        {
            new LyricsInfo { SynchronizedLyrics = [new LyricsInfo.LyricsPhrase(65000, "后"), new LyricsInfo.LyricsPhrase(1000, "先")] }
        };

        // 按时间升序、格式化为 LrcParser 兼容的 [mm:ss.xx]
        Assert.Equal("[00:01.00]先\n[01:05.00]后\n", EmbeddedLyrics.From(entries));
    }

    [Fact]
    public void From_returns_null_when_no_lyrics()
    {
        Assert.Null(EmbeddedLyrics.From(null));
        Assert.Null(EmbeddedLyrics.From([new LyricsInfo()]));
    }

    [Fact]
    public void Normalize_merges_newlines_and_trims()
    {
        Assert.Equal("a\nb", EmbeddedLyrics.Normalize("  a\r\nb\r\n "));
        Assert.Null(EmbeddedLyrics.Normalize("  \n  "));
        Assert.Null(EmbeddedLyrics.Normalize(null));
    }

    [Fact]
    public void FormatLrc_sorts_and_skips_blank_lines()
    {
        var text = EmbeddedLyrics.FormatLrc([(2000, "b"), (1000, "a"), (1500, "   ")]);

        Assert.Equal("[00:01.00]a\n[00:02.00]b\n", text);
    }

    /// <summary>带时间轴的内嵌歌词（正文自带 [mm:ss]）导入后应能被解析成时间轴歌词并逐行定位/seek。</summary>
    [Fact]
    public void Timed_unsynchronized_text_roundtrips_to_LrcParser()
    {
        var entries = new[]
        {
            new LyricsInfo { UnsynchronizedLyrics = "[00:01.00]第一句\r\n[00:05.50]第二句" }
        };

        var text = EmbeddedLyrics.From(entries);
        Assert.Equal("[00:01.00]第一句\n[00:05.50]第二句", text);

        var lines = LrcParser.Parse(text!);
        Assert.Equal(2, lines.Count);
        Assert.Equal(TimeSpan.FromSeconds(1), lines[0].Time);
        Assert.Equal(TimeSpan.FromSeconds(5.5), lines[1].Time);
        Assert.Equal("第二句", lines[1].Text);
        Assert.Equal(1, LrcParser.FindLineAt(lines, TimeSpan.FromSeconds(6))); // 能定位到行 → 高亮/点击 seek 可用
    }
}
