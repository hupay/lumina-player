using Microsoft.Data.Sqlite;

namespace MusicPlayer.Core.Data;

public sealed class SyncLogEntry
{
    public long Id { get; set; }
    public DateTime Time { get; set; }
    public string PeerName { get; set; } = "";
    public string PeerIp { get; set; } = "";
    public int? PeerPort { get; set; }
    public string PeerPlatform { get; set; } = "";
    public string Result { get; set; } = "";
    public string Msg { get; set; } = "";
}

/// <summary>局域网同步连接记录：每次连接（成功/失败）写入 sync_log，可在设置页简单查看。</summary>
public sealed class SyncLogRepo(Database db)
{
    public void Add(string peerName, string peerIp, int? peerPort, string peerPlatform, string result, string msg)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO sync_log(started_at, peer_name, peer_ip, peer_port, peer_platform, result, msg)
            VALUES($t, $n, $ip, $port, $pf, $r, $m)
            """;
        cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("o"));
        cmd.Parameters.AddWithValue("$n", peerName);
        cmd.Parameters.AddWithValue("$ip", peerIp);
        cmd.Parameters.AddWithValue("$port", (object?)peerPort ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pf", peerPlatform);
        cmd.Parameters.AddWithValue("$r", result);
        cmd.Parameters.AddWithValue("$m", msg);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<SyncLogEntry> Recent(int n = 20)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, started_at, peer_name, peer_ip, peer_port, peer_platform, result, msg FROM sync_log ORDER BY id DESC LIMIT $n";
        cmd.Parameters.AddWithValue("$n", n);
        using var r = cmd.ExecuteReader();
        var list = new List<SyncLogEntry>();
        while (r.Read())
        {
            list.Add(new SyncLogEntry
            {
                Id = r.GetInt64(0),
                Time = ToLocal(r.GetString(1)),
                PeerName = r.IsDBNull(2) ? "" : r.GetString(2),
                PeerIp = r.IsDBNull(3) ? "" : r.GetString(3),
                PeerPort = r.IsDBNull(4) ? null : r.GetInt32(4),
                PeerPlatform = r.IsDBNull(5) ? "" : r.GetString(5),
                Result = r.GetString(6),
                Msg = r.IsDBNull(7) ? "" : r.GetString(7)
            });
        }
        return list;
    }

    private static DateTime ToLocal(string iso)
        => DateTime.Parse(iso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind).ToLocalTime();
}
