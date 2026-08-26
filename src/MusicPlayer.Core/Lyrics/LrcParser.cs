using System.Text.RegularExpressions;

namespace MusicPlayer.Core.Lyrics;

public sealed record LrcLine(TimeSpan Time, string Text);

/// <summary>LRC 歌词解析与定位（纯逻辑，可单测）。</summary>
public static class LrcParser
{
    private static readonly Regex TimestampRegex =
        new(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);

    /// <summary>解析 LRC 文本为按时间升序的歌词行。</summary>
    public static IReadOnlyList<LrcLine> Parse(string lrc)
    {
        var result = new List<LrcLine>();
        if (string.IsNullOrWhiteSpace(lrc))
        {
            return result;
        }

        foreach (var rawLine in lrc.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var matches = TimestampRegex.Matches(line);
            if (matches.Count == 0)
            {
                continue;
            }

            var text = TimestampRegex.Replace(line, "").Trim();
            foreach (Match match in matches)
            {
                var minutes = int.Parse(match.Groups[1].Value);
                var seconds = int.Parse(match.Groups[2].Value);
                var hasFraction = match.Groups[3].Success;
                var fraction = hasFraction ? int.Parse(match.Groups[3].Value) : 0;
                var divisor = hasFraction ? (int)Math.Pow(10, match.Groups[3].Value.Length) : 1;
                var time = TimeSpan.FromSeconds(minutes * 60 + seconds + (double)fraction / divisor);
                result.Add(new LrcLine(time, text));
            }
        }

        result.Sort((a, b) => a.Time.CompareTo(b.Time));
        return result;
    }

    /// <summary>返回 position 时刻应显示的最后一行歌词下标；无则 -1。</summary>
    public static int FindLineAt(IReadOnlyList<LrcLine> lines, TimeSpan position)
    {
        if (lines.Count == 0)
        {
            return -1;
        }

        var lo = 0;
        var hi = lines.Count - 1;
        var found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (lines[mid].Time <= position)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return found;
    }
}
