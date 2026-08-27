using MusicPlayer.Core.Metadata;

namespace MusicPlayer.Core.Tests;

public class MetaFieldParserTests
{
    [Theory]
    [InlineData("2024", 2024)]
    [InlineData("2024-05-01", 2024)]
    [InlineData("2024/05/01", 2024)]
    public void ParseYear_accepts_year_or_date(string value, int expected)
        => Assert.Equal(expected, MetaFieldParser.ParseYear(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("unknown")]
    [InlineData("099")]   // 不足 4 位
    [InlineData("99999")] // 超界
    public void ParseYear_returns_null_for_invalid(string? value)
        => Assert.Null(MetaFieldParser.ParseYear(value));

    [Theory]
    [InlineData("3", 3)]
    [InlineData("3/12", 3)]
    [InlineData(" 5 ", 5)]
    public void ParseTrack_accepts_track(string value, int expected)
        => Assert.Equal(expected, MetaFieldParser.ParseTrack(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/12")]
    [InlineData("0")]
    [InlineData("-3")]
    public void ParseTrack_returns_null_for_invalid(string? value)
        => Assert.Null(MetaFieldParser.ParseTrack(value));

    [Theory]
    [InlineData("120000", 120000)]
    [InlineData("1000", 1000)]
    public void ParseDurationMs_accepts_positive(string value, int expected)
        => Assert.Equal(expected, MetaFieldParser.ParseDurationMs(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    public void ParseDurationMs_returns_null_for_invalid(string? value)
        => Assert.Null(MetaFieldParser.ParseDurationMs(value));
}
