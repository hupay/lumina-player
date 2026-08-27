using System.Security.Cryptography;
using System.Text;

namespace MusicPlayer.Core.Models;

/// <summary>跨端内容标识：path+size+mtime 哈希。两端对"同一首歌"得到相同 key，是同步/去重/备份关联的地基。</summary>
public static class AudioKeyGen
{
    public static string Compute(string path, long size, DateTime modifiedUtc)
    {
        var raw = $"{Path.GetFileName(path)}|{size}|{modifiedUtc.Ticks}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes)[..24];
    }
}
