using Microsoft.Data.Sqlite;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Data;

public sealed record PlayHistoryEntry(string Day, IReadOnlyList<Song> TopSongs);
public sealed record SongDayStat(Song Song, int PlayCount, long PlayMs);

/// <summary>统计查询：总览、榜单、听歌日历、启动历史。</summary>
public sealed class StatsRepo(SongRepo songs, Database db)
{
    public sealed record Overview(long TotalPlayMs, int TotalPlays, int PlaysThisWeek, int DistinctSongs);

    public Overview GetOverview()
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT COALESCE(SUM(total_play_ms),0), COALESCE(SUM(play_count),0),
                   COALESCE(SUM(CASE WHEN last_played_at >= datetime('now','-7 days') THEN play_count ELSE 0 END),0),
                   (SELECT COUNT(*) FROM songs WHERE play_count > 0)
            FROM songs
            """;
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return new Overview(0, 0, 0, 0);
        }
        return new Overview(r.GetInt64(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3));
    }

    /// <summary>按播放次数 Top N。</summary>
    public IReadOnlyList<Song> TopByPlays(int n)
    {
        using var conn = db.Open();
        return QueryTop(conn, $"SELECT {SongRepo.Columns} FROM songs WHERE play_count > 0 ORDER BY play_count DESC, total_play_ms DESC LIMIT $n", n);
    }

    /// <summary>按累计播放时长 Top N。</summary>
    public IReadOnlyList<Song> TopByDuration(int n)
    {
        using var conn = db.Open();
        return QueryTop(conn, $"SELECT {SongRepo.Columns} FROM songs WHERE total_play_ms > 0 ORDER BY total_play_ms DESC LIMIT $n", n);
    }

    /// <summary>最近播放的歌（按 last_played_at 倒序）。</summary>
    public IReadOnlyList<Song> RecentlyPlayed(int n)
    {
        using var conn = db.Open();
        return QueryTop(conn, $"SELECT {SongRepo.Columns} FROM songs WHERE last_played_at IS NOT NULL ORDER BY last_played_at DESC LIMIT $n", n);
    }

    /// <summary>听歌日历：返回某月每天"播放最多的一首"（day → top song + 封面可用性）。</summary>
    public IReadOnlyDictionary<string, Song?> TopSongPerDay(string month)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        // 每月内，按 (day, song) 聚合，再取每天 play_count 最大的一首
        cmd.CommandText = """
            SELECT ph.day, ph.song_id
            FROM play_history ph
            JOIN (
              SELECT day, MAX(play_count) AS max_count
              FROM play_history WHERE day LIKE $monthPrefix GROUP BY day
            ) m ON m.day = ph.day AND ph.play_count = m.max_count
            WHERE ph.day LIKE $monthPrefix
            ORDER BY ph.day
            """;
        cmd.Parameters.AddWithValue("$monthPrefix", month + "%");
        var result = new Dictionary<string, Song?>(StringComparer.OrdinalIgnoreCase);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var day = r.GetString(0);
            var songId = r.GetInt64(1);
            result[day] = songs.GetById(songId);
        }
        return result;
    }

    /// <summary>某天播放最多的歌（供日历格子显示封面）。</summary>
    public Song? TopSongForDay(string day)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT song_id FROM play_history WHERE day = $day ORDER BY play_count DESC LIMIT 1
            """;
        cmd.Parameters.AddWithValue("$day", day);
        var id = cmd.ExecuteScalar();
        return id is long songId ? songs.GetById(songId) : null;
    }

    /// <summary>软件启动日期列表（按日期去重倒序）。</summary>
    public IReadOnlyList<string> LaunchDays()
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT DISTINCT date(launch_at) AS d FROM app_launches GROUP BY d ORDER BY d DESC
            """;
        using var r = cmd.ExecuteReader();
        var days = new List<string>();
        while (r.Read())
        {
            days.Add(r.GetString(0));
        }
        return days;
    }

    /// <summary>首次启动时间（Our缘分开始），无记录返回 null。</summary>
    public DateTime? FirstLaunch()
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT MIN(launch_at) FROM app_launches WHERE type='start'";
        var val = cmd.ExecuteScalar();
        return val is string s && DateTime.TryParse(s, out var d) ? d : null;
    }

    /// <summary>某天启动次数。</summary>
    public int LaunchCountOnDay(string day)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM app_launches WHERE type='start' AND date(launch_at)=$day";
        cmd.Parameters.AddWithValue("$day", day);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>某天是否有启动/关闭事件（日历点）。</summary>
    public (bool Started, bool Closed) DayEvents(string day)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT type FROM app_launches WHERE date(launch_at)=$day";
        cmd.Parameters.AddWithValue("$day", day);
        using var r = cmd.ExecuteReader();
        var started = false;
        var closed = false;
        while (r.Read())
        {
            if (r.GetString(0) == "close") closed = true; else started = true;
        }
        return (started, closed);
    }

    /// <summary>某天听歌概括：播放歌曲数、总时长、次数。</summary>
    public (int Songs, long PlayMs) DayPlaySummary(string day)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*), COALESCE(SUM(play_ms),0) FROM play_history WHERE day=$day";
        cmd.Parameters.AddWithValue("$day", day);
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return (0, 0);
        }
        return (r.GetInt32(0), r.GetInt64(1));
    }

    /// <summary>某天播放的歌曲明细（按次数倒序，供悬浮卡片）。</summary>
    public IReadOnlyList<SongDayStat> DayTopSongs(string day, int n)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT song_id, play_count, play_ms FROM play_history WHERE day=$day ORDER BY play_count DESC, play_ms DESC LIMIT $n";
        cmd.Parameters.AddWithValue("$day", day);
        cmd.Parameters.AddWithValue("$n", n);
        using var r = cmd.ExecuteReader();
        var list = new List<SongDayStat>();
        while (r.Read())
        {
            var id = r.GetInt64(0);
            var song = songs.GetById(id);
            if (song is not null)
            {
                list.Add(new SongDayStat(song, r.GetInt32(1), r.GetInt64(2)));
            }
        }
        return list;
    }

    public int TotalLaunches()
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM app_launches";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private IReadOnlyList<Song> QueryTop(SqliteConnection conn, string sql, int n)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$n", n);
        using var r = cmd.ExecuteReader();
        var list = new List<Song>();
        while (r.Read())
        {
            list.Add(ReadSong(r));
        }
        return list;
    }

    // 复刻 SongRepo 的读取（避免跨实例依赖私有方法）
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
            FileModifiedAt = r.IsDBNull(13) ? null : DateTime.Parse(r.GetString(13)),
            AddedAt = DateTime.Parse(r.GetString(14)),
            HasCover = r.GetInt32(15) != 0,
            CoverSource = Enum.Parse<SongCoverSource>(r.GetString(16)),
            PlayCount = r.GetInt32(17),
            TotalPlayMs = r.GetInt64(18),
            LastPlayedAt = r.IsDBNull(19) ? null : DateTime.Parse(r.GetString(19))
        };
    }
}
