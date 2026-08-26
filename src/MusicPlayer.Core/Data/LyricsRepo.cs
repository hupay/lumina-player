using Microsoft.Data.Sqlite;

namespace MusicPlayer.Core.Data;

public sealed class LyricsRepo(Database db)
{
    public bool Has(long songId) => Get(songId) is not null;

    public string? Get(long songId)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT content FROM lyrics WHERE song_id=$songId";
        cmd.Parameters.AddWithValue("$songId", songId);
        return cmd.ExecuteScalar() as string;
    }

    public void Upsert(long songId, string content, string source)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO lyrics(song_id, source, content) VALUES($songId, $source, $content)
            ON CONFLICT(song_id) DO UPDATE SET source=$source, content=$content
            """;
        cmd.Parameters.AddWithValue("$songId", songId);
        cmd.Parameters.AddWithValue("$source", source);
        cmd.Parameters.AddWithValue("$content", content);
        cmd.ExecuteNonQuery();
    }
}
