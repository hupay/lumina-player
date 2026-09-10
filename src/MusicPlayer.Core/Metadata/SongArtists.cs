using System.Text.RegularExpressions;

namespace MusicPlayer.Core.Metadata;

/// <summary>
/// 多人歌手解析：把 "A feat. B / A、B / A;B" 等分隔为主歌手 + 其余，主歌手用于歌手分组/歌手图，
/// 显示用于展示完整。仅显示层处理，入库 Artist 保持原样（避免影响 iTunes/LRCLib 查询键）。
/// </summary>
public static class SongArtists
{
    // 用正则避免 "feat" 与 "featuring" 相互子串误切；word boundary 防 "features" 误切；非 Compiled 防 AOT 问题
    private static readonly Regex Joiner = new(
        @"\s*featuring\b|\s*feat\.|\s*feat\b|\s*、|\s*，|\s*；|\s*;|\s*/|\s*,\s*",
        RegexOptions.IgnoreCase);

    /// <summary>主歌手（第一个分隔项）；无分隔时原样。</summary>
    public static string MainArtist(string raw)
    {
        var parts = Split(raw);
        return parts.Count == 0 ? (raw ?? "").Trim() : parts[0];
    }

    /// <summary>显示串：无分隔原样；有分隔用 "A feat. B"（保留全部）。</summary>
    public static string FormatDisplay(string raw)
    {
        var parts = Split(raw);
        if (parts.Count <= 1) return raw ?? "";
        return $"{parts[0]} feat. {string.Join(", ", parts.Skip(1))}";
    }

    /// <summary>
    /// 合作者拆分（**仅用于歌手分组**）：在 <see cref="Split"/> 基础上多认 "&amp;"/"＆"，
    /// 于是 "胡夏&amp;郁可唯" 会分别归到 胡夏、郁可唯 两位歌手名下。
    /// <para>刻意与显示分开：显示串不拆 "&amp;"——乐队名（如 Simon &amp; Garfunkel）不该被改写成 "Simon feat. Garfunkel"。</para>
    /// </summary>
    public static IReadOnlyList<string> SplitCollaborators(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }
        return raw.Split(['&', '＆'], StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(Split)
            .ToList();
    }

    /// <summary>按连接词/标点拆分并清理（去空白、去空项、去纯 "feat."/"featuring" 残留）。</summary>
    public static IReadOnlyList<string> Split(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        return Joiner.Split(raw)
            .Select(p => p.Trim())
            .Where(p => p.Length > 0)
            .ToList();
    }
}
