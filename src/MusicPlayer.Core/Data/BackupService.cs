using System.IO.Compression;
using Microsoft.Data.Sqlite;

namespace MusicPlayer.Core.Data;

/// <summary>
/// 数据备份导出/导入：只打包"播放器自己的数据"（数据库 + 封面），不含音频文件。
/// 歌单引用的歌曲以"全局内容标识"关联：这里用 Song.AudioKey（path+size+mtime 哈希）作为跨端 key，
/// 为后续全局 ID / 局域网同步铺路。对端导入后按 AudioKey 匹配本地文件，匹配不到即标记缺失。
/// </summary>
public sealed class BackupService(Database db, string dataDir, SongRepo songs, PlaylistRepo playlists)
{
    /// <summary>把数据库 + 封面打包为 zip（不含音频）。</summary>
    public string Export(string zipPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(zipPath)!);

        // 用 SQLite Backup 生成完整副本（自动合并 wal，避免读取被占用的主文件）
        var copy = Path.Combine(Path.GetTempPath(), $"mp_backup_{Guid.NewGuid():N}.db");
        try
        {
            // VACUUM INTO 由 SQLite 内部生成完整独立副本（合并 wal，且无文件句柄共享问题）
            using (var conn = db.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = $"VACUUM INTO '{copy.Replace("'", "''")}'";
                cmd.ExecuteNonQuery();
            }

            using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            zip.CreateEntryFromFile(copy, "musicplayer.db");

            var coversDir = Path.Combine(dataDir, "covers");
            if (Directory.Exists(coversDir))
            {
                foreach (var file in Directory.EnumerateFiles(coversDir))
                {
                    zip.CreateEntryFromFile(file, $"covers/{Path.GetFileName(file)}");
                }
            }
            return zipPath;
        }
        finally
        {
            try { File.Delete(copy); } catch { }
        }
    }

    /// <summary>
    /// 从 zip 导入：把 zip 里的 songs 按 AudioKey 合并进本地库，歌单按名称合并，
    /// 歌单项通过 AudioKey 重新定位到本地歌曲（匹配不到则跳过该行，避免悬空引用）。
    /// </summary>
    public int Import(string zipPath)
    {
        // 用内存库读 zip 内的 db，避免污染本地
        var tempDb = Path.Combine(Path.GetTempPath(), $"mp_import_{Guid.NewGuid():N}.db");
        try
        {
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var entry = zip.GetEntry("musicplayer.db");
                if (entry is null)
                {
                    return 0;
                }
                entry.ExtractToFile(tempDb, overwrite: true);
            }

            // 读取 zip 的歌曲（path + audio_key 映射）与歌单
            var importedSongs = ReadImportedSongs(tempDb);
            var importedPlaylists = ReadImportedPlaylists(tempDb);

            // 合并歌曲：按 path upsert（AudioKey 写入），记录 zip songId → 本地 songId
            var idMap = new Dictionary<long, long>();
            foreach (var s in importedSongs)
            {
                var localId = songs.Upsert(s);
                idMap[s.Id] = localId;
            }

            // 合并歌单（按名称，"歌单：xxx"），歌单项用 zip songId → 本地 songId，找不到则跳过
            foreach (var (name, items) in importedPlaylists)
            {
                var existing = playlists.All().FirstOrDefault(p => p.Name == name);
                var playlistId = existing?.Id ?? playlists.Create(name);
                foreach (var zipSongId in items)
                {
                    if (idMap.TryGetValue(zipSongId, out var localSongId))
                    {
                        playlists.AddSong(playlistId, localSongId);
                    }
                }
            }

            return importedSongs.Count;
        }
        finally
        {
            try { File.Delete(tempDb); } catch { }
        }
    }

    private IReadOnlyList<Models.Song> ReadImportedSongs(string tempDb)
    {
        // 读取 zip 内 songs 表（含 AudioKey）
        var cs = new SqliteConnectionStringBuilder("Data Source=" + tempDb).ToString();
        var list = new List<Models.Song>();
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection(cs);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,path,title,artist,album,album_artist,genre,audio_key FROM songs";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Models.Song
            {
                Id = r.GetInt64(0),
                FilePath = r.GetString(1),
                Title = r.GetString(2),
                Artist = r.GetString(3),
                Album = r.GetString(4),
                AlbumArtist = r.GetString(5),
                Genre = r.GetString(6),
                AudioKey = r.IsDBNull(7) ? "" : r.GetString(7)
            });
        }
        return list;
    }

    private IReadOnlyList<(string Name, IReadOnlyList<long> SongIds)> ReadImportedPlaylists(string tempDb)
    {
        var cs = new SqliteConnectionStringBuilder("Data Source=" + tempDb).ToString();
        var result = new List<(string, IReadOnlyList<long>)>();
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection(cs);
        conn.Open();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id,name FROM playlists";
            using var r = cmd.ExecuteReader();
            var pl = new List<(long id, string name)>();
            while (r.Read()) pl.Add((r.GetInt64(0), r.GetString(1)));

            foreach (var p in pl)
            {
                using var itemsCmd = conn.CreateCommand();
                itemsCmd.CommandText = "SELECT song_id FROM playlist_items WHERE playlist_id=$pid ORDER BY position";
                itemsCmd.Parameters.AddWithValue("$pid", p.id);
                using var ir = itemsCmd.ExecuteReader();
                var ids = new List<long>();
                while (ir.Read()) ids.Add(ir.GetInt64(0));
                result.Add((p.name, ids));
            }
        }
        return result;
    }
}
