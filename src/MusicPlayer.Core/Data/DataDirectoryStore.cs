using System.Text.Json;

namespace MusicPlayer.Core.Data;

public sealed class DataDirConfig
{
    public string DataDirectory { get; set; } = "";
}

/// <summary>
/// 数据目录管理：默认 %LOCALAPPDATA%\MusicPlayer，可用独立 config.json 重定向（防 C 盘满）。
/// 迁移：把 DB/封面/歌手图复制到新目录并更新 config.json。
/// </summary>
public static class DataDirectoryStore
{
    private static string ConfigPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MusicPlayer", "config.json");

    public static string DefaultDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MusicPlayer");

    /// <summary>当前生效的数据目录（读 config.json；无则默认）。</summary>
    public static string GetDataDir()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var cfg = JsonSerializer.Deserialize(File.ReadAllText(ConfigPath), DataDirJsonContext.Default.DataDirConfig);
                if (cfg?.DataDirectory is { Length: > 0 } dir && Directory.Exists(dir))
                {
                    return dir;
                }
            }
        }
        catch
        {
            // 配置损坏则回退默认目录
        }
        return DefaultDataDir;
    }

    /// <summary>把数据目录迁移到 newDir：复制 DB/封面/歌手图，并写入 config.json。</summary>
    public static void MigrateTo(string newDir)
    {
        var src = GetDataDir();
        Directory.CreateDirectory(newDir);

        // 数据库文件
        CopyIfExists(Path.Combine(src, "musicplayer.db"), Path.Combine(newDir, "musicplayer.db"));
        CopyIfExists(Path.Combine(src, "musicplayer.db-wal"), Path.Combine(newDir, "musicplayer.db-wal"));
        CopyIfExists(Path.Combine(src, "musicplayer.db-shm"), Path.Combine(newDir, "musicplayer.db-shm"));

        // 封面 / 歌手图目录
        CopyDirIfExists(Path.Combine(src, "covers"), Path.Combine(newDir, "covers"));
        CopyDirIfExists(Path.Combine(src, "artists"), Path.Combine(newDir, "artists"));

        // 写入新目录配置（下次启动生效）
        var config = new DataDirConfig { DataDirectory = newDir };
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(config, DataDirJsonContext.Default.DataDirConfig));
    }

    private static void CopyIfExists(string src, string dst)
    {
        if (File.Exists(src))
        {
            File.Copy(src, dst, overwrite: true);
        }
    }

    private static void CopyDirIfExists(string src, string dst)
    {
        if (!Directory.Exists(src))
        {
            return;
        }
        Directory.CreateDirectory(dst);
        foreach (var file in Directory.EnumerateFiles(src))
        {
            File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), overwrite: true);
        }
    }
}
