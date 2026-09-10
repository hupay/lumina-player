using Microsoft.Data.Sqlite;

namespace MusicPlayer.Core.Data;

/// <summary>待回填统计的规模（UI 文案用）。</summary>
public sealed record CarryoverSummary(int Songs, int HistoryRows);

/// <summary>
/// 「完全清空媒体库」的统计转存：清库前把逐歌播放次数/累计时长/最近播放与听歌历史，
/// 按 <c>songs.audio_key</c>（内容 hash，跨路径/跨端稳定）暂存；重新导入相同内容后自动回填。
/// 这样即使清空导致 song id 重建、库/路径改变，统计也能对上。
/// </summary>
public sealed class StatsCarryoverRepo(Database db)
{
    /// <summary>
    /// 把当前 songs/play_history 的统计快照进 carryover。**必须在删除 songs 之前、同一事务内调用**。
    /// 语义为「覆盖」而非累加：carryover 行在成功回填时即被消费，仍存在的行代表"尚未回填过"，覆盖是幂等的。
    /// 返回写入的单曲统计行数。audio_key 为空（旧 key / 取 hash 失败）的歌无法回填，跳过。
    /// </summary>
    internal int CaptureAll(SqliteConnection conn, SqliteTransaction tx, DateTime nowUtc)
    {
        using var stats = conn.CreateCommand();
        stats.Transaction = tx;
        stats.CommandText = """
            INSERT INTO stats_carryover(audio_key, play_count, total_play_ms, last_played_at, carried_at)
            SELECT audio_key, play_count, total_play_ms, last_played_at, $now
            FROM songs
            WHERE audio_key <> ''
              AND (play_count > 0 OR total_play_ms > 0 OR last_played_at IS NOT NULL)
            ON CONFLICT(audio_key) DO UPDATE SET
              play_count     = excluded.play_count,
              total_play_ms  = excluded.total_play_ms,
              last_played_at = excluded.last_played_at,
              carried_at     = excluded.carried_at;
            """;
        stats.Parameters.AddWithValue("$now", nowUtc.ToString("o"));
        var captured = stats.ExecuteNonQuery();

        using var history = conn.CreateCommand();
        history.Transaction = tx;
        history.CommandText = """
            INSERT INTO history_carryover(day, audio_key, play_count, play_ms)
            SELECT h.day, s.audio_key, h.play_count, h.play_ms
            FROM play_history h JOIN songs s ON s.id = h.song_id
            WHERE s.audio_key <> ''
            ON CONFLICT(day, audio_key) DO UPDATE SET
              play_count = excluded.play_count,
              play_ms    = excluded.play_ms;
            """;
        history.ExecuteNonQuery();

        return captured;
    }

    /// <summary>把 carryover 回填到 songs/play_history，并消费已回填的行（事务内完成，重复调用为空操作）。返回回填的歌曲数。</summary>
    public int ReattachAll()
    {
        using var conn = db.Open();
        using var tx = conn.BeginTransaction();

        // 只回填"本次导入新建、统计仍为 0"的行：既避免覆盖导入后新产生的播放统计，也让重复调用成为空操作。
        int restored;
        using (var update = conn.CreateCommand())
        {
            update.Transaction = tx;
            update.CommandText = """
                UPDATE songs SET
                  play_count     = play_count     + COALESCE((SELECT c.play_count     FROM stats_carryover c WHERE c.audio_key = songs.audio_key), 0),
                  total_play_ms  = total_play_ms  + COALESCE((SELECT c.total_play_ms  FROM stats_carryover c WHERE c.audio_key = songs.audio_key), 0),
                  last_played_at = COALESCE((SELECT c.last_played_at FROM stats_carryover c
                                             WHERE c.audio_key = songs.audio_key AND c.last_played_at IS NOT NULL),
                                            songs.last_played_at)
                WHERE audio_key <> ''
                  AND play_count = 0 AND total_play_ms = 0
                  AND audio_key IN (SELECT audio_key FROM stats_carryover);
                """;
            restored = update.ExecuteNonQuery();
        }

        using (var history = conn.CreateCommand())
        {
            history.Transaction = tx;
            history.CommandText = """
                INSERT INTO play_history(day, song_id, play_count, play_ms)
                SELECT h.day, s.id, h.play_count, h.play_ms
                FROM history_carryover h JOIN songs s ON s.audio_key = h.audio_key
                WHERE s.audio_key <> ''
                ON CONFLICT(day, song_id) DO UPDATE SET
                  play_count = play_history.play_count + excluded.play_count,
                  play_ms    = play_history.play_ms    + excluded.play_ms;
                """;
            history.ExecuteNonQuery();
        }

        // 消费：内容已在库中的 carryover 行不再需要（Microsoft.Data.Sqlite 单语句命令，逐条执行）
        using (var consumeStats = conn.CreateCommand())
        {
            consumeStats.Transaction = tx;
            consumeStats.CommandText = "DELETE FROM stats_carryover WHERE audio_key IN (SELECT audio_key FROM songs WHERE audio_key <> '');";
            consumeStats.ExecuteNonQuery();
        }
        using (var consumeHistory = conn.CreateCommand())
        {
            consumeHistory.Transaction = tx;
            consumeHistory.CommandText = "DELETE FROM history_carryover WHERE audio_key IN (SELECT audio_key FROM songs WHERE audio_key <> '');";
            consumeHistory.ExecuteNonQuery();
        }

        tx.Commit();
        return restored;
    }

    /// <summary>待回填的统计规模。</summary>
    public CarryoverSummary Summary()
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT (SELECT COUNT(*) FROM stats_carryover), (SELECT COUNT(*) FROM history_carryover)";
        using var r = cmd.ExecuteReader();
        return r.Read() ? new CarryoverSummary(r.GetInt32(0), r.GetInt32(1)) : new CarryoverSummary(0, 0);
    }

    /// <summary>丢弃全部转存统计（用户明确不要保留时用）。</summary>
    public void Clear()
    {
        using var conn = db.Open();
        using (var stats = conn.CreateCommand())
        {
            stats.CommandText = "DELETE FROM stats_carryover";
            stats.ExecuteNonQuery();
        }
        using (var history = conn.CreateCommand())
        {
            history.CommandText = "DELETE FROM history_carryover";
            history.ExecuteNonQuery();
        }
    }
}
