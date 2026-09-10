using System.Text;
using ATL;

namespace MusicPlayer.Core.Metadata;

/// <summary>
/// 把标签读到的内嵌歌词归一为单段可入库文本（纯逻辑，可单测）。
/// 规则：优先第一段非同步文本（USLT/Lyrics3/Vorbis LYRICS 等）；否则由同步短语生成 LRC 行文本。
/// </summary>
public static class EmbeddedLyrics
{
    /// <summary>从 ATL 歌词列表取文本；无任何歌词返回 null。</summary>
    public static string? From(IEnumerable<LyricsInfo>? entries)
    {
        if (entries is null)
        {
            return null;
        }

        string? syncedLrc = null;
        foreach (var entry in entries)
        {
            if (!string.IsNullOrWhiteSpace(entry.UnsynchronizedLyrics))
            {
                return Normalize(entry.UnsynchronizedLyrics);
            }

            if (syncedLrc is null && entry.SynchronizedLyrics is { Count: > 0 })
            {
                syncedLrc = FormatLrc(entry.SynchronizedLyrics.Select(p => (p.TimestampStart, p.Text)));
            }
        }
        return syncedLrc;
    }

    /// <summary>清洗为单段文本：空内容返回 null；CRLF 归一为 LF 并去首尾空白。</summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }
        return raw.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
    }

    /// <summary>时间短语 → LRC 行文本 <c>[mm:ss.xx]text</c>（按时间升序，去空行）。与 Lyrics.LrcParser 的解析格式兼容。</summary>
    public static string FormatLrc(IEnumerable<(int StartMs, string Text)> phrases)
    {
        var sb = new StringBuilder();
        foreach (var (startMs, text) in phrases.OrderBy(p => p.StartMs))
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }
            var ts = TimeSpan.FromMilliseconds(startMs);
            sb.Append('[')
              .Append(((int)ts.TotalMinutes).ToString("00")).Append(':')
              .Append(ts.Seconds.ToString("00")).Append('.')
              .Append((ts.Milliseconds / 10).ToString("00")).Append(']')
              .Append(text.Trim()).Append('\n');
        }
        return sb.Length == 0 ? "" : sb.ToString();
    }
}
