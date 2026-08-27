using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Stats;

/// <summary>播放统计采集：累加单曲播放次数/时长，并按天聚合到 play_history，记录软件启动。</summary>
public sealed class StatsRecorder(Database db)
{
    /// <summary>记录一次完整播放（一首歌播完或切换时按实际播放时长累加）。</summary>
    public void RecordPlay(Song song, TimeSpan played)
    {
        var ms = (long)played.TotalMilliseconds;
        if (ms <= 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var day = now.ToString("yyyy-MM-dd");

        // 更新 songs 表聚合
        using (var conn = db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                UPDATE songs SET
                  play_count = play_count + 1,
                  total_play_ms = total_play_ms + $ms,
                  last_played_at = $now
                WHERE id=$id
                """;
            cmd.Parameters.AddWithValue("$id", song.Id);
            cmd.Parameters.AddWithValue("$ms", ms);
            cmd.Parameters.AddWithValue("$now", now.ToString("o"));
            cmd.ExecuteNonQuery();
        }

        // 按天聚合 play_history（日历用）
        using (var conn = db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO play_history(day, song_id, play_count, play_ms)
                VALUES($day, $songId, 1, $ms)
                ON CONFLICT(day, song_id) DO UPDATE SET
                  play_count = play_count + 1,
                  play_ms = play_ms + $ms
                """;
            cmd.Parameters.AddWithValue("$day", day);
            cmd.Parameters.AddWithValue("$songId", song.Id);
            cmd.Parameters.AddWithValue("$ms", ms);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>记录一次软件启动/关闭（日历显示启动=绿点、关闭=黑点）。</summary>
    public void RecordLaunch(string type = "start")
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO app_launches(launch_at, type) VALUES($now, $type)";
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("o"));
        cmd.Parameters.AddWithValue("$type", type);
        cmd.ExecuteNonQuery();
    }

    public void RecordClose() => RecordLaunch("close");

    /// <summary>
    /// 清理一次时钟异常产生的脏统计（累计时长超过 30 天的单曲视为脏值，置零）。
    /// 启动时调用一次，避免旧 bug 写入的巨大时长污染总览。
    /// </summary>
    public void Sanitize()
    {
        var max = TimeSpan.FromDays(30).TotalMilliseconds; // 2592000000
        using (var conn = db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE songs SET total_play_ms = 0 WHERE total_play_ms > $max";
            cmd.Parameters.AddWithValue("$max", max);
            cmd.ExecuteNonQuery();
        }
        using (var conn = db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE play_history SET play_ms = 0 WHERE play_ms > $max";
            cmd.Parameters.AddWithValue("$max", max);
            cmd.ExecuteNonQuery();
        }
    }
}
