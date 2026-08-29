using System.Security.Cryptography;
using System.Text;

namespace MusicPlayer.Core.Models;

/// <summary>
/// 跨端内容标识。近期已改为"内容 hash"（前缀 c: + 内容 SHA-256 全量），
/// 同一首歌无论在哪台设备/路径都得到相同 key，是同步/去重/备份关联的地基，杜绝跨端路径不一致导致的重复。
/// </summary>
public static class AudioKeyGen
{
    /// <summary>依据文件内容生成跨端一致的 audioKey（c: + 内容 SHA-256）。</summary>
    public static string FromContent(byte[] content)
        => "c:" + Convert.ToHexString(SHA256.HashData(content));

    /// <summary>旧版（path+size+mtime）key：仅用于识别/回退旧数据，新的走 <see cref="FromContent"/>。</summary>
    public static string Compute(string path, long size, DateTime modifiedUtc)
    {
        var raw = $"{Path.GetFileName(path)}|{size}|{modifiedUtc.Ticks}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes)[..24];
    }
}
