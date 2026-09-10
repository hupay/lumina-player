namespace MusicPlayer.Core.Data;

/// <summary>
/// 封面文件存储：`{coversFolder}/{songId}.jpg|png`。以歌曲 id 命名——
/// 唯一稳定、无需清洗文件名（歌手/歌名可能含 Windows 非法字符）、元数据变更不影响映射。
/// </summary>
public sealed class CoverRepo(string coversFolder)
{
    public string Folder => coversFolder;

    /// <summary>返回封面文件路径；无封面返回 null。</summary>
    public string? Get(long songId)
    {
        foreach (var ext in new[] { ".jpg", ".png" })
        {
            var path = Path.Combine(coversFolder, $"{songId}{ext}");
            if (File.Exists(path))
            {
                return path;
            }
        }
        return null;
    }

    /// <summary>写入封面文件；自动识别 JPEG/PNG 扩展名，并清理旧扩展名残留。</summary>
    /// <summary>封面保存后触发（songId），供 UI 刷新。</summary>
    public event Action<long>? CoverSaved;

    /// <summary>写入封面文件；自动识别 JPEG/PNG 扩展名，并清理旧扩展名残留。
    /// <paramref name="notify"/>：批量后台扫描传 false，避免逐首触发 CoverSaved 让 UI 反复全表刷新（调用方扫完统一刷新）。</summary>
    public void Save(long songId, byte[] bytes, bool notify = true)
    {
        Directory.CreateDirectory(coversFolder);
        var ext = DetectExtension(bytes);
        var path = Path.Combine(coversFolder, $"{songId}{ext}");
        File.WriteAllBytes(path, bytes);

        var otherExt = ext == ".jpg" ? ".png" : ".jpg";
        var stale = Path.Combine(coversFolder, $"{songId}{otherExt}");
        if (File.Exists(stale))
        {
            File.Delete(stale);
        }

        if (notify)
        {
            CoverSaved?.Invoke(songId);
        }
    }

    public void Delete(long songId)
    {
        if (Get(songId) is { } path)
        {
            File.Delete(path);
        }
    }

    private static string DetectExtension(byte[] bytes)
    {
        if (bytes.Length > 3 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return ".png";
        }
        return ".jpg";
    }
}
