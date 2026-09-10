using Microsoft.Data.Sqlite;
using MusicPlayer.Core.Data;

namespace MusicPlayer.Core.MediaLibrary;

/// <summary>重置选项：是否保留逐歌统计与听歌历史（按内容 hash 转存，重新导入后自动回填）。</summary>
public sealed record ResetOptions(bool PreserveStats);

/// <summary>重置前的规模预览（供确认弹窗展示）。</summary>
public sealed record ResetPreview(
    int Songs,
    int Playlists,
    int Lyrics,
    int Directories,
    int CoverFiles,
    int ArtistFiles,
    int CarryoverSongs);

/// <summary>重置结果（含跳过的警告，便于 UI 透明展示）。</summary>
public sealed record LibraryResetResult(
    int SongsDeleted,
    int PlaylistsDeleted,
    int DirectoriesCleared,
    int CoverFilesDeleted,
    int ArtistFilesDeleted,
    int SongsWithoutAudioKey,
    bool StatsPreserved,
    IReadOnlyList<string> Warnings);

/// <summary>
/// 「完全清空媒体库」：只清**应用自身**导入的数据与缓存——
/// songs / playlists(+items) / lyrics / directories，以及 covers、artists 两个**缓存目录**里的图片；
/// **绝不触碰用户磁盘上的音频文件与媒体文件夹**（也不动 <c>{dataDir}/sync</c>：那是同步下载的音频副本）。
/// <para>清库前先把逐歌播放次数/累计时长/最近播放与听歌历史按内容 hash 转存（<see cref="ResetOptions.PreserveStats"/>），
/// 重新导入相同内容时由 <see cref="StatsCarryoverRepo.ReattachAll"/> 自动回填；<c>settings</c> 与
/// <c>app_launches</c>（听歌日历/启动天数）始终保留。</para>
/// </summary>
public sealed class LibraryResetService(
    Database db,
    CoverRepo covers,
    string artistsFolder,
    ILibraryWatchControl? watcher = null)
{
    private static readonly string[] CoverExtensions = [".jpg", ".png"];
    private static readonly string[] ArtistExtensions = [".jpg"];

    /// <summary>重置前预览：统计将清除/删除的规模（只读、轻量，可安全在 UI 线程调）。</summary>
    public ResetPreview Preview()
    {
        using var conn = db.Open();
        return new ResetPreview(
            Scalar(conn, "SELECT COUNT(*) FROM songs"),
            Scalar(conn, "SELECT COUNT(*) FROM playlists"),
            Scalar(conn, "SELECT COUNT(*) FROM lyrics"),
            Scalar(conn, "SELECT COUNT(*) FROM directories"),
            CountCacheFiles(covers.Folder, CoverExtensions),
            CountCacheFiles(artistsFolder, ArtistExtensions),
            Scalar(conn, "SELECT COUNT(*) FROM stats_carryover"));
    }

    /// <summary>执行清空。先停监听（防在飞扫描把目录/歌曲写回），再同一事务内转存统计并按 FK 顺序删除，最后清缓存文件。</summary>
    public async Task<LibraryResetResult> ResetAsync(ResetOptions options)
    {
        var warnings = new List<string>();

        // 1) 必须先停止监听并等在一次扫描结束：否则它可能在清空 directories 之后又把目录 Upsert 回来
        if (watcher is not null)
        {
            await watcher.StopWatchingAsync().ConfigureAwait(false);
        }

        var carryover = new StatsCarryoverRepo(db);
        int songsDeleted;
        int playlistsDeleted;
        int directoriesCleared;
        int songsWithoutAudioKey;

        using (var conn = db.Open())
        using (var tx = conn.BeginTransaction())
        {
            // 2) 统计转存必须在删除 songs 之前、同一事务内
            songsWithoutAudioKey = Scalar(conn, tx, "SELECT COUNT(*) FROM songs WHERE audio_key = '' OR audio_key IS NULL");
            if (options.PreserveStats)
            {
                carryover.CaptureAll(conn, tx, DateTime.UtcNow);
            }
            else
            {
                Exec(conn, tx, "DELETE FROM stats_carryover");
                Exec(conn, tx, "DELETE FROM history_carryover");
            }

            // 3) 按 FK 顺序删：playlist_items.song_id 无级联，必须先清，否则删 songs 会被外键拒绝
            Exec(conn, tx, "DELETE FROM playlist_items");
            Exec(conn, tx, "DELETE FROM play_history");
            Exec(conn, tx, "DELETE FROM lyrics");
            songsDeleted = Exec(conn, tx, "DELETE FROM songs");
            playlistsDeleted = Exec(conn, tx, "DELETE FROM playlists");
            directoriesCleared = Exec(conn, tx, "DELETE FROM directories");
            tx.Commit();
        }

        // 4) 收口：清目录表（极端情况下停监听前已有扫描在飞，可能刚写回一条）
        using (var conn = db.Open())
        {
            Exec(conn, "DELETE FROM directories");
        }

        // 5) 只删两个缓存目录里的图片（按扩展名白名单，避免误删用户放进来的其它文件）
        var coversDeleted = DeleteCacheFiles(covers.Folder, CoverExtensions, warnings);
        var artistsDeleted = DeleteCacheFiles(artistsFolder, ArtistExtensions, warnings);

        // 6) 回收空间：VACUUM 不能在事务内、且并发连接下可能失败 → 守卫，绝不让它失败整个重置
        try
        {
            using var conn = db.Open();
            Exec(conn, "PRAGMA optimize");
            if (songsDeleted + playlistsDeleted > 0)
            {
                Exec(conn, "VACUUM");
            }
        }
        catch (Exception ex)
        {
            warnings.Add("整理数据库空间失败（不影响清空）：" + ex.Message);
        }

        return new LibraryResetResult(
            songsDeleted,
            playlistsDeleted,
            directoriesCleared,
            coversDeleted,
            artistsDeleted,
            songsWithoutAudioKey,
            options.PreserveStats,
            warnings);
    }

    private static int Scalar(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
    }

    private static int Scalar(SqliteConnection conn, SqliteTransaction tx, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
    }

    private static int Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteNonQuery();
    }

    private static int Exec(SqliteConnection conn, SqliteTransaction tx, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return cmd.ExecuteNonQuery();
    }

    private static int CountCacheFiles(string folder, string[] extensions)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return 0;
            }
            return Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
                .Count(f => extensions.Contains(Path.GetExtension(f).ToLowerInvariant()));
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>删除缓存目录内、扩展名在白名单里的文件（逐个 try/catch：单个文件被占用不应中断重置）。</summary>
    private static int DeleteCacheFiles(string folder, string[] extensions, List<string> warnings)
    {
        var deleted = 0;
        try
        {
            if (!Directory.Exists(folder))
            {
                return 0;
            }
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly))
            {
                if (!extensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
                {
                    continue; // 白名单外的文件（用户自己放进来的）不动
                }
                try
                {
                    File.Delete(file);
                    deleted++;
                }
                catch (Exception ex)
                {
                    warnings.Add($"删除缓存文件失败：{Path.GetFileName(file)}（{ex.Message}）");
                }
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"清空缓存目录失败：{folder}（{ex.Message}）");
        }
        return deleted;
    }
}
