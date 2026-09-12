namespace MusicPlayer.Core.IO;

/// <summary>
/// 路径归属判断：某条歌曲记录的文件路径是否落在某个（已注册扫描）目录之下。
/// Windows 为真实路径、Android 为 content:// URI，两者都按"前缀 + 分隔符"判定：
/// SAF 文档 URI（<c>…/tree/primary%3ADownload/document/…</c>）确实以树 URI（<c>…/tree/primary%3ADownload</c>）为前缀。
/// 扫描器与"清理重复"的保留优先级共用本判断，避免两处前缀逻辑分叉。
/// </summary>
public static class PathScope
{
    /// <summary>path 是否位于 folder 之下（含 folder 自身）。folder 为空返回 false。</summary>
    public static bool IsUnder(string path, string folder)
    {
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(folder)) return false;
        var basePath = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return path.Equals(basePath, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(basePath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>path 是否位于 folders 中任意一个之下。</summary>
    public static bool IsUnderAny(string path, IEnumerable<string> folders)
    {
        foreach (var folder in folders)
        {
            if (IsUnder(path, folder)) return true;
        }
        return false;
    }
}
