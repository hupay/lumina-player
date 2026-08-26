using System.Globalization;
using Microsoft.Data.Sqlite;

namespace MusicPlayer.Core.Data;

public sealed class DirectoryRepo(Database db)
{
    public void Upsert(string path, DateTime? lastScannedAt = null)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO directories(path, last_scanned_at)
            VALUES($path, $scanned)
            ON CONFLICT(path) DO UPDATE SET last_scanned_at=$scanned
            """;
        cmd.Parameters.AddWithValue("$path", path);
        cmd.Parameters.AddWithValue("$scanned", lastScannedAt is { } t
            ? t.ToString("o", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<string> All()
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT path FROM directories ORDER BY path";
        using var reader = cmd.ExecuteReader();
        var paths = new List<string>();
        while (reader.Read())
        {
            paths.Add(reader.GetString(0));
        }
        return paths;
    }

    public void Delete(string path)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM directories WHERE path=$path";
        cmd.Parameters.AddWithValue("$path", path);
        cmd.ExecuteNonQuery();
    }
}
