namespace MusicPlayer.Core.Metadata;

/// <summary>元数据字段的纯解析（年份/音轨/时长），供各平台标签读取器复用并单测。</summary>
public static class MetaFieldParser
{
    /// <summary>解析年份：接受 "2024" 或 "2024-05-01"（取前 4 位数字），越界返回 null。</summary>
    public static int? ParseYear(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var digits = new string(value.Where(char.IsDigit).Take(4).ToArray());
        return digits.Length == 4 && int.TryParse(digits, out var year) && year is >= 1000 and <= 2100
            ? year
            : null;
    }

    /// <summary>解析音轨号：接受 "3" 或 "3/12"（取 "/" 前部分），非正数返回 null。</summary>
    public static int? ParseTrack(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var part = value.Split('/')[0].Trim();
        return int.TryParse(part, out var track) && track > 0 ? track : null;
    }

    /// <summary>解析时长（毫秒字符串），非正数返回 null。</summary>
    public static int? ParseDurationMs(string? value)
        => int.TryParse(value, out var ms) && ms > 0 ? ms : null;
}
