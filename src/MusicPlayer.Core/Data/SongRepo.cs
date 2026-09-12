using System.Globalization;
using Microsoft.Data.Sqlite;
using MusicPlayer.Core.IO;
using MusicPlayer.Core.Metadata;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Data;

/// <summary>"清理重复"结果：Removed = 删除的重复记录数，Rekeyed = 补齐内容标识（audio_key 迁移为内容 hash）的行数。</summary>
public sealed record DedupeResult(int Removed, int Rekeyed);

public sealed class SongRepo(Database db)
{
    /// <summary>SELECT 列（含 id），顺序与 <see cref="ReadSong"/> 一一对应。</summary>
    public const string Columns =
        "id,path,title,artist,album,album_artist,genre,year,track,disc,duration_ms,format,size_bytes,file_modified_at,added_at,has_cover,cover_source,play_count,total_play_ms,last_played_at,audio_key";

    /// <summary>INSERT 列（不含自增 id），顺序与 <see cref="AddParameters"/> 一一对应。</summary>
    private const string InsertColumns =
        "path,title,artist,album,album_artist,genre,year,track,disc,duration_ms,format,size_bytes,file_modified_at,added_at,has_cover,cover_source,play_count,total_play_ms,last_played_at,audio_key";

    /// <summary>按 path 唯一约束 upsert，返回行 id。</summary>
    public long Upsert(Song song)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            INSERT INTO songs({InsertColumns})
            VALUES($path,$title,$artist,$album,$album_artist,$genre,$year,$track,$disc,$duration,$format,$size,$mtime,$added,$hasCover,$coverSource,$playCount,$totalPlayMs,$lastPlayedAt,$audioKey)
            ON CONFLICT(path) DO UPDATE SET
              title=$title,artist=$artist,album=$album,album_artist=$album_artist,genre=$genre,
              year=$year,track=$track,disc=$disc,duration_ms=$duration,format=$format,size_bytes=$size,
              file_modified_at=$mtime,has_cover=$hasCover,cover_source=$coverSource,
              play_count=$playCount,total_play_ms=$totalPlayMs,last_played_at=$lastPlayedAt,audio_key=$audioKey
            RETURNING id;
            """;
        AddParameters(cmd, song);
        return (long)(cmd.ExecuteScalar() ?? song.Id);
    }

    /// <summary>
    /// 把"扫描到的同一内容文件"并入既有行（内容 hash 相同、path 不同），就地补全字段，避免同一首歌两条记录。
    /// <para>
    /// <b>必须用显式 UPDATE，绝不能用 <see cref="Upsert"/>：</b>Upsert 的 INSERT 列不含 id、冲突键是 path，
    /// 改写 path 后再 Upsert 会因"新 path 无冲突"而变成纯 INSERT（新自增 id）→ 原行原地不动、一行变两行，
    /// 且歌单条目 / 播放历史 / 歌词 / 封面（<c>covers/{id}</c>）的引用全部指向被抛弃的旧 id。
    /// （扫描跳过分支里那处 <c>songs.Upsert(prev)</c> 之所以安全，是因为它不改 path —— 别照抄到这里。）
    /// </para>
    /// <para>
    /// 字段规则：<paramref name="rewritePath"/> 为真才改写 path；title/format/size_bytes/file_modified_at/audio_key 总是覆盖
    /// （扫描是"文件事实"的来源，title 由 <see cref="MediaLibrary.MediaScanner"/> 保证非空）；
    /// artist / album / album_artist / genre 与 year / track / disc / duration_ms <b>仅当标签值非空（非 null）才覆盖</b>
    /// —— 保留同步下来的元数据，与 <see cref="Online.MetadataSync"/> 的"空不覆盖"规则一致；
    /// has_cover / cover_source 仅在有内嵌封面时置位，<b>不因标签无封面而清掉已同步的封面</b>；
    /// added_at / play_count / total_play_ms / last_played_at 与所有引用关系一律不动。
    /// </para>
    /// </summary>
    public void AbsorbScannedFile(long id, Song scanned, bool rewritePath)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE songs SET
              path = CASE WHEN $rewrite = 1 THEN $path ELSE path END,
              title = $title,
              artist = CASE WHEN $artist <> '' THEN $artist ELSE artist END,
              album = CASE WHEN $album <> '' THEN $album ELSE album END,
              album_artist = CASE WHEN $albumArtist <> '' THEN $albumArtist ELSE album_artist END,
              genre = CASE WHEN $genre <> '' THEN $genre ELSE genre END,
              year = COALESCE($year, year),
              track = COALESCE($track, track),
              disc = COALESCE($disc, disc),
              duration_ms = COALESCE($duration, duration_ms),
              format = $format,
              size_bytes = $size,
              file_modified_at = $mtime,
              has_cover = CASE WHEN $hasCover = 1 THEN 1 ELSE has_cover END,
              cover_source = CASE WHEN $hasCover = 1 THEN $coverSource ELSE cover_source END,
              audio_key = $audioKey
            WHERE id = $id
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$rewrite", rewritePath ? 1 : 0);
        cmd.Parameters.AddWithValue("$path", scanned.FilePath);
        cmd.Parameters.AddWithValue("$title", scanned.Title ?? "");
        cmd.Parameters.AddWithValue("$artist", scanned.Artist ?? "");
        cmd.Parameters.AddWithValue("$album", scanned.Album ?? "");
        cmd.Parameters.AddWithValue("$albumArtist", scanned.AlbumArtist ?? "");
        cmd.Parameters.AddWithValue("$genre", scanned.Genre ?? "");
        cmd.Parameters.AddWithValue("$year", (object?)scanned.Year ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$track", (object?)scanned.Track ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$disc", (object?)scanned.Disc ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$duration", (object?)scanned.DurationMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$format", scanned.Format ?? "");
        cmd.Parameters.AddWithValue("$size", (object?)scanned.SizeBytes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$mtime", scanned.FileModifiedAt is { } m
            ? m.ToString("o", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.Parameters.AddWithValue("$hasCover", scanned.HasCover ? 1 : 0);
        cmd.Parameters.AddWithValue("$coverSource", scanned.CoverSource.ToString());
        cmd.Parameters.AddWithValue("$audioKey", scanned.AudioKey ?? "");
        cmd.ExecuteNonQuery();
    }

    public Song? GetById(long id)
    {
        using var conn = db.Open();
        return Query(conn, $"SELECT {Columns} FROM songs WHERE id=$id", c => c.Parameters.AddWithValue("$id", id), ReadSong)
            .FirstOrDefault();
    }

    public Song? GetByPath(string path)
    {
        using var conn = db.Open();
        return Query(conn, $"SELECT {Columns} FROM songs WHERE path=$path", c => c.Parameters.AddWithValue("$path", path), ReadSong)
            .FirstOrDefault();
    }

    public Song? GetByAudioKey(string audioKey)
    {
        if (string.IsNullOrEmpty(audioKey)) return null;
        using var conn = db.Open();
        return Query(conn, $"SELECT {Columns} FROM songs WHERE audio_key=$k", c => c.Parameters.AddWithValue("$k", audioKey), ReadSong)
            .FirstOrDefault();
    }

    public IReadOnlyList<Song> All()
    {
        using var conn = db.Open();
        return Query(conn, $"SELECT {Columns} FROM songs ORDER BY artist, album, track, title", _ => { }, ReadSong);
    }

    /// <summary>按标题/歌手/专辑模糊搜索。</summary>
    public IReadOnlyList<Song> Search(string term)
    {
        using var conn = db.Open();
        var like = $"%{term.Trim()}%";
        return Query(
            conn,
            $"SELECT {Columns} FROM songs WHERE title LIKE $q OR artist LIKE $q OR album LIKE $q ORDER BY artist, album, track",
            c => c.Parameters.AddWithValue("$q", like),
            ReadSong);
    }

    public IReadOnlyList<Song> GetByAlbum(string album, string albumArtist)
    {
        using var conn = db.Open();
        return Query(
            conn,
            $"SELECT {Columns} FROM songs WHERE album=$album AND album_artist=$artist ORDER BY track, title",
            c =>
            {
                c.Parameters.AddWithValue("$album", album);
                c.Parameters.AddWithValue("$artist", albumArtist);
            },
            ReadSong);
    }

    /// <summary>按歌手取歌：命中「合作者拆分后包含该名字」的歌——"胡夏&amp;郁可唯" 同时属于 胡夏 与 郁可唯。</summary>
    public IReadOnlyList<Song> GetByArtist(string artist)
    {
        using var conn = db.Open();
        // 先 LIKE 粗筛（少读行），再用拆分明确定义精确匹配（避免 "儿" 命中 "胡夏儿" 这类子串误配）
        var candidates = Query(
            conn,
            $"SELECT {Columns} FROM songs WHERE artist LIKE $q",
            c => c.Parameters.AddWithValue("$q", $"%{artist}%"),
            ReadSong);
        return candidates
            .Where(s => CollaboratorsOf(s.Artist).Any(n => string.Equals(n, artist, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(s => s.Album, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Track ?? int.MaxValue)
            .ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<Song> GetByPlaylist(long playlistId)
    {
        using var conn = db.Open();
        var qualified = string.Join(", ", Columns.Split(',').Select(c => "s." + c.Trim()));
        return Query(
            conn,
            $"""
            SELECT {qualified} FROM songs s
            JOIN playlist_items pi ON pi.song_id = s.id
            WHERE pi.playlist_id = $playlistId
            ORDER BY pi.position
            """,
            c => c.Parameters.AddWithValue("$playlistId", playlistId),
            ReadSong);
    }

    /// <summary>专辑聚合视图。</summary>
    public IReadOnlyList<Album> GetAlbums()
    {
        using var conn = db.Open();
        return Query(
            conn,
            """
            SELECT album, album_artist,
                   COUNT(*) AS song_count,
                   COALESCE(SUM(duration_ms), 0) AS total_duration,
                   MAX(CASE WHEN has_cover = 1 THEN id END) AS cover_song_id
            FROM songs
            GROUP BY album, album_artist
            ORDER BY album_artist, album
            """,
            _ => { },
            r => new Album
            {
                Name = r.GetString(0),
                AlbumArtist = r.GetString(1),
                SongCount = r.GetInt32(2),
                TotalDurationMs = r.GetInt64(3),
                CoverSongId = r.IsDBNull(4) ? null : r.GetInt64(4)
            });
    }

    /// <summary>歌手聚合视图。多人合作（"胡夏&amp;郁可唯"、"A feat. B"…）拆成多条歌手条目，各自都指向这些歌。</summary>
    public IReadOnlyList<Artist> GetArtists()
    {
        using var conn = db.Open();
        var rows = Query(
            conn,
            "SELECT artist, album, COUNT(*) FROM songs GROUP BY artist, album",
            _ => { },
            r => (Artist: r.GetString(0), Album: r.GetString(1), Count: r.GetInt32(2)));

        var songCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var albumSets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            foreach (var name in CollaboratorsOf(row.Artist))
            {
                songCounts[name] = songCounts.GetValueOrDefault(name) + row.Count;
                if (!albumSets.TryGetValue(name, out var albums))
                {
                    albums = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    albumSets[name] = albums;
                }
                albums.Add(row.Album);
            }
        }

        return songCounts
            .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .Select(p => new Artist
            {
                Name = p.Key,
                SongCount = p.Value,
                AlbumCount = albumSets[p.Key].Count
            })
            .ToList();
    }

    /// <summary>歌手名 → 用于分组的合作者列表；拆不出时回退原名（空标签保持旧行为，仍出现空名条目）。</summary>
    private static IReadOnlyList<string> CollaboratorsOf(string artist)
    {
        var parts = SongArtists.SplitCollaborators(artist);
        return parts.Count > 0 ? parts : [artist];
    }

    /// <summary>删除歌曲：手动清关联表（歌单条目/播放历史/歌词；covers 文件由 CoverRepo.Delete），老库级联可能未生效，故显式清理。</summary>
    public void Delete(long id)
    {
        using var conn = db.Open();
        using var tx = conn.BeginTransaction();
        foreach (var table in new[] { "playlist_items", "play_history", "lyrics" })
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"DELETE FROM {table} WHERE song_id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        using var delete = conn.CreateCommand();
        delete.CommandText = "DELETE FROM songs WHERE id=$id";
        delete.Parameters.AddWithValue("$id", id);
        delete.ExecuteNonQuery();
        tx.Commit();
    }

    /// <summary>
    /// 按内容 hash 归并 + 迁移：同一首歌多份记录（旧库遗留 / 跨端 path 不一致导致）只保留一份，
    /// 把重复项的歌单条目 / 播放历史 / 歌词转移到保留项后删除；同时把本轮算出的内容 hash **写回** <c>audio_key</c>
    /// （含只有单行的组）—— 存量旧格式 key（path+size+mtime 派生）就是这样一次性迁移成"跨端一致的内容 hash"的。
    /// <paramref name="contentHasher"/>：对非 c: 前缀的行提供内容 hash（Android 的 content:// 需经 ContentResolver 读字节；默认用 File）。
    /// </summary>
    /// <remarks>
    /// 只哈希一遍：<see cref="GroupByContentHash"/> 的结果同时供"补 key"与"归并"两步使用。
    /// 保留优先级：**歌单中引用的记录优先**（删非歌单的，避免歌单悬空）> **path 落在已注册扫描目录内**
    /// （扫描行胜出 → 时长/标题立刻正确，且下一轮扫描按 path 命中直接跳过，省掉一次全量重算 hash）> 非 sync 路径 > 路径短 > id。
    /// </remarks>
    public DedupeResult DedupeByContentKey(Func<string, string?>? contentHasher = null, Action<int, int>? progress = null)
    {
        // 以"内容 hash"为归并键：c: 前缀直接用其 key；旧格式 key（未迁移）的文件若可读则重算内容 hash 并入同组，
        // 这样"已迁移的 c: 拷贝"与"旧 key 的同内容拷贝"会被归到一起删成一份。
        // 进度为**文件粒度**（逐行报告"已处理 x/总数"），大文件 hash 是耗时点，卡在哪能看到停在哪个数。
        var byHash = GroupByContentHash(contentHasher, progress);

        var inPlaylist = PlaylistSongIds();
        var scannedFolders = new DirectoryRepo(db).All();

        using var conn = db.Open();
        using var tx = conn.BeginTransaction();
        var rekeyed = RekeyGroups(conn, byHash); // 先补 key，保证幸存行也已是内容 hash

        int removed = 0;
        foreach (var g in byHash.Values)
        {
            if (g.Count <= 1) continue;
            var ordered = g
                .OrderBy(s => inPlaylist.Contains(s.Id) ? 0 : 1)
                .ThenBy(s => PathScope.IsUnderAny(s.FilePath, scannedFolders) ? 0 : 1)
                .ThenBy(s => KeepRank(s))
                .ThenBy(s => s.FilePath.Length)
                .ThenBy(s => s.Id)
                .ToList();
            var keep = ordered[0];
            foreach (var dup in ordered.Skip(1))
            {
                MoveRefs(conn, dup.Id, keep.Id);
                using var del = conn.CreateCommand();
                del.CommandText = "DELETE FROM songs WHERE id=$id";
                del.Parameters.AddWithValue("$id", dup.Id);
                del.ExecuteNonQuery();
                removed++;
            }
        }
        tx.Commit();
        return new DedupeResult(removed, rekeyed);
    }

    /// <summary>
    /// 把本轮解析出的内容 hash 写回各行 <c>audio_key</c>（**含只有单行的组**，否则孤立的老行永远迁不完），返回改写行数。
    /// 硬性约束：① **只写 "c:" 前缀的键** —— <see cref="GroupByContentHash"/> 对读不到内容的行用 "legacy:"+id 占位，
    /// 那个占位符绝不能落库（读不到的行保持原样，随后由 <see cref="DeleteUnreadableSongs"/> 当悬空行清掉）；
    /// ② 走事务连接的 UPDATE，不能调 <see cref="Upsert"/>（会另开连接 → 可能 database is locked，8-31 踩过这个坑）；
    /// ③ 幂等（已是目标值则跳过），故"第二次跑 <c>Rekeyed == 0</c>"可当作迁移完成的信号。
    /// </summary>
    private static int RekeyGroups(SqliteConnection conn, Dictionary<string, List<Song>> byHash)
    {
        var rekeyed = 0;
        foreach (var (key, group) in byHash)
        {
            if (!key.StartsWith("c:", StringComparison.Ordinal)) continue;
            foreach (var song in group)
            {
                if (string.Equals(song.AudioKey, key, StringComparison.Ordinal)) continue;
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "UPDATE songs SET audio_key=$key WHERE id=$id";
                cmd.Parameters.AddWithValue("$key", key);
                cmd.Parameters.AddWithValue("$id", song.Id);
                rekeyed += cmd.ExecuteNonQuery();
            }
        }
        return rekeyed;
    }

    /// <summary>
    /// 删除"文件读不到"的歌曲行（悬空引用：文件已删除/MediaStore 条目消失，播放必然失败），连同其歌单条目/历史/歌词一起清理。
    /// <paramref name="fileExists"/>：给定路径判断文件可读（Android content:// 用 ContentResolver 打开流；默认 File.Exists）。返回删除数。
    /// </summary>
    public int DeleteUnreadableSongs(Func<string, bool>? fileExists = null)
    {
        var removed = 0;
        using var conn = db.Open();
        using var tx = conn.BeginTransaction();
        foreach (var s in All())
        {
            bool readable;
            try { readable = fileExists?.Invoke(s.FilePath) ?? File.Exists(s.FilePath); }
            catch { readable = false; }
            if (readable) continue;
            foreach (var table in new[] { "playlist_items", "play_history", "lyrics" })
            {
                using var up = conn.CreateCommand();
                up.CommandText = $"DELETE FROM {table} WHERE song_id=$id";
                up.Parameters.AddWithValue("$id", s.Id);
                up.ExecuteNonQuery();
            }
            using var del = conn.CreateCommand();
            del.CommandText = "DELETE FROM songs WHERE id=$id";
            del.Parameters.AddWithValue("$id", s.Id);
            del.ExecuteNonQuery();
            removed++;
        }
        tx.Commit();
        return removed;
    }

    /// <summary>任意歌单中引用的歌曲 id 集合（去重时优先保留这些记录）。</summary>
    private HashSet<long> PlaylistSongIds()
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT song_id FROM playlist_items";
        var set = new HashSet<long>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) set.Add(r.GetInt64(0));
        return set;
    }

    /// <summary>按内容 hash 统计重复记录数（dry-run，不修改），供"清理重复"预览。</summary>
    public int CountContentDuplicates(Func<string, string?>? contentHasher = null, Action<int, int>? progress = null)
    {
        var byHash = GroupByContentHash(contentHasher, progress);
        return byHash.Values.Sum(g => Math.Max(0, g.Count - 1));
    }

    /// <summary>
    /// 统计尚未迁到内容 hash 的记录数（<c>audio_key</c> 为空或非 "c:" 前缀）。供"清理重复"预览提示"另有 N 条待补齐内容标识"：
    /// 存量旧格式 key 的行必须跑一次清理才会被 <see cref="DedupeByContentKey"/> 补成内容 hash，不提示的话用户看到"未发现重复"就不会点。
    /// </summary>
    public int CountRowsWithoutContentKey()
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM songs WHERE audio_key = '' OR audio_key NOT LIKE 'c:%'";
        return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
    }

    /// <summary>按内容 hash 分组：c: 前缀直接用其 key；否则经 contentHasher 或读文件重算；读不到各自独立。逐行报文件粒度进度。</summary>
    private Dictionary<string, List<Song>> GroupByContentHash(Func<string, string?>? contentHasher, Action<int, int>? progress = null)
    {
        var all = All();
        var byHash = new Dictionary<string, List<Song>>(StringComparer.Ordinal);
        var total = all.Count;
        var processed = 0;
        foreach (var s in all)
        {
            var key = s.AudioKey.StartsWith("c:", StringComparison.Ordinal)
                ? s.AudioKey
                : contentHasher?.Invoke(s.FilePath) ?? TryContentHash(s.FilePath);
            if (key is null) key = "legacy:" + s.Id; // 读不到内容（content:// / 文件缺失）各自独立
            if (!byHash.TryGetValue(key, out var list)) byHash[key] = list = new List<Song>();
            list.Add(s);
            progress?.Invoke(++processed, total);
        }
        return byHash;
    }

    /// <summary>文件可读则返回内容 hash（c: 前缀，流式计算，大文件不全量入内存），不可读返回 null。</summary>
    private static string? TryContentHash(string path)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            using var s = File.OpenRead(path);
            return AudioKeyGen.FromStream(s);
        }
        catch { return null; }
    }

    /// <summary>保留优先级：真实库文件(非 sync 目录)>其它；0=优先保留。</summary>
    private static int KeepRank(Song s)
        => IsSyncPath(s.FilePath) ? 1 : 0;

    private static bool IsSyncPath(string path)
        => path.Contains($"{System.IO.Path.DirectorySeparatorChar}sync{System.IO.Path.DirectorySeparatorChar}", StringComparison.Ordinal)
           || path.Contains("/sync/", StringComparison.Ordinal)
           || path.EndsWith($"{System.IO.Path.DirectorySeparatorChar}sync", StringComparison.OrdinalIgnoreCase);

    /// <summary>把某歌单条目/播放历史/歌词转移到另一首歌（去重时保留引用）。</summary>
    /// <summary>
    /// 把某歌的歌单条目/播放历史/歌词转移到另一首歌（去重时保留引用）。
    /// 对唯一约束冲突做安全处理（原 UPDATE 在保留项已有歌词/同日历史时抛 UNIQUE 冲突，曾导致清理失败）：
    /// 歌词保留项已有则丢弃重复项；播放历史同一天累加；歌单转移后去重同歌单重复行。
    /// 注意：Microsoft.Data.Sqlite 单语句命令，逐条执行，不可多语句拼接。
    /// </summary>
    private static void MoveRefs(SqliteConnection conn, long fromId, long toId)
    {
        // 歌词：PRIMARY KEY(song_id) —— 保留项已有歌词则保留、丢弃转移项；否则转移后删原行
        using (var lc = conn.CreateCommand())
        {
            lc.CommandText = "SELECT COUNT(*) FROM lyrics WHERE song_id=$to";
            lc.Parameters.AddWithValue("$to", toId);
            var toHasLyrics = Convert.ToInt32(lc.ExecuteScalar()) > 0;
            if (toHasLyrics)
            {
                using var del = conn.CreateCommand();
                del.CommandText = "DELETE FROM lyrics WHERE song_id=$from";
                del.Parameters.AddWithValue("$from", fromId);
                del.ExecuteNonQuery();
            }
            else
            {
                using var up = conn.CreateCommand();
                up.CommandText = "UPDATE lyrics SET song_id=$to WHERE song_id=$from";
                up.Parameters.AddWithValue("$to", toId);
                up.Parameters.AddWithValue("$from", fromId);
                up.ExecuteNonQuery();
            }
        }

        // 播放历史：PRIMARY KEY(day, song_id) —— 同一天累加，不同天插入，最后删原行
        var rows = new List<(string Day, int Count, long Ms)>();
        using (var q = conn.CreateCommand())
        {
            q.CommandText = "SELECT day, play_count, play_ms FROM play_history WHERE song_id=$from";
            q.Parameters.AddWithValue("$from", fromId);
            using var r = q.ExecuteReader();
            while (r.Read()) rows.Add((r.GetString(0), r.GetInt32(1), r.GetInt64(2)));
        }
        foreach (var (day, count, ms) in rows)
        {
            using var up = conn.CreateCommand();
            up.CommandText = "UPDATE play_history SET play_count=play_count+$c, play_ms=play_ms+$m WHERE day=$d AND song_id=$to";
            up.Parameters.AddWithValue("$c", count);
            up.Parameters.AddWithValue("$m", ms);
            up.Parameters.AddWithValue("$d", day);
            up.Parameters.AddWithValue("$to", toId);
            if (up.ExecuteNonQuery() == 0)
            {
                using var ins = conn.CreateCommand();
                ins.CommandText = "INSERT INTO play_history(day, song_id, play_count, play_ms) VALUES($d,$to,$c,$m)";
                ins.Parameters.AddWithValue("$d", day);
                ins.Parameters.AddWithValue("$to", toId);
                ins.Parameters.AddWithValue("$c", count);
                ins.Parameters.AddWithValue("$m", ms);
                ins.ExecuteNonQuery();
            }
        }
        using (var delH = conn.CreateCommand())
        {
            delH.CommandText = "DELETE FROM play_history WHERE song_id=$from";
            delH.Parameters.AddWithValue("$from", fromId);
            delH.ExecuteNonQuery();
        }

        // 歌单条目：转移（无唯一约束），随后去重同歌单指向保留项的重复行（保留 id 较小者）
        using (var upP = conn.CreateCommand())
        {
            upP.CommandText = "UPDATE playlist_items SET song_id=$to WHERE song_id=$from";
            upP.Parameters.AddWithValue("$to", toId);
            upP.Parameters.AddWithValue("$from", fromId);
            upP.ExecuteNonQuery();
        }
        using (var dedupe = conn.CreateCommand())
        {
            dedupe.CommandText = """
                DELETE FROM playlist_items WHERE id IN (
                  SELECT id FROM playlist_items p
                  WHERE song_id=$to AND EXISTS (
                    SELECT 1 FROM playlist_items p2
                    WHERE p2.playlist_id = p.playlist_id AND p2.song_id = p.song_id AND p2.id < p.id))
                """;
            dedupe.Parameters.AddWithValue("$to", toId);
            dedupe.ExecuteNonQuery();
        }
    }

    private static List<T> Query<T>(SqliteConnection conn, string sql, Action<SqliteCommand> addParams, Func<SqliteDataReader, T> map)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        addParams(cmd);
        using var reader = cmd.ExecuteReader();
        var list = new List<T>();
        while (reader.Read())
        {
            list.Add(map(reader));
        }
        return list;
    }

    private static void AddParameters(SqliteCommand cmd, Song s)
    {
        cmd.Parameters.AddWithValue("$path", s.FilePath);
        cmd.Parameters.AddWithValue("$title", s.Title ?? "");
        cmd.Parameters.AddWithValue("$artist", s.Artist ?? "");
        cmd.Parameters.AddWithValue("$album", s.Album ?? "");
        cmd.Parameters.AddWithValue("$album_artist", s.AlbumArtist ?? "");
        cmd.Parameters.AddWithValue("$genre", s.Genre ?? "");
        cmd.Parameters.AddWithValue("$year", (object?)s.Year ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$track", (object?)s.Track ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$disc", (object?)s.Disc ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$duration", (object?)s.DurationMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$format", s.Format ?? "");
        cmd.Parameters.AddWithValue("$size", (object?)s.SizeBytes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$mtime", s.FileModifiedAt is { } m ? m.ToString("o", CultureInfo.InvariantCulture) : DBNull.Value);
        cmd.Parameters.AddWithValue("$added", s.AddedAt.ToString("o", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$hasCover", s.HasCover ? 1 : 0);
        cmd.Parameters.AddWithValue("$coverSource", s.CoverSource.ToString());
        cmd.Parameters.AddWithValue("$playCount", s.PlayCount);
        cmd.Parameters.AddWithValue("$totalPlayMs", s.TotalPlayMs);
        cmd.Parameters.AddWithValue("$lastPlayedAt", s.LastPlayedAt is { } l ? l.ToString("o", CultureInfo.InvariantCulture) : DBNull.Value);
        cmd.Parameters.AddWithValue("$audioKey", s.AudioKey ?? "");
    }

    private static Song ReadSong(SqliteDataReader r)
    {
        return new Song
        {
            Id = r.GetInt64(0),
            FilePath = r.GetString(1),
            Title = r.GetString(2),
            Artist = r.GetString(3),
            Album = r.GetString(4),
            AlbumArtist = r.GetString(5),
            Genre = r.GetString(6),
            Year = r.IsDBNull(7) ? null : r.GetInt32(7),
            Track = r.IsDBNull(8) ? null : r.GetInt32(8),
            Disc = r.IsDBNull(9) ? null : r.GetInt32(9),
            DurationMs = r.IsDBNull(10) ? null : r.GetInt32(10),
            Format = r.GetString(11),
            SizeBytes = r.IsDBNull(12) ? null : r.GetInt64(12),
            FileModifiedAt = r.IsDBNull(13) ? null : ParseDate(r.GetString(13)),
            AddedAt = ParseDate(r.GetString(14)),
            HasCover = r.GetInt32(15) != 0,
            CoverSource = Enum.Parse<SongCoverSource>(r.GetString(16)),
            PlayCount = r.GetInt32(17),
            TotalPlayMs = r.GetInt64(18),
            LastPlayedAt = r.IsDBNull(19) ? null : ParseDate(r.GetString(19)),
            AudioKey = r.IsDBNull(20) ? "" : r.GetString(20)
        };
    }

    private static DateTime ParseDate(string iso)
        => DateTime.Parse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
